using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Messaging;
using Material.Icons;
using Material.Icons.Avalonia;
using Skua.App.Avalonia.Bridges.HostPlugins;
using Skua.App.Avalonia.Bridges.Skadi;
using Skua.App.Avalonia.Flash;
using Skua.App.Avalonia.Services;
using Skua.App.Avalonia.ViewModels;
using Skua.Core.Interfaces;
using Skua.Core.Models;
using Skua.Shared.Avalonia.ViewModels;
using System;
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

namespace Skua.App.Avalonia.Views;

public partial class MacTabbedHostWindow : Window, ISkadiHost, IHostPluginContext
{
    public static readonly string HostDir = Path.Combine(Path.GetTempPath(), "MacSkuaTabs");
    public static readonly string HostPortFile = Path.Combine(HostDir, "host.port");

#if !IS_WINDOWS
    private sealed class TabSession
    {
        public required int Id { get; init; }
        public required int ControlPort { get; init; }
        public string IpcToken { get; init; } = string.Empty;
        public required Process Process { get; init; }
        public required PersistentBackendClient RpcClient { get; init; }
        public string DisplayName { get; set; } = "Account";
        public bool Loaded { get; set; }
        public DateTime CreatedUtc { get; } = DateTime.UtcNow;
        public bool LoadTimeoutElapsed => (DateTime.UtcNow - CreatedUtc).TotalSeconds >= 20;
        public bool LoggedIn { get; set; }
        public bool ScriptRunning { get; set; }
        public bool HasToolWindow { get; set; }
        public string ScriptName { get; set; } = string.Empty;
        public string Map { get; set; } = string.Empty;
        public string FullMap { get; set; } = string.Empty;
        public string Cell { get; set; } = string.Empty;
        public string Pad { get; set; } = string.Empty;
        public string ClassName { get; set; } = string.Empty;
        public string ServerName { get; set; } = string.Empty;
        public int Hp { get; set; }
        public int MaxHp { get; set; }
        public int Mp { get; set; }
        public int MaxMp { get; set; }
        public bool Abyssal { get; set; }
        public bool LagKiller { get; set; }
        public bool DisableFx { get; set; }
        public bool HidePlayers { get; set; }
        public bool AutoRunning { get; set; }
        public string Backend { get; set; } = string.Empty;
        public string[] Plugins { get; set; } = Array.Empty<string>();
        public List<(string Action, int QuestId)>? PendingQuestEvents { get; set; }
        public bool IsClosing { get; set; }
        public int DeathCount { get; set; }
        public int DisconnectCount { get; set; }
        public bool WasAlive { get; set; } = true;
    }

    private static bool IsProcessExited(Process? process)
    {
        if (process is null)
            return true;
        try
        {
            return process.HasExited;
        }
        catch
        {
            return true;
        }
    }

    private readonly List<TabSession> _tabs = new();
    private TabSession? _activeTab;
    private int _nextTabId = 1;
    private readonly string[] _initialClientArgs;
    private readonly bool _isQaSelfTest;
    private TcpListener? _hostListener;
    private string _hostListenerToken = string.Empty;
    private CancellationTokenSource? _cts;
    private DispatcherTimer? _statusTimer;
    private DispatcherTimer? _boundsSyncTimer;
    private bool _pendingBoundsRaise;
    private bool _closing;
    private bool _sameRoomEnabled;
    private int _sameRoomNumber;
    private readonly SemaphoreSlim _spawnGate = new(1, 1);
    private DateTime _lastTabSpawnUtc = DateTime.MinValue;
    private const int TabSpawnStaggerMs = 1800;

    private const int MaxTelemetryEvents = 150;
    private readonly Queue<HostPluginTelemetryEvent> _telemetryEvents = new(MaxTelemetryEvents);
    private IReadOnlyList<IHostPlugin> _hostPlugins = Array.Empty<IHostPlugin>();

    Window IHostPluginContext.HostWindow => this;

    void IHostPluginContext.ClearRecentEvents()
    {
        _telemetryEvents.Clear();
    }

    private void RecordTelemetryEvent(string memberName, string category, string message)
    {
        if (_telemetryEvents.Count >= MaxTelemetryEvents)
            _telemetryEvents.Dequeue();
        _telemetryEvents.Enqueue(new HostPluginTelemetryEvent(
            DateTime.UtcNow,
            string.IsNullOrWhiteSpace(memberName) ? "Account" : memberName,
            category,
            message));
    }

    HostPluginSnapshot IHostPluginContext.GetSnapshot()
    {
        var members = new List<HostPluginTelemetryMember>(_tabs.Count + 7);
        DateTime nowUtc = DateTime.UtcNow;

        foreach (TabSession tab in _tabs)
        {
            if (tab.IsClosing)
                continue;
            members.Add(new HostPluginTelemetryMember(
                Name: tab.DisplayName,
                Source: "TAB",
                Online: tab.LoggedIn && !IsProcessExited(tab.Process),
                Map: string.IsNullOrWhiteSpace(tab.FullMap) ? tab.Map : tab.FullMap,
                Cell: tab.Cell,
                ClassName: tab.ClassName,
                Role: tab == _activeTab ? "Active" : (tab.Abyssal ? "Abyssal" : "Bg"),
                Hp: tab.Hp,
                MaxHp: tab.MaxHp,
                ScriptName: tab.ScriptName,
                ScriptRunning: tab.ScriptRunning,
                Abyssal: tab.Abyssal,
                DeathCount: tab.DeathCount,
                DisconnectCount: tab.DisconnectCount,
                Uptime: nowUtc - tab.CreatedUtc));
        }

        string skadiHeader = string.Empty;
        if (_rawTcpWindow is not null)
        {
            try
            {
                IReadOnlyList<SkadiTelemetryEvent> skadiEvents = _rawTcpWindow.DrainTelemetryEvents();
                foreach (SkadiTelemetryEvent ev in skadiEvents)
                {
                    if (_telemetryEvents.Count >= MaxTelemetryEvents)
                        _telemetryEvents.Dequeue();
                    _telemetryEvents.Enqueue(new HostPluginTelemetryEvent(
                        ev.TimestampUtc,
                        ev.Username,
                        ev.Category,
                        ev.Message));
                }
            }
            catch { }

            IReadOnlyList<SkadiSlotTelemetry> structured = Array.Empty<SkadiSlotTelemetry>();
            try { structured = _rawTcpWindow.GetSquadTelemetry(); } catch { }

            if (structured.Count > 0)
            {
                try
                {
                    string diag = _rawTcpWindow.GetDiagnosticSummary();
                    if (!string.IsNullOrWhiteSpace(diag))
                    {
                        int nl = diag.IndexOf('\n');
                        skadiHeader = (nl >= 0 ? diag[..nl] : diag).Trim();
                    }
                }
                catch { }

                foreach (SkadiSlotTelemetry s in structured)
                {
                    string modeOrScript = s.ScriptRunning
                        ? s.ScriptName
                        : (!string.IsNullOrWhiteSpace(s.AssistLabel) ? s.AssistLabel : s.ScriptName);
                    members.Add(new HostPluginTelemetryMember(
                        Name: s.Username,
                        Source: "SKADI",
                        Online: s.Online,
                        Map: s.Map,
                        Cell: s.Cell,
                        ClassName: s.ClassName,
                        Role: s.Role,
                        Hp: s.Hp,
                        MaxHp: s.MaxHp,
                        ScriptName: modeOrScript,
                        ScriptRunning: s.ScriptRunning,
                        Abyssal: false,
                        DeathCount: s.DeathCount,
                        DisconnectCount: s.DisconnectCount,
                        Uptime: s.ConnectedUtc != DateTime.MinValue ? (nowUtc - s.ConnectedUtc) : TimeSpan.Zero));
                }
            }
            else
            {
                try
                {
                    string diag = _rawTcpWindow.GetDiagnosticSummary();
                    if (!string.IsNullOrWhiteSpace(diag))
                    {
                        string[] lines = diag.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                        if (lines.Length > 0)
                            skadiHeader = lines[0].Trim();

                        for (int i = 1; i < lines.Length; i++)
                        {
                            string line = lines[i].Trim();
                            if (!line.StartsWith("- ", StringComparison.Ordinal))
                                continue;
                            string[] parts = line[2..].Split('|', StringSplitOptions.TrimEntries);
                            if (parts.Length < 2)
                                continue;
                            string name = parts[0];
                            bool online = string.Equals(parts[1], "Online", StringComparison.OrdinalIgnoreCase);
                            string map = parts.Length > 2 && parts[2].StartsWith("Map:", StringComparison.OrdinalIgnoreCase) ? parts[2][4..].Trim() : string.Empty;
                            string cls = parts.Length > 3 && parts[3].StartsWith("Class:", StringComparison.OrdinalIgnoreCase) ? parts[3][6..].Trim() : string.Empty;
                            string role = parts.Length > 4 && parts[4].StartsWith("Role:", StringComparison.OrdinalIgnoreCase) ? parts[4][5..].Trim() : string.Empty;
                            members.Add(new HostPluginTelemetryMember(
                                Name: name,
                                Source: "SKADI",
                                Online: online,
                                Map: map == "-" ? string.Empty : map,
                                Cell: string.Empty,
                                ClassName: cls == "-" ? string.Empty : cls,
                                Role: role,
                                Hp: 0,
                                MaxHp: 0,
                                ScriptName: string.Empty,
                                ScriptRunning: false,
                                Abyssal: false,
                                DeathCount: 0,
                                DisconnectCount: 0,
                                Uptime: TimeSpan.Zero));
                        }
                    }
                }
                catch { }
            }
        }

        return new HostPluginSnapshot(
            CapturedUtc: nowUtc,
            ActiveTabName: _activeTab?.DisplayName ?? "-",
            SkadiSummaryHeader: skadiHeader,
            Members: members,
            RecentEvents: _telemetryEvents.ToArray());
    }

    public MacTabbedHostWindow() : this(Array.Empty<string>())
    {
    }

