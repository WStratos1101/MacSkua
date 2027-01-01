using Skua.Core.Interfaces;
using System;
using System.Xml.Linq;

namespace Skua.App.Avalonia.Flash;

#if IS_WINDOWS
using AxShockwaveFlashObjects;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Messaging;
using Skua.Core.Flash;
using Skua.Core.Messaging;
using Skua.Core.Models;
using Skua.Core.Utils;
using System.Collections.Generic;
using System.Diagnostics;
using System.Dynamic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using global::Avalonia.Threading;

public class FlashUtil : IFlashUtil
{
    public FlashUtil(IMessenger messenger, Lazy<IScriptManager> manager)
    {
        _messenger = messenger;
        _lazyManager = manager;
    }

    private readonly IMessenger _messenger;
    private readonly Lazy<IScriptManager> _lazyManager;
    private AxShockwaveFlash? Flash;

    public event FlashCallHandler? FlashCall;
    public event Action<string, string, bool, bool, bool, bool>? HostKeyDown;

    private static byte[]? _cachedSwf;

    public static void PreloadSwf()
    {
        try
        {
            if (_cachedSwf != null)
                return;

            string swfPath = Path.Combine(AppContext.BaseDirectory, "skua.swf");
            if (File.Exists(swfPath))
                _cachedSwf = File.ReadAllBytes(swfPath);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Failed to preload skua.swf: {ex}");
        }
    }

    public void InitializeFlash()
    {
        string swfPath = Path.Combine(AppContext.BaseDirectory, "skua.swf");
        if (!File.Exists(swfPath))
        {
            MessageBox.Show(
                "Missing skua.swf. Build the AS3 client first so Skua.App.Avalonia can load the game content.",
                "Missing game content",
                MessageBoxButtons.OK,
                MessageBoxIcon.Exclamation);
            Environment.Exit(0);
            return;
        }

        try
        {
            if (!EoLHook.IsHooked)
                EoLHook.Hook();

            CleanupOldFlash();

            AxShockwaveFlash flash = new();
            flash.BeginInit();
            flash.Name = "flash";
            flash.Dock = DockStyle.Fill;
            flash.TabIndex = 0;
            flash.FlashCall += CallHandler;

            _messenger.Send<FlashChangedMessage<AxShockwaveFlash>>(new(flash));
            flash.EndInit();
            flash.WMode = "window";
            flash.ScaleMode = 0;
            flash.CtlScale = "ShowAll";
            Flash = flash;
            byte[] swf = _cachedSwf ?? File.ReadAllBytes(swfPath);
            using MemoryStream stream = new();
            using BinaryWriter writer = new(stream);
            writer.Write(8 + swf.Length);
            writer.Write(1432769894);
            writer.Write(swf.Length);
            writer.Write(swf);
            writer.Seek(0, SeekOrigin.Begin);
            flash.OcxState = new AxHost.State(stream, 1, false, null);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Flash initialization error: {ex}");
            if (MessageBox.Show($"Please, uninstall and then reinstall CleanFlash via the Gif provided \r\nDo you want view the instructional Gif?", "Clean Flash missing/installed incorrectly", MessageBoxButtons.YesNo, MessageBoxIcon.Exclamation) == DialogResult.Yes)
                Ioc.Default.GetRequiredService<IProcessService>().OpenLink("https://imgur.com/ztsLYZ1");
            Environment.Exit(0);
        }
        finally
        {
            EoLHook.Unhook();
        }
    }

    private void CleanupOldFlash()
    {
        if (Flash == null) return;

        Flash.FlashCall -= CallHandler;

        try
        {
            Flash.Stop();
        }
        catch { /* ignored */ }

        object? ocx = null;
        try
        {
            ocx = Flash.GetOcx();
        }
        catch { /* ignored */ }

        Flash.Dispose();
        Flash = null;

        if (ocx != null)
        {
            try
            {
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(ocx);
            }
            catch { /* ignored */ }
        }
    }

