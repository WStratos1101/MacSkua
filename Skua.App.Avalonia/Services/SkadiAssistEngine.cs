// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
#if !IS_WINDOWS
using Newtonsoft.Json.Linq;
using Skua.App.Avalonia.Flash;
using Skua.App.Avalonia.Models;
using Skua.Core.Interfaces;
using Skua.Core.Models;
using Skua.Core.Models.Monsters;
using Skua.Core.Models.Players;
using Skua.Core.Models.Skills;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Services;

/// <summary>
/// Single-Owner Assistant Engine for SKADI v2.0.0.
/// Combines Follow, Copy Walk, Passive Attack, Park, Auto-Relogin, Anti-Counter, Smart Heal,
/// Leader Chat Commands, and Loot/Quest Sync with strict mutual exclusion against Roslyn .cs
/// scripts (Auto-Suspend) and ScriptSkill.Pause/Resume during cell/map transitions.
/// </summary>
public sealed class SkadiAssistEngine : IDisposable
{
    public enum OwnerState
    {
        Idle,
        BotRunning,
        AssistActive,
        AutoSuspended
    }

    private readonly IScriptInterface _bot;
    private readonly IScriptManager _scriptManager;
    private readonly RawTcpFlashUtil _rawFlash;
    private readonly Action<string> _log;

    private readonly object _configLock = new();
    private SkadiAssistConfigPayload _config = new();
    private volatile bool _userPaused;
    private volatile bool _assistEnabled;
    private volatile bool _counterActive;
    private DateTimeOffset _counterUntilUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastGotoUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastMoveCopyUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastReloginUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastDropSyncUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastHealUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _leaderMissingSinceUtc = DateTimeOffset.MinValue;
    private bool _skillStartedByAssist;
    private bool _skillPausedByAssist;
    private bool _dropsManagedByAssist;
    private bool _parked;
    private string _lastSkillKey = string.Empty;

    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;

    public OwnerState CurrentOwner { get; private set; } = OwnerState.Idle;
    public bool IsAssistRunning => CurrentOwner == OwnerState.AssistActive;

    public SkadiAssistEngine(
        IScriptInterface bot,
        IScriptManager scriptManager,
        RawTcpFlashUtil rawFlash,
        Action<string> log)
    {
        _bot = bot;
        _scriptManager = scriptManager;
        _rawFlash = rawFlash;
        _log = log;
        _rawFlash.RawPacketReceived += OnRawPacket;
    }

    public void UpdateConfig(SkadiAssistConfigPayload payload)
    {
        bool enableAssist;
        string? forcedClass;
        lock (_configLock)
        {
            _config = payload ?? new SkadiAssistConfigPayload();
            enableAssist = _config.Mode == SkadiMode.Assist;
            forcedClass = string.IsNullOrWhiteSpace(_config.CustomClass) ? null : _config.CustomClass.Trim();
        }

        // Apply user class override priority in BOTH Bot (.cs) and Assist modes:
        // when set, bot scripts cannot overwrite the user's chosen class.
        _rawFlash.ForcedClassOverride = forcedClass;

        if (enableAssist)
        {
            _assistEnabled = true;
            _parked = false;
            EnsureLoopStarted();
            ApplyLootDropConfig();
            _log($"[SKADI:Assist] Config updated (Leader='{payload?.Leader}', Preset={payload?.Preset}, Role={payload?.SlotRole}).");
        }
        else
        {
            DisableAssist("Switched to Bot (.cs) mode");
        }
    }

    public void SetMode(SkadiMode mode)
    {
        lock (_configLock)
        {
            _config.Mode = mode;
        }

        if (mode == SkadiMode.Bot)
        {
            DisableAssist("Bot (.cs) mode active");
        }
        else
        {
            _assistEnabled = true;
            _parked = false;
            EnsureLoopStarted();
            ApplyLootDropConfig();
            _log("[SKADI:Assist] Assist mode enabled.");
        }
    }

    public void SetPaused(bool paused)
    {
        _userPaused = paused;
        if (paused)
        {
            PauseAssistSkill();
            _log("[SKADI:Assist] Paused.");
        }
        else if (_assistEnabled && !_scriptManager.ScriptRunning)
        {
            ResumeAssistSkill();
            _log("[SKADI:Assist] Resumed.");
        }
    }