    public MacTabbedHostWindow(string[] initialClientArgs)
    {
        _initialClientArgs = initialClientArgs ?? Array.Empty<string>();
        _isQaSelfTest = _initialClientArgs.Any(a => string.Equals(a, "--qa-self-test", StringComparison.OrdinalIgnoreCase));
        InitializeComponent();

        Opened += OnWindowOpened;
        Closed += OnWindowClosed;
        StrongReferenceMessenger.Default.Register<MacTabbedHostWindow, ScriptSchedulerViewModel.ArmySchedulerMessage>(this, (r, m) => r.OnArmySchedulerStart(m));
        StrongReferenceMessenger.Default.Register<MacTabbedHostWindow, ScriptSchedulerViewModel.ArmySchedulerStopMessage>(this, (r, m) => r.OnArmySchedulerStop(m));
        Skua.App.Avalonia.Services.DialogService.ExternalEquipmentProvider = FetchActiveTabEquipmentAsync;
        PositionChanged += (_, _) => ScheduleSyncActiveTabBounds(raise: false);
        Activated += (_, _) => OnHostActivated();
        Deactivated += (_, _) => OnHostDeactivated();
        AddHandler(InputElement.PointerPressedEvent, (_, _) =>
        {
            if (!FlashUtil.UseIosurfaceMode && !_closing && _activeTab is not null && !_hideForUnfocusedApp)
                SyncActiveTabBounds(raise: true);
        }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(InputElement.KeyDownEvent, OnMacFullScreenShortcutKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        ViewportContainer.SizeChanged += (_, _) => ScheduleSyncActiveTabBounds(raise: false);
        TryApplySkadiToolbarIcon();
        PropertyChanged += (_, args) =>
        {
            if (!FlashUtil.UseIosurfaceMode && args.Property == WindowStateProperty && WindowState == WindowState.FullScreen)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    WindowState = WindowState.Maximized;
                    SyncActiveTabBounds(raise: true);
                }, DispatcherPriority.Render);
                return;
            }
            if (args.Property == WindowStateProperty && _gameOnlyFullScreen && OfficialTitleBarBorder is not null)
                OfficialTitleBarBorder.IsVisible = WindowState != WindowState.FullScreen;
            if (args.Property == WindowStateProperty || args.Property == IsVisibleProperty)
                SyncActiveTabBounds(raise: false);
        };
    }

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass")]
    private static extern IntPtr ObjC_GetClass(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    private static extern IntPtr ObjC_RegisterName(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr ObjC_MsgSend(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern int ObjC_MsgSend_Int(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool ObjC_MsgSend_Bool(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern bool ObjC_MsgSend_Bool_Ptr(IntPtr receiver, IntPtr selector, IntPtr arg);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern long ObjC_MsgSend_Long(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void ObjC_MsgSend_Void_ULong(IntPtr receiver, IntPtr selector, ulong arg);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr ObjC_MsgSend_Ptr(IntPtr receiver, IntPtr selector, IntPtr arg);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void ObjC_MsgSend_Void_Ptr(IntPtr receiver, IntPtr selector, IntPtr arg);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr ObjC_MsgSend_Utf8(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string arg);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr ObjC_MsgSend_IntArg(IntPtr receiver, IntPtr selector, int arg);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool ObjC_MsgSend_Bool_ULong(IntPtr receiver, IntPtr selector, ulong arg);

    private static bool ActivateMacProcess(int pid)
    {
        if (!OperatingSystem.IsMacOS() || pid <= 0)
            return false;
        try
        {
            IntPtr cls = ObjC_GetClass("NSRunningApplication");
            if (cls == IntPtr.Zero) return false;
            IntPtr app = ObjC_MsgSend_IntArg(cls, ObjC_RegisterName("runningApplicationWithProcessIdentifier:"), pid);
            if (app == IntPtr.Zero) return false;
            return ObjC_MsgSend_Bool_ULong(app, ObjC_RegisterName("activateWithOptions:"), 3UL);
        }
        catch
        {
            return false;
        }
    }

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "pthread_set_qos_class_self_np")]
    private static extern int MacSetThreadQoS(uint qosClass, int relativePriority);

    internal static ulong ComputeMacCollectionBehavior(ulong current, bool useIosurfaceMode)
    {
        return useIosurfaceMode
            ? (current & ~(1UL << 9)) | (1UL << 7)
            : (current & ~(1UL << 7)) | (1UL << 9);
    }

    private void ConfigureMacHostWindow()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        try
        {
            MacSetThreadQoS(0x21, 0);

            IntPtr handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero) return;

            IntPtr nsWin = handle;
            IntPtr selResponds = ObjC_RegisterName("respondsToSelector:");
            IntPtr selCollectionBehavior = ObjC_RegisterName("collectionBehavior");
            if (!ObjC_MsgSend_Bool_Ptr(nsWin, selResponds, selCollectionBehavior))
            {
                IntPtr selWindow = ObjC_RegisterName("window");
                if (ObjC_MsgSend_Bool_Ptr(nsWin, selResponds, selWindow))
                    nsWin = ObjC_MsgSend(nsWin, selWindow);
            }
            if (nsWin == IntPtr.Zero) return;

            ulong current = (ulong)ObjC_MsgSend_Long(nsWin, selCollectionBehavior);
            ulong updated = ComputeMacCollectionBehavior(current, FlashUtil.UseIosurfaceMode);
            ObjC_MsgSend_Void_ULong(nsWin, ObjC_RegisterName("setCollectionBehavior:"), updated);
        }
        catch { }
    }

    private void SetMacWindowLightTitlebar(bool light)
    {
        if (!OperatingSystem.IsMacOS())
            return;
        try
        {
            IntPtr handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero) return;

            IntPtr nsWin = handle;
            IntPtr selResponds = ObjC_RegisterName("respondsToSelector:");
            IntPtr selSetAppearance = ObjC_RegisterName("setAppearance:");
            if (!ObjC_MsgSend_Bool_Ptr(nsWin, selResponds, selSetAppearance))
            {
                IntPtr selWindow = ObjC_RegisterName("window");
                if (ObjC_MsgSend_Bool_Ptr(nsWin, selResponds, selWindow))
                    nsWin = ObjC_MsgSend(nsWin, selWindow);
            }
            if (nsWin == IntPtr.Zero) return;

            IntPtr appearance = IntPtr.Zero;
            if (light)
            {
                IntPtr nsStringCls = ObjC_GetClass("NSString");
                IntPtr nsAppearanceCls = ObjC_GetClass("NSAppearance");
                if (nsStringCls != IntPtr.Zero && nsAppearanceCls != IntPtr.Zero)
                {
                    IntPtr nameStr = ObjC_MsgSend_Utf8(nsStringCls, ObjC_RegisterName("stringWithUTF8String:"), "NSAppearanceNameAqua");
                    if (nameStr != IntPtr.Zero)
                        appearance = ObjC_MsgSend_Ptr(nsAppearanceCls, ObjC_RegisterName("appearanceNamed:"), nameStr);
                }
            }
            ObjC_MsgSend_Void_Ptr(nsWin, selSetAppearance, appearance);
        }
        catch { }
    }

    private long GetMacHostWindowNumber()
    {
        if (!OperatingSystem.IsMacOS())
            return 0;
        try
        {
            IntPtr handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero) return 0;

            IntPtr selWindowNumber = ObjC_RegisterName("windowNumber");
            IntPtr selResponds = ObjC_RegisterName("respondsToSelector:");
            if (ObjC_MsgSend_Bool_Ptr(handle, selResponds, selWindowNumber))
                return ObjC_MsgSend_Long(handle, selWindowNumber);

            IntPtr selWindow = ObjC_RegisterName("window");
            if (ObjC_MsgSend_Bool_Ptr(handle, selResponds, selWindow))
            {
                IntPtr nsWin = ObjC_MsgSend(handle, selWindow);
                if (nsWin != IntPtr.Zero)
                    return ObjC_MsgSend_Long(nsWin, selWindowNumber);
            }
        }
        catch { }
        return 0;
    }

        public static bool TryForwardToExistingHost(string[] clientArgs)
    {
        bool waitForTabExit = clientArgs != null && clientArgs.Any(a =>
            string.Equals(a, "--exit-on-script-stop", StringComparison.OrdinalIgnoreCase));

        if (!TryConnectAndForward(clientArgs ?? Array.Empty<string>(), out int tabPid))
        {
            if (!waitForTabExit)
                return false;

            if (!StartDetachedHostAndWait())
                return false;

            if (!TryConnectAndForward(clientArgs ?? Array.Empty<string>(), out tabPid))
                return false;
        }

        if (waitForTabExit && tabPid > 0)
        {
            WaitForSpawnedTabExit(tabPid);
        }

        return true;
    }

    private static bool StartDetachedHostAndWait()
    {
        try
        {
            string exePath = Environment.ProcessPath
                ?? Process.GetCurrentProcess().MainModule?.FileName
                ?? Path.Combine(AppContext.BaseDirectory, "MacSkua");

            ProcessStartInfo psi = new()
            {
                FileName = exePath,
                WorkingDirectory = AppContext.BaseDirectory,
                UseShellExecute = false
            };
            if (exePath.EndsWith("dotnet", StringComparison.OrdinalIgnoreCase))
                psi.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "MacSkua.dll"));
            psi.ArgumentList.Add("--no-initial-tab");

            Process.Start(psi);

            for (int i = 0; i < 40; i++)
            {
                Thread.Sleep(150);
                if (IsHostAlive(out _))
                    return true;
            }
        }
        catch { }
        return false;
    }

    public static bool IsExistingHostRunning() => IsHostAlive(out _);

    private static bool IsHostAlive(out int port) => IsHostAlive(out port, out _);

    private static bool IsHostAlive(out int port, out string token)
    {
        port = 0;
        token = string.Empty;
        try
        {
            if (!File.Exists(HostPortFile))
                return false;

            string raw = File.ReadAllText(HostPortFile).Trim();
            string[] parts = raw.Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && int.TryParse(parts[0], out int hostPid) && int.TryParse(parts[1], out port))
            {
                using Process hostProc = Process.GetProcessById(hostPid);
                if (hostProc.HasExited)
                    return false;
                if (parts.Length >= 3)
                    token = parts[2];
                return port > 0;
            }
            if (int.TryParse(raw, out port))
                return port > 0;
        }
        catch { }
        return false;
    }

    private static bool TryConnectAndForward(string[] clientArgs, out int tabPid)
    {
        tabPid = 0;
        try
        {
            if (!IsHostAlive(out int port, out string hostToken))
                return false;

            using TcpClient tcp = new();
            var connectTask = tcp.ConnectAsync("127.0.0.1", port);
            if (!connectTask.Wait(1000) || !tcp.Connected)
                return false;

            using NetworkStream ns = tcp.GetStream();
            ns.ReadTimeout = 5000;
            using StreamWriter sw = new(ns, new UTF8Encoding(false)) { AutoFlush = true };
            using StreamReader sr = new(ns, Encoding.UTF8);
            string payload = string.IsNullOrEmpty(hostToken)
                ? JsonSerializer.Serialize(clientArgs)
                : JsonSerializer.Serialize(new { token = hostToken, args = clientArgs });
            sw.WriteLine(payload);

            try
            {
                string? reply = sr.ReadLine();
                if (!string.IsNullOrWhiteSpace(reply) && int.TryParse(reply.Trim(), out int pid))
                    tabPid = pid;
            }
            catch { }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void WaitForSpawnedTabExit(int tabPid)
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                using Process p = Process.GetProcessById(tabPid);
                if (!p.HasExited) p.Kill(entireProcessTree: true);
            }
            catch { }
        };

        try
        {
            using Process tabProc = Process.GetProcessById(tabPid);
            while (!tabProc.HasExited)
            {
                Thread.Sleep(500);
            }
        }
        catch { }
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        ConfigureMacHostWindow();
        Skua.Core.AppStartup.HotKeys.ToggleFullScreenRequested = () => Dispatcher.UIThread.Post(() => ToggleFullScreen());
        Skua.Core.AppStartup.HotKeys.ToggleGameFullScreenRequested = () => Dispatcher.UIThread.Post(ToggleGameOnlyFullScreen);
        _cts = new CancellationTokenSource();
        StartSingleInstanceListener();

        bool skipInitialTab = _initialClientArgs.Any(a => string.Equals(a, "--no-initial-tab", StringComparison.OrdinalIgnoreCase));
        if (!skipInitialTab)
            SpawnTab(_initialClientArgs);

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _statusTimer.Tick += (_, _) => _ = PollTabsStatusAsync();
        _statusTimer.Start();

        SyncAutoCheckUpdatesMenuState();
        _ = RunSilentStartupUpdateCheckAsync(_cts.Token);
    }

    private void StartSingleInstanceListener()
    {
        if (_isQaSelfTest)
            return;
        try
        {
            Directory.CreateDirectory(HostDir);
            _hostListener = new TcpListener(IPAddress.Loopback, 0);
            _hostListener.Start();
            int port = ((IPEndPoint)_hostListener.LocalEndpoint).Port;
            _hostListenerToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
            Skua.Core.Utils.CredentialRedactor.RegisterSecret(_hostListenerToken);

            string portContent = $"{Environment.ProcessId}:{port}:{_hostListenerToken}";
            if (!OperatingSystem.IsWindows())
            {
                FileStreamOptions fsOpts = new()
                {
                    Mode = FileMode.Create,
                    Access = FileAccess.Write,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                };
                using FileStream fs = new(HostPortFile, fsOpts);
                using StreamWriter portSw = new(fs, new UTF8Encoding(false));
                portSw.Write(portContent);
                portSw.Flush();
                try { File.SetUnixFileMode(HostPortFile, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
            }
            else
            {
                File.WriteAllText(HostPortFile, portContent);
            }

            CancellationToken ct = _cts!.Token;
            _ = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        TcpClient client = await _hostListener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                        _ = Task.Run(async () =>
                        {
                            using (client)
                            using (NetworkStream ns = client.GetStream())
                            using (StreamReader sr = new(ns, Encoding.UTF8))
                            using (StreamWriter sw = new(ns, new UTF8Encoding(false)) { AutoFlush = true })
                            {
                                string? line = await sr.ReadLineAsync(ct).ConfigureAwait(false);
                                if (string.IsNullOrWhiteSpace(line)) return;

                                string[]? args = null;
                                try
                                {
                                    using JsonDocument reqDoc = JsonDocument.Parse(line);
                                    if (reqDoc.RootElement.ValueKind != JsonValueKind.Object)
                                        return;
                                    string? provided = reqDoc.RootElement.TryGetProperty("token", out var tokEl) ? tokEl.GetString() : null;
                                    if (!MacTabBackendHost.IsTokenMatch(_hostListenerToken, provided))
                                        return;
                                    if (reqDoc.RootElement.TryGetProperty("args", out var argsEl) && argsEl.ValueKind == JsonValueKind.Array)
                                        args = JsonSerializer.Deserialize<string[]>(argsEl.GetRawText());
                                }
                                catch
                                {
                                    return;
                                }
                                await _spawnGate.WaitAsync(ct).ConfigureAwait(false);
                                int spawnedPid;
                                try
                                {
                                    TimeSpan sinceLast = DateTime.UtcNow - _lastTabSpawnUtc;
                                    int remainingMs = TabSpawnStaggerMs - (int)sinceLast.TotalMilliseconds;
                                    if (remainingMs > 0 && _tabs.Count > 0)
                                        await Task.Delay(remainingMs, ct).ConfigureAwait(false);

                                    spawnedPid = await Dispatcher.UIThread.InvokeAsync(() =>
                                    {
                                        if (_closing)
                                            return 0;
                                        int pid = SpawnTab(args ?? Array.Empty<string>());
                                        if (WindowState == WindowState.Minimized)
                                            WindowState = WindowState.Normal;
                                        Activate();
                                        return pid;
                                    });
                                    _lastTabSpawnUtc = DateTime.UtcNow;
                                }
                                finally
                                {
                                    _spawnGate.Release();
                                }
                                try { await sw.WriteLineAsync(spawnedPid.ToString()).ConfigureAwait(false); } catch { }
                            }
                        }, ct);
                    }
                    catch when (ct.IsCancellationRequested) { break; }
                    catch { }
                }
            }, ct);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[MacTabbedHostWindow] Host listener failed: {ex.Message}");
        }
    }

    private static int GetFreeTcpPort()
    {
        using TcpListener tcp = new(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }

    private static string ExtractInitialTitle(string[] args, int tabId)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] is "-u" or "--user" or "--username")
            {
                string u = args[i + 1].Trim();
                if (!string.IsNullOrWhiteSpace(u))
                    return u;
            }
        }
        return $"Account {tabId}";
    }

    private int SpawnTab(string[] accountArgs)
    {
        int tabId = _nextTabId++;
        int ctrlPort = GetFreeTcpPort();
        string exePath = Environment.ProcessPath
            ?? Process.GetCurrentProcess().MainModule?.FileName
            ?? Path.Combine(AppContext.BaseDirectory, "MacSkua");

        ProcessStartInfo psi = new()
        {
            FileName = exePath,
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false
        };
        string ipcToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        Skua.Core.Utils.CredentialRedactor.RegisterSecret(ipcToken);
        psi.Environment["DOTNET_GCConserveMemory"] = "9";
        psi.Environment[MacTabBackendHost.IpcTokenEnvVar] = ipcToken;

        if (exePath.EndsWith("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string entryDll = Path.Combine(AppContext.BaseDirectory, "MacSkua.dll");
            psi.ArgumentList.Add(entryDll);
        }

        psi.ArgumentList.Add("--mac-tab");
        psi.ArgumentList.Add("--tab-ctrl-port");
        psi.ArgumentList.Add(ctrlPort.ToString());
        psi.ArgumentList.Add("--host-pid");
        psi.ArgumentList.Add(Environment.ProcessId.ToString());

        foreach (string arg in Skua.Core.Utils.StartupSecrets.MoveToEnvironment(accountArgs, psi.Environment))
        {
            if (arg is "--mac-tab" or "--no-initial-tab") continue;
            psi.ArgumentList.Add(arg);
        }

        Process? proc = Process.Start(psi);
        if (proc is null)
            return 0;

        TabSession session = new()
        {
            Id = tabId,
            ControlPort = ctrlPort,
            IpcToken = ipcToken,
            Process = proc,
            RpcClient = new PersistentBackendClient(ctrlPort, ipcToken),
            DisplayName = ExtractInitialTitle(accountArgs, tabId)
        };

        proc.EnableRaisingEvents = true;
        proc.Exited += (_, _) =>
        {
            Dispatcher.UIThread.Post(() => RemoveTab(session, killProcess: false));
        };

        _tabs.Add(session);
        RebuildTabBar();
        SelectTab(session);
        _ = WaitForTabReadyAsync(session);
        return proc.Id;
    }

    private async Task WaitForTabReadyAsync(TabSession session)
    {
        for (int attempt = 0; attempt < 120 && !_closing && !session.IsClosing && !IsProcessExited(session.Process); attempt++)
        {
            await Task.Delay(300).ConfigureAwait(false);
            if (_closing || session.IsClosing || IsProcessExited(session.Process))
                return;

            TabStatusUpdate? status = await FetchTabStatusAsync(session, lite: false).ConfigureAwait(false);
            if (status is not null && status.Loaded)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (_closing || session.IsClosing || !_tabs.Contains(session))
                        return;
                    ApplyTabStatusOnUiThread(session, status);
                    if (_activeTab == session)
                    {
                        SyncActiveTabBounds(raise: true);
                        UpdateOverlaysForActiveTab();
                    }
                    else
                    {
                        _ = SendTabCommandAsync(session, new { cmd = "syncBounds", x = 0, y = 0, width = 960, height = 540, visible = false, raise = false });
                    }
                    RebuildTabBar();
                    RebuildPluginsMenu();
                    UpdateStatusBar();
                });
                return;
            }
        }
    }

    private void SelectTab(TabSession session)
    {
        if (_activeTab == session)
            return;

        TabSession? previous = _activeTab;
        _activeTab = session;

        if (previous is not null)
            _ = SendTabCommandAsync(previous, new { cmd = "syncBounds", x = 0, y = 0, width = 960, height = 540, visible = false, raise = false, scale = RenderScaling });

        if (FlashUtil.UseIosurfaceMode)
        {
            ReleaseCapturedViewportPointer(sendSyntheticMouseUp: true);
            if (session.Loaded && !session.Abyssal)
                GameSurfaceHost.PrepareTabSwitch();
            else
                GameSurfaceHost.ClearSurface();
            ConnectActiveSurfaceChannel(session);
        }

        SyncActiveToolbarToggles(session);
        UpdateOverlaysForActiveTab();
        RebuildTabBar();
        RebuildPluginsMenu();
        UpdateStatusBar();
        SyncActiveTabBounds(raise: true);
        if (FlashUtil.UseIosurfaceMode && session.Loaded && !session.Abyssal)
            ViewportContainer.Focus();
    }

    private CancellationTokenSource? _surfaceChannelCts;
    private TcpClient? _surfaceChannelClient;
    private System.Threading.Channels.Channel<string>? _surfaceInputChannel;
    private int _surfaceChannelPort;
    private DateTimeOffset _lastMouseMoveSentUtc = DateTimeOffset.MinValue;

    private void DisconnectSurfaceChannel()
    {
        try { _surfaceChannelCts?.Cancel(); } catch { }
        try { _surfaceChannelCts?.Dispose(); } catch { }
        _surfaceChannelCts = null;
        _surfaceInputChannel?.Writer.TryComplete();
        _surfaceInputChannel = null;
        try { _surfaceChannelClient?.Dispose(); } catch { }
        _surfaceChannelClient = null;
        _surfaceChannelPort = 0;
    }

    private long _lastSurfaceHealTick;

    private static bool TryParseIntField(string line, string token, out int value)
    {
        value = 0;
        int idx = line.IndexOf(token, StringComparison.Ordinal);
        if (idx < 0)
            return false;
        int pos = idx + token.Length;
        int val = 0;
        bool any = false;
        while (pos < line.Length)
        {
            char c = line[pos++];
            if (c >= '0' && c <= '9')
            {
                val = val * 10 + (c - '0');
                any = true;
            }
            else if (any)
            {
                break;
            }
        }
        value = val;
        return any;
    }

    private static bool TryParseSurfaceFrameFast(string line, out uint sid, out int w, out int h)
    {
        sid = 0;
        w = 0;
        h = 0;
        int idx = line.IndexOf("\"sid\":", StringComparison.Ordinal);
        if (idx < 0)
            return false;
        int pos = idx + 6;
        uint val = 0;
        bool any = false;
        while (pos < line.Length)
        {
            char c = line[pos++];
            if (c >= '0' && c <= '9')
            {
                val = val * 10 + (uint)(c - '0');
                any = true;
            }
            else if (any)
            {
                break;
            }
        }
        sid = val;
        if (!any || val == 0)
            return false;
        TryParseIntField(line, "\"w\":", out w);
        TryParseIntField(line, "\"h\":", out h);
        return true;
    }

    private void ConnectActiveSurfaceChannel(TabSession? tab)
    {
        if (!FlashUtil.UseIosurfaceMode || _closing)
            return;
        if (tab is null || tab.IsClosing || tab.ControlPort <= 0)
        {
            DisconnectSurfaceChannel();
            return;
        }
        if (_surfaceChannelPort == tab.ControlPort && _surfaceChannelClient is { Connected: true })
            return;

        DisconnectSurfaceChannel();
        int port = tab.ControlPort;
        string ipcToken = tab.IpcToken;
        _surfaceChannelPort = port;
        var cts = new CancellationTokenSource();
        _surfaceChannelCts = cts;
        CancellationToken ct = cts.Token;

        var inputChannel = System.Threading.Channels.Channel.CreateBounded<string>(
            new System.Threading.Channels.BoundedChannelOptions(64)
            {
                FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            });
        _surfaceInputChannel = inputChannel;

        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested && !_closing && _surfaceChannelPort == port)
            {
                TcpClient? client = null;
                try
                {
                    client = new TcpClient { NoDelay = true };
                    await client.ConnectAsync(IPAddress.Loopback, port, ct).ConfigureAwait(false);
                    _surfaceChannelClient = client;

                    using NetworkStream stream = client.GetStream();
                    using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 16384, leaveOpen: true);
                    using StreamWriter writer = new(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

                    string surfaceHandshake = string.IsNullOrEmpty(ipcToken)
                        ? "{\"cmd\":\"surfaceChannel\"}"
                        : JsonSerializer.Serialize(new { cmd = "surfaceChannel", token = ipcToken });
                    await writer.WriteLineAsync(surfaceHandshake).ConfigureAwait(false);
                    string? ack = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    if (ack is null)
                        continue;

                    using CancellationTokenSource connCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    CancellationToken connCt = connCts.Token;

                    Task inputPump = Task.Run(async () =>
                    {
                        try
                        {
                            await foreach (string jsonLine in inputChannel.Reader.ReadAllAsync(connCt).ConfigureAwait(false))
                            {
                                await writer.WriteLineAsync(jsonLine).ConfigureAwait(false);
                            }
                        }
                        catch { }
                    }, connCt);

                    while (!connCt.IsCancellationRequested && _surfaceChannelPort == port)
                    {
                        string? line = await reader.ReadLineAsync(connCt).ConfigureAwait(false);
                        if (line is null)
                            break;
                        if (TryParseSurfaceFrameFast(line, out uint sid, out int surfW, out int surfH))
                        {
                            double scale = RenderScaling;
                            GameSurfaceHost.PresentSurface(sid, scale);
                            if (surfW > 0 && surfH > 0)
                            {
                                long now = Environment.TickCount64;
                                if (now - _lastSurfaceHealTick >= 350)
                                {
                                    Dispatcher.UIThread.Post(() =>
                                    {
                                        if (_closing || _activeTab is null || _activeTab.Abyssal || !_activeTab.Loaded)
                                            return;
                                        double curScale = Math.Max(1.0, RenderScaling);
                                        int expectedW = (int)Math.Round(ViewportContainer.Bounds.Width * curScale);
                                        int expectedH = (int)Math.Round(ViewportContainer.Bounds.Height * curScale);
                                        if (expectedW >= 100 && expectedH >= 100 &&
                                            (Math.Abs(surfW - expectedW) > 4 || Math.Abs(surfH - expectedH) > 4))
                                        {
                                            _lastSurfaceHealTick = Environment.TickCount64;
                                            _lastSentBounds = null;
                                            GameSurfaceHost.ForceRefreshNativeLayout();
                                            SyncActiveTabBounds(raise: false);
                                        }
                                    }, DispatcherPriority.Background);
                                }
                            }
                        }
                    }

                    connCts.Cancel();
                    try { await inputPump.ConfigureAwait(false); } catch { }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    try { client?.Dispose(); } catch { }
                    try { await Task.Delay(350, ct).ConfigureAwait(false); } catch { break; }
                }
            }
        }, ct);
    }

    private void SendActiveSurfaceInput(object payload)
    {
        if (!FlashUtil.UseIosurfaceMode || _closing || _activeTab is null || _activeTab.Abyssal)
            return;
        var ch = _surfaceInputChannel;
        if (ch is null)
            return;
        ch.Writer.TryWrite(JsonSerializer.Serialize(payload));
    }

    private (double X, double Y) GetPhysicalViewportPos(PointerEventArgs e)
    {
        Point p = e.GetPosition(ViewportContainer);
        double scale = Math.Max(1.0, RenderScaling);
        return (Math.Round(p.X * scale, 1), Math.Round(p.Y * scale, 1));
    }

    private IPointer? _capturedPointer;
    private int _capturedButton = -1;
    private double _lastViewportPhysX;
    private double _lastViewportPhysY;

    private void ReleaseCapturedViewportPointer(bool sendSyntheticMouseUp)
    {
        IPointer? ptr = _capturedPointer;
        int btn = _capturedButton;
        _capturedPointer = null;
        _capturedButton = -1;
        if (ptr is not null)
        {
            try
            {
                if (ReferenceEquals(ptr.Captured, ViewportContainer))
                    ptr.Capture(null);
            }
            catch { }
        }
        if (sendSyntheticMouseUp && btn >= 0)
        {
            SendActiveSurfaceInput(new
            {
                input = "mac_input",
                kind = "mouse_up",
                x = _lastViewportPhysX,
                y = _lastViewportPhysY,
                button = btn
            });
        }
    }

    private void Viewport_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!FlashUtil.UseIosurfaceMode || _activeTab is null || _activeTab.Abyssal || !_activeTab.Loaded)
            return;
        ViewportContainer.Focus();
        var (x, y) = GetPhysicalViewportPos(e);
        _lastViewportPhysX = x;
        _lastViewportPhysY = y;
        PointerPointProperties props = e.GetCurrentPoint(ViewportContainer).Properties;
        int btn = props.IsRightButtonPressed ? 1 : (props.IsMiddleButtonPressed ? 2 : 0);
        try
        {
            e.Pointer.Capture(ViewportContainer);
            _capturedPointer = e.Pointer;
            _capturedButton = btn;
        }
        catch { }
        SendActiveSurfaceInput(new { input = "mac_input", kind = "mouse_down", x, y, button = btn });
    }

    private void Viewport_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!FlashUtil.UseIosurfaceMode || _activeTab is null || _activeTab.Abyssal || !_activeTab.Loaded)
            return;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if ((now - _lastMouseMoveSentUtc).TotalMilliseconds < 8)
            return;
        _lastMouseMoveSentUtc = now;
        var (x, y) = GetPhysicalViewportPos(e);
        _lastViewportPhysX = x;
        _lastViewportPhysY = y;
        SendActiveSurfaceInput(new { input = "mac_input", kind = "mouse_move", x, y });
    }

    private void Viewport_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!FlashUtil.UseIosurfaceMode || _activeTab is null || _activeTab.Abyssal || !_activeTab.Loaded)
        {
            ReleaseCapturedViewportPointer(sendSyntheticMouseUp: false);
            return;
        }
        var (x, y) = GetPhysicalViewportPos(e);
        _lastViewportPhysX = x;
        _lastViewportPhysY = y;
        int btn = e.InitialPressMouseButton == MouseButton.Right ? 1
            : (e.InitialPressMouseButton == MouseButton.Middle ? 2 : 0);
        if (ReferenceEquals(_capturedPointer, e.Pointer))
        {
            _capturedPointer = null;
            _capturedButton = -1;
            try
            {
                if (ReferenceEquals(e.Pointer.Captured, ViewportContainer))
                    e.Pointer.Capture(null);
            }
            catch { }
        }
        SendActiveSurfaceInput(new { input = "mac_input", kind = "mouse_up", x, y, button = btn });
    }

    private void Viewport_PointerExited(object? sender, PointerEventArgs e)
    {
        if (!FlashUtil.UseIosurfaceMode || _activeTab is null || _activeTab.Abyssal)
            return;
        SendActiveSurfaceInput(new { input = "mac_input", kind = "mouse_leave" });
    }

    private double _wheelAccumY;
    private DateTimeOffset _lastSpaceSentUtc = DateTimeOffset.MinValue;

    private void Viewport_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (!FlashUtil.UseIosurfaceMode || _activeTab is null || _activeTab.Abyssal || !_activeTab.Loaded)
            return;
        e.Handled = true;
        double rawY = e.Delta.Y;
        if (Math.Abs(rawY) < 1e-6)
            return;

        double scaled = rawY * 3.0;
        if (_wheelAccumY != 0.0 && Math.Sign(scaled) != Math.Sign(_wheelAccumY))
            _wheelAccumY = 0.0;
        _wheelAccumY += scaled;

        int steps = (int)Math.Truncate(_wheelAccumY);
        if (steps == 0)
        {
            if (Math.Abs(_wheelAccumY) < 0.25)
                return;
            steps = Math.Sign(_wheelAccumY);
            _wheelAccumY = 0.0;
        }
        else
        {
            _wheelAccumY -= steps;
        }

        SendActiveSurfaceInput(new { input = "mac_input", kind = "mouse_wheel", dx = e.Delta.X, dy = (double)steps });
    }

    private static int PackKeyModifiers(KeyModifiers mods)
    {
        int mask = 0;
        if (mods.HasFlag(KeyModifiers.Shift)) mask |= 1;
        if (mods.HasFlag(KeyModifiers.Control)) mask |= 2;
        if (mods.HasFlag(KeyModifiers.Alt)) mask |= 4;
        if (mods.HasFlag(KeyModifiers.Meta)) mask |= 8;
        return mask;
    }

    private static bool IsFlashTextEditShortcut(Key key) => key is
        Key.A or Key.C or Key.V or Key.X or
        Key.Back or Key.Delete or
        Key.Left or Key.Right or Key.Home or Key.End;

    private static (string KeyStr, string CodeStr) MapAvaloniaKey(Key key)
    {
        if (key >= Key.A && key <= Key.Z)
        {
            string ch = key.ToString();
            return (ch.ToLowerInvariant(), "Key" + ch);
        }
        if (key >= Key.D0 && key <= Key.D9)
        {
            string d = ((int)(key - Key.D0)).ToString();
            return (d, "Digit" + d);
        }
        if (key >= Key.NumPad0 && key <= Key.NumPad9)
        {
            string d = ((int)(key - Key.NumPad0)).ToString();
            return (d, "Digit" + d);
        }
        return key switch
        {
            Key.Enter => ("Enter", "Enter"),
            Key.Escape => ("Escape", "Escape"),
            Key.Back => ("Backspace", "Backspace"),
            Key.Tab => ("Tab", "Tab"),
            Key.Space => ("Space", "Space"),
            Key.Up => ("ArrowUp", "ArrowUp"),
            Key.Down => ("ArrowDown", "ArrowDown"),
            Key.Left => ("ArrowLeft", "ArrowLeft"),
            Key.Right => ("ArrowRight", "ArrowRight"),
            Key.Delete => ("Delete", "Delete"),
            Key.Home => ("Home", "Home"),
            Key.End => ("End", "End"),
            Key.PageUp => ("PageUp", "PageUp"),
            Key.PageDown => ("PageDown", "PageDown"),
            Key.LeftShift => ("Shift", "ShiftLeft"),
            Key.RightShift => ("Shift", "ShiftRight"),
            Key.LeftCtrl => ("Control", "ControlLeft"),
            Key.RightCtrl => ("Control", "ControlRight"),
            Key.LeftAlt => ("Alt", "AltLeft"),
            Key.RightAlt => ("Alt", "AltRight"),
            _ => (key.ToString(), key.ToString())
        };
    }

    private void Viewport_KeyDown(object? sender, KeyEventArgs e)
    {
        if (!FlashUtil.UseIosurfaceMode || _activeTab is null || _activeTab.Abyssal || !_activeTab.Loaded)
            return;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Meta) && !IsFlashTextEditShortcut(e.Key))
            return;

        var (keyStr, codeStr) = MapAvaloniaKey(e.Key);
        int mods = PackKeyModifiers(e.KeyModifiers);
        SendActiveSurfaceInput(new { input = "mac_input", kind = "key_down", key = keyStr, code = codeStr, mods });

        if (e.Key is Key.Space or Key.Enter or Key.Tab or Key.Back or Key.Delete
            or Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End
            or Key.PageUp or Key.PageDown or Key.Escape
            || (e.KeyModifiers.HasFlag(KeyModifiers.Meta) && IsFlashTextEditShortcut(e.Key)))
        {
            e.Handled = true;
        }

        if (e.Key == Key.Space && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Meta) && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            _lastSpaceSentUtc = DateTimeOffset.UtcNow;
            SendActiveSurfaceInput(new { input = "mac_input", kind = "text_input", text = " " });
        }
    }

    private void Viewport_KeyUp(object? sender, KeyEventArgs e)
    {
        if (!FlashUtil.UseIosurfaceMode || _activeTab is null || _activeTab.Abyssal || !_activeTab.Loaded)
            return;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Meta) && !IsFlashTextEditShortcut(e.Key))
            return;
        var (keyStr, codeStr) = MapAvaloniaKey(e.Key);
        int mods = PackKeyModifiers(e.KeyModifiers);
        SendActiveSurfaceInput(new { input = "mac_input", kind = "key_up", key = keyStr, code = codeStr, mods });
        if (e.Key is Key.Space or Key.Enter or Key.Tab or Key.Back or Key.Delete
            or Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End)
        {
            e.Handled = true;
        }
    }

    private void Viewport_TextInput(object? sender, TextInputEventArgs e)
    {
        if (!FlashUtil.UseIosurfaceMode || _activeTab is null || _activeTab.Abyssal || !_activeTab.Loaded)
            return;
        if (string.IsNullOrEmpty(e.Text))
            return;
        if (e.Text == " " && (DateTimeOffset.UtcNow - _lastSpaceSentUtc).TotalMilliseconds < 60)
        {
            e.Handled = true;
            return;
        }
        e.Handled = true;
        SendActiveSurfaceInput(new { input = "mac_input", kind = "text_input", text = e.Text });
    }

    private bool _hideForUnfocusedApp;
    private DateTimeOffset _suppressDeactivateHideUntilUtc = DateTimeOffset.MinValue;
    private CancellationTokenSource? _deactivateCheckCts;

    private bool IsMacSkuaFamilyFrontmost()
    {
        if (!OperatingSystem.IsMacOS())
            return true;
        try
        {
            IntPtr clsApp = ObjC_GetClass("NSApplication");
            if (clsApp != IntPtr.Zero)
            {
                IntPtr sharedApp = ObjC_MsgSend(clsApp, ObjC_RegisterName("sharedApplication"));
                if (sharedApp != IntPtr.Zero && ObjC_MsgSend_Bool(sharedApp, ObjC_RegisterName("isActive")))
                    return true;
            }

            IntPtr clsWorkspace = ObjC_GetClass("NSWorkspace");
            if (clsWorkspace == IntPtr.Zero) return true;
            IntPtr workspace = ObjC_MsgSend(clsWorkspace, ObjC_RegisterName("sharedWorkspace"));
            if (workspace == IntPtr.Zero) return true;
            IntPtr frontApp = ObjC_MsgSend(workspace, ObjC_RegisterName("frontmostApplication"));
            if (frontApp == IntPtr.Zero) return true;
            int frontPid = ObjC_MsgSend_Int(frontApp, ObjC_RegisterName("processIdentifier"));
            if (frontPid <= 0 || frontPid == Environment.ProcessId)
                return true;

            if (_managerProcess is { HasExited: false } && _managerProcess.Id == frontPid)
                return true;

            foreach (TabSession tab in _tabs)
            {
                if (!tab.IsClosing)
                {
                    try
                    {
                        if (!tab.Process.HasExited && tab.Process.Id == frontPid)
                            return true;
                    }
                    catch { }
                }
            }

            IntPtr nsBundleId = ObjC_MsgSend(frontApp, ObjC_RegisterName("bundleIdentifier"));
            if (nsBundleId != IntPtr.Zero)
            {
                IntPtr utf8Ptr = ObjC_MsgSend(nsBundleId, ObjC_RegisterName("UTF8String"));
                string? bundleId = utf8Ptr != IntPtr.Zero ? Marshal.PtrToStringUTF8(utf8Ptr) : null;
                if (!string.IsNullOrEmpty(bundleId))
                {
                    if (bundleId.Equals("com.wstratos.macskua", StringComparison.OrdinalIgnoreCase)
                        || bundleId.Equals("com.wstratos.abyssalmacskua", StringComparison.OrdinalIgnoreCase)
                        || bundleId.Equals("com.apple.dock", StringComparison.OrdinalIgnoreCase)
                        || bundleId.Equals("com.apple.windowmanager", StringComparison.OrdinalIgnoreCase)
                        || bundleId.Equals("com.apple.controlcenter", StringComparison.OrdinalIgnoreCase)
                        || bundleId.Equals("com.apple.systemuiserver", StringComparison.OrdinalIgnoreCase)
                        || bundleId.Equals("com.apple.notificationcenterui", StringComparison.OrdinalIgnoreCase)
                        || bundleId.StartsWith("com.apple.appkit.xpc.openAndSavePanelService", StringComparison.OrdinalIgnoreCase)
                        || bundleId.Equals("com.apple.finder.OpenAndSavePanelService", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            using Process proc = Process.GetProcessById(frontPid);
            string name = proc.ProcessName;
            return name.Equals("MacSkua", StringComparison.OrdinalIgnoreCase)
                || name.Equals("MacSkuaPlayer", StringComparison.OrdinalIgnoreCase)
                || name.Equals("MacSkua.Manager", StringComparison.OrdinalIgnoreCase)
                || name.Equals("MacSkua Manager", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Dock", StringComparison.OrdinalIgnoreCase)
                || name.Equals("WindowManager", StringComparison.OrdinalIgnoreCase)
                || name.Contains("openAndSavePanelService", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return true;
        }
    }

    private void OnHostActivated()
    {
        try { _deactivateCheckCts?.Cancel(); } catch { }
        _hideForUnfocusedApp = false;
        if (FlashUtil.UseIosurfaceMode)
        {
            SendActiveSurfaceInput(new { input = "mac_input", kind = "focus_gained" });
            SyncActiveTabBounds(raise: false);
            return;
        }
        SyncActiveTabBounds(raise: true);
    }

    private CancellationTokenSource? _repinCts;

    private void ScheduleRePinActiveTab(int delayMs = 45)
    {
        if (FlashUtil.UseIosurfaceMode || _closing || _activeTab is null || _hideForUnfocusedApp)
            return;

        try { _repinCts?.Cancel(); } catch { }
        var cts = new CancellationTokenSource();
        _repinCts = cts;
        CancellationToken ct = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs, ct).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_closing && !ct.IsCancellationRequested && !_hideForUnfocusedApp && _activeTab is not null)
                        SyncActiveTabBounds(raise: true);
                });
            }
            catch (OperationCanceledException) { }
            catch { }
        }, ct);
    }

    private void OnHostDeactivated()
    {
        if (FlashUtil.UseIosurfaceMode)
        {
            ReleaseCapturedViewportPointer(sendSyntheticMouseUp: true);
            SendActiveSurfaceInput(new { input = "mac_input", kind = "focus_lost" });
            return;
        }
        try { _deactivateCheckCts?.Cancel(); } catch { }
        var cts = new CancellationTokenSource();
        _deactivateCheckCts = cts;
        CancellationToken ct = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(80, ct).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() =>
                {
                    if (_closing || ct.IsCancellationRequested || IsActive)
                        return;

                    if (DateTimeOffset.UtcNow < _suppressDeactivateHideUntilUtc
                        || _tabs.Any(t => !t.IsClosing && t.HasToolWindow))
                    {
                        _hideForUnfocusedApp = false;
                        return;
                    }

                    if (!IsMacSkuaFamilyFrontmost())
                    {
                        _hideForUnfocusedApp = true;
                        SyncActiveTabBounds(raise: false);
                    }
                });
            }
            catch (OperationCanceledException) { }
            catch { }
        }, ct);
    }

    private (TabSession? tab, int x, int y, int w, int h, bool visible, long hostWindowNumber)? _lastSentBounds;

    private void ScheduleSyncActiveTabBounds(bool raise)
    {
        if (_closing || _activeTab is null)
            return;

        _pendingBoundsRaise |= raise;
        if (_boundsSyncTimer is null)
        {
            _boundsSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            _boundsSyncTimer.Tick += (_, _) =>
            {
                _boundsSyncTimer.Stop();
                bool doRaise = _pendingBoundsRaise;
                _pendingBoundsRaise = false;
                SyncActiveTabBounds(raise: doRaise);
            };
        }

        if (!_boundsSyncTimer.IsEnabled)
            _boundsSyncTimer.Start();
    }

    private void SyncActiveTabBounds(bool raise)
    {
        if (_closing || _activeTab is null)
            return;

        _boundsSyncTimer?.Stop();
        _pendingBoundsRaise = false;

        try
        {
            bool visible = IsVisible && WindowState != WindowState.Minimized && !_activeTab.Abyssal
                && (FlashUtil.UseIosurfaceMode || !_hideForUnfocusedApp)
                && (_activeTab.Loaded || _activeTab.LoadTimeoutElapsed);
            if (!visible)
                raise = false;
            Point offset = VisualExtensions.TranslatePoint(ViewportContainer, new Point(0, 0), this)
                ?? new Point(0, 72);
            PixelPoint topLeft = VisualExtensions.PointToScreen(this, offset);
            int x = topLeft.X;
            int y = topLeft.Y;
            int w = Math.Max(100, (int)Math.Round(ViewportContainer.Bounds.Width > 0 ? ViewportContainer.Bounds.Width : Bounds.Width));
            int h = Math.Max(100, (int)Math.Round(ViewportContainer.Bounds.Height > 0 ? ViewportContainer.Bounds.Height : Math.Max(100, Bounds.Height - 96)));
            double scale = Math.Max(1.0, RenderScaling);

            if (FlashUtil.UseIosurfaceMode)
            {
                GameSurfaceHost.IsVisible = visible && _activeTab.Loaded;
                ConnectActiveSurfaceChannel(_activeTab);
            }

            long hostWindowNumber = GetMacHostWindowNumber();
            var nextBounds = (_activeTab, x, y, w, h, visible, hostWindowNumber);
            if (!raise && _lastSentBounds == nextBounds)
                return;
            _lastSentBounds = nextBounds;
            _ = SendTabCommandAsync(_activeTab, new { cmd = "syncBounds", x, y, width = w, height = h, visible, raise, hostWindowNumber, scale });
        }
        catch { }
    }

    private void RemoveTab(TabSession session, bool killProcess)
    {
        if (session.IsClosing)
            return;
        session.IsClosing = true;

        if (!_tabs.Remove(session))
            return;

        if (killProcess)
        {
            _ = Task.Run(async () =>
            {
                try { await SendTabCommandAsync(session, new { cmd = "shutdown" }, timeoutMs: 600).ConfigureAwait(false); } catch { }
                session.RpcClient.Dispose();
                await Task.Delay(600).ConfigureAwait(false);
                try { if (!IsProcessExited(session.Process)) session.Process.Kill(entireProcessTree: true); } catch { }
            });
        }
        else
        {
            session.RpcClient.Dispose();
        }

        if (_activeTab == session)
        {
            _activeTab = null;
            if (_tabs.Count > 0)
                SelectTab(_tabs[^1]);
            else
            {
                UpdateOverlaysForActiveTab();
                UpdateStatusBar();
            }
        }

        RebuildTabBar();
    }

    private void UpdateOverlaysForActiveTab()
    {
        if (_activeTab is null)
        {
            AbyssalOverlay.IsVisible = false;
            LoadingOverlay.IsVisible = true;
            LoadingText.Text = "Click + to open an account tab";
            if (FlashUtil.UseIosurfaceMode)
            {
                GameSurfaceHost.IsVisible = false;
                GameSurfaceHost.ClearSurface();
            }
            return;
        }

        if (_activeTab.Abyssal)
        {
            AbyssalOverlay.IsVisible = true;
            LoadingOverlay.IsVisible = false;
            if (FlashUtil.UseIosurfaceMode)
                GameSurfaceHost.IsVisible = false;
            return;
        }

        AbyssalOverlay.IsVisible = false;
        LoadingOverlay.IsVisible = !_activeTab.Loaded;
        if (FlashUtil.UseIosurfaceMode)
            GameSurfaceHost.IsVisible = _activeTab.Loaded && IsVisible && WindowState != WindowState.Minimized;
        if (!_activeTab.Loaded)
            LoadingText.Text = $"Starting Flash client for {_activeTab.DisplayName}...";
    }

    private void RebuildTabBar()
    {
        TabsPanel.Children.Clear();
        foreach (TabSession tab in _tabs)
        {
            bool isSelected = tab == _activeTab;

            StackPanel content = new()
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (tab.Abyssal)
            {
                content.Children.Add(new MaterialIcon
                {
                    Kind = MaterialIconKind.MonitorOff,
                    Width = 12,
                    Height = 12,
                    Foreground = Brush.Parse("#A3A3A3"),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            else
            {
                content.Children.Add(new Border
                {
                    Width = 5,
                    Height = 5,
                    CornerRadius = new CornerRadius(0),
                    Background = tab.ScriptRunning ? Brush.Parse("#34D399") : (tab.LoggedIn ? Brush.Parse("#60A5FA") : Brush.Parse("#52525B")),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            content.Children.Add(new TextBlock
            {
                Text = tab.DisplayName,
                FontSize = 11.5,
                FontWeight = isSelected ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = isSelected ? Brush.Parse("#F8FAFC") : Brush.Parse("#94A3B8"),
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 135,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            Button closeBtn = new()
            {
                Width = 16,
                Height = 16,
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Content = new MaterialIcon { Kind = MaterialIconKind.Close, Width = 10, Height = 10, Foreground = Brush.Parse("#64748B") },
                VerticalAlignment = VerticalAlignment.Center
            };
            TabSession captured = tab;
            closeBtn.Click += (_, ev) =>
            {
                ev.Handled = true;
                RemoveTab(captured, killProcess: true);
            };
            content.Children.Add(closeBtn);

            Button tabBtn = new()
            {
                Content = content,
                Height = 33,
                Padding = new Thickness(12, 0, 8, 0),
                CornerRadius = new CornerRadius(0),
                BorderThickness = isSelected ? new Thickness(0, 2, 1, 0) : new Thickness(0, 0, 1, 0),
                Background = isSelected ? Brush.Parse("#151820") : Brushes.Transparent,
                BorderBrush = isSelected ? Brush.Parse("#E11D48") : Brush.Parse("#1E222C"),
                VerticalAlignment = VerticalAlignment.Stretch
            };
            tabBtn.Click += (_, _) => SelectTab(captured);

            TabsPanel.Children.Add(tabBtn);
        }

        TabCountText.Text = _tabs.Count == 1 ? "1 tab" : $"{_tabs.Count} tabs";
    }

    private WindowState _stateBeforeFullScreen = WindowState.Normal;
    private bool _gameOnlyFullScreen;
    private bool _skadiDockedBeforeGameOnly;
    private bool _skadiFloatingBeforeGameOnly;
    private bool _hasPreOfficialBounds;
    private double _preOfficialWindowWidth;
    private double _preOfficialWindowHeight;
    private int _preOfficialWindowX;
    private int _preOfficialWindowY;

    private const double OfficialModeDefaultWidth = 960;
    private const double OfficialModeDefaultHeight = 580;

    private void OfficialTitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }
        try { BeginMoveDrag(e); } catch { }
    }
    private long _lastFullScreenToggleTick;

    private void OnMacFullScreenShortcutKeyDown(object? sender, KeyEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Meta))
            return;

        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        bool isZero = e.Key is Key.D0 or Key.NumPad0;

        if ((isZero && !shift && !ctrl && !alt) || (e.Key == Key.F && shift && !ctrl && !alt))
        {
            ToggleGameOnlyFullScreen();
            e.Handled = true;
        }
        else if ((isZero && shift && !ctrl && !alt) || (e.Key == Key.F && ctrl && !shift && !alt))
        {
            ToggleFullScreen();
            e.Handled = true;
        }
    }

    private void NativeToggleGameOnlyFullScreen_Click(object? sender, EventArgs e) => ToggleGameOnlyFullScreen();
    private void NativeToggleFullScreen_Click(object? sender, EventArgs e) => ToggleFullScreen();
    private void MenuToggleGameOnlyFullScreen_Click(object? sender, RoutedEventArgs e) => ToggleGameOnlyFullScreen();
    private void MenuToggleFullScreen_Click(object? sender, RoutedEventArgs e) => ToggleFullScreen();

    private void ToggleFullScreen()
    {
        long now = Environment.TickCount64;
        if (now - _lastFullScreenToggleTick < 150)
            return;
        _lastFullScreenToggleTick = now;

        WindowState targetFull = FlashUtil.UseIosurfaceMode ? WindowState.FullScreen : WindowState.Maximized;
        if (WindowState == targetFull)
        {
            WindowState = _stateBeforeFullScreen;
            return;
        }

        _stateBeforeFullScreen = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
        WindowState = targetFull;
    }

    private void ToggleGameOnlyFullScreen()
    {
        long now = Environment.TickCount64;
        if (now - _lastFullScreenToggleTick < 150)
            return;
        _lastFullScreenToggleTick = now;

        ApplyGameOnlyChrome(!_gameOnlyFullScreen);
    }

    private void ApplyGameOnlyChrome(bool on)
    {
        _gameOnlyFullScreen = on;
        TabBarBorder.IsVisible = !on;
        ToolbarBorder.IsVisible = !on;
        StatusBarBorder.IsVisible = !on;

        if (on)
        {
            if (WindowState == WindowState.Normal)
            {
                _preOfficialWindowWidth = Width > 0 ? Width : Bounds.Width;
                _preOfficialWindowHeight = Height > 0 ? Height : Bounds.Height;
                _preOfficialWindowX = Position.X;
                _preOfficialWindowY = Position.Y;
                _hasPreOfficialBounds = _preOfficialWindowWidth >= MinWidth && _preOfficialWindowHeight >= MinHeight;
            }

            _skadiDockedBeforeGameOnly = SkadiLeftDockHost.IsVisible || SkadiRightDockHost.IsVisible;
            SkadiLeftDockHost.IsVisible = false;
            SkadiRightDockHost.IsVisible = false;
            _skadiFloatingBeforeGameOnly = _skadiPoppedOut && _rawTcpWindow is not null && _rawTcpWindow.Window.IsVisible;
            if (_skadiFloatingBeforeGameOnly)
                _rawTcpWindow!.Window.Hide();

            Title = "Artix Game Launcher";
            if (OperatingSystem.IsMacOS())
            {
                ExtendClientAreaToDecorationsHint = true;
                ExtendClientAreaTitleBarHeightHint = 28;
                OfficialTitleBarBorder.IsVisible = WindowState != WindowState.FullScreen;
            }
            SetMacWindowLightTitlebar(true);

            if (WindowState == WindowState.Normal)
            {
                Width = OfficialModeDefaultWidth;
                Height = OfficialModeDefaultHeight;
                try
                {
                    var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
                    if (screen is not null)
                    {
                        double scale = screen.Scaling > 0 ? screen.Scaling : 1.0;
                        double workW = screen.WorkingArea.Width / scale;
                        double workH = screen.WorkingArea.Height / scale;
                        if (workW < 1000 && screen.WorkingArea.Width >= 1000)
                        {
                            scale = 1.0;
                            workW = screen.WorkingArea.Width;
                            workH = screen.WorkingArea.Height;
                        }
                        int cx = screen.WorkingArea.X + (int)Math.Round(Math.Max(0, (workW - OfficialModeDefaultWidth) / 2.0) * scale);
                        int cy = screen.WorkingArea.Y + (int)Math.Round(Math.Max(0, (workH - OfficialModeDefaultHeight) / 2.0) * scale);
                        Position = new PixelPoint(cx, cy);
                    }
                }
                catch { }
            }
        }
        else
        {
            OfficialTitleBarBorder.IsVisible = false;
            if (OperatingSystem.IsMacOS())
            {
                ExtendClientAreaToDecorationsHint = false;
                ExtendClientAreaTitleBarHeightHint = -1;
            }

            if (_skadiDockedBeforeGameOnly && !_skadiPoppedOut)
            {
                SkadiLeftDockHost.IsVisible = _skadiLeftWingVisible;
                SkadiRightDockHost.IsVisible = _skadiRightWingVisible;
            }
            if (_skadiFloatingBeforeGameOnly && _skadiPoppedOut && _rawTcpWindow is not null)
            {
                _rawTcpWindow.Window.Show();
                if (SkadiToggleButton is not null)
                    SkadiToggleButton.IsChecked = true;
            }
            _skadiDockedBeforeGameOnly = false;
            _skadiFloatingBeforeGameOnly = false;
            SetMacWindowLightTitlebar(false);

            if (_hasPreOfficialBounds && WindowState == WindowState.Normal)
            {
                Width = _preOfficialWindowWidth;
                Height = _preOfficialWindowHeight;
                Position = new PixelPoint(_preOfficialWindowX, _preOfficialWindowY);
            }
            _hasPreOfficialBounds = false;
            UpdateStatusBar();
        }

        try
        {
            NativeMenu? root = NativeMenu.GetMenu(this);
            if (root?.Items is not null)
            {
                foreach (NativeMenuItemBase top in root.Items)
                {
                    if (top is NativeMenuItem topItem && topItem.Menu?.Items is not null)
                    {
                        foreach (NativeMenuItemBase sub in topItem.Menu.Items)
                        {
                            if (sub is NativeMenuItem item && string.Equals(item.Header, "Official Mode", StringComparison.Ordinal))
                            {
                                item.IsChecked = on;
                                break;
                            }
                        }
                    }
                }
            }
        }
        catch { }

        _lastSentBounds = null;
        GameSurfaceHost.ForceRefreshNativeLayout();
        ScheduleSyncActiveTabBounds(raise: !FlashUtil.UseIosurfaceMode);
        Dispatcher.UIThread.Post(() =>
        {
            _lastSentBounds = null;
            GameSurfaceHost.ForceRefreshNativeLayout();
            ScheduleSyncActiveTabBounds(raise: !FlashUtil.UseIosurfaceMode);
            if (on && FlashUtil.UseIosurfaceMode)
                ViewportContainer.Focus();
        }, DispatcherPriority.Background);
        _ = Task.Run(async () =>
        {
            foreach (int delayMs in new[] { 350, 700 })
            {
                await Task.Delay(delayMs).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() =>
                {
                    if (_closing)
                        return;
                    _lastSentBounds = null;
                    GameSurfaceHost.ForceRefreshNativeLayout();
                    SyncActiveTabBounds(raise: false);
                }, DispatcherPriority.Background);
            }
        });
    }

    private void UpdateStatusBar()
    {
        if (_activeTab is null)
        {
            StatusText.Text = "No active tab";
            Title = _gameOnlyFullScreen ? "Artix Game Launcher" : "MacSkua";
            return;
        }

        string mode = _activeTab.Abyssal ? " (Abyssal)" : "";
        string autoTag = _activeTab.AutoRunning ? " · Auto" : "";
        string script = _activeTab.ScriptRunning ? $" · {_activeTab.ScriptName}" : "";
        string map = !string.IsNullOrWhiteSpace(_activeTab.Map) ? $" · {_activeTab.Map}" : "";
        string hp = _activeTab.MaxHp > 0 ? $" · HP {_activeTab.Hp}/{_activeTab.MaxHp}" : "";
        StatusText.Text = $"{_activeTab.DisplayName}{mode}{map}{hp}{autoTag}{script}";
        Title = _gameOnlyFullScreen ? "Artix Game Launcher" : $"MacSkua — {_activeTab.DisplayName}{mode}";
    }

    private sealed record TabStatusUpdate(
        bool IsLite,
        bool Loaded,
        bool LoggedIn,
        string? Username,
        string Map,
        string FullMap,
        string Cell,
        string Pad,
        string ClassName,
        int Hp,
        int MaxHp,
        int Mp,
        int MaxMp,
        bool ScriptRunning,
        bool HasToolWindow,
        string ScriptName,
        bool Abyssal,
        bool LagKiller,
        bool DisableFx,
        bool HidePlayers,
        bool AutoRunning,
        string Backend,
        string ServerName,
        string[] Plugins,
        List<(string Action, int QuestId)>? QuestEvents);

    private void ApplyTabStatusOnUiThread(TabSession tab, TabStatusUpdate u)
    {
        bool prevLoggedIn = tab.LoggedIn;
        bool prevScriptRunning = tab.ScriptRunning;
        string prevMap = string.IsNullOrWhiteSpace(tab.FullMap) ? tab.Map : tab.FullMap;
        string prevScript = tab.ScriptName;

        tab.Loaded = u.Loaded;
        tab.LoggedIn = u.LoggedIn;
        if (!string.IsNullOrWhiteSpace(u.Username))
            tab.DisplayName = u.Username;
        if (!u.IsLite)
        {
            tab.Map = u.Map;
            tab.FullMap = u.FullMap;
            tab.Cell = u.Cell;
            tab.Pad = u.Pad;
            if (!string.IsNullOrWhiteSpace(u.ClassName))
                tab.ClassName = u.ClassName;
            if (!string.IsNullOrWhiteSpace(u.ServerName))
                tab.ServerName = u.ServerName;
            tab.Hp = u.Hp;
            tab.MaxHp = u.MaxHp;
            tab.Mp = u.Mp;
            tab.MaxMp = u.MaxMp;

            if (u.LoggedIn && u.MaxHp > 0)
            {
                bool isAlive = u.Hp > 0;
                if (tab.WasAlive && !isAlive)
                {
                    tab.DeathCount++;
                    string loc = string.IsNullOrWhiteSpace(u.FullMap) ? u.Map : u.FullMap;
                    RecordTelemetryEvent(tab.DisplayName, "Death", $"Died in {loc} ({u.Cell})");
                }
                tab.WasAlive = isAlive;
            }
        }
        else if (!u.LoggedIn)
        {
            tab.Map = string.Empty;
            tab.FullMap = string.Empty;
            tab.Cell = string.Empty;
            tab.Pad = string.Empty;
            tab.ClassName = string.Empty;
            tab.ServerName = string.Empty;
        }
        tab.ScriptRunning = u.ScriptRunning;
        tab.HasToolWindow = u.HasToolWindow;
        tab.ScriptName = u.ScriptName;
        tab.Abyssal = u.Abyssal;
        tab.LagKiller = u.LagKiller;
        tab.DisableFx = u.DisableFx;
        tab.HidePlayers = u.HidePlayers;
        tab.AutoRunning = u.AutoRunning;
        tab.Backend = u.Backend;
        if (u.Plugins.Length > 0 || tab.Plugins.Length > 0)
            tab.Plugins = u.Plugins;
        if (u.QuestEvents is { Count: > 0 })
        {
            tab.PendingQuestEvents = u.QuestEvents;
            foreach (var (action, qid) in u.QuestEvents)
                RecordTelemetryEvent(tab.DisplayName, "Quest", $"{action} quest #{qid}");
        }

        if (prevLoggedIn && !u.LoggedIn)
        {
            tab.DisconnectCount++;
            RecordTelemetryEvent(tab.DisplayName, "Disconnect", "Disconnected from server");
        }
        else if (!prevLoggedIn && u.LoggedIn)
        {
            RecordTelemetryEvent(tab.DisplayName, "Reconnect", $"Connected ({tab.ServerName})");
        }

        string curMap = string.IsNullOrWhiteSpace(tab.FullMap) ? tab.Map : tab.FullMap;
        if (u.LoggedIn && !string.IsNullOrWhiteSpace(curMap) && !string.Equals(prevMap, curMap, StringComparison.OrdinalIgnoreCase))
            RecordTelemetryEvent(tab.DisplayName, "Map", $"Joined {curMap}");

        if (!prevScriptRunning && u.ScriptRunning)
            RecordTelemetryEvent(tab.DisplayName, "Script", $"Started {(string.IsNullOrWhiteSpace(u.ScriptName) ? "script" : u.ScriptName)}");
        else if (prevScriptRunning && !u.ScriptRunning)
            RecordTelemetryEvent(tab.DisplayName, "Script", $"Stopped {(string.IsNullOrWhiteSpace(prevScript) ? "script" : prevScript)}");
    }

    private async Task PollTabsStatusAsync()
    {
        if (_closing || _tabs.Count == 0)
            return;

        TabSession activeSnapshot = _activeTab!;
        string skadiLeader = _rawTcpWindow?.ActiveLeaderUsername ?? string.Empty;
        TabSession[] snapshot = _tabs.ToArray();
        List<(TabSession Tab, TabStatusUpdate Status)> results = new(snapshot.Length);

        foreach (TabSession tab in snapshot)
        {
            if (tab.IsClosing || IsProcessExited(tab.Process)) continue;
            bool isSkadiLeaderTab = !string.IsNullOrWhiteSpace(skadiLeader)
                && string.Equals(tab.DisplayName, skadiLeader, StringComparison.OrdinalIgnoreCase);
            bool isLite = tab != activeSnapshot && !isSkadiLeaderTab;
            TabStatusUpdate? status = await FetchTabStatusAsync(tab, isLite).ConfigureAwait(false);
            if (status is not null)
                results.Add((tab, status));
        }

        if (results.Count == 0)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (_closing)
                return;

            bool changed = false;
            List<TabSession>? newlyLoaded = null;
            List<(string Leader, List<(string Action, int QuestId)> Events)>? questSyncBatch = null;
            bool activeToolWindowClosed = false;

            foreach (var (tab, status) in results)
            {
                if (tab.IsClosing || !_tabs.Contains(tab))
                    continue;

                string oldName = tab.DisplayName;
                bool oldRunning = tab.ScriptRunning;
                bool oldAbyssal = tab.Abyssal;
                bool oldLoggedIn = tab.LoggedIn;
                bool oldLoaded = tab.Loaded;
                bool oldHasToolWindow = tab.HasToolWindow;

                ApplyTabStatusOnUiThread(tab, status);

                if (tab.PendingQuestEvents is { Count: > 0 } qEvents && !string.IsNullOrWhiteSpace(tab.DisplayName))
                {
                    questSyncBatch ??= new List<(string, List<(string, int)>)>();
                    questSyncBatch.Add((tab.DisplayName, qEvents));
                    tab.PendingQuestEvents = null;
                }
                if (!oldLoaded && tab.Loaded)
                {
                    newlyLoaded ??= new List<TabSession>();
                    newlyLoaded.Add(tab);
                }
                if (tab == _activeTab && oldHasToolWindow && !tab.HasToolWindow)
                {
                    activeToolWindowClosed = true;
                }
                if (oldName != tab.DisplayName || oldRunning != tab.ScriptRunning ||
                    oldAbyssal != tab.Abyssal || oldLoggedIn != tab.LoggedIn ||
                    oldLoaded != tab.Loaded)
                {
                    changed = true;
                }
            }

            if (questSyncBatch is not null && _rawTcpWindow is not null)
            {
                foreach (var (leaderName, events) in questSyncBatch)
                    _rawTcpWindow.ForwardLeaderQuestEvents(leaderName, events);
            }
            if (_rawTcpWindow is not null)
            {
                foreach (TabSession t in _tabs)
                {
                    if (!t.IsClosing && t.LoggedIn && !string.IsNullOrWhiteSpace(t.DisplayName) &&
                        (!string.IsNullOrWhiteSpace(t.FullMap) || !string.IsNullOrWhiteSpace(t.ClassName)))
                        _rawTcpWindow.ForwardLeaderMap(t.DisplayName, t.FullMap, t.Cell, t.Pad, t.ClassName);
                }
            }
            if (newlyLoaded is not null)
            {
                foreach (TabSession loadedTab in newlyLoaded)
                {
                    if (loadedTab == _activeTab)
                        SyncActiveTabBounds(raise: true);
                    else
                        _ = SendTabCommandAsync(loadedTab, new { cmd = "syncBounds", x = 0, y = 0, width = 960, height = 540, visible = false, raise = false });
                    if (_sameRoomEnabled && _sameRoomNumber > 0)
                        _ = SendTabCommandAsync(loadedTab, new { cmd = "setSameRoom", enabled = true, roomNumber = _sameRoomNumber });
                }
            }
            if (!FlashUtil.UseIosurfaceMode && activeToolWindowClosed && !_hideForUnfocusedApp && _activeTab is not null)
            {
                SyncActiveTabBounds(raise: true);
            }
            if (_activeTab is not null)
            {
                SyncActiveToolbarToggles(_activeTab);
                UpdateOverlaysForActiveTab();
                RebuildPluginsMenu();
                UpdateStatusBar();
            }
            if (changed)
            {
                RebuildTabBar();
                _rawTcpWindow?.RefreshLeaders();
            }
        });
    }

    private void SyncActiveToolbarToggles(TabSession tab)
    {
        ActiveAbyssalToggle.IsChecked = tab.Abyssal;
        ActiveAutoToggle.IsChecked = tab.AutoRunning;
        SyncArmyToolbarToggles();
    }

    private void SyncArmyToolbarToggles()
    {
        TabSession[] live = _tabs.Where(t => !t.IsClosing).ToArray();
        bool hasTabs = live.Length > 0;
        ArmyAbyssalAllToggle.IsChecked = hasTabs && live.All(t => t.Abyssal);
        ArmyLagKillerAllToggle.IsChecked = hasTabs && live.All(t => t.LagKiller);
        ArmyDisableFxAllToggle.IsChecked = hasTabs && live.All(t => t.DisableFx);
        ArmyHidePlayersAllToggle.IsChecked = hasTabs && live.All(t => t.HidePlayers);
    }

    private static async Task<TabStatusUpdate?> FetchTabStatusAsync(TabSession tab, bool lite = false)
    {
        string? resp = await SendTabCommandAsync(tab, new { cmd = "getStatus", lite }).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(resp))
            return null;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(resp);
            JsonElement root = doc.RootElement;
            if (!root.TryGetProperty("ok", out var okEl) || !okEl.GetBoolean())
                return null;

            bool loaded = root.TryGetProperty("loaded", out var lEl) && lEl.GetBoolean();
            bool loggedIn = root.TryGetProperty("loggedIn", out var liEl) && liEl.GetBoolean();
            string? username = root.TryGetProperty("username", out var uEl) ? uEl.GetString() : null;
            string map = root.TryGetProperty("map", out var mEl) ? (mEl.GetString() ?? string.Empty) : string.Empty;
            string fullMap = root.TryGetProperty("fullMap", out var fmEl) ? (fmEl.GetString() ?? string.Empty) : string.Empty;
            string cell = root.TryGetProperty("cell", out var cEl) ? (cEl.GetString() ?? string.Empty) : string.Empty;
            string pad = root.TryGetProperty("pad", out var padEl) ? (padEl.GetString() ?? string.Empty) : string.Empty;
            string className = root.TryGetProperty("className", out var cnEl) ? (cnEl.GetString() ?? string.Empty) : string.Empty;
            string serverName = root.TryGetProperty("serverName", out var srvEl) ? (srvEl.GetString() ?? string.Empty) : string.Empty;
            int hp = root.TryGetProperty("hp", out var hpEl) ? hpEl.GetInt32() : 0;
            int maxHp = root.TryGetProperty("maxHp", out var mhpEl) ? mhpEl.GetInt32() : 0;
            int mp = root.TryGetProperty("mp", out var mpEl) ? mpEl.GetInt32() : 0;
            int maxMp = root.TryGetProperty("maxMp", out var mmpEl) ? mmpEl.GetInt32() : 0;
            bool scriptRunning = root.TryGetProperty("scriptRunning", out var srEl) && srEl.GetBoolean();
            bool hasToolWindow = root.TryGetProperty("hasToolWindow", out var htwEl) && htwEl.GetBoolean();
            string scriptName = root.TryGetProperty("scriptName", out var snEl) ? (snEl.GetString() ?? string.Empty) : string.Empty;
            bool abyssal = root.TryGetProperty("abyssal", out var aEl)
                ? aEl.GetBoolean()
                : (root.TryGetProperty("headless", out var hEl) && hEl.GetBoolean());
            bool lagKiller = root.TryGetProperty("lagKiller", out var lkEl) && lkEl.GetBoolean();
            bool disableFx = root.TryGetProperty("disableFx", out var fxEl) && fxEl.GetBoolean();
            bool hidePlayers = root.TryGetProperty("hidePlayers", out var hpvEl) && hpvEl.GetBoolean();
            bool autoRunning = root.TryGetProperty("autoRunning", out var arEl) && arEl.GetBoolean();
            string backend = root.TryGetProperty("backend", out var bkEl) ? (bkEl.GetString() ?? string.Empty) : string.Empty;

            string[] plugins = Array.Empty<string>();
            if (root.TryGetProperty("plugins", out var plEl) && plEl.ValueKind == JsonValueKind.Array)
            {
                plugins = plEl.EnumerateArray()
                    .Select(x => x.GetString() ?? string.Empty)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .ToArray();
            }

            List<(string, int)>? events = null;
            if (root.TryGetProperty("questEvents", out var qeEl) && qeEl.ValueKind == JsonValueKind.Array && qeEl.GetArrayLength() > 0)
            {
                events = new List<(string, int)>();
                foreach (JsonElement item in qeEl.EnumerateArray())
                {
                    string action = item.TryGetProperty("action", out var actEl) ? (actEl.GetString() ?? string.Empty) : string.Empty;
                    int id = item.TryGetProperty("id", out var idEl) ? idEl.GetInt32() : 0;
                    if (id > 0 && !string.IsNullOrWhiteSpace(action))
                        events.Add((action, id));
                }
                if (events.Count == 0)
                    events = null;
            }

            return new TabStatusUpdate(
                lite, loaded, loggedIn, username, map, fullMap, cell, pad, className,
                hp, maxHp, mp, maxMp, scriptRunning, hasToolWindow, scriptName,
                abyssal, lagKiller, disableFx, hidePlayers, autoRunning, backend,
                serverName, plugins, events);
        }
        catch
        {
            return null;
        }
    }

    private static Task<string?> SendTabCommandAsync(TabSession tab, object payload, int timeoutMs = 1500)
    {
        return tab.RpcClient.SendAsync(payload, timeoutMs);
    }

    private Process? _managerProcess;
    private ISkadiWindow? _rawTcpWindow;
    private bool _skadiDocksVisible;
    private double _preSkadiWindowWidth = 1060;
    private double _preSkadiWindowHeight = 680;
    private int _preSkadiWindowX;
    private int _preSkadiWindowY;
    private const double SkadiLeftDockWidth = 226;
    private const double SkadiRightDockWidth = 248;

    private void TryApplySkadiToolbarIcon()
    {
        try
        {
            var icon = SkadiModuleLoader.TryLoad()?.GetToolbarIcon();
            if (icon is not null && SkadiToolbarIcon is not null && SkadiFallbackIcon is not null)
            {
                SkadiToolbarIcon.Source = icon;
                SkadiToolbarIcon.IsVisible = true;
                SkadiFallbackIcon.IsVisible = false;
            }
        }
        catch { }
    }

    private void NativeOpenRawTcp_Click(object? sender, EventArgs e) => OpenRawTcp_Click(sender, new RoutedEventArgs());

    private bool _legacySkadiEventsWired;

    private void OpenRawTcp_Click(object? sender, RoutedEventArgs e)
    {
        if (_gameOnlyFullScreen)
            ApplyGameOnlyChrome(false);

        if (_rawTcpWindow is null)
        {
            ISkadiModule? skadi = SkadiModuleLoader.TryLoad(out string? skadiError);
            if (skadi is null)
            {
                if (SkadiToggleButton is not null)
                    SkadiToggleButton.IsChecked = false;

                var dialog = new Window
                {
                    Title = "SKADI Assistant Module",
                    Width = 440,
                    Height = 190,
                    CanResize = false,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Content = new StackPanel
                    {
                        Margin = new Thickness(18),
                        Spacing = 12,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = "SKADI Assistant module is not installed",
                                FontSize = 14,
                                FontWeight = FontWeight.SemiBold
                            },
                            new TextBlock
                            {
                                Text = skadiError ?? "Place MacSkua.Skadi.dll inside Modules/SKADI/ (from https://github.com/WStratos1101/SKADI).",
                                TextWrapping = TextWrapping.Wrap,
                                FontSize = 12
                            }
                        }
                    }
                };
                dialog.ShowDialog(this);
                return;
            }

            _rawTcpWindow = skadi.CreateWindow(this);
            _rawTcpWindow.LauncherSkillPreferenceChanged += (_, _) =>
            {
                Dispatcher.UIThread.Post(PushSkadiSkillContextToAllTabs);
            };
            _rawTcpWindow.Window.PropertyChanged += (_, propArgs) =>
            {
                if (propArgs.Property == IsVisibleProperty && _skadiPoppedOut && !_closing)
                {
                    bool visibleNow = _rawTcpWindow?.Window.IsVisible == true;
                    if (SkadiToggleButton is not null)
                        SkadiToggleButton.IsChecked = visibleNow;
                    UpdateSkadiWingButtonsUi();
                    PushSkadiSkillContextToAllTabs();
                }
            };
            if (_sameRoomEnabled && _sameRoomNumber > 0)
                _rawTcpWindow.SetSameRoomFromHost(true, _sameRoomNumber);
        }

        if (_skadiPoppedOut)
        {
            if (_rawTcpWindow.Window.IsVisible)
            {
                _rawTcpWindow.Window.Hide();
                if (SkadiToggleButton is not null)
                    SkadiToggleButton.IsChecked = false;
            }
            else
            {
                _rawTcpWindow.RefreshLeaders();
                _rawTcpWindow.Window.Show();
                _rawTcpWindow.Window.Activate();
                if (SkadiToggleButton is not null)
                    SkadiToggleButton.IsChecked = true;
            }
            UpdateSkadiWingButtonsUi();
            return;
        }

        if (SkadiLeftDockHost.Child is not null && SkadiRightDockHost.Child is not null)
        {
            SetSkadiDocksVisible(!_skadiDocksVisible);
            return;
        }

        if (_rawTcpWindow.LeftDockControl is Control leftCtrl &&
            _rawTcpWindow.RightDockControl is Control rightCtrl)
        {
            SkadiLeftDockHost.Child = leftCtrl;
            SkadiRightDockHost.Child = rightCtrl;

            SetSkadiDocksVisible(!_skadiDocksVisible);
            return;
        }

        _rawTcpWindow.RefreshLeaders();
        if (!_legacySkadiEventsWired)
        {
            _legacySkadiEventsWired = true;
            _rawTcpWindow.Window.Closed += (_, _) =>
            {
                _rawTcpWindow = null;
                _legacySkadiEventsWired = false;
            };
            _rawTcpWindow.Window.Opened += (_, _) =>
            {
                if (_rawTcpWindow is not null)
                    SnapSideBySide(_rawTcpWindow.Window);
            };
        }
        if (!_rawTcpWindow.Window.IsVisible)
        {
            _rawTcpWindow.Window.Show();
        }
        else if (_rawTcpWindow.Window.WindowState == WindowState.Minimized)
        {
            _rawTcpWindow.Window.WindowState = WindowState.Normal;
        }
        SnapSideBySide(_rawTcpWindow.Window);
        _rawTcpWindow.Window.Activate();
    }

    private bool _skadiLeftWingVisible = true;
    private bool _skadiRightWingVisible = true;
    private bool _skadiPoppedOut;

    private void UpdateSkadiWingButtonsUi()
    {
        if (SkadiWingControlsPanel is null)
            return;

        bool showStrip = _skadiDocksVisible || _skadiPoppedOut;
        SkadiWingControlsPanel.IsVisible = showStrip;
        if (SkadiLeftWingButton is not null)
            SkadiLeftWingButton.IsVisible = _skadiDocksVisible && !_skadiPoppedOut;
        if (SkadiRightWingButton is not null)
            SkadiRightWingButton.IsVisible = _skadiDocksVisible && !_skadiPoppedOut;

        if (SkadiLeftWingGlyph is not null)
        {
            SkadiLeftWingGlyph.Text = _skadiLeftWingVisible ? "◀" : "▶";
            SkadiLeftWingGlyph.Opacity = _skadiLeftWingVisible ? 1.0 : 0.45;
        }
        if (SkadiRightWingGlyph is not null)
        {
            SkadiRightWingGlyph.Text = _skadiRightWingVisible ? "▶" : "◀";
            SkadiRightWingGlyph.Opacity = _skadiRightWingVisible ? 1.0 : 0.45;
        }
        if (SkadiPopoutGlyph is not null)
        {
            SkadiPopoutGlyph.Text = _skadiPoppedOut ? "⊟" : "⧉";
            ToolTip.SetTip(SkadiPopoutButton, _skadiPoppedOut
                ? "Re-dock SKADI back into MacSkua Left/Right wings"
                : "Pop-out SKADI into standalone floating window (⧉)");
        }
    }

    private int _skadiLayoutSyncGen;

    private void RefreshViewportAfterSkadiLayoutChange()
    {
        int gen = Interlocked.Increment(ref _skadiLayoutSyncGen);
        _lastSentBounds = null;
        ViewportContainer.InvalidateArrange();
        GameSurfaceHost.ForceRefreshNativeLayout();
        ScheduleSyncActiveTabBounds(raise: false);

        Dispatcher.UIThread.Post(() =>
        {
            if (_closing || Volatile.Read(ref _skadiLayoutSyncGen) != gen)
                return;
            _lastSentBounds = null;
            ViewportContainer.InvalidateArrange();
            GameSurfaceHost.ForceRefreshNativeLayout();
            SyncActiveTabBounds(raise: false);
        }, DispatcherPriority.Render);

        _ = Task.Run(async () =>
        {
            foreach (int delayMs in new[] { 60, 120, 180 })
            {
                await Task.Delay(delayMs).ConfigureAwait(false);
                if (_closing || Volatile.Read(ref _skadiLayoutSyncGen) != gen)
                    return;
                Dispatcher.UIThread.Post(() =>
                {
                    if (_closing || Volatile.Read(ref _skadiLayoutSyncGen) != gen)
                        return;
                    _lastSentBounds = null;
                    ViewportContainer.InvalidateArrange();
                    GameSurfaceHost.ForceRefreshNativeLayout();
                    SyncActiveTabBounds(raise: false);
                }, DispatcherPriority.Background);
            }
        });
    }

    private void SkadiLeftWing_Click(object? sender, RoutedEventArgs e)
    {
        if (!_skadiDocksVisible || _skadiPoppedOut)
            return;

        _skadiLeftWingVisible = !_skadiLeftWingVisible;
        SkadiLeftDockHost.IsVisible = _skadiLeftWingVisible;
        UpdateSkadiWingButtonsUi();
        RefreshViewportAfterSkadiLayoutChange();
    }

    private void SkadiRightWing_Click(object? sender, RoutedEventArgs e)
    {
        if (!_skadiDocksVisible || _skadiPoppedOut)
            return;

        _skadiRightWingVisible = !_skadiRightWingVisible;
        SkadiRightDockHost.IsVisible = _skadiRightWingVisible;
        UpdateSkadiWingButtonsUi();
        RefreshViewportAfterSkadiLayoutChange();
    }

    private void SkadiPopout_Click(object? sender, RoutedEventArgs e)
    {
        if (_rawTcpWindow is null)
            return;

        if (!_skadiPoppedOut)
        {
            SkadiLeftDockHost.IsVisible = false;
            SkadiRightDockHost.IsVisible = false;
            SkadiLeftDockHost.Child = null;
            SkadiRightDockHost.Child = null;
            _skadiDocksVisible = false;
            _skadiPoppedOut = true;

            if (WindowState == WindowState.Normal && _preSkadiWindowWidth >= MinWidth)
            {
                Width = _preSkadiWindowWidth;
                if (_preSkadiWindowHeight >= MinHeight)
                    Height = _preSkadiWindowHeight;
                Position = new PixelPoint(_preSkadiWindowX, _preSkadiWindowY);
            }

            _rawTcpWindow.RestoreStandaloneDocks();
            _rawTcpWindow.OnDockVisibilityChanged(true);
            _rawTcpWindow.RefreshLeaders();
            _rawTcpWindow.Window.Show();
            SnapSideBySide(_rawTcpWindow.Window);
            _rawTcpWindow.Window.Activate();

            if (SkadiToggleButton is not null)
                SkadiToggleButton.IsChecked = true;
            UpdateSkadiWingButtonsUi();
            PushSkadiSkillContextToAllTabs();
            RefreshViewportAfterSkadiLayoutChange();
        }
        else
        {
            _rawTcpWindow.Window.Hide();
            _skadiPoppedOut = false;
            _skadiLeftWingVisible = true;
            _skadiRightWingVisible = true;

            if (_rawTcpWindow.LeftDockControl is Control leftCtrl)
                SkadiLeftDockHost.Child = leftCtrl;
            if (_rawTcpWindow.RightDockControl is Control rightCtrl)
                SkadiRightDockHost.Child = rightCtrl;

            SetSkadiDocksVisible(true, preservePreSkadiBounds: true);
            UpdateSkadiWingButtonsUi();
        }
    }

    private void SetSkadiDocksVisible(bool visible, bool preservePreSkadiBounds = false)
    {
        if (_skadiDocksVisible == visible)
            return;

        _skadiDocksVisible = visible;
        if (SkadiToggleButton is not null)
            SkadiToggleButton.IsChecked = visible;

        try
        {
            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            double scale = screen is not null && screen.Scaling > 0 ? screen.Scaling : 1.0;
            double workW = screen is not null ? screen.WorkingArea.Width / scale : 1440;
            double workH = screen is not null ? screen.WorkingArea.Height / scale : 860;
            if (screen is not null && workW < 1000 && screen.WorkingArea.Width >= 1000)
            {
                scale = 1.0;
                workW = screen.WorkingArea.Width;
                workH = screen.WorkingArea.Height;
            }

            int workLeft = screen?.WorkingArea.X ?? 0;
            int workTop = screen?.WorkingArea.Y ?? 0;

            if (visible)
            {
                if (!preservePreSkadiBounds)
                {
                    _preSkadiWindowWidth = Width > 0 ? Width : Bounds.Width;
                    _preSkadiWindowHeight = Height > 0 ? Height : Bounds.Height;
                    _preSkadiWindowX = Position.X;
                    _preSkadiWindowY = Position.Y;
                }

                _skadiLeftWingVisible = true;
                _skadiRightWingVisible = true;
                SkadiLeftDockHost.IsVisible = true;
                SkadiRightDockHost.IsVisible = true;

                if (WindowState == WindowState.Maximized)
                    WindowState = WindowState.Normal;

                if (WindowState == WindowState.Normal)
                {
                    double maxNonFullW = Math.Max(1180, workW - 56);
                    double desiredW = Math.Max(_preSkadiWindowWidth + SkadiLeftDockWidth + SkadiRightDockWidth, 1380);
                    double targetW = Math.Min(maxNonFullW, desiredW);

                    double maxNonFullH = Math.Max(600, workH - 56);
                    double targetH = Math.Clamp(_preSkadiWindowHeight, 640, Math.Min(680, maxNonFullH));

                    int targetX = workLeft + (int)Math.Round(Math.Max(0, (workW - targetW) / 2.0) * scale);
                    int targetY = Math.Max(workTop + (int)Math.Round(12 * scale), _preSkadiWindowY);

                    Width = targetW;
                    Height = targetH;
                    Position = new PixelPoint(targetX, targetY);
                }

                _rawTcpWindow?.OnDockVisibilityChanged(true);
                _rawTcpWindow?.RefreshLeaders();
                UpdateSkadiWingButtonsUi();
                RefreshViewportAfterSkadiLayoutChange();
            }
            else
            {
                SkadiLeftDockHost.IsVisible = false;
                SkadiRightDockHost.IsVisible = false;

                if (WindowState == WindowState.Normal && _preSkadiWindowWidth >= MinWidth)
                {
                    Width = _preSkadiWindowWidth;
                    if (_preSkadiWindowHeight >= MinHeight)
                        Height = _preSkadiWindowHeight;
                    Position = new PixelPoint(_preSkadiWindowX, _preSkadiWindowY);
                }

                _rawTcpWindow?.OnDockVisibilityChanged(false);
                UpdateSkadiWingButtonsUi();
                RefreshViewportAfterSkadiLayoutChange();
            }
        }
        catch
        {
            SkadiLeftDockHost.IsVisible = visible;
            SkadiRightDockHost.IsVisible = visible;
            UpdateSkadiWingButtonsUi();
        }
        finally
        {
            PushSkadiSkillContextToAllTabs();
        }
    }

    private bool IsSkadiPanelOpen()
    {
        if (_skadiDocksVisible)
            return true;
        if (_skadiPoppedOut && _rawTcpWindow?.Window.IsVisible == true)
            return true;
        if (_skadiDockedBeforeGameOnly || _skadiFloatingBeforeGameOnly)
            return true;
        return false;
    }

    private void PushSkadiSkillContextToAllTabs()
    {
        if (_closing)
            return;

        bool skadiOpen = IsSkadiPanelOpen();
        string skillPreset = _rawTcpWindow?.SelectedSkillPreset ?? string.Empty;
        foreach (TabSession tab in _tabs.ToArray())
        {
            if (tab.IsClosing || IsProcessExited(tab.Process))
                continue;
            _ = SendTabCommandAsync(tab, new { cmd = "syncSkadiSkillContext", skadiOpen, skillPreset });
        }
    }

    public IReadOnlyList<string> GetOpenTabUsernames()
    {
        return _tabs
            .Where(t => !t.IsClosing && !string.IsNullOrWhiteSpace(t.DisplayName))
            .Select(t => t.DisplayName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public string? TryGetOpenTabMap(string username)
    {
        if (!string.IsNullOrWhiteSpace(username) &&
            username.StartsWith("map:", StringComparison.OrdinalIgnoreCase))
        {
            string targetPrefix = username["map:".Length..].Trim() + "-";
            TabSession? matchingTab = _tabs.FirstOrDefault(t =>
                !t.IsClosing &&
                !string.IsNullOrWhiteSpace(t.FullMap) &&
                t.FullMap.StartsWith(targetPrefix, StringComparison.OrdinalIgnoreCase));
            if (matchingTab is not null)
                return matchingTab.FullMap;
            return null;
        }

        TabSession? tab = string.IsNullOrWhiteSpace(username)
            ? _tabs.FirstOrDefault(t => !t.IsClosing && t.LoggedIn)
            : _tabs.FirstOrDefault(t =>
                !t.IsClosing &&
                string.Equals(t.DisplayName, username, StringComparison.OrdinalIgnoreCase));

        if (tab is null)
            return null;

        if (!string.IsNullOrWhiteSpace(tab.FullMap) && tab.FullMap.Contains('-'))
            return tab.FullMap;

        return string.IsNullOrWhiteSpace(tab.Map) ? null : tab.Map;
    }

    public string? TryGetOpenTabClass(string username)
    {
        TabSession? tab = string.IsNullOrWhiteSpace(username)
            ? _tabs.FirstOrDefault(t => !t.IsClosing && t.LoggedIn)
            : _tabs.FirstOrDefault(t =>
                !t.IsClosing &&
                string.Equals(t.DisplayName, username, StringComparison.OrdinalIgnoreCase));

        return tab is null || string.IsNullOrWhiteSpace(tab.ClassName) ? null : tab.ClassName;
    }

    public string? TryGetFirstTabServer()
    {
        TabSession? loggedInTab = _tabs.FirstOrDefault(t =>
            !t.IsClosing && t.LoggedIn && !string.IsNullOrWhiteSpace(t.ServerName));
        if (loggedInTab is not null)
            return loggedInTab.ServerName.Trim();

        TabSession? anyTab = _tabs.FirstOrDefault(t =>
            !t.IsClosing && !string.IsNullOrWhiteSpace(t.ServerName));
        return anyTab?.ServerName.Trim();
    }

    public void SnapSideBySide(Window companion)
    {
        try
        {
            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            if (screen is null)
                return;

            double scale = screen.Scaling > 0 ? screen.Scaling : 1.0;
            PixelRect work = screen.WorkingArea;
            double workW = work.Width / scale;
            double workH = work.Height / scale;
            const double margin = 6;
            const double gap = 8;

            double desiredDockW = Math.Clamp(workW - Width - (margin * 2) - gap, 350, 420);
            double mainW = Math.Min(Width, Math.Max(MinWidth, workW - desiredDockW - (margin * 2) - gap));
            double mainH = Math.Min(Height, workH - (margin * 2));

            if (WindowState == WindowState.Maximized)
                WindowState = WindowState.Normal;

            Width = mainW;
            Height = mainH;
            Position = new PixelPoint(
                work.X + (int)Math.Round(margin * scale),
                work.Y + (int)Math.Round(margin * scale));

            double actualDockW = Math.Max(companion.MinWidth, workW - mainW - (margin * 2) - gap);
            companion.Width = actualDockW;
            companion.Height = mainH;
            companion.Position = new PixelPoint(
                Position.X + (int)Math.Round((mainW + gap) * scale),
                Position.Y);

            ScheduleSyncActiveTabBounds(raise: false);
        }
        catch
        {
        }
    }

    private void NativeOpenManager_Click(object? sender, EventArgs e) => OpenManager_Click(sender, new RoutedEventArgs());

    private static bool TryWakeMacManagerWindow(int expectedPid)
    {
        try
        {
            string portFile = Path.Combine(Path.GetTempPath(), "MacSkuaTabs", "manager.port");
            if (!File.Exists(portFile))
                return false;

            string raw = File.ReadAllText(portFile).Trim();
            string[] parts = raw.Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2
                || !int.TryParse(parts[0], out int pid)
                || !int.TryParse(parts[1], out int port)
                || port <= 0
                || (expectedPid > 0 && pid != expectedPid))
            {
                return false;
            }

            using TcpClient tcp = new();
            if (!tcp.ConnectAsync("127.0.0.1", port).Wait(600))
                return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void OpenManager_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            SuppressDeactivateHideBriefly();

            if (_managerProcess is null || IsProcessExited(_managerProcess))
            {
                Process? existing = Process.GetProcessesByName("MacSkua.Manager").FirstOrDefault(p => !IsProcessExited(p))
                    ?? Process.GetProcessesByName("MacSkua Manager").FirstOrDefault(p => !IsProcessExited(p));
                if (existing is not null)
                    _managerProcess = existing;
            }

            if (_managerProcess is not null && !IsProcessExited(_managerProcess))
            {
                int managerPid = _managerProcess.Id;
                TryWakeMacManagerWindow(managerPid);
                ActivateMacProcess(managerPid);
                return;
            }

            string baseDir = AppContext.BaseDirectory;
            string sharedMacOs = Skua.App.Avalonia.Services.MacBundlePaths.ResolveBundleMacOsDirectory();
            string managerExe = Path.Combine(sharedMacOs, "MacSkua.Manager");
            if (!File.Exists(managerExe))
                managerExe = Path.Combine(baseDir, "MacSkua.Manager");
            if (!File.Exists(managerExe))
            {
                string? dir = baseDir;
                for (int i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
                {
                    string candidate = Path.Combine(dir, "Skua.Manager.Avalonia", "bin", "Release", "net10.0", "MacSkua.Manager");
                    if (File.Exists(candidate))
                    {
                        managerExe = candidate;
                        break;
                    }
                    dir = Directory.GetParent(dir)?.FullName;
                }
            }

            if (File.Exists(managerExe))
            {
                _managerProcess = Process.Start(new ProcessStartInfo(managerExe, $"--host-pid {Environment.ProcessId}")
                {
                    WorkingDirectory = Path.GetDirectoryName(managerExe) ?? baseDir,
                    UseShellExecute = false
                });
                int spawnedPid = _managerProcess?.Id ?? 0;
                if (spawnedPid > 0)
                {
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(300).ConfigureAwait(false);
                        ActivateMacProcess(spawnedPid);
                    });
                }
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[MacTabbedHostWindow] Failed to open Manager: {ex.Message}");
        }
    }

    private void NativeNewTab_Click(object? sender, EventArgs e) => SpawnTab(Array.Empty<string>());
    private void NativeArmyStartAll_Click(object? sender, EventArgs e) => ArmyStartAll_Click(sender, new RoutedEventArgs());
    private void NativeArmyStopAll_Click(object? sender, EventArgs e) => ArmyStopAll_Click(sender, new RoutedEventArgs());
    private void NativeArmyLoadAll_Click(object? sender, EventArgs e) => ArmyLoadAll_Click(sender, new RoutedEventArgs());
    private void NativeToggleSameRoom_Click(object? sender, EventArgs e)
    {
        ArmySameRoomToggle.IsChecked = !(ArmySameRoomToggle.IsChecked == true);
        ArmySameRoom_Click(sender, new RoutedEventArgs());
    }
    private void SuppressDeactivateHideBriefly()
    {
        _hideForUnfocusedApp = false;
        _suppressDeactivateHideUntilUtc = DateTimeOffset.UtcNow.AddSeconds(2.5);
    }

    private void OpenTabToolWindow(TabSession? tab, string key)
    {
        if (tab is null || string.IsNullOrWhiteSpace(key))
            return;
        tab.HasToolWindow = true;
        SuppressDeactivateHideBriefly();
        ScheduleRePinActiveTab(45);
        _ = SendTabCommandAsync(tab, new { cmd = "openWindow", key });
    }

    private void NativeOpenScriptLoader_Click(object? sender, EventArgs e) => OpenTabToolWindow(_activeTab, "Script Loader");
    private void NativeOpenScriptRepo_Click(object? sender, EventArgs e) => OpenTabToolWindow(_activeTab, "Script Repo");
    private void NativeOpenScheduler_Click(object? sender, EventArgs e) => OpenArmyScheduler();
    private void MenuItem_ArmyScheduler_Click(object? sender, RoutedEventArgs e) => OpenArmyScheduler();

    private void OpenArmyScheduler()
    {
        try
        {
            var windowService = Ioc.Default.GetRequiredService<IWindowService>();
            var repoVm = Ioc.Default.GetRequiredService<Skua.Shared.Avalonia.ViewModels.ScriptRepo.ScriptRepoViewModel>();
            repoVm.IsSchedulerPickerMode = true;
            windowService.RegisterManagedWindow("Scheduler", Ioc.Default.GetRequiredService<ScriptSchedulerViewModel>());
            windowService.RegisterManagedWindow("Script Repo", repoVm);
            windowService.ShowManagedWindow("Scheduler");
        }
        catch (Exception ex)
        {
            try
            {
                Ioc.Default.GetRequiredService<IDialogService>().ShowMessageBox(ex.ToString(), "Error Opening Scheduler");
            }
            catch { }
        }
    }

    private void OnArmySchedulerStart(ScriptSchedulerViewModel.ArmySchedulerMessage m)
    {
        m.Handled = true;
        try
        {
            var dialogService = Ioc.Default.GetRequiredService<IDialogService>();
            TabSession[] tabs = _tabs.ToArray();
            if (tabs.Length == 0)
            {
                dialogService.ShowMessageBox("Cannot start Army Scheduler! No account tabs are open.", "Army Scheduler Error");
                return;
            }

            int notLoggedInCount = tabs.Count(t => !t.LoggedIn);
            if (notLoggedInCount > 0)
            {
                dialogService.ShowMessageBox($"Cannot start Army Scheduler! {notLoggedInCount} account(s) are not logged in. Please log them in first.", "Army Scheduler Error");
                return;
            }

            var data = m.Queue
                .Select(x => new ScriptSchedulerViewModel.SavedScriptItem { Path = x.Path, Id = x.Id, Name = x.Name })
                .ToList();
            string playlistJson = JsonSerializer.Serialize(data);

            try
            {
                string tempFile = Path.Combine(Path.GetTempPath(), "skua_global_playlist.json");
                File.WriteAllText(tempFile, playlistJson);
            }
            catch { }

            foreach (TabSession tab in tabs)
                _ = SendTabCommandAsync(tab, new { cmd = "startScheduler", playlist = playlistJson });

            dialogService.ShowMessageBox("Army Scheduler payload has been broadcasted. All active accounts will now rebuild their queues and begin executing the playlist.", "Army Scheduler Started");
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[MacTabbedHostWindow] OnArmySchedulerStart failed: {ex.Message}");
        }
    }

    private void OnArmySchedulerStop(ScriptSchedulerViewModel.ArmySchedulerStopMessage m)
    {
        m.Handled = true;
        try
        {
            foreach (TabSession tab in _tabs.ToArray())
                _ = SendTabCommandAsync(tab, new { cmd = "stopScheduler" });

            var dialogService = Ioc.Default.GetRequiredService<IDialogService>();
            dialogService.ShowMessageBox("Stop signal has been successfully broadcasted. All accounts are now halting their schedulers.", "Army Scheduler Stopped");
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[MacTabbedHostWindow] OnArmySchedulerStop failed: {ex.Message}");
        }
    }
    private void NativeLoadScript_Click(object? sender, EventArgs e) => ActiveLoadScript_Click(sender, new RoutedEventArgs());
    private void NativeStartScript_Click(object? sender, EventArgs e) => ActiveStartScript_Click(sender, new RoutedEventArgs());
    private void NativeStopScript_Click(object? sender, EventArgs e) => ActiveStopScript_Click(sender, new RoutedEventArgs());
    private void NativeOpenGameOptions_Click(object? sender, EventArgs e) => OpenTabToolWindow(_activeTab, "Game");
    private void NativeOpenAppOptions_Click(object? sender, EventArgs e) => OpenTabToolWindow(_activeTab, "Application");
    private void NativeOpenCoreBotsOptions_Click(object? sender, EventArgs e) => OpenTabToolWindow(_activeTab, "CoreBots");
    private void NativeToggleLagKiller_Click(object? sender, EventArgs e) => ActiveLagKiller_Click(sender, new RoutedEventArgs());
    private void NativeToggleDisableFx_Click(object? sender, EventArgs e) => ActiveDisableFx_Click(sender, new RoutedEventArgs());
    private void NativeToggleHidePlayers_Click(object? sender, EventArgs e) => ActiveHidePlayers_Click(sender, new RoutedEventArgs());

    private const string AutoCheckUpdatesSettingKey = "AutoCheckUpdatesOnLaunch";
    private const string LastAutoUpdateCheckSettingKey = "LastAutoUpdateCheckUtc";
    private const string SnoozeUpdatesUntilUtcSettingKey = "SnoozeUpdatesUntilUtc";
    private const string SkippedMacUpdateTagSettingKey = "SkippedMacUpdateTag";
    private const string SkippedSkadiUpdateTagSettingKey = "SkippedSkadiUpdateTag";
    private static readonly TimeSpan AutoUpdateCheckCooldown = TimeSpan.FromHours(12);

    private static string FormatReleaseNotesPreview(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
            return string.Empty;

        string[] lines = notes.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var sb = new StringBuilder();
        int kept = 0;
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("```", StringComparison.Ordinal))
                continue;
            if (line.StartsWith("### SHA", StringComparison.OrdinalIgnoreCase))
                break;
            sb.AppendLine(line);
            kept++;
            if (kept >= 8 || sb.Length >= 480)
                break;
        }
        string preview = sb.ToString().Trim();
        return string.IsNullOrWhiteSpace(preview) ? string.Empty : $"\n\nWhat's new:\n{preview}";
    }

    private string? _pendingMacUpdateTag;
    private string? _pendingSkadiUpdateTag;

    private NativeMenuItem? FindNativeMenuItemByHeader(string header)
    {
        static NativeMenuItem? Search(NativeMenu? menu, string target)
        {
            if (menu is null) return null;
            foreach (NativeMenuItemBase item in menu.Items)
            {
                if (item is NativeMenuItem mi)
                {
                    if (string.Equals(mi.Header, target, StringComparison.OrdinalIgnoreCase))
                        return mi;
                    NativeMenuItem? nested = Search(mi.Menu, target);
                    if (nested is not null)
                        return nested;
                }
            }
            return null;
        }
        return Search(NativeMenu.GetMenu(this), header);
    }

    private void SyncAutoCheckUpdatesMenuState()
    {
        try
        {
            ISettingsService? settings = Ioc.Default.GetService<ISettingsService>();
            bool enabled = settings?.Get(AutoCheckUpdatesSettingKey, true) ?? true;
            NativeMenuItem? item = FindNativeMenuItemByHeader("Auto-Check Updates on Launch");
            if (item is not null)
                item.IsChecked = enabled;
        }
        catch { }
    }

    private void NativeToggleAutoCheckUpdates_Click(object? sender, EventArgs e)
    {
        try
        {
            ISettingsService? settings = Ioc.Default.GetService<ISettingsService>();
            bool current = settings?.Get(AutoCheckUpdatesSettingKey, true) ?? true;
            bool next = !current;
            settings?.Set(AutoCheckUpdatesSettingKey, next);
            NativeMenuItem? item = sender as NativeMenuItem ?? FindNativeMenuItemByHeader("Auto-Check Updates on Launch");
            if (item is not null)
                item.IsChecked = next;
        }
        catch { }
    }

    private void RefreshUpdateBadgeUi()
    {
        if (UpdateBadgeButton is null || UpdateBadgeText is null)
            return;

        bool hasMac = !string.IsNullOrWhiteSpace(_pendingMacUpdateTag);
        bool hasSkadi = !string.IsNullOrWhiteSpace(_pendingSkadiUpdateTag);
        if (!hasMac && !hasSkadi)
        {
            UpdateBadgeButton.IsVisible = false;
            return;
        }

        if (hasMac && hasSkadi)
            UpdateBadgeText.Text = $"Updates: MacSkua {_pendingMacUpdateTag} + SKADI {_pendingSkadiUpdateTag}";
        else if (hasSkadi)
            UpdateBadgeText.Text = $"SKADI {_pendingSkadiUpdateTag} available";
        else
            UpdateBadgeText.Text = $"MacSkua {_pendingMacUpdateTag} available";

        UpdateBadgeButton.IsVisible = true;
    }

    private void UpdateBadgeButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_pendingSkadiUpdateTag))
            NativeCheckSkadiUpdates_Click(sender, EventArgs.Empty);
        else if (!string.IsNullOrWhiteSpace(_pendingMacUpdateTag))
            NativeCheckUpdates_Click(sender, EventArgs.Empty);
    }

    private async Task RunSilentStartupUpdateCheckAsync(CancellationToken ct)
    {
        try
        {
            ISettingsService? settings = Ioc.Default.GetService<ISettingsService>();
            if (settings is not null)
            {
                if (!settings.Get(AutoCheckUpdatesSettingKey, true))
                    return;

                string snoozeRaw = settings.Get(SnoozeUpdatesUntilUtcSettingKey, string.Empty) ?? string.Empty;
                if (DateTimeOffset.TryParse(snoozeRaw, out DateTimeOffset snoozeUntil) &&
                    DateTimeOffset.UtcNow < snoozeUntil)
                {
                    return;
                }

                string lastRaw = settings.Get(LastAutoUpdateCheckSettingKey, string.Empty) ?? string.Empty;
                if (DateTimeOffset.TryParse(lastRaw, out DateTimeOffset lastCheck) &&
                    (DateTimeOffset.UtcNow - lastCheck) < AutoUpdateCheckCooldown)
                {
                    return;
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(6), ct).ConfigureAwait(false);
            if (_closing || ct.IsCancellationRequested)
                return;

            settings?.Set(LastAutoUpdateCheckSettingKey, DateTimeOffset.UtcNow.ToString("O"));

            using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

            string? macTag = null;
            string? skadiTag = null;
            string skippedMac = settings?.Get(SkippedMacUpdateTagSettingKey, string.Empty) ?? string.Empty;
            string skippedSkadi = settings?.Get(SkippedSkadiUpdateTagSettingKey, string.Empty) ?? string.Empty;

            try
            {
                var (macRel, macNewer, _) = await Skua.App.Avalonia.Services.MacAppUpdaterService
                    .CheckForUpdateAsync(timeoutCts.Token).ConfigureAwait(false);
                if (macNewer && macRel is not null &&
                    !string.Equals(macRel.TagName, skippedMac, StringComparison.OrdinalIgnoreCase))
                    macTag = macRel.TagName;
            }
            catch { }

            try
            {
                var (skadiRel, skadiNewer, _) = await Skua.App.Avalonia.Services.SkadiUpdaterService
                    .CheckForUpdateAsync(timeoutCts.Token).ConfigureAwait(false);
                if (skadiNewer && skadiRel is not null &&
                    !string.Equals(skadiRel.TagName, skippedSkadi, StringComparison.OrdinalIgnoreCase))
                    skadiTag = skadiRel.TagName;
            }
            catch { }

            if (_closing || ct.IsCancellationRequested)
                return;

            if (!string.IsNullOrWhiteSpace(macTag) || !string.IsNullOrWhiteSpace(skadiTag))
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (_closing)
                        return;
                    _pendingMacUpdateTag = macTag;
                    _pendingSkadiUpdateTag = skadiTag;
                    RefreshUpdateBadgeUi();
                });
            }
        }
        catch
        {
        }
    }

    private void MenuCheckUpdates_Click(object? sender, RoutedEventArgs e) => NativeCheckUpdates_Click(sender, EventArgs.Empty);
    private void MenuCheckSkadiUpdates_Click(object? sender, RoutedEventArgs e) => NativeCheckSkadiUpdates_Click(sender, EventArgs.Empty);
    private void MenuRollback_Click(object? sender, RoutedEventArgs e) => NativeRollback_Click(sender, EventArgs.Empty);
    private void NativeOpenSetupWizard_Click(object? sender, EventArgs e) => MenuOpenSetupWizard_Click(sender, new RoutedEventArgs());

    private MacSetupWizardWindow? _setupWizardWindow;

    private void MenuOpenSetupWizard_Click(object? sender, RoutedEventArgs e)
    {
        if (_setupWizardWindow is not null)
        {
            if (_setupWizardWindow.WindowState == WindowState.Minimized)
                _setupWizardWindow.WindowState = WindowState.Normal;
            _setupWizardWindow.Activate();
            return;
        }

        var win = new MacSetupWizardWindow(onCompleted: () =>
        {
            StatusText.Text = "Hardware profile updated. New tabs will use the updated MacSkuaPlayer profile.";
        }, reconfigureMode: true);
        win.Closed += (_, _) => _setupWizardWindow = null;
        _setupWizardWindow = win;
        win.Show(this);
    }

    private async void NativeCheckSkadiUpdates_Click(object? sender, EventArgs e)
    {
        IDialogService dialog = Ioc.Default.GetRequiredService<IDialogService>();
        StatusText.Text = "Checking GitHub Releases for SKADI Assistant updates...";
        var (release, isNewer, error) = await Skua.App.Avalonia.Services.SkadiUpdaterService.CheckForUpdateAsync();
        if (!string.IsNullOrEmpty(error) || release is null)
        {
            UpdateStatusBar();
            dialog.ShowMessageBox($"Could not check for SKADI updates:\n{error ?? "Unknown error"}", "SKADI Assistant Update");
            return;
        }

        string currentVer = Skua.App.Avalonia.Services.SkadiUpdaterService.CurrentVersionString;
        if (!isNewer)
        {
            _pendingSkadiUpdateTag = null;
            RefreshUpdateBadgeUi();
            UpdateStatusBar();
            dialog.ShowMessageBox($"SKADI Assistant v{currentVer} is up to date (latest: {release.TagName}).", "SKADI Assistant Update");
            return;
        }

        _pendingSkadiUpdateTag = release.TagName;
        RefreshUpdateBadgeUi();

        double kb = release.DllSizeBytes / 1024.0;
        string notesPreview = FormatReleaseNotesPreview(release.ReleaseNotes);
        DialogResult choice = dialog.ShowMessageBox(
            $"SKADI Assistant {release.TagName} is available (current: {currentVer}).\n\n" +
            $"Module: MacSkua.Skadi.dll ({kb:F0} KB)\n" +
            $"Install path: {Skua.App.Avalonia.Services.SkadiUpdaterService.UserModulesDir}" +
            notesPreview,
            "SKADI Update Available",
            "Update Now", "Later (24h)", "Skip Version");
        if (choice.Text == "Later (24h)")
        {
            Ioc.Default.GetService<ISettingsService>()?.Set(SnoozeUpdatesUntilUtcSettingKey, DateTimeOffset.UtcNow.AddHours(24).ToString("O"));
            _pendingSkadiUpdateTag = null;
            RefreshUpdateBadgeUi();
            UpdateStatusBar();
            return;
        }
        if (choice.Text == "Skip Version")
        {
            Ioc.Default.GetService<ISettingsService>()?.Set(SkippedSkadiUpdateTagSettingKey, release.TagName);
            _pendingSkadiUpdateTag = null;
            RefreshUpdateBadgeUi();
            UpdateStatusBar();
            return;
        }
        if (choice.Text != "Update Now")
        {
            UpdateStatusBar();
            return;
        }

        var (ok, needsRestart, msg) = await Skua.App.Avalonia.Services.SkadiUpdaterService.DownloadAndInstallAsync(
            release,
            status => Dispatcher.UIThread.Post(() => StatusText.Text = status));
        if (ok)
        {
            _pendingSkadiUpdateTag = null;
            RefreshUpdateBadgeUi();
        }
        UpdateStatusBar();
        if (ok && !needsRestart)
            TryApplySkadiToolbarIcon();
        dialog.ShowMessageBox(msg, ok ? "SKADI Update Installed" : "SKADI Update Failed");
    }

    private async void NativeCheckUpdates_Click(object? sender, EventArgs e)
    {
        IDialogService dialog = Ioc.Default.GetRequiredService<IDialogService>();
        StatusText.Text = "Checking GitHub Releases for MacSkua updates...";
        var (release, isNewer, error) = await Skua.App.Avalonia.Services.MacAppUpdaterService.CheckForUpdateAsync();
        if (!string.IsNullOrEmpty(error) || release is null)
        {
            UpdateStatusBar();
            dialog.ShowMessageBox($"Could not check for updates:\n{error ?? "Unknown error"}", "MacSkua Update");
            return;
        }

        if (!isNewer)
        {
            _pendingMacUpdateTag = null;
            RefreshUpdateBadgeUi();
            UpdateStatusBar();
            dialog.ShowMessageBox($"MacSkua v{Skua.App.Avalonia.Services.MacAppUpdaterService.CurrentVersionString} is up to date (latest: {release.TagName}).", "MacSkua Update");
            return;
        }

        _pendingMacUpdateTag = release.TagName;
        RefreshUpdateBadgeUi();

        double mb = release.AssetSize / (1024.0 * 1024.0);
        string notesPreview = FormatReleaseNotesPreview(release.ReleaseNotes);
        DialogResult choice = dialog.ShowMessageBox(
            $"MacSkua {release.TagName} is available (current: v{Skua.App.Avalonia.Services.MacAppUpdaterService.CurrentVersionString}).\n\n" +
            $"Package: {release.AssetName} ({mb:F1} MB)\n" +
            $"Your current version will be backed up automatically for 1-click Rollback." +
            notesPreview,
            "Update Available",
            "Update Now", "Later (24h)", "Skip Version");
        if (choice.Text == "Later (24h)")
        {
            Ioc.Default.GetService<ISettingsService>()?.Set(SnoozeUpdatesUntilUtcSettingKey, DateTimeOffset.UtcNow.AddHours(24).ToString("O"));
            _pendingMacUpdateTag = null;
            RefreshUpdateBadgeUi();
            UpdateStatusBar();
            return;
        }
        if (choice.Text == "Skip Version")
        {
            Ioc.Default.GetService<ISettingsService>()?.Set(SkippedMacUpdateTagSettingKey, release.TagName);
            _pendingMacUpdateTag = null;
            RefreshUpdateBadgeUi();
            UpdateStatusBar();
            return;
        }
        if (choice.Text != "Update Now")
        {
            UpdateStatusBar();
            return;
        }

        var (ok, msg) = await Skua.App.Avalonia.Services.MacAppUpdaterService.DownloadAndStageUpdateAsync(
            release,
            status => Dispatcher.UIThread.Post(() => StatusText.Text = status));
        if (!ok)
        {
            UpdateStatusBar();
            dialog.ShowMessageBox(msg, "Update Failed");
            return;
        }

        Close();
    }

    private void NativeRollback_Click(object? sender, EventArgs e)
    {
        IDialogService dialog = Ioc.Default.GetRequiredService<IDialogService>();
        var backups = Skua.App.Avalonia.Services.MacAppUpdaterService.GetAvailableBackups();
        if (backups.Count == 0)
        {
            dialog.ShowMessageBox(
                $"No previous MacSkua backup found yet.\nBackups are created automatically in:\n{Skua.App.Avalonia.Services.MacAppUpdaterService.BackupsDir}",
                "Rollback");
            return;
        }

        var latest = backups[0];
        bool? confirm = dialog.ShowMessageBox(
            $"Go back to previous version MacSkua v{latest.VersionString}?\n" +
            $"(Backed up on {latest.BackupTimeLocal:yyyy-MM-dd HH:mm})\n\n" +
            "MacSkua will restore that version, clear quarantine attributes, and restart.",
            "Rollback to Previous Version",
            yesAndNo: true);
        if (confirm != true)
            return;

        var (ok, msg) = Skua.App.Avalonia.Services.MacAppUpdaterService.RollbackToBackup(latest);
        if (!ok)
        {
            dialog.ShowMessageBox(msg, "Rollback Failed");
            return;
        }

        Close();
    }

    private void AddTabButton_Click(object? sender, RoutedEventArgs e) => SpawnTab(Array.Empty<string>());

    private void MenuOpenWindow_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string key && !string.IsNullOrWhiteSpace(key))
            OpenTabToolWindow(_activeTab, key);
    }

    private async void CopySafeDiagnosticReport_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            string report = BuildSafeDiagnosticReport();
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is not null)
                await clipboard.SetTextAsync(report);

            StatusText.Text = "Safe diagnostic report copied to clipboard";
            _ = Task.Run(async () =>
            {
                await Task.Delay(3000).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_closing)
                        UpdateStatusBar();
                });
            });
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[MacTabbedHostWindow] CopySafeDiagnosticReport failed: {ex.Message}");
        }
    }

    private async void SaveAllLogs_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            string outDir = Path.Combine(
                ClientFileSources.SkuaDIR,
                "saved_logs",
                $"logs_{DateTime.Now:yyyyMMdd_HHmmss}");
            Directory.CreateDirectory(outDir);

            int savedCount = 0;
            TabSession[] tabs = _tabs.Where(t => !t.IsClosing && t.ControlPort > 0).ToArray();
            foreach (TabSession tab in tabs)
            {
                string? resp = await SendTabCommandAsync(tab, new { cmd = "getScriptLog" }, timeoutMs: 2000);
                if (string.IsNullOrWhiteSpace(resp))
                    continue;
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(resp);
                    string text = doc.RootElement.TryGetProperty("text", out var tEl) ? (tEl.GetString() ?? string.Empty) : string.Empty;
                    string safeName = string.Concat((string.IsNullOrWhiteSpace(tab.DisplayName) ? $"tab_{tab.Id}" : tab.DisplayName)
                        .Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
                    File.WriteAllText(Path.Combine(outDir, $"{safeName}_script.log"), text);
                    savedCount++;
                }
                catch { }
            }

            try
            {
                string rawLogDir = Path.Combine(ClientFileSources.SkuaDIR, "raw_tcp_logs");
                if (Directory.Exists(rawLogDir))
                {
                    FileInfo? latestSkadi = new DirectoryInfo(rawLogDir)
                        .GetFiles("skadi_session_*.log")
                        .OrderByDescending(f => f.LastWriteTimeUtc)
                        .FirstOrDefault();
                    if (latestSkadi is not null)
                    {
                        string content = Skua.Core.Utils.CredentialRedactor.Redact(File.ReadAllText(latestSkadi.FullName));
                        File.WriteAllText(Path.Combine(outDir, latestSkadi.Name), content);
                        savedCount++;
                    }
                }
            }
            catch { }

            StatusText.Text = $"Saved {savedCount} log file(s) -> {outDir}";
            try { Process.Start("open", outDir); } catch { }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[MacTabbedHostWindow] SaveAllLogs failed: {ex.Message}");
        }
    }

    public string BuildSafeDiagnosticReport()
    {
        var sb = new StringBuilder();
        string version = typeof(MacTabbedHostWindow).Assembly.GetName().Version?.ToString() ?? "unknown";
        sb.AppendLine("=== MacSkua Safe Diagnostic Report ===");
        sb.AppendLine($"Generated (UTC): {DateTimeOffset.UtcNow:O}");
        sb.AppendLine($"MacSkua Version: {version}");
        sb.AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})");
        try
        {
            MacHardwareSnapshot hw = MacHardwareProfileService.ProbeHardwareCore();
            MacSetupProfileConfig? savedProf = MacHardwareProfileService.LoadSavedConfig();
            sb.AppendLine($"Hardware: {hw.ModelIdentifier} | {hw.CpuBrand} | {hw.TotalRamGb:0.#} GB RAM | {hw.FriendlyProcessMode}");
            sb.AppendLine($"Operating Profile: {savedProf?.SelectedProfile ?? "AutoRecommended"} (ConfirmedArch={savedProf?.ConfirmedArch ?? "unconfigured"})");
        }
        catch { }
        sb.AppendLine($"Launcher Tabs: {_tabs.Count}");
        foreach (TabSession tab in _tabs)
        {
            string script = tab.ScriptRunning ? $"Running ({tab.ScriptName})" : "Idle";
            string map = string.IsNullOrWhiteSpace(tab.Map) ? "-" : tab.Map;
            sb.AppendLine($"  - Tab #{tab.Id} ({tab.DisplayName}) | Backend: {tab.Backend} | Abyssal: {tab.Abyssal} | Map: {map} | Script: {script}");
        }

        if (_rawTcpWindow is not null)
        {
            sb.AppendLine(_rawTcpWindow.GetDiagnosticSummary());
        }
        else
        {
            sb.AppendLine("SKADI Slots: window not open");
        }

        sb.AppendLine();
        sb.AppendLine("--- Recent Crash / Diagnostic Logs (last 50 lines) ---");
        try
        {
            string crashDir = Path.Combine(ClientFileSources.SkuaDIR, "crash_logs");
            if (Directory.Exists(crashDir))
            {
                FileInfo? latest = new DirectoryInfo(crashDir)
                    .GetFiles("*.log")
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .FirstOrDefault();
                if (latest is not null)
                {
                    sb.AppendLine($"Source: ~/Library/Application Support/MacSkua/crash_logs/{latest.Name}");
                    string[] lines = File.ReadAllLines(latest.FullName);
                    foreach (string line in lines.TakeLast(50))
                        sb.AppendLine(line);
                }
                else
                {
                    sb.AppendLine("(no crash logs found)");
                }
            }
            else
            {
                sb.AppendLine("(no crash_logs directory)");
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine($"(unable to read crash logs: {ex.Message})");
        }

        string safe = Skua.Core.Utils.CredentialRedactor.Redact(sb.ToString());
        string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userHome))
            safe = safe.Replace(userHome, "~", StringComparison.Ordinal);
        return safe;
    }

    private string _lastPluginsKey = string.Empty;

    private void RebuildPluginsMenu()
    {
        if (_hostPlugins.Count == 0)
            _hostPlugins = HostPluginLoader.LoadAll();

        string tabKey = _activeTab is null ? string.Empty : string.Join("|", _activeTab.Plugins);
        string hostKey = string.Join("|", _hostPlugins.Select(p => p.Name));
        string key = $"{tabKey}||{hostKey}";
        if (key == _lastPluginsKey)
            return;
        _lastPluginsKey = key;

        PluginsMenu.Items.Clear();
        MenuItem viewPlugins = new() { Header = "View Plugins", Tag = "Plugins" };
        viewPlugins.Click += MenuOpenWindow_Click;
        PluginsMenu.Items.Add(viewPlugins);

        if (_hostPlugins.Count > 0)
        {
            PluginsMenu.Items.Add(new Separator());
            foreach (IHostPlugin hostPlugin in _hostPlugins)
            {
                IHostPlugin capturedPlugin = hostPlugin;
                MenuItem item = new() { Header = capturedPlugin.Name };
                item.Click += (_, _) =>
                {
                    SuppressDeactivateHideBriefly();
                    try
                    {
                        capturedPlugin.Open(this);
                    }
                    catch (Exception ex)
                    {
                        Trace.WriteLine($"[HostPlugin] Failed to open '{capturedPlugin.Name}': {ex.Message}");
                    }
                };
                PluginsMenu.Items.Add(item);
            }
        }

        if (_activeTab is not null && _activeTab.Plugins.Length > 0)
        {
            PluginsMenu.Items.Add(new Separator());
            foreach (string pluginName in _activeTab.Plugins)
            {
                string capturedName = pluginName;
                MenuItem item = new() { Header = capturedName };
                item.Click += (_, _) =>
                {
                    if (_activeTab is not null)
                    {
                        _activeTab.HasToolWindow = true;
                        SuppressDeactivateHideBriefly();
                        _ = SendTabCommandAsync(_activeTab, new { cmd = "openPlugin", name = capturedName });
                    }
                };
                PluginsMenu.Items.Add(item);
            }
        }
    }

    private void ActiveOpenJump_Click(object? sender, RoutedEventArgs e) => OpenTabToolWindow(_activeTab, "Jump");

    private void ActiveOpenBotWindow_Click(object? sender, RoutedEventArgs e) => OpenTabToolWindow(_activeTab, "BotWindow");

    private void ActiveLoadScript_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeTab is null) return;
        IFileDialogService fileDialog = Ioc.Default.GetRequiredService<IFileDialogService>();
        string? path = fileDialog.OpenFile(ClientFileSources.SkuaScriptsDIR, "Skua & Grimoire Scripts (*.cs, *.gbot)|*.cs;*.gbot");
        if (!string.IsNullOrWhiteSpace(path))
            _ = SendTabCommandAsync(_activeTab, new { cmd = "loadScript", path });
    }

    private void ActiveStartScript_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeTab is not null)
            _ = SendTabCommandAsync(_activeTab, new { cmd = "startScript" });
    }

    private void ActiveStopScript_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeTab is not null)
            _ = SendTabCommandAsync(_activeTab, new { cmd = "stopScript" });
    }

    private async void ActiveAbyssal_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeTab is null) return;
        TabSession tab = _activeTab;
        bool next = !tab.Abyssal;
        tab.Abyssal = next;
        ActiveAbyssalToggle.IsChecked = next;
        SyncArmyToolbarToggles();
        UpdateOverlaysForActiveTab();
        RebuildTabBar();
        UpdateStatusBar();
        await SendTabCommandAsync(tab, new { cmd = "setAbyssal", value = next });
        if (_activeTab == tab)
            SyncActiveTabBounds(raise: !next);
    }

    private async void ResumeFromAbyssal_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeTab is null) return;
        TabSession tab = _activeTab;
        tab.Abyssal = false;
        ActiveAbyssalToggle.IsChecked = false;
        SyncArmyToolbarToggles();
        UpdateOverlaysForActiveTab();
        RebuildTabBar();
        UpdateStatusBar();
        await SendTabCommandAsync(tab, new { cmd = "setAbyssal", value = false });
        if (_activeTab == tab)
            SyncActiveTabBounds(raise: true);
    }

    private void ActiveLagKiller_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeTab is null) return;
        _activeTab.LagKiller = !_activeTab.LagKiller;
        SyncArmyToolbarToggles();
        _ = SendTabCommandAsync(_activeTab, new { cmd = "setLagKiller", value = _activeTab.LagKiller });
    }

    private void ActiveDisableFx_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeTab is null) return;
        _activeTab.DisableFx = !_activeTab.DisableFx;
        SyncArmyToolbarToggles();
        _ = SendTabCommandAsync(_activeTab, new { cmd = "setDisableFx", value = _activeTab.DisableFx });
    }

    private void ActiveHidePlayers_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeTab is null) return;
        _activeTab.HidePlayers = !_activeTab.HidePlayers;
        SyncArmyToolbarToggles();
        _ = SendTabCommandAsync(_activeTab, new { cmd = "setHidePlayers", value = _activeTab.HidePlayers });
    }

    private void ActiveAutoAttack_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeTab is null) return;
        _activeTab.AutoRunning = !_activeTab.AutoRunning;
        ActiveAutoToggle.IsChecked = _activeTab.AutoRunning;
        UpdateStatusBar();
        bool skadiOpen = IsSkadiPanelOpen();
        string skillPreset = _rawTcpWindow?.SelectedSkillPreset ?? string.Empty;
        _ = SendTabCommandAsync(_activeTab, new { cmd = "toggleAutoAttack", skadiOpen, skillPreset });
    }

    private void ActiveAutoHunt_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeTab is not null)
            _ = SendTabCommandAsync(_activeTab, new { cmd = "toggleAutoHunt" });
    }

    private void ActiveOpenBank_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeTab is not null)
            _ = SendTabCommandAsync(_activeTab, new { cmd = "openBank" });
    }

    private CancellationTokenSource? _armyStartCts;

    private void CancelPendingArmyStart()
    {
        CancellationTokenSource? prev = Interlocked.Exchange(ref _armyStartCts, null);
        if (prev is not null)
        {
            try { prev.Cancel(); } catch { }
            try { prev.Dispose(); } catch { }
        }
    }

    private async void ArmyStartAll_Click(object? sender, RoutedEventArgs e)
    {
        CancelPendingArmyStart();
        CancellationTokenSource cts = new();
        _armyStartCts = cts;
        CancellationToken ct = cts.Token;

        TabSession[] tabs = _tabs.Where(t => !t.IsClosing).ToArray();

        try
        {
            if (tabs.Length > 0)
            {
                await SendTabCommandAsync(tabs[0], new { cmd = "configureScriptIfNeeded" }, timeoutMs: 300_000);
            }

            if (ct.IsCancellationRequested || _closing)
                return;

            if (_rawTcpWindow is not null && _rawTcpWindow.HasConfiguredSlots)
                _ = _rawTcpWindow.StartAllFromHostAsync(calledFromLauncherHost: tabs.Length > 0);

            for (int i = 0; i < tabs.Length; i++)
            {
                if (ct.IsCancellationRequested || _closing)
                    return;

                TabSession tab = tabs[i];
                if (tab.IsClosing)
                    continue;

                string? res = await SendTabCommandAsync(tab, new { cmd = "startScript", silentConfig = true });
                if (res is null && !ct.IsCancellationRequested && !_closing && !tab.IsClosing)
                    _ = SendTabCommandAsync(tab, new { cmd = "startScript", silentConfig = true });
                if (i < tabs.Length - 1)
                    await Task.Delay(600, ct);
            }

            await Task.Delay(2500, ct);
            foreach (TabSession tab in tabs)
            {
                if (ct.IsCancellationRequested || _closing || tab.IsClosing)
                    return;
                try
                {
                    string? statusJson = await SendTabCommandAsync(tab, new { cmd = "getStatus" });
                    if (ct.IsCancellationRequested || _closing || tab.IsClosing)
                        return;

                    bool running = false;
                    if (!string.IsNullOrWhiteSpace(statusJson))
                    {
                        using JsonDocument doc = JsonDocument.Parse(statusJson);
                        if (doc.RootElement.TryGetProperty("scriptRunning", out var rEl))
                            running = rEl.GetBoolean();
                    }
                    if (!running && !ct.IsCancellationRequested && !_closing && !tab.IsClosing)
                        _ = SendTabCommandAsync(tab, new { cmd = "startScript", silentConfig = true });
                }
                catch { }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void ArmyStopAll_Click(object? sender, RoutedEventArgs e)
    {
        CancelPendingArmyStart();
        _rawTcpWindow?.StopAllFromHost();

        foreach (TabSession tab in _tabs.ToArray())
            _ = SendTabCommandAsync(tab, new { cmd = "stopScript" });
    }

    private void ArmyLoadAll_Click(object? sender, RoutedEventArgs e)
    {
        IFileDialogService fileDialog = Ioc.Default.GetRequiredService<IFileDialogService>();
        string? path = fileDialog.OpenFile(ClientFileSources.SkuaScriptsDIR, "Skua & Grimoire Scripts (*.cs, *.gbot)|*.cs;*.gbot");
        if (string.IsNullOrWhiteSpace(path))
            return;

        _rawTcpWindow?.LoadBotScriptFromHost(path);

        foreach (TabSession tab in _tabs.ToArray())
            _ = SendTabCommandAsync(tab, new { cmd = "loadScript", path });
    }

    private async void ArmyAbyssalAll_Click(object? sender, RoutedEventArgs e)
    {
        bool enable = ArmyAbyssalAllToggle.IsChecked == true;
        List<Task> tasks = new();
        foreach (TabSession tab in _tabs.ToArray())
        {
            tab.Abyssal = enable;
            tasks.Add(SendTabCommandAsync(tab, new { cmd = "setAbyssal", value = enable }));
        }
        if (_activeTab is not null)
        {
            ActiveAbyssalToggle.IsChecked = enable;
            UpdateOverlaysForActiveTab();
            UpdateStatusBar();
        }
        RebuildTabBar();
        await Task.WhenAll(tasks);
        if (_activeTab is not null)
            SyncActiveTabBounds(raise: !enable);
    }

    private void ArmyLagKillerAll_Click(object? sender, RoutedEventArgs e)
    {
        bool enable = ArmyLagKillerAllToggle.IsChecked == true;
        foreach (TabSession tab in _tabs.ToArray())
        {
            tab.LagKiller = enable;
            _ = SendTabCommandAsync(tab, new { cmd = "setLagKiller", value = enable });
        }
    }

    private void ArmyDisableFxAll_Click(object? sender, RoutedEventArgs e)
    {
        bool enable = ArmyDisableFxAllToggle.IsChecked == true;
        foreach (TabSession tab in _tabs.ToArray())
        {
            tab.DisableFx = enable;
            _ = SendTabCommandAsync(tab, new { cmd = "setDisableFx", value = enable });
        }
    }

    private void ArmyHidePlayersAll_Click(object? sender, RoutedEventArgs e)
    {
        bool enable = ArmyHidePlayersAllToggle.IsChecked == true;
        foreach (TabSession tab in _tabs.ToArray())
        {
            tab.HidePlayers = enable;
            _ = SendTabCommandAsync(tab, new { cmd = "setHidePlayers", value = enable });
        }
    }

    private void ArmySameRoom_Click(object? sender, RoutedEventArgs e)
    {
        bool enable = ArmySameRoomToggle.IsChecked == true;
        _sameRoomEnabled = enable;
        if (enable)
        {
            if (_sameRoomNumber <= 0)
                _sameRoomNumber = Random.Shared.Next(10000, 99999);
            ArmySameRoomText.Text = $"Room {_sameRoomNumber}";
            ToolTip.SetTip(ArmySameRoomToggle, $"Locked all tabs to room #{_sameRoomNumber} (click to unlock)");
        }
        else
        {
            _sameRoomNumber = 0;
            ArmySameRoomText.Text = "Same Room";
            ToolTip.SetTip(ArmySameRoomToggle, "Lock all tabs to join the exact same private room number");
        }

        foreach (TabSession tab in _tabs.ToArray())
        {
            _ = SendTabCommandAsync(tab, new { cmd = "setSameRoom", enabled = enable, roomNumber = _sameRoomNumber });
        }
        _rawTcpWindow?.SetSameRoomFromHost(enable, _sameRoomNumber);
    }

    private async Task<List<Skua.Core.Models.Items.InventoryItem>> FetchActiveTabEquipmentAsync()
    {
        List<Skua.Core.Models.Items.InventoryItem> result = new();
        TabSession? tab = _activeTab ?? _tabs.FirstOrDefault();
        if (tab is null || tab.IsClosing)
            return result;

        string? resp = await SendTabCommandAsync(tab, new { cmd = "getEquipment" }).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(resp))
            return result;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(resp);
            if (!doc.RootElement.TryGetProperty("items", out var itemsEl) || itemsEl.ValueKind != JsonValueKind.Array)
                return result;

            foreach (JsonElement el in itemsEl.EnumerateArray())
            {
                result.Add(new Skua.Core.Models.Items.InventoryItem
                {
                    Name = el.TryGetProperty("name", out var n) ? (n.GetString() ?? string.Empty) : string.Empty,
                    ItemGroup = el.TryGetProperty("itemGroup", out var g) ? (g.GetString() ?? string.Empty) : string.Empty,
                    CategoryString = el.TryGetProperty("category", out var c) ? (c.GetString() ?? string.Empty) : string.Empty,
                    EnhancementPatternID = el.TryGetProperty("enhPatternId", out var ep) ? ep.GetInt32() : 0,
                    ProcID = el.TryGetProperty("procId", out var pr) ? pr.GetInt32() : 0,
                    EnhancementLevel = el.TryGetProperty("enhLevel", out var lv) ? lv.GetInt32() : 0,
                    Equipped = el.TryGetProperty("equipped", out var eq) && eq.GetBoolean()
                });
            }
        }
        catch { }

        return result;
    }

    internal bool IsOfficialModeActive => _gameOnlyFullScreen;
    internal bool IsSkadiDocksVisible => _skadiDocksVisible;
    internal bool IsSkadiPoppedOut => _skadiPoppedOut;
    internal Window? QaFloatingSkadiWindow => _rawTcpWindow?.Window;
    internal void QaToggleSkadi() => OpenRawTcp_Click(this, new RoutedEventArgs());
    internal void QaToggleLeftWing() => SkadiLeftWing_Click(this, new RoutedEventArgs());
    internal void QaToggleRightWing() => SkadiRightWing_Click(this, new RoutedEventArgs());
    internal void QaTogglePopout() => SkadiPopout_Click(this, new RoutedEventArgs());
    internal void QaToggleOfficialMode() { _lastFullScreenToggleTick = 0; ToggleGameOnlyFullScreen(); }
    internal void QaToggleFullScreen() { _lastFullScreenToggleTick = 0; ToggleFullScreen(); }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _closing = true;
        CancelPendingArmyStart();
        DisconnectSurfaceChannel();
        foreach (IHostPlugin hostPlugin in _hostPlugins)
        {
            try { hostPlugin.Close(); } catch { }
        }
        try { _rawTcpWindow?.Close(); } catch { }
        StrongReferenceMessenger.Default.UnregisterAll(this);
        _statusTimer?.Stop();
        _boundsSyncTimer?.Stop();
        try { _cts?.Cancel(); } catch { }
        try { _hostListener?.Stop(); } catch { }
        try { if (!_isQaSelfTest && File.Exists(HostPortFile)) File.Delete(HostPortFile); } catch { }

        TabSession[] remaining = _tabs.ToArray();
        _tabs.Clear();

        foreach (TabSession tab in remaining)
        {
            _ = SendTabCommandAsync(tab, new { cmd = "shutdown" }, timeoutMs: 300);
        }

        Task.Delay(350).Wait();
        foreach (TabSession tab in remaining)
        {
            tab.IsClosing = true;
            tab.RpcClient.Dispose();
            try { if (!IsProcessExited(tab.Process)) tab.Process.Kill(entireProcessTree: true); } catch { }
        }

        if (_managerProcess is not null)
        {
            try
            {
                if (!IsProcessExited(_managerProcess))
                    _managerProcess.Kill(entireProcessTree: true);
            }
            catch { }
            _managerProcess = null;
        }
    }
#else
    public MacTabbedHostWindow()
    {
        InitializeComponent();
    }
#endif
}