    private void CallHandler(object sender, _IShockwaveFlashEvents_FlashCallEvent e)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(e?.request))
                return;

            XElement el = XElement.Parse(e.request);
            string? function = el.Attribute("name")?.Value;
            if (string.IsNullOrEmpty(function))
                return;

            object[] args = el.Elements().Select(x => FromFlashXml(x)).ToArray();
            FlashCall?.Invoke(function, args);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Flash CallHandler exception: {ex.Message}");
        }
    }

    public string Call(string function, params object[] args)
    {
        return Call<string>(function, args);
    }

    public T Call<T>(string function, params object[] args)
    {
        try
        {
            object? o = Call(function, typeof(T), args);
            return o is T value ? value : GetDefaultValue<T>();
        }
        catch
        {
            return GetDefaultValue<T>();
        }
    }

    private static T GetDefaultValue<T>()
    {
        object? defaultValue = DefaultProvider.GetDefault<T>(typeof(T));
        return defaultValue is T typed ? typed : default!;
    }

    public object Call(string function, Type type, params object[] args)
    {
        if (_lazyManager.Value.ShouldExit && Thread.CurrentThread.Name == "Script Thread")
            _lazyManager.Value.ScriptCts?.Token.ThrowIfCancellationRequested();

        try
        {
            if (Flash is null)
                return DefaultProvider.GetDefault(type)!;

            StringBuilder req = new StringBuilder().Append($"<invoke name=\"{function}\" returntype=\"xml\">");
            if (args.Length > 0)
            {
                req.Append("<arguments>");
                args.ForEach(o => req.Append(ToFlashXml(o)));
                req.Append("</arguments>");
            }
            req.Append("</invoke>");

            string? result = null;
            const int maxRetries = 2;
            for (int attempt = 0; attempt <= maxRetries; attempt++)
            {
                try
                {
                    Stopwatch callTimer = Stopwatch.StartNew();
                    if (Dispatcher.UIThread.CheckAccess())
                    {
                        result = Flash.CallFunction(req.ToString());
                    }
                    else
                    {
                        result = Dispatcher.UIThread.Invoke(() => Flash?.CallFunction(req.ToString()));
                    }
                    callTimer.Stop();

                    if (callTimer.ElapsedMilliseconds >= 250)
                        Trace.WriteLine($"Slow Flash call: {function} took {callTimer.ElapsedMilliseconds} ms (attempt {attempt + 1}/{maxRetries + 1}).");

                    break;
                }
                catch (COMException comEx) when (attempt < maxRetries && IsTransientComError(comEx.HResult))
                {
                    Thread.Sleep(15 * (attempt + 1));
                }
                catch (Exception ex) when (attempt < maxRetries && IsCrossThreadOrComError(ex))
                {
                    Thread.Sleep(15 * (attempt + 1));
                }
            }

            if (string.IsNullOrWhiteSpace(result))
                return DefaultProvider.GetDefault(type)!;

            XElement el = XElement.Parse(result);
            object? rawValue = FromFlashXml(el);
            return ConvertParsedValue(rawValue, type) ?? DefaultProvider.GetDefault(type)!;
        }
        catch (Exception e)
        {
            if (function != "isKicked")
                _messenger.Send<FlashErrorMessage>(new(e, function, args));
            return DefaultProvider.GetDefault(type)!;
        }
    }

    private static object? ConvertParsedValue(object? rawValue, Type type)
    {
        if (rawValue is null)
            return DefaultProvider.GetDefault(type);

        if (type.IsInstanceOfType(rawValue))
            return rawValue;

        if (type == typeof(bool))
        {
            if (rawValue is bool b) return b;
            string s = rawValue.ToString()?.Trim() ?? string.Empty;
            if (bool.TryParse(s, out bool parsedBool)) return parsedBool;
            if (int.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out int intVal)) return intVal != 0;
            return s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1";
        }

        if (type == typeof(int))
        {
            if (rawValue is int i) return i;
            if (rawValue is IConvertible)
            {
                try { return Convert.ToInt32(rawValue, CultureInfo.InvariantCulture); } catch { }
            }
            string s = rawValue.ToString()?.Trim() ?? string.Empty;
            if (int.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out int parsedInt)) return parsedInt;
            return 0;
        }

        if (type == typeof(float))
        {
            if (rawValue is float f) return f;
            if (rawValue is IConvertible)
            {
                try { return Convert.ToSingle(rawValue, CultureInfo.InvariantCulture); } catch { }
            }
            string s = rawValue.ToString()?.Trim() ?? string.Empty;
            if (float.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out float parsedFloat)) return parsedFloat;
            return 0f;
        }

        if (type == typeof(double))
        {
            if (rawValue is double d) return d;
            if (rawValue is IConvertible)
            {
                try { return Convert.ToDouble(rawValue, CultureInfo.InvariantCulture); } catch { }
            }
            string s = rawValue.ToString()?.Trim() ?? string.Empty;
            if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out double parsedDouble)) return parsedDouble;
            return 0d;
        }

        if (type == typeof(string))
        {
            return rawValue.ToString() ?? string.Empty;
        }

        try
        {
            return Convert.ChangeType(rawValue, type, CultureInfo.InvariantCulture);
        }
        catch
        {
            return DefaultProvider.GetDefault(type);
        }
    }

    private static bool IsCrossThreadOrComError(Exception ex)
    {
        if (ex is InvalidOperationException)
            return true;
        if (ex is COMException comEx && IsTransientComError(comEx.HResult))
            return true;
        if (ex.GetType().Name == "InvalidActiveXStateException")
            return true;
        return false;
    }

    private static bool IsTransientComError(int hresult)
    {
        return hresult == unchecked((int)0x8001010A)  // RPC_E_SERVERCALL_RETRYLATER
            || hresult == unchecked((int)0x80010001)  // RPC_E_CALL_REJECTED
            || hresult == unchecked((int)0x8001010E)  // RPC_E_WRONG_THREAD
            || hresult == unchecked((int)0x80004005)  // E_FAIL
            || hresult == unchecked((int)0x800706BE); // RPC_S_CALL_FAILED
    }

    public static string ToFlashXml(object o)
    {
        switch (o)
        {
            case null:
                return "<null/>";

            case bool _:
                return $"<{o.ToString()!.ToLower()}/>";

            case double _:
            case float _:
            case long _:
            case int _:
                return $"<number>{o}</number>";

            case ExpandoObject _:
                StringBuilder sb = new StringBuilder().Append("<object>");
                foreach (KeyValuePair<string, object> kvp in (o as IDictionary<string, object>)!)
                    sb.Append($"<property id=\"{kvp.Key}\">{ToFlashXml(kvp.Value)}</property>");
                return sb.Append("</object>").ToString();

            default:
                if (o is Array)
                {
                    StringBuilder _sb = new StringBuilder().Append("<array>");
                    int k = 0;
                    foreach (object el in (o as Array)!)
                        _sb.Append($"<property id=\"{k++}\">{ToFlashXml(el)}</property>");
                    return _sb.Append("</array>").ToString();
                }
                return $"<string>{SecurityElement.Escape(o.ToString())}</string>";
        }
    }

    public object FromFlashXml(XElement el)
    {
        switch (el.Name.LocalName)
        {
            case "number":
                return int.TryParse(el.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out int i)
                    ? i
                    : float.TryParse(el.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float f)
                        ? f
                        : 0;

            case "true":
                return true;

            case "false":
                return false;

            case "null":
            case "undefined":
                return null!;

            case "array":
                return el.Elements().Select(e => FromFlashXml(e)).ToArray();

            case "object":
                dynamic d = new ExpandoObject();
                el.Elements().ForEach(e => d[e.Attribute("id")!.Value] = FromFlashXml(e.Elements().First()));
                return d;

            case "string":
                return el.Value;

            default:
                return el.Value;
        }
    }

    public IFlashObject<T> CreateFlashObject<T>(string path)
    {
        return new FlashObject<T>(Call<int>("lnkCreate", path), this);
    }

    public void Dispose()
    {
        try
        {
            CleanupOldFlash();
        }
        catch { /* ignored */ }
        finally
        {
            EoLHook.Unhook();
        }
    }
}
#else
// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
// MacSkua Native Metal Flash Bridge (MacSkuaPlayer / Ruffle)
using CommunityToolkit.Mvvm.Messaging;
using Skua.Core.Flash;
using Skua.Core.Messaging;
using Skua.Core.Models;
using Skua.Core.Utils;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Dynamic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

