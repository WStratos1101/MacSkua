// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.DependencyInjection;
using MacSkua.PacketPoC.Protocol;
using Material.Icons;
using Skua.App.Avalonia.Models;
using Skua.App.Avalonia.Services;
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
/// SKADI Assistant v2.0.0: runs up to 7 full Skua.Core accounts over headless Raw TCP (--mac-tab --raw-tcp)
/// with 0% GPU, Single-Owner State Machine (Bot .cs vs Assistant), and inline Follow/Leech controls.
/// </summary>
public partial class RawTcpRunnerWindow : Window
{
    public const int MaxSquadSlots = 7;
    private const string NoneOption = "(None)";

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

    private const string KeepClassLabel = "(Keep current / Bot)";

    private static readonly string[] CommonClassNames =
    [
        "Arcana Invoker", "Chrono ShadowSlayer", "Chrono ShadowHunter",
        "ArchPaladin", "Lord of Order", "StoneCrusher", "Legion Revenant",
        "Verus DoomKnight", "Chaos Avenger", "Void Highlord", "ArchMage",
        "Dragon of Time", "Yami no Ronin", "ShadowWeaver of Time",
        "Chrono Prime", "Quantum Chronomancer", "King's Echo",
        "LightCaster", "Frostval Barbarian"
    ];

    private readonly Func<IReadOnlyList<string>>? _openLeadersProvider;
    private readonly Func<string, string?>? _leaderMapProvider;
    private readonly SkadiSettings _settings;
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
    private bool _seeMoreExpanded;
    private bool _logDirty;
    private bool _sameRoomEnabled;
    private int _sameRoomNumber;
    private bool _initializing = true;
    private DispatcherTimer? _logFlushTimer;

    public bool HasConfiguredSlots => _slots.Count > 0;
    public SkadiMode ActiveMode => _settings.Mode;
    public string? LoadedBotPath => _loadedBotPath;

    public RawTcpRunnerWindow() : this(null, null)
    {
    }

