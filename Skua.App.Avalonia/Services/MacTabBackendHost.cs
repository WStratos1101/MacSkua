#if !IS_WINDOWS
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Messaging;
using Skua.App.Avalonia.Bridges.Skadi;
using Skua.App.Avalonia.Flash;
using Skua.App.Avalonia.Services;
using Skua.App.Avalonia.ViewModels;
using Skua.Core.Interfaces;
using Skua.Core.Messaging;
using Skua.Core.Options;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Services;

public sealed class MacTabBackendHost : IDisposable
{
    private readonly int _controlPort;
    private readonly int _hostPid;
    private readonly IFlashUtil _flash;
    private readonly IScriptInterface _bot;
    private readonly IScriptOption _options;
    private readonly IScriptManager _scriptManager;
    private readonly SkuaStartupHandler _startup;
    private readonly IWindowService _windowService;
    private readonly IPluginManager _pluginManager;
    private readonly IPluginHelper _pluginHelper;

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private volatile bool _isFlashLoaded;
    private bool? _lastSyncedVisible;
    private int _lastAppliedFps;
    private string _lastAppliedQuality = string.Empty;
    private bool _hasPreAbyssalSnapshot;
    private int _preAbyssalFps = 30;
    private string _preAbyssalQuality = "HIGH";
    private double _preAbyssalVolume = 1.0;
    private readonly SemaphoreSlim _abyssalGate = new(1, 1);
    private long _abyssalTransitionSeq;
    private CancellationTokenSource? _startScriptCts;
    private int _silentStartCount;
    private System.ComponentModel.PropertyChangedEventHandler? _optionsPropertyChangedHandler;
    private int _playerRecoveryInFlight;
    private readonly Queue<long> _playerCrashTicks = new();
    private long _lastMemoryRestartTick;
    private long _stagePerfSeq;
    private string _cachedUsername = string.Empty;
    private string _cachedClassName = string.Empty;
    private string _cachedServerName = string.Empty;
    private string _cachedMap = string.Empty;
    private string _cachedFullMap = string.Empty;
    private string _cachedCell = string.Empty;
    private string _cachedPad = string.Empty;
    private DateTime _lastSlowStatusPollUtc = DateTime.MinValue;
    private readonly ConcurrentQueue<string> _rawTcpLogs = new();
    private readonly ConcurrentQueue<(string Action, int QuestId)> _pendingQuestEvents = new();
    public const string IpcTokenEnvVar = "MACSKUA_TAB_IPC_TOKEN";
    private readonly string _ipcToken;
    private ISkadiAssistController? _skadiAssist;
    private LauncherAutopilotEngine? _launcherAutopilot;

    public MacTabBackendHost(int controlPort, int hostPid)
    {
        _controlPort = controlPort;
        _hostPid = hostPid;
        string? envToken = Environment.GetEnvironmentVariable(IpcTokenEnvVar);
        if (!string.IsNullOrEmpty(envToken))
        {
            _ipcToken = envToken;
            Environment.SetEnvironmentVariable(IpcTokenEnvVar, null);
            Skua.Core.Utils.CredentialRedactor.RegisterSecret(envToken);
        }
        else
        {
            _ipcToken = string.Empty;
        }
        _flash = Ioc.Default.GetRequiredService<IFlashUtil>();
        _bot = Ioc.Default.GetRequiredService<IScriptInterface>();
        _options = Ioc.Default.GetRequiredService<IScriptOption>();
        _scriptManager = Ioc.Default.GetRequiredService<IScriptManager>();
        _startup = Ioc.Default.GetRequiredService<SkuaStartupHandler>();
        _windowService = Ioc.Default.GetRequiredService<IWindowService>();
        _pluginManager = Ioc.Default.GetRequiredService<IPluginManager>();
        _pluginHelper = Ioc.Default.GetRequiredService<IPluginHelper>();
    }

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass")]
    private static extern IntPtr ObjC_GetClass(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    private static extern IntPtr ObjC_RegisterName(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr ObjC_MsgSend(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern bool ObjC_MsgSend_Long(IntPtr receiver, IntPtr selector, long arg);

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "pthread_set_qos_class_self_np")]
    private static extern int MacSetThreadQoS(uint qosClass, int relativePriority);

    private const uint QosUserInteractive = 0x21;
    private const uint QosDefault = 0x15;
    private const uint QosUtility = 0x11;

    private void ApplyMacQoS(bool highPriority)
    {
        if (!OperatingSystem.IsMacOS())
            return;
        try
        {
            bool isIntel = RuntimeInformation.ProcessArchitecture == Architecture.X64;
            uint qos = highPriority
                ? (isIntel ? QosDefault : QosUserInteractive)
                : QosUtility;
            Dispatcher.UIThread.Post(() =>
            {
                try { MacSetThreadQoS(qos, 0); } catch { }
            }, DispatcherPriority.Background);
            if (_flash is FlashUtil macFlash)
                macFlash.SetHostProcessPriority(highPriority);
        }
        catch { }
    }

    public static void HideFromMacDock()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        try
        {
            IntPtr nsAppClass = ObjC_GetClass("NSApplication");
            if (nsAppClass == IntPtr.Zero) return;
            IntPtr sharedApp = ObjC_MsgSend(nsAppClass, ObjC_RegisterName("sharedApplication"));
            if (sharedApp == IntPtr.Zero) return;
            ObjC_MsgSend_Long(sharedApp, ObjC_RegisterName("setActivationPolicy:"), 1);
        }
        catch { }
    }

    public void Start()
    {
        HideFromMacDock();
        _cts = new CancellationTokenSource();
        _flash.FlashCall += OnFlashCall;
        _startup.Execute();

        if (_options is System.ComponentModel.INotifyPropertyChanged notifyOptions)
        {
            _optionsPropertyChangedHandler = (_, e) =>
            {
                if (e.PropertyName == nameof(IScriptOption.AbyssalMode))
                {
                    ApplyAbyssalMode(_options.AbyssalMode);
                }
            };
            notifyOptions.PropertyChanged += _optionsPropertyChangedHandler;
        }

        StrongReferenceMessenger.Default.Register<MacTabBackendHost, QuestAcceptedMessage, int>(
            this,
            (int)MessageChannels.GameEvents,
            static (recipient, msg) =>
            {
                if (msg.QuestID > 0)
                    recipient.EnqueueQuestEvent("accept", msg.QuestID);
            });
        StrongReferenceMessenger.Default.Register<MacTabBackendHost, QuestTurninMessage, int>(
            this,
            (int)MessageChannels.GameEvents,
            static (recipient, msg) =>
            {
                if (msg.QuestID > 0)
                    recipient.EnqueueQuestEvent("complete", msg.QuestID);
            });

        if (_flash is FlashUtil macFlash)
        {
            macFlash.HostKeyDown += OnHostKeyDown;
            macFlash.HostProcessCrashed += OnHostProcessCrashed;
            ApplyMacQoS(highPriority: true);
            _launcherAutopilot = new LauncherAutopilotEngine(_bot, _scriptManager, _flash);
            _ = Task.Run(() => WatchPlayerMemoryAsync(macFlash, _cts.Token), _cts.Token);
        }
        else if (_flash is ISkadiRawTcpFlash rawFlash)
        {
            ApplyMacQoS(highPriority: false);
            OptionContainer.SuppressDialogs = true;
            _scriptManager.SilentConfig = true;
            ISkadiModule? skadi = SkadiModuleLoader.TryLoad();
            _skadiAssist = skadi?.CreateAssistController(_bot, _scriptManager, rawFlash, EnqueueRawTcpLog);
            rawFlash.LogEmitted += EnqueueRawTcpLog;
            WeakReferenceMessenger.Default.Register<MacTabBackendHost, AddLogMessage>(
                this,
                static (recipient, msg) =>
                {
                    if (msg.LogType == Skua.Core.Models.LogType.Script && !string.IsNullOrWhiteSpace(msg.Text))
                        recipient.EnqueueRawTcpLog(msg.Text);
                });
        }
        _flash.InitializeFlash();

        _listener = new TcpListener(IPAddress.Loopback, _controlPort);
        _listener.Start();
        _ = Task.Run(() => AcceptLoopAsync(_listener, _cts.Token), _cts.Token);

        if (_hostPid > 0)
        {
            _ = Task.Run(() => WatchParentProcessAsync(_hostPid, _cts.Token), _cts.Token);
        }
    }

