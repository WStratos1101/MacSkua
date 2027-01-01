using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Skua.App.Avalonia.ViewModels.Options;
using Skua.App.Avalonia.Services;
using Skua.Core.Interfaces;
using Skua.Core.Interfaces.Services;
using Skua.Core.Scripts;
using Skua.Core.Utils;
using Skua.Shared.Avalonia.ViewModels.Options;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace Skua.App.Avalonia.AppStartup;

internal class Options
{
    private readonly record struct PlayerSettingsSnapshot(
        string Performance,
        int PerformanceIdx,
        bool Interpolation,
        bool Uncapped,
        string FpsLimit,
        int FpsLimitIdx,
        string MemoryLimit,
        int MemoryLimitIdx,
        bool ShowFps);

    private static readonly object PlayerSyncGate = new();
    private static readonly Dictionary<string, string> LastAppliedPlayerSettings = new(StringComparer.Ordinal);
    private static FileSystemWatcher? _playerSettingsWatcher;
    private static DispatcherTimer? _playerSyncTimer;
    private static bool _isSyncingFromDisk;

    private static WeakReference<CBOChoiceOptionItemViewModel>? _perfChoiceRef;
    private static WeakReference<CommandOptionItemViewModel<bool>>? _interpOptionRef;
    private static WeakReference<CBOChoiceOptionItemViewModel>? _pacingChoiceRef;
    private static WeakReference<CBOChoiceOptionItemViewModel>? _fpsLimitChoiceRef;
    private static WeakReference<CBOChoiceOptionItemViewModel>? _memLimitChoiceRef;
    private static WeakReference<CommandOptionItemViewModel<bool>>? _showFpsOptionRef;

    private static string GetPlayerConfigDir() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacSkuaPlayer");

    private static string ReadTextTrimmed(string dir, string fileName)
    {
        try
        {
            string path = Path.Combine(dir, fileName);
            return File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static PlayerSettingsSnapshot ReadPlayerSettingsSnapshot(string dir)
    {
        string perfRaw = ReadTextTrimmed(dir, "mugetsu-performance.txt").ToLowerInvariant();
        (string perf, int perfIdx) = perfRaw switch
        {
            "balanced" => ("balanced", 1),
            "fast" => ("fast", 2),
            _ => ("off", 0)
        };

        string interpRaw = ReadTextTrimmed(dir, "mugetsu-interpolation.txt").ToLowerInvariant();
        bool interpolation = interpRaw is "on" or "1" or "true";

        string uncappedRaw = ReadTextTrimmed(dir, "mugetsu-uncapped.txt").ToLowerInvariant();
        bool uncapped = uncappedRaw is "on" or "1" or "true";

        string fpsRaw = ReadTextTrimmed(dir, "mugetsu-fps-limit.txt").ToLowerInvariant();
        (string fpsLimit, int fpsLimitIdx) = fpsRaw switch
        {
            "screen" => ("screen", 1),
            "60" => ("60", 2),
            "120" => ("120", 3),
            "144" => ("144", 4),
            "165" => ("165", 5),
            "240" => ("240", 6),
            "360" => ("360", 7),
            _ => ("off", 0)
        };

        string memRaw = ReadTextTrimmed(dir, "mugetsu-memory-limit.txt");
        (string memLimit, int memLimitIdx) = memRaw switch
        {
            "384" => ("384", 1),
            "512" => ("512", 2),
            "768" => ("768", 3),
            "1024" => ("1024", 4),
            "2048" => ("2048", 5),
            "3072" => ("3072", 6),
            "4096" => ("4096", 7),
            _ when int.TryParse(memRaw, out int customMb) && customMb > 0 => (customMb.ToString(System.Globalization.CultureInfo.InvariantCulture), 0),
            _ => ("0", 0)
        };

        string showFpsRaw = ReadTextTrimmed(dir, "mugetsu-show-fps.txt").ToLowerInvariant();
        bool showFps = showFpsRaw is "on" or "1" or "true";

        return new PlayerSettingsSnapshot(perf, perfIdx, interpolation, uncapped, fpsLimit, fpsLimitIdx, memLimit, memLimitIdx, showFps);
    }

    private static bool WritePlayerFile(string dir, string fileName, string? content)
    {
        string? tmpPath = null;
        try
        {
            string path = Path.Combine(dir, fileName);
            if (string.IsNullOrEmpty(content))
            {
                if (File.Exists(path))
                    File.Delete(path);
                return true;
            }
            Directory.CreateDirectory(dir);
            tmpPath = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tmpPath, content);
            File.Move(tmpPath, path, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (tmpPath != null)
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            }
        }
    }

    private static void SendPlayerSetting(string name, string value)
    {
        if (Ioc.Default.GetService<IFlashUtil>() is Flash.FlashUtil player)
            player.SendMugetsuSetting(name, value);
    }

    internal static void StartPlayerSettingsSync()
    {
        List<(string Name, string Value)>? initialSettings = null;
        lock (PlayerSyncGate)
        {
            if (_playerSettingsWatcher != null)
                return;

            string dir = GetPlayerConfigDir();
            try
            {
                PlayerSettingsSnapshot initial = ReadPlayerSettingsSnapshot(dir);
                initialSettings = RecordAppliedSettingsLocked(initial);
            }
            catch { }

            if (Dispatcher.UIThread.CheckAccess())
                EnsureSyncTimer();
            else
                Dispatcher.UIThread.Post(EnsureSyncTimer);

            try
            {
                Directory.CreateDirectory(dir);
                FileSystemWatcher watcher = new(dir, "mugetsu-*.txt")
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.CreationTime | NotifyFilters.Size
                };
                void OnChanged(object? _, FileSystemEventArgs e) => ScheduleDiskSync();
                void OnRenamed(object? _, RenamedEventArgs e) => ScheduleDiskSync();
                watcher.Changed += OnChanged;
                watcher.Created += OnChanged;
                watcher.Deleted += OnChanged;
                watcher.Renamed += OnRenamed;
                watcher.EnableRaisingEvents = true;
                _playerSettingsWatcher = watcher;
            }
            catch { }
        }

        if (initialSettings != null)
        {
            foreach ((string name, string value) in initialSettings)
                SendPlayerSetting(name, value);
        }
    }

