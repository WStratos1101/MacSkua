// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.Diagnostics;
using MacSkua.PacketPoC.Actions;
using MacSkua.PacketPoC.Protocol;
using MacSkua.PacketPoC.Skills;
using MacSkua.PacketPoC.State;
using MacSkua.PacketPoC.Testing;
using MacSkua.PacketPoC.Ultra;

namespace MacSkua.PacketPoC.Runner;

public sealed record RawTcpRunRequest(
    string Mode, // follow | observe | combat-test | ultra-speaker | self-test
    string Username,
    string Password,
    string Server,
    string Map,
    string Cell,
    string Pad,
    string Target,
    int DurationMinutes,
    string LogDir,
    string? SyncFile,
    string Role,
    HashSet<int> TruthTurns,
    int ArmySize,
    int WalkX,
    int WalkY,
    string? BotScriptPath = null,
    string? FollowTarget = null,
    Func<string, string?>? LeaderMapProvider = null,
    string? ClassToEquip = null,
    string? SkillPresetKey = null,
    string? SkuaDataDirOverride = null);

public sealed record RawTcpTelemetry(
    string Status,
    string Map,
    string Cell,
    int Hp,
    int MaxHp,
    int Mp,
    int MaxMp,
    string Auras,
    long InboundPackets,
    long OutboundPackets,
    long ZlibPackets,
    long InterestingPackets,
    double RssMb,
    double GcMb);

