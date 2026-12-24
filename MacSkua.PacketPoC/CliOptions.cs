// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

namespace MacSkua.PacketPoC;

public sealed class CliOptions
{
    public string Mode { get; set; } = "observe"; // observe | combat-test | ultra-speaker | self-test
    public string Username { get; set; } = Environment.GetEnvironmentVariable("AQW_USER") ?? string.Empty;
    public string Password { get; set; } = Environment.GetEnvironmentVariable("AQW_PASS") ?? string.Empty;
    public string Server { get; set; } = "Artix";
    public string Map { get; set; } = "battleontown-9999";
    public string Cell { get; set; } = "Enter";
    public string Pad { get; set; } = "Spawn";
    public string Target { get; set; } = string.Empty;
    public int DurationMinutes { get; set; } = 20;
    public int HoldSeconds { get; set; } = 4;
    public string LogDir { get; set; } = Path.Combine(AppContext.BaseDirectory, "logs");
    public string? SyncFile { get; set; }
    public string Role { get; set; } = "TruthTaunter";
    public HashSet<int> TruthTurns { get; } = new() { 2, 4, 6, 8, 10 };
    public int ArmySize { get; set; } = 4;
    public int WalkX { get; set; } = 220;
    public int WalkY { get; set; } = 380;
    public bool ShowHelp { get; set; }

    public static CliOptions Parse(string[] args)
    {
        CliOptions opts = new();

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Missing value for {arg}");

            switch (arg)
            {
                case "-h":
                case "--help":
                    opts.ShowHelp = true;
                    break;
                case "--mode":
                    opts.Mode = Next().ToLowerInvariant();
                    break;
                case "--user":
                    opts.Username = Next();
                    break;
                case "--pass":
                    opts.Password = Next();
                    break;
                case "--server":
                    opts.Server = Next();
                    break;
                case "--map":
                    opts.Map = Next();
                    break;
                case "--cell":
                    opts.Cell = Next();
                    break;
                case "--pad":
                    opts.Pad = Next();
                    break;
                case "--target":
                    opts.Target = Next();
                    break;
                case "--duration-min":
                    opts.DurationMinutes = int.Parse(Next());
                    break;
                case "--hold-sec":
                    opts.HoldSeconds = int.Parse(Next());
                    break;
                case "--log-dir":
                    opts.LogDir = Next();
                    break;
                case "--sync-file":
                    opts.SyncFile = Next();
                    break;
                case "--role":
                    opts.Role = Next();
                    break;
                case "--truth-turns":
                    opts.TruthTurns.Clear();
                    foreach (string tok in Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (int.TryParse(tok, out int t))
                            opts.TruthTurns.Add(t);
                    }
                    break;
                case "--army-size":
                    opts.ArmySize = int.Parse(Next());
                    break;
                case "--walk-x":
                    opts.WalkX = int.Parse(Next());
                    break;
                case "--walk-y":
                    opts.WalkY = int.Parse(Next());
                    break;
            }
        }

        return opts;
    }

    public static void PrintUsage()
    {
        Console.WriteLine("""
        MacSkua.PacketPoC — Standalone .NET 10 Raw TCP SmartFoxServer Client for AQW
        © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

        Modes:
          --mode observe        Milestone 1: HTTP login -> SFS handshake -> stay connected 15-30m & log ext/anim/aura
          --mode combat-test    Milestone 2: Join private room, walk, cast skills 1-5 + Scroll of Enrage, log GameState
          --mode ultra-speaker  Milestone 3: Hybrid 1v3 Ultra First Speaker (TruthTaunter + shared .sync file)
          --mode self-test      Offline loopback verification of Milestones 1-3 against mock SmartFoxServer

        Options:
          --user <name>         AQW username (or env AQW_USER)
          --pass <pass>         AQW password (or env AQW_PASS)
          --server <name>       Server name (default: Artix)
          --map <map-room>      Target private map, e.g. ultraspeaker-9999 or bossmap-9999
          --cell <cell>         Target cell (default: Enter; Boss for ultra-speaker)
          --pad <pad>           Target pad (default: Spawn; Left for ultra-speaker)
          --target <name>       Optional monster name filter for combat-test
          --duration-min <min>  Run duration in minutes (default: 20)
          --log-dir <dir>       Packet log output directory
          --sync-file <path>    Shared .sync file path for hybrid 1v3 MacSkua army coordination
          --role <name>         Ultra Speaker role label (default: TruthTaunter)
          --truth-turns <list>  Comma-separated turn numbers to taunt, e.g. 2,4,6,8 (empty = every Truth turn)
          --army-size <n>       Expected army size in .sync (default: 4)
          --hold-sec <sec>      Hold duration for self-test (default: 4)
        """);
    }
}
