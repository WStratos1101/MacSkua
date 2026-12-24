// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.DependencyInjection;
using MacSkua.PacketPoC.Protocol;
using MacSkua.PacketPoC.Skills;
using MacSkua.PacketPoC.Ultra;
using Skua.Core.Interfaces;
using Skua.Core.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Views;

/// <summary>
/// SKADI Assistant: runs up to 7 full Skua.Core bot accounts over headless Raw TCP (--mac-tab --raw-tcp)
/// with ZERO Flash/Ruffle/GPU — 100% real Roslyn C# script parity with Launcher tabs.
/// </summary>
public partial class RawTcpRunnerWindow : Window
{
    public const int MaxSquadSlots = 7;
    private const string NoneOption = "(None)";
    private const string KeepCurrentClass = "(Keep current)";
    private const string DefaultSkillsOption = "(Default 1-2-3-4-5)";

    private sealed record ServerChoice(string Name, string Display)
    {
        public override string ToString() => Display;
    }

    private sealed record AccountChoice(string Username, string Password, string Display)
    {
        public override string ToString() => Display;
    }

    private static readonly string[] FallbackServerNames =
    [
        "Twilly", "Artix", "Yorumi", "Galanoth", "Espada", "Sepulchure", "Gravelyn", "Safiria", "Twig"
    ];

    private static readonly string[] CommonClassNames =
    [
        "ArchPaladin", "Lord of Order", "StoneCrusher", "Legion Revenant",
        "Verus DoomKnight", "Chaos Avenger", "Void Highlord", "ArchMage",
        "Dragon of Time", "LightCaster", "Frostval Barbarian", "Quantum Chronomancer", "King's Echo"
    ];

    private readonly Func<IReadOnlyList<string>>? _openLeadersProvider;
    private readonly Func<string, string?>? _leaderMapProvider;
    private readonly ObservableCollection<RawTcpSlotItem> _slots = new();
    private readonly StringBuilder _allLogBuffer = new();
    private readonly string _logDir;
    private readonly string _scriptsDir;
    private readonly string _sessionLogPath;
    private StreamWriter? _sessionLogWriter;
    private int _logFlushTickCount;
    private string? _loadedBotPath;
    private RawTcpSlotItem? _selectedSlot;
    private bool _configExpanded = true;
    private bool _logDirty;
    private bool _sameRoomEnabled;
    private int _sameRoomNumber;
    private DispatcherTimer? _logFlushTimer;

    public bool HasConfiguredSlots => _slots.Count > 0;

    public RawTcpRunnerWindow() : this(null, null)
    {
    }

    public RawTcpRunnerWindow(
        Func<IReadOnlyList<string>>? openLeadersProvider,
        Func<string, string?>? leaderMapProvider)
    {
        _openLeadersProvider = openLeadersProvider;
        _leaderMapProvider = leaderMapProvider;

        InitializeComponent();

        string appSupport = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support", "MacSkua");
        _logDir = Path.Combine(appSupport, "raw_tcp_logs");
        _scriptsDir = Path.Combine(appSupport, "Scripts");
        Directory.CreateDirectory(_logDir);
        _sessionLogPath = Path.Combine(_logDir, $"skadi_session_{DateTime.Now:yyyyMMdd_HHmmss}.log");
        try
        {
            _sessionLogWriter = new StreamWriter(
                new FileStream(_sessionLogPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite),
                new UTF8Encoding(false))
            {
                AutoFlush = false
            };
        }
        catch { }

        RosterListBox.ItemsSource = _slots;
        _slots.CollectionChanged += (_, _) => UpdateSquadCounters();

        PopulateServers(FallbackServerNames.Select(n => new ServerChoice(n, n)).ToList(), "Twilly");
        LoadSavedAccounts();
        LoadClassesDropdown();
        LoadSkillsDropdown();
        RefreshLeaders();
        UpdateSquadCounters();

        Opened += async (_, _) =>
        {
            LoadSavedAccounts();
            RefreshLeaders();
            await RefreshServersAsync();
        };
        Activated += (_, _) => LoadSavedAccounts();
        _logFlushTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _logFlushTimer.Tick += (_, _) =>
        {
            if (_logDirty)
            {
                _logDirty = false;
                RefreshLogView();
            }
            if (++_logFlushTickCount >= 8)
            {
                _logFlushTickCount = 0;
                try { _sessionLogWriter?.Flush(); } catch { }
            }
        };
        _logFlushTimer.Start();
        Closed += (_, _) =>
        {
            _logFlushTimer?.Stop();
            ShutdownAllBackends();
            try
            {
                _sessionLogWriter?.Flush();
                _sessionLogWriter?.Dispose();
                _sessionLogWriter = null;
            }
            catch { }
        };
    }

