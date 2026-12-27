// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
using Skua.Core.Interfaces;
using Skua.Core.Models;
using Skua.Core.Models.Skills;

namespace Skua.Core.Scripts.Gbot;

/// <summary>
/// Lightweight pure-C# interpreter for <c>.gbot</c> files running directly over <see cref="IScriptInterface"/>.
/// Works identically for both Launcher (Metal/Abyssal) and SKADI (Raw TCP 0% GPU) without Roslyn compilation.
/// </summary>
public static class GbotRunner
{
    private const int MinLauncherBotDelayMs = 50;
    private const int MinRawTcpBotDelayMs = 200;
    private const int MinMapMoveGapMs = 600;
    private const int MinPacketGapMs = 1000;
    private const int MaxLoadBotDepth = 8;

    /// <summary>
    /// Executes a parsed <see cref="GbotConfig"/> until stopped, cancelled, or <c>CmdStop</c> is reached.
    /// </summary>
    public static void Run(
        GbotConfig rootConfig,
        string sourceFilePath,
        IScriptInterface bot,
        ILogService logger,
        ManualResetEventSlim pauseEvent,
        CancellationToken ct)
    {
        var vars = new GbotVars();
        var state = new RunnerState
        {
            Config = rootConfig,
            CurrentFilePath = sourceFilePath,
            IsRawTcp = IsRawTcpFlash(bot.Flash),
            HasExplicitUseSkill = rootConfig.Commands.Any(c => c.Kind is GbotCommandKind.UseSkill or GbotCommandKind.UseSkillSafe)
        };

        var savedOptions = CaptureOptions(bot.Options);

        try
        {
            logger.ScriptLog($"[Gbot] Started '{Path.GetFileName(sourceFilePath)}' ({rootConfig.Commands.Count} commands, {(state.IsRawTcp ? "SKADI Raw TCP" : "Launcher")}).");
            ApplyConfig(bot, state, logger);

            if (state.Config.Commands.Count == 0)
            {
                logger.ScriptLog("[Gbot] No commands in file; stopping.");
                return;
            }

            int idx = 0;
            int safetyIterations = 0;

            while (!ct.IsCancellationRequested && !bot.ShouldExit)
            {
                WaitIfPaused(pauseEvent, ct);
                if (ct.IsCancellationRequested || bot.ShouldExit)
                    break;

                if (state.Config.Commands.Count == 0)
                    break;

                if (idx < 0 || idx >= state.Config.Commands.Count)
                    idx = 0;

                // Handle death restart option
                if (state.Config.RestartUponDeath && bot.Player.MaxHealth > 0 && bot.Player.Health <= 0)
                {
                    logger.ScriptLog("[Gbot] Player died — waiting for respawn and restarting from index 0.");
                    WaitInterruptible(3000, pauseEvent, ct);
                    idx = 0;
                    continue;
                }

                GbotCommand cmd = state.Config.Commands[idx];
                int nextIdx = ExecuteCommand(bot, logger, state, vars, cmd, idx, pauseEvent, ct, out bool stopNow);
                if (stopNow)
                    break;

                idx = nextIdx;

                bool skipDelay = (state.Config.SkipDelayIndexIf &&
                    (cmd.Kind is GbotCommandKind.Statement or GbotCommandKind.Label or GbotCommandKind.Index or GbotCommandKind.Blank))
                    || cmd.Kind is GbotCommandKind.SetVar or GbotCommandKind.IntOp
                        or GbotCommandKind.Provoke or GbotCommandKind.ToggleProvoke
                        or GbotCommandKind.BotDelay or GbotCommandKind.SetFps or GbotCommandKind.ClearTemp;

                if (!skipDelay)
                {
                    int minDelay = state.IsRawTcp ? MinRawTcpBotDelayMs : MinLauncherBotDelayMs;
                    int stepDelay = Math.Max(minDelay, state.Config.BotDelay);
                    WaitInterruptible(stepDelay, pauseEvent, ct);
                    safetyIterations = 0;
                }
                else
                {
                    // Guard against tight label/if loops burning 100% CPU
                    if (++safetyIterations >= 32)
                    {
                        safetyIterations = 0;
                        WaitInterruptible(25, pauseEvent, ct);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal script stop
        }
        finally
        {
            try { bot.Skills.Stop(); } catch { }
            try { bot.Drops.Stop(); } catch { }
            try { bot.Quests.UnregisterAllQuests(); } catch { }
            RestoreOptions(bot.Options, savedOptions);
            logger.ScriptLog($"[Gbot] Stopped '{Path.GetFileName(state.CurrentFilePath)}'.");
        }
    }

    private static int ExecuteCommand(
        IScriptInterface bot,
        ILogService logger,
        RunnerState state,
        GbotVars vars,
        GbotCommand cmd,
        int idx,
        ManualResetEventSlim pauseEvent,
        CancellationToken ct,
        out bool stopNow)
    {
        stopNow = false;
        string player = bot.Player.Username ?? string.Empty;

        switch (cmd.Kind)
        {
            // --- Combat ---
            case GbotCommandKind.Kill:
            {
                string mon = vars.ResolveName(cmd.Monster, player);
                if (string.IsNullOrWhiteSpace(mon)) mon = "*";
                EnsureSkillsStarted(bot, state, logger);
                bot.Kill.Monster(mon, ct);
                if (cmd.KillDelayMs > 0)
                    WaitInterruptible(cmd.KillDelayMs, pauseEvent, ct);
                return idx + 1;
            }

            case GbotCommandKind.KillFor:
            {
                string mon = vars.ResolveName(cmd.Monster, player);
                if (string.IsNullOrWhiteSpace(mon)) mon = "*";
                string item = vars.ResolveName(cmd.ItemName, player);
                int qty = Math.Max(1, vars.ResolveInt(cmd.Quantity, player, 1));
                EnsureSkillsStarted(bot, state, logger);
                if (!string.IsNullOrWhiteSpace(item))
                {
                    if (!cmd.IsTempItem)
                        bot.Drops.Add(item);
                    bot.Kill.ForItem(mon, item, qty, cmd.IsTempItem);
                }
                else
                {
                    bot.Kill.Monster(mon, ct);
                }
                return idx + 1;
            }

            case GbotCommandKind.Hunt:
            {
                if (!string.IsNullOrWhiteSpace(cmd.MapName))
                {
                    string map = vars.Resolve(cmd.MapName, player);
                    string cell = vars.Resolve(cmd.Cell, player);
                    string pad = vars.Resolve(cmd.Pad, player);
                    if (!MapMatches(bot.Map.Name, map))
                    {
                        EnforceMapGap(state, pauseEvent, ct);
                        bot.Map.Join(map, string.IsNullOrWhiteSpace(cell) ? "Enter" : cell, string.IsNullOrWhiteSpace(pad) ? "Spawn" : pad, ignoreCheck: false, autoCorrect: false);
                    }
                }
                string mon = vars.ResolveName(cmd.Monster, player);
                if (string.IsNullOrWhiteSpace(mon)) mon = "*";
                string item = vars.ResolveName(cmd.ItemName, player);
                int qty = Math.Max(1, vars.ResolveInt(cmd.Quantity, player, 1));
                EnsureSkillsStarted(bot, state, logger);
                if (!string.IsNullOrWhiteSpace(item))
                {
                    if (!cmd.IsTempItem)
                        bot.Drops.Add(item);
                    bot.Hunt.ForItem(mon, item, qty, cmd.IsTempItem);
                }
                else
                {
                    bot.Hunt.Monster(mon, ct);
                }
                return idx + 1;
            }

            case GbotCommandKind.Attack:
            {
                string mon = vars.ResolveName(cmd.Monster, player);
                if (string.IsNullOrWhiteSpace(mon)) mon = "*";
                // Only start Skua's background skill timer when the .gbot does NOT manage its own
                // explicit CmdUseSkill rotation; otherwise background spam fights aura-gated skills.
                if (!state.HasExplicitUseSkill)
                    EnsureSkillsStarted(bot, state, logger);
                bot.Combat.Attack(mon);
                return idx + 1;
            }

            case GbotCommandKind.UseSkill:
            case GbotCommandKind.UseSkillSafe:
            {
                int skillIdx = vars.ResolveInt(cmd.SkillIndex, player, 1);
                if (cmd.Kind == GbotCommandKind.UseSkillSafe)
                {
                    int hpPct = bot.Player.MaxHealth > 0 ? (bot.Player.Health * 100 / bot.Player.MaxHealth) : 100;
                    int mpPct = bot.Player.MaxMana > 0 ? (bot.Player.Mana * 100 / bot.Player.MaxMana) : 100;
                    if (hpPct > cmd.SafeHealth && mpPct > cmd.SafeMana)
                        return idx + 1;
                }

                string mon = vars.ResolveName(cmd.Monster, player);
                if (string.IsNullOrWhiteSpace(mon)) mon = "*";
                bool needTarget = !bot.Player.HasTarget
                    || (mon != "*" && !string.Equals(bot.Player.Target?.Name?.Trim(), mon, StringComparison.OrdinalIgnoreCase));
                if (needTarget)
                    bot.Combat.Attack(mon);

                if (skillIdx >= 0 && skillIdx <= 5)
                {
                    if (cmd.UseSkillWait)
                    {
                        long deadline = Environment.TickCount64 + 1500;
                        while (!bot.Skills.CanUseSkill(skillIdx) && Environment.TickCount64 < deadline && !ct.IsCancellationRequested)
                            WaitInterruptible(60, pauseEvent, ct);
                    }
                    bot.Skills.UseSkill(skillIdx);
                }
                return idx + 1;
            }

            case GbotCommandKind.CancelAutoAttack:
                bot.Combat.CancelAutoAttack();
                return idx + 1;

            case GbotCommandKind.CancelTarget:
                bot.Combat.CancelTarget();
                return idx + 1;

            case GbotCommandKind.Rest:
                if (cmd.ExitCombat || state.Config.ExitCombatBeforeRest)
                    bot.Combat.Exit();
                bot.Player.Rest(cmd.FullRest);
                return idx + 1;

            case GbotCommandKind.SkillSet:
                state.ActiveSkillSet = vars.Resolve(cmd.SkillSetName, player);
                ConfigureSkills(bot, state, logger);
                return idx + 1;

            // --- Map ---
            case GbotCommandKind.Join:
            {
                string map = vars.Resolve(cmd.MapName, player);
                string cell = vars.Resolve(cmd.Cell, player);
                string pad = vars.Resolve(cmd.Pad, player);
                if (!string.IsNullOrWhiteSpace(map))
                {
                    EnforceMapGap(state, pauseEvent, ct);
                    bot.Map.Join(
                        map,
                        string.IsNullOrWhiteSpace(cell) ? "Enter" : cell,
                        string.IsNullOrWhiteSpace(pad) ? "Spawn" : pad,
                        ignoreCheck: false,
                        autoCorrect: false);
                }
                return idx + 1;
            }

            case GbotCommandKind.MoveToCell:
            {
                string cell = vars.Resolve(cmd.Cell, player);
                string pad = vars.Resolve(cmd.Pad, player);
                if (!string.IsNullOrWhiteSpace(cell))
                {
                    string targetPad = string.IsNullOrWhiteSpace(pad) ? "Spawn" : pad;
                    // Skip redundant jump if already standing in the exact target cell & pad
                    // (prevents Screen-1 skill-loop reload-cell flicker in bots like Grimskull_Trolling).
                    if (string.Equals(bot.Player.Cell, cell, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(bot.Player.Pad, targetPad, StringComparison.OrdinalIgnoreCase))
                    {
                        return idx + 1;
                    }
                    EnforceMapGap(state, pauseEvent, ct);
                    // Grimlite CmdMoveToCell performs a single moveToCell without Skua's autoCorrect
                    // timer (which otherwise keeps reloading/snapping back cells on custom pads or dungeons).
                    bot.Map.Jump(cell, targetPad, autoCorrect: false);
                }
                return idx + 1;
            }

            case GbotCommandKind.Walk:
                if (cmd.WalkToPoint)
                    bot.Player.WalkTo(cmd.X, cmd.Y, Math.Max(1, state.Config.WalkSpeed));
                return idx + 1;

            case GbotCommandKind.SetSpawn:
                bot.Player.SetSpawnPoint();
                return idx + 1;

            case GbotCommandKind.Yulgar:
                EnforceMapGap(state, pauseEvent, ct);
                bot.Map.Join("yulgar", "Enter", "Spawn");
                return idx + 1;

            case GbotCommandKind.GotoPlayer:
            {
                string target = vars.Resolve(cmd.PlayerName, player);
                if (!string.IsNullOrWhiteSpace(target))
                {
                    EnforceMapGap(state, pauseEvent, ct);
                    bot.Player.Goto(target);
                }
                return idx + 1;
            }

            // --- Item / Shop / Bank ---
            case GbotCommandKind.GetDrop:
            {
                string item = vars.ResolveName(cmd.ItemName, player);
                if (!string.IsNullOrWhiteSpace(item))
                {
                    bot.Drops.Add(item);
                    bot.Drops.Pickup(item);
                }
                return idx + 1;
            }

            case GbotCommandKind.LoadShop:
                if (cmd.ShopId > 0)
                    bot.Shops.Load(cmd.ShopId);
                return idx + 1;

            case GbotCommandKind.Buy:
            {
                int qty = Math.Max(1, vars.ResolveInt(cmd.Quantity, player, 1));
                string item = vars.ResolveName(cmd.ItemName, player);
                if (cmd.ShopId > 0)
                {
                    if (!string.IsNullOrWhiteSpace(item))
                        bot.Shops.EnsureLoadAndBuyItem(cmd.ShopId, item, qty);
                    else if (cmd.ItemId > 0)
                        bot.Shops.EnsureLoadAndBuyItem(cmd.ShopId, cmd.ItemId, cmd.ShopItemId, qty);
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(item))
                        bot.Shops.BuyItem(item, qty);
                    else if (cmd.ItemId > 0)
                        bot.Shops.BuyItem(cmd.ItemId, cmd.ShopItemId, qty);
                }
                return idx + 1;
            }

            case GbotCommandKind.Sell:
            {
                string item = vars.ResolveName(cmd.ItemName, player);
                if (!string.IsNullOrWhiteSpace(item))
                {
                    int sellQty = vars.ResolveInt(cmd.SellQuantity, player, -1);
                    if (sellQty > 0)
                        bot.Shops.SellItem(item, sellQty);
                    else
                        bot.Shops.SellItem(item);
                }
                return idx + 1;
            }

            case GbotCommandKind.Equip:
            {
                string item = vars.ResolveName(cmd.ItemName, player);
                if (cmd.EquipSafe && bot.Player.State == 2)
                {
                    // AQW rejects equip requests while in combat (State == 2).
                    // Exit combat first so Safe=true equip loops never spin forever.
                    bot.Combat.Exit();
                    long deadline = Environment.TickCount64 + 2500;
                    while (bot.Player.State == 2 && Environment.TickCount64 < deadline && !ct.IsCancellationRequested)
                        WaitInterruptible(120, pauseEvent, ct);
                }
                if (!string.IsNullOrWhiteSpace(item))
                {
                    if (!bot.Inventory.Contains(item) && bot.Bank.Contains(item))
                        bot.Bank.EnsureToInventory(item, loadBank: !bot.Bank.Loaded);
                    bot.Inventory.EquipItem(item);
                    long eqDeadline = Environment.TickCount64 + 1200;
                    while (!bot.Inventory.IsEquipped(item) && Environment.TickCount64 < eqDeadline && !ct.IsCancellationRequested)
                        WaitInterruptible(100, pauseEvent, ct);
                }
                else if (cmd.ItemId > 0)
                {
                    bot.Inventory.EquipItem(cmd.ItemId);
                }
                return idx + 1;
            }

            case GbotCommandKind.BankTransfer:
            {
                string item = vars.ResolveName(cmd.ItemName, player);
                if (!string.IsNullOrWhiteSpace(item))
                {
                    if (cmd.BankToInventory)
                        bot.Bank.EnsureToInventory(item, loadBank: !bot.Bank.Loaded);
                    else
                        bot.Inventory.EnsureToBank(item);
                }
                return idx + 1;
            }

            case GbotCommandKind.BankSwap:
            {
                string invItem = vars.ResolveName(cmd.BankSwapInvItem, player);
                string bankItem = vars.ResolveName(cmd.BankSwapBankItem, player);
                if (!string.IsNullOrWhiteSpace(invItem) && !string.IsNullOrWhiteSpace(bankItem))
                    bot.Bank.EnsureSwap(invItem, bankItem, loadBank: !bot.Bank.Loaded);
                return idx + 1;
            }

            case GbotCommandKind.MapItem:
                if (cmd.ItemId > 0)
                {
                    int qty = Math.Max(1, vars.ResolveInt(cmd.Quantity, player, 1));
                    EnforceMapGap(state, pauseEvent, ct);
                    bot.Map.GetMapItem(cmd.ItemId, qty);
                }
                return idx + 1;

            case GbotCommandKind.Whitelist:
            {
                string item = vars.ResolveName(cmd.ItemName, player);
                if (!string.IsNullOrWhiteSpace(item))
                {
                    if (cmd.WhitelistAdd)
                        bot.Drops.Add(item);
                    else
                        bot.Drops.Remove(item);
                }
                return idx + 1;
            }

            // --- Quest ---
            case GbotCommandKind.AcceptQuest:
            {
                int qid = cmd.QuestId > 0 ? cmd.QuestId : vars.ResolveInt(cmd.QuestIdExpr, player, 0);
                if (qid > 0)
                {
                    if (state.Config.ExitCombatBeforeQuest)
                        bot.Combat.Exit();
                    bot.Quests.EnsureAccept(qid);
                }
                return idx + 1;
            }

            case GbotCommandKind.CompleteQuest:
            {
                int qid = cmd.QuestId > 0 ? cmd.QuestId : vars.ResolveInt(cmd.QuestIdExpr, player, 0);
                int rewardId = cmd.RewardItemId ?? vars.ResolveInt(cmd.RewardItemIdExpr, player, -1);
                if (rewardId <= 0) rewardId = -1;
                if (qid > 0)
                {
                    if (cmd.CompleteInBlank || state.Config.ExitCombatBeforeQuest)
                        bot.Combat.Exit();

                    // Avoid nested retry storm (CompleteTry * QuestAcceptAndCompleteTries):
                    // call single Complete() per attempt, respecting Grimlite's CompleteTry & Delay.
                    int tries = Math.Clamp(cmd.CompleteTry, 1, 5);
                    for (int t = 0; t < tries && !ct.IsCancellationRequested; t++)
                    {
                        if (!bot.Quests.IsInProgress(qid))
                            break;
                        if (bot.Quests.Complete(qid, rewardId))
                            break;
                        int waitMs = cmd.DelayMs > 0 ? Math.Min(cmd.DelayMs, 2000) : 600;
                        WaitInterruptible(waitMs, pauseEvent, ct);
                    }
                    if (cmd.ReAcceptQuest && !ct.IsCancellationRequested)
                        bot.Quests.EnsureAccept(qid);
                }
                return idx + 1;
            }

            case GbotCommandKind.AddQuestList:
            {
                int qid = cmd.QuestId > 0 ? cmd.QuestId : vars.ResolveInt(cmd.QuestIdExpr, player, 0);
                if (qid > 0)
                {
                    if (cmd.RewardItemId is > 0)
                        bot.Quests.RegisterQuests((qid, cmd.RewardItemId.Value));
                    else
                        bot.Quests.RegisterQuests(qid);
                }
                return idx + 1;
            }

            case GbotCommandKind.RemoveQuestList:
            {
                int qid = cmd.QuestId > 0 ? cmd.QuestId : vars.ResolveInt(cmd.QuestIdExpr, player, 0);
                if (qid > 0)
                    bot.Quests.UnregisterQuests(qid);
                return idx + 1;
            }

            // --- Statements ---
            case GbotCommandKind.Statement:
            {
                bool result = GbotStatements.Evaluate(bot, vars, cmd.StatementName, cmd.Value1, cmd.Value2, out bool supported);
                if (!supported)
                {
                    LogUnsupportedOnce(state, logger, cmd.StatementName);
                    // Treat unsupported If condition as false (skip guarded next command)
                    // so we never accidentally execute a guarded CmdStop or wrong-branch CmdGotoLabel.
                    return idx + 2;
                }
                return result ? idx + 1 : idx + 2;
            }

            // --- Misc ---
            case GbotCommandKind.Label:
            case GbotCommandKind.Blank:
                return idx + 1;

            case GbotCommandKind.GotoLabel:
            {
                string targetLabel = vars.Resolve(cmd.Label, player);
                int found = FindLabelIndex(state.Config.Commands, targetLabel);
                if (found >= 0)
                    return found;
                logger.ScriptLog($"[Gbot] Label not found: '{targetLabel}' (continuing).");
                return idx + 1;
            }

            case GbotCommandKind.Index:
            {
                int delta = Math.Max(1, cmd.IndexDelta);
                int target = cmd.IndexUp ? idx - delta : idx + delta;
                if (target < 0) target = 0;
                if (target >= state.Config.Commands.Count) target = 0;
                return target;
            }

            case GbotCommandKind.Delay:
                if (cmd.DelayMs > 0)
                    WaitInterruptible(cmd.DelayMs, pauseEvent, ct);
                return idx + 1;

            case GbotCommandKind.Packet:
            {
                string pkt = vars.Resolve(cmd.PacketText, player);
                if (!string.IsNullOrWhiteSpace(pkt))
                {
                    if (cmd.IsClientPacket)
                    {
                        bot.Send.ClientPacket(pkt);
                        if (cmd.DelayMs > 0)
                            WaitInterruptible(Math.Min(cmd.DelayMs, 250), pauseEvent, ct);
                    }
                    else if (pkt.Contains("%xt%zm%loadBank%", StringComparison.OrdinalIgnoreCase))
                    {
                        // Rewrite hardcoded Grimlite room-ID loadBank packets to Skua's native Bank.Load()
                        // (skip redundant HTTP reload if bank is already loaded in this session).
                        if (!bot.Bank.Loaded)
                        {
                            EnforcePacketGap(state, pauseEvent, ct);
                            bot.Bank.Load(waitForLoad: true);
                        }
                    }
                    else
                    {
                        string serverPkt = RewritePacketRoomId(pkt, bot.Map.RoomID);
                        int times = Math.Clamp(cmd.PacketSpamTimes, 1, 10);
                        int postWaitMs = times > 1 ? Math.Max(MinPacketGapMs, cmd.DelayMs) : Math.Max(0, cmd.DelayMs);
                        for (int n = 0; n < times && !ct.IsCancellationRequested; n++)
                        {
                            EnforcePacketGap(state, pauseEvent, ct);
                            bot.Send.Packet(serverPkt);
                            if (postWaitMs > 0)
                                WaitInterruptible(postWaitMs, pauseEvent, ct);
                        }
                    }
                }
                return idx + 1;
            }

            case GbotCommandKind.Provoke:
                bot.Options.AggroMonsters = cmd.ProvokeSet;
                return idx + 1;

            case GbotCommandKind.ToggleProvoke:
                bot.Options.AggroMonsters = !bot.Options.AggroMonsters;
                return idx + 1;

            case GbotCommandKind.BotDelay:
                state.Config.BotDelay = Math.Max(0, cmd.DelayMs);
                return idx + 1;

            case GbotCommandKind.SetFps:
                if (!state.IsRawTcp && cmd.Fps > 0)
                    bot.Options.SetFPS = Math.Clamp(cmd.Fps, 10, 60);
                return idx + 1;

            case GbotCommandKind.ClearTemp:
                // Grimlite client-side temp UI cleanup; no-op on Skua.
                return idx + 1;

            case GbotCommandKind.SetVar:
                if (!string.IsNullOrWhiteSpace(cmd.VarName))
                    vars.Strings[cmd.VarName] = vars.Resolve(cmd.VarValue, player);
                return idx + 1;

            case GbotCommandKind.IntOp:
            {
                if (!string.IsNullOrWhiteSpace(cmd.VarName))
                {
                    int delta = vars.ResolveInt(cmd.VarValue, player, 0);
                    vars.Ints.TryGetValue(cmd.VarName, out int cur);
                    vars.Ints[cmd.VarName] = cmd.IntOperator.ToLowerInvariant() switch
                    {
                        "increase" or "add" or "plus" => cur + delta,
                        "decrease" or "subtract" or "minus" => cur - delta,
                        _ => delta
                    };
                }
                return idx + 1;
            }

            case GbotCommandKind.Log:
                logger.ScriptLog($"[Gbot] {vars.Resolve(cmd.LogText, player)}");
                return idx + 1;

            case GbotCommandKind.Stop:
                logger.ScriptLog($"[Gbot] Reached CmdStop at command #{idx}.");
                stopNow = true;
                return idx;

            case GbotCommandKind.Logout:
                bot.Send.Packet("%xt%zm%logout%1%");
                stopNow = true;
                return idx;

            case GbotCommandKind.LoadBot:
            {
                if (state.LoadBotDepth >= MaxLoadBotDepth)
                {
                    logger.ScriptLog($"[Gbot] Blocked LoadBot: exceeded max chain depth ({MaxLoadBotDepth}).");
                    return idx + 1;
                }
                string requested = vars.Resolve(cmd.BotPath, player);
                if (!TryResolveSafeGbotPath(requested, state.CurrentFilePath, out string? safePath))
                {
                    logger.ScriptLog($"[Gbot] Blocked LoadBot outside scripts directory: '{requested}'.");
                    return idx + 1;
                }
                try
                {
                    GbotConfig nextCfg = GbotParser.Parse(File.ReadAllText(safePath!));
                    state.Config = nextCfg;
                    state.CurrentFilePath = safePath!;
                    state.LoadBotDepth++;
                    state.SkillsStarted = false;
                    state.HasExplicitUseSkill = nextCfg.Commands.Any(c => c.Kind is GbotCommandKind.UseSkill or GbotCommandKind.UseSkillSafe);
                    ApplyConfig(bot, state, logger);
                    logger.ScriptLog($"[Gbot] Loaded chained bot '{Path.GetFileName(safePath!)}' ({nextCfg.Commands.Count} commands).");
                    return 0;
                }
                catch (Exception ex)
                {
                    logger.ScriptLog($"[Gbot] Failed to load chained bot '{requested}': {ex.Message}");
                    return idx + 1;
                }
            }

            case GbotCommandKind.Unsupported:
            default:
                LogUnsupportedOnce(state, logger, cmd.RawType);
                return idx + 1;
        }
    }

    private static void ApplyConfig(IScriptInterface bot, RunnerState state, ILogService logger)
    {
        GbotConfig cfg = state.Config;

        bot.Options.InfiniteRange = cfg.InfiniteAttackRange;
        bot.Options.AggroMonsters = cfg.ProvokeMonsters;
        bot.Options.Magnetise = cfg.EnemyMagnet;
        bot.Options.AutoRelogin = cfg.AutoRelogin;
        bot.Options.AutoReloginAny = cfg.AutoReloginAny;
        bot.Options.RetryRelogin = cfg.RelogRetryUponFailure;
        if (!string.IsNullOrWhiteSpace(cfg.Server))
            bot.Options.ReloginServer = cfg.Server;
        if (cfg.RelogDelay > 0)
            bot.Options.ReloginTryDelay = cfg.RelogDelay;
        if (cfg.WalkSpeedEnabled && cfg.WalkSpeed > 0)
            bot.Options.WalkSpeed = cfg.WalkSpeed;

        // Skip Flash-only GPU/render toggles on SKADI Raw TCP (already 0% GPU)
        if (!state.IsRawTcp)
        {
            if (cfg.LagKiller) bot.Options.LagKiller = true;
            if (cfg.HidePlayers) bot.Options.HidePlayers = true;
            if (cfg.DisableAnimations) bot.Options.DisableFX = true;
            if (cfg.SkipCutscenes) bot.Options.SkipCutscenes = true;
        }

        bot.Combat.EnableCounterHandler = cfg.AntiCounter;

        // Drops
        bot.Options.AcceptAllDrops = cfg.EnablePickupAll;
        bot.Options.AcceptACDrops = cfg.EnablePickupAcTagged;
        bot.Drops.RejectElse = cfg.EnableRejection;
        if (cfg.Drops.Count > 0)
            bot.Drops.Add(cfg.Drops.ToArray());
        if (cfg.EnablePickup || cfg.EnablePickupAll || cfg.EnablePickupAcTagged || cfg.EnableRejection || cfg.Drops.Count > 0)
            bot.Drops.Start();

        // Auto-registered Quests
        if (cfg.Quests.Count > 0)
        {
            foreach (GbotQuest q in cfg.Quests)
            {
                if (q.ItemId is > 0)
                    bot.Quests.RegisterQuests((q.Id, q.ItemId.Value));
                else
                    bot.Quests.RegisterQuests(q.Id);
            }
        }

        // Pre-configure skills (started lazily on first combat command)
        ConfigureSkills(bot, state, logger);
    }

    private static void ConfigureSkills(IScriptInterface bot, RunnerState state, ILogService logger)
    {
        GbotConfig cfg = state.Config;
        bot.Skills.SkillInterval = Math.Max(400, cfg.SkillDelay);

        List<string> sequence = BuildSkillSequence(cfg.Skills, state.ActiveSkillSet);
        if (sequence.Count > 0)
        {
            string pattern = string.Join(" | ", sequence);
            bot.Skills.LoadAdvanced(pattern, -1, SkillUseMode.UseIfAvailable);
            return;
        }

        // Smart Skill Fallback: use MacSkua/SKADI's built-in advanced class skill profile when .gbot has no Skills list
        string? className = bot.Player.CurrentClass?.Name;
        if (!string.IsNullOrWhiteSpace(className))
        {
            try
            {
                bot.Skills.LoadAdvanced(className, autoEquip: false);
                logger.ScriptLog($"[Gbot] No custom Skills in file — using MacSkua skill profile for '{className}'.");
                return;
            }
            catch { }
        }

        bot.Skills.LoadAdvanced("1 | 2 | 3 | 4", -1, SkillUseMode.UseIfAvailable);
    }

    private static void EnsureSkillsStarted(IScriptInterface bot, RunnerState state, ILogService logger)
    {
        if (state.SkillsStarted && bot.Skills.TimerRunning)
            return;
        if (!state.SkillsStarted)
            ConfigureSkills(bot, state, logger);
        bot.Skills.Start();
        state.SkillsStarted = true;
    }

    private static List<string> BuildSkillSequence(List<GbotSkill> skills, string activeSkillSet)
    {
        var result = new List<string>();
        if (skills.Count == 0)
            return result;

        bool hasSets = skills.Any(s => s.Type == 2);
        bool inTargetSet = !hasSets || string.IsNullOrWhiteSpace(activeSkillSet);

        foreach (GbotSkill s in skills)
        {
            if (s.Type == 2)
            {
                if (!string.IsNullOrWhiteSpace(activeSkillSet))
                {
                    string setLabel = s.Text.Trim().TrimStart('[').TrimEnd(']').Trim();
                    inTargetSet = string.Equals(setLabel, activeSkillSet.Trim(), StringComparison.OrdinalIgnoreCase);
                }
                else
                {
                    // Take first skill set by default if no CmdSkillSet selected yet
                    inTargetSet = result.Count == 0;
                }
                continue;
            }

            if (!inTargetSet)
                continue;

            string idxStr = s.Index.Trim();
            if (int.TryParse(idxStr, out int slot) && slot >= 1 && slot <= 5)
            {
                if (s.Type == 1)
                    result.Add(s.SafeMp ? $"{slot}M<{s.SafeHealth}" : $"{slot}H<{s.SafeHealth}");
                else
                    result.Add(idxStr);
            }
        }

        return result;
    }

    /// <summary>
    /// Validates that a chained <c>CmdLoadBot</c> target resolves to a <c>.gbot</c> file strictly
    /// inside <see cref="ClientFileSources.SkuaScriptsDIR"/> or the current bot's directory.
    /// </summary>
    public static bool TryResolveSafeGbotPath(string requestedPath, string currentFilePath, out string? fullPath)
    {
        fullPath = null;
        if (string.IsNullOrWhiteSpace(requestedPath))
            return false;

        string scriptsRoot = Path.GetFullPath(ClientFileSources.SkuaScriptsDIR);
        string currentDir = !string.IsNullOrWhiteSpace(currentFilePath)
            ? Path.GetFullPath(Path.GetDirectoryName(currentFilePath) ?? scriptsRoot)
            : scriptsRoot;

        string candidate = Path.IsPathRooted(requestedPath)
            ? Path.GetFullPath(requestedPath)
            : Path.GetFullPath(Path.Combine(currentDir, requestedPath));

        if (!candidate.EndsWith(".gbot", StringComparison.OrdinalIgnoreCase))
            return false;

        bool insideScripts = IsPathWithinRoot(candidate, scriptsRoot);
        bool insideCurrent = IsPathWithinRoot(candidate, currentDir);
        if (!insideScripts && !insideCurrent)
            return false;

        if (!File.Exists(candidate))
            return false;

        fullPath = candidate;
        return true;
    }

    private static bool IsPathWithinRoot(string path, string root)
    {
        string normalizedRoot = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        return path.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static int FindLabelIndex(List<GbotCommand> commands, string label)
    {
        for (int i = 0; i < commands.Count; i++)
        {
            if (commands[i].Kind == GbotCommandKind.Label &&
                string.Equals(commands[i].Label, label, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return -1;
    }

    private static bool MapMatches(string? current, string target)
    {
        if (string.IsNullOrWhiteSpace(current) || string.IsNullOrWhiteSpace(target))
            return false;
        string clean = target.Split('-')[0].Trim();
        return string.Equals(current.Trim(), clean, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Replaces hardcoded stale room IDs in Grimlite <c>%xt%zm%&lt;cmd&gt;%&lt;roomId&gt;%...</c> server packets
    /// (e.g. <c>dungeonQueue</c>, <c>acceptQuest</c>, <c>getDrop</c>, <c>tryQuestComplete</c>) with the live
    /// <paramref name="liveRoomId"/>, matching Grimlite Li's <c>SendServer</c> behavior.
    /// Keeps <c>gar</c> and <c>restRequest</c> untouched (AQW protocol always uses <c>1</c> for those).
    /// </summary>
    public static string RewritePacketRoomId(string packet, int liveRoomId)
    {
        if (liveRoomId <= 0 || string.IsNullOrWhiteSpace(packet) || !packet.StartsWith("%xt%zm%", StringComparison.OrdinalIgnoreCase))
            return packet;

        // Format: "" | "xt" | "zm" | "<action>" | "<roomId>" | ...
        string[] parts = packet.Split('%');
        if (parts.Length < 6)
            return packet;

        string action = parts[3];
        if (action.Equals("gar", StringComparison.OrdinalIgnoreCase)
            || action.Equals("restRequest", StringComparison.OrdinalIgnoreCase))
        {
            return packet;
        }

        if (int.TryParse(parts[4], out _))
        {
            parts[4] = liveRoomId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return string.Join('%', parts);
        }

        return packet;
    }

    private static bool IsRawTcpFlash(IFlashUtil? flash) =>
        flash is not null && flash.GetType().Name.Contains("RawTcp", StringComparison.OrdinalIgnoreCase);

    private static void EnforceMapGap(RunnerState state, ManualResetEventSlim pauseEvent, CancellationToken ct)
    {
        long now = Environment.TickCount64;
        long elapsed = now - state.LastMapMoveTick;
        if (state.LastMapMoveTick > 0 && elapsed < MinMapMoveGapMs)
            WaitInterruptible((int)(MinMapMoveGapMs - elapsed), pauseEvent, ct);
        state.LastMapMoveTick = Environment.TickCount64;
    }

    private static void EnforcePacketGap(RunnerState state, ManualResetEventSlim pauseEvent, CancellationToken ct)
    {
        long now = Environment.TickCount64;
        long elapsed = now - state.LastPacketTick;
        if (state.LastPacketTick > 0 && elapsed < MinPacketGapMs)
            WaitInterruptible((int)(MinPacketGapMs - elapsed), pauseEvent, ct);
        state.LastPacketTick = Environment.TickCount64;
    }

    private static void WaitIfPaused(ManualResetEventSlim pauseEvent, CancellationToken ct)
    {
        if (!pauseEvent.IsSet)
            pauseEvent.Wait(ct);
    }

    private static void WaitInterruptible(int ms, ManualResetEventSlim pauseEvent, CancellationToken ct)
    {
        int remaining = Math.Max(0, ms);
        while (remaining > 0)
        {
            ct.ThrowIfCancellationRequested();
            if (!pauseEvent.IsSet)
                pauseEvent.Wait(ct);
            int step = Math.Min(remaining, 100);
            ct.WaitHandle.WaitOne(step);
            remaining -= step;
        }
    }

    private static void LogUnsupportedOnce(RunnerState state, ILogService logger, string rawType)
    {
        string key = string.IsNullOrWhiteSpace(rawType) ? "(unknown)" : rawType;
        if (state.LoggedUnsupported.Add(key))
            logger.ScriptLog($"[Gbot] Skipping unsupported command '{key}'.");
    }

    private static SavedOptionsSnapshot CaptureOptions(IScriptOption opts) => new()
    {
        InfiniteRange = opts.InfiniteRange,
        AggroMonsters = opts.AggroMonsters,
        Magnetise = opts.Magnetise,
        AutoRelogin = opts.AutoRelogin,
        AutoReloginAny = opts.AutoReloginAny,
        AcceptAllDrops = opts.AcceptAllDrops,
        AcceptACDrops = opts.AcceptACDrops
    };

    private static void RestoreOptions(IScriptOption opts, SavedOptionsSnapshot snap)
    {
        try
        {
            opts.InfiniteRange = snap.InfiniteRange;
            opts.AggroMonsters = snap.AggroMonsters;
            opts.Magnetise = snap.Magnetise;
            opts.AutoRelogin = snap.AutoRelogin;
            opts.AutoReloginAny = snap.AutoReloginAny;
            opts.AcceptAllDrops = snap.AcceptAllDrops;
            opts.AcceptACDrops = snap.AcceptACDrops;
        }
        catch { }
    }

    private sealed class RunnerState
    {
        public required GbotConfig Config { get; set; }
        public required string CurrentFilePath { get; set; }
        public bool IsRawTcp { get; init; }
        public bool HasExplicitUseSkill { get; set; }
        public bool SkillsStarted { get; set; }
        public string ActiveSkillSet { get; set; } = string.Empty;
        public long LastMapMoveTick { get; set; }
        public long LastPacketTick { get; set; }
        public int LoadBotDepth { get; set; }
        public HashSet<string> LoggedUnsupported { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class SavedOptionsSnapshot
    {
        public bool InfiniteRange { get; init; }
        public bool AggroMonsters { get; init; }
        public bool Magnetise { get; init; }
        public bool AutoRelogin { get; init; }
        public bool AutoReloginAny { get; init; }
        public bool AcceptAllDrops { get; init; }
        public bool AcceptACDrops { get; init; }
    }
}