public class FlashUtil : IFlashUtil
{
    private readonly IMessenger _messenger;
    private readonly Lazy<IScriptManager> _lazyManager;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement?>> _pendingCalls = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private Channel<byte[]>? _controlOutbound;
    private long _nextCallId;
    private TcpListener? _ruffleListener;
    private TcpClient? _ruffleClient;
    private NetworkStream? _ruffleStream;
    private Process? _hostProcess;
    private CancellationTokenSource? _cts;
    private (int x, int y, int width, int height, bool visible, bool raise, long hostWindowNumber, double scale)? _lastWindowSync;

    public static bool UseIosurfaceMode =>
        OperatingSystem.IsMacOS()
        && !string.Equals(Environment.GetEnvironmentVariable("MACSKUA_LEGACY_OVERLAY"), "1", StringComparison.Ordinal);

    public string ActiveBackendName => UseIosurfaceMode ? "Metal-IOSurface" : "Metal";

    public FlashUtil(IMessenger messenger, Lazy<IScriptManager> manager)
    {
        _messenger = messenger;
        _lazyManager = manager;
    }

    public event FlashCallHandler? FlashCall;
    public event Action<string, string, bool, bool, bool, bool>? HostKeyDown;
    public event Action<uint, int, int>? SurfaceFrameReady;

    public static void PreloadSwf()
    {
    }

    public void SetAbyssal(bool enabled)
    {
        if (_lastWindowSync is { } s)
            SendRuffleWindowSync(s.x, s.y, s.width, s.height, !enabled && s.visible, s.hostWindowNumber, s.scale);
        else
            EnqueueRuffleCommand("macSkuaSync", new object[] { 0, 0, 960, 550, !enabled, 0, 2.0 });
    }

    public void SyncHostWindow(int x, int y, int width, int height, bool visible, bool raise = false, long hostWindowNumber = 0, double scale = 0)
    {
        double resolvedScale = scale is >= 0.5 and <= 4.0 ? scale : (_lastWindowSync?.scale ?? 2.0);
        _lastWindowSync = (x, y, width, height, visible, raise, hostWindowNumber, resolvedScale);
        SendRuffleWindowSync(x, y, width, height, visible, hostWindowNumber, resolvedScale);
    }

    private void SendRuffleWindowSync(int x, int y, int width, int height, bool visible, long hostWindowNumber, double scale)
    {
        int w = Math.Max(100, width);
        int h = Math.Max(100, height);
        EnqueueRuffleCommand("macSkuaSync", new object[] { x, y, w, h, visible, hostWindowNumber, scale });
    }

