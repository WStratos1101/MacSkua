// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using MacSkua.PacketPoC.Actions;
using MacSkua.PacketPoC.State;

namespace MacSkua.PacketPoC.Ultra;

public sealed record UltraSpeakerConfig(
    string RoomMap,
    string Cell,
    string Pad,
    string Role,
    HashSet<int> TruthTauntTurns,
    string? SyncFilePath,
    int ExpectedArmySize,
    int SafeZoneX,
    int SafeZoneY,
    int CenterX,
    int CenterY,
    TimeSpan MaxDuration);

/// <summary>
/// Milestone 3: Hybrid 1v3 Ultra First Speaker runner.
/// Runs 1 raw TCP account (default role: TruthTaunter) alongside 3 standard MacSkua tabs,
/// synchronizing via optional .sync file and printing compact per-turn state logs.
/// </summary>
public sealed class UltraSpeakerHybridRunner
{
    private const string ListenPhrase = "You shall listen.";
    private const string TruthPhrase = "I will make you see the truth.";

    private readonly GameState _state;
    private readonly AqwActions _actions;
    private readonly UltraSpeakerConfig _config;
    private readonly SyncFileBridge? _sync;

    private int _turnNumber;
    private string _currentPhase = "Init";
    private bool _pendingTruthTaunt;
    private bool _pendingZoneWalk;
    private string _lastZone = string.Empty;

    public int TurnsObserved => Volatile.Read(ref _turnNumber);
    public int TruthTauntsCast { get; private set; }
    public int ZoneWalksPerformed { get; private set; }

    public UltraSpeakerHybridRunner(GameState state, AqwActions actions, UltraSpeakerConfig config)
    {
        _state = state;
        _actions = actions;
        _config = config;
        _sync = string.IsNullOrWhiteSpace(config.SyncFilePath) ? null : new SyncFileBridge(config.SyncFilePath);
    }

