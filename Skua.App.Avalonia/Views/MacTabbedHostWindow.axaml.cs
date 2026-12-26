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
using Skua.App.Avalonia.Controls;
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

public partial class MacTabbedHostWindow : Window
{
    public static readonly string HostDir = Path.Combine(Path.GetTempPath(), "MacSkuaTabs");
    public static readonly string HostPortFile = Path.Combine(HostDir, "host.port");

#if !IS_WINDOWS
    private sealed class TabSession
    {
        public required int Id { get; init; }
        public required int ControlPort { get; init; }
        public required Process Process { get; init; }
        public string DisplayName { get; set; } = "Account";
        public int OsrPort { get; set; }
        public bool Loaded { get; set; }
        public DateTime CreatedUtc { get; } = DateTime.UtcNow;
        public bool LoadTimeoutElapsed => (DateTime.UtcNow - CreatedUtc).TotalSeconds >= 20;
        public bool LoggedIn { get; set; }
        public bool ScriptRunning { get; set; }
        public bool HasToolWindow { get; set; }
        public string ScriptName { get; set; } = string.Empty;
        public string Map { get; set; } = string.Empty;
        public string FullMap { get; set; } = string.Empty;
        public int Hp { get; set; }
        public int MaxHp { get; set; }
        public int Mp { get; set; }
        public int MaxMp { get; set; }
        public bool Abyssal { get; set; }
        public bool LagKiller { get; set; }
        public bool DisableFx { get; set; }
        public bool HidePlayers { get; set; }
        public string Backend { get; set; } = string.Empty;
        public string[] Plugins { get; set; } = Array.Empty<string>();
        public List<(string Action, int QuestId)>? PendingQuestEvents { get; set; }
        public bool IsClosing { get; set; }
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
    private TcpListener? _hostListener;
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

    public MacTabbedHostWindow() : this(Array.Empty<string>())
    {
    }

    public MacTabbedHostWindow(string[] initialClientArgs)
    {
        _initialClientArgs = initialClientArgs ?? Array.Empty<string>();
        InitializeComponent();

        Opened += OnWindowOpened;
        Closed += OnWindowClosed;
        StrongReferenceMessenger.Default.Register<MacTabbedHostWindow, ScriptSchedulerViewModel.ArmySchedulerMessage>(this, (r, m) => r.OnArmySchedulerStart(m));
        StrongReferenceMessenger.Default.Register<MacTabbedHostWindow, ScriptSchedulerViewModel.ArmySchedulerStopMessage>(this, (r, m) => r.OnArmySchedulerStop(m));
        Skua.App.Avalonia.Services.DialogService.ExternalEquipmentProvider = FetchActiveTabEquipmentAsync;
        PositionChanged += (_, _) => ScheduleSyncActiveTabBounds(raise: false);
        Activated += (_, _) => OnHostActivated();
        Deactivated += (_, _) => OnHostDeactivated();
        // Re-pin MacSkuaPlayer 1 layer above MacTabbedHostWindow on both press and release of toolbar/menu
        // controls (LAST_RECT guard in MacSkuaPlayer skips setFrame on unchanged geometry, so 0 flicker and no black flash).
        AddHandler(InputElement.PointerPressedEvent, (_, _) =>
        {
            if (!_closing && _activeTab is not null && !_hideForUnfocusedApp)
                SyncActiveTabBounds(raise: true);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(InputElement.PointerReleasedEvent, (_, _) => ScheduleRePinActiveTab(45), RoutingStrategies.Tunnel, handledEventsToo: true);
        ViewportContainer.SizeChanged += (_, _) => ScheduleSyncActiveTabBounds(raise: false);
        PropertyChanged += (_, args) =>
        {
            if (args.Property == WindowStateProperty && WindowState == WindowState.FullScreen)
            {
                // Native macOS Full Screen moves the host window to a separate Space where the
                // docked Flash overlay cannot follow. Redirect to Maximized in the same Space.
                Dispatcher.UIThread.Post(() =>
                {
                    WindowState = WindowState.Maximized;
                    SyncActiveTabBounds(raise: true);
                }, DispatcherPriority.Render);
                return;
            }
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
            // NSApplicationActivateAllWindows (1 << 0) | NSApplicationActivateIgnoringOtherApps (1 << 1) = 3
            return ObjC_MsgSend_Bool_ULong(app, ObjC_RegisterName("activateWithOptions:"), 3UL);
        }
        catch
        {
            return false;
        }
    }

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "pthread_set_qos_class_self_np")]
    private static extern int MacSetThreadQoS(uint qosClass, int relativePriority);