    public void SendRuffleRawInput(string jsonLine)
    {
        if (string.IsNullOrWhiteSpace(jsonLine))
            return;
        EnqueueControlMessage(Encoding.UTF8.GetBytes(jsonLine.EndsWith('\n') ? jsonLine : jsonLine + "\n"));
    }

    public void SendMugetsuSetting(string name, string value)
    {
        string line = JsonSerializer.Serialize(new { input = "mugetsu_setting", name, value }) + "\n";
        EnqueueControlMessage(Encoding.UTF8.GetBytes(line));
    }

    private string _lastMapHint = string.Empty;
    private bool? _lastBusyHint;

    public void NotifyMapState(string mapName, bool busy)
    {
        if (!OperatingSystem.IsMacOS())
            return;
        string normalized = mapName?.Trim() ?? string.Empty;
        if (string.Equals(_lastMapHint, normalized, StringComparison.OrdinalIgnoreCase) && _lastBusyHint == busy)
            return;
        _lastMapHint = normalized;
        _lastBusyHint = busy;
        try
        {
            EnqueueRuffleCommand("macSkuaMapHint", new object[] { normalized, busy });
        }
        catch { }
    }

    public void SetHostProcessPriority(bool highPriority)
    {
        if (!OperatingSystem.IsMacOS())
            return;
        try
        {
            // Switch MacSkuaPlayer thread QoS reversibly (P-cores USER_INTERACTIVE vs E-cores UTILITY).
            EnqueueRuffleCommand("macSkuaQos", new object[] { highPriority });
        }
        catch { }
    }

    private void EnqueueRuffleCommand(string name, object[] args)
    {
        long id = Interlocked.Increment(ref _nextCallId);
        string line = JsonSerializer.Serialize(new { id, name, args }) + "\n";
        EnqueueControlMessage(Encoding.UTF8.GetBytes(line));
    }

    private void EnqueueControlMessage(byte[] bytes)
    {
        _controlOutbound?.Writer.TryWrite(bytes);
    }

    private async Task ControlWriteLoopAsync(ChannelReader<byte[]> reader, CancellationToken ct)
    {
        try
        {
            await foreach (byte[] bytes in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                NetworkStream? stream = _ruffleStream;
                if (stream is null || !stream.CanWrite)
                    continue;

                bool locked = false;
                try
                {
                    using CancellationTokenSource sendCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    sendCts.CancelAfter(TimeSpan.FromSeconds(5));
                    locked = await _sendLock.WaitAsync(5000, sendCts.Token).ConfigureAwait(false);
                    if (!locked)
                        continue;

                    if (stream.CanWrite)
                    {
                        await stream.WriteAsync(bytes, 0, bytes.Length, sendCts.Token).ConfigureAwait(false);
                        await stream.FlushAsync(sendCts.Token).ConfigureAwait(false);
                    }
                }
                catch { }
                finally
                {
                    if (locked)
                        _sendLock.Release();
                }
            }
        }
        catch { }
    }

    public void InitializeFlash()
    {
        CleanupHost();

        string? swfPath = ResolveSwfPath();
        if (swfPath is null)
        {
            Console.Error.WriteLine("[MacFlashUtil] skua.swf not found.");
            return;
        }

        string? rufflePlayer = ResolveRufflePlayerPath();
        if (rufflePlayer is null)
        {
            Console.Error.WriteLine("[MacFlashUtil] Native MacSkuaPlayer binary not found.");
            return;
        }

        InitializeRuffleHost(rufflePlayer, swfPath);
    }