    private void OnFlashCall(string function, params object[] args)
    {
        if (function == "loaded" && !_isFlashLoaded)
        {
            _isFlashLoaded = true;
            if (_flash is ISkadiRawTcpFlash)
                return;
            try
            {
                EnforceCenteredStageAlignment();
                Skua.App.Avalonia.AppStartup.Options.StartPlayerSettingsSync();
                if (_options.AbyssalMode)
                    ApplyAbyssalMode(true);
                else
                    ApplyMacQoS(highPriority: _lastSyncedVisible != false);
                _ = Task.Run(async () =>
                {
                    await Task.Delay(1200).ConfigureAwait(false);
                    EnforceCenteredStageAlignment();
                });
            }
            catch { }
        }
    }

    private void EnforceCenteredStageAlignment()
    {
        if (_flash is ISkadiRawTcpFlash)
            return;
        try
        {
            _flash.Call("setGameObject", "stage.scaleMode", "showAll");
            _flash.Call("setGameObject", "stage.align", "");
        }
        catch { }
    }

    private void EnqueueRawTcpLog(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;
        string safeLine = Skua.Core.Utils.CredentialRedactor.Redact(line);
        _rawTcpLogs.Enqueue(safeLine);
        while (_rawTcpLogs.Count > 300)
            _rawTcpLogs.TryDequeue(out _);
    }

    private void EnqueueQuestEvent(string action, int questId)
    {
        _pendingQuestEvents.Enqueue((action, questId));
        while (_pendingQuestEvents.Count > 32)
            _pendingQuestEvents.TryDequeue(out _);
    }

