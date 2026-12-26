#if !IS_WINDOWS
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Messaging;
using Skua.App.Avalonia.Flash;
using Skua.App.Avalonia.Models;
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

/// <summary>
/// Headless per-tab backend process on macOS. Runs the full Skua engine, scripts, plugins,
/// remote control, and OSR Flash host with zero extra OS windows; exposes a local JSON/TCP
/// command channel to the single MacTabbedHostWindow.
/// </summary>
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
    private int _preAbyssalFps = 30;
    private string _preAbyssalQuality = "HIGH";
    private long _stagePerfSeq;
    private string _cachedUsername = string.Empty;
    private string _cachedClassName = string.Empty;
    private string _cachedMap = string.Empty;
    private string _cachedFullMap = string.Empty;
    private DateTime _lastSlowStatusPollUtc = DateTime.MinValue;
    private readonly ConcurrentQueue<string> _rawTcpLogs = new();
    private readonly ConcurrentQueue<(string Action, int QuestId)> _pendingQuestEvents = new();
    private SkadiAssistEngine? _skadiAssist;

    public MacTabBackendHost(int controlPort, int hostPid)
    {
        _controlPort = controlPort;
        _hostPid = hostPid;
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
    private const uint QosUtility = 0x11;

    /// <summary>
    /// Tunes Apple Silicon QoS & nice priority: active visible tabs stay on P-cores (USER_INTERACTIVE),
    /// while hidden or headless background tabs step down to E-cores (UTILITY) to reduce heat and RAM/CPU load.
    /// </summary>
    private void ApplyMacQoS(bool highPriority)
    {
        if (!OperatingSystem.IsMacOS())
            return;
        try
        {
            // Use reversible Apple Silicon pthread QoS (P-cores vs E-cores) only.
            // Do NOT call setpriority(PRIO_PROCESS, ..., +8) on macOS: non-root processes
            // cannot lower nice back to 0 (EACCES), permanently throttling the tab after one focus switch.
            uint qos = highPriority ? QosUserInteractive : QosUtility;
            Dispatcher.UIThread.Post(() =>
            {
                try { MacSetThreadQoS(qos, 0); } catch { }
            }, DispatcherPriority.Background);
            if (_flash is FlashUtil macFlash)
                macFlash.SetHostProcessPriority(highPriority);
        }
        catch { }
    }

    /// <summary>
    /// Switches this macOS background tab process to NSApplicationActivationPolicyAccessory (1)
    /// so it never spawns duplicate icons in the macOS Dock while still allowing tool windows to open.
    /// </summary>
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
            // 1 = NSApplicationActivationPolicyAccessory (no Dock icon, can still show windows)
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
            notifyOptions.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(IScriptOption.AbyssalMode))
                {
                    ApplyAbyssalMode(_options.AbyssalMode);
                }
            };
        }

        if (_flash is FlashUtil macFlash)
        {
            macFlash.UseOsrMode = false;
            macFlash.HostKeyDown += OnHostKeyDown;
            ApplyMacQoS(highPriority: true);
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
        }
        else if (_flash is RawTcpFlashUtil rawFlash)
        {
            // SKADI Raw TCP mode: zero Flash/Ruffle/GPU, run on Apple Silicon E-cores to keep fan silent!
            ApplyMacQoS(highPriority: false);
            OptionContainer.SuppressDialogs = true;
            _scriptManager.SilentConfig = true;
            _skadiAssist = new SkadiAssistEngine(_bot, _scriptManager, rawFlash, EnqueueRawTcpLog);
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
            if (_flash is RawTcpFlashUtil)
                return;
            try
            {
                _flash.Call("setGameObject", "stage.scaleMode", "showAll");
                Skua.App.Avalonia.AppStartup.Options.StartPlayerSettingsSync();
                if (_options.AbyssalMode)
                    ApplyAbyssalMode(true);
                else
                    ApplyMacQoS(highPriority: _lastSyncedVisible != false);
            }
            catch { }
        }
    }

    private void EnqueueRawTcpLog(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;
        _rawTcpLogs.Enqueue(line);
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
        // Do not intercept macOS system Cmd shortcuts (Cmd+C, Cmd+V, Cmd+Q, etc.)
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

        if (enabled)
        {
            _ = Task.Run(() =>
            {
                try
                {
                    if (_lastSyncedVisible != false)
                    {
                        int curFps = _bot.Flash?.GetGameObject<int>("stage.frameRate") ?? 0;
                        if (curFps > 2 && curFps <= 60) _preAbyssalFps = curFps;
                        else if (_options.SetFPS > 2 && _options.SetFPS <= 60) _preAbyssalFps = _options.SetFPS;
                        string? curQ = _bot.Flash?.GetGameObject<string>("stage.quality");
                        if (!string.IsNullOrWhiteSpace(curQ) && !curQ.Equals("LOW", StringComparison.OrdinalIgnoreCase))
                            _preAbyssalQuality = curQ;
                    }
                }
                catch { }
                ApplyStagePerformance(1, "LOW", highPriority: false);
                // Abyssal (#2): aggressively reclaim unused managed heap on entering Abyssal mode.
                GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
            });
        }
        else
        {
            bool visible = _lastSyncedVisible != false;
            ApplyAdaptiveFps(visible);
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

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        using (NetworkStream stream = client.GetStream())
        using (StreamReader reader = new(stream, Encoding.UTF8))
        using (StreamWriter writer = new(stream, new UTF8Encoding(false)) { AutoFlush = true })
        {
            try
            {
                string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(line))
                    return;

                string responseJson = await ProcessCommandAsync(line).ConfigureAwait(false);
                await writer.WriteLineAsync(responseJson).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                try
                {
                    await writer.WriteLineAsync(JsonSerializer.Serialize(new { ok = false, error = ex.Message })).ConfigureAwait(false);
                }
                catch { }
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
                int osrPort = _flash is FlashUtil macFlash ? macFlash.OsrPort : 0;
                bool loggedIn = false;
                string username = _cachedUsername;
                string map = string.Empty;
                string fullMap = string.Empty;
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
                                    // Read lightweight strClassName directly instead of _bot.Player.CurrentClass
                                    // (which serializes the entire world.myAvatar.items inventory over Flash every poll).
                                    _cachedClassName = _bot.Flash.GetGameObject<string>("world.myAvatar.objData.strClassName") ?? _cachedClassName;
                                }
                                map = _cachedMap;
                                fullMap = _cachedFullMap;
                            }
                        }
                        else
                        {
                            _cachedUsername = string.Empty;
                            _cachedClassName = string.Empty;
                            _cachedMap = string.Empty;
                            _cachedFullMap = string.Empty;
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
                    : _flash is RawTcpFlashUtil ? "RawTCP"
                    : "Flash";

                List<object>? questEvents = null;
                while (_pendingQuestEvents.TryDequeue(out var qev))
                {
                    questEvents ??= new List<object>();
                    questEvents.Add(new { action = qev.Action, id = qev.QuestId });
                }

                return JsonSerializer.Serialize(new
                {
                    ok = true,
                    pid = Environment.ProcessId,
                    osrPort,
                    backend = backendName,
                    loaded = _isFlashLoaded,
                    loggedIn,
                    username,
                    map,
                    fullMap,
                    hp,
                    maxHp,
                    mp,
                    maxMp,
                    gcMb = Math.Round(GC.GetTotalMemory(false) / (1024.0 * 1024.0), 1),
                    scriptRunning = _scriptManager.ScriptRunning,
                    scriptName = Path.GetFileName(_scriptManager.LoadedScript ?? string.Empty),
                    className = loggedIn ? _cachedClassName : string.Empty,
                    assistRunning = _skadiAssist?.IsAssistRunning ?? false,
                    assistOwner = _skadiAssist?.CurrentOwner.ToString() ?? "Idle",
                    hasToolWindow = (_windowService as WindowService)?.HasVisibleWindows ?? false,
                    abyssal = _options.AbyssalMode,
                    lagKiller = _options.LagKiller,
                    disableFx = _options.DisableFX,
                    hidePlayers = _options.HidePlayers,
                    autoRunning = Ioc.Default.GetService<IScriptAuto>()?.IsRunning ?? false,
                    plugins = pluginNames,
                    questEvents = questEvents ?? (object)Array.Empty<object>()
                });
            }

            case "rawTcpConnect":
            {
                if (_flash is not RawTcpFlashUtil rawFlash)
                    return "{\"ok\":false,\"error\":\"Not a RawTCP backend\"}";

                string user = root.TryGetProperty("username", out var uEl) ? (uEl.GetString() ?? "") : "";
                string pass = root.TryGetProperty("password", out var pEl) ? (pEl.GetString() ?? "") : "";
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

                return JsonSerializer.Serialize(new { ok, message = msg, username = rawFlash.ActiveUsername });
            }

            case "rawTcpDrainLogs":
            {
                List<string> lines = new();
                while (_rawTcpLogs.TryDequeue(out string? l))
                    lines.Add(l);
                return JsonSerializer.Serialize(new { ok = true, lines });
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
                SkadiMode mode = Enum.TryParse<SkadiMode>(modeStr, ignoreCase: true, out var parsed)
                    ? parsed
                    : SkadiMode.Bot;
                _skadiAssist.SetMode(mode);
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

            case "skadiUpdateAssistConfig":
            {
                if (_skadiAssist is null)
                    return "{\"ok\":false,\"error\":\"Not a RawTCP backend\"}";
                if (root.TryGetProperty("config", out var cfgEl))
                {
                    SkadiAssistConfigPayload? payload = JsonSerializer.Deserialize<SkadiAssistConfigPayload>(
                        cfgEl.GetRawText(),
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (payload is not null)
                        _skadiAssist.UpdateConfig(payload);
                }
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
                if (_flash is RawTcpFlashUtil rawFlashEquip)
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

                            // Apply the optimized aura skill set (or user's chosen skill preset) for the newly equipped class.
                            if (_scriptManager.ScriptRunning || _bot.Skills.TimerRunning)
                            {
                                if (SkadiAuraSkillCatalog.TryResolveNamedPreset(skillPreset, out var namedPreset, out var namedMode))
                                {
                                    if (namedMode.HasValue)
                                        _bot.Skills.StartAdvanced(cls, autoEquip: false, useMode: namedMode.Value);
                                    else
                                        _bot.Skills.StartAdvanced(namedPreset.Skills, namedPreset.Timeout, namedPreset.UseMode);
                                }
                                else if (SkadiAuraSkillCatalog.TryGetOptimizedForClass(cls, out var auraPreset))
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

                if (_flash is FlashUtil macFlash)
                {
                    macFlash.SyncHostWindow(x, y, w, h, visible, raise, hostWindowNumber);
                }

                if (_isFlashLoaded && _lastSyncedVisible != visible)
                {
                    _lastSyncedVisible = visible;
                    ApplyAdaptiveFps(visible);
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
                _options.AbyssalMode = enabled;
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
                _ = Task.Run(async () =>
                {
                    bool prevSilent = _scriptManager.SilentConfig;
                    try
                    {
                        if (silent || _flash is RawTcpFlashUtil)
                            _scriptManager.SilentConfig = true;
                        for (int attempt = 0; attempt < 3; attempt++)
                        {
                            if (_scriptManager.ScriptRunning || string.IsNullOrWhiteSpace(_scriptManager.LoadedScript))
                                break;

                            Exception? ex = await _scriptManager.StartScript();
                            if (ex is null || _scriptManager.ScriptRunning)
                                break;

                            if (attempt < 2)
                            {
                                // Transient race when multiple tabs compile the same script into Cached-Scripts simultaneously.
                                await Task.Delay(1200);
                            }
                            else
                            {
                                _bot.Log($"[StartScript] Failed to start after retries: {ex.Message}");
                            }
                        }
                        if (_isFlashLoaded && _lastSyncedVisible == false)
                            ApplyAdaptiveFps(visible: false);
                    }
                    catch (Exception ex)
                    {
                        try { _bot.Log($"[StartScript] Error: {ex.Message}"); } catch { }
                    }
                    finally
                    {
                        if (_flash is not RawTcpFlashUtil)
                            _scriptManager.SilentConfig = prevSilent;
                    }
                });
                return "{\"ok\":true}";
            }

            case "stopScript":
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

            case "toggleAutoAttack":
                _ = Task.Run(() =>
                {
                    try
                    {
                        var auto = Ioc.Default.GetRequiredService<IScriptAuto>();
                        if (auto.IsRunning) auto.StopAsync();
                        else auto.StartAutoAttack();
                    }
                    catch { }
                });
                return "{\"ok\":true}";

            case "toggleAutoHunt":
                _ = Task.Run(() =>
                {
                    try
                    {
                        var auto = Ioc.Default.GetRequiredService<IScriptAuto>();
                        if (auto.IsRunning) auto.StopAsync();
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
                    try { await _scriptManager.StopScript(); } catch { }
                    try { _flash.Dispose(); } catch { }
                    Environment.Exit(0);
                });
                return "{\"ok\":true}";

            default:
                return "{\"ok\":false,\"error\":\"Unknown command\"}";
        }
    }

    private void ApplyAdaptiveFps(bool visible)
    {
        // Adaptive performance policy:
        // - Visible active tab: never cap/override user FPS or quality; only restore if previously in Abyssal.
        // - Unfocused / background tab (non-Abyssal): MacSkuaPlayer ALREADY skips 100% of GPU rendering &
        //   interpolation when WINDOW_VISIBLE=false (is_abyssal()). Do NOT flip stage.quality to LOW or
        //   throttle stage.frameRate to 10 on ordinary focus switches — changing stage.quality forces Ruffle
        //   to re-tessellate every vector shape in the room on focus-back, causing severe walk/animation stutter!
        // - Abyssal mode: explicitly lowers to 1 FPS + LOW quality + E-core QoS.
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

        // Hidden / unfocused (non-Abyssal): adjust Apple Silicon QoS only (P-cores if scripting, E-cores if idle).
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

        try { _flash.Dispose(); } catch { }
        Environment.Exit(0);
    }

    public void Dispose()
    {
        _flash.FlashCall -= OnFlashCall;
        try { _skadiAssist?.Dispose(); } catch { }
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _flash.Dispose(); } catch { }
        try { _startup.Dispose(); } catch { }
        try { _cts?.Dispose(); } catch { }
    }
}
#endif