    private void InitializeRuffleHost(string playerPath, string swfPath)
    {
        _cts = new CancellationTokenSource();
        _controlOutbound = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        _ = Task.Run(() => ControlWriteLoopAsync(_controlOutbound.Reader, _cts.Token));

        _ruffleListener = new TcpListener(IPAddress.Loopback, 0);
        _ruffleListener.Start();
        int port = ((IPEndPoint)_ruffleListener.LocalEndpoint).Port;
        _ = Task.Run(() => RuffleAcceptLoopAsync(_ruffleListener, _cts.Token));

        EnsureDefaultMacSmoothPerformance();
        ProcessStartInfo psi = new()
        {
            FileName = playerPath,
            WorkingDirectory = Path.GetDirectoryName(playerPath) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("--skua-bridge");
        psi.ArgumentList.Add($"127.0.0.1:{port}");
        psi.ArgumentList.Add("--no-gui");
        psi.ArgumentList.Add("--scale");
        psi.ArgumentList.Add("show-all");
        psi.ArgumentList.Add("--open-url-mode");
        psi.ArgumentList.Add("allow");
        Services.MacProfileTuning tuning = Services.MacHardwareProfileService.ResolveActiveTuning();
        psi.ArgumentList.Add("--quality");
        psi.ArgumentList.Add(tuning.FlashQuality);
        if (OperatingSystem.IsMacOS()
            && string.Equals(tuning.PowerMode, "low", StringComparison.OrdinalIgnoreCase))
        {
            psi.ArgumentList.Add("--power");
            psi.ArgumentList.Add("low");
        }
        string? accountSaveDir = ResolvePerAccountSaveDirectory();
        if (!string.IsNullOrWhiteSpace(accountSaveDir))
        {
            psi.ArgumentList.Add("--save-directory");
            psi.ArgumentList.Add(accountSaveDir);
        }
        psi.ArgumentList.Add(swfPath);
        psi.Environment["MACSKUA_MAC_GLUE"] = "1";
        psi.Environment["RUFFLE_SHARP_SNAPSHOTS"] = "0";
        if (UseIosurfaceMode)
            psi.Environment["MACSKUA_IOSURFACE"] = "1";
        psi.Environment["RUFFLE_SHAPE_BUDGET"] = "1";

        Console.WriteLine($"[MacFlashUtil] Launching native MacSkuaPlayer (Metal): {playerPath} (port {port})");
        _intentionalShutdown = false;
        _hostProcess = Process.Start(psi);
        if (_hostProcess is not null)
        {
            Process launchedProc = _hostProcess;
            launchedProc.EnableRaisingEvents = true;
            launchedProc.Exited += (_, _) =>
            {
                if (!_intentionalShutdown && ReferenceEquals(_hostProcess, launchedProc))
                {
                    Console.Error.WriteLine($"[MacFlashUtil] MacSkuaPlayer (PID {launchedProc.Id}) exited unexpectedly (code={SafeExitCode(launchedProc)}).");
                    HostProcessCrashed?.Invoke();
                }
            };
            launchedProc.OutputDataReceived += (_, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                    Console.WriteLine($"[MacSkuaPlayer] {e.Data}");
            };
            launchedProc.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                    Console.Error.WriteLine($"[MacSkuaPlayer] {e.Data}");
            };
            launchedProc.BeginOutputReadLine();
            launchedProc.BeginErrorReadLine();
        }
    }

    public event Action? HostProcessCrashed;
    private volatile bool _intentionalShutdown;

    public int HostProcessId
    {
        get
        {
            try { return _hostProcess is { HasExited: false } p ? p.Id : 0; }
            catch { return 0; }
        }
    }