    private static void EnsureSyncTimer()
    {
        if (_playerSyncTimer != null)
            return;
        _playerSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _playerSyncTimer.Tick += (_, _) =>
        {
            _playerSyncTimer.Stop();
            SyncPlayerSettingsFromDisk(sendLive: true);
        };
    }

    private static void ScheduleDiskSync()
    {
        Dispatcher.UIThread.Post(() =>
        {
            EnsureSyncTimer();
            _playerSyncTimer!.Stop();
            _playerSyncTimer.Start();
        });
    }

    private static List<(string Name, string Value)> RecordAppliedSettingsLocked(PlayerSettingsSnapshot snapshot)
    {
        (string Name, string Value)[] desired =
        [
            ("performance", snapshot.Performance),
            ("interpolation", snapshot.Interpolation ? "true" : "false"),
            ("uncapped", snapshot.Uncapped ? "true" : "false"),
            ("fps_limit", snapshot.FpsLimit),
            ("memory_limit", snapshot.MemoryLimit),
            ("show_fps", snapshot.ShowFps ? "true" : "false")
        ];
        List<(string Name, string Value)> changed = new();
        foreach ((string name, string val) in desired)
        {
            if (!LastAppliedPlayerSettings.TryGetValue(name, out string? existing) || existing != val)
            {
                LastAppliedPlayerSettings[name] = val;
                changed.Add((name, val));
            }
        }
        return changed;
    }

