// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.Diagnostics;
using MacSkua.PacketPoC;
using MacSkua.PacketPoC.Actions;
using MacSkua.PacketPoC.Protocol;
using MacSkua.PacketPoC.State;
using MacSkua.PacketPoC.Testing;
using MacSkua.PacketPoC.Ultra;

CliOptions options = CliOptions.Parse(args);
if (options.ShowHelp)
{
    CliOptions.PrintUsage();
    return 0;
}

using CancellationTokenSource cts = new();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

if (options.Mode == "self-test")
{
    return await LocalSelfTest.RunAsync(options.LogDir, options.HoldSeconds, cts.Token).ConfigureAwait(false);
}

if (options.Mode == "bot-sim-test")
{
    return await BotSimulationTest.RunAsync(options.LogDir, cts.Token).ConfigureAwait(false);
}

if (string.IsNullOrWhiteSpace(options.Username) || string.IsNullOrWhiteSpace(options.Password))
{
    Console.Error.WriteLine("Error: provide --user and --pass (or set AQW_USER / AQW_PASS). Use --mode self-test for offline verification.");
    CliOptions.PrintUsage();
    return 2;
}

using AqwHttpClient http = new();
Console.WriteLine($"[HTTP] Authenticating '{options.Username}'...");
AqwLoginResult login = await http.LoginAsync(options.Username, options.Password, cts.Token).ConfigureAwait(false);
if (!login.Success)
{
    Console.Error.WriteLine($"[HTTP] Login failed: {login.ErrorMessage}");
    return 1;
}

AqwServerInfo? server = AqwHttpClient.SelectServer(login.Servers, options.Server);
if (server is null)
{
    Console.Error.WriteLine($"[HTTP] No eligible online server found matching '{options.Server}'.");
    return 1;
}

Console.WriteLine($"[HTTP] Authenticated as {login.Username} (uid={login.UserId}). Connecting to {server.Name} ({server.Ip}:{server.Port})...");

using PacketLogger logger = new(options.LogDir, $"{login.Username}_{options.Mode}");
await using SmartFoxClient sfs = new(logger);

GameState state = new()
{
    Username = login.Username,
    UserId = login.UserId
};
GameStateUpdater updater = new(state);
sfs.PacketReceived += updater.Apply;
sfs.Disconnected += reason => Console.WriteLine($"[TCP] Disconnected: {reason}");

await sfs.ConnectAndHandshakeAsync(server.Ip, server.Port, login.Username, login.Token, ct: cts.Token).ConfigureAwait(false);
Console.WriteLine($"[TCP] Connected & SmartFox handshake complete. Logging to: {logger.InterestingLogPath}");

AqwActions actions = new(sfs, state);
DateTimeOffset endAt = DateTimeOffset.UtcNow.AddMinutes(Math.Max(1, options.DurationMinutes));

switch (options.Mode)
{
    case "observe":
        await RunObserveModeAsync(sfs, state, logger, endAt, cts.Token).ConfigureAwait(false);
        break;

    case "combat-test":
        await RunCombatTestModeAsync(actions, state, logger, options, endAt, cts.Token).ConfigureAwait(false);
        break;

    case "ultra-speaker":
    {
        string map = options.Map == "battleontown-9999" ? "ultraspeaker-9999" : options.Map;
        string cell = options.Cell == "Enter" ? "Boss" : options.Cell;
        string pad = options.Pad == "Spawn" ? "Left" : options.Pad;

        UltraSpeakerConfig cfg = new(
            RoomMap: map,
            Cell: cell,
            Pad: pad,
            Role: options.Role,
            TruthTauntTurns: options.TruthTurns,
            SyncFilePath: options.SyncFile,
            ExpectedArmySize: options.ArmySize,
            SafeZoneX: options.WalkX,
            SafeZoneY: options.WalkY,
            CenterX: 480,
            CenterY: 360,
            MaxDuration: TimeSpan.FromMinutes(Math.Max(1, options.DurationMinutes)));

        UltraSpeakerHybridRunner runner = new(state, actions, cfg);
        await runner.RunAsync(cts.Token).ConfigureAwait(false);
        break;
    }

    default:
        Console.Error.WriteLine($"Unknown mode: {options.Mode}");
        CliOptions.PrintUsage();
        return 2;
}

return 0;

static async Task RunObserveModeAsync(
    SmartFoxClient sfs,
    GameState state,
    PacketLogger logger,
    DateTimeOffset endAt,
    CancellationToken ct)
{
    Console.WriteLine($"[Observe] Holding connection until {endAt:HH:mm:ss} UTC. Press Ctrl+C to stop.");
    using PeriodicTimer timer = new(TimeSpan.FromSeconds(30));

    while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < endAt && sfs.IsConnected)
    {
        PrintRuntimeStats(state, logger);
        if (!await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            break;
    }
}

static async Task RunCombatTestModeAsync(
    AqwActions actions,
    GameState state,
    PacketLogger logger,
    CliOptions options,
    DateTimeOffset endAt,
    CancellationToken ct)
{
    Console.WriteLine($"[CombatTest] Joining {options.Map} ({options.Cell}/{options.Pad})...");
    await actions.JoinMapAsync(options.Map, options.Cell, options.Pad, ct).ConfigureAwait(false);
    await Task.Delay(1500, ct).ConfigureAwait(false);
    await actions.JumpCellAsync(options.Cell, options.Pad, ct).ConfigureAwait(false);
    await actions.WalkAsync(options.WalkX, options.WalkY, 8, ct).ConfigureAwait(false);

    int[] skills = [1, 2, 3, 4, 5, 0];
    int idx = 0;
    DateTimeOffset lastPrint = DateTimeOffset.MinValue;

    while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < endAt)
    {
        MonsterState? target = state.FindAliveMonster(options.Target, options.Cell)
            ?? state.FindAliveMonster(options.Target)
            ?? state.FindAliveMonster();

        if (target is not null && state.IsAlive)
        {
            int slot = skills[idx++ % skills.Length];
            await actions.TryCastSkillAsync(slot, target.MonMapId, "m", bypassGcd: slot is 0 or 5, ct: ct).ConfigureAwait(false);
        }

        if (DateTimeOffset.UtcNow - lastPrint >= TimeSpan.FromSeconds(5))
        {
            lastPrint = DateTimeOffset.UtcNow;
            PrintRuntimeStats(state, logger);
        }

        await Task.Delay(250, ct).ConfigureAwait(false);
    }
}

static void PrintRuntimeStats(GameState state, PacketLogger logger)
{
    using Process proc = Process.GetCurrentProcess();
    double rssMb = proc.WorkingSet64 / (1024.0 * 1024.0);
    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] RSS={rssMb:F1} MB | In={logger.InboundCount} (Z={logger.CompressedCount}, Ext={logger.InterestingCount}) Out={logger.OutboundCount} | {state.FormatSummary()}");
}