    private void ConfigureMacHostWindow()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        try
        {
            // Keep host UI thread on Apple Silicon Performance cores (QOS_CLASS_USER_INTERACTIVE = 0x21)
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

            // Replace green-button Space Full Screen with in-Space Zoom/Maximize:
            // clear NSWindowCollectionBehaviorFullScreenPrimary (1 << 7) and set FullScreenNone (1 << 9).
            ulong current = (ulong)ObjC_MsgSend_Long(nsWin, selCollectionBehavior);
            ulong updated = (current & ~(1UL << 7)) | (1UL << 9);
            ObjC_MsgSend_Void_ULong(nsWin, ObjC_RegisterName("setCollectionBehavior:"), updated);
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

            // Queue/Scheduler launched the first account while MacSkua host wasn't open yet:
            // start the host window detached (--no-initial-tab), wait for it to listen, then forward & track tabPid.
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

    private static bool IsHostAlive(out int port)
    {
        port = 0;
        try
        {
            if (!File.Exists(HostPortFile))
                return false;

            string raw = File.ReadAllText(HostPortFile).Trim();
            string[] parts = raw.Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out int hostPid) && int.TryParse(parts[1], out port))
            {
                using Process hostProc = Process.GetProcessById(hostPid);
                if (hostProc.HasExited)
                    return false;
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
            if (!IsHostAlive(out int port))
                return false;

            using TcpClient tcp = new();
            var connectTask = tcp.ConnectAsync("127.0.0.1", port);
            if (!connectTask.Wait(1000) || !tcp.Connected)
                return false;

            using NetworkStream ns = tcp.GetStream();
            ns.ReadTimeout = 5000;
            using StreamWriter sw = new(ns, new UTF8Encoding(false)) { AutoFlush = true };
            using StreamReader sr = new(ns, Encoding.UTF8);
            sw.WriteLine(JsonSerializer.Serialize(clientArgs));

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
        _cts = new CancellationTokenSource();
        StartSingleInstanceListener();

        bool skipInitialTab = _initialClientArgs.Any(a => string.Equals(a, "--no-initial-tab", StringComparison.OrdinalIgnoreCase));
        if (!skipInitialTab)
            SpawnTab(_initialClientArgs);

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _statusTimer.Tick += (_, _) => _ = PollTabsStatusAsync();
        _statusTimer.Start();
    }

    private void StartSingleInstanceListener()
    {
        try
        {
            Directory.CreateDirectory(HostDir);
            _hostListener = new TcpListener(IPAddress.Loopback, 0);
            _hostListener.Start();
            int port = ((IPEndPoint)_hostListener.LocalEndpoint).Port;
            File.WriteAllText(HostPortFile, $"{Environment.ProcessId}:{port}");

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
                                string[]? args = JsonSerializer.Deserialize<string[]>(line);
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
        psi.Environment["DOTNET_GCConserveMemory"] = "9";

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
            Process = proc,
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
        _ = WaitForTabOsrReadyAsync(session);
        return proc.Id;
    }

    private async Task WaitForTabOsrReadyAsync(TabSession session)
    {
        for (int attempt = 0; attempt < 120 && !_closing && !session.IsClosing && !IsProcessExited(session.Process); attempt++)
        {
            await Task.Delay(300).ConfigureAwait(false);
            if (_closing || session.IsClosing || IsProcessExited(session.Process))
                return;
            if (await RefreshTabStatusAsync(session).ConfigureAwait(false) && session.Loaded)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (_closing || session.IsClosing || !_tabs.Contains(session))
                        return;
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

        // Immediately hide previous tab so only 1 GPU Flash viewport is visible on screen
        if (previous is not null)
            _ = SendTabCommandAsync(previous, new { cmd = "syncBounds", x = 0, y = 0, width = 960, height = 540, visible = false, raise = false });

        ActiveAbyssalToggle.IsChecked = session.Abyssal;
        UpdateOverlaysForActiveTab();
        RebuildTabBar();
        RebuildPluginsMenu();
        UpdateStatusBar();
        SyncActiveTabBounds(raise: true);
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
            // Keep viewport visible while MacSkua itself is still the active app
            // (e.g., NSOpenPanel file picker, sheets, popovers, or child dialogs).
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
        // Always re-pin MacSkuaPlayer 1 layer above MacTabbedHostWindow on activation (single clean call,
        // keeps tool windows like Jump/Auto on top because MacSkuaPlayer uses NSWindowAbove hostWindowNumber).
        SyncActiveTabBounds(raise: true);
    }

    private CancellationTokenSource? _repinCts;

    private void ScheduleRePinActiveTab(int delayMs = 45)
    {
        if (_closing || _activeTab is null || _hideForUnfocusedApp)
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

                    // Keep the docked viewport visible when clicking inside MacSkuaPlayer OR when opening/using
                    // any MacSkua tool window (Jump, Auto, Script Loader, etc.) owned by a tab backend process.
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
                && !_hideForUnfocusedApp
                && (_activeTab.Loaded || _activeTab.LoadTimeoutElapsed);
            if (!visible)
                raise = false;
            Point offset = VisualExtensions.TranslatePoint(ViewportContainer, new Point(0, 0), this)
                ?? new Point(0, 72);
            // On macOS Avalonia.Native, PointToScreen already returns logical macOS screen points (1x),
            // matching Electron BrowserWindow.setBounds directly without dividing by RenderScaling.
            PixelPoint topLeft = VisualExtensions.PointToScreen(this, offset);
            int x = topLeft.X;
            int y = topLeft.Y;
            int w = Math.Max(100, (int)Math.Round(ViewportContainer.Bounds.Width > 0 ? ViewportContainer.Bounds.Width : Bounds.Width));
            int h = Math.Max(100, (int)Math.Round(ViewportContainer.Bounds.Height > 0 ? ViewportContainer.Bounds.Height : Math.Max(100, Bounds.Height - 96)));

            long hostWindowNumber = GetMacHostWindowNumber();
            var nextBounds = (_activeTab, x, y, w, h, visible, hostWindowNumber);
            if (!raise && _lastSentBounds == nextBounds)
                return;
            _lastSentBounds = nextBounds;
            _ = SendTabCommandAsync(_activeTab, new { cmd = "syncBounds", x, y, width = w, height = h, visible, raise, hostWindowNumber });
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
            _ = SendTabCommandAsync(session, new { cmd = "shutdown" });
            _ = Task.Run(async () =>
            {
                await Task.Delay(800).ConfigureAwait(false);
                try { if (!IsProcessExited(session.Process)) session.Process.Kill(entireProcessTree: true); } catch { }
            });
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
            return;
        }

        if (_activeTab.Abyssal)
        {
            AbyssalOverlay.IsVisible = true;
            LoadingOverlay.IsVisible = false;
            return;
        }

        AbyssalOverlay.IsVisible = false;
        LoadingOverlay.IsVisible = !_activeTab.Loaded;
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
                    Width = 6,
                    Height = 6,
                    CornerRadius = new CornerRadius(3),
                    Background = tab.ScriptRunning ? Brush.Parse("#34D399") : (tab.LoggedIn ? Brush.Parse("#60A5FA") : Brush.Parse("#71717A")),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            content.Children.Add(new TextBlock
            {
                Text = tab.DisplayName,
                FontSize = 12,
                FontWeight = isSelected ? FontWeight.Medium : FontWeight.Normal,
                Foreground = isSelected ? Brush.Parse("#F5F5F5") : Brush.Parse("#A3A3A3"),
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
                CornerRadius = new CornerRadius(4),
                Content = new MaterialIcon { Kind = MaterialIconKind.Close, Width = 10, Height = 10, Foreground = Brush.Parse("#8A8A94") },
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
                Height = 28,
                Padding = new Thickness(10, 0, 6, 0),
                CornerRadius = new CornerRadius(6, 6, 0, 0),
                BorderThickness = isSelected ? new Thickness(1, 1, 1, 0) : new Thickness(0),
                Background = isSelected ? Brush.Parse("#222226") : Brushes.Transparent,
                BorderBrush = isSelected ? Brush.Parse("#34343A") : Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            tabBtn.Click += (_, _) => SelectTab(captured);

            TabsPanel.Children.Add(tabBtn);
        }

        TabCountText.Text = _tabs.Count == 1 ? "1 tab" : $"{_tabs.Count} tabs";
    }

    private void UpdateStatusBar()
    {
        if (_activeTab is null)
        {
            StatusText.Text = "No active tab";
            Title = "MacSkua";
            return;
        }

        string mode = _activeTab.Abyssal ? " (Abyssal)" : "";
        string script = _activeTab.ScriptRunning ? $" · {_activeTab.ScriptName}" : "";
        string map = !string.IsNullOrWhiteSpace(_activeTab.Map) ? $" · {_activeTab.Map}" : "";
        string hp = _activeTab.MaxHp > 0 ? $" · HP {_activeTab.Hp}/{_activeTab.MaxHp}" : "";
        StatusText.Text = $"{_activeTab.DisplayName}{mode}{map}{hp}{script}";
        Title = $"MacSkua — {_activeTab.DisplayName}{mode}";
    }

    private async Task PollTabsStatusAsync()
    {
        if (_closing || _tabs.Count == 0)
            return;

        TabSession[] snapshot = _tabs.ToArray();
        bool changed = false;

        List<TabSession>? newlyLoaded = null;
        List<(string Leader, List<(string Action, int QuestId)> Events)>? questSyncBatch = null;
        bool activeToolWindowClosed = false;

        foreach (TabSession tab in snapshot)
        {
            if (tab.IsClosing || IsProcessExited(tab.Process)) continue;
            string oldName = tab.DisplayName;
            bool oldRunning = tab.ScriptRunning;
            bool oldAbyssal = tab.Abyssal;
            bool oldLoggedIn = tab.LoggedIn;
            bool oldLoaded = tab.Loaded;
            bool oldHasToolWindow = tab.HasToolWindow;
            int oldOsrPort = tab.OsrPort;

            bool isLite = tab != _activeTab;
            if (await RefreshTabStatusAsync(tab, isLite).ConfigureAwait(false))
            {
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
                    oldLoaded != tab.Loaded || oldOsrPort != tab.OsrPort)
                {
                    changed = true;
                }
            }
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_closing)
                return;
            if (questSyncBatch is not null && _rawTcpWindow is not null)
            {
                foreach (var (leaderName, events) in questSyncBatch)
                    _rawTcpWindow.ForwardLeaderQuestEvents(leaderName, events);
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
            if (activeToolWindowClosed && !_hideForUnfocusedApp && _activeTab is not null)
            {
                SyncActiveTabBounds(raise: true);
            }
            if (_activeTab is not null)
            {
                ActiveAbyssalToggle.IsChecked = _activeTab.Abyssal;
                UpdateOverlaysForActiveTab();
                RebuildPluginsMenu();
                UpdateStatusBar();
            }
            if (changed)
                RebuildTabBar();
        });
    }

    private static async Task<bool> RefreshTabStatusAsync(TabSession tab, bool lite = false)
    {
        string? resp = await SendTabCommandAsync(tab, new { cmd = "getStatus", lite }).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(resp))
            return false;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(resp);
            JsonElement root = doc.RootElement;
            if (!root.TryGetProperty("ok", out var okEl) || !okEl.GetBoolean())
                return false;

            if (root.TryGetProperty("osrPort", out var pEl)) tab.OsrPort = pEl.GetInt32();
            if (root.TryGetProperty("loaded", out var lEl)) tab.Loaded = lEl.GetBoolean();
            if (root.TryGetProperty("loggedIn", out var liEl)) tab.LoggedIn = liEl.GetBoolean();
            if (root.TryGetProperty("username", out var uEl))
            {
                string? u = uEl.GetString();
                if (!string.IsNullOrWhiteSpace(u)) tab.DisplayName = u;
            }
            if (root.TryGetProperty("map", out var mEl)) tab.Map = mEl.GetString() ?? string.Empty;
            if (root.TryGetProperty("fullMap", out var fmEl)) tab.FullMap = fmEl.GetString() ?? string.Empty;
            if (root.TryGetProperty("hp", out var hpEl)) tab.Hp = hpEl.GetInt32();
            if (root.TryGetProperty("maxHp", out var mhpEl)) tab.MaxHp = mhpEl.GetInt32();
            if (root.TryGetProperty("mp", out var mpEl)) tab.Mp = mpEl.GetInt32();
            if (root.TryGetProperty("maxMp", out var mmpEl)) tab.MaxMp = mmpEl.GetInt32();
            if (root.TryGetProperty("scriptRunning", out var srEl)) tab.ScriptRunning = srEl.GetBoolean();
            if (root.TryGetProperty("hasToolWindow", out var htwEl)) tab.HasToolWindow = htwEl.GetBoolean();
            if (root.TryGetProperty("scriptName", out var snEl)) tab.ScriptName = snEl.GetString() ?? string.Empty;
            if (root.TryGetProperty("abyssal", out var aEl)) tab.Abyssal = aEl.GetBoolean();
            else if (root.TryGetProperty("headless", out var hEl)) tab.Abyssal = hEl.GetBoolean();
            if (root.TryGetProperty("lagKiller", out var lkEl)) tab.LagKiller = lkEl.GetBoolean();
            if (root.TryGetProperty("disableFx", out var fxEl)) tab.DisableFx = fxEl.GetBoolean();
            if (root.TryGetProperty("hidePlayers", out var hpvEl)) tab.HidePlayers = hpvEl.GetBoolean();
            if (root.TryGetProperty("backend", out var bkEl)) tab.Backend = bkEl.GetString() ?? string.Empty;
            if (root.TryGetProperty("plugins", out var plEl) && plEl.ValueKind == JsonValueKind.Array)
            {
                tab.Plugins = plEl.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
            }
            if (root.TryGetProperty("questEvents", out var qeEl) && qeEl.ValueKind == JsonValueKind.Array && qeEl.GetArrayLength() > 0)
            {
                List<(string, int)> events = new();
                foreach (JsonElement item in qeEl.EnumerateArray())
                {
                    string action = item.TryGetProperty("action", out var actEl) ? (actEl.GetString() ?? string.Empty) : string.Empty;
                    int id = item.TryGetProperty("id", out var idEl) ? idEl.GetInt32() : 0;
                    if (id > 0 && !string.IsNullOrWhiteSpace(action))
                        events.Add((action, id));
                }
                if (events.Count > 0)
                    tab.PendingQuestEvents = events;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<string?> SendTabCommandAsync(TabSession tab, object payload, int timeoutMs = 1500)
    {
        try
        {
            using TcpClient tcp = new();
            using CancellationTokenSource cts = new(timeoutMs);
            await tcp.ConnectAsync("127.0.0.1", tab.ControlPort, cts.Token).ConfigureAwait(false);
            using NetworkStream ns = tcp.GetStream();
            using StreamWriter sw = new(ns, new UTF8Encoding(false)) { AutoFlush = true };
            using StreamReader sr = new(ns, Encoding.UTF8);
            await sw.WriteLineAsync(JsonSerializer.Serialize(payload)).ConfigureAwait(false);
            return await sr.ReadLineAsync(cts.Token).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    // --- UI Event Handlers ---

    private Process? _managerProcess;
    private RawTcpRunnerWindow? _rawTcpWindow;

    private void NativeOpenRawTcp_Click(object? sender, EventArgs e) => OpenRawTcp_Click(sender, new RoutedEventArgs());

    private void OpenRawTcp_Click(object? sender, RoutedEventArgs e)
    {
        if (_rawTcpWindow is not null)
        {
            _rawTcpWindow.RefreshLeaders();
            if (_rawTcpWindow.WindowState == WindowState.Minimized)
                _rawTcpWindow.WindowState = WindowState.Normal;
            SnapSideBySide(_rawTcpWindow);
            _rawTcpWindow.Activate();
            return;
        }

        _rawTcpWindow = new RawTcpRunnerWindow(
            openLeadersProvider: GetOpenTabUsernames,
            leaderMapProvider: TryGetOpenTabMap);
        _rawTcpWindow.Closed += (_, _) => _rawTcpWindow = null;
        _rawTcpWindow.Opened += (_, _) => SnapSideBySide(_rawTcpWindow);
        // Standalone top-level window (no owner) so macOS yellow Minimize button stays enabled
        _rawTcpWindow.Show();
        SnapSideBySide(_rawTcpWindow);
    }

    private IReadOnlyList<string> GetOpenTabUsernames()
    {
        return _tabs
            .Where(t => !t.IsClosing && !string.IsNullOrWhiteSpace(t.DisplayName))
            .Select(t => t.DisplayName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private string? TryGetOpenTabMap(string username)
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

    private void SnapSideBySide(Window companion)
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
            // Keep default window placement if screen metrics unavailable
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

            // Check tracked Manager process first, then any externally launched MacSkua.Manager instance
            // (e.g., when MacSkua was launched from Manager).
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
                // Manager hides its window on close (OnClosing -> Hide()) while keeping the process alive.
                // Signal Manager's wake listener so it calls Show() before activating the process on macOS.
                TryWakeMacManagerWindow(managerPid);
                ActivateMacProcess(managerPid);
                return;
            }

            string baseDir = AppContext.BaseDirectory;
            string managerExe = Path.Combine(baseDir, "MacSkua.Manager");
            if (!File.Exists(managerExe))
            {
                // Dev fallback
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

            // Also write shared playlist file for parity with Windows tools.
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
            UpdateStatusBar();
            dialog.ShowMessageBox($"MacSkua v{Skua.App.Avalonia.Services.MacAppUpdaterService.CurrentVersionString} is up to date (latest: {release.TagName}).", "MacSkua Update");
            return;
        }

        double mb = release.AssetSize / (1024.0 * 1024.0);
        bool? confirm = dialog.ShowMessageBox(
            $"MacSkua {release.TagName} is available (current: v{Skua.App.Avalonia.Services.MacAppUpdaterService.CurrentVersionString}).\n\n" +
            $"Package: {release.AssetName} ({mb:F1} MB)\n" +
            $"Your current version will be backed up automatically for 1-click Rollback.\n\n" +
            "Download, install, and restart MacSkua now?",
            "Update Available",
            yesAndNo: true);
        if (confirm != true)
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
            "MacSkua will restore that version, run xattr -cr, and restart.",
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

    private string _lastPluginsKey = string.Empty;

    private void RebuildPluginsMenu()
    {
        if (_activeTab is null)
            return;

        string key = string.Join("|", _activeTab.Plugins);
        if (key == _lastPluginsKey)
            return;
        _lastPluginsKey = key;

        PluginsMenu.Items.Clear();
        MenuItem viewPlugins = new() { Header = "View Plugins", Tag = "Plugins" };
        viewPlugins.Click += MenuOpenWindow_Click;
        PluginsMenu.Items.Add(viewPlugins);

        if (_activeTab.Plugins.Length > 0)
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
        string? path = fileDialog.OpenFile(ClientFileSources.SkuaScriptsDIR, "Skua Scripts (*.cs)|*.cs");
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
        _ = SendTabCommandAsync(_activeTab, new { cmd = "setLagKiller", value = _activeTab.LagKiller });
    }

    private void ActiveDisableFx_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeTab is null) return;
        _activeTab.DisableFx = !_activeTab.DisableFx;
        _ = SendTabCommandAsync(_activeTab, new { cmd = "setDisableFx", value = _activeTab.DisableFx });
    }

    private void ActiveHidePlayers_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeTab is null) return;
        _activeTab.HidePlayers = !_activeTab.HidePlayers;
        _ = SendTabCommandAsync(_activeTab, new { cmd = "setHidePlayers", value = _activeTab.HidePlayers });
    }

    private void ActiveAutoAttack_Click(object? sender, RoutedEventArgs e)
    {
        if (_activeTab is not null)
            _ = SendTabCommandAsync(_activeTab, new { cmd = "toggleAutoAttack" });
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

    // --- Army Controls ---

    private async void ArmyStartAll_Click(object? sender, RoutedEventArgs e)
    {
        TabSession[] tabs = _tabs.ToArray();

        // If Launcher tab(s) exist, let the primary tab configure & save shared Script Options (.cfg) ONCE
        // before launching SKADI accounts and remaining Launcher tabs (avoids duplicate popups and stale .cfg).
        if (tabs.Length > 0)
        {
            await SendTabCommandAsync(tabs[0], new { cmd = "configureScriptIfNeeded" }, timeoutMs: 300_000);
        }

        if (_rawTcpWindow is not null && _rawTcpWindow.HasConfiguredSlots)
            _ = _rawTcpWindow.StartAllFromHostAsync(calledFromLauncherHost: tabs.Length > 0);

        for (int i = 0; i < tabs.Length; i++)
        {
            TabSession tab = tabs[i];
            string? res = await SendTabCommandAsync(tab, new { cmd = "startScript", silentConfig = true });
            if (res is null)
                _ = SendTabCommandAsync(tab, new { cmd = "startScript", silentConfig = true });
            if (i < tabs.Length - 1)
                await Task.Delay(600);
        }

        // Verification sweep: ensure every tab actually entered Running state (catches transient compile races).
        await Task.Delay(2500);
        foreach (TabSession tab in tabs)
        {
            if (_closing || tab.IsClosing)
                continue;
            try
            {
                string? statusJson = await SendTabCommandAsync(tab, new { cmd = "getStatus" });
                bool running = false;
                if (!string.IsNullOrWhiteSpace(statusJson))
                {
                    using JsonDocument doc = JsonDocument.Parse(statusJson);
                    if (doc.RootElement.TryGetProperty("scriptRunning", out var rEl))
                        running = rEl.GetBoolean();
                }
                if (!running)
                    _ = SendTabCommandAsync(tab, new { cmd = "startScript", silentConfig = true });
            }
            catch { }
        }
    }

    private void ArmyStopAll_Click(object? sender, RoutedEventArgs e)
    {
        _rawTcpWindow?.StopAllFromHost();

        foreach (TabSession tab in _tabs.ToArray())
            _ = SendTabCommandAsync(tab, new { cmd = "stopScript" });
    }

    private void ArmyLoadAll_Click(object? sender, RoutedEventArgs e)
    {
        IFileDialogService fileDialog = Ioc.Default.GetRequiredService<IFileDialogService>();
        string? path = fileDialog.OpenFile(ClientFileSources.SkuaScriptsDIR, "Skua Scripts (*.cs)|*.cs");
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

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _closing = true;
        try { _rawTcpWindow?.Close(); } catch { }
        StrongReferenceMessenger.Default.UnregisterAll(this);
        _statusTimer?.Stop();
        _boundsSyncTimer?.Stop();
        try { _cts?.Cancel(); } catch { }
        try { _hostListener?.Stop(); } catch { }
        try { if (File.Exists(HostPortFile)) File.Delete(HostPortFile); } catch { }

        TabSession[] remaining = _tabs.ToArray();
        _tabs.Clear();

        foreach (TabSession tab in remaining)
        {
            _ = SendTabCommandAsync(tab, new { cmd = "shutdown" });
        }

        // Give tabs a brief window to stop scripts cleanly, then force-kill stragglers.
        Task.Delay(350).Wait();
        foreach (TabSession tab in remaining)
        {
            tab.IsClosing = true;
            try { if (!IsProcessExited(tab.Process)) tab.Process.Kill(entireProcessTree: true); } catch { }
        }

        // Close owned Manager helper so macOS never leaves an orphaned process blocking app relaunch.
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