    private static void SyncPlayerSettingsFromDisk(bool sendLive)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => SyncPlayerSettingsFromDisk(sendLive));
            return;
        }

        PlayerSettingsSnapshot snapshot;
        try
        {
            snapshot = ReadPlayerSettingsSnapshot(GetPlayerConfigDir());
        }
        catch
        {
            return;
        }

        _isSyncingFromDisk = true;
        try
        {
            if (_perfChoiceRef?.TryGetTarget(out CBOChoiceOptionItemViewModel? perfChoice) == true
                && !Equals(perfChoice.Value, snapshot.PerformanceIdx))
                perfChoice.Value = snapshot.PerformanceIdx;

            if (_interpOptionRef?.TryGetTarget(out CommandOptionItemViewModel<bool>? interpOption) == true
                && !Equals(interpOption.Value, snapshot.Interpolation))
                interpOption.Value = snapshot.Interpolation;

            if (_pacingChoiceRef?.TryGetTarget(out CBOChoiceOptionItemViewModel? pacingChoice) == true
                && !Equals(pacingChoice.Value, snapshot.Uncapped ? 1 : 0))
                pacingChoice.Value = snapshot.Uncapped ? 1 : 0;

            if (_fpsLimitChoiceRef?.TryGetTarget(out CBOChoiceOptionItemViewModel? fpsLimitChoice) == true
                && !Equals(fpsLimitChoice.Value, snapshot.FpsLimitIdx))
                fpsLimitChoice.Value = snapshot.FpsLimitIdx;

            if (_memLimitChoiceRef?.TryGetTarget(out CBOChoiceOptionItemViewModel? memLimitChoice) == true
                && !Equals(memLimitChoice.Value, snapshot.MemoryLimitIdx))
                memLimitChoice.Value = snapshot.MemoryLimitIdx;

            if (_showFpsOptionRef?.TryGetTarget(out CommandOptionItemViewModel<bool>? showFpsOption) == true
                && !Equals(showFpsOption.Value, snapshot.ShowFps))
                showFpsOption.Value = snapshot.ShowFps;
        }
        finally
        {
            _isSyncingFromDisk = false;
        }

        List<(string Name, string Value)> changed;
        lock (PlayerSyncGate)
        {
            changed = RecordAppliedSettingsLocked(snapshot);
        }

        if (sendLive)
        {
            foreach ((string name, string value) in changed)
                SendPlayerSetting(name, value);
        }
    }

    private static readonly Dictionary<string, string> GameOptionDescriptions = new(StringComparer.OrdinalIgnoreCase)
    {
        { "EnableScriptWatchdog", "Monitors scripts for silent deadlocks or death freezes and triggers automatic recovery." },
        { "ScriptWatchdogTimeout", "Seconds of zero forward progress before the watchdog triggers recovery (default: 300s / 5m). Kills, drops, shop and bank actions, map or cell moves and your own hits on monsters count as progress." },
        { "WatchdogAutoRestart", "Automatically restarts the script if the character remains stuck after soft rescue and map reload." },
        { "WatchdogDiscordAlerts", "Sends an alert to your configured Discord webhook when a script stays frozen through every rescue (Tier 3), whether or not it gets auto-restarted." },
        { "LagKiller", "Hides game animations and stops rendering to minimize CPU and GPU usage." },
        { "HidePlayers", "Hides other players in the room to reduce lag and improve FPS." },
        { "OptimizePlayers", "Optimizes player avatar rendering." },
        { "DisableFX", "Disables visual skill effects, particles, and spell animations." },
        { "DisableCollisions", "Allows your character to walk through walls and map barriers." },
        { "ShowFPS", "Displays the current frames per second on screen." },
        { "SetFPS", "Sets the maximum target frame rate for the game." },
        { "AggroMonsters", "Causes all monsters in the current room to attack you simultaneously." },
        { "AggroAllMonsters", "Provokes all monsters across the entire map at the same time." },
        { "AttackWithoutTarget", "Uses combat skills even without an active monster targeted." },
        { "InfiniteRange", "Allows attacking monsters from anywhere in the current cell." },
        { "Magnetise", "Pulls item drops directly to the player." },
        { "SafeTimings", "Enforces a safety buffer on game actions to prevent disconnects." },
        { "AcceptACDrops", "Automatically accepts any AdventureCoin (AC) item that drops." },
        { "AutoBankACDrops", "Automatically picks up AC drops and sends them to Bank once out of combat." },
        { "IgnoreScriptRejectElse", "Prevents scripts from rejecting non-whitelisted drops via Drops.RejectElse." },
        { "AcceptAllDrops", "Automatically picks up every dropped item." },
        { "RejectAllDrops", "Automatically declines all non-AC item drops." },
        { "AutoRelogin", "Automatically logs back in and resumes if disconnected from the server." },
        { "AutoReloginAny", "Relogs into any available server instead of only the last server." },
        { "ReloginFallback", "Falls back to direct socket connection if the login UI hangs." },
        { "RetryRelogin", "Retries logging in multiple times if the first attempt fails." },
        { "SafeRelogin", "Adds a 1-minute 15-second ghost session delay before relogging." },
        { "ReloginTries", "Maximum number of login attempts before giving up." },
        { "LoginTimeout", "Maximum seconds to wait for authentication and world loading." },
        { "SkipCutscenes", "Automatically skips in-game story cutscenes and dialogs." },
        { "AbyssalMode", "Abyssal Mode: skips GPU rendering completely in MacSkuaPlayer and reclaims RAM while scripts keep running." },
        { "HeadlessMode", "Abyssal Mode: skips GPU rendering completely in MacSkuaPlayer and reclaims RAM while scripts keep running." },
        { "ReloginServer", "The preferred server to reconnect to during auto-relogin." },
        { "CustomName", "Visual-only spoofed character name (auto-reapplies on map change; safe for bots/SKADI/shops)." },
        { "CustomGuild", "Visual-only spoofed guild tag (auto-reapplies on map change)." }
    };

    private static string GetGameOptionDescription(string binding) =>
        GameOptionDescriptions.TryGetValue(binding, out string? desc) ? desc : string.Empty;

    internal static GameOptionsViewModel CreateGameOptions(IServiceProvider s)
    {
        IScriptOption scriptOpt = s.GetService<IScriptOption>()!;

        List<DisplayOptionItemViewModelBase> options = new()
        {
            new CommandOptionItemViewModel<bool>("Upgrade Name Colour", "Display your character name in upgrade/member blue colour (persists across maps)", "1", CreateBoolCommand(b => scriptOpt.NameColor = b ? 0x8CD5FF : 0xFFFFFF)),
            new CommandOptionItemViewModel<bool>("Staff Name Colour", "Display your character name in staff/moderator gold colour (persists across maps)", "1", CreateBoolCommand(b => scriptOpt.NameColor = b ? 0xFECB38 : 0xFFFFFF)),
            new CommandOptionItemViewModel<string>("Custom Name Colour (Hex)", "Set any custom hex colour for your name (e.g. #FF55AA; leave empty for white)", "2", new RelayCommand<string>(hex =>
            {
                string clean = (hex ?? string.Empty).Trim().TrimStart('#');
                if (clean.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    clean = clean[2..];
                if (string.IsNullOrEmpty(clean))
                {
                    scriptOpt.NameColor = 0xFFFFFF;
                    return;
                }
                if (int.TryParse(clean, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out int rgb))
                    scriptOpt.NameColor = rgb & 0xFFFFFF;
            })),
            new CommandOptionItemViewModel<IRelayCommand>("Reload Map", "Reloads the current map room to refresh monsters and clear stuck states", "4", new RelayCommand(Ioc.Default.GetRequiredService<IScriptMap>().Reload)) { ActionText = "Reload" }
        };

        foreach (PropertyInfo pi in scriptOpt.GetType().GetProperties())
        {
            if (pi.Name is nameof(IScriptOption.OptionDictionary) or nameof(ObservableRecipient.IsActive) or nameof(IScriptOption.GuildColor) or nameof(IScriptOption.NameColor) or "IsIpcMessageProcessing" or nameof(IScriptOption.ReloginTryDelay) or nameof(IScriptOption.UseFunctionBasedSkills) or nameof(IScriptOption.ReloginServer))
                continue;
            if (pi.PropertyType == typeof(bool))
                options.Add(CreateOptionItem<bool>(s, pi.Name, "1", new RelayCommand<bool>(b => pi.SetValue(scriptOpt, b))));
            else if (pi.PropertyType == typeof(string))
                options.Add(CreateOptionItem<string>(s, pi.Name, "2", new RelayCommand<string>(value => pi.SetValue(scriptOpt, value))));
            else if (pi.PropertyType == typeof(int))
            {
                string? suffixText = pi.Name == nameof(IScriptOption.SetFPS) ? "FPS" : pi.Name == nameof(IScriptOption.ScriptWatchdogTimeout) ? "s" : null;
                options.Add(CreateOptionItemWithSuffix<int>(s, pi.Name, "3", suffixText, new RelayCommand<string>(value =>
                {
                    if (!int.TryParse(value, out int result))
                        return;
                    pi.SetValue(scriptOpt, result);
                })));
            }
        }

        return new GameOptionsViewModel(options, s.GetService<IScriptServers>()!, scriptOpt);

        static RelayCommand<bool> CreateBoolCommand(Action<bool> action) => new(action);
        static BindingOptionItemViewModel<T, ScriptOption> CreateOptionItem<T>(IServiceProvider s, string binding, string tag, IRelayCommand command) => new(Label(s, binding), GetGameOptionDescription(binding), tag, binding, (ScriptOption)s.GetRequiredService<IScriptOption>(), command);
        // The decamelizer keeps "ACDrops" together
        static string Label(IServiceProvider s, string binding) => binding switch
        {
            nameof(IScriptOption.AcceptACDrops) => "Accept AC Drops",
            nameof(IScriptOption.AutoBankACDrops) => "Auto Bank AC Drops",
            nameof(IScriptOption.IgnoreScriptRejectElse) => "Ignore Script Reject Else",
            _ => s.GetRequiredService<IDecamelizer>().Decamelize(binding, null)
        };
        static BindingOptionItemViewModel<T, ScriptOption> CreateOptionItemWithSuffix<T>(IServiceProvider s, string binding, string tag, string? suffixText, IRelayCommand command)
        {
            BindingOptionItemViewModel<T, ScriptOption> item = new(s.GetRequiredService<IDecamelizer>().Decamelize(binding, null), GetGameOptionDescription(binding), tag, binding, (ScriptOption)s.GetRequiredService<IScriptOption>(), command)
            {
                SuffixText = suffixText
            };
            return item;
        }
    }

    internal static ApplicationOptionsViewModel CreateAppOptions(IServiceProvider s)
    {
        List<DisplayOptionItemViewModelBase> appOptions = new()
        {
            CreateSettingOptionItem<bool>("Show Username in Title", "Whether to display logged-in character name in window title", "ShowUsernameInTitle"),
            CreateSettingOptionItem<bool>("Auto-jump on Position Change", "Automatically jump when selecting a map cell or pad in the Jump control", "AutoJumpOnPositionChange"),
            new CommandOptionItemViewModel<bool>("Grandpa Mode", "Larger, easier-to-read text in logs and packet output", "GrandpaMode", new RelayCommand<bool>(enabled =>
            {
                ISettingsService settings = Ioc.Default.GetRequiredService<ISettingsService>();
                settings.Set("GrandpaMode", enabled);
                GrandpaModeState.Set(enabled);
            }), Ioc.Default.GetRequiredService<ISettingsService>().Get<bool>("GrandpaMode")),
            CreateSettingOptionItem<bool>("Auto Update Scripts", "Whether to auto update scripts when launching the Manager or the game client (the client asks first when this is off), needs \"Check for Scripts Updates\" to be true", "AutoUpdateBotScripts"),
            CreateSettingOptionItem<bool>("Check for Script Updates", "Whether to check for scripts updates when launching the Manager or the game client", "CheckBotScriptsUpdates"),
            CreateSettingOptionItem<bool>("Auto Update AdvanceSkill Sets", "Whether to auto update advance skill sets when launching the Manager, needs \"Check for AdvanceSkill Sets updates\" to be true", "AutoUpdateAdvanceSkillSetsUpdates"),
            CreateSettingOptionItem<bool>("Check for AdvanceSkill Sets Updates", "Whether to check for scripts updates when launching the Manager", "CheckAdvanceSkillSetsUpdates"),
            CreateSettingOptionItem<bool>("Auto Update Junk Items", "Whether to auto update junk items when launching the Manager, needs \"Check for Junk Items Updates\" to be true", "AutoUpdateJunkItems"),
            CreateSettingOptionItem<bool>("Check for Junk Items Updates", "Whether to check for junk items updates when launching the Manager", "CheckJunkItemsUpdates"),
            CreateSettingOptionItem<string>("Discord Webhook URL", "URL to send Discord notifications and live statistics when scripts start, stop, or crash", "DiscordWebhookUrl"),
            new CommandOptionItemViewModel<IRelayCommand>("Test Discord Webhook", new AsyncRelayCommand(async () => {
                await Ioc.Default.GetRequiredService<IDiscordWebhookService>().TestWebhookAsync();
            })) { ActionText = "Test" },
            CreateSettingOptionItem<string>("Skua Nexus Webhook URL", "URL to send Skua Nexus notifications and live bot statistics", "NexusWebhookUrl"),
            new CommandOptionItemViewModel<IRelayCommand>("Test Skua Nexus Webhook", new AsyncRelayCommand(async () => {
                await Ioc.Default.GetRequiredService<IDiscordWebhookService>().TestNexusWebhookAsync();
            })) { ActionText = "Test" },
            new CommandOptionItemViewModel<bool>("Remote Control Server Enabled", "Run local HTTP server for Android controller and mobile dashboard connectivity", "RemoteControlServerEnabled", new RelayCommand<bool>(enabled =>
            {
                Ioc.Default.GetRequiredService<ISettingsService>().Set("RemoteControlServerEnabled", enabled);
                var remoteService = Ioc.Default.GetService<IRemoteControlService>();
                if (enabled)
                    remoteService?.Start();
                else
                    remoteService?.Stop();
            }), s.GetRequiredService<ISettingsService>().Get<bool>("RemoteControlServerEnabled")),
            new CommandOptionItemViewModel<int>("Remote Control Server Port", "Port for mobile controller and dashboard (default: 8088)", "RemoteControlPort", "Port", new RelayCommand<string>(value =>
            {
                if (!int.TryParse(value, out int result) || result < 1024 || result > 65535) return;
                Ioc.Default.GetRequiredService<ISettingsService>().Set("RemoteControlPort", result);
                var remoteService = Ioc.Default.GetService<IRemoteControlService>();
                if (remoteService != null && remoteService.IsRunning)
                {
                    remoteService.Stop();
                    remoteService.Start();
                }
            }), s.GetRequiredService<ISettingsService>().Get<int>("RemoteControlPort")),
            CreateSettingOptionItem<string>("Remote Control Auth Token", "Bearer token required by mobile controller and web dashboard (auto-generated when Remote Control is enabled)", "RemoteControlAuthToken"),
            CreateSettingOptionItem<bool>("Notify on Script Started", "Send alerts and initial statistics when a script starts running", "WebhookNotifyStarted"),
            CreateSettingOptionItem<bool>("Notify on Script Stopped", "Send session summary and statistics when a script finishes or stops", "WebhookNotifyStopped"),
            CreateSettingOptionItem<bool>("Notify on Script Crashed", "Send alerts when a script crashes with an error", "WebhookNotifyCrashed"),
            CreateSettingOptionItem<bool>("Notify on Relog", "Send alerts when Skua disconnects and relogs", "WebhookNotifyRelogged"),
            CreateSettingOptionItem<bool>("Notify on Item Drop", "Send webhook notifications (and screenshot) when a specific item drops", "WebhookNotifyItemDrops"),
            CreateSettingOptionItem<string>("Drop List", "Comma-separated list of items to notify on drop", "WebhookNotifyItemDropsList"),
            CreateSettingOptionItem<bool>("Enable Health Pings", "Whether to send periodic health and bot statistics pings to Discord", "WebhookNotifyHealthPing"),
            new CommandOptionItemViewModel<int>("Health Ping Interval", "Minutes between health pings (e.g. 5, 10, 30)", "WebhookPingInterval", "Min", new RelayCommand<string>(value =>
            {
                if (!int.TryParse(value, out int result) || result < 1) return;
                Ioc.Default.GetRequiredService<ISettingsService>().Set("WebhookPingInterval", result);
            }), s.GetRequiredService<ISettingsService>().Get<int>("WebhookPingInterval")),
            new CommandOptionItemViewModel<int>("Client Animation Frame-rate", "Client side animation frame-rate setting", "ClientAnim", "FPS", new RelayCommand<string>(value =>
            {
                if (!int.TryParse(value, out int result) || result < 1)
                    return;
                Ioc.Default.GetRequiredService<ISettingsService>().Set("AnimationFrameRate", result);
            }), s.GetRequiredService<ISettingsService>().Get<int>("AnimationFrameRate")) { RequiresRestart = true },
            new CommandOptionItemViewModel<int>("Relogin Try Delay", "Delay in milliseconds between login attempts when disconnected", "ReloginTryDelay", "ms", new RelayCommand<string>(value =>
            {
                if (!int.TryParse(value, out int result) || result < 0)
                    return;
                Ioc.Default.GetRequiredService<ISettingsService>().Set("ReloginTryDelay", result);
            }), s.GetRequiredService<ISettingsService>().Get<int>("ReloginTryDelay")),
            new CommandOptionItemViewModel<int>("High Latency Threshold", "Servers at or above this ping are marked high latency in the Manager server list (default: 200 ms)", "ServerLatencyThresholdMs", "ms", new RelayCommand<string>(value =>
            {
                if (!int.TryParse(value, out int result) || result < 50 || result > 2000)
                    return;
                Ioc.Default.GetRequiredService<ISettingsService>().Set("ServerLatencyThresholdMs", result);
            }), s.GetRequiredService<ISettingsService>().Get<int>("ServerLatencyThresholdMs", 200)),
            new CommandOptionItemViewModel<int>("Approaching Latency Threshold", "Amber status begins at this percentage of the high-latency threshold (default: 75%)", "ServerLatencyNearThresholdPercent", "%", new RelayCommand<string>(value =>
            {
                if (!int.TryParse(value, out int result) || result < 50 || result > 95)
                    return;
                Ioc.Default.GetRequiredService<ISettingsService>().Set("ServerLatencyNearThresholdPercent", result);
            }), s.GetRequiredService<ISettingsService>().Get<int>("ServerLatencyNearThresholdPercent", 75)),
            CreateSettingOptionItem<bool>("Relogin Watchdog", "Watch for unexpected disconnections, even with no script running, and relog when Auto Relogin (Game Options) is on. Off leaves relogs to kicks and server logouts", "ReloginWatchdog"),
            CreateSettingOptionItem<bool>("Protect Favorite Items from Banking", "Prevent bots from moving AQW favorited items to the bank when cleaning inventory (on by default; turn off if your bag is full)", "ProtectFavoritesFromBank"),
            new CommandOptionItemViewModel<IRelayCommand>("Clear Flash Cache", "ClearFlashCache", new RelayCommand(() =>
            {
                string flash = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Adobe", "Flash Player");
                string macromedia = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Macromedia", "Flash Player");

                if (Directory.Exists(flash))
                    Directory.Delete(flash, true);
                if (Directory.Exists(macromedia))
                    Directory.Delete(macromedia, true);
            })) { ActionText = "Clear" }
        };

        string playerDir = GetPlayerConfigDir();
        PlayerSettingsSnapshot snapshot = ReadPlayerSettingsSnapshot(playerDir);
        StartPlayerSettingsSync();

        var perfChoice = new CBOChoiceOptionItemViewModel(
            "Performance Mode",
            "Renders the stage at lower internal resolution for faster frames (Off, Balanced, Fast)",
            "MugetsuPerformanceMode",
            new List<string> { "Off", "Balanced", "Fast" },
            snapshot.PerformanceIdx);
        _perfChoiceRef = new(perfChoice);
        perfChoice.PropertyChanged += (_, e) =>
        {
            if (_isSyncingFromDisk || e.PropertyName != nameof(DisplayOptionItemViewModelBase.Value))
                return;
            string val = perfChoice.Value switch { 1 => "balanced\n", 2 => "fast\n", _ => "off\n" };
            if (WritePlayerFile(playerDir, "mugetsu-performance.txt", val))
                SyncPlayerSettingsFromDisk(sendLive: true);
        };
        appOptions.Add(perfChoice);

        var interpOption = new CommandOptionItemViewModel<bool>(
            "Frame Interpolation",
            "Smooths animation between AQW's 24 FPS ticks up to monitor refresh rate",
            "MugetsuFrameInterpolation",
            (IRelayCommand)new RelayCommand<bool>(on =>
            {
                if (_isSyncingFromDisk) return;
                if (WritePlayerFile(playerDir, "mugetsu-interpolation.txt", on ? "on\n" : "off\n"))
                    SyncPlayerSettingsFromDisk(sendLive: true);
            }),
            snapshot.Interpolation);
        _interpOptionRef = new(interpOption);
        appOptions.Add(interpOption);

        var pacingChoice = new CBOChoiceOptionItemViewModel(
            "Frame Pacing",
            "V-sync matches display refresh; Uncapped runs as fast as the FPS limit allows",
            "MugetsuFramePacing",
            new List<string> { "V-sync", "Uncapped" },
            snapshot.Uncapped ? 1 : 0);
        _pacingChoiceRef = new(pacingChoice);
        pacingChoice.PropertyChanged += (_, e) =>
        {
            if (_isSyncingFromDisk || e.PropertyName != nameof(DisplayOptionItemViewModelBase.Value))
                return;
            bool on = pacingChoice.Value is 1;
            if (WritePlayerFile(playerDir, "mugetsu-uncapped.txt", on ? "on\n" : null))
                SyncPlayerSettingsFromDisk(sendLive: true);
        };
        appOptions.Add(pacingChoice);

        var fpsLimitChoice = new CBOChoiceOptionItemViewModel(
            "FPS Limit (Uncapped)",
            "Caps uncapped interpolated frames (Off, Screen refresh rate, or fixed FPS)",
            "MugetsuFpsLimit",
            new List<string> { "Off", "Screen", "60", "120", "144", "165", "240", "360" },
            snapshot.FpsLimitIdx);
        _fpsLimitChoiceRef = new(fpsLimitChoice);
        fpsLimitChoice.PropertyChanged += (_, e) =>
        {
            if (_isSyncingFromDisk || e.PropertyName != nameof(DisplayOptionItemViewModelBase.Value))
                return;
            string val = fpsLimitChoice.Value switch
            {
                1 => "screen",
                2 => "60",
                3 => "120",
                4 => "144",
                5 => "165",
                6 => "240",
                7 => "360",
                _ => "off"
            };
            if (WritePlayerFile(playerDir, "mugetsu-fps-limit.txt", val == "off" ? null : val))
                SyncPlayerSettingsFromDisk(sendLive: true);
        };
        appOptions.Add(fpsLimitChoice);

        var memLimitChoice = new CBOChoiceOptionItemViewModel(
            "Memory Limit",
            "MacSkuaPlayer trims unused shapes, textures, and heap pages when exceeding this limit",
            "MugetsuMemoryLimitMb",
            new List<string> { "Off", "384 MB (8 GB Saver)", "512 MB (Balanced)", "768 MB (Standard)", "1 GB (1024 MB)", "2 GB (2048 MB)", "3 GB (3072 MB)", "4 GB (4096 MB)" },
            snapshot.MemoryLimitIdx);
        _memLimitChoiceRef = new(memLimitChoice);
        memLimitChoice.PropertyChanged += (_, e) =>
        {
            if (_isSyncingFromDisk || e.PropertyName != nameof(DisplayOptionItemViewModelBase.Value))
                return;
            string mb = memLimitChoice.Value switch
            {
                1 => "384",
                2 => "512",
                3 => "768",
                4 => "1024",
                5 => "2048",
                6 => "3072",
                7 => "4096",
                _ => "0"
            };
            if (WritePlayerFile(playerDir, "mugetsu-memory-limit.txt", mb == "0" ? null : mb))
                SyncPlayerSettingsFromDisk(sendLive: true);
        };
        appOptions.Add(memLimitChoice);

        appOptions.Add(new CommandOptionItemViewModel<IRelayCommand>(
            "Free Memory Now",
            "MugetsuFreeMemoryNow",
            new RelayCommand(() => SendPlayerSetting("free_memory", "1"))) { ActionText = "Free" });

        var showFpsOption = new CommandOptionItemViewModel<bool>(
            "Show FPS",
            "Show MacSkuaPlayer's corner FPS counter overlay",
            "MugetsuShowFps",
            (IRelayCommand)new RelayCommand<bool>(on =>
            {
                if (_isSyncingFromDisk) return;
                if (WritePlayerFile(playerDir, "mugetsu-show-fps.txt", on ? "on\n" : null))
                    SyncPlayerSettingsFromDisk(sendLive: true);
            }),
            snapshot.ShowFps);
        _showFpsOptionRef = new(showFpsOption);
        appOptions.Add(showFpsOption);

        appOptions.Add(new CommandOptionItemViewModel<IRelayCommand>(
            "Export Settings",
            "Export MacSkua, Player, and SKADI preferences to a JSON backup (account passwords are never exported)",
            "ExportSettingsJson",
            new RelayCommand(() =>
            {
                var fileDialog = Ioc.Default.GetRequiredService<IFileDialogService>();
                var dialog = Ioc.Default.GetRequiredService<IDialogService>();
                string? dest = fileDialog.Save(
                    Skua.Core.Models.ClientFileSources.SkuaDIR,
                    "MacSkua Settings (*.json)|*.json");
                if (string.IsNullOrWhiteSpace(dest))
                    return;
                if (!dest.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    dest += ".json";
                var (_, msg) = Skua.App.Avalonia.Services.MacSettingsBackupService.ExportToFile(dest);
                dialog.ShowMessageBox(msg, "Export Settings");
            })) { ActionText = "Export" });

        appOptions.Add(new CommandOptionItemViewModel<IRelayCommand>(
            "Import Settings",
            "Import previously exported MacSkua, Player, and SKADI settings from a JSON backup",
            "ImportSettingsJson",
            new RelayCommand(() =>
            {
                var fileDialog = Ioc.Default.GetRequiredService<IFileDialogService>();
                var dialog = Ioc.Default.GetRequiredService<IDialogService>();
                string? src = fileDialog.OpenFile(
                    Skua.Core.Models.ClientFileSources.SkuaDIR,
                    "MacSkua Settings (*.json)|*.json");
                if (string.IsNullOrWhiteSpace(src))
                    return;
                var (ok, msg) = Skua.App.Avalonia.Services.MacSettingsBackupService.ImportFromFile(src);
                if (ok)
                {
                    try { Ioc.Default.GetService<ISettingsService>()?.ReloadSettings(); } catch { }
                    SyncPlayerSettingsFromDisk(sendLive: true);
                }
                dialog.ShowMessageBox(msg, "Import Settings");
            })) { ActionText = "Import" });

        return new ApplicationOptionsViewModel(appOptions);

        static RelayCommand<T> CreateSettingCommand<T>(string key) => new(b => Ioc.Default.GetRequiredService<ISettingsService>().Set(key, b));
        static CommandOptionItemViewModel<T> CreateSettingOptionItem<T>(string content, string description, string key) => new(content, description, key, (IRelayCommand)CreateSettingCommand<T>(key), Ioc.Default.GetRequiredService<ISettingsService>().Get<T>(key));
    }
}