    private void LoadClassesDropdown()
    {
        List<string> classes = new() { KeepCurrentClass };
        classes.AddRange(CommonClassNames);
        string current = GetSelectedClassName() ?? KeepCurrentClass;
        ClassCombo.ItemsSource = classes;
        int idx = classes.FindIndex(c => string.Equals(c, current, StringComparison.OrdinalIgnoreCase));
        ClassCombo.SelectedIndex = idx >= 0 ? idx : 0;
    }

    private void LoadSkillsDropdown()
    {
        List<string> items = new() { DefaultSkillsOption };
        foreach (SkillPreset preset in AdvancedSkillCatalog.LoadAll())
            items.Add(preset.Key);
        SkillCombo.ItemsSource = items;
        SkillCombo.SelectedIndex = 0;
    }

    private string? GetSelectedClassName()
    {
        string raw = (!string.IsNullOrWhiteSpace(ClassCombo?.Text) ? ClassCombo.Text : ClassCombo?.SelectedItem as string ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(raw) || raw.Equals(KeepCurrentClass, StringComparison.OrdinalIgnoreCase))
            return null;
        return raw;
    }

    private async void EquipClassNow_Click(object? sender, RoutedEventArgs e)
    {
        string? cls = GetSelectedClassName();
        if (string.IsNullOrWhiteSpace(cls))
        {
            AppendGlobalLog("[Class] Select or type a class name first.");
            return;
        }

        IEnumerable<RawTcpSlotItem> targets = _selectedSlot is { BackendConnected: true }
            ? [_selectedSlot]
            : _slots.Where(s => s.BackendConnected);

        foreach (RawTcpSlotItem slot in targets)
        {
            await SendBackendCommandAsync(slot.BackendPort, new { cmd = "rawTcpEquipClass", className = cls });
            LogForSlot(slot, $"[Class] Equipping '{cls}'...");
        }
    }

    private void RefreshLeaders_Click(object? sender, RoutedEventArgs e) => RefreshLeaders();