    public RawTcpRunnerWindow(
        Func<IReadOnlyList<string>>? openLeadersProvider,
        Func<string, string?>? leaderMapProvider)
    {
        _openLeadersProvider = openLeadersProvider;
        _leaderMapProvider = leaderMapProvider;
        _settings = SkadiSettings.Load();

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

        PopulateServers(
            FallbackServerNames.Select(n => new ServerChoice(n, n)).ToList(),
            string.IsNullOrWhiteSpace(_settings.Server) ? "Twilly" : _settings.Server);
        ParkModeCombo.ItemsSource = Enum.GetValues<SkadiParkMode>();
        ClassOverrideBox.ItemsSource = SkadiAuraSkillCatalog.GetAllClassNames();
        ClassOverrideBox.ItemFilter = SkadiAuraSkillCatalog.MatchesClassQuery;
        RefreshSkillChoicesForClass(_settings.DefaultClassOverride);
        HealThresholdSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                int pct = Math.Clamp((int)Math.Round(HealThresholdSlider.Value), 15, 95);
                HealThresholdText.Text = $"{pct}%";
                if (!_initializing && _settings.Maid.SmartHealThresholdPercent != pct)
                {
                    _settings.Maid.SmartHealThresholdPercent = pct;
                    _settings.Save();
                    _ = PushConfigToAllOnlineSlotsAsync();
                }
            }
        };
        LoadInlineSettingsFromModel();
        LoadSavedAccounts();
        RefreshLeaders();
        ApplyModeUi(_settings.Mode, pushToBackends: false);
        ApplyPresetUi(_settings.AssistPreset, pushToBackends: false);
        _initializing = false;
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
            _settings.Save();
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

    // ==================== MODE & PRESET SWITCHING ====================

    private void ModeBot_Click(object? sender, RoutedEventArgs e) => ApplyModeUi(SkadiMode.Bot, pushToBackends: true);
    private void ModeAssist_Click(object? sender, RoutedEventArgs e) => ApplyModeUi(SkadiMode.Assist, pushToBackends: true);

    private void ApplyModeUi(SkadiMode mode, bool pushToBackends)
    {
        _settings.Mode = mode;
        bool isBot = mode == SkadiMode.Bot;

        ModeBotButton.Classes.Set("active", isBot);
        ModeAssistButton.Classes.Set("active", !isBot);
        BotConfigPanel.IsVisible = isBot;
        AssistConfigPanel.IsVisible = !isBot;
        AssistInlineGroups.IsVisible = !isBot;

        if (!_initializing)
            _settings.Save();

        if (pushToBackends)
            _ = PushConfigToAllOnlineSlotsAsync();

        UpdateSquadCounters();
    }

    private void Preset_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is string tag &&
            Enum.TryParse<SkadiAssistPreset>(tag, ignoreCase: true, out var preset))
        {
            ApplyPresetUi(preset, pushToBackends: true);
        }
    }

    private void ApplyPresetUi(SkadiAssistPreset preset, bool pushToBackends)
    {
        _settings.AssistPreset = preset;
        PresetFollowButton.Classes.Set("active", preset == SkadiAssistPreset.Follow);
        PresetLeechButton.Classes.Set("active", preset == SkadiAssistPreset.Leech);

        if (!_initializing)
            _settings.Save();

        if (pushToBackends)
            _ = PushConfigToAllOnlineSlotsAsync();

        UpdateSquadCounters();
    }

    private void SeeMore_Click(object? sender, RoutedEventArgs e)
    {
        _seeMoreExpanded = !_seeMoreExpanded;
        InlineOptionsDrawer.IsVisible = _seeMoreExpanded;
        SeeMoreIcon.Kind = _seeMoreExpanded ? MaterialIconKind.ChevronUp : MaterialIconKind.ChevronDown;
        SeeMoreText.Text = _seeMoreExpanded ? "See less" : "See more";
    }

    private void LoadInlineSettingsFromModel()
    {
        ClassOverrideBox.Text = _settings.DefaultClassOverride ?? string.Empty;
        RefreshSkillChoicesForClass(_settings.DefaultClassOverride);
        CopyWalkCheck.IsChecked = _settings.Follow.CopyWalk;
        PassiveAttackCheck.IsChecked = _settings.Follow.PassiveAttack;
        AlwaysGotoCheck.IsChecked = _settings.Follow.AlwaysGoto;
        ParkModeCombo.SelectedItem = _settings.Follow.ParkMode;
        AutoReloginCheck.IsChecked = _settings.Follow.AutoRelogin;

        AntiCounterCheck.IsChecked = _settings.Maid.AntiCounter;
        SmartHealCheck.IsChecked = _settings.Maid.SmartHeal;
        int hp = Math.Clamp(_settings.Maid.SmartHealThresholdPercent, 15, 95);
        HealThresholdSlider.Value = hp;
        HealThresholdText.Text = $"{hp}%";
        LeaderChatCheck.IsChecked = _settings.Maid.LeaderChatCommands;
        AutoClassCboCheck.IsChecked = _settings.Maid.AutoClassFromCbo;

        QuestSyncCheck.IsChecked = _settings.LootQuest.QuestSync;
        AcceptACDropsCheck.IsChecked = _settings.LootQuest.AcceptACDrops;
        AcceptAllDropsCheck.IsChecked = _settings.LootQuest.AcceptAllDrops;
        WhitelistCheck.IsChecked = _settings.LootQuest.EnableDropWhitelist;
        WhitelistBox.Text = _settings.LootQuest.DropWhitelistCsv;
        BlacklistCheck.IsChecked = _settings.LootQuest.EnableDropBlacklist;
        BlacklistBox.Text = _settings.LootQuest.DropBlacklistCsv;
    }

    private void InlineSetting_Changed(object? sender, RoutedEventArgs e) => SaveAndPushInlineSettings();
    private void ParkModeCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e) => SaveAndPushInlineSettings();
    private void InlineText_LostFocus(object? sender, RoutedEventArgs e) => SaveAndPushInlineSettings();

    private void SaveAndPushInlineSettings()
    {
        if (_initializing)
            return;

        _settings.Follow.CopyWalk = CopyWalkCheck.IsChecked == true;
        _settings.Follow.PassiveAttack = PassiveAttackCheck.IsChecked == true;
        _settings.Follow.AlwaysGoto = AlwaysGotoCheck.IsChecked == true;
        if (ParkModeCombo.SelectedItem is SkadiParkMode park)
            _settings.Follow.ParkMode = park;
        _settings.Follow.AutoRelogin = AutoReloginCheck.IsChecked == true;

        _settings.Maid.AntiCounter = AntiCounterCheck.IsChecked == true;
        _settings.Maid.SmartHeal = SmartHealCheck.IsChecked == true;
        _settings.Maid.SmartHealThresholdPercent = Math.Clamp((int)Math.Round(HealThresholdSlider.Value), 15, 95);
        _settings.Maid.LeaderChatCommands = LeaderChatCheck.IsChecked == true;
        _settings.Maid.AutoClassFromCbo = AutoClassCboCheck.IsChecked == true;

        _settings.LootQuest.QuestSync = QuestSyncCheck.IsChecked == true;
        _settings.LootQuest.AcceptACDrops = AcceptACDropsCheck.IsChecked == true;
        _settings.LootQuest.AcceptAllDrops = AcceptAllDropsCheck.IsChecked == true;
        _settings.LootQuest.EnableDropWhitelist = WhitelistCheck.IsChecked == true;
        _settings.LootQuest.DropWhitelistCsv = (WhitelistBox.Text ?? string.Empty).Trim();
        _settings.LootQuest.EnableDropBlacklist = BlacklistCheck.IsChecked == true;
        _settings.LootQuest.DropBlacklistCsv = (BlacklistBox.Text ?? string.Empty).Trim();

        _settings.Save();
        _ = PushConfigToAllOnlineSlotsAsync();
    }

    private bool _refreshingSkillChoices;

    private void RefreshSkillChoicesForClass(string? className)
    {
        _refreshingSkillChoices = true;
        try
        {
            string[] choices = SkadiAuraSkillCatalog.GetSkillChoicesForClass(className);
            SkillPresetCombo.ItemsSource = choices;

            string current = string.IsNullOrWhiteSpace(_settings.DefaultSkillPreset)
                ? SkadiAuraSkillCatalog.PresetAuto
                : _settings.DefaultSkillPreset;

            string? match = choices.FirstOrDefault(c => c.Equals(current, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                SkillPresetCombo.SelectedItem = match;
            }
            else
            {
                SkillPresetCombo.SelectedItem = SkadiAuraSkillCatalog.PresetAuto;
                if (!_initializing && !string.Equals(_settings.DefaultSkillPreset, SkadiAuraSkillCatalog.PresetAuto, StringComparison.OrdinalIgnoreCase))
                {
                    _settings.DefaultSkillPreset = SkadiAuraSkillCatalog.PresetAuto;
                    _settings.Save();
                }
            }
        }
        finally
        {
            _refreshingSkillChoices = false;
        }
    }

    private void ClassOverrideBox_GotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (!_initializing)
            ClassOverrideBox.IsDropDownOpen = true;
    }

    private void ClassOverrideBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_initializing || e.AddedItems is not { Count: > 0 })
            return;
        ApplyGlobalClassOverride(e.AddedItems[0]?.ToString());
    }

    private void ClassOverrideBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_initializing)
        {
            ApplyGlobalClassOverride(ClassOverrideBox.Text);
            ClassOverrideBox.IsDropDownOpen = false;
            e.Handled = true;
        }
    }

    private void ClassOverrideBox_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (_initializing)
            return;
        ApplyGlobalClassOverride(ClassOverrideBox.Text);
    }

    private void ClearClass_Click(object? sender, RoutedEventArgs e)
    {
        ClassOverrideBox.Text = string.Empty;
        ApplyGlobalClassOverride(string.Empty);
    }

    private void ApplyGlobalClassOverride(string? raw)
    {
        string cleaned = (raw ?? string.Empty).Trim();
        if (cleaned.Equals(KeepClassLabel, StringComparison.OrdinalIgnoreCase))
            cleaned = string.Empty;
        else if (!string.IsNullOrWhiteSpace(cleaned))
            cleaned = SkadiAuraSkillCatalog.ResolveClassName(cleaned);

        if (!string.Equals(ClassOverrideBox.Text, cleaned, StringComparison.Ordinal))
            ClassOverrideBox.Text = cleaned;

        RefreshSkillChoicesForClass(cleaned);

        if (string.Equals(_settings.DefaultClassOverride, cleaned, StringComparison.OrdinalIgnoreCase))
            return;

        _settings.DefaultClassOverride = cleaned;
        _settings.Save();
        _ = ApplyGlobalClassOverrideToOnlineSlotsAsync(cleaned);
    }

    private async Task ApplyGlobalClassOverrideToOnlineSlotsAsync(string className)
    {
        string skillPreset = string.IsNullOrWhiteSpace(_settings.DefaultSkillPreset)
            ? SkadiAuraSkillCatalog.PresetAuto
            : _settings.DefaultSkillPreset;

        foreach (RawTcpSlotItem slot in _slots.Where(s => s.BackendConnected && s.BackendPort > 0).ToArray())
        {
            // Respect per-slot explicit override if user set one individually
            if (!string.IsNullOrWhiteSpace(slot.CustomClass))
                continue;
            await SendBackendCommandAsync(slot.BackendPort, new { cmd = "rawTcpEquipClass", className, skillPreset });
            await PushConfigToSlotAsync(slot);
        }
        AppendGlobalLog(string.IsNullOrWhiteSpace(className)
            ? "[Class] Override cleared (keep current / bot decides)."
            : $"[Class] Squad class override set to '{className}'.");
    }

    private void SkillPresetCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_initializing || _refreshingSkillChoices || e.AddedItems is not { Count: > 0 })
            return;
        ApplyGlobalSkillPreset(e.AddedItems[0]?.ToString());
    }

    private void ApplyGlobalSkillPreset(string? raw)
    {
        string cleaned = string.IsNullOrWhiteSpace(raw) ? SkadiAuraSkillCatalog.PresetAuto : raw.Trim();
        if (string.Equals(_settings.DefaultSkillPreset, cleaned, StringComparison.OrdinalIgnoreCase))
            return;

        _settings.DefaultSkillPreset = cleaned;
        _settings.Save();
        _ = PushConfigToAllOnlineSlotsAsync();
        AppendGlobalLog($"[Skill] Squad skill set -> '{cleaned}'.");
    }

    private void ToggleConfig_Click(object? sender, RoutedEventArgs e)
    {
        _configExpanded = !_configExpanded;
        ConfigDrawer.IsVisible = _configExpanded;
        ToggleConfigIcon.Kind = _configExpanded ? MaterialIconKind.ChevronUp : MaterialIconKind.ChevronDown;
    }

    private void ToggleManual_Click(object? sender, RoutedEventArgs e)
    {
        ManualAccountRow.IsVisible = !ManualAccountRow.IsVisible;
    }

    // ==================== LEADERS, SERVERS & ACCOUNTS ====================

    private void RefreshLeaders_Click(object? sender, RoutedEventArgs e) => RefreshLeaders();

    public void RefreshLeaders()
    {
        LoadSavedAccounts();
        string current = !string.IsNullOrWhiteSpace(GetFollowTarget())
            ? GetFollowTarget()
            : _settings.Leader;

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

        bool prevInit = _initializing;
        _initializing = true;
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
        _initializing = prevInit;
        UpdateSquadCounters();
    }

    private string GetFollowTarget()
    {
        string raw = (!string.IsNullOrWhiteSpace(FollowCombo?.Text) ? FollowCombo.Text : FollowCombo?.SelectedItem as string ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(raw) || raw.Equals(NoneOption, StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        return raw;
    }

    private void FollowCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e) => CommitLeaderChange();
    private void FollowCombo_LostFocus(object? sender, RoutedEventArgs e) => CommitLeaderChange();

    private void CommitLeaderChange()
    {
        if (_initializing)
            return;
        string leader = GetFollowTarget();
        if (!string.Equals(_settings.Leader, leader, StringComparison.OrdinalIgnoreCase))
        {
            _settings.Leader = leader;
            _settings.Save();
            _ = PushConfigToAllOnlineSlotsAsync();
            UpdateSquadCounters();
        }
    }

    private void ServerCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_initializing)
            return;
        _settings.Server = GetSelectedServerName();
        _settings.Save();
        UpdateSquadCounters();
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
        bool prevInit = _initializing;
        _initializing = true;
        ServerCombo.ItemsSource = choices;
        int idx = choices.FindIndex(c => string.Equals(c.Name, preferredName, StringComparison.OrdinalIgnoreCase));
        ServerCombo.SelectedIndex = idx >= 0 ? idx : 0;
        _initializing = prevInit;
    }

    private string GetSelectedServerName()
    {
        if (ServerCombo?.SelectedItem is ServerChoice choice)
            return choice.Name;
        return string.IsNullOrWhiteSpace(_settings.Server) ? "Twilly" : _settings.Server;
    }

    private HashSet<string> GetOnlineLauncherAccounts()
    {
        HashSet<string> online = new(StringComparer.OrdinalIgnoreCase);
        if (_openLeadersProvider is not null)
        {
            foreach (string name in _openLeadersProvider())
            {
                if (!string.IsNullOrWhiteSpace(name) &&
                    !name.Equals("Account", StringComparison.OrdinalIgnoreCase))
                {
                    online.Add(name.Trim());
                }
            }
        }
        return online;
    }

    private void LoadSavedAccounts()
    {
        try
        {
            ISettingsService? settings = Ioc.Default.GetService<ISettingsService>();
            Dictionary<string, AccountData>? accounts = settings?.Get<Dictionary<string, AccountData>>("ManagedAccounts");
            HashSet<string> onlineInLauncher = GetOnlineLauncherAccounts();

            string? prevUser = (AccountPickerCombo?.SelectedItem as AccountChoice)?.Username;
            List<AccountChoice> choices = new();
            if (accounts is not null)
            {
                foreach (KeyValuePair<string, AccountData> kv in accounts.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                {
                    // Hide accounts currently online in Launcher tabs so they cannot be double-logged by SKADI.
                    if (onlineInLauncher.Contains(kv.Key) ||
                        (!string.IsNullOrWhiteSpace(kv.Value.DisplayName) && onlineInLauncher.Contains(kv.Value.DisplayName.Trim())))
                    {
                        continue;
                    }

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
            else
            {
                AccountPickerCombo.SelectedIndex = -1;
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

        HashSet<string> onlineInLauncher = GetOnlineLauncherAccounts();
        if (onlineInLauncher.Contains(username) ||
            (!string.IsNullOrWhiteSpace(displayName) && onlineInLauncher.Contains(displayName)))
        {
            AppendGlobalLog($"[SKADI] '{username}' is currently online in Launcher — cannot add to SKADI.");
            return false;
        }

        SkadiSlotOverride ov = _settings.GetOrCreateSlotOverride(username);
        _slots.Add(new RawTcpSlotItem
        {
            Username = username,
            Password = password,
            DisplayName = displayName,
            SlotRole = ov.Role,
            CustomClass = ov.CustomClass
        });
        UpdateSquadCounters();
        return true;
    }

    private void RemoveSlot(RawTcpSlotItem slot)
    {
        KillSlotBackend(slot);
        if (_selectedSlot == slot)
            _selectedSlot = null;
        _slots.Remove(slot);
        RefreshLogView();
        UpdateSquadCounters();
    }

    // ==================== PER-SLOT ••• & RIGHT-CLICK CONTEXT MENU ====================

    private void SlotMenu_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control anchor && anchor.Tag is RawTcpSlotItem slot)
            ShowSlotContextMenu(anchor, slot);
    }

    private void SlotRow_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed &&
            sender is Control anchor && anchor.Tag is RawTcpSlotItem slot)
        {
            e.Handled = true;
            ShowSlotContextMenu(anchor, slot);
        }
    }

    private void ShowSlotContextMenu(Control anchor, RawTcpSlotItem slot)
    {
        MenuFlyout flyout = new();

        // 1. Role submenu
        MenuItem roleMenu = new() { Header = $"Role ({slot.SlotRole})" };
        foreach (SkadiSlotRole role in Enum.GetValues<SkadiSlotRole>())
        {
            SkadiSlotRole selectedRole = role;
            MenuItem roleItem = new()
            {
                Header = selectedRole == slot.SlotRole ? $"● {selectedRole}" : $"  {selectedRole}"
            };
            roleItem.Click += async (_, _) =>
            {
                slot.SlotRole = selectedRole;
                _settings.GetOrCreateSlotOverride(slot.Username).Role = selectedRole;
                _settings.Save();
                if (slot.BackendConnected)
                    await PushConfigToSlotAsync(slot);
                LogForSlot(slot, $"[SKADI] Role set to {selectedRole}.");
            };
            roleMenu.Items.Add(roleItem);
        }
        flyout.Items.Add(roleMenu);

        // 2. Equip Class submenu
        MenuItem classMenu = new()
        {
            Header = string.IsNullOrWhiteSpace(slot.CustomClass)
                ? "Equip Class"
                : $"Equip Class ({slot.CustomClass})"
        };
        MenuItem keepClassItem = new() { Header = "(Keep current / Bot)" };
        keepClassItem.Click += async (_, _) =>
        {
            slot.CustomClass = string.Empty;
            _settings.GetOrCreateSlotOverride(slot.Username).CustomClass = string.Empty;
            _settings.Save();
            if (slot.BackendConnected && slot.BackendPort > 0)
            {
                await SendBackendCommandAsync(slot.BackendPort, new { cmd = "rawTcpEquipClass", className = _settings.DefaultClassOverride ?? string.Empty });
                await PushConfigToSlotAsync(slot);
            }
        };
        classMenu.Items.Add(keepClassItem);
        classMenu.Items.Add(new Separator());
        foreach (string cls in CommonClassNames)
        {
            string className = cls;
            MenuItem clsItem = new() { Header = className };
            clsItem.Click += async (_, _) =>
            {
                slot.CustomClass = className;
                SkadiSlotOverride ov = _settings.GetOrCreateSlotOverride(slot.Username);
                ov.CustomClass = className;
                _settings.Save();
                if (slot.BackendConnected && slot.BackendPort > 0)
                {
                    string skillPreset = !string.IsNullOrWhiteSpace(ov.CustomSkillPreset) ? ov.CustomSkillPreset : _settings.DefaultSkillPreset;
                    await SendBackendCommandAsync(slot.BackendPort, new { cmd = "rawTcpEquipClass", className, skillPreset });
                    await PushConfigToSlotAsync(slot);
                    LogForSlot(slot, $"[Class] Override active -> equipping '{className}'...");
                }
            };
            classMenu.Items.Add(clsItem);
        }
        flyout.Items.Add(classMenu);

        // 2b. Skill Set submenu (per-slot override, scoped strictly to this slot's class)
        string curSlotSkill = _settings.GetOrCreateSlotOverride(slot.Username).CustomSkillPreset;
        string effectiveSlotClass = !string.IsNullOrWhiteSpace(slot.CustomClass)
            ? slot.CustomClass
            : (!string.IsNullOrWhiteSpace(_settings.DefaultClassOverride) ? _settings.DefaultClassOverride : string.Empty);
        MenuItem skillMenu = new()
        {
            Header = string.IsNullOrWhiteSpace(curSlotSkill)
                ? "Skill Set (Auto)"
                : $"Skill Set ({curSlotSkill})"
        };
        foreach (string presetName in SkadiAuraSkillCatalog.GetSkillChoicesForClass(effectiveSlotClass))
        {
            string capturedPreset = presetName;
            MenuItem spItem = new() { Header = capturedPreset };
            spItem.Click += async (_, _) =>
            {
                string stored = capturedPreset.Equals(SkadiAuraSkillCatalog.PresetAuto, StringComparison.OrdinalIgnoreCase)
                    ? string.Empty
                    : capturedPreset;
                _settings.GetOrCreateSlotOverride(slot.Username).CustomSkillPreset = stored;
                _settings.Save();
                if (slot.BackendConnected)
                    await PushConfigToSlotAsync(slot);
                LogForSlot(slot, $"[Skill] Slot skill set -> '{capturedPreset}'.");
            };
            skillMenu.Items.Add(spItem);
        }
        flyout.Items.Add(skillMenu);

        // 3. Goto Leader
        MenuItem gotoItem = new() { Header = "Goto Leader now", IsEnabled = slot.BackendConnected };
        gotoItem.Click += async (_, _) =>
        {
            string leader = GetFollowTarget();
            if (string.IsNullOrWhiteSpace(leader))
            {
                AppendGlobalLog("[Follow] Select a Leader in Assist mode first.");
                return;
            }
            LogForSlot(slot, $"[Follow] /goto {leader}");
            await SendBackendCommandAsync(slot.BackendPort, new { cmd = "rawTcpGoto", player = leader });
        };
        flyout.Items.Add(gotoItem);

        // 4. View slot log
        MenuItem logItem = new() { Header = "View slot log" };
        logItem.Click += (_, _) =>
        {
            RosterListBox.SelectedItem = slot;
            _selectedSlot = slot;
            RefreshLogView();
        };
        flyout.Items.Add(logItem);

        flyout.Items.Add(new Separator());

        // 5. Remove
        MenuItem removeItem = new() { Header = "Remove from squad" };
        removeItem.Click += (_, _) => RemoveSlot(slot);
        flyout.Items.Add(removeItem);

        flyout.ShowAt(anchor, showAtPointer: true);
    }

    private void ToggleSlotRun_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not RawTcpSlotItem slot)
            return;

        if (slot.IsRunning)
            KillSlotBackend(slot);
        else
            _ = StartSlotAsync(slot, autoStartScript: _settings.Mode == SkadiMode.Bot && !string.IsNullOrWhiteSpace(_loadedBotPath));
    }

    // ==================== HOST ORCHESTRATION (Load All / Start All / Stop All / Same Room) ====================

    public void LoadBotScriptFromHost(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        Dispatcher.UIThread.Post(() =>
        {
            ApplyModeUi(SkadiMode.Bot, pushToBackends: true);
            ApplyLoadedBotPath(path, fromHost: true);
        });
    }

    public void SetSameRoomFromHost(bool enabled, int roomNumber)
    {
        _sameRoomEnabled = enabled;
        _sameRoomNumber = roomNumber;
        foreach (RawTcpSlotItem slot in _slots.Where(s => s.BackendPort > 0))
            _ = SendBackendCommandAsync(slot.BackendPort, new { cmd = "setSameRoom", enabled, roomNumber });
    }

    public async Task StartAllFromHostAsync(bool calledFromLauncherHost = false)
    {
        if (_slots.Count == 0)
            return;

        // If running pure SKADI (no Launcher tab coordinating) in Bot (.cs) mode, ensure script options (.cfg) exist once.
        if (!calledFromLauncherHost && _settings.Mode == SkadiMode.Bot &&
            !string.IsNullOrWhiteSpace(_loadedBotPath) && File.Exists(_loadedBotPath))
        {
            await EnsureSharedScriptOptionsAsync(_loadedBotPath, forceDialog: false);
        }

        _configExpanded = false;
        ConfigDrawer.IsVisible = false;
        ToggleConfigIcon.Kind = MaterialIconKind.ChevronDown;

        bool shouldAutoStartBot = _settings.Mode == SkadiMode.Bot && !string.IsNullOrWhiteSpace(_loadedBotPath);
        List<RawTcpSlotItem> list = _slots.ToList();
        for (int i = 0; i < list.Count; i++)
        {
            RawTcpSlotItem slot = list[i];
            if (!slot.IsRunning)
            {
                _ = StartSlotAsync(slot, autoStartScript: shouldAutoStartBot);
                if (i < list.Count - 1)
                    await Task.Delay(700);
            }
            else if (slot.BackendConnected)
            {
                if (shouldAutoStartBot && !string.IsNullOrWhiteSpace(_loadedBotPath))
                {
                    await SendBackendCommandAsync(slot.BackendPort, new { cmd = "skadiSetMode", mode = "Bot" });
                    _ = LoadAndStartScriptOnSlotAsync(slot, _loadedBotPath);
                }
                else
                {
                    await PushConfigToSlotAsync(slot);
                }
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
                    if (_settings.Mode == SkadiMode.Assist)
                        _ = SendBackendCommandAsync(slot.BackendPort, new { cmd = "skadiPauseAssist" });
                    LogForSlot(slot, "[SKADI] Stopped (TCP stays online).");
                }
            }
        });
    }

    private async void PrimaryRun_Click(object? sender, RoutedEventArgs e)
    {
        if (_slots.Any(s => s.IsRunning))
        {
            ShutdownAllBackends();
            return;
        }

        if (_slots.Count == 0)
        {
            if (AccountPickerCombo.SelectedItem is AccountChoice choice)
                TryAddSlot(choice.Username, choice.Password, choice.Username);
            else
                return;
        }

        await StartAllFromHostAsync(calledFromLauncherHost: false);
    }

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
                try { await SendBackendCommandAsync(port, new { cmd = "shutdown" }, timeoutMs: 800); } catch { }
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
        slot.AssistActive = false;
        slot.IsRunning = false;
        slot.SetState("idle", "Stopped");
        UpdateSquadCounters();
    }

    // ==================== BACKEND LIFECYCLE & IPC ====================

    private SkadiAssistConfigPayload BuildSlotPayload(RawTcpSlotItem slot)
    {
        SkadiSlotOverride ov = _settings.GetOrCreateSlotOverride(slot.Username);
        string effectiveClass = !string.IsNullOrWhiteSpace(slot.CustomClass)
            ? slot.CustomClass
            : (!string.IsNullOrWhiteSpace(ov.CustomClass) ? ov.CustomClass : _settings.DefaultClassOverride);
        string effectiveSkill = !string.IsNullOrWhiteSpace(ov.CustomSkillPreset)
            ? ov.CustomSkillPreset
            : _settings.DefaultSkillPreset;
        return new SkadiAssistConfigPayload
        {
            Mode = _settings.Mode,
            Server = GetSelectedServerName(),
            Leader = GetFollowTarget(),
            Preset = _settings.AssistPreset,
            SlotRole = slot.SlotRole,
            CustomClass = effectiveClass,
            CustomSkillPreset = effectiveSkill,
            Follow = _settings.Follow,
            Maid = _settings.Maid,
            LootQuest = _settings.LootQuest
        };
    }

    private async Task PushConfigToSlotAsync(RawTcpSlotItem slot)
    {
        if (slot.BackendPort <= 0 || !slot.BackendConnected)
            return;

        SkadiAssistConfigPayload payload = BuildSlotPayload(slot);
        await SendBackendCommandAsync(slot.BackendPort, new { cmd = "skadiUpdateAssistConfig", config = payload });
    }

    private async Task PushConfigToAllOnlineSlotsAsync()
    {
        foreach (RawTcpSlotItem slot in _slots.Where(s => s.BackendConnected && s.BackendPort > 0).ToArray())
            await PushConfigToSlotAsync(slot);
    }

    public void ForwardLeaderQuestEvents(string leaderUsername, IReadOnlyList<(string Action, int QuestId)> events)
    {
        if (events is null || events.Count == 0 || string.IsNullOrWhiteSpace(leaderUsername))
            return;
        if (_settings.Mode != SkadiMode.Assist || !_settings.LootQuest.QuestSync)
            return;

        string configuredLeader = (_settings.Leader ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(configuredLeader) ||
            !string.Equals(configuredLeader, leaderUsername.Trim(), StringComparison.OrdinalIgnoreCase))
            return;

        RawTcpSlotItem[] onlineSlots = _slots
            .Where(s => s.BackendConnected && s.BackendPort > 0 &&
                        !string.Equals(s.Username, leaderUsername.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (onlineSlots.Length == 0)
            return;

        foreach (var (action, questId) in events)
        {
            foreach (RawTcpSlotItem slot in onlineSlots)
            {
                int port = slot.BackendPort;
                _ = SendBackendCommandAsync(port, new { cmd = "skadiSyncQuest", action, questId }, timeoutMs: 4000);
            }
        }
    }

    private async Task StartSlotAsync(RawTcpSlotItem slot, bool autoStartScript)
    {
        if (slot.IsRunning)
            return;

        HashSet<string> onlineInLauncher = GetOnlineLauncherAccounts();
        if (onlineInLauncher.Contains(slot.Username) ||
            (!string.IsNullOrWhiteSpace(slot.DisplayName) && onlineInLauncher.Contains(slot.DisplayName)))
        {
            LogForSlot(slot, "[SKADI] Blocked: account is currently online in Launcher.");
            slot.SetState("error", "In Launcher");
            return;
        }

        string server = GetSelectedServerName();
        string? classToEquip = !string.IsNullOrWhiteSpace(slot.CustomClass) ? slot.CustomClass : null;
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
                await SendBackendCommandAsync(port, new { cmd = "setSameRoom", enabled = true, roomNumber = _sameRoomNumber });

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

            // Sync Single-Owner mode & config to backend
            await PushConfigToSlotAsync(slot);

            if (autoStartScript && _settings.Mode == SkadiMode.Bot &&
                !string.IsNullOrWhiteSpace(_loadedBotPath) && File.Exists(_loadedBotPath))
            {
                await LoadAndStartScriptOnSlotAsync(slot, _loadedBotPath);
            }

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

    private static bool IsBackendCommandOk(string? respJson, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(respJson))
        {
            error = "no response from backend";
            return false;
        }
        try
        {
            using JsonDocument doc = JsonDocument.Parse(respJson);
            JsonElement root = doc.RootElement;
            if (root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True)
                return true;
            if (root.TryGetProperty("error", out var errEl))
                error = errEl.GetString();
            error ??= "command rejected";
            return false;
        }
        catch
        {
            error = "invalid backend response";
            return false;
        }
    }

    private async Task LoadAndStartScriptOnSlotAsync(RawTcpSlotItem slot, string scriptPath)
    {
        if (slot.BackendPort <= 0 || !slot.BackendConnected)
            return;

        if (_sameRoomEnabled && _sameRoomNumber > 0)
            await SendBackendCommandAsync(slot.BackendPort, new { cmd = "setSameRoom", enabled = true, roomNumber = _sameRoomNumber });

        string? loadResp = await SendBackendCommandAsync(slot.BackendPort, new { cmd = "loadScript", path = scriptPath }, timeoutMs: 10_000);
        if (!IsBackendCommandOk(loadResp, out string? loadErr))
        {
            LogForSlot(slot, $"[Bot] Failed to load {Path.GetFileName(scriptPath)}: {loadErr}");
            return;
        }

        await Task.Delay(250);
        string? startResp = await SendBackendCommandAsync(slot.BackendPort, new { cmd = "startScript", silentConfig = true }, timeoutMs: 10_000);
        if (!IsBackendCommandOk(startResp, out string? startErr))
        {
            LogForSlot(slot, $"[Bot] Failed to start {Path.GetFileName(scriptPath)}: {startErr}");
            return;
        }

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
                bool assistRunning = r.TryGetProperty("assistRunning", out var ar) && ar.GetBoolean();
                string cls = r.TryGetProperty("className", out var cl) ? (cl.GetString() ?? "") : "";
                double gcMb = r.TryGetProperty("gcMb", out var gc) ? gc.GetDouble() : 0;

                Dispatcher.UIThread.Post(() =>
                {
                    slot.MapText = !string.IsNullOrWhiteSpace(fullMap) ? fullMap : (!string.IsNullOrWhiteSpace(map) ? map : "-");
                    slot.HpText = maxHp > 0 ? $"{hp}/{maxHp}" : "-";
                    slot.ScriptRunning = running;
                    slot.AssistActive = assistRunning;
                    if (!string.IsNullOrWhiteSpace(cls))
                        slot.ActiveClassName = cls;
                    slot.GcMb = gcMb;
                    if (running)
                        slot.SetState("online", "Running Bot");
                    else if (assistRunning)
                        slot.SetState("assist", "Assist");
                    else
                        slot.SetState("online", "Online (TCP)");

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

    // ==================== BOT LOADER & SHARED SCRIPT OPTIONS ====================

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
        ScriptOptionsButton.IsEnabled = true;
        string src = fromHost ? "Host Load All" : "SKADI";
        AppendGlobalLog($"[Bot:{src}] Loaded {Path.GetFileName(path)} (Real Skua C# engine)");
        foreach (RawTcpSlotItem slot in _slots.Where(s => s.BackendConnected && s.BackendPort > 0))
            _ = SendBackendCommandAsync(slot.BackendPort, new { cmd = "loadScript", path });
        UpdateSquadCounters();
    }

    private void ClearBot_Click(object? sender, RoutedEventArgs e)
    {
        _loadedBotPath = null;
        LoadedBotText.Text = "No script loaded";
        ClearBotButton.IsVisible = false;
        ScriptOptionsButton.IsEnabled = false;
        UpdateSquadCounters();
    }

    private async void ScriptOptions_Click(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_loadedBotPath) || !File.Exists(_loadedBotPath))
            return;

        await EnsureSharedScriptOptionsAsync(_loadedBotPath, forceDialog: true);
    }

    private async Task EnsureSharedScriptOptionsAsync(string scriptPath, bool forceDialog)
    {
        try
        {
            IScriptManager? scriptManager = Ioc.Default.GetService<IScriptManager>();
            if (scriptManager is null)
                return;

            object? compiled = await Task.Run(() => scriptManager.Compile(File.ReadAllText(scriptPath)));
            if (compiled is null)
                return;

            scriptManager.LoadScriptConfig(compiled);
            var cfg = scriptManager.Config;
            bool hasOptions = cfg is not null && (cfg.Options.Count > 0 || cfg.MultipleOptions.Count > 0);
            if (!hasOptions)
            {
                if (forceDialog)
                    AppendGlobalLog($"[Options] {Path.GetFileName(scriptPath)} has no configurable options.");
                return;
            }

            if (forceDialog || !File.Exists(cfg!.OptionsFile))
            {
                AppendGlobalLog($"[Options] Opening shared options for {Path.GetFileName(scriptPath)}...");
                await Task.Run(() => cfg!.Configure());
                AppendGlobalLog($"[Options] Saved shared config -> {Path.GetFileName(cfg!.OptionsFile)}");
            }
        }
        catch (Exception ex)
        {
            AppendGlobalLog($"[Options] Error configuring script: {ex.Message}");
        }
    }

    // ==================== LOGGING & COUNTERS ====================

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
        SquadCounterText.Text = $"{_slots.Count}/{MaxSquadSlots}";
        AddSlotButton.IsEnabled = _slots.Count < MaxSquadSlots;

        bool anyRunning = running > 0;
        PrimaryRunText.Text = anyRunning ? "Stop All" : "Start All";
        PrimaryRunButton.Classes.Set("dock-primary", !anyRunning);
        PrimaryRunButton.Classes.Set("dock-danger", anyRunning);

        string leader = GetFollowTarget();
        string modeDesc = _settings.Mode == SkadiMode.Bot
            ? (!string.IsNullOrWhiteSpace(_loadedBotPath) ? $"Bot · {Path.GetFileName(_loadedBotPath)}" : "Bot (.cs)")
            : (string.IsNullOrWhiteSpace(leader)
                ? $"Assistant ({_settings.AssistPreset})"
                : $"Assistant ({_settings.AssistPreset}) → {leader}");

        FooterSummaryText.Text = anyRunning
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