public sealed class RawTcpSessionRunner
{
    public AqwActions? ActiveActions { get; private set; }
    public GameState? ActiveState { get; private set; }
    public async Task<int> RunAsync(
        RawTcpRunRequest req,
        Action<string> log,
        Action<RawTcpTelemetry>? onTelemetry,
        CancellationToken ct)
    {
        if (req.Mode == "self-test")
        {
            log("[SelfTest] Starting offline loopback verification (M1+M2+M3)...");
            TextWriter prevOut = Console.Out;
            using CallbackTextWriter writer = new(line => log(line));
            Console.SetOut(writer);
            try
            {
                int code = await LocalSelfTest.RunAsync(req.LogDir, holdSeconds: 4, ct).ConfigureAwait(false);
                onTelemetry?.Invoke(new RawTcpTelemetry(
                    code == 0 ? "Self-Test Passed" : "Self-Test Failed",
                    "ultraspeaker-9999", "Boss/Left", 3200, 3500, 95, 100, "Truth",
                    9, 16, 1, 8, GetRssMb(), GetGcMb()));
                return code;
            }
            finally
            {
                Console.SetOut(prevOut);
            }
        }

        if (string.IsNullOrWhiteSpace(req.Username) || string.IsNullOrWhiteSpace(req.Password))
        {
            log("[Error] Username and Password are required.");
            return 2;
        }

        using AqwHttpClient http = new();
        log($"[HTTP] Authenticating '{req.Username}'...");
        AqwLoginResult login = await http.LoginAsync(req.Username, req.Password, ct).ConfigureAwait(false);
        if (!login.Success)
        {
            log($"[HTTP] Login failed: {login.ErrorMessage}");
            return 1;
        }

        AqwServerInfo? server = AqwHttpClient.SelectServer(login.Servers, req.Server);
        if (server is null)
        {
            log($"[HTTP] No eligible online server matching '{req.Server}'.");
            return 1;
        }

        string versionCachePath = Path.Combine(req.LogDir, "client_version.cache");
        (string apiNumericVer, string buildTag) = await http.GetGameVersionInfoAsync(ct).ConfigureAwait(false);
        string clientVersion = LoadClientVersion(versionCachePath, apiNumericVer);
        log($"[HTTP] Authenticated {login.Username} (uid={login.UserId}, clientVer={clientVersion}, build={buildTag}). Connecting to {server.Name} ({server.Ip}:{server.Port})...");

        bool enableDiskLog = req.Mode is "observe" or "self-test";
        using PacketLogger logger = new(req.LogDir, $"{login.Username}_{req.Mode}", enableDiskLogging: enableDiskLog);
        await using SmartFoxClient sfs = new(logger);

        GameState state = new()
        {
            Username = login.Username,
            UserId = login.UserId
        };
        GameStateUpdater updater = new(state);
        sfs.PacketReceived += updater.Apply;
        sfs.Disconnected += reason => log($"[TCP] Disconnected: {reason}");
        state.CombatEventReceived += evt =>
        {
            if (evt.Kind is "anim" or "zone" or "warning" or "server" or "skills")
                log($"[{evt.Kind.ToUpperInvariant()}] {evt.Text}");
        };

        try
        {
            await sfs.ConnectAndHandshakeAsync(
                server.Ip,
                server.Port,
                login.Username,
                login.Token,
                clientVersion: clientVersion,
                onStepLog: log,
                ct: ct).ConfigureAwait(false);
            SaveClientVersion(versionCachePath, clientVersion);
        }
        catch (SmartFoxLoginRejectedException ex) when (!string.IsNullOrWhiteSpace(ex.RequiredVersion) && !string.Equals(ex.RequiredVersion, clientVersion, StringComparison.OrdinalIgnoreCase))
        {
            string requiredVer = ex.RequiredVersion!;
            log($"[AutoVer] Server yêu cầu AQW version {requiredVer} (cũ: {clientVersion}). Tự cập nhật cache & thử lại...");
            SaveClientVersion(versionCachePath, requiredVer);
            await sfs.ConnectAndHandshakeAsync(
                server.Ip,
                server.Port,
                login.Username,
                login.Token,
                clientVersion: requiredVer,
                onStepLog: log,
                ct: ct).ConfigureAwait(false);
        }
        log($"[TCP] Handshake OK. Ext/Anim/Aura log: {logger.InterestingLogPath}");

        AqwActions actions = new(sfs, state);
        ActiveActions = actions;
        ActiveState = state;
        DateTimeOffset endAt = DateTimeOffset.UtcNow.AddMinutes(Math.Max(1, req.DurationMinutes));

        // Wait briefly for initial battleon moveToArea so RoomId is populated
        DateTimeOffset mapWaitEnd = DateTimeOffset.UtcNow.AddSeconds(10);
        while (!ct.IsCancellationRequested && string.IsNullOrWhiteSpace(state.MapName) && DateTimeOffset.UtcNow < mapWaitEnd)
        {
            await Task.Delay(150, ct).ConfigureAwait(false);
        }

        // Request user datas + inventory & wait for "Character load complete" so server accepts tfer
        if (sfs.IsConnected && !state.InventoryLoaded)
        {
            int invUserId;
            int invRoomId;
            lock (state.SyncRoot)
            {
                invUserId = state.UserId > 0 ? state.UserId : login.UserId;
                invRoomId = state.RoomId > 0 ? state.RoomId : 1;
            }
            await sfs.SendRawAsync($"%xt%zm%retrieveUserDatas%{invRoomId}%{invUserId}%", ct).ConfigureAwait(false);
            await sfs.SendRawAsync($"%xt%zm%retrieveInventory%{invRoomId}%{invUserId}%", ct).ConfigureAwait(false);
            log($"[Init] Sent retrieveUserDatas + retrieveInventory (uid={invUserId}), waiting for Character load complete...");

            DateTimeOffset invWaitEnd = DateTimeOffset.UtcNow.AddSeconds(20);
            while (!ct.IsCancellationRequested && !state.InventoryLoaded && DateTimeOffset.UtcNow < invWaitEnd && sfs.IsConnected)
            {
                await Task.Delay(200, ct).ConfigureAwait(false);
            }

            int invCount;
            lock (state.SyncRoot) { invCount = state.Inventory.Count; }
            log(state.InventoryLoaded
                ? $"[Init] Inventory loaded ({invCount} items). Ready."
                : "[Init] Inventory wait timed out; continuing.");

            if (!string.IsNullOrWhiteSpace(req.ClassToEquip))
            {
                bool equipped = await actions.EquipClassByNameAsync(req.ClassToEquip, ct).ConfigureAwait(false);
                log(equipped
                    ? $"[Class] Equipped '{req.ClassToEquip}'."
                    : $"[Class] '{req.ClassToEquip}' not found in inventory.");
                if (equipped)
                    await Task.Delay(500, ct).ConfigureAwait(false);
            }
        }

        if (!string.IsNullOrWhiteSpace(req.BotScriptPath))
        {
            log($"[Bot] Loaded script: {Path.GetFileName(req.BotScriptPath)} (mode={req.Mode})");
        }

        using CancellationTokenSource telemetryCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task telemetryTask = Task.Run(async () =>
        {
            using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(2500));
            try
            {
                while (await timer.WaitForNextTickAsync(telemetryCts.Token).ConfigureAwait(false))
                {
                    onTelemetry?.Invoke(BuildTelemetry(sfs.IsConnected ? $"Connected ({req.Mode})" : "Disconnected", state, logger));
                }
            }
            catch (OperationCanceledException) { }
        }, CancellationToken.None);