    public void RefreshLeaders()
    {
        string current = GetFollowTarget();
        List<string> leaders = new() { NoneOption };

        if (_openLeadersProvider is not null)
        {
            foreach (string name in _openLeadersProvider())
            {
                if (!string.IsNullOrWhiteSpace(name) &&
                    !name.Equals("Account", StringComparison.OrdinalIgnoreCase) &&
                    !leaders.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    leaders.Add(name);
                }
            }
        }

        if (AccountPickerCombo.ItemsSource is IEnumerable<AccountChoice> saved)
        {
            foreach (AccountChoice acc in saved)
            {
                if (!leaders.Contains(acc.Username, StringComparer.OrdinalIgnoreCase))
                    leaders.Add(acc.Username);
            }
        }

        FollowCombo.ItemsSource = leaders;
        if (!string.IsNullOrWhiteSpace(current))
        {
            int idx = leaders.FindIndex(l => string.Equals(l, current, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) FollowCombo.SelectedIndex = idx;
            else FollowCombo.Text = current;
        }
        else
        {
            FollowCombo.SelectedIndex = 0;
        }

        UpdateSquadCounters();
    }

    private string GetFollowTarget()
    {
        string raw = (!string.IsNullOrWhiteSpace(FollowCombo?.Text) ? FollowCombo.Text : FollowCombo?.SelectedItem as string ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(raw) || raw.Equals(NoneOption, StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        return raw;
    }

    private void ToggleConfig_Click(object? sender, RoutedEventArgs e)
    {
        _configExpanded = !_configExpanded;
        ConfigDrawer.IsVisible = _configExpanded;
    }

    private void ToggleManual_Click(object? sender, RoutedEventArgs e)
    {
        ManualAccountRow.IsVisible = !ManualAccountRow.IsVisible;
    }

    private async void RefreshServers_Click(object? sender, RoutedEventArgs e) => await RefreshServersAsync();

    private async Task RefreshServersAsync()
    {
        string current = GetSelectedServerName();
        try
        {
            using AqwHttpClient http = new();
            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
            IReadOnlyList<AqwServerInfo> servers = await http.GetServersAsync(cts.Token);
            if (servers.Count == 0)
                return;

            List<ServerChoice> choices = servers
                .Where(s => s.Online && !string.IsNullOrWhiteSpace(s.Name))
                .OrderByDescending(s => string.Equals(s.Name, "Twilly", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(s => string.Equals(s.Name, "Artix", StringComparison.OrdinalIgnoreCase))
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .Select(s => new ServerChoice(
                    s.Name,
                    s.MaxPlayers > 0 ? $"{s.Name} ({s.PlayerCount}/{s.MaxPlayers})" : s.Name))
                .ToList();

            if (choices.Count > 0)
                PopulateServers(choices, current);
        }
        catch (Exception ex)
        {
            AppendGlobalLog($"[Servers] Fallback list ({ex.Message})");
        }
    }

    private void PopulateServers(List<ServerChoice> choices, string preferredName)
    {
        ServerCombo.ItemsSource = choices;
        int idx = choices.FindIndex(c => string.Equals(c.Name, preferredName, StringComparison.OrdinalIgnoreCase));
        ServerCombo.SelectedIndex = idx >= 0 ? idx : 0;
    }

    private string GetSelectedServerName()
    {
        if (ServerCombo?.SelectedItem is ServerChoice choice)
            return choice.Name;
        return "Twilly";
    }

    private void LoadSavedAccounts()
    {
        try
        {
            ISettingsService? settings = Ioc.Default.GetService<ISettingsService>();
            Dictionary<string, AccountData>? accounts = settings?.Get<Dictionary<string, AccountData>>("ManagedAccounts");

            string? prevUser = (AccountPickerCombo?.SelectedItem as AccountChoice)?.Username;
            List<AccountChoice> choices = new();
            if (accounts is not null)
            {
                foreach (KeyValuePair<string, AccountData> kv in accounts.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                {
                    string label = string.IsNullOrWhiteSpace(kv.Value.DisplayName)
                        ? kv.Key
                        : $"{kv.Value.DisplayName} ({kv.Key})";
                    choices.Add(new AccountChoice(kv.Key, kv.Value.Password, label));
                }
            }

            AccountPickerCombo.ItemsSource = choices;
            if (choices.Count > 0)
            {
                int idx = !string.IsNullOrWhiteSpace(prevUser)
                    ? choices.FindIndex(c => c.Username.Equals(prevUser, StringComparison.OrdinalIgnoreCase))
                    : 0;
                AccountPickerCombo.SelectedIndex = idx >= 0 ? idx : 0;
            }
        }
        catch (Exception ex)
        {
            AppendGlobalLog($"[UI] Could not load ManagedAccounts: {ex.Message}");
        }
    }

    private void AddSlot_Click(object? sender, RoutedEventArgs e)
    {
        if (AccountPickerCombo.SelectedItem is not AccountChoice choice)
            return;
        TryAddSlot(choice.Username, choice.Password, choice.Username);
    }

    private void AddManualSlot_Click(object? sender, RoutedEventArgs e)
    {
        string user = (ManualUserBox.Text ?? string.Empty).Trim();
        string pass = ManualPassBox.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(pass))
            return;

        if (TryAddSlot(user, pass, user))
        {
            ManualUserBox.Text = string.Empty;
            ManualPassBox.Text = string.Empty;
            ManualAccountRow.IsVisible = false;
        }
    }

    private bool TryAddSlot(string username, string password, string displayName)
    {
        if (_slots.Count >= MaxSquadSlots)
        {
            AppendGlobalLog($"[SKADI] Max {MaxSquadSlots} accounts reached.");
            return false;
        }

        if (_slots.Any(s => string.Equals(s.Username, username, StringComparison.OrdinalIgnoreCase)))
        {
            AppendGlobalLog($"[SKADI] '{username}' is already in squad.");
            return false;
        }

        _slots.Add(new RawTcpSlotItem
        {
            Username = username,
            Password = password,
            DisplayName = displayName
        });
        UpdateSquadCounters();
        return true;
    }

    private void RemoveSlot_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not RawTcpSlotItem slot)
            return;

        KillSlotBackend(slot);
        if (_selectedSlot == slot)
            _selectedSlot = null;
        _slots.Remove(slot);
        RefreshLogView();
        UpdateSquadCounters();
    }

    private void ToggleSlotRun_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not RawTcpSlotItem slot)
            return;

        if (slot.IsRunning)
            KillSlotBackend(slot);
        else
            _ = StartSlotAsync(slot, autoStartScript: !string.IsNullOrWhiteSpace(_loadedBotPath));
    }

    // ==================== HOST ORCHESTRATION (Load All / Start All / Stop All / Same Room) ====================

    public void LoadBotScriptFromHost(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        Dispatcher.UIThread.Post(() => ApplyLoadedBotPath(path, fromHost: true));
    }

    public void SetSameRoomFromHost(bool enabled, int roomNumber)
    {
        _sameRoomEnabled = enabled;
        _sameRoomNumber = roomNumber;
        foreach (RawTcpSlotItem slot in _slots.Where(s => s.BackendPort > 0))
            _ = SendBackendCommandAsync(slot.BackendPort, new { cmd = "setSameRoom", enabled, roomNumber });
    }

    public async Task StartAllFromHostAsync()
    {
        if (_slots.Count == 0)
            return;

        _configExpanded = false;
        ConfigDrawer.IsVisible = false;

        List<RawTcpSlotItem> list = _slots.ToList();
        for (int i = 0; i < list.Count; i++)
        {
            RawTcpSlotItem slot = list[i];
            if (!slot.IsRunning)
            {
                _ = StartSlotAsync(slot, autoStartScript: !string.IsNullOrWhiteSpace(_loadedBotPath));
                if (i < list.Count - 1)
                    await Task.Delay(700);
            }
            else if (slot.BackendConnected && !string.IsNullOrWhiteSpace(_loadedBotPath))
            {
                _ = LoadAndStartScriptOnSlotAsync(slot, _loadedBotPath);
                if (i < list.Count - 1)
                    await Task.Delay(500);
            }
        }
    }

    public void StopAllFromHost()
    {
        Dispatcher.UIThread.Post(() =>
        {
            foreach (RawTcpSlotItem slot in _slots)
            {
                if (slot.BackendPort > 0 && slot.BackendConnected)
                {
                    _ = SendBackendCommandAsync(slot.BackendPort, new { cmd = "stopScript" });
                    LogForSlot(slot, "[SKADI] Script stopped (TCP stays online).");
                }
            }
        });
    }

    private async void StartAll_Click(object? sender, RoutedEventArgs e)
    {
        if (_slots.Count == 0)
        {
            if (AccountPickerCombo.SelectedItem is AccountChoice choice)
                TryAddSlot(choice.Username, choice.Password, choice.Username);
            else
                return;
        }

        await StartAllFromHostAsync();
    }

    private void StopAll_Click(object? sender, RoutedEventArgs e) => ShutdownAllBackends();

    private void ShutdownAllBackends()
    {
        foreach (RawTcpSlotItem slot in _slots)
            KillSlotBackend(slot);
    }

    private void KillSlotBackend(RawTcpSlotItem slot)
    {
        slot.RunCts?.Cancel();
        if (slot.BackendPort > 0)
        {
            int port = slot.BackendPort;
            _ = Task.Run(async () =>
            {
                try { await SendBackendCommandAsync(port, new { cmd = "quit" }, timeoutMs: 800); } catch { }
            });
        }
        try
        {
            if (slot.BackendProcess is { HasExited: false })
                slot.BackendProcess.Kill(entireProcessTree: true);
        }
        catch { }

        slot.BackendProcess = null;
        slot.BackendPort = 0;
        slot.BackendConnected = false;
        slot.ScriptRunning = false;
        slot.IsRunning = false;
        slot.SetState("idle", "Stopped");
        UpdateSquadCounters();
    }

    private async void FollowNow_Click(object? sender, RoutedEventArgs e)
    {
        string leader = GetFollowTarget();
        if (string.IsNullOrWhiteSpace(leader))
        {
            AppendGlobalLog("[Follow] No Follow target selected.");
            return;
        }

        foreach (RawTcpSlotItem slot in _slots.Where(s => s.BackendConnected && s.BackendPort > 0))
        {
            LogForSlot(slot, $"[Follow] /goto {leader}");
            await SendBackendCommandAsync(slot.BackendPort, new { cmd = "rawTcpGoto", player = leader });
            await Task.Delay(250);
        }
    }

    private async Task StartSlotAsync(RawTcpSlotItem slot, bool autoStartScript)
    {
        if (slot.IsRunning)
            return;

        string server = GetSelectedServerName();
        string? classToEquip = GetSelectedClassName();
        int port = AllocateFreePort();

        slot.RunCts = new CancellationTokenSource();
        CancellationToken ct = slot.RunCts.Token;
        slot.IsRunning = true;
        slot.BackendPort = port;
        slot.BackendConnected = false;
        slot.SetState("connecting", "Starting");
        UpdateSquadCounters();

        try
        {
            string exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? "MacSkua";
            ProcessStartInfo psi = new()
            {
                FileName = exePath,
                Arguments = $"--mac-tab --raw-tcp --tab-ctrl-port {port} --host-pid {Environment.ProcessId}",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory
            };

            Process? proc = Process.Start(psi);
            if (proc is null)
            {
                slot.SetState("error", "Spawn failed");
                slot.IsRunning = false;
                return;
            }
            slot.BackendProcess = proc;
            LogForSlot(slot, $"Starting SKADI Raw TCP engine (PID={proc.Id}, full Skua.Core, 0% GPU) on {server}...");

            // Wait for backend TCP command port to accept connections
            bool ready = false;
            DateTimeOffset readyDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
            while (!ct.IsCancellationRequested && !proc.HasExited && DateTimeOffset.UtcNow < readyDeadline)
            {
                string? statusResp = await SendBackendCommandAsync(port, new { cmd = "getStatus", lite = true }, timeoutMs: 1000);
                if (!string.IsNullOrWhiteSpace(statusResp))
                {
                    ready = true;
                    break;
                }
                await Task.Delay(200, ct);
            }

            if (!ready || ct.IsCancellationRequested)
            {
                LogForSlot(slot, "[Error] SKADI backend did not respond.");
                KillSlotBackend(slot);
                return;
            }

            if (_sameRoomEnabled && _sameRoomNumber > 0)
            {
                await SendBackendCommandAsync(port, new { cmd = "setSameRoom", enabled = true, roomNumber = _sameRoomNumber });
            }

            // Connect to AQW over Raw TCP
            slot.SetState("connecting", "Logging in");
            string? connResp = await SendBackendCommandAsync(port, new
            {
                cmd = "rawTcpConnect",
                username = slot.Username,
                password = slot.Password,
                server
            }, timeoutMs: 35_000);

            bool connOk = false;
            string connMsg = "No response";
            if (!string.IsNullOrWhiteSpace(connResp))
            {
                using JsonDocument doc = JsonDocument.Parse(connResp);
                connOk = doc.RootElement.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();
                connMsg = doc.RootElement.TryGetProperty("message", out var mEl) ? (mEl.GetString() ?? "") : "";
            }

            if (!connOk)
            {
                LogForSlot(slot, $"[Error] Login failed: {connMsg}");
                slot.SetState("error", "Login failed");
                KillSlotBackend(slot);
                return;
            }

            slot.BackendConnected = true;
            slot.SetState("online", "Online (RawTCP)");
            LogForSlot(slot, $"Connected on {server} (full Skua.Core engine ready).");

            if (!string.IsNullOrWhiteSpace(classToEquip))
                await SendBackendCommandAsync(port, new { cmd = "rawTcpEquipClass", className = classToEquip });

            if (autoStartScript && !string.IsNullOrWhiteSpace(_loadedBotPath) && File.Exists(_loadedBotPath))
                await LoadAndStartScriptOnSlotAsync(slot, _loadedBotPath);

            // Low-overhead status & log polling loop (1.5s interval)
            while (!ct.IsCancellationRequested && !proc.HasExited && slot.BackendPort == port)
            {
                await PollSlotStatusAndLogsAsync(slot, port);
                await Task.Delay(1500, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogForSlot(slot, $"[Error] {ex.Message}");
            slot.SetState("error", "Error");
        }
        finally
        {
            if (slot.IsRunning)
                KillSlotBackend(slot);
        }
    }

    private async Task LoadAndStartScriptOnSlotAsync(RawTcpSlotItem slot, string scriptPath)
    {
        if (slot.BackendPort <= 0 || !slot.BackendConnected)
            return;

        if (_sameRoomEnabled && _sameRoomNumber > 0)
            await SendBackendCommandAsync(slot.BackendPort, new { cmd = "setSameRoom", enabled = true, roomNumber = _sameRoomNumber });

        await SendBackendCommandAsync(slot.BackendPort, new { cmd = "loadScript", path = scriptPath }, timeoutMs: 10_000);
        await Task.Delay(250);
        await SendBackendCommandAsync(slot.BackendPort, new { cmd = "startScript" }, timeoutMs: 10_000);
        LogForSlot(slot, $"[Bot] Running real Skua script: {Path.GetFileName(scriptPath)}");
    }

    private async Task PollSlotStatusAndLogsAsync(RawTcpSlotItem slot, int port)
    {
        string? statusJson = await SendBackendCommandAsync(port, new { cmd = "getStatus" }, timeoutMs: 2000);
        if (!string.IsNullOrWhiteSpace(statusJson))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(statusJson);
                JsonElement r = doc.RootElement;
                string fullMap = r.TryGetProperty("fullMap", out var fm) ? (fm.GetString() ?? "") : "";
                string map = r.TryGetProperty("map", out var m) ? (m.GetString() ?? "") : "";
                int hp = r.TryGetProperty("hp", out var h) ? h.GetInt32() : 0;
                int maxHp = r.TryGetProperty("maxHp", out var mh) ? mh.GetInt32() : 0;
                bool running = r.TryGetProperty("scriptRunning", out var sr) && sr.GetBoolean();
                double gcMb = r.TryGetProperty("gcMb", out var gc) ? gc.GetDouble() : 0;

                Dispatcher.UIThread.Post(() =>
                {
                    slot.MapText = !string.IsNullOrWhiteSpace(fullMap) ? fullMap : (!string.IsNullOrWhiteSpace(map) ? map : "-");
                    slot.HpText = maxHp > 0 ? $"{hp}/{maxHp}" : "-";
                    slot.ScriptRunning = running;
                    slot.GcMb = gcMb;
                    slot.SetState("online", running ? "Running Bot" : "Online (TCP)");

                    double totalGc = _slots.Where(s => s.IsRunning).Sum(s => s.GcMb);
                    HostTelemetryText.Text = $"TCP · {totalGc:F0} MB";
                });
            }
            catch { }
        }

        string? logJson = await SendBackendCommandAsync(port, new { cmd = "rawTcpDrainLogs" }, timeoutMs: 2000);
        if (!string.IsNullOrWhiteSpace(logJson))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(logJson);
                if (doc.RootElement.TryGetProperty("lines", out var linesEl) && linesEl.ValueKind == JsonValueKind.Array)
                {
                    List<string> batch = new();
                    foreach (JsonElement item in linesEl.EnumerateArray())
                    {
                        string? line = item.GetString();
                        if (!string.IsNullOrWhiteSpace(line))
                            batch.Add(line);
                    }
                    if (batch.Count > 0)
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            foreach (string line in batch)
                                LogForSlot(slot, line);
                        });
                    }
                }
            }
            catch { }
        }
    }

    private async void LoadBot_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            IStorageFolder? startFolder = Directory.Exists(_scriptsDir)
                ? await StorageProvider.TryGetFolderFromPathAsync(_scriptsDir)
                : null;

            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select Skua Script (.cs)",
                AllowMultiple = false,
                SuggestedStartLocation = startFolder,
                FileTypeFilter =
                [
                    new FilePickerFileType("Skua C# Scripts") { Patterns = ["*.cs"] },
                    FilePickerFileTypes.All
                ]
            });

            if (files.Count == 0)
                return;

            string? path = files[0].TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return;

            ApplyLoadedBotPath(path, fromHost: false);
        }
        catch (Exception ex)
        {
            AppendGlobalLog($"[Bot] Load error: {ex.Message}");
        }
    }

    private void ApplyLoadedBotPath(string path, bool fromHost)
    {
        _loadedBotPath = path;
        LoadedBotText.Text = Path.GetFileName(path);
        ClearBotButton.IsVisible = true;
        string src = fromHost ? "Host Load All" : "SKADI";
        AppendGlobalLog($"[Bot:{src}] Loaded {Path.GetFileName(path)} (Real Skua C# engine)");
        foreach (RawTcpSlotItem slot in _slots.Where(s => s.BackendConnected && s.BackendPort > 0))
            _ = SendBackendCommandAsync(slot.BackendPort, new { cmd = "loadScript", path });
        UpdateSquadCounters();
    }

    private void ClearBot_Click(object? sender, RoutedEventArgs e)
    {
        _loadedBotPath = null;
        LoadedBotText.Text = "Follow & Assist";
        ClearBotButton.IsVisible = false;
        UpdateSquadCounters();
    }

    private void RosterListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _selectedSlot = RosterListBox.SelectedItem as RawTcpSlotItem;
        RefreshLogView();
    }

    private void ShowAllLogs_Click(object? sender, RoutedEventArgs e)
    {
        RosterListBox.SelectedItem = null;
        _selectedSlot = null;
        RefreshLogView();
    }

    private void ClearLog_Click(object? sender, RoutedEventArgs e)
    {
        if (_selectedSlot is not null)
            _selectedSlot.LogBuffer.Clear();
        else
            _allLogBuffer.Clear();
        RefreshLogView();
    }

    private void OpenLogs_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (OperatingSystem.IsMacOS())
                Process.Start("open", _logDir);
        }
        catch { }
    }

    private void LogForSlot(RawTcpSlotItem slot, string line)
    {
        string prefixed = $"[{slot.HeaderName}] {line}";
        slot.AppendLog(line);
        AppendGlobalLog(prefixed, refresh: false);

        if (_selectedSlot is null || _selectedSlot == slot)
            _logDirty = true;
    }

    private void AppendGlobalLog(string line, bool refresh = true)
    {
        if (_allLogBuffer.Length > 40_000)
            _allLogBuffer.Remove(0, 15_000);
        _allLogBuffer.AppendLine(line);
        try { _sessionLogWriter?.WriteLine($"{DateTime.Now:HH:mm:ss} {line}"); } catch { }
        if (refresh && _selectedSlot is null)
            _logDirty = true;
    }

    private void RefreshLogView()
    {
        LogHeaderText.Text = _selectedSlot is null
            ? "Log · All squad"
            : $"Log · {_selectedSlot.HeaderName}";

        string text = _selectedSlot is null
            ? _allLogBuffer.ToString()
            : _selectedSlot.LogBuffer.ToString();

        LogOutputBox.Text = text;
        LogOutputBox.CaretIndex = text.Length;
    }

    private void UpdateSquadCounters()
    {
        int running = _slots.Count(s => s.IsRunning);
        SquadCounterText.Text = $"{_slots.Count}/{MaxSquadSlots} · {running} live";
        AddSlotButton.IsEnabled = _slots.Count < MaxSquadSlots;
        string leader = GetFollowTarget();
        string modeDesc = !string.IsNullOrWhiteSpace(_loadedBotPath)
            ? $"Bot {Path.GetFileName(_loadedBotPath)}"
            : (string.IsNullOrWhiteSpace(leader) ? "Standby" : $"Follow {leader}");
        FooterSummaryText.Text = running > 0
            ? $"{running} active · {modeDesc} · {GetSelectedServerName()}"
            : $"Ready · {modeDesc}";
    }

    private static int AllocateFreePort()
    {
        using TcpListener l = new(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    private static async Task<string?> SendBackendCommandAsync(int port, object payload, int timeoutMs = 4000)
    {
        if (port <= 0)
            return null;
        try
        {
            using CancellationTokenSource cts = new(timeoutMs);
            using TcpClient client = new();
            await client.ConnectAsync(IPAddress.Loopback, port, cts.Token).ConfigureAwait(false);
            using NetworkStream stream = client.GetStream();
            using StreamWriter writer = new(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            using StreamReader reader = new(stream, Encoding.UTF8, leaveOpen: true);

            string json = JsonSerializer.Serialize(payload);
            await writer.WriteLineAsync(json.AsMemory(), cts.Token).ConfigureAwait(false);
            return await reader.ReadLineAsync(cts.Token).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }
}