    public double GetHostProcessRssMb()
    {
        int pid = HostProcessId;
        if (pid <= 0)
            return 0;
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                using Process p = Process.Start(new ProcessStartInfo
                {
                    FileName = "/bin/ps",
                    ArgumentList = { "-o", "rss=", "-p", pid.ToString(CultureInfo.InvariantCulture) },
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                })!;
                string output = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(1500);
                if (long.TryParse(output, NumberStyles.Integer, CultureInfo.InvariantCulture, out long kb) && kb > 0)
                    return kb / 1024.0;
            }
            else if (_hostProcess is { HasExited: false } hp)
            {
                hp.Refresh();
                return hp.WorkingSet64 / (1024.0 * 1024.0);
            }
        }
        catch { }
        return 0;
    }

    private static int SafeExitCode(Process p)
    {
        try { return p.ExitCode; } catch { return -1; }
    }

    private static string? ResolvePerAccountSaveDirectory()
    {
        if (!OperatingSystem.IsMacOS())
            return null;
        try
        {
            string[] args = StartupSecrets.CommandLine;
            string? username = null;
            for (int i = 1; i < args.Length - 1; i++)
            {
                if (args[i] is "-u" or "--user" or "--username")
                {
                    username = args[i + 1]?.Trim();
                    break;
                }
            }
            if (string.IsNullOrWhiteSpace(username))
                return null;

            string safeUser = new string(username.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_').ToArray()).Trim('_');
            if (string.IsNullOrEmpty(safeUser))
                return null;

            string accountDir = Path.Combine(ClientFileSources.SkuaDIR, "SharedObjects", safeUser);
            bool alreadySeeded = Directory.Exists(accountDir)
                && Directory.EnumerateFiles(accountDir, "*.sol", SearchOption.AllDirectories).Any();
            Directory.CreateDirectory(accountDir);

            if (!alreadySeeded)
            {
                string legacyDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ruffle", "SharedObjects");
                if (Directory.Exists(legacyDir))
                    CopyDirectoryIfMissing(legacyDir, accountDir);
            }

            return accountDir;
        }
        catch
        {
            return null;
        }
    }

    private static void CopyDirectoryIfMissing(string sourceDir, string destDir)
    {
        try
        {
            Directory.CreateDirectory(destDir);
            foreach (string file in Directory.GetFiles(sourceDir))
            {
                string target = Path.Combine(destDir, Path.GetFileName(file));
                if (!File.Exists(target))
                    File.Copy(file, target, overwrite: false);
            }
            foreach (string subDir in Directory.GetDirectories(sourceDir))
            {
                CopyDirectoryIfMissing(subDir, Path.Combine(destDir, Path.GetFileName(subDir)));
            }
        }
        catch { }
    }

    private static void EnsureDefaultMacSmoothPerformance()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        try
        {
            bool isIntel = RuntimeInformation.ProcessArchitecture == Architecture.X64;
            string playerCfgDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacSkuaPlayer");
            string initMarker = Path.Combine(playerCfgDir, isIntel ? ".intel_x64_profile_init_v1" : ".smooth_default_init_v2");
            if (File.Exists(initMarker))
                return;

            Directory.CreateDirectory(playerCfgDir);
            string perfFile = Path.Combine(playerCfgDir, "mugetsu-performance.txt");
            string interpFile = Path.Combine(playerCfgDir, "mugetsu-interpolation.txt");

            if (isIntel)
            {
                // On Intel Macs (especially dual-core 15W U-series + non-Retina displays):
                // - Disable "balanced" downscaling so AQW stays crisp with 4x MSAA (--quality high).
                // - Disable 60fps frame interpolation (run native 24fps AQW) to cut CPU/GPU heat & fan noise by >50%.
                File.WriteAllText(perfFile, "off\n");
                File.WriteAllText(interpFile, "off\n");
            }
            else
            {
                if (!File.Exists(perfFile))
                    File.WriteAllText(perfFile, "balanced\n");
                if (!File.Exists(interpFile))
                    File.WriteAllText(interpFile, "on\n");
            }

            File.WriteAllText(initMarker, "1\n");
        }
        catch { }
    }

    private static string? ResolveRufflePlayerPath()
    {
        string? envPath = Environment.GetEnvironmentVariable("MACSKUA_PLAYER_PATH");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
            return envPath;

        foreach (string candidateDir in Services.MacBundlePaths.GetBundledSubdirectories("MacSkuaPlayer"))
        {
            string bundledPlayer = Path.Combine(candidateDir, "MacSkuaPlayer");
            if (File.Exists(bundledPlayer))
                return bundledPlayer;
        }

        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 7 && !string.IsNullOrEmpty(dir); i++)
        {
            string candidate = Path.Combine(dir, "MacSkuaPlayer", "MacSkuaPlayer");
            if (File.Exists(candidate))
                return candidate;
            dir = Directory.GetParent(dir)?.FullName;
        }
        string cwdCandidate = Path.Combine(Environment.CurrentDirectory, "MacSkuaPlayer", "MacSkuaPlayer");
        if (File.Exists(cwdCandidate))
            return cwdCandidate;
        return null;
    }

    private static string? ResolveSwfPath()
    {
        string direct = Path.Combine(AppContext.BaseDirectory, "skua.swf");
        if (File.Exists(direct))
            return direct;

        string sharedRes = Path.Combine(Services.MacBundlePaths.ResolveBundleResourcesDirectory(), "skua.swf");
        if (File.Exists(sharedRes))
            return sharedRes;

        string sharedMacOs = Path.Combine(Services.MacBundlePaths.ResolveBundleMacOsDirectory(), "skua.swf");
        if (File.Exists(sharedMacOs))
            return sharedMacOs;

        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
        {
            string candidate1 = Path.Combine(dir, "Skua.AS3", "skua", "bin", "skua.swf");
            if (File.Exists(candidate1))
                return candidate1;
            string candidate2 = Path.Combine(dir, "VibeSkua-win-Portable", "current", "skua.swf");
            if (File.Exists(candidate2))
                return candidate2;
            dir = Directory.GetParent(dir)?.FullName;
        }
        return null;
    }

    private async Task RuffleAcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        try
        {
            TcpClient client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            client.NoDelay = true;
            _ruffleClient = client;
            NetworkStream stream = client.GetStream();
            _ruffleStream = stream;

            if (_lastWindowSync is { } pendingBounds)
                SendRuffleWindowSync(pendingBounds.x, pendingBounds.y, pendingBounds.width, pendingBounds.height, pendingBounds.visible, pendingBounds.hostWindowNumber, pendingBounds.scale);

            using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 65536, leaveOpen: true);
            while (!ct.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                    break;
                if (!string.IsNullOrWhiteSpace(line))
                    HandleRuffleMessage(line);
            }
        }
        catch (Exception ex) when (ct.IsCancellationRequested || ex is OperationCanceledException || ex is ObjectDisposedException || ex is IOException || ex is SocketException)
        {
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[MacFlashUtil] RuffleAcceptLoop error: {ex}");
        }
        finally
        {
            _ruffleStream = null;
            foreach (var kvp in _pendingCalls)
            {
                if (_pendingCalls.TryRemove(kvp.Key, out var tcs))
                    tcs.TrySetResult(null);
            }
        }
    }

    private void HandleRuffleMessage(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            if (root.TryGetProperty("id", out JsonElement idEl) && idEl.TryGetInt64(out long id))
            {
                if (_pendingCalls.TryRemove(id, out var tcs))
                {
                    if (root.TryGetProperty("r", out JsonElement rEl))
                        tcs.TrySetResult(rEl.Clone());
                    else if (root.TryGetProperty("ret", out JsonElement retEl))
                        tcs.TrySetResult(retEl.Clone());
                    else
                        tcs.TrySetResult(null);
                }
                return;
            }

            if (root.TryGetProperty("ev", out JsonElement evEl))
            {
                string? name = evEl.GetString();
                if (root.TryGetProperty("rid", out JsonElement ridEl) && ridEl.TryGetInt64(out long rid))
                {
                    string reply = JsonSerializer.Serialize(new { rid, ret = (object?)null }) + "\n";
                    EnqueueControlMessage(Encoding.UTF8.GetBytes(reply));
                }

                if (string.IsNullOrEmpty(name))
                    return;

                if (name is "macSkuaKey" or "grimoireKey")
                {
                    if (root.TryGetProperty("args", out JsonElement kArgs) && kArgs.ValueKind == JsonValueKind.Array)
                    {
                        var items = kArgs.EnumerateArray().ToArray();
                        if (items.Length >= 4)
                        {
                            string keyName = items[0].GetString() ?? string.Empty;
                            bool shift = items[1].ValueKind == JsonValueKind.True;
                            bool ctrl = items[2].ValueKind == JsonValueKind.True;
                            bool alt = items[3].ValueKind == JsonValueKind.True;
                            HostKeyDown?.Invoke(keyName, string.Empty, ctrl, alt, shift, false);
                        }
                    }
                    return;
                }

                if (name == "grimoireFocused")
                    return;

                if (name == "macSurfaceFrame")
                {
                    if (root.TryGetProperty("args", out JsonElement fArgs) && fArgs.ValueKind == JsonValueKind.Array)
                    {
                        var items = fArgs.EnumerateArray().ToArray();
                        if (items.Length >= 3 &&
                            items[0].TryGetUInt32(out uint sid) &&
                            items[1].TryGetInt32(out int fw) &&
                            items[2].TryGetInt32(out int fh))
                        {
                            SurfaceFrameReady?.Invoke(sid, fw, fh);
                        }
                    }
                    return;
                }

                object[] args = Array.Empty<object>();
                if (root.TryGetProperty("args", out JsonElement argsEl) && argsEl.ValueKind == JsonValueKind.Array)
                {
                    JsonElement[] outer = argsEl.EnumerateArray().ToArray();
                    if (outer.Length == 1 && outer[0].ValueKind == JsonValueKind.Array)
                    {
                        args = outer[0].EnumerateArray().Select(e => FromJsonElement(e)!).ToArray();
                    }
                    else
                    {
                        args = outer.Select(e => FromJsonElement(e)!).ToArray();
                    }
                }

                Task.Run(() =>
                {
                    try
                    {
                        FlashCall?.Invoke(name, args);
                    }
                    catch (Exception ex)
                    {
                        Trace.WriteLine($"[MacFlashUtil] Ruffle FlashCall '{name}' error: {ex}");
                    }
                });
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[MacFlashUtil] Failed to parse Ruffle message: {ex.Message}");
        }
    }

    public string Call(string function, params object[] args)
    {
        return Call<string>(function, args);
    }

    public T Call<T>(string function, params object[] args)
    {
        try
        {
            object? o = Call(function, typeof(T), args);
            return o is T value ? value : GetDefaultValue<T>();
        }
        catch
        {
            return GetDefaultValue<T>();
        }
    }

    private static T GetDefaultValue<T>()
    {
        object? defaultValue = DefaultProvider.GetDefault<T>(typeof(T));
        return defaultValue is T typed ? typed : default!;
    }

    public object Call(string function, Type type, params object[] args)
    {
        if (_lazyManager.Value.ShouldExit && Thread.CurrentThread.Name == "Script Thread")
            _lazyManager.Value.ScriptCts?.Token.ThrowIfCancellationRequested();

        try
        {
            NetworkStream? stream = _ruffleStream;
            if (stream is null || !stream.CanWrite)
                return DefaultProvider.GetDefault(type)!;

            long rId = Interlocked.Increment(ref _nextCallId);
            TaskCompletionSource<JsonElement?> rTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingCalls[rId] = rTcs;

            try
            {
                string rPayload = JsonSerializer.Serialize(new
                {
                    id = rId,
                    name = function,
                    args = args ?? Array.Empty<object>()
                }) + "\n";
                byte[] rBytes = Encoding.UTF8.GetBytes(rPayload);
                if (!_sendLock.Wait(TimeSpan.FromSeconds(5)))
                {
                    _pendingCalls.TryRemove(rId, out _);
                    return DefaultProvider.GetDefault(type)!;
                }
                try
                {
                    stream.Write(rBytes, 0, rBytes.Length);
                    stream.Flush();
                }
                finally
                {
                    _sendLock.Release();
                }

                if (!rTcs.Task.Wait(TimeSpan.FromSeconds(15)))
                {
                    _pendingCalls.TryRemove(rId, out _);
                    return DefaultProvider.GetDefault(type)!;
                }

                JsonElement? rResult = rTcs.Task.Result;
                if (!rResult.HasValue)
                    return DefaultProvider.GetDefault(type)!;

                object? rRaw = FromJsonElement(rResult.Value);
                return ConvertParsedValue(rRaw, type) ?? DefaultProvider.GetDefault(type)!;
            }
            catch
            {
                _pendingCalls.TryRemove(rId, out _);
                throw;
            }
        }
        catch (Exception e)
        {
            if (function != "isKicked")
                _messenger.Send<FlashErrorMessage>(new(e, function, args));
            return DefaultProvider.GetDefault(type)!;
        }
    }

    private static object? FromJsonElement(JsonElement el)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.String:
                return el.GetString();
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.Number:
                if (el.TryGetInt32(out int i))
                    return i;
                if (el.TryGetDouble(out double d))
                    return d;
                return 0;
            case JsonValueKind.Array:
                return el.EnumerateArray().Select(FromJsonElement).ToArray();
            case JsonValueKind.Object:
                IDictionary<string, object?> expando = new ExpandoObject();
                foreach (JsonProperty prop in el.EnumerateObject())
                    expando[prop.Name] = FromJsonElement(prop.Value);
                return expando;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
            default:
                return null;
        }
    }

    private static object? ConvertParsedValue(object? rawValue, Type type)
    {
        if (rawValue is null)
            return DefaultProvider.GetDefault(type);

        if (type.IsInstanceOfType(rawValue))
            return rawValue;

        if (type == typeof(bool))
        {
            if (rawValue is bool b) return b;
            string s = rawValue.ToString()?.Trim() ?? string.Empty;
            if (bool.TryParse(s, out bool parsedBool)) return parsedBool;
            if (int.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out int intVal)) return intVal != 0;
            return s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1";
        }

        if (type == typeof(int))
        {
            if (rawValue is int i) return i;
            if (rawValue is IConvertible)
            {
                try { return Convert.ToInt32(rawValue, CultureInfo.InvariantCulture); } catch { }
            }
            string s = rawValue.ToString()?.Trim() ?? string.Empty;
            if (int.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out int parsedInt)) return parsedInt;
            return 0;
        }

        if (type == typeof(float))
        {
            if (rawValue is float f) return f;
            if (rawValue is IConvertible)
            {
                try { return Convert.ToSingle(rawValue, CultureInfo.InvariantCulture); } catch { }
            }
            string s = rawValue.ToString()?.Trim() ?? string.Empty;
            if (float.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out float parsedFloat)) return parsedFloat;
            return 0f;
        }

        if (type == typeof(double))
        {
            if (rawValue is double d) return d;
            if (rawValue is IConvertible)
            {
                try { return Convert.ToDouble(rawValue, CultureInfo.InvariantCulture); } catch { }
            }
            string s = rawValue.ToString()?.Trim() ?? string.Empty;
            if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out double parsedDouble)) return parsedDouble;
            return 0d;
        }

        if (type == typeof(string))
        {
            return rawValue.ToString() ?? string.Empty;
        }

        try
        {
            return Convert.ChangeType(rawValue, type, CultureInfo.InvariantCulture);
        }
        catch
        {
            return DefaultProvider.GetDefault(type);
        }
    }

    public object FromFlashXml(XElement el)
    {
        switch (el.Name.LocalName)
        {
            case "number":
                return int.TryParse(el.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out int i)
                    ? i
                    : float.TryParse(el.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out float f)
                        ? f
                        : 0;
            case "true":
                return true;
            case "false":
                return false;
            case "null":
            case "undefined":
                return null!;
            case "array":
                return el.Elements().Select(FromFlashXml).ToArray();
            case "object":
                IDictionary<string, object?> d = new ExpandoObject();
                foreach (XElement e in el.Elements())
                    d[e.Attribute("id")!.Value] = FromFlashXml(e.Elements().First());
                return d;
            case "string":
                return el.Value;
            default:
                return el.Value;
        }
    }

    public IFlashObject<T> CreateFlashObject<T>(string path)
    {
        return new FlashObject<T>(Call<int>("lnkCreate", path), this);
    }

    private void CleanupHost()
    {
        _intentionalShutdown = true;
        try { _controlOutbound?.Writer.TryComplete(); } catch { }
        _controlOutbound = null;
        try { _cts?.Cancel(); } catch { }
        try { _ruffleStream?.Dispose(); } catch { }
        _ruffleStream = null;
        try { _ruffleClient?.Dispose(); } catch { }
        _ruffleClient = null;
        try { _ruffleListener?.Stop(); } catch { }
        _ruffleListener = null;
        try
        {
            if (_hostProcess is not null && !_hostProcess.HasExited)
                _hostProcess.Kill(entireProcessTree: true);
        }
        catch { }
        try { _hostProcess?.Dispose(); } catch { }
        _hostProcess = null;
        try { _cts?.Dispose(); } catch { }
        _cts = null;
    }

    public void Dispose()
    {
        CleanupHost();
    }
}
#endif