        try
        {
            switch (req.Mode)
            {
                case "follow":
                    await RunFollowAssistLoopAsync(req, state, actions, sfs, log, endAt, ct).ConfigureAwait(false);
                    break;

                case "observe":
                    if (!string.IsNullOrWhiteSpace(req.Map))
                    {
                        log($"[Observe] Joining {req.Map} ({req.Cell}/{req.Pad})...");
                        bool ok = await actions.JoinAndWaitAsync(req.Map, req.Cell, req.Pad, log, ct).ConfigureAwait(false);
                        log(ok ? $"[Observe] Entered {state.AreaName} ({state.Cell}/{state.Pad})." : $"[Observe] Warning: map did not confirm {req.Map} yet.");
                    }
                    log($"[Observe] Holding connection for {req.DurationMinutes} min...");
                    while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < endAt && sfs.IsConnected)
                    {
                        await Task.Delay(1000, ct).ConfigureAwait(false);
                    }
                    break;

                case "combat-test":
                    log($"[CombatTest] Joining {req.Map} ({req.Cell}/{req.Pad})...");
                    await actions.JoinAndWaitAsync(req.Map, req.Cell, req.Pad, log, ct).ConfigureAwait(false);
                    await actions.WalkAsync(req.WalkX, req.WalkY, 8, ct).ConfigureAwait(false);

                    int[] skills = [1, 2, 3, 4, 5, 0];
                    int idx = 0;
                    while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < endAt && sfs.IsConnected)
                    {
                        MonsterState? target = state.FindAliveMonster(req.Target, req.Cell)
                            ?? state.FindAliveMonster(req.Target)
                            ?? state.FindAliveMonster();

                        if (target is not null && state.IsAlive)
                        {
                            int slot = skills[idx++ % skills.Length];
                            await actions.TryCastSkillAsync(slot, target.MonMapId, "m", bypassGcd: slot is 0 or 5, ct: ct).ConfigureAwait(false);
                        }
                        await Task.Delay(250, ct).ConfigureAwait(false);
                    }
                    break;

