// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
#if !IS_WINDOWS
using CommunityToolkit.Mvvm.Messaging;
using Newtonsoft.Json.Linq;
using Skua.App.Avalonia.Bridges.Skadi;
using Skua.Core.Interfaces;
using Skua.Core.Messaging;
using Skua.Core.Models.Monsters;
using Skua.Core.Models.Players;
using Skua.Core.Models.Skills;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Services;

/// <summary>
/// Upgraded Launcher "Auto" engine (SKADI Type 1 — Leader Autopilot).
/// Runs directly on the active Metal/Flash Launcher tab without needing any .cs script:
/// - Auto-selects the highest-MaxHP alive target in the current cell (boss first)
/// - Runs optimal class aura combos from <see cref="SkadiAuraSkillCatalog"/> (auto-adapts on class switch)
/// - Real-time Anti-Counter (pauses combat &amp; cancels auto-attack on boss counter warnings/anims)
/// - Smart Heal for self and cell teammates below threshold
/// - Optional SKADI drop whitelist/blacklist sync
/// - Single-Owner yield: automatically stops if a real .cs script starts.
/// </summary>
public sealed class LauncherAutopilotEngine : IDisposable
{
    private readonly IScriptInterface _bot;
    private readonly IScriptManager _scriptManager;
    private readonly IFlashUtil _flash;
    private readonly object _gate = new();

    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private long _runGeneration;
    private volatile bool _running;
    private volatile bool _antiCounterEnabled = true;
    private volatile bool _counterActive;
    private DateTimeOffset _counterUntilUtc = DateTimeOffset.MinValue;
    private bool _skillStarted;
    private bool _skillPaused;
    private string _lastSkillClass = string.Empty;
    private string _lastSkillKey = string.Empty;
    private volatile bool _skadiOpen;
    private string _skadiSkillPreset = string.Empty;
    private long _skillContextVersion;
    private bool _dropsStarted;
    private bool _disposed;

    public bool IsRunning => _running;

    public void UpdateSkadiSkillContext(bool skadiOpen, string? selectedSkillPreset)
    {
        _skadiOpen = skadiOpen;
        Volatile.Write(ref _skadiSkillPreset, (selectedSkillPreset ?? string.Empty).Trim());
        Interlocked.Increment(ref _skillContextVersion);
    }

    public LauncherAutopilotEngine(
        IScriptInterface bot,
        IScriptManager scriptManager,
        IFlashUtil flash)
    {
        _bot = bot;
        _scriptManager = scriptManager;
        _flash = flash;
        _flash.FlashCall += OnFlashCall;

        // Immediately yield without touching Skills/Drops/InfiniteRange whenever a .cs script
        // or the standard Auto Attack / Auto Hunt window takes ownership.
        StrongReferenceMessenger.Default.Register<LauncherAutopilotEngine, ScriptStartedMessage, int>(
            this,
            (int)MessageChannels.ScriptStatus,
            static (recipient, _) => recipient.Stop(preserveForExternalOwner: true));
        StrongReferenceMessenger.Default.Register<LauncherAutopilotEngine, StartAutoAttackMessage>(
            this,
            static (recipient, _) => recipient.Stop(preserveForExternalOwner: true));
        StrongReferenceMessenger.Default.Register<LauncherAutopilotEngine, StartAutoHuntMessage>(
            this,
            static (recipient, _) => recipient.Stop(preserveForExternalOwner: true));
    }

    public bool Toggle()
    {
        lock (_gate)
        {
            if (_running)
            {
                StopLocked(preserveForExternalOwner: false);
                return false;
            }
            StartLocked();
            return true;
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (!_running)
                StartLocked();
        }
    }

    public void Stop(bool preserveForExternalOwner = false)
    {
        lock (_gate)
        {
            StopLocked(preserveForExternalOwner);
        }
    }

    private void StartLocked()
    {
        if (_disposed)
            return;

        long generation = Interlocked.Increment(ref _runGeneration);
        _running = true;
        _counterActive = false;
        _skillStarted = false;
        _skillPaused = false;
        _lastSkillClass = string.Empty;
        _lastSkillKey = string.Empty;
        _dropsStarted = false;

        _cts = new CancellationTokenSource();
        CancellationToken ct = _cts.Token;
        _loopTask = Task.Run(() => RunLoopAsync(generation, ct), ct);
    }