    public void DisableAssist(string reason)
    {
        _assistEnabled = false;
        _counterActive = false;
        try { _bot.Combat.StopAttacking = false; } catch { }
        if (_dropsManagedByAssist)
        {
            _dropsManagedByAssist = false;
            try
            {
                _bot.Options.AcceptAllDrops = false;
                _bot.Options.AcceptACDrops = false;
                _bot.Drops.RejectElse = false;
            }
            catch { }
        }
        StopAssistSkill();
        CurrentOwner = _scriptManager.ScriptRunning ? OwnerState.BotRunning : OwnerState.Idle;
        _log($"[SKADI:Assist] Stopped ({reason}).");
    }

    private readonly SemaphoreSlim _questSyncGate = new(1, 1);

    public void SyncQuestFromLeader(string action, int questId)
    {
        if (questId <= 0 || !_assistEnabled || _userPaused || _scriptManager.ScriptRunning)
            return;

        SkadiAssistConfigPayload cfg;
        lock (_configLock) { cfg = _config; }
        if (cfg.Mode != SkadiMode.Assist || !cfg.LootQuest.QuestSync)
            return;

        string normalized = (action ?? string.Empty).Trim().ToLowerInvariant();
        _ = Task.Run(async () =>
        {
            await _questSyncGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (normalized == "accept")
                {
                    if (!_bot.Quests.IsInProgress(questId))
                    {
                        _bot.Quests.Accept(questId);
                        _log($"[SKADI:QuestSync] Auto-accepted quest {questId} (synced from Leader).");
                    }
                }
                else if (normalized == "complete")
                {
                    if (_bot.Quests.IsInProgress(questId))
                    {
                        _bot.Quests.Complete(questId);
                        _log($"[SKADI:QuestSync] Auto-completed quest {questId} (synced from Leader).");
                    }
                }
            }
            catch (Exception ex)
            {
                _log($"[SKADI:QuestSync] Sync {normalized} quest {questId} error: {ex.Message}");
            }
            finally
            {
                _questSyncGate.Release();
            }
        });
    }

    private void EnsureLoopStarted()
    {
        if (_loopTask is { IsCompleted: false })
            return;

        _loopCts?.Cancel();
        _loopCts?.Dispose();
        _loopCts = new CancellationTokenSource();
        CancellationToken ct = _loopCts.Token;
        _loopTask = Task.Run(() => AssistLoopAsync(ct), ct);
    }

    private async Task AssistLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // SINGLE-OWNER GUARD #1: If a .cs script is running, freeze 100%.
                if (_scriptManager.ScriptRunning)
                {
                    if (CurrentOwner != OwnerState.AutoSuspended && CurrentOwner != OwnerState.BotRunning)
                    {
                        if (_assistEnabled)
                            _log("[SKADI:Assist] Auto-Suspended while .cs script owns this account.");
                        _skillStartedByAssist = false;
                        _skillPausedByAssist = false;
                    }
                    CurrentOwner = _assistEnabled ? OwnerState.AutoSuspended : OwnerState.BotRunning;
                    await Task.Delay(500, ct).ConfigureAwait(false);
                    continue;
                }

                // SINGLE-OWNER GUARD #2: Only run when explicitly in Assist mode and not user-paused.
                if (!_assistEnabled || _userPaused)
                {
                    CurrentOwner = OwnerState.Idle;
                    await Task.Delay(500, ct).ConfigureAwait(false);
                    continue;
                }

                SkadiAssistConfigPayload cfg;
                lock (_configLock) { cfg = _config; }

                if (cfg.Mode != SkadiMode.Assist)
                {
                    CurrentOwner = OwnerState.Idle;
                    await Task.Delay(500, ct).ConfigureAwait(false);
                    continue;
                }

                CurrentOwner = OwnerState.AssistActive;

                // 1. Auto-Relogin if disconnected
                if (!_bot.Player.LoggedIn)
                {
                    if (cfg.Follow.AutoRelogin && (DateTimeOffset.UtcNow - _lastReloginUtc).TotalSeconds >= 12)
                    {
                        _lastReloginUtc = DateTimeOffset.UtcNow;
                        string srv = string.IsNullOrWhiteSpace(cfg.Server) ? "Twilly" : cfg.Server;
                        _log($"[SKADI:Assist] Disconnected — attempting Auto-Relogin ({srv})...");
                        try { _bot.Servers.EnsureRelogin(srv); } catch { }
                    }
                    await Task.Delay(1000, ct).ConfigureAwait(false);
                    continue;
                }

                // 2. Anti-Counter check
                if (cfg.Maid.AntiCounter && _counterActive)
                {
                    if (DateTimeOffset.UtcNow >= _counterUntilUtc)
                    {
                        _counterActive = false;
                        _bot.Combat.StopAttacking = false;
                        ResumeAssistSkill();
                        _log("[SKADI:Follow] Counter ended — resuming combat.");
                    }
                    else
                    {
                        _bot.Combat.StopAttacking = true;
                        PauseAssistSkill();
                        try { _bot.Combat.CancelAutoAttack(); } catch { }
                        await Task.Delay(250, ct).ConfigureAwait(false);
                        continue;
                    }
                }

                // 3. Follow Leader (map + cell)
                string leader = (cfg.Leader ?? string.Empty).Trim();
                bool leaderInSameCell = false;
                if (!string.IsNullOrWhiteSpace(leader) &&
                    !string.Equals(leader, _bot.Player.Username, StringComparison.OrdinalIgnoreCase))
                {
                    PlayerInfo? leaderInfo = FindLeaderInMap(leader);
                    if (leaderInfo is null)
                    {
                        PauseAssistSkill();
                        DateTimeOffset now = DateTimeOffset.UtcNow;
                        if (_leaderMissingSinceUtc == DateTimeOffset.MinValue)
                            _leaderMissingSinceUtc = now;

                        if (cfg.Follow.AlwaysGoto)
                        {
                            // Avoid ping-ponging between Leader's map and Park map:
                            // - While unparked, retry /goto every 4s; only park after 25s missing AND at least 3.5s
                            //   after the last /goto so the newly joined map has time to load uoBranch.
                            // - While parked, retry /goto slowly (every 15s) and reset the missing timer on retry.
                            double gotoCooldown = _parked ? 15.0 : 4.0;
                            if ((now - _lastGotoUtc).TotalSeconds >= gotoCooldown)
                            {
                                _lastGotoUtc = now;
                                if (_parked)
                                {
                                    _parked = false;
                                    _leaderMissingSinceUtc = now;
                                }
                                try
                                {
                                    _bot.Send.Packet($"%xt%zm%cmd%{_bot.Map.RoomID}%goto%{leader}%");
                                }
                                catch { }
                            }
                            else if (!_parked && cfg.Follow.ParkMode != SkadiParkMode.Stay &&
                                     (now - _leaderMissingSinceUtc).TotalSeconds >= 25.0 &&
                                     (now - _lastGotoUtc).TotalSeconds >= 3.5)
                            {
                                _lastGotoUtc = now;
                                ParkAccount(cfg.Follow.ParkMode);
                            }
                        }
                        else if (!_parked && cfg.Follow.ParkMode != SkadiParkMode.Stay &&
                                 (now - _leaderMissingSinceUtc).TotalSeconds >= 20.0)
                        {
                            ParkAccount(cfg.Follow.ParkMode);
                        }

                        await Task.Delay(450, ct).ConfigureAwait(false);
                        continue;
                    }

                    _leaderMissingSinceUtc = DateTimeOffset.MinValue;
                    _parked = false;

                    string leaderCell = leaderInfo.Cell ?? string.Empty;
                    string leaderPad = string.IsNullOrWhiteSpace(leaderInfo.Pad) ? "Left" : leaderInfo.Pad;
                    if (!string.IsNullOrWhiteSpace(leaderCell) &&
                        !string.Equals(_bot.Player.Cell, leaderCell, StringComparison.OrdinalIgnoreCase))
                    {
                        // Pause (not Stop!) ScriptSkill during cell jump to avoid resetting rotation
                        PauseAssistSkill();
                        try { _bot.Map.Jump(leaderCell, leaderPad, autoCorrect: false); } catch { }
                        await Task.Delay(350, ct).ConfigureAwait(false);
                        continue;
                    }

                    leaderInSameCell = true;
                }

                // 4. Smart Heal
                SkadiSlotRole effectiveRole = ResolveEffectiveRole(cfg);
                if (cfg.Maid.SmartHeal && effectiveRole != SkadiSlotRole.Leech &&
                    (DateTimeOffset.UtcNow - _lastHealUtc).TotalMilliseconds >= 1100)
                {
                    if (ShouldSmartHeal(cfg.Maid.SmartHealThresholdPercent))
                    {
                        _lastHealUtc = DateTimeOffset.UtcNow;
                        TryCastHealSkill();
                    }
                }

                // 5. Combat & Skill Execution
                if (effectiveRole == SkadiSlotRole.Leech || cfg.Preset == SkadiAssistPreset.Leech)
                {
                    PauseAssistSkill();
                }
                else
                {
                    List<Monster>? cellMonsters = _bot.Monsters.CurrentMonsters;
                    Monster? target = SelectTarget(cellMonsters, cfg.Preset);
                    bool allowAttack = target is not null && (!cfg.Follow.PassiveAttack || leaderInSameCell || _bot.Player.InCombat);

                    if (allowAttack && target is not null)
                    {
                        EnsureAssistSkillRunning(cfg, effectiveRole);
                        if (!_bot.Player.HasTarget || _bot.Player.Target?.MapID != target.MapID)
                        {
                            try { _bot.Combat.Attack(target.MapID); } catch { }
                        }
                    }
                    else
                    {
                        PauseAssistSkill();
                    }
                }

                // 6. Periodic Loot Drop Whitelist/Blacklist sync
                if ((DateTimeOffset.UtcNow - _lastDropSyncUtc).TotalSeconds >= 5)
                {
                    _lastDropSyncUtc = DateTimeOffset.UtcNow;
                    ApplyLootDropConfig();
                }

                await Task.Delay(350, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _log($"[SKADI:Assist] Loop warning: {ex.Message}");
                try { await Task.Delay(800, ct).ConfigureAwait(false); } catch { break; }
            }
        }
    }

    private void OnRawPacket(string content)
    {
        if (!_assistEnabled || _userPaused || _scriptManager.ScriptRunning)
            return;

        SkadiAssistConfigPayload cfg;
        lock (_configLock) { cfg = _config; }
        if (cfg.Mode != SkadiMode.Assist)
            return;

        try
        {
            if (content.StartsWith("%xt%", StringComparison.Ordinal))
            {
                HandlePipePacket(content, cfg);
            }
            else if (content.StartsWith('{'))
            {
                HandleJsonPacket(content, cfg);
            }
        }
        catch { }
    }

    private void HandlePipePacket(string content, SkadiAssistConfigPayload cfg)
    {
        string[] parts = content.Split('%', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || parts[0] != "xt")
            return;

        string cmd = parts[1];

        // 1. Copy Walk: %xt%uotls%-1%{username}%tx:X,ty:Y,sp:8,...%
        if (cmd == "uotls" && cfg.Follow.CopyWalk && parts.Length >= 5 &&
            !string.IsNullOrWhiteSpace(cfg.Leader) &&
            string.Equals(parts[3], cfg.Leader.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            if ((DateTimeOffset.UtcNow - _lastMoveCopyUtc).TotalMilliseconds >= 350)
            {
                int tx = -1, ty = -1;
                foreach (string kv in parts[4].Split(','))
                {
                    int sep = kv.IndexOf(':');
                    if (sep <= 0) continue;
                    string k = kv[..sep];
                    string v = kv[(sep + 1)..];
                    if (k == "tx") int.TryParse(v, out tx);
                    else if (k == "ty") int.TryParse(v, out ty);
                }
                if (tx > 0 && ty > 0)
                {
                    _lastMoveCopyUtc = DateTimeOffset.UtcNow;
                    int rid = _bot.Map.RoomID;
                    _ = Task.Run(() =>
                    {
                        try { _bot.Send.Packet($"%xt%zm%mv%{rid}%{tx}%{ty}%10%"); } catch { }
                    });
                }
            }
        }

        // 2. Leader Chat Commands: %xt%chatm%roomId%zone~message%senderName%...
        if (cmd == "chatm" && cfg.Maid.LeaderChatCommands && parts.Length >= 5 &&
            !string.IsNullOrWhiteSpace(cfg.Leader))
        {
            string rawMsg = parts[3];
            string sender = parts[4];
            if (string.Equals(sender, cfg.Leader.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                int tilde = rawMsg.IndexOf('~');
                string text = (tilde >= 0 ? rawMsg[(tilde + 1)..] : rawMsg).Trim();
                if (text.StartsWith('.'))
                    HandleLeaderChatCommand(text, cfg);
            }
        }

        // 3. Anti-Counter text warning
        if ((cmd == "warning" || cmd == "server") && cfg.Maid.AntiCounter && parts.Length >= 4)
        {
            string msg = parts[3];
            if (msg.Contains("prepares a counter attack", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("counter attack", StringComparison.OrdinalIgnoreCase))
            {
                TriggerAntiCounter(4.5, msg);
            }
        }
    }

    private void HandleJsonPacket(string content, SkadiAssistConfigPayload cfg)
    {
        if (!cfg.Maid.AntiCounter && !cfg.Follow.CopyWalk)
            return;

        if (cfg.Maid.AntiCounter && content.Contains("counter", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                JObject root = JObject.Parse(content);
                JObject? o = root["b"]?["o"] as JObject;
                string? cmd = o?["cmd"]?.Value<string>();
                if (cmd == "ct" && o?["anims"] is JArray anims)
                {
                    foreach (JObject anim in anims.OfType<JObject>())
                    {
                        string msg = anim["msg"]?.Value<string>() ?? string.Empty;
                        if (msg.Contains("prepares a counter attack", StringComparison.OrdinalIgnoreCase))
                        {
                            TriggerAntiCounter(4.5, msg);
                            break;
                        }
                    }
                }
            }
            catch { }
        }
    }

    private void HandleLeaderChatCommand(string text, SkadiAssistConfigPayload cfg)
    {
        string[] tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
            return;

        string verb = tokens[0].ToLowerInvariant();
        string arg = tokens.Length > 1 ? string.Join(' ', tokens.Skip(1)).Trim() : string.Empty;

        _ = Task.Run(() =>
        {
            try
            {
                switch (verb)
                {
                    case ".tp":
                    case ".goto":
                        _parked = false;
                        _bot.Send.Packet($"%xt%zm%cmd%{_bot.Map.RoomID}%goto%{cfg.Leader.Trim()}%");
                        _log($"[SKADI:Chat] Executed {verb} -> {cfg.Leader}");
                        break;

                    case ".join" when !string.IsNullOrWhiteSpace(arg):
                        _parked = false;
                        PauseAssistSkill();
                        _bot.Map.Join(arg);
                        _log($"[SKADI:Chat] Executed .join {arg}");
                        break;

                    case ".acc" when cfg.LootQuest.QuestSync && int.TryParse(arg, out int accId):
                        _bot.Quests.Accept(accId);
                        _log($"[SKADI:Chat] Accepted quest {accId}");
                        break;

                    case ".turnin" when cfg.LootQuest.QuestSync && int.TryParse(arg, out int tiId):
                        _bot.Quests.Complete(tiId);
                        _log($"[SKADI:Chat] Turned in quest {tiId}");
                        break;

                    case ".park":
                        ParkAccount(cfg.Follow.ParkMode == SkadiParkMode.Stay ? SkadiParkMode.Whitemap : cfg.Follow.ParkMode);
                        break;

                    case ".stop":
                        SetPaused(true);
                        break;

                    case ".resume":
                    case ".start":
                        SetPaused(false);
                        break;
                }
            }
            catch (Exception ex)
            {
                _log($"[SKADI:Chat] Command '{text}' error: {ex.Message}");
            }
        });
    }

    private void TriggerAntiCounter(double seconds, string reason)
    {
        _counterActive = true;
        _counterUntilUtc = DateTimeOffset.UtcNow.AddSeconds(seconds);
        _bot.Combat.StopAttacking = true;
        PauseAssistSkill();
        try { _bot.Combat.CancelAutoAttack(); } catch { }
        _log($"[SKADI:Follow] Anti-Counter triggered ({seconds:F1}s): {reason}");
    }

    private void ParkAccount(SkadiParkMode mode)
    {
        _parked = true;
        PauseAssistSkill();
        try
        {
            if (mode == SkadiParkMode.House)
            {
                _bot.Send.Packet($"%xt%zm%house%1%{_bot.Player.Username}%");
                _log("[SKADI:Follow] Parked at House.");
            }
            else if (mode == SkadiParkMode.Whitemap)
            {
                _bot.Map.Join("whitemap-100000");
                _log("[SKADI:Follow] Parked at whitemap-100000.");
            }
        }
        catch { }
    }

    private PlayerInfo? FindLeaderInMap(string leader)
    {
        try
        {
            List<PlayerInfo>? players = _bot.Map.Players;
            if (players is null)
                return null;
            return players.FirstOrDefault(p =>
                !string.IsNullOrWhiteSpace(p.Name) &&
                string.Equals(p.Name, leader, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }

    private static SkadiSlotRole ResolveEffectiveRole(SkadiAssistConfigPayload cfg)
    {
        if (cfg.SlotRole != SkadiSlotRole.Auto)
            return cfg.SlotRole;
        return cfg.Preset == SkadiAssistPreset.Leech
            ? SkadiSlotRole.Leech
            : SkadiSlotRole.DPS;
    }

    private static Monster? SelectTarget(List<Monster>? monsters, SkadiAssistPreset preset)
    {
        if (monsters is null || monsters.Count == 0)
            return null;

        IEnumerable<Monster> alive = monsters.Where(m => m.Alive && m.HP > 0);
        return alive.OrderByDescending(m => m.MaxHP).FirstOrDefault();
    }

    private bool ShouldSmartHeal(int thresholdPercent)
    {
        try
        {
            int hp = _bot.Player.Health;
            int maxHp = _bot.Player.MaxHealth;
            if (maxHp > 0 && (hp * 100 / maxHp) <= thresholdPercent)
                return true;

            List<PlayerInfo>? cellPlayers = _bot.Map.CellPlayers;
            if (cellPlayers is not null)
            {
                foreach (PlayerInfo p in cellPlayers)
                {
                    if (p.MaxHP > 0 && p.HP > 0 && (p.HP * 100 / p.MaxHP) <= thresholdPercent)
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

    private void EnsureAssistSkillRunning(SkadiAssistConfigPayload cfg, SkadiSlotRole role)
    {
        string desiredClass = !string.IsNullOrWhiteSpace(cfg.CustomClass)
            ? cfg.CustomClass.Trim()
            : string.Empty;

        if (string.IsNullOrWhiteSpace(desiredClass) && cfg.Maid.AutoClassFromCbo)
        {
            desiredClass = TryReadCboClass("SoloClass");
        }

        if (string.IsNullOrWhiteSpace(desiredClass))
        {
            desiredClass = _bot.Player.CurrentClass?.Name ?? string.Empty;
        }
        else
        {
            string current = _bot.Player.CurrentClass?.Name ?? string.Empty;
            if (!string.Equals(current, desiredClass, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    if (!_bot.Inventory.Contains(desiredClass))
                    {
                        _bot.Bank.Open();
                        Thread.Sleep(350);
                        if (_bot.Bank.Contains(desiredClass))
                            _bot.Bank.ToInventory(desiredClass);
                    }
                    if (_bot.Inventory.Contains(desiredClass))
                        _bot.Inventory.EquipItem(desiredClass);
                }
                catch { }
            }
        }

        ClassUseMode useMode = role == SkadiSlotRole.Heal
            ? ClassUseMode.Supp
            : ClassUseMode.Solo;

        string key = $"{desiredClass}|{useMode}|{cfg.CustomSkillPreset}";

        if (!_skillStartedByAssist || !string.Equals(_lastSkillKey, key, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (SkadiAuraSkillCatalog.TryResolveNamedPreset(cfg.CustomSkillPreset, out var namedPreset, out ClassUseMode? namedMode))
                {
                    if (namedMode.HasValue && !string.IsNullOrWhiteSpace(desiredClass))
                        _bot.Skills.StartAdvanced(desiredClass, autoEquip: false, useMode: namedMode.Value);
                    else
                        _bot.Skills.StartAdvanced(namedPreset.Skills, namedPreset.Timeout, namedPreset.UseMode);
                }
                else if (SkadiAuraSkillCatalog.TryGetOptimizedForClass(desiredClass, out var auraPreset))
                {
                    _bot.Skills.StartAdvanced(auraPreset.Skills, auraPreset.Timeout, auraPreset.UseMode);
                }
                else if (!string.IsNullOrWhiteSpace(desiredClass))
                {
                    _bot.Skills.StartAdvanced(desiredClass, autoEquip: false, useMode: useMode);
                }
                else
                {
                    _bot.Skills.StartAdvanced("1 | 2 | 3 | 4");
                }

                _lastSkillKey = key;
                _skillStartedByAssist = true;
                _skillPausedByAssist = false;
            }
            catch { }
        }
        else if (_skillPausedByAssist)
        {
            ResumeAssistSkill();
        }
    }

    private void PauseAssistSkill()
    {
        if (_skillStartedByAssist && !_skillPausedByAssist)
        {
            try
            {
                _bot.Skills.Pause();
                _skillPausedByAssist = true;
            }
            catch { }
        }
    }

    private void ResumeAssistSkill()
    {
        if (_skillStartedByAssist && _skillPausedByAssist)
        {
            try
            {
                _bot.Skills.Resume();
                _skillPausedByAssist = false;
            }
            catch { }
        }
    }

    private void StopAssistSkill()
    {
        if (_skillStartedByAssist)
        {
            try { _bot.Skills.Stop(); } catch { }
            _skillStartedByAssist = false;
            _skillPausedByAssist = false;
            _lastSkillKey = string.Empty;
        }
    }

    private void ApplyLootDropConfig()
    {
        if (!_assistEnabled || _scriptManager.ScriptRunning)
            return;

        SkadiAssistConfigPayload cfg;
        lock (_configLock) { cfg = _config; }

        try
        {
            string[] whitelist = SkadiLootQuestSettings.SplitCsv(cfg.LootQuest.DropWhitelistCsv);
            string[] blacklist = SkadiLootQuestSettings.SplitCsv(cfg.LootQuest.DropBlacklistCsv);

            bool acceptAll = cfg.LootQuest.AcceptAllDrops;
            bool acceptAc = cfg.LootQuest.AcceptACDrops;
            bool useWhitelist = cfg.LootQuest.EnableDropWhitelist && whitelist.Length > 0;
            bool useBlacklist = cfg.LootQuest.EnableDropBlacklist && blacklist.Length > 0;

            // Reject blacklisted drops first before AcceptAll/AcceptAC runs
            if (useBlacklist)
            {
                string[] current = _bot.Drops.CurrentDrops.ToArray();
                bool hasBlacklisted = current.Any(d =>
                    blacklist.Any(b => string.Equals(b, d, StringComparison.OrdinalIgnoreCase)));
                if (hasBlacklisted)
                {
                    string[] keep = current
                        .Where(d => !blacklist.Any(b => string.Equals(b, d, StringComparison.OrdinalIgnoreCase)))
                        .ToArray();
                    _bot.Drops.RejectExcept(keep);
                }
            }

            _bot.Options.AcceptAllDrops = acceptAll;
            _bot.Options.AcceptACDrops = acceptAc;

            if (useWhitelist && !acceptAll)
            {
                _bot.Drops.Clear();
                _bot.Drops.Add(whitelist);
                _bot.Drops.RejectElse = !acceptAc;
            }
            else
            {
                _bot.Drops.RejectElse = false;
            }

            if (acceptAll || acceptAc || useWhitelist)
            {
                _dropsManagedByAssist = true;
                if (!_bot.Drops.Enabled)
                    _bot.Drops.Start();
            }
            else if (_dropsManagedByAssist)
            {
                _dropsManagedByAssist = false;
                if (_bot.Drops.Enabled)
                    _bot.Drops.Stop();
            }
        }
        catch { }
    }

    private static string TryReadCboClass(string key)
    {
        try
        {
            string cboPath = Path.Combine(ClientFileSources.SkuaOptionsDIR, "CBO_Storage.txt");
            if (!File.Exists(cboPath))
                return string.Empty;

            foreach (string line in File.ReadLines(cboPath))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                int idx = line.IndexOf(':');
                if (idx <= 0) continue;
                string k = line[..idx].Trim();
                if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                {
                    string val = line[(idx + 1)..].Trim();
                    if (!string.IsNullOrWhiteSpace(val) && !val.Equals("Generic", StringComparison.OrdinalIgnoreCase))
                        return val;
                }
            }
        }
        catch { }
        return string.Empty;
    }

    public void Dispose()
    {
        _rawFlash.RawPacketReceived -= OnRawPacket;
        _assistEnabled = false;
        _counterActive = false;
        try { _bot.Combat.StopAttacking = false; } catch { }
        try { _loopCts?.Cancel(); } catch { }
        StopAssistSkill();
        try { _loopCts?.Dispose(); } catch { }
    }
}
#endif