                case "ultra-speaker":
                {
                    UltraSpeakerConfig cfg = new(
                        RoomMap: string.IsNullOrWhiteSpace(req.Map) ? "ultraspeaker-9999" : req.Map,
                        Cell: string.IsNullOrWhiteSpace(req.Cell) ? "Boss" : req.Cell,
                        Pad: string.IsNullOrWhiteSpace(req.Pad) ? "Left" : req.Pad,
                        Role: string.IsNullOrWhiteSpace(req.Role) ? "TruthTaunter" : req.Role,
                        TruthTauntTurns: req.TruthTurns,
                        SyncFilePath: req.SyncFile,
                        ExpectedArmySize: req.ArmySize,
                        SafeZoneX: req.WalkX,
                        SafeZoneY: req.WalkY,
                        CenterX: 480,
                        CenterY: 360,
                        MaxDuration: TimeSpan.FromMinutes(Math.Max(1, req.DurationMinutes)));

                    TextWriter prevOut = Console.Out;
                    using CallbackTextWriter writer = new(line => log(line));
                    Console.SetOut(writer);
                    try
                    {
                        UltraSpeakerHybridRunner runner = new(state, actions, cfg);
                        await runner.RunAsync(ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        Console.SetOut(prevOut);
                    }
                    break;
                }
            }
        }
        finally
        {
            ActiveActions = null;
            ActiveState = null;
            await telemetryCts.CancelAsync().ConfigureAwait(false);
            try { await telemetryTask.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken.None).ConfigureAwait(false); } catch { }
            onTelemetry?.Invoke(BuildTelemetry("Stopped", state, logger));
        }

        return 0;
    }

    private static RawTcpTelemetry BuildTelemetry(string status, GameState state, PacketLogger logger)
    {
        lock (state.SyncRoot)
        {
            string auras = string.Join(", ", state.GetActivePlayerAuraNames());
            return new RawTcpTelemetry(
                Status: status,
                Map: string.IsNullOrWhiteSpace(state.AreaName) ? state.MapName : state.AreaName,
                Cell: $"{state.Cell}/{state.Pad}",
                Hp: state.Hp,
                MaxHp: state.MaxHp,
                Mp: state.Mp,
                MaxMp: state.MaxMp,
                Auras: auras,
                InboundPackets: logger.InboundCount,
                OutboundPackets: logger.OutboundCount,
                ZlibPackets: logger.CompressedCount,
                InterestingPackets: logger.InterestingCount,
                RssMb: 0,
                GcMb: GetGcMb());
        }
    }

    private static double GetGcMb() => GC.GetTotalMemory(false) / (1024.0 * 1024.0);

    private static async Task RunFollowAssistLoopAsync(
        RawTcpRunRequest req,
        GameState state,
        AqwActions actions,
        SmartFoxClient sfs,
        Action<string> log,
        DateTimeOffset endAt,
        CancellationToken ct)
    {
        string leader = (req.FollowTarget ?? string.Empty).Trim();
        bool hasBot = !string.IsNullOrWhiteSpace(req.BotScriptPath);
        bool hasFollow = !string.IsNullOrWhiteSpace(leader);
        SkillPreset? skillPreset = AdvancedSkillCatalog.FindByKey(req.SkillPresetKey);
        SkuaSyncCoordinator sync = new(req.SkuaDataDirOverride);

        // Bot has strict priority over Follow: parse the .cs script dynamically and run the synchronized bot lifecycle
        if (hasBot)
        {
            SkuaBotProfile profile = SkuaScriptProfileParser.ParseFile(req.BotScriptPath!);
            if (profile.RequiresSyncedRunner)
            {
                SkadiBotRunner botRunner = new();
                await botRunner.RunBotAsync(
                    profile,
                    state,
                    actions,
                    sfs,
                    sync,
                    Math.Max(2, req.ArmySize),
                    req.LeaderMapProvider,
                    skillPreset,
                    log,
                    endAt,
                    ct).ConfigureAwait(false);
                return;
            }
        }

        if (skillPreset is not null)
            log($"[Skills] Using preset: {skillPreset.Key} ({skillPreset.Steps.Count} steps)");
        else
            log("[Skills] Using default rotation: 1, 2, 3, 4, 5");

        bool pendingTaunt = false;
        bool pendingZoneWalk = false;
        bool gotoBlockedLockedZone = false;
        string lastZone = string.Empty;
        DateTimeOffset lastGotoUtc = DateTimeOffset.MinValue;
        DateTimeOffset lastTferUtc = DateTimeOffset.MinValue;
        DateTimeOffset deadSinceUtc = DateTimeOffset.MinValue;
        DateTimeOffset lastRespawnSentUtc = DateTimeOffset.MinValue;
        int[] defaultRotation = [1, 2, 3, 4, 5, 0];
        int rotIdx = 0;

        // Non-Ultra custom .cs bot hint (if any)
        (string botMap, string botCell, string botPad) = ExtractBotJoinHints(req.BotScriptPath);

        void OnCombat(CombatEvent evt)
        {
            if (evt.Kind == "zone" && !string.IsNullOrWhiteSpace(evt.Zone))
            {
                lastZone = evt.Zone;
                pendingZoneWalk = true;
            }
            else if (evt.Kind == "warning" &&
                     evt.Text.Contains("Locked zone", StringComparison.OrdinalIgnoreCase))
            {
                gotoBlockedLockedZone = true;
            }
            else if (evt.Kind is "anim" or "warning")
            {
                if (evt.Text.Contains("see the truth", StringComparison.OrdinalIgnoreCase) ||
                    evt.Text.Contains("shall listen", StringComparison.OrdinalIgnoreCase))
                {
                    pendingTaunt = true;
                }
            }
        }

        state.CombatEventReceived += OnCombat;
        try
        {
            if (hasBot)
            {
                log($"[Bot] Running {Path.GetFileName(req.BotScriptPath)}" +
                    (!string.IsNullOrWhiteSpace(botMap) ? $" (map={botMap}, cell={botCell}/{botPad})" : string.Empty));
                if (!string.IsNullOrWhiteSpace(botMap))
                {
                    await actions.JoinAndWaitAsync(botMap, botCell, botPad, log, ct).ConfigureAwait(false);
                    lastTferUtc = DateTimeOffset.UtcNow;
                }
            }
            else if (hasFollow)
            {
                log($"[Follow] Following '{leader}'...");
                await actions.GotoPlayerAsync(leader, ct).ConfigureAwait(false);
                lastGotoUtc = DateTimeOffset.UtcNow;
            }
            else
            {
                log("[SKADI] Standby (no Follow target or Bot loaded). Assisting current cell.");
            }

            while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < endAt && sfs.IsConnected)
            {
                DateTimeOffset now = DateTimeOffset.UtcNow;

                if (!state.IsAlive)
                {
                    if (deadSinceUtc == DateTimeOffset.MinValue)
                        deadSinceUtc = now;
                    else if ((now - deadSinceUtc).TotalSeconds >= 10.5 && (now - lastRespawnSentUtc).TotalSeconds >= 3.0)
                    {
                        lastRespawnSentUtc = now;
                        await actions.RespawnAsync(ct).ConfigureAwait(false);
                    }
                    await Task.Delay(350, ct).ConfigureAwait(false);
                    continue;
                }
                deadSinceUtc = DateTimeOffset.MinValue;

                string myMap;
                string myCell;
                bool leaderInRoom = false;
                string leaderCell = "Enter";
                string leaderPad = "Spawn";
                int leaderTargetMonId = 0;

                lock (state.SyncRoot)
                {
                    myMap = state.MapName;
                    myCell = state.Cell;
                    if (hasFollow)
                    {
                        leaderInRoom = state.OtherPlayers.TryGetValue(leader, out var pos);
                        if (leaderInRoom)
                        {
                            leaderCell = pos.Cell;
                            leaderPad = pos.Pad;
                        }
                        state.PlayerTargetMonMapId.TryGetValue(leader, out leaderTargetMonId);
                    }
                }

                // 1) Bot priority: stay on the bot's target map via direct tfer (works in Locked zones!)
                if (hasBot && !string.IsNullOrWhiteSpace(botMap))
                {
                    string targetBase = botMap.Split('-')[0];
                    if (!string.Equals(myMap, targetBase, StringComparison.OrdinalIgnoreCase) &&
                        (now - lastTferUtc).TotalSeconds >= 5.0)
                    {
                        lastTferUtc = now;
                        log($"[Bot] Joining {botMap} ({botCell}/{botPad})...");
                        await actions.JoinAndWaitAsync(botMap, botCell, botPad, log, ct).ConfigureAwait(false);
                        continue;
                    }
                }
                // 2) Follow mode ONLY when Follow target is explicitly selected (never hijacked when Follow = None)
                else if (hasFollow)
                {
                    string? leaderMap = req.LeaderMapProvider?.Invoke(leader);
                    bool mapMismatch = !string.IsNullOrWhiteSpace(leaderMap) &&
                        !string.Equals(myMap, leaderMap.Split('-')[0], StringComparison.OrdinalIgnoreCase);

                    if (gotoBlockedLockedZone)
                    {
                        gotoBlockedLockedZone = false;
                        if (!string.IsNullOrWhiteSpace(leaderMap) && leaderMap.Contains('-') && (now - lastTferUtc).TotalSeconds >= 5.0)
                        {
                            lastTferUtc = now;
                            log($"[Follow] Locked zone -> direct tfer {leaderMap}...");
                            await actions.JoinAndWaitAsync(leaderMap, "Enter", "Spawn", log, ct).ConfigureAwait(false);
                            continue;
                        }
                    }
                    else if ((mapMismatch || !leaderInRoom) && (now - lastGotoUtc).TotalSeconds >= 4.0)
                    {
                        lastGotoUtc = now;
                        log($"[Follow] /goto {leader} (map={leaderMap ?? "sync"})...");
                        await actions.GotoPlayerAsync(leader, ct).ConfigureAwait(false);
                        await Task.Delay(800, ct).ConfigureAwait(false);
                        continue;
                    }

                    if (leaderInRoom && !string.Equals(myCell, leaderCell, StringComparison.OrdinalIgnoreCase))
                    {
                        log($"[Follow] Jump -> {leaderCell}/{leaderPad}");
                        await actions.JumpCellAsync(leaderCell, leaderPad, ct).ConfigureAwait(false);
                        await Task.Delay(350, ct).ConfigureAwait(false);
                        continue;
                    }
                }

                // Target selection: prioritize leader's exact monster target, fallback to alive monster in same cell
                MonsterState? target = null;
                if (leaderTargetMonId > 0)
                {
                    lock (state.SyncRoot)
                    {
                        if (state.Monsters.TryGetValue(leaderTargetMonId, out MonsterState? m) && m.IsAlive)
                            target = m;
                    }
                }
                target ??= state.FindAliveMonster(cell: myCell);

                if (target is not null && state.IsAlive)
                {
                    if (pendingZoneWalk)
                    {
                        pendingZoneWalk = false;
                        bool moveSafe = !lastZone.Equals("OUT", StringComparison.OrdinalIgnoreCase);
                        await actions.WalkAsync(moveSafe ? 220 : 480, moveSafe ? 380 : 360, 10, ct).ConfigureAwait(false);
                    }

                    if (pendingTaunt && !state.HasPlayerAura("Stasis"))
                    {
                        if (await actions.CastScrollOfEnrageAsync(target.MonMapId, ct).ConfigureAwait(false))
                        {
                            pendingTaunt = false;
                            log($"[Assist] Taunt (i1) -> {target.Name}");
                            continue;
                        }
                    }

                    if (!state.HasPlayerAura("Stasis"))
                    {
                        if (skillPreset is not null)
                        {
                            SkillStepSpec step = skillPreset.Steps[rotIdx++ % skillPreset.Steps.Count];
                            if (AdvancedSkillCatalog.EvaluateRules(step, state, target))
                            {
                                await actions.TryCastSkillAsync(step.SkillId, target.MonMapId, "m", bypassGcd: step.SkillId is 0 or 5, ct: ct).ConfigureAwait(false);
                            }
                        }
                        else
                        {
                            int slot = defaultRotation[rotIdx++ % defaultRotation.Length];
                            await actions.TryCastSkillAsync(slot, target.MonMapId, "m", bypassGcd: slot is 0 or 5, ct: ct).ConfigureAwait(false);
                        }
                    }
                }

                await Task.Delay(250, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            state.CombatEventReceived -= OnCombat;
        }
    }

    private static (string Map, string Cell, string Pad) ExtractBotJoinHints(string? scriptPath)
    {
        if (string.IsNullOrWhiteSpace(scriptPath) || !File.Exists(scriptPath))
            return (string.Empty, "Enter", "Spawn");

        try
        {
            string code = File.ReadAllText(scriptPath);
            string fileName = Path.GetFileName(scriptPath);

            if (fileName.Contains("Speaker", StringComparison.OrdinalIgnoreCase) ||
                code.Contains("ultraspeaker", StringComparison.OrdinalIgnoreCase))
            {
                return ("ultraspeaker-9999", "Boss", "Left");
            }

            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(
                code,
                @"Join\s*\(\s*""([a-zA-Z0-9_-]+)""",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success)
            {
                string map = m.Groups[1].Value;
                if (!map.Contains('-'))
                    map += "-9999";
                return (map, "Enter", "Spawn");
            }
        }
        catch { }

        return (string.Empty, "Enter", "Spawn");
    }

    private static string LoadClientVersion(string cachePath, string apiNumericVer)
    {
        if (!string.IsNullOrWhiteSpace(apiNumericVer))
            return apiNumericVer;

        try
        {
            if (File.Exists(cachePath))
            {
                string cached = File.ReadAllText(cachePath).Trim();
                if (System.Text.RegularExpressions.Regex.IsMatch(cached, @"^\d+(?:\.\d+)+$"))
                    return cached;
            }
        }
        catch { }

        return "5.31";
    }

    private static void SaveClientVersion(string cachePath, string version)
    {
        try
        {
            string? dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(cachePath, version.Trim());
        }
        catch { }
    }

    private static double GetRssMb()
    {
        using Process proc = Process.GetCurrentProcess();
        return proc.WorkingSet64 / (1024.0 * 1024.0);
    }

    private sealed class CallbackTextWriter : TextWriter
    {
        private readonly Action<string> _onLine;
        public CallbackTextWriter(Action<string> onLine) => _onLine = onLine;
        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;
        public override void WriteLine(string? value)
        {
            if (value is not null)
                _onLine(value);
        }
    }
}