    private void StopLocked(bool preserveForExternalOwner)
    {
        bool wasRunning = _running || _skillStarted || _dropsStarted || _counterActive;
        Interlocked.Increment(ref _runGeneration);
        _running = false;
        _counterActive = false;
        try { _cts?.Cancel(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _cts = null;

        if (wasRunning)
            CleanupCombatState(preserveForExternalOwner || _scriptManager.ScriptRunning);
    }

    private static SkadiAutopilotConfig LoadAutopilotConfig()
    {
        // Keep Launcher Auto independent from SKADI companion settings (drop filters / heal / anti-counter).
        return new SkadiAutopilotConfig(
            AntiCounter: true,
            SmartHeal: true,
            SmartHealThresholdPercent: 60,
            EnableDropWhitelist: false,
            DropWhitelistCsv: string.Empty,
            EnableDropBlacklist: false,
            DropBlacklistCsv: string.Empty);
    }

    private async Task RunLoopAsync(long generation, CancellationToken ct)
    {
        SkadiAutopilotConfig settings = LoadAutopilotConfig();
        _antiCounterEnabled = settings.AntiCounter;
        DateTimeOffset lastSettingsReloadUtc = DateTimeOffset.UtcNow;

        try
        {
            _bot.Options.InfiniteRange = true;
            ApplyDropFilters(settings);
            _bot.Log("[Auto] Leader Autopilot started (Aura Combo · Smart Heal · Anti-Counter).");

            while (!ct.IsCancellationRequested && _running && Volatile.Read(ref _runGeneration) == generation)
            {
                try
                {
                    // Single-Owner rule: yield immediately if a real .cs script takes over
                    if (_scriptManager.ScriptRunning)
                    {
                        _bot.Log("[Auto] Yielding control to running .cs script.");
                        Stop(preserveForExternalOwner: true);
                        break;
                    }

                    if (!_bot.Player.LoggedIn || !_bot.Player.Alive)
                    {
                        PauseSkill();
                        await Task.Delay(500, ct).ConfigureAwait(false);
                        continue;
                    }

                    // Periodically refresh SKADI settings (SmartHeal threshold, AntiCounter toggle, drop rules)
                    if ((DateTimeOffset.UtcNow - lastSettingsReloadUtc).TotalSeconds >= 5)
                    {
                        settings = LoadAutopilotConfig();
                        _antiCounterEnabled = settings.AntiCounter;
                        lastSettingsReloadUtc = DateTimeOffset.UtcNow;
                    }

                    // 1. Anti-Counter hold (also release immediately if user toggled AntiCounter OFF mid-hold)
                    if (_counterActive)
                    {
                        if (settings.AntiCounter && DateTimeOffset.UtcNow < _counterUntilUtc)
                        {
                            _bot.Combat.StopAttacking = true;
                            PauseSkill();
                            await Task.Delay(200, ct).ConfigureAwait(false);
                            continue;
                        }
                        _counterActive = false;
                        _bot.Combat.StopAttacking = false;
                        ResumeSkill();
                        _bot.Log("[Auto] Boss counter ended — resuming combat.");
                    }

                    // 2. Smart Heal check (self + cell teammates)
                    if (settings.SmartHeal && ShouldSmartHeal(settings.SmartHealThresholdPercent))
                    {
                        TryCastHealSkill();
                    }

                    // 3. Target highest-MaxHP alive monster in current cell (boss first)
                    Monster? target = SelectTarget();
                    if (target is null)
                    {
                        PauseSkill();
                        await Task.Delay(350, ct).ConfigureAwait(false);
                        continue;
                    }

                    EnsureOptimalSkillRunning();
                    try { _bot.Combat.Attack(target); } catch { }

                    await Task.Delay(300, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    try { await Task.Delay(400, ct).ConfigureAwait(false); } catch { break; }
                }
            }
        }
        finally
        {
            // Only clean up if this loop is still the latest generation (prevents a stale cancelled
            // loop from clobbering a freshly restarted Autopilot session during rapid OFF->ON toggles).
            if (Volatile.Read(ref _runGeneration) == generation)
            {
                CleanupCombatState(preserveForExternalOwner: _scriptManager.ScriptRunning);
                _running = false;
            }
        }
    }

    private void OnFlashCall(string function, params object[] args)
    {
        if (!_running || _disposed || !_antiCounterEnabled || args.Length == 0)
            return;

        if (!string.Equals(function, "packetFromServer", StringComparison.Ordinal) &&
            !string.Equals(function, "pext", StringComparison.Ordinal))
        {
            return;
        }

        string? raw = args[0]?.ToString();
        if (string.IsNullOrWhiteSpace(raw))
            return;

        if (!raw.Contains("counter", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            if (raw.StartsWith('%'))
            {
                string[] parts = raw.Split('%');
                if (parts.Length >= 5 &&
                    (string.Equals(parts[2], "warning", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(parts[2], "server", StringComparison.OrdinalIgnoreCase)))
                {
                    string msg = parts[4];
                    if (msg.Contains("prepares a counter attack", StringComparison.OrdinalIgnoreCase) ||
                        msg.Contains("counter attack", StringComparison.OrdinalIgnoreCase))
                    {
                        TriggerAntiCounter(4.5, msg);
                    }
                }
            }
            else if (raw.StartsWith('{'))
            {
                JObject root = JObject.Parse(raw);
                JObject? o = (root["b"]?["o"] ?? root["params"]?["dataObj"]) as JObject;
                string? cmd = o?["cmd"]?.Value<string>();
                if (string.Equals(cmd, "ct", StringComparison.OrdinalIgnoreCase) && o?["anims"] is JArray anims)
                {
                    foreach (JObject anim in anims.OfType<JObject>())
                    {
                        string msg = anim["msg"]?.Value<string>() ?? string.Empty;
                        if (msg.Contains("prepares a counter attack", StringComparison.OrdinalIgnoreCase) ||
                            msg.Contains("counter attack", StringComparison.OrdinalIgnoreCase))
                        {
                            TriggerAntiCounter(4.5, msg);
                            break;
                        }
                    }
                }
            }
        }
        catch { }
    }

    private void TriggerAntiCounter(double seconds, string reason)
    {
        _counterActive = true;
        _counterUntilUtc = DateTimeOffset.UtcNow.AddSeconds(seconds);
        try { _bot.Combat.StopAttacking = true; } catch { }
        PauseSkill();
        try { _bot.Combat.CancelAutoAttack(); } catch { }
        _bot.Log($"[Auto] Anti-Counter triggered ({seconds:F1}s): {reason}");
    }

    private Monster? SelectTarget()
    {
        try
        {
            List<Monster>? monsters = _bot.Monsters.CurrentMonsters;
            if (monsters is null || monsters.Count == 0)
                return null;
            return monsters
                .Where(m => m.Alive && m.HP > 0)
                .OrderByDescending(m => m.MaxHP)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private bool ShouldSmartHeal(int thresholdPercent)
    {
        int clamped = Math.Clamp(thresholdPercent, 15, 95);
        try
        {
            int hp = _bot.Player.Health;
            int maxHp = _bot.Player.MaxHealth;
            if (maxHp > 0 && (hp * 100 / maxHp) <= clamped)
                return true;

            List<PlayerInfo>? cellPlayers = _bot.Map.CellPlayers;
            if (cellPlayers is not null)
            {
                foreach (PlayerInfo p in cellPlayers)
                {
                    if (p.MaxHP > 0 && p.HP > 0 && (p.HP * 100 / p.MaxHP) <= clamped)
                        return true;
                }
            }
        }
        catch { }
        return false;
    }

    private void TryCastHealSkill()
    {
        try
        {
            if (_bot.Skills.CanUseSkill(2))
                _bot.Skills.UseSkill(2);
            else if (_bot.Skills.CanUseSkill(3))
                _bot.Skills.UseSkill(3);
        }
        catch { }
    }

    private void EnsureOptimalSkillRunning()
    {
        string currentClass = string.Empty;
        try
        {
            currentClass = _bot.Flash.GetGameObject<string>("world.myAvatar.objData.strClassName")
                ?? _bot.Player.CurrentClass?.Name
                ?? string.Empty;
        }
        catch { }

        bool skadiOpen = _skadiOpen;
        string selectedPreset = Volatile.Read(ref _skadiSkillPreset);
        long ctxVer = Volatile.Read(ref _skillContextVersion);
        string desiredSkillKey = $"{currentClass}|{skadiOpen}|{selectedPreset}|{ctxVer}";

        if (!_skillStarted ||
            !string.Equals(_lastSkillClass, currentClass, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(_lastSkillKey, desiredSkillKey, StringComparison.Ordinal))
        {
            try
            {
                ISkadiModule? skadiMod = SkadiModuleLoader.TryLoad();
                if (skadiMod is not null &&
                    skadiMod.TryResolveLauncherAutoSkill(currentClass, skadiOpen, selectedPreset, out var auraPreset, out var skadiMode))
                {
                    if (auraPreset is not null)
                    {
                        _bot.Skills.StartAdvanced(auraPreset.Skills, auraPreset.Timeout, auraPreset.UseMode);
                        string label = string.IsNullOrWhiteSpace(selectedPreset) ? "Auto (Optimized)" : selectedPreset;
                        _bot.Log($"[Auto] Loaded SKADI combo '{label}' for {currentClass}.");
                    }
                    else if (skadiMode.HasValue && !string.IsNullOrWhiteSpace(currentClass))
                    {
                        _bot.Skills.StartAdvanced(currentClass, autoEquip: false, useMode: skadiMode.Value);
                        _bot.Log($"[Auto] Loaded SKADI mode '{skadiMode.Value}' for {currentClass}.");
                    }
                }
                else if (!string.IsNullOrWhiteSpace(currentClass))
                {
                    _bot.Skills.StartAdvanced(currentClass, autoEquip: false, useMode: ClassUseMode.Solo);
                }
                else
                {
                    _bot.Skills.StartAdvanced("1 | 2 | 3 | 4");
                }

                _lastSkillClass = currentClass;
                _lastSkillKey = desiredSkillKey;
                _skillStarted = true;
                _skillPaused = false;
            }
            catch { }
        }
        else if (_skillPaused)
        {
            ResumeSkill();
        }
    }

    private void ApplyDropFilters(SkadiAutopilotConfig settings)
    {
        try
        {
            if (settings.EnableDropWhitelist && !string.IsNullOrWhiteSpace(settings.DropWhitelistCsv))
            {
                string[] items = settings.DropWhitelistCsv
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (items.Length > 0)
                {
                    _bot.Drops.Add(items);
                    _bot.Drops.Start();
                    _dropsStarted = true;
                }
            }
            if (settings.EnableDropBlacklist && !string.IsNullOrWhiteSpace(settings.DropBlacklistCsv))
            {
                string[] reject = settings.DropBlacklistCsv
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (reject.Length > 0)
                {
                    _bot.Drops.RejectElse = false;
                    _bot.Drops.Remove(reject);
                }
            }
        }
        catch { }
    }

    private void PauseSkill()
    {
        if (_skillStarted && !_skillPaused)
        {
            try
            {
                _bot.Skills.Pause();
                _skillPaused = true;
            }
            catch { }
        }
    }

    private void ResumeSkill()
    {
        if (_skillStarted && _skillPaused)
        {
            try
            {
                _bot.Skills.Resume();
                _skillPaused = false;
            }
            catch { }
        }
    }

    private void CleanupCombatState(bool preserveForExternalOwner)
    {
        try { _bot.Combat.StopAttacking = false; } catch { }
        if (preserveForExternalOwner)
        {
            // Another owner (.cs script or AutoViewModel) has taken over; drop our flags without
            // stopping its newly started Skills, Drops, or InfiniteRange.
            _skillStarted = false;
            _skillPaused = false;
            _dropsStarted = false;
            return;
        }

        if (_skillStarted)
        {
            try { _bot.Skills.Stop(); } catch { }
            _skillStarted = false;
            _skillPaused = false;
        }
        if (_dropsStarted)
        {
            try { _bot.Drops.Stop(); } catch { }
            _dropsStarted = false;
        }
        try { _bot.Options.InfiniteRange = false; } catch { }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _flash.FlashCall -= OnFlashCall;
        StrongReferenceMessenger.Default.UnregisterAll(this);
        Stop(preserveForExternalOwner: _scriptManager.ScriptRunning);
    }
}
#endif
