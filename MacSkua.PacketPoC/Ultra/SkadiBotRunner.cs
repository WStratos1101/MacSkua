// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using MacSkua.PacketPoC.Actions;
using MacSkua.PacketPoC.Protocol;
using MacSkua.PacketPoC.Skills;
using MacSkua.PacketPoC.State;

namespace MacSkua.PacketPoC.Ultra;

/// <summary>
/// Universal system-level multi-account Ultra &amp; ChallengeBoss Bot runner for SKADI Raw TCP accounts.
/// Driven dynamically by <see cref="SkuaBotProfile"/> parsed from ANY Skua .cs script (Ultras v1, Ultrasv2,
/// Ultrasv3, ChallengeBosses, Ultrav4):
/// 1. Stay in safe room (never jump into boss room prematurely).
/// 2. Run universal ClassSync (compatible with both 2-phase EquipClassSync and 1-phase CustomClassSync) -> equip assigned class.
/// 3. Equip tactical scroll (Scroll of Enrage / Scroll of Decay) if role requires it.
/// 4. If script uses Pre-Join WaitForArmy (v3/v4), complete Phase 1 WaitForArmy in safe room first.
/// 5. Discover Launcher's exact locked room (e.g. ultraspeaker-98745, ultradage-54321) -> direct tfer (never /goto, never -9999).
/// 6. Auto-jump to boss cell (ChooseBestCell) and complete WaitForArmy inside boss room.
/// 7. Execute mechanic-aware combat (UltraSpeaker turn/timer taunt + zone walk, UltraDage zone/decay, Counter-Attack guard, skills).
/// </summary>
public sealed class SkadiBotRunner
{
    public async Task RunBotAsync(
        SkuaBotProfile profile,
        GameState state,
        AqwActions actions,
        SmartFoxClient sfs,
        SkuaSyncCoordinator sync,
        int fallbackArmySize,
        Func<string, string?>? launcherMapProvider,
        SkillPreset? skillPreset,
        Action<string> log,
        DateTimeOffset endAt,
        CancellationToken ct)
    {
        int armySize = Math.Max(2, profile.ScriptArmySize ?? fallbackArmySize);

        log($"[Bot] {profile.ScriptName} | army={armySize} | classSync={profile.ClassSyncFile ?? "none"} | waitSync={profile.WaitSyncFile ?? "none"} (preJoin={profile.HasPreJoinWait}) | map={profile.TargetMap}");

        // Step 1: Universal Class Sync (v1/v2 EquipClassSync & v3/v4 CustomClassSync)
        string? assignedClass = null;
        if (!string.IsNullOrWhiteSpace(profile.ClassSyncFile))
        {
            // Lazily load Bank ONLY if any required class isn't already in Inventory
            if (profile.ClassSlots.Length > 0 && !state.BankLoaded)
            {
                bool missingFromInv;
                lock (state.SyncRoot)
                {
                    missingFromInv = profile.ClassSlots.SelectMany(s => s).Distinct(StringComparer.OrdinalIgnoreCase)
                        .Any(reqCls => !state.Inventory.Values.Any(i => i.Name.Equals(reqCls, StringComparison.OrdinalIgnoreCase)));
                }
                if (missingFromInv)
                {
                    if (await actions.LoadBankAsync(ct).ConfigureAwait(false))
                        log("[Bot] Loaded Bank to check missing Ultra classes.");
                }
            }

            assignedClass = await sync.RunClassSyncAsync(
                state,
                profile.ClassSlots,
                armySize,
                profile.ClassSyncFile,
                profile.AllowDuplicateClasses,
                profile.PreferredAssignments,
                log,
                ct).ConfigureAwait(false);
        }

        string myClass = SkuaSyncCoordinator.GetRealEquippedClass(state, assignedClass);

        // Step 2: Equip assigned class
        if (!string.IsNullOrWhiteSpace(assignedClass))
        {
            bool equipped = await actions.EquipClassByNameAsync(assignedClass, ct).ConfigureAwait(false);
            log(equipped
                ? $"[Bot] Equipped assigned class: {assignedClass}"
                : $"[Bot] Warning: '{assignedClass}' not found in inventory; continuing with '{myClass}'.");
            await Task.Delay(800, ct).ConfigureAwait(false);
        }

        // Determine tactical role from script profile
        bool isTaunter = profile.TauntClasses.Any(c => c.Equals(myClass, StringComparison.OrdinalIgnoreCase));
        bool isDecayer = profile.DecayClasses.Any(c => c.Equals(myClass, StringComparison.OrdinalIgnoreCase));

        int myTruthIndex = -1;
        bool isListenTaunter = false;
        double timerTauntOffsetSec = -1;

        if (profile.Mechanic == BotMechanicKind.UltraSpeaker)
        {
            if (profile.UsesTimerTaunt && profile.TauntClasses.Count > 0)
            {
                // Ultrasv2 timer-based corner taunt: Taunter1=0s, Taunter2=4s, Taunter3=8s (every 12s)
                int idx = profile.TauntClasses.FindIndex(c => c.Equals(myClass, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0)
                {
                    timerTauntOffsetSec = idx * 4.0;
                    isTaunter = true;
                }
            }
            else
            {
                // Ultrasv3 / Ultrav4 listen + 3-truth turn taunt
                isListenTaunter = myClass.Equals("ArchPaladin", StringComparison.OrdinalIgnoreCase);
                myTruthIndex = myClass switch
                {
                    var c when c.Equals("Lord of Order", StringComparison.OrdinalIgnoreCase) => 0,
                    var c when c.Equals("StoneCrusher", StringComparison.OrdinalIgnoreCase) => 1,
                    var c when c.Equals("Verus DoomKnight", StringComparison.OrdinalIgnoreCase) => 2,
                    _ => -1
                };
                if (isListenTaunter || myTruthIndex >= 0)
                    isTaunter = true;
            }
        }

        string roleLabel = isListenTaunter ? "ListenTaunter"
            : myTruthIndex >= 0 ? $"TruthTaunter{myTruthIndex + 1}"
            : timerTauntOffsetSec >= 0 ? $"TimerTaunter({timerTauntOffsetSec:0}s)"
            : isDecayer ? "Decayer"
            : isTaunter ? "Taunter"
            : "DPS/Support";
        log($"[Bot] Role = {roleLabel} ({myClass})");

        // Step 3: If script has Pre-Join WaitForArmy (v3/v4 pattern), complete Phase 1 in safe room first!
        if (!string.IsNullOrWhiteSpace(profile.WaitSyncFile) && profile.HasPreJoinWait)
        {
            bool phase1Ok = await sync.RunWaitForArmyAsync(state, myClass, armySize, profile.WaitSyncFile, log, ct).ConfigureAwait(false);
            if (!phase1Ok || ct.IsCancellationRequested)
            {
                log("[Bot] WaitForArmy Phase 1 did not complete; stopping.");
                return;
            }
        }

        // Accept Ultra boss quest(s) if declared in script
        foreach (int qid in profile.QuestIds)
        {
            await actions.AcceptQuestAsync(qid, ct).ConfigureAwait(false);
            log($"[Bot] Accepted quest {qid}.");
        }

        // Drink recommended Tonic + Elixir (and Slot 3 Potion for non-taunters/non-decayers) via real AQW geia packet
        await UseRecommendedPotionsAsync(profile, myClass, skipThird: isTaunter || isDecayer, state, actions, log, ct).ConfigureAwait(false);

        // Equip tactical scroll (Scroll of Enrage / Scroll of Decay) into slot 5 (i1) via real AQW geia packet!
        if (isDecayer)
        {
            bool decayEq = await actions.EquipUsableItemAsync("Scroll of Decay", ct).ConfigureAwait(false);
            log(decayEq
                ? "[Bot] Equipped Scroll of Decay into i1 (geia)."
                : "[Bot] Warning: Scroll of Decay not found in Inventory/Bank.");
        }
        else if (isTaunter)
        {
            bool enrageEq = await actions.EquipUsableItemAsync("Scroll of Enrage", ct).ConfigureAwait(false);
            log(enrageEq
                ? "[Bot] Equipped Scroll of Enrage into i1 (geia)."
                : "[Bot] Warning: Scroll of Enrage not found in Inventory/Bank.");
        }

        // Step 4: Discover Launcher's exact room (e.g. "ultraspeaker-98745", "ultradage-54321") -> direct tfer!
        string? exactBossRoom = null;
        if (!string.IsNullOrWhiteSpace(profile.TargetMap))
        {
            string targetPrefix = profile.TargetMap + "-";
            DateTimeOffset roomWaitDeadline = DateTimeOffset.UtcNow.AddSeconds(90);
            log($"[Bot] Waiting for Launcher tab to enter {profile.TargetMap} room...");
            while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < roomWaitDeadline)
            {
                string? fullMap = launcherMapProvider?.Invoke($"map:{profile.TargetMap}");
                if (string.IsNullOrWhiteSpace(fullMap) || !fullMap.StartsWith(targetPrefix, StringComparison.OrdinalIgnoreCase))
                    fullMap = launcherMapProvider?.Invoke(string.Empty);

                if (!string.IsNullOrWhiteSpace(fullMap) &&
                    fullMap.StartsWith(targetPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    exactBossRoom = fullMap.Trim();
                    break;
                }
                await Task.Delay(250, ct).ConfigureAwait(false);
            }

            if (string.IsNullOrWhiteSpace(exactBossRoom))
            {
                log($"[Bot] Could not detect Launcher's {profile.TargetMap} room number; refusing to jump into wrong room (-9999).");
                return;
            }

            log($"[Bot] Joining exact room: {exactBossRoom} ({profile.DefaultCell}/{profile.DefaultPad})...");
            bool joined = await actions.JoinAndWaitAsync(exactBossRoom, profile.DefaultCell, profile.DefaultPad, log, ct).ConfigureAwait(false);
            if (!joined)
            {
                log($"[Bot] Warning: did not confirm moveToArea for {exactBossRoom}.");
            }

            // Auto ChooseBestCell: inspect loaded monsters in state to jump to the boss's actual cell
            string bestCell = ResolveBossCell(state, profile);
            if (!string.IsNullOrWhiteSpace(bestCell) && !bestCell.Equals(state.Cell, StringComparison.OrdinalIgnoreCase))
            {
                string pad = bestCell.Equals("Boss", StringComparison.OrdinalIgnoreCase) ? "Left" : "Left";
                log($"[Bot] ChooseBestCell -> {bestCell}/{pad}");
                await actions.JumpCellAsync(bestCell, pad, ct).ConfigureAwait(false);
                await Task.Delay(350, ct).ConfigureAwait(false);
            }
        }

        // Step 5: Post-Join WaitForArmy inside boss room (Phase 2 for v3/v4, single WaitForArmy for v1/v2)
        if (!string.IsNullOrWhiteSpace(profile.WaitSyncFile))
        {
            bool waitOk = await sync.RunWaitForArmyAsync(state, myClass, armySize, profile.WaitSyncFile, log, ct).ConfigureAwait(false);
            if (!waitOk || ct.IsCancellationRequested)
            {
                log("[Bot] Post-join WaitForArmy did not complete; stopping.");
                return;
            }
        }

        // Pre-seed completion sync entry if the script tracks completion
        if (!string.IsNullOrWhiteSpace(profile.CompletionSyncFile))
        {
            sync.WriteCompletionEntry(profile.CompletionSyncFile, state.Username, myClass, completed: false);
        }

        // Step 6: Mechanic-aware combat loop
        string truthTurnFile = profile.TruthTurnSyncFile ?? "UltraSpeakerTruthTurn.sync";
        string listenTurnFile = profile.ListenTurnSyncFile ?? "UltraSpeakerListenTurn.sync";

        int myTaunterSlotIdx = profile.TauntClasses.FindIndex(c => c.Equals(myClass, StringComparison.OrdinalIgnoreCase));
        double nonSpeakerTauntInterval = profile.TauntClasses.Count >= 3 ? 12.0 : 11.0;
        double nonSpeakerTauntOffset = myTaunterSlotIdx >= 0
            ? (profile.TauntClasses.Count >= 3 ? myTaunterSlotIdx * 4.0 : myTaunterSlotIdx * 5.5)
            : 0.0;

        int truthTurn = 0;
        int listenTurn = 0;
        bool pendingTaunt = false;
        bool pendingZoneWalk = false;
        DateTimeOffset counterAttackUntilUtc = DateTimeOffset.MinValue;
        string lastZone = string.Empty;
        bool wasAlive = true;
        DateTimeOffset deadSinceUtc = DateTimeOffset.MinValue;
        DateTimeOffset lastRespawnSentUtc = DateTimeOffset.MinValue;
        DateTimeOffset fightStartUtc = DateTimeOffset.UtcNow;
        DateTimeOffset lastTimerTauntUtc = DateTimeOffset.MinValue;
        DateTimeOffset lastDecayUtc = DateTimeOffset.MinValue;
        int[] defaultRotation = [1, 2, 3, 4, 0];
        int rotIdx = 0;

        void OnCombat(CombatEvent evt)
        {
            if (evt.Kind == "zone" && !string.IsNullOrWhiteSpace(evt.Zone))
            {
                lastZone = evt.Zone;
                pendingZoneWalk = true;
            }
            else if (evt.Kind is "anim" or "warning")
            {
                if (evt.Text.Contains("Counter Attack", StringComparison.OrdinalIgnoreCase) ||
                    evt.Text.Contains("prepares a counter", StringComparison.OrdinalIgnoreCase))
                {
                    counterAttackUntilUtc = DateTimeOffset.UtcNow.AddSeconds(6);
                }
                else if (evt.Text.Contains("counter attack fades", StringComparison.OrdinalIgnoreCase) ||
                         evt.Text.Contains("lowers its guard", StringComparison.OrdinalIgnoreCase))
                {
                    counterAttackUntilUtc = DateTimeOffset.MinValue;
                }

                if (profile.Mechanic == BotMechanicKind.UltraSpeaker && !profile.UsesTimerTaunt)
                {
                    if (evt.Text.Contains("You shall listen.", StringComparison.OrdinalIgnoreCase))
                    {
                        listenTurn++;
                        if (isListenTaunter)
                        {
                            pendingTaunt = true;
                            sync.WriteTurn(listenTurnFile, state.Username, listenTurn);
                        }
                    }
                    else if (evt.Text.Contains("I will make you see the truth.", StringComparison.OrdinalIgnoreCase))
                    {
                        truthTurn++;
                        if (myTruthIndex >= 0 && ((truthTurn - 1) % 3) == myTruthIndex)
                        {
                            pendingTaunt = true;
                            sync.WriteTurn(truthTurnFile, state.Username, truthTurn);
                        }
                    }
                }
            }
        }

        state.CombatEventReceived += OnCombat;
        try
        {
            log($"[Bot] Engaging {(string.IsNullOrWhiteSpace(profile.TargetBoss) ? "boss" : profile.TargetBoss)} in {exactBossRoom ?? state.AreaName} as {roleLabel}...");

            while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < endAt && sfs.IsConnected)
            {
                bool alive = state.IsAlive;
                DateTimeOffset now = DateTimeOffset.UtcNow;

                if (wasAlive && !alive)
                {
                    wasAlive = false;
                    deadSinceUtc = now;
                    lastRespawnSentUtc = DateTimeOffset.MinValue;
                    counterAttackUntilUtc = DateTimeOffset.MinValue;
                    log("[Bot] Defeated; waiting 10s for respawn (resPlayerTimed)...");
                }
                else if (!alive)
                {
                    // Send AQW's resPlayerTimed packet after 10.5s death timer (retry every 3s until alive)
                    if (deadSinceUtc != DateTimeOffset.MinValue &&
                        (now - deadSinceUtc).TotalSeconds >= 10.5 &&
                        (now - lastRespawnSentUtc).TotalSeconds >= 3.0)
                    {
                        lastRespawnSentUtc = now;
                        await actions.RespawnAsync(ct).ConfigureAwait(false);
                        log("[Bot] Sent resPlayerTimed to respawn.");
                    }
                    await Task.Delay(350, ct).ConfigureAwait(false);
                    continue;
                }
                else if (!wasAlive && alive)
                {
                    wasAlive = true;
                    deadSinceUtc = DateTimeOffset.MinValue;
                    string bossCell = ResolveBossCell(state, profile);
                    if (!string.IsNullOrWhiteSpace(bossCell) && !bossCell.Equals(state.Cell, StringComparison.OrdinalIgnoreCase))
                    {
                        await actions.JumpCellAsync(bossCell, "Left", ct).ConfigureAwait(false);
                        await Task.Delay(300, ct).ConfigureAwait(false);
                    }
                    if (profile.Mechanic == BotMechanicKind.UltraSpeaker && !profile.UsesTimerTaunt)
                    {
                        truthTurn = Math.Max(truthTurn, sync.ReadMaxTurn(truthTurnFile));
                        listenTurn = Math.Max(listenTurn, sync.ReadMaxTurn(listenTurnFile));
                        log($"[Bot] Respawned -> back in {bossCell} (re-synced truth={truthTurn}, listen={listenTurn}).");
                    }
                    else
                    {
                        log($"[Bot] Respawned -> back in {bossCell}.");
                    }
                }

                MonsterState? boss = FindTargetBoss(state, profile);

                if (boss is not null && alive)
                {
                    if (pendingZoneWalk)
                    {
                        pendingZoneWalk = false;
                        (int wx, int wy) = ResolveZoneWalkCoords(profile.Mechanic, lastZone);
                        await actions.WalkAsync(wx, wy, 10, ct).ConfigureAwait(false);
                    }

                    // Timer-based taunt (UltraSpeakerv2: 0s/4s/8s every 12s; Multi-taunter Ultras like Darkon/Dage: staggered 0s/5.5s)
                    if (timerTauntOffsetSec >= 0)
                    {
                        double elapsed = (now - fightStartUtc).TotalSeconds;
                        double phase = elapsed % profile.TauntIntervalSeconds;
                        bool inWindow = phase >= timerTauntOffsetSec && phase < timerTauntOffsetSec + 3.5;
                        if (inWindow && (now - lastTimerTauntUtc).TotalSeconds >= profile.TauntIntervalSeconds - 2.0)
                        {
                            pendingTaunt = true;
                        }
                    }
                    else if (isTaunter && profile.Mechanic != BotMechanicKind.UltraSpeaker)
                    {
                        double elapsed = (now - fightStartUtc).TotalSeconds;
                        double phase = elapsed % nonSpeakerTauntInterval;
                        bool inWindow = phase >= nonSpeakerTauntOffset && phase < nonSpeakerTauntOffset + 3.5;
                        if (inWindow && (now - lastTimerTauntUtc).TotalSeconds >= nonSpeakerTauntInterval - 2.0)
                            pendingTaunt = true;
                    }

                    if (pendingTaunt && !state.HasPlayerAura("Stasis"))
                    {
                        if (await actions.CastScrollOfEnrageAsync(boss.MonMapId, ct).ConfigureAwait(false))
                        {
                            pendingTaunt = false;
                            lastTimerTauntUtc = DateTimeOffset.UtcNow;
                            log($"[Bot] {roleLabel} TAUNT Scroll(i1) -> {boss.Name} (T={truthTurn}/L={listenTurn})");
                            continue;
                        }
                    }

                    if (isDecayer && (DateTimeOffset.UtcNow - lastDecayUtc).TotalSeconds >= 8.0)
                    {
                        if (await actions.CastScrollOfEnrageAsync(boss.MonMapId, ct).ConfigureAwait(false))
                        {
                            lastDecayUtc = DateTimeOffset.UtcNow;
                            log($"[Bot] Decayer Scroll(i1) -> {boss.Name}");
                            continue;
                        }
                    }

                    bool holdAttacks = state.HasPlayerAura("Stasis") ||
                                       DateTimeOffset.UtcNow < counterAttackUntilUtc ||
                                       state.HasPlayerAura("Counter Attack");

                    if (!holdAttacks)
                    {
                        if (skillPreset is not null)
                        {
                            SkillStepSpec step = skillPreset.Steps[rotIdx++ % skillPreset.Steps.Count];
                            if (AdvancedSkillCatalog.EvaluateRules(step, state, boss))
                                await actions.TryCastSkillAsync(step.SkillId, boss.MonMapId, "m", bypassGcd: step.SkillId is 0 or 5, ct: ct).ConfigureAwait(false);
                        }
                        else
                        {
                            int slot = defaultRotation[rotIdx++ % defaultRotation.Length];
                            await actions.TryCastSkillAsync(slot, boss.MonMapId, "m", bypassGcd: slot == 0, ct: ct).ConfigureAwait(false);
                        }
                    }
                }

                // Auto-pickup boss/quest drops
                List<DropEntry> pendingDrops = new();
                lock (state.SyncRoot)
                {
                    foreach (DropEntry drop in state.Drops.Values)
                    {
                        if (profile.DropNames.Count == 0 ||
                            profile.DropNames.Any(d => d.Equals(drop.Name, StringComparison.OrdinalIgnoreCase)))
                        {
                            pendingDrops.Add(drop);
                        }
                    }
                }
                foreach (DropEntry drop in pendingDrops)
                {
                    await actions.PickupDropAsync(drop.ItemId, ct).ConfigureAwait(false);
                    lock (state.SyncRoot) { state.Drops.Remove(drop.ItemId); }
                    log($"[Bot] Picked up drop: {drop.Name} (id={drop.ItemId})");
                }

                await Task.Delay(300, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            state.CombatEventReceived -= OnCombat;
        }
    }

    private static async Task UseRecommendedPotionsAsync(
        SkuaBotProfile profile,
        string myClass,
        bool skipThird,
        GameState state,
        AqwActions actions,
        Action<string> log,
        CancellationToken ct)
    {
        string[] tonicCandidates = profile.Mechanic == BotMechanicKind.UltraDage
            ? ["Body Tonic", "Fate Tonic"]
            : myClass.Equals("StoneCrusher", StringComparison.OrdinalIgnoreCase) ||
              myClass.Equals("Legion Revenant", StringComparison.OrdinalIgnoreCase) ||
              myClass.Equals("ArchMage", StringComparison.OrdinalIgnoreCase)
                ? ["Sage Tonic", "Fate Tonic"]
                : ["Fate Tonic", "Might Tonic"];

        string[] elixirCandidates = profile.Mechanic == BotMechanicKind.UltraDage
            ? ["Potent Destruction Elixir", "Potent Battle Elixir"]
            : myClass.Equals("StoneCrusher", StringComparison.OrdinalIgnoreCase) ||
              myClass.Equals("Legion Revenant", StringComparison.OrdinalIgnoreCase) ||
              myClass.Equals("ArchMage", StringComparison.OrdinalIgnoreCase)
                ? ["Potent Malevolence Elixir", "Unstable Divine Elixir", "Potent Battle Elixir"]
                : ["Potent Battle Elixir", "Potent Destruction Elixir", "Unstable Divine Elixir"];

        string[] thirdCandidates = ["Potent Honor Potion", "Potent Malice Potion", "Felicitous Philtre"];

        List<string> toDrink = new();
        string? pick1 = PickOwnedItem(state, tonicCandidates);
        if (pick1 is not null) toDrink.Add(pick1);
        string? pick2 = PickOwnedItem(state, elixirCandidates);
        if (pick2 is not null) toDrink.Add(pick2);
        if (!skipThird)
        {
            string? pick3 = PickOwnedItem(state, thirdCandidates);
            if (pick3 is not null) toDrink.Add(pick3);
        }

        foreach (string pot in toDrink)
        {
            bool used = await actions.UsePotionByNameAsync(pot, ct).ConfigureAwait(false);
            if (used)
                log($"[Bot] Used potion: {pot} (geia -> i1).");
        }
    }

    private static string? PickOwnedItem(GameState state, string[] candidates)
    {
        lock (state.SyncRoot)
        {
            foreach (string name in candidates)
            {
                if (state.Inventory.Values.Any(i => i.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && i.Quantity > 0))
                    return name;
            }
        }
        return null;
    }

    private static string ResolveBossCell(GameState state, SkuaBotProfile profile)
    {
        lock (state.SyncRoot)
        {
            if (!string.IsNullOrWhiteSpace(profile.TargetBoss))
            {
                MonsterState? exact = state.Monsters.Values.FirstOrDefault(m =>
                    m.Name.Contains(profile.TargetBoss, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(m.Cell));
                if (exact is not null)
                    return exact.Cell;
            }

            MonsterState? nonEnter = state.Monsters.Values.FirstOrDefault(m =>
                !string.IsNullOrWhiteSpace(m.Cell) &&
                !m.Cell.Equals("Enter", StringComparison.OrdinalIgnoreCase));
            if (nonEnter is not null)
                return nonEnter.Cell;
        }

        return profile.DefaultCell;
    }

    private static MonsterState? FindTargetBoss(GameState state, SkuaBotProfile profile)
    {
        if (!string.IsNullOrWhiteSpace(profile.TargetBoss))
        {
            MonsterState? named = state.FindAliveMonster(profile.TargetBoss, state.Cell)
                ?? state.FindAliveMonster(profile.TargetBoss);
            if (named is not null)
                return named;
        }

        if (profile.Mechanic == BotMechanicKind.UltraSpeaker)
        {
            return state.FindAliveMonster("Speaker", "Boss")
                ?? state.FindAliveMonster("Malgor", "Boss")
                ?? state.FindAliveMonster(cell: "Boss")
                ?? state.FindAliveMonster();
        }

        return state.FindAliveMonster(cell: state.Cell) ?? state.FindAliveMonster();
    }

    private static (int X, int Y) ResolveZoneWalkCoords(BotMechanicKind mechanic, string zone)
    {
        if (mechanic == BotMechanicKind.UltraDage)
        {
            return zone.Equals("A", StringComparison.OrdinalIgnoreCase) ? (120, 420)
                : zone.Equals("B", StringComparison.OrdinalIgnoreCase) ? (820, 420)
                : (480, 380);
        }

        bool moveSafe = !zone.Equals("OUT", StringComparison.OrdinalIgnoreCase);
        return moveSafe ? (220, 380) : (480, 360);
    }
}