    public async Task RunAsync(CancellationToken ct)
    {
        _state.CombatEventReceived += OnCombatEvent;
        bool wasAlive = true;
        try
        {
            Console.WriteLine($"[UltraSpeaker] Role={_config.Role} Map={_config.RoomMap} Cell={_config.Cell}/{_config.Pad} TruthTurns=[{string.Join(",", _config.TruthTauntTurns.OrderBy(x => x))}]");

            bool joined = await _actions.JoinAndWaitAsync(_config.RoomMap, _config.Cell, _config.Pad, Console.WriteLine, ct).ConfigureAwait(false);
            if (!joined)
            {
                Console.WriteLine($"[UltraSpeaker] Warning: did not confirm moveToArea for {_config.RoomMap}; jumping cell anyway.");
                await _actions.JumpCellAsync(_config.Cell, _config.Pad, ct).ConfigureAwait(false);
            }

            if (_sync is not null)
            {
                await _sync.WriteKeyAsync($"ready:{_state.Username}", "1", ct).ConfigureAwait(false);
                await _sync.WriteKeyAsync($"role:{_state.Username}", _config.Role, ct).ConfigureAwait(false);
                Console.WriteLine($"[UltraSpeaker] Sync file updated: {_sync.FilePath}");

                if (_config.ExpectedArmySize > 1)
                {
                    Console.WriteLine($"[UltraSpeaker] Waiting for army ({_config.ExpectedArmySize} accounts) in .sync...");
                    bool allReady = await _sync.WaitForReadyCountAsync(_config.ExpectedArmySize, TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                    Console.WriteLine(allReady
                        ? "[UltraSpeaker] Army sync ready."
                        : "[UltraSpeaker] Sync wait timed out; continuing in hybrid mode.");
                }
            }

            DateTimeOffset deadline = DateTimeOffset.UtcNow + _config.MaxDuration;
            int[] rotation = [1, 2, 3, 4, 0];
            int rotIdx = 0;

            while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < deadline)
            {
                bool aliveNow = _state.IsAlive;
                if (wasAlive && !aliveNow)
                {
                    wasAlive = false;
                    Console.WriteLine($"[T{_turnNumber:00}] [Death] Player defeated; waiting for respawn...");
                }
                else if (!wasAlive && aliveNow)
                {
                    wasAlive = true;
                    Console.WriteLine($"[T{_turnNumber:00}] [Respawn] Back up (HP={_state.Hp}/{_state.MaxHp}).");
                }

                MonsterState? boss = _state.FindAliveMonster("Speaker", _config.Cell)
                    ?? _state.FindAliveMonster("Malgor", _config.Cell)
                    ?? _state.FindAliveMonster(cell: _config.Cell)
                    ?? _state.FindAliveMonster();

                if (boss is null)
                {
                    await Task.Delay(250, ct).ConfigureAwait(false);
                    continue;
                }

                // 1. Safe-zone walk on zoneSet event (e.g., "A" / "B" / "IN")
                if (_pendingZoneWalk)
                {
                    _pendingZoneWalk = false;
                    bool moveToZone = !string.IsNullOrWhiteSpace(_lastZone) && !_lastZone.Equals("OUT", StringComparison.OrdinalIgnoreCase);
                    int tx = moveToZone ? _config.SafeZoneX : _config.CenterX;
                    int ty = moveToZone ? _config.SafeZoneY : _config.CenterY;
                    await _actions.WalkAsync(tx, ty, 10, ct).ConfigureAwait(false);
                    ZoneWalksPerformed++;
                    LogTurnStatus(boss, $"Walk({tx},{ty}) zone={_lastZone}");
                }

                // 2. Priority TruthTaunt with Scroll of Enrage (slot 5 / i1)
                if (_pendingTruthTaunt)
                {
                    bool hasStasis = _state.HasPlayerAura("Stasis");
                    if (!hasStasis && _state.IsAlive)
                    {
                        bool cast = await _actions.CastScrollOfEnrageAsync(boss.MonMapId, ct).ConfigureAwait(false);
                        if (cast)
                        {
                            _pendingTruthTaunt = false;
                            TruthTauntsCast++;
                            if (_sync is not null)
                            {
                                await _sync.WriteKeyAsync("last_truth_taunt", $"{_state.Username}:T{_turnNumber}", ct).ConfigureAwait(false);
                            }
                            LogTurnStatus(boss, "TAUNT ScrollOfEnrage(i1)");
                            continue;
                        }
                    }
                }

                // 3. Respect Equalize / Stasis / Dead before casting normal skills
                if (_state.IsAlive && !_state.HasPlayerAura("Stasis"))
                {
                    int slot = rotation[rotIdx % rotation.Length];
                    rotIdx++;
                    await _actions.TryCastSkillAsync(slot, boss.MonMapId, "m", bypassGcd: slot == 0, ct: ct).ConfigureAwait(false);
                }

                await Task.Delay(200, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _state.CombatEventReceived -= OnCombatEvent;
        }
    }

    private void OnCombatEvent(CombatEvent evt)
    {
        if (evt.Kind == "zone" && !string.IsNullOrWhiteSpace(evt.Zone))
        {
            _lastZone = evt.Zone;
            _pendingZoneWalk = true;
            return;
        }

        if (evt.Kind is not ("anim" or "warning" or "chatm"))
            return;

        if (evt.Text.Contains(ListenPhrase, StringComparison.OrdinalIgnoreCase))
        {
            int turn = Interlocked.Increment(ref _turnNumber);
            _currentPhase = "Listen";
            _pendingTruthTaunt = false;
            LogTurnEvent(turn, _currentPhase, evt.Text);
        }
        else if (evt.Text.Contains(TruthPhrase, StringComparison.OrdinalIgnoreCase))
        {
            int turn = Interlocked.Increment(ref _turnNumber);
            _currentPhase = "Truth";
            bool isMyTurn = _config.TruthTauntTurns.Count == 0 || _config.TruthTauntTurns.Contains(turn);
            if (isMyTurn)
                _pendingTruthTaunt = true;
            LogTurnEvent(turn, _currentPhase, isMyTurn ? $"{evt.Text} -> QUEUED TAUNT" : $"{evt.Text} -> hold");
        }
    }

    private void LogTurnEvent(int turn, string phase, string note)
    {
        MonsterState? boss = _state.FindAliveMonster("Speaker") ?? _state.FindAliveMonster();
        string bossStr = boss is null ? "Boss=?" : $"BossHP={boss.Hp}/{boss.MaxHp}";
        string auras = string.Join(",", _state.GetActivePlayerAuraNames());
        Console.WriteLine($"[T{turn:00}] [{phase}] HP={_state.Hp}/{_state.MaxHp} MP={_state.Mp}/{_state.MaxMp} {bossStr} Auras=[{auras}] | {note}");
    }

    private void LogTurnStatus(MonsterState boss, string action)
    {
        string auras = string.Join(",", _state.GetActivePlayerAuraNames());
        Console.WriteLine($"[T{_turnNumber:00}] [{_currentPhase}] HP={_state.Hp}/{_state.MaxHp} MP={_state.Mp}/{_state.MaxMp} BossHP={boss.Hp}/{boss.MaxHp} Auras=[{auras}] -> {action}");
    }
}