    private void OnHostKeyDown(string keyName, string code, bool ctrl, bool alt, bool shift, bool meta)
    {
        if (meta && !ctrl && !alt)
            return;

        Key key = MapElectronKey(keyName, code);
        if (key == Key.None)
            return;

        KeyModifiers modifiers = KeyModifiers.None;
        if (ctrl) modifiers |= KeyModifiers.Control;
        if (alt) modifiers |= KeyModifiers.Alt;
        if (shift) modifiers |= KeyModifiers.Shift;

        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (Ioc.Default.GetService<IHotKeyService>() is HotKeyService hk)
                    hk.TryExecuteKey(key, modifiers);
            }
            catch { }
        });
    }

    private static Key MapElectronKey(string keyName, string code)
    {
        if (!string.IsNullOrEmpty(code))
        {
            if (code.StartsWith("Key", StringComparison.Ordinal) && code.Length == 4
                && Enum.TryParse<Key>(code[3..], ignoreCase: true, out Key alpha))
                return alpha;
            if (code.StartsWith("Digit", StringComparison.Ordinal) && code.Length == 6
                && Enum.TryParse<Key>("D" + code[5..], ignoreCase: true, out Key digit))
                return digit;
            if (code.StartsWith("Numpad", StringComparison.Ordinal) && code.Length == 7 && char.IsDigit(code[6])
                && Enum.TryParse<Key>("NumPad" + code[6], ignoreCase: true, out Key numpad))
                return numpad;
            if (code.Length >= 2 && code[0] == 'F' && int.TryParse(code[1..], out int fn) && fn is >= 1 and <= 24
                && Enum.TryParse<Key>(code, ignoreCase: true, out Key fKey))
                return fKey;
        }

        return keyName switch
        {
            "Escape" => Key.Escape,
            "Enter" => Key.Enter,
            "Tab" => Key.Tab,
            " " or "Space" => Key.Space,
            "Backspace" => Key.Back,
            "Delete" => Key.Delete,
            "Insert" => Key.Insert,
            "Home" => Key.Home,
            "End" => Key.End,
            "PageUp" => Key.PageUp,
            "PageDown" => Key.PageDown,
            "ArrowUp" => Key.Up,
            "ArrowDown" => Key.Down,
            "ArrowLeft" => Key.Left,
            "ArrowRight" => Key.Right,
            "-" or "_" => Key.OemMinus,
            "=" or "+" => Key.OemPlus,
            "[" or "{" => Key.OemOpenBrackets,
            "]" or "}" => Key.OemCloseBrackets,
            ";" or ":" => Key.OemSemicolon,
            "'" or "\"" => Key.OemQuotes,
            "," or "<" => Key.OemComma,
            "." or ">" => Key.OemPeriod,
            "/" or "?" => Key.OemQuestion,
            "`" or "~" => Key.OemTilde,
            "\\" or "|" => Key.OemPipe,
            _ => keyName.Length == 1 && char.IsLetter(keyName[0]) && Enum.TryParse<Key>(keyName.ToUpperInvariant(), out Key ch)
                ? ch
                : Key.None
        };
    }

    private void ApplyAbyssalMode(bool enabled)
    {
        if (_flash is FlashUtil macFlash)
            macFlash.SetAbyssal(enabled);

        long seq = Interlocked.Increment(ref _abyssalTransitionSeq);
        long perfSeq = Interlocked.Increment(ref _stagePerfSeq);

        _ = Task.Run(async () =>
        {
            await _abyssalGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _abyssalTransitionSeq) != seq)
                    return;

                if (enabled)
                {
                    if (!_hasPreAbyssalSnapshot)
                    {
                        try
                        {
                            int curFps = _bot.Flash?.GetGameObject<int>("stage.frameRate") ?? 0;
                            if (curFps > 2 && curFps <= 240)
                                _preAbyssalFps = curFps;
                            else if (_options.SetFPS > 2 && _options.SetFPS <= 240)
                                _preAbyssalFps = _options.SetFPS;

                            string? curQ = _bot.Flash?.GetGameObject<string>("stage.quality");
                            if (!string.IsNullOrWhiteSpace(curQ))
                                _preAbyssalQuality = curQ.Trim();

                            if (_flash is FlashUtil)
                            {
                                double curVol = _bot.Flash?.GetGameObject<double>("world.rootClass.mixer.soundTransform.volume") ?? 1.0;
                                if (!double.IsNaN(curVol) && curVol >= 0.0 && curVol <= 1.0)
                                    _preAbyssalVolume = curVol;
                            }
                        }
                        catch { }
                        _hasPreAbyssalSnapshot = true;
                    }

                    if (Volatile.Read(ref _abyssalTransitionSeq) != seq)
                        return;

                    ApplyMacQoS(highPriority: false);
                    try
                    {
                        if (_flash is FlashUtil)
                            _bot.Flash?.Call("setGameObject", "world.rootClass.mixer.soundTransform.volume", 0);
                        if (Volatile.Read(ref _stagePerfSeq) == perfSeq)
                        {
                            _lastAppliedFps = 1;
                            _lastAppliedQuality = "LOW";
                            _bot.Flash?.SetGameObject("stage.frameRate", 1);
                            _bot.Flash?.SetGameObject("stage.quality", "LOW");
                        }
                    }
                    catch { }

                    GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
                }
                else
                {
                    bool visible = _lastSyncedVisible != false;
                    bool runningScript = _scriptManager.ScriptRunning;
                    ApplyMacQoS(highPriority: visible || runningScript);

                    int restoreFps = _hasPreAbyssalSnapshot && _preAbyssalFps > 2
                        ? _preAbyssalFps
                        : (_options.SetFPS > 2 && _options.SetFPS <= 240 ? _options.SetFPS : 30);
                    string restoreQuality = _hasPreAbyssalSnapshot && !string.IsNullOrWhiteSpace(_preAbyssalQuality)
                        ? _preAbyssalQuality
                        : "HIGH";
                    double restoreVol = _hasPreAbyssalSnapshot && !double.IsNaN(_preAbyssalVolume) && _preAbyssalVolume >= 0.0 && _preAbyssalVolume <= 1.0
                        ? _preAbyssalVolume
                        : 1.0;

                    try
                    {
                        if (Volatile.Read(ref _stagePerfSeq) == perfSeq)
                        {
                            _lastAppliedFps = restoreFps;
                            _lastAppliedQuality = restoreQuality;
                            _bot.Flash?.SetGameObject("stage.frameRate", restoreFps);
                            _bot.Flash?.SetGameObject("stage.quality", restoreQuality);
                        }
                        if (_flash is FlashUtil)
                            _bot.Flash?.Call("setGameObject", "world.rootClass.mixer.soundTransform.volume", restoreVol);
                    }
                    catch { }

                    _hasPreAbyssalSnapshot = false;
                }
            }
            finally
            {
                _abyssalGate.Release();
            }
        });
    }

    private void OnHostProcessCrashed()
    {
        if (_cts is null || _cts.IsCancellationRequested || _flash is not FlashUtil macFlash)
            return;

        long now = Environment.TickCount64;
        lock (_playerCrashTicks)
        {
            while (_playerCrashTicks.Count > 0 && now - _playerCrashTicks.Peek() > 600_000)
                _playerCrashTicks.Dequeue();
            if (_playerCrashTicks.Count >= 3)
            {
                Console.Error.WriteLine("[MacTabBackendHost] MacSkuaPlayer crashed 3 times within 10 min; halting auto-restart.");
                return;
            }
            _playerCrashTicks.Enqueue(now);
        }

        _ = RestartPlayerAndRecoverAsync(macFlash, "unexpected exit");
    }

    private async Task WatchPlayerMemoryAsync(FlashUtil macFlash, CancellationToken ct)
    {
        int limitMb = 1536; // Safe default ceiling for 8 GB unified memory Macs
        string? envLimit = Environment.GetEnvironmentVariable("MACSKUA_PLAYER_MAX_MB");
        if (!string.IsNullOrWhiteSpace(envLimit) && int.TryParse(envLimit.Trim(), out int parsed))
            limitMb = parsed;
        if (limitMb <= 0)
            return;

        using PeriodicTimer timer = new(TimeSpan.FromSeconds(60));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                    break;

                if (!_isFlashLoaded || _bot.Servers.IsReloginInProgress)
                    continue;

                if (_bot.Player.State == 2)
                    continue;

                long now = Environment.TickCount64;
                if (_lastMemoryRestartTick > 0 && now - _lastMemoryRestartTick < 1_800_000)
                    continue;

                double rssMb = macFlash.GetHostProcessRssMb();
                if (rssMb < limitMb)
                    continue;

                GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
                await Task.Delay(8000, ct).ConfigureAwait(false);
                if (_bot.Player.State == 2)
                    continue;

                double rssAfter = macFlash.GetHostProcessRssMb();
                if (rssAfter >= limitMb)
                {
                    _lastMemoryRestartTick = Environment.TickCount64;
                    Console.WriteLine($"[MacTabBackendHost] MacSkuaPlayer RSS {rssAfter:F0} MB >= {limitMb} MB (out-of-combat) — recycling cleanly.");
                    await RestartPlayerAndRecoverAsync(macFlash, $"RAM ceiling ({rssAfter:F0} MB)").ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    private async Task RestartPlayerAndRecoverAsync(FlashUtil macFlash, string reason)
    {
        if (Interlocked.Exchange(ref _playerRecoveryInFlight, 1) != 0)
            return;

        try
        {
            bool wasScripting = _scriptManager.ScriptRunning;
            _isFlashLoaded = false;
            Console.WriteLine($"[MacTabBackendHost] Recovering MacSkuaPlayer ({reason})...");
            await Task.Delay(1200).ConfigureAwait(false);
            macFlash.InitializeFlash();

            for (int i = 0; i < 40 && !_isFlashLoaded; i++)
                await Task.Delay(500).ConfigureAwait(false);

            if (_isFlashLoaded && _options.AutoRelogin)
            {
                using CancellationTokenSource relogCts = new(TimeSpan.FromSeconds(Math.Max(45, _options.LoginTimeout + 20)));
                string? rawTcpSrv = _flash is ISkadiRawTcpFlash rt && !string.IsNullOrWhiteSpace(rt.ActiveServerName)
                    ? rt.ActiveServerName
                    : null;
                string? srv = rawTcpSrv
                    ?? (!string.IsNullOrWhiteSpace(_options.ReloginServer) ? _options.ReloginServer : _bot.Servers.LastName);
                if (!string.IsNullOrWhiteSpace(srv))
                    await _bot.Servers.EnsureRelogin(srv, relogCts.Token).ConfigureAwait(false);
                else
                    await _bot.Servers.EnsureRelogin(relogCts.Token).ConfigureAwait(false);

                if (wasScripting && _options.WatchdogAutoRestart && !_scriptManager.ShouldExit)
                    await _scriptManager.RestartScriptAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[MacTabBackendHost] Player recovery failed: {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _playerRecoveryInFlight, 0);
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
        }
        catch { }
    }

    internal static bool IsTokenMatch(string expected, string? provided)
    {
        if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(provided))
            return false;
        byte[] a = Encoding.UTF8.GetBytes(expected);
        byte[] b = Encoding.UTF8.GetBytes(provided);
        return a.Length == b.Length && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(a, b);
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        client.NoDelay = true;
        using (client)
        using (NetworkStream stream = client.GetStream())
        using (StreamReader reader = new(stream, Encoding.UTF8))
        using (StreamWriter writer = new(stream, new UTF8Encoding(false)) { AutoFlush = true })
        {
            bool authenticated = string.IsNullOrEmpty(_ipcToken);
            while (!ct.IsCancellationRequested)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                }
                catch
                {
                    break;
                }

                if (line is null)
                    break;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                if (!authenticated)
                {
                    try
                    {
                        using JsonDocument authDoc = JsonDocument.Parse(line);
                        JsonElement authRoot = authDoc.RootElement;
                        string authCmd = authRoot.TryGetProperty("cmd", out var cmdEl) ? (cmdEl.GetString() ?? string.Empty) : string.Empty;
                        string? providedToken = authRoot.TryGetProperty("token", out var tokEl) ? tokEl.GetString() : null;

                        if (authCmd == "auth" && IsTokenMatch(_ipcToken, providedToken))
                        {
                            authenticated = true;
                            await writer.WriteLineAsync("{\"ok\":true}").ConfigureAwait(false);
                            continue;
                        }

                        if (authCmd == "surfaceChannel" && IsTokenMatch(_ipcToken, providedToken))
                        {
                            authenticated = true;
                            await HandleSurfaceChannelAsync(reader, writer, ct).ConfigureAwait(false);
                            break;
                        }
                    }
                    catch { }

                    try
                    {
                        await writer.WriteLineAsync("{\"ok\":false,\"error\":\"unauthorized\"}").ConfigureAwait(false);
                    }
                    catch { }
                    break;
                }

                if (line.Contains("\"surfaceChannel\"", StringComparison.Ordinal))
                {
                    await HandleSurfaceChannelAsync(reader, writer, ct).ConfigureAwait(false);
                    break;
                }

                try
                {
                    string responseJson = await ProcessCommandAsync(line).ConfigureAwait(false);
                    await writer.WriteLineAsync(responseJson).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    try
                    {
                        await writer.WriteLineAsync(JsonSerializer.Serialize(new { ok = false, error = ex.Message })).ConfigureAwait(false);
                    }
                    catch
                    {
                        break;
                    }
                }
            }
        }
    }

    private async Task<string> ProcessCommandAsync(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        string cmd = root.TryGetProperty("cmd", out var cmdEl) ? (cmdEl.GetString() ?? "") : "";

        switch (cmd)
        {
            case "getStatus":
            {
                bool lite = root.TryGetProperty("lite", out var liteEl) && liteEl.GetBoolean();
                bool loggedIn = false;
                string username = _cachedUsername;
                string map = string.Empty;
                string fullMap = string.Empty;
                string cell = string.Empty;
                string pad = string.Empty;
                int hp = 0, maxHp = 0, mp = 0, maxMp = 0;

                if (_isFlashLoaded)
                {
                    try
                    {
                        loggedIn = _bot.Player.LoggedIn;
                        if (loggedIn)
                        {
                            bool scriptRunning = _scriptManager.ScriptRunning;
                            bool refreshSlowFields = !scriptRunning
                                || string.IsNullOrEmpty(username)
                                || string.IsNullOrEmpty(_cachedMap)
                                || (DateTime.UtcNow - _lastSlowStatusPollUtc).TotalSeconds >= 6.0;

                            if (string.IsNullOrEmpty(username) || (!lite && refreshSlowFields))
                            {
                                string currentUser = _bot.Player.Username ?? string.Empty;
                                if (!string.IsNullOrWhiteSpace(currentUser))
                                {
                                    username = currentUser;
                                    if (!string.Equals(_cachedUsername, currentUser, StringComparison.OrdinalIgnoreCase))
                                    {
                                        _cachedUsername = currentUser;
                                        WriteTabIdentityFile(currentUser);
                                    }
                                }
                            }
                            if (!lite)
                            {
                                hp = _bot.Player.Health;
                                maxHp = _bot.Player.MaxHealth;
                                mp = _bot.Player.Mana;
                                maxMp = _bot.Player.MaxMana;

                                if (refreshSlowFields)
                                {
                                    _lastSlowStatusPollUtc = DateTime.UtcNow;
                                    bool mapLoaded = _bot.Map.Loaded;
                                    _cachedMap = mapLoaded ? (_bot.Map.Name ?? string.Empty) : string.Empty;
                                    _cachedFullMap = mapLoaded ? (_bot.Map.FullName ?? string.Empty) : string.Empty;
                                    if (_flash is FlashUtil macFlashHint)
                                    {
                                        bool inCombatOrLoading = !mapLoaded || _bot.Player.State == 2;
                                        macFlashHint.NotifyMapState(_cachedMap, inCombatOrLoading);
                                    }
                                    _cachedClassName = _bot.Flash.GetGameObject<string>("world.myAvatar.objData.strClassName") ?? _cachedClassName;
                                    _cachedServerName = ResolveCurrentServerName();
                                }
                                if (!string.IsNullOrEmpty(_cachedMap))
                                {
                                    _cachedCell = _bot.Player.Cell ?? _cachedCell;
                                    _cachedPad = _bot.Player.Pad ?? _cachedPad;
                                }
                                map = _cachedMap;
                                fullMap = _cachedFullMap;
                                cell = _cachedCell;
                                pad = _cachedPad;
                            }
                        }
                        else
                        {
                            _cachedUsername = string.Empty;
                            _cachedClassName = string.Empty;
                            _cachedServerName = string.Empty;
                            _cachedMap = string.Empty;
                            _cachedFullMap = string.Empty;
                            _cachedCell = string.Empty;
                            _cachedPad = string.Empty;
                            username = string.Empty;
                        }
                    }
                    catch { }
                }

                string[] pluginNames = Array.Empty<string>();
                try
                {
                    pluginNames = _pluginHelper.MenuButtons
                        .Select(b => b.Header)
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                }
                catch { }

                if (_isFlashLoaded && _lastSyncedVisible == false)
                {
                    ApplyAdaptiveFps(visible: false);
                }

                string backendName = _flash is FlashUtil mf ? mf.ActiveBackendName
                    : _flash is ISkadiRawTcpFlash ? "RawTCP"
                    : "Flash";

                List<object>? questEvents = null;
                while (_pendingQuestEvents.TryDequeue(out var qev))
                {
                    questEvents ??= new List<object>();
                    questEvents.Add(new { action = qev.Action, id = qev.QuestId });
                }

                string serverName = string.Empty;
                if (loggedIn)
                {
                    try
                    {
                        if (_flash is ISkadiRawTcpFlash rt && !string.IsNullOrWhiteSpace(rt.ActiveServerName))
                        {
                            serverName = rt.ActiveServerName;
                        }
                        else
                        {
                            if (string.IsNullOrWhiteSpace(_cachedServerName))
                                _cachedServerName = ResolveCurrentServerName();
                            serverName = _cachedServerName;
                        }
                    }
                    catch { }
                }

                return JsonSerializer.Serialize(new
                {
                    ok = true,
                    pid = Environment.ProcessId,
                    backend = backendName,
                    loaded = _isFlashLoaded,
                    loggedIn,
                    username,
                    serverName = serverName ?? string.Empty,
                    map,
                    fullMap,
                    cell,
                    pad,
                    hp,
                    maxHp,
                    mp,
                    maxMp,
                    gcMb = Math.Round(GC.GetTotalMemory(false) / (1024.0 * 1024.0), 1),
                    scriptRunning = _scriptManager.ScriptRunning,
                    scriptName = Path.GetFileName(_scriptManager.LoadedScript ?? string.Empty),
                    className = loggedIn ? _cachedClassName : string.Empty,
                    assistRunning = _skadiAssist?.IsAssistRunning ?? false,
                    assistOwner = _skadiAssist?.CurrentOwnerName ?? "Idle",
                    ultraPhase = _skadiAssist?.UltraPhaseName ?? "Idle",
                    ultraRole = _skadiAssist?.UltraRoleName ?? "Auto",
                    ultraCounter = _skadiAssist?.UltraCounter ?? 0,
                    ultraBossName = _skadiAssist?.UltraBossName ?? string.Empty,
                    ultraBossHp = _skadiAssist?.UltraBossHp ?? 0,
                    ultraBossMaxHp = _skadiAssist?.UltraBossMaxHp ?? 0,
                    ultraAdds = (_skadiAssist?.UltraAddStatus ?? Array.Empty<(string Name, int Hp, int MaxHp)>())
                        .Select(a => new { name = a.Name, hp = a.Hp, maxHp = a.MaxHp })
                        .ToArray(),
                    hasToolWindow = (_windowService as WindowService)?.HasVisibleWindows ?? false,
                    abyssal = _options.AbyssalMode,
                    lagKiller = _options.LagKiller,
                    disableFx = _options.DisableFX,
                    hidePlayers = _options.HidePlayers,
                    autoRunning = (_launcherAutopilot?.IsRunning ?? false) || (Ioc.Default.GetService<IScriptAuto>()?.IsRunning ?? false),
                    plugins = pluginNames,
                    questEvents = questEvents ?? (object)Array.Empty<object>()
                });
            }

            case "rawTcpConnect":
            {
                if (_flash is not ISkadiRawTcpFlash rawFlash)
                    return "{\"ok\":false,\"error\":\"Not a RawTCP backend\"}";

                string user = root.TryGetProperty("username", out var uEl) ? (uEl.GetString() ?? "") : "";
                string pass = root.TryGetProperty("password", out var pEl) ? (pEl.GetString() ?? "") : "";
                if (!string.IsNullOrWhiteSpace(user) && string.IsNullOrWhiteSpace(pass))
                {
                    var accounts = Ioc.Default.GetService<ISettingsService>()
                        ?.Get<Dictionary<string, Skua.Core.Models.AccountData>>("ManagedAccounts");
                    if (accounts is not null)
                    {
                        foreach (var kv in accounts)
                        {
                            if (kv.Key.Equals(user, StringComparison.OrdinalIgnoreCase) ||
                                (!string.IsNullOrWhiteSpace(kv.Value.DisplayName) && kv.Value.DisplayName.Equals(user, StringComparison.OrdinalIgnoreCase)))
                            {
                                user = kv.Key;
                                pass = kv.Value.Password ?? "";
                                break;
                            }
                        }
                    }
                }
                Skua.Core.Utils.CredentialRedactor.RegisterSecret(pass);
                string server = root.TryGetProperty("server", out var sEl) ? (sEl.GetString() ?? "Twilly") : "Twilly";
                string directHost = root.TryGetProperty("directHost", out var dhEl) ? (dhEl.GetString() ?? "") : "";
                int directPort = root.TryGetProperty("directPort", out var dpEl) ? dpEl.GetInt32() : 0;

                if (!string.IsNullOrWhiteSpace(server))
                {
                    try { _options.ReloginServer = server; } catch { }
                }
                if (!string.IsNullOrWhiteSpace(user) && !string.IsNullOrWhiteSpace(pass))
                {
                    try { _bot.Servers.SetLoginInfo(user, pass); } catch { }
                }

                (bool ok, string msg) = !string.IsNullOrWhiteSpace(directHost) && directPort > 0
                    ? await rawFlash.ConnectDirectAsync(directHost, directPort, user, pass, _cts?.Token ?? CancellationToken.None).ConfigureAwait(false)
                    : await rawFlash.ConnectAsync(user, pass, server, ct: _cts?.Token ?? CancellationToken.None).ConfigureAwait(false);

                string connectedClass = string.Empty;
                if (ok && !string.IsNullOrWhiteSpace(rawFlash.ActiveUsername))
                {
                    _cachedUsername = rawFlash.ActiveUsername;
                    WriteTabIdentityFile(rawFlash.ActiveUsername);
                    try
                    {
                        connectedClass = _bot.Flash.GetGameObject<string>("world.myAvatar.objData.strClassName") ?? string.Empty;
                        if (!string.IsNullOrWhiteSpace(connectedClass))
                            _cachedClassName = connectedClass;
                    }
                    catch { }
                }

                return JsonSerializer.Serialize(new { ok, message = msg, username = rawFlash.ActiveUsername, className = connectedClass });
            }

            case "rawTcpDrainLogs":
            {
                List<string> lines = new();
                while (_rawTcpLogs.TryDequeue(out string? l))
                    lines.Add(l);
                return JsonSerializer.Serialize(new { ok = true, lines });
            }

            case "getScriptLog":
            {
                string logText = await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    var logsVm = Ioc.Default.GetService<Skua.App.Avalonia.ViewModels.AppLogs.LogsViewModel>();
                    var scriptTab = logsVm?.LogTabs?.FirstOrDefault(t => string.Equals(t.Title, "Script", StringComparison.OrdinalIgnoreCase))
                        ?? logsVm?.LogTabs?.FirstOrDefault();
                    if (scriptTab is null || scriptTab.Logs.Count == 0)
                        return string.Empty;
                    return Skua.Core.Utils.CredentialRedactor.Redact(string.Join(Environment.NewLine, scriptTab.Logs));
                });
                return JsonSerializer.Serialize(new { ok = true, text = logText });
            }

            case "rawTcpGoto":
            {
                string player = root.TryGetProperty("player", out var plEl) ? (plEl.GetString() ?? "") : "";
                if (!string.IsNullOrWhiteSpace(player))
                    _ = Task.Run(() => { try { _bot.Send.Packet($"%xt%zm%cmd%{_bot.Map.RoomID}%goto%{player.Trim()}%"); } catch { } });
                return "{\"ok\":true}";
            }

            case "skadiSetMode":
            {
                if (_skadiAssist is null)
                    return "{\"ok\":false,\"error\":\"Not a RawTCP backend\"}";
                string modeStr = root.TryGetProperty("mode", out var mEl) ? (mEl.GetString() ?? "Bot") : "Bot";
                _skadiAssist.SetMode(modeStr);
                return "{\"ok\":true}";
            }

            case "skadiSyncQuest":
            {
                if (_skadiAssist is null)
                    return "{\"ok\":false,\"error\":\"Not a RawTCP backend\"}";
                string action = root.TryGetProperty("action", out var aEl) ? (aEl.GetString() ?? string.Empty) : string.Empty;
                int questId = root.TryGetProperty("questId", out var qEl) ? qEl.GetInt32() : 0;
                if (questId > 0 && !string.IsNullOrWhiteSpace(action))
                    _skadiAssist.SyncQuestFromLeader(action, questId);
                return "{\"ok\":true}";
            }

            case "skadiUpdateLeaderMap":
            {
                if (_skadiAssist is null)
                    return "{\"ok\":false,\"error\":\"Not a RawTCP backend\"}";
                string leader = root.TryGetProperty("leader", out var lEl) ? (lEl.GetString() ?? string.Empty) : string.Empty;
                string fullMap = root.TryGetProperty("fullMap", out var fmEl) ? (fmEl.GetString() ?? string.Empty) : string.Empty;
                string leaderCell = root.TryGetProperty("cell", out var cEl) ? (cEl.GetString() ?? string.Empty) : string.Empty;
                string leaderPad = root.TryGetProperty("pad", out var pEl) ? (pEl.GetString() ?? string.Empty) : string.Empty;
                string leaderClass = root.TryGetProperty("leaderClass", out var lcEl) ? (lcEl.GetString() ?? string.Empty) : string.Empty;
                if (!string.IsNullOrWhiteSpace(leader))
                    _skadiAssist.UpdateLeaderMap(leader, fullMap, leaderCell, leaderPad, leaderClass);
                return "{\"ok\":true}";
            }

            case "skadiUpdateAssistConfig":
            {
                if (_skadiAssist is null)
                    return "{\"ok\":false,\"error\":\"Not a RawTCP backend\"}";
                if (root.TryGetProperty("config", out var cfgEl))
                    _skadiAssist.UpdateConfigFromJson(cfgEl.GetRawText());
                return "{\"ok\":true}";
            }

            case "skadiPauseAssist":
                _skadiAssist?.SetPaused(true);
                return "{\"ok\":true}";

            case "skadiResumeAssist":
                _skadiAssist?.SetPaused(false);
                return "{\"ok\":true}";

            case "configureScriptIfNeeded":
            {
                bool forceDialog = root.TryGetProperty("force", out var fEl) && fEl.GetBoolean();
                string? path = root.TryGetProperty("path", out var pEl) ? pEl.GetString() : null;
                if (!string.IsNullOrWhiteSpace(path))
                    _scriptManager.SetLoadedScript(path);

                string scriptPath = _scriptManager.LoadedScript ?? string.Empty;
                if (string.IsNullOrWhiteSpace(scriptPath) || !File.Exists(scriptPath))
                    return "{\"ok\":false,\"hasOptions\":false}";

                if (scriptPath.EndsWith(".gbot", StringComparison.OrdinalIgnoreCase))
                    return "{\"ok\":true,\"hasOptions\":false,\"isGbot\":true}";

                try
                {
                    object? compiled = await Task.Run(() => _scriptManager.Compile(File.ReadAllText(scriptPath))).ConfigureAwait(false);
                    if (compiled is null)
                        return "{\"ok\":false,\"hasOptions\":false}";

                    _scriptManager.LoadScriptConfig(compiled);
                    var cfg = _scriptManager.Config;
                    bool hasOptions = cfg is not null && (cfg.Options.Count > 0 || cfg.MultipleOptions.Count > 0);
                    if (hasOptions && (forceDialog || !File.Exists(cfg!.OptionsFile)))
                    {
                        bool prevSuppress = OptionContainer.SuppressDialogs;
                        try
                        {
                            OptionContainer.SuppressDialogs = false;
                            await Task.Run(() => cfg!.Configure()).ConfigureAwait(false);
                        }
                        finally
                        {
                            OptionContainer.SuppressDialogs = prevSuppress;
                        }
                    }
                    return JsonSerializer.Serialize(new { ok = true, hasOptions });
                }
                catch (Exception ex)
                {
                    return JsonSerializer.Serialize(new { ok = false, error = ex.Message });
                }
            }

            case "rawTcpEquipClass":
            {
                string cls = root.TryGetProperty("className", out var cEl) ? (cEl.GetString() ?? "").Trim() : "";
                string skillPreset = root.TryGetProperty("skillPreset", out var spEl) ? (spEl.GetString() ?? "").Trim() : "";
                if (_flash is ISkadiRawTcpFlash rawFlashEquip)
                    rawFlashEquip.ForcedClassOverride = string.IsNullOrWhiteSpace(cls) ? null : cls;

                if (!string.IsNullOrWhiteSpace(cls))
                {
                    _ = Task.Run(() =>
                    {
                        try
                        {
                            if (!_bot.Inventory.Contains(cls))
                            {
                                _bot.Bank.Open();
                                Thread.Sleep(400);
                                if (_bot.Bank.Contains(cls))
                                    _bot.Bank.ToInventory(cls);
                            }
                            _bot.Inventory.EquipItem(cls);
                            Thread.Sleep(500);

                            if (_scriptManager.ScriptRunning || _bot.Skills.TimerRunning)
                            {
                                ISkadiModule? skadiMod = SkadiModuleLoader.TryLoad();
                                if (skadiMod is not null && skadiMod.TryResolveNamedSkillPreset(skillPreset, out var namedPreset, out var namedMode))
                                {
                                    if (namedMode.HasValue)
                                        _bot.Skills.StartAdvanced(cls, autoEquip: false, useMode: namedMode.Value);
                                    else if (namedPreset is not null)
                                        _bot.Skills.StartAdvanced(namedPreset.Skills, namedPreset.Timeout, namedPreset.UseMode);
                                }
                                else if (skadiMod is not null && skadiMod.TryGetOptimizedClassSkillPreset(cls, out var auraPreset) && auraPreset is not null)
                                {
                                    _bot.Skills.StartAdvanced(auraPreset.Skills, auraPreset.Timeout, auraPreset.UseMode);
                                }
                                else
                                {
                                    _bot.Skills.StartAdvanced(cls, autoEquip: false);
                                }
                            }
                        }
                        catch { }
                    });
                }
                return "{\"ok\":true}";
            }

            case "openWindow":
            {
                string key = root.TryGetProperty("key", out var kEl) ? (kEl.GetString() ?? "") : "";
                if (!string.IsNullOrWhiteSpace(key))
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        try
                        {
                            if (string.Equals(key, "BotWindow", StringComparison.OrdinalIgnoreCase))
                            {
                                _windowService.ShowWindow<BotWindowViewModel>();
                            }
                            else if (string.Equals(key, "Auto", StringComparison.OrdinalIgnoreCase))
                            {
                                _windowService.ShowWindow<AutoViewModel>(420, 360);
                            }
                            else if (string.Equals(key, "Jump", StringComparison.OrdinalIgnoreCase))
                            {
                                _windowService.ShowWindow<JumpViewModel>(340, 0);
                            }
                            else
                            {
                                _windowService.ShowManagedWindow(key);
                            }
                        }
                        catch (Exception ex)
                        {
                            Trace.WriteLine($"[MacTabBackendHost] openWindow '{key}' failed: {ex}");
                        }
                    }, DispatcherPriority.Send);
                }
                return "{\"ok\":true}";
            }

            case "openPlugin":
            {
                string name = root.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        var btn = _pluginHelper.MenuButtons.FirstOrDefault(b =>
                            string.Equals(b.Header, name, StringComparison.OrdinalIgnoreCase));
                        if (btn?.Command is not null && btn.Command.CanExecute(null))
                        {
                            btn.Command.Execute(null);
                        }
                        else
                        {
                            _windowService.ShowManagedWindow("Plugins");
                        }
                    }
                    catch (Exception ex)
                    {
                        Trace.WriteLine($"[MacTabBackendHost] openPlugin '{name}' failed: {ex}");
                    }
                }, DispatcherPriority.Send);
                return "{\"ok\":true}";
            }

            case "openBank":
                _ = Task.Run(() => { try { _bot.Bank.Open(); } catch { } });
                return "{\"ok\":true}";

            case "syncBounds":
            {
                int x = root.TryGetProperty("x", out var xEl) ? xEl.GetInt32() : 0;
                int y = root.TryGetProperty("y", out var yEl) ? yEl.GetInt32() : 0;
                int w = root.TryGetProperty("width", out var wEl) ? wEl.GetInt32() : 960;
                int h = root.TryGetProperty("height", out var hEl) ? hEl.GetInt32() : 540;
                bool visible = root.TryGetProperty("visible", out var vEl) && vEl.GetBoolean() && !_options.AbyssalMode;
                bool raise = root.TryGetProperty("raise", out var rEl) && rEl.GetBoolean();
                long hostWindowNumber = root.TryGetProperty("hostWindowNumber", out var hwEl) ? hwEl.GetInt64() : 0;
                double scale = root.TryGetProperty("scale", out var scEl) ? scEl.GetDouble() : 0;

                if (_flash is FlashUtil macFlash)
                {
                    macFlash.SyncHostWindow(x, y, w, h, visible, raise, hostWindowNumber, scale);
                }

                if (_isFlashLoaded && _lastSyncedVisible != visible)
                {
                    _lastSyncedVisible = visible;
                    ApplyAdaptiveFps(visible);
                    if (visible)
                        EnforceCenteredStageAlignment();
                }
                return "{\"ok\":true}";
            }

            case "setSameRoom":
            {
                bool enabled = root.TryGetProperty("enabled", out var eEl) && eEl.GetBoolean();
                int roomNumber = root.TryGetProperty("roomNumber", out var rEl) ? rEl.GetInt32() : 0;
                if (enabled && roomNumber > 0)
                {
                    Skua.Core.Scripts.ScriptMap.LockedRoomNumber = roomNumber;
                    try
                    {
                        _options.PrivateRooms = true;
                        _options.PrivateNumber = roomNumber;
                    }
                    catch { }
                }
                else
                {
                    Skua.Core.Scripts.ScriptMap.LockedRoomNumber = 0;
                }
                return "{\"ok\":true}";
            }

            case "getEquipment":
            {
                var items = new List<object>();
                try
                {
                    if (_isFlashLoaded && _bot.Player.LoggedIn)
                    {
                        void AddItems(IEnumerable<Skua.Core.Models.Items.InventoryItem>? source)
                        {
                            if (source is null) return;
                            foreach (var it in source)
                            {
                                if (string.IsNullOrWhiteSpace(it.Name)) continue;
                                if (it.EnhancementPatternID <= 0 && it.ProcID <= 0) continue;
                                items.Add(new
                                {
                                    name = it.Name,
                                    itemGroup = it.ItemGroup ?? string.Empty,
                                    category = it.CategoryString ?? string.Empty,
                                    enhPatternId = it.EnhancementPatternID,
                                    procId = it.ProcID,
                                    enhLevel = it.EnhancementLevel,
                                    equipped = it.Equipped
                                });
                            }
                        }

                        AddItems(_bot.Inventory.Items);
                        if (_bot.Bank.Loaded)
                            AddItems(_bot.Bank.Items);
                    }
                }
                catch { }

                return JsonSerializer.Serialize(new { ok = true, items });
            }

            case "setAbyssal":
            case "setHeadless":
            {
                bool enabled = root.TryGetProperty("value", out var vEl) && vEl.GetBoolean();
                if (_options.AbyssalMode != enabled)
                    _options.AbyssalMode = enabled; // PropertyChanged triggers ApplyAbyssalMode once
                else
                    ApplyAbyssalMode(enabled);
                return "{\"ok\":true}";
            }

            case "setLagKiller":
            {
                bool enabled = root.TryGetProperty("value", out var vEl) && vEl.GetBoolean();
                _ = Task.Run(() => { try { _options.LagKiller = enabled; } catch { } });
                return "{\"ok\":true}";
            }

            case "setDisableFx":
            {
                bool enabled = root.TryGetProperty("value", out var vEl) && vEl.GetBoolean();
                _ = Task.Run(() => { try { _options.DisableFX = enabled; } catch { } });
                return "{\"ok\":true}";
            }

            case "setHidePlayers":
            {
                bool enabled = root.TryGetProperty("value", out var vEl) && vEl.GetBoolean();
                _ = Task.Run(() => { try { _options.HidePlayers = enabled; } catch { } });
                return "{\"ok\":true}";
            }

            case "startScript":
            {
                bool silent = root.TryGetProperty("silentConfig", out var scEl) && scEl.GetBoolean();
                _launcherAutopilot?.Stop(preserveForExternalOwner: true);

                CancellationTokenSource startCts = new();
                CancellationTokenSource? prevCts = Interlocked.Exchange(ref _startScriptCts, startCts);
                try { prevCts?.Cancel(); prevCts?.Dispose(); } catch { }
                CancellationToken startCt = startCts.Token;

                _ = Task.Run(async () =>
                {
                    bool elevatedSilent = silent && _flash is not ISkadiRawTcpFlash;
                    if (elevatedSilent)
                    {
                        Interlocked.Increment(ref _silentStartCount);
                        _scriptManager.SilentConfig = true;
                    }
                    else if (_flash is ISkadiRawTcpFlash)
                    {
                        _scriptManager.SilentConfig = true;
                    }
                    try
                    {
                        for (int attempt = 0; attempt < 3; attempt++)
                        {
                            if (startCt.IsCancellationRequested || _scriptManager.ScriptRunning || string.IsNullOrWhiteSpace(_scriptManager.LoadedScript))
                                break;

                            Exception? ex = await _scriptManager.StartScript();
                            if (startCt.IsCancellationRequested || ex is null || _scriptManager.ScriptRunning)
                                break;

                            if (attempt < 2)
                            {
                                await Task.Delay(1200, startCt);
                            }
                            else
                            {
                                _bot.Log($"[StartScript] Failed to start after retries: {ex.Message}");
                            }
                        }
                        if (!startCt.IsCancellationRequested && _isFlashLoaded && _lastSyncedVisible == false)
                            ApplyAdaptiveFps(visible: false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception ex)
                    {
                        try { _bot.Log($"[StartScript] Error: {ex.Message}"); } catch { }
                    }
                    finally
                    {
                        if (elevatedSilent && Interlocked.Decrement(ref _silentStartCount) == 0)
                            _scriptManager.SilentConfig = false;
                    }
                });
                return "{\"ok\":true}";
            }

            case "stopScript":
            {
                CancellationTokenSource? prevStart = Interlocked.Exchange(ref _startScriptCts, null);
                try { prevStart?.Cancel(); prevStart?.Dispose(); } catch { }
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await _scriptManager.StopScript();
                        if (_isFlashLoaded && _lastSyncedVisible == false)
                            ApplyAdaptiveFps(visible: false);
                    }
                    catch { }
                });
                return "{\"ok\":true}";
            }

            case "loadScript":
            {
                string? path = root.TryGetProperty("path", out var pEl) ? pEl.GetString() : null;
                if (!string.IsNullOrWhiteSpace(path))
                    _scriptManager.SetLoadedScript(path);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    try
                    {
                        var loader = Ioc.Default.GetRequiredService<ScriptLoaderViewModel>();
                        loader.LoadScript(path);
                    }
                    catch { }
                });
                return "{\"ok\":true}";
            }

            case "startScheduler":
            {
                string? playlistJson = root.TryGetProperty("playlist", out var plEl) ? plEl.GetString() : null;
                var resolvedItems = new List<(string path, string name, Guid id)>();
                if (!string.IsNullOrWhiteSpace(playlistJson) && playlistJson.TrimStart().StartsWith('['))
                {
                    try
                    {
                        using JsonDocument pDoc = JsonDocument.Parse(playlistJson);
                        if (pDoc.RootElement.ValueKind == JsonValueKind.Array)
                        {
                            foreach (JsonElement el in pDoc.RootElement.EnumerateArray())
                            {
                                string rawPath = string.Empty;
                                string rawName = string.Empty;
                                Guid id = Guid.NewGuid();
                                if (el.ValueKind == JsonValueKind.String)
                                {
                                    rawPath = el.GetString() ?? string.Empty;
                                }
                                else if (el.ValueKind == JsonValueKind.Object)
                                {
                                    if (el.TryGetProperty("Path", out var pProp) || el.TryGetProperty("path", out pProp))
                                        rawPath = pProp.GetString() ?? string.Empty;
                                    if (el.TryGetProperty("Name", out var nProp) || el.TryGetProperty("name", out nProp))
                                        rawName = nProp.GetString() ?? string.Empty;
                                    if ((el.TryGetProperty("Id", out var idProp) || el.TryGetProperty("id", out idProp))
                                        && Guid.TryParse(idProp.GetString(), out Guid parsedId))
                                        id = parsedId;
                                }

                                if (!string.IsNullOrWhiteSpace(rawPath))
                                {
                                    if (string.IsNullOrWhiteSpace(rawName))
                                        rawName = Path.GetFileName(rawPath);
                                    resolvedItems.Add((rawPath, rawName, id));
                                }
                            }
                        }
                    }
                    catch { }
                }

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    try
                    {
                        var scheduler = Ioc.Default.GetRequiredService<Skua.Shared.Avalonia.ViewModels.ScriptSchedulerViewModel>();
                        scheduler.ScriptQueue.Clear();
                        foreach (var (p, n, id) in resolvedItems)
                        {
                            var vm = new Skua.Shared.Avalonia.ViewModels.ScriptItemViewModel(p) { Id = id };
                            if (!string.IsNullOrEmpty(n)) vm.Name = n;
                            scheduler.ScriptQueue.Add(vm);
                        }

                        if (scheduler.ScriptQueue.Count > 0 && !scheduler.IsRunningQueue
                            && scheduler.StartQueueCommand.CanExecute(null))
                        {
                            scheduler.StartQueueCommand.Execute(null);
                        }
                    }
                    catch (Exception ex)
                    {
                        Trace.WriteLine($"[MacTabBackendHost] startScheduler failed: {ex}");
                    }
                });
                return "{\"ok\":true}";
            }

            case "stopScheduler":
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    try
                    {
                        var scheduler = Ioc.Default.GetRequiredService<Skua.Shared.Avalonia.ViewModels.ScriptSchedulerViewModel>();
                        if (scheduler.StopQueueCommand.CanExecute(null))
                            scheduler.StopQueueCommand.Execute(null);
                    }
                    catch (Exception ex)
                    {
                        Trace.WriteLine($"[MacTabBackendHost] stopScheduler failed: {ex}");
                    }
                });
                return "{\"ok\":true}";

            case "syncSkadiSkillContext":
            {
                bool skadiOpen = root.TryGetProperty("skadiOpen", out var soEl) && soEl.GetBoolean();
                string skillPreset = root.TryGetProperty("skillPreset", out var spEl) ? (spEl.GetString() ?? string.Empty) : string.Empty;
                _launcherAutopilot?.UpdateSkadiSkillContext(skadiOpen, skillPreset);
                return "{\"ok\":true}";
            }

            case "toggleAutoAttack":
            {
                bool hasSkadiCtx = root.TryGetProperty("skadiOpen", out var soEl);
                bool skadiOpen = hasSkadiCtx && soEl.GetBoolean();
                string skillPreset = root.TryGetProperty("skillPreset", out var spEl) ? (spEl.GetString() ?? string.Empty) : string.Empty;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        if (_launcherAutopilot is not null)
                        {
                            if (hasSkadiCtx)
                                _launcherAutopilot.UpdateSkadiSkillContext(skadiOpen, skillPreset);
                            var legacyAuto = Ioc.Default.GetService<IScriptAuto>();
                            if (legacyAuto is { IsRunning: true })
                            {
                                await legacyAuto.StopAsync().ConfigureAwait(false);
                                return;
                            }
                            _launcherAutopilot.Toggle();
                        }
                        else
                        {
                            var auto = Ioc.Default.GetRequiredService<IScriptAuto>();
                            if (auto.IsRunning) await auto.StopAsync().ConfigureAwait(false);
                            else auto.StartAutoAttack();
                        }
                    }
                    catch { }
                });
                return "{\"ok\":true}";
            }

            case "toggleAutoHunt":
                _ = Task.Run(async () =>
                {
                    try
                    {
                        _launcherAutopilot?.Stop(preserveForExternalOwner: true);
                        var auto = Ioc.Default.GetRequiredService<IScriptAuto>();
                        if (auto.IsRunning) await auto.StopAsync().ConfigureAwait(false);
                        else auto.StartAutoHunt();
                    }
                    catch { }
                });
                return "{\"ok\":true}";

            case "jumpMap":
            {
                string map = root.TryGetProperty("map", out var mEl) ? (mEl.GetString() ?? "") : "";
                if (!string.IsNullOrWhiteSpace(map))
                {
                    _ = Task.Run(() => { try { _bot.Map.Join(map); } catch { } });
                }
                return "{\"ok\":true}";
            }

            case "login":
                _ = Task.Run(() =>
                {
                    try
                    {
                        string server = string.IsNullOrWhiteSpace(_bot.Servers.LastName) ? "Twilly" : _bot.Servers.LastName;
                        _bot.Servers.EnsureRelogin(server);
                    }
                    catch { }
                });
                return "{\"ok\":true}";

            case "logout":
                _ = Task.Run(() => { try { _bot.Servers.Logout(); } catch { } });
                return "{\"ok\":true}";

            case "shutdown":
                _ = Task.Run(async () =>
                {
                    DeleteTabIdentityFile();
                    try { _cts?.Cancel(); } catch { }
                    try { _launcherAutopilot?.Stop(preserveForExternalOwner: false); } catch { }
                    try { _skadiAssist?.Dispose(); } catch { }
                    try { await _scriptManager.StopScript(); } catch { }
                    try { _flash.Dispose(); } catch { }
                    Environment.Exit(0);
                });
                return "{\"ok\":true}";

            default:
                return "{\"ok\":false,\"error\":\"Unknown command\"}";
        }
    }

    private async Task HandleSurfaceChannelAsync(StreamReader reader, StreamWriter writer, CancellationToken ct)
    {
        if (_flash is not FlashUtil macFlash)
            return;

        var frameChannel = System.Threading.Channels.Channel.CreateBounded<(uint Sid, int W, int H)>(
            new System.Threading.Channels.BoundedChannelOptions(2)
            {
                FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            });

        void OnSurfaceFrame(uint sid, int w, int h)
        {
            frameChannel.Writer.TryWrite((sid, w, h));
        }

        using CancellationTokenSource channelCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CancellationToken chCt = channelCts.Token;

        macFlash.SurfaceFrameReady += OnSurfaceFrame;
        try
        {
            await writer.WriteLineAsync("{\"ok\":true,\"channel\":\"surface\"}").ConfigureAwait(false);

            Task writeTask = Task.Run(async () =>
            {
                try
                {
                    await foreach (var (sid, w, h) in frameChannel.Reader.ReadAllAsync(chCt).ConfigureAwait(false))
                    {
                        await writer.WriteLineAsync($"{{\"sid\":{sid},\"w\":{w},\"h\":{h}}}").ConfigureAwait(false);
                    }
                }
                catch { }
            }, chCt);

            while (!chCt.IsCancellationRequested)
            {
                string? inputLine;
                try
                {
                    inputLine = await reader.ReadLineAsync(chCt).ConfigureAwait(false);
                }
                catch
                {
                    break;
                }
                if (inputLine is null)
                    break;
                if (!string.IsNullOrWhiteSpace(inputLine))
                    macFlash.SendRuffleRawInput(inputLine);
            }

            channelCts.Cancel();
            frameChannel.Writer.TryComplete();
            try { await writeTask.ConfigureAwait(false); } catch { }
        }
        finally
        {
            macFlash.SurfaceFrameReady -= OnSurfaceFrame;
            frameChannel.Writer.TryComplete();
        }
    }

    private void ApplyAdaptiveFps(bool visible)
    {
        bool runningScript = _scriptManager.ScriptRunning;
        if (_options.AbyssalMode)
        {
            ApplyStagePerformance(1, "LOW", highPriority: false);
            return;
        }

        if (visible)
        {
            if (_lastAppliedFps > 0 && _lastAppliedFps <= 2)
            {
                int restoreFps = _preAbyssalFps > 2 ? _preAbyssalFps : (_options.SetFPS > 2 ? _options.SetFPS : 30);
                string restoreQuality = string.IsNullOrWhiteSpace(_preAbyssalQuality) ? "HIGH" : _preAbyssalQuality;
                ApplyStagePerformance(restoreFps, restoreQuality, highPriority: true);
            }
            else
            {
                ApplyMacQoS(highPriority: true);
            }
            return;
        }

        ApplyMacQoS(highPriority: runningScript);
    }

    private void ApplyStagePerformance(int targetFps, string targetQuality, bool highPriority)
    {
        if (_lastAppliedFps == targetFps && string.Equals(_lastAppliedQuality, targetQuality, StringComparison.OrdinalIgnoreCase))
            return;
        _lastAppliedFps = targetFps;
        _lastAppliedQuality = targetQuality;
        long seq = Interlocked.Increment(ref _stagePerfSeq);

        ApplyMacQoS(highPriority);
        _ = Task.Run(() =>
        {
            try
            {
                if (Volatile.Read(ref _stagePerfSeq) != seq)
                    return;
                _bot.Flash?.SetGameObject("stage.frameRate", targetFps);
                if (Volatile.Read(ref _stagePerfSeq) != seq)
                    return;
                _bot.Flash?.SetGameObject("stage.quality", targetQuality);
            }
            catch { }
        });
    }

    private string ResolveCurrentServerName()
    {
        try
        {
            if (_flash is ISkadiRawTcpFlash rt && !string.IsNullOrWhiteSpace(rt.ActiveServerName))
                return rt.ActiveServerName.Trim();

            string? direct = _bot.Flash?.GetGameObject<string>("objServerInfo.sName");
            if (IsValidServerName(direct))
                return direct!.Trim();

            string? fromWorld = _bot.Flash?.GetGameObject<string>("world.objServerInfo.sName");
            if (IsValidServerName(fromWorld))
                return fromWorld!.Trim();

            string? fromRoot = _bot.Flash?.GetGameObject<string>("world.rootClass.objServerInfo.sName");
            if (IsValidServerName(fromRoot))
                return fromRoot!.Trim();

            if (!string.IsNullOrWhiteSpace(_bot.Servers.LastName))
                return _bot.Servers.LastName.Trim();

            string? ip = _bot.Flash?.GetGameObjectStatic<string>("serverIP");
            if (!string.IsNullOrWhiteSpace(ip) && _bot.Servers.CachedServers is { Count: > 0 } servers)
            {
                var matches = servers.Where(s =>
                    !string.IsNullOrWhiteSpace(s.Name) &&
                    string.Equals(s.IP, ip.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count == 1)
                    return matches[0].Name.Trim();
            }
        }
        catch { }

        return string.Empty;
    }

    private static bool IsValidServerName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        string trimmed = name.Trim();
        return !trimmed.Equals("null", StringComparison.OrdinalIgnoreCase)
            && !trimmed.Equals("undefined", StringComparison.OrdinalIgnoreCase)
            && !trimmed.Contains("objServerInfo", StringComparison.OrdinalIgnoreCase);
    }

    private static void WriteTabIdentityFile(string username)
    {
        try
        {
            string dir = Path.Combine(Path.GetTempPath(), "MacSkuaTabs");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, $"{Environment.ProcessId}.txt"), username);
        }
        catch { }
    }

    private static void DeleteTabIdentityFile()
    {
        try
        {
            string path = Path.Combine(Path.GetTempPath(), "MacSkuaTabs", $"{Environment.ProcessId}.txt");
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }

    private async Task WatchParentProcessAsync(int hostPid, CancellationToken ct)
    {
        try
        {
            using Process parent = Process.GetProcessById(hostPid);
            while (!ct.IsCancellationRequested && !parent.HasExited)
            {
                await Task.Delay(1000, ct).ConfigureAwait(false);
            }
        }
        catch { }

        if (ct.IsCancellationRequested)
            return;

        DeleteTabIdentityFile();
        try { _flash.Dispose(); } catch { }
        Environment.Exit(0);
    }

    public void Dispose()
    {
        DeleteTabIdentityFile();
        _flash.FlashCall -= OnFlashCall;
        if (_options is System.ComponentModel.INotifyPropertyChanged notifyOptions && _optionsPropertyChangedHandler is not null)
        {
            notifyOptions.PropertyChanged -= _optionsPropertyChangedHandler;
            _optionsPropertyChangedHandler = null;
        }
        if (_flash is FlashUtil macFlash)
        {
            macFlash.HostKeyDown -= OnHostKeyDown;
            macFlash.HostProcessCrashed -= OnHostProcessCrashed;
        }
        else if (_flash is ISkadiRawTcpFlash rawFlash)
        {
            rawFlash.LogEmitted -= EnqueueRawTcpLog;
        }
        StrongReferenceMessenger.Default.UnregisterAll(this);
        WeakReferenceMessenger.Default.UnregisterAll(this);
        try { _skadiAssist?.Dispose(); } catch { }
        try { _launcherAutopilot?.Dispose(); } catch { }
        CancellationTokenSource? startCts = Interlocked.Exchange(ref _startScriptCts, null);
        try { startCts?.Cancel(); } catch { }
        try { startCts?.Dispose(); } catch { }
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _flash.Dispose(); } catch { }
        try { _startup.Dispose(); } catch { }
        try { _cts?.Dispose(); } catch { }
        try { _abyssalGate.Dispose(); } catch { }
    }
}
#endif
