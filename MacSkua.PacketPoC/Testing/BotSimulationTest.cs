// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MacSkua.PacketPoC.Actions;
using MacSkua.PacketPoC.Protocol;
using MacSkua.PacketPoC.State;
using MacSkua.PacketPoC.Ultra;

namespace MacSkua.PacketPoC.Testing;

/// <summary>
/// Comprehensive system-level verification suite for SKADI's dynamic script parser, universal ClassSync
/// (both 2-phase EquipClassSync and 1-phase UltraCustomClassSync), WaitForArmy (pre-join &amp; post-join),
/// exact locked-room tfer, ChooseBestCell, and multi-boss combat mechanics.
/// </summary>
public static class BotSimulationTest
{
    public static async Task<int> RunAsync(string workDir, CancellationToken ct)
    {
        Console.WriteLine("=== SKADI System-Level Multi-Script Verification Suite ===");
        if (Directory.Exists(workDir))
            Directory.Delete(workDir, recursive: true);
        Directory.CreateDirectory(workDir);

        bool suite1 = RunParserSuite(Path.Combine(workDir, "parser"));
        bool suite2 = await RunUltraSpeakerV2SimAsync(Path.Combine(workDir, "sim_v2"), ct);
        bool suite3 = await RunUltraSpeakerV3SimAsync(Path.Combine(workDir, "sim_v3"), ct);
        bool suite4 = await RunUltraDageV3SimAsync(Path.Combine(workDir, "sim_dage_v3"), ct);
        bool suite5 = await RunBugRegressionSuiteAsync(Path.Combine(workDir, "sim_reg"), ct);

        bool allPassed = suite1 && suite2 && suite3 && suite4 && suite5;
        Console.WriteLine();
        Console.WriteLine("--- Suite Summary ---");
        Console.WriteLine($"Suite 1 (Universal Script Parser + .cfg): {(suite1 ? "PASS" : "FAIL")}");
        Console.WriteLine($"Suite 2 (4-Acc UltraSpeakerv2 2-Phase):   {(suite2 ? "PASS" : "FAIL")}");
        Console.WriteLine($"Suite 3 (4-Acc 10UltraSpeakerv3 1-Phase): {(suite3 ? "PASS" : "FAIL")}");
        Console.WriteLine($"Suite 4 (4-Acc 9UltraDagev3 Multi-Boss):  {(suite4 ? "PASS" : "FAIL")}");
        Console.WriteLine($"Suite 5 (8-Bug Audit Regression Suite):   {(suite5 ? "PASS" : "FAIL")}");
        Console.WriteLine(allPassed ? "=== ALL SYSTEM SUITES PASSED ===" : "=== SYSTEM VERIFICATION FAILED ===");
        return allPassed ? 0 : 1;
    }

    private static bool RunParserSuite(string dir)
    {
        Console.WriteLine("\n[Suite 1] Universal SkuaScriptProfileParser verification...");
        Directory.CreateDirectory(dir);

        // Create a mock .cfg for UltraSpeaker-v2 with custom username pinning
        File.WriteAllText(Path.Combine(dir, "UltraSpeaker-v2.cfg"),
            "Options:ArmySize=4\n" +
            "Options:Taunter1=Lord of Order\n" +
            "Options:Taunter2=StoneCrusher\n" +
            "Options:Taunter3=ArchPaladin\n" +
            "Options:Class1=ArchPaladin,artieestratos\n" +
            "Options:Class2=StoneCrusher\n" +
            "Options:Class3=Lord of Order\n" +
            "Options:Class4=Verus DoomKnight\n");

        SkuaBotProfile pV2 = SkuaScriptProfileParser.ParseSource(SampleUltraSpeakerV2, "UltraSpeakerv2.cs", dir);
        SkuaBotProfile pV3 = SkuaScriptProfileParser.ParseSource(SampleUltraSpeakerV3, "10UltraSpeakerv3.cs", dir);
        SkuaBotProfile pV1 = SkuaScriptProfileParser.ParseSource(SampleUltraSpeakerV1, "UltraSpeaker.cs", dir);
        SkuaBotProfile pDageV3 = SkuaScriptProfileParser.ParseSource(SampleUltraDageV3, "9UltraDagev3.cs", dir);
        SkuaBotProfile pDarkonV4 = SkuaScriptProfileParser.ParseSource(SampleUltraDarkonV4, "UltraDarkonv4.cs", dir);
        SkuaBotProfile pDageV1 = SkuaScriptProfileParser.ParseSource(SampleUltraDageV1, "UltraDage.cs", dir);
        SkuaBotProfile pAstral = SkuaScriptProfileParser.ParseSource(SampleAstralV1, "AstralEmpyrean.cs", dir);

        bool okV2 = pV2.ClassSyncFile == "speaker_class-v2.sync"
            && pV2.WaitSyncFile == "ultra_speaker.sync"
            && !pV2.HasPreJoinWait
            && pV2.TargetMap == "ultraspeaker"
            && pV2.ScriptArmySize == 4
            && pV2.ClassSlots.Length == 4
            && pV2.PreferredAssignments.TryGetValue("artieestratos", out string? pin) && pin == "ArchPaladin"
            && pV2.UsesTimerTaunt
            && pV2.TauntClasses.Count == 3;

        bool okV3 = pV3.ClassSyncFile == "ultra_speaker_class-v3.sync"
            && pV3.WaitSyncFile == "ultra_speaker.sync"
            && pV3.HasPreJoinWait
            && pV3.TargetMap == "ultraspeaker"
            && pV3.ClassSlots.Length == 4
            && !pV3.UsesTimerTaunt;

        bool okV1 = pV1.ClassSyncFile == "speaker_class.sync"
            && pV1.WaitSyncFile == "ultra_speaker.sync"
            && !pV1.HasPreJoinWait
            && pV1.TargetMap == "ultraspeaker"
            && pV1.ClassSlots.Length == 4;

        bool okDage = pDageV3.ClassSyncFile == "ultra_dage_class-v3.sync"
            && pDageV3.WaitSyncFile == "ultra_dage.sync"
            && pDageV3.HasPreJoinWait
            && pDageV3.TargetMap == "ultradage"
            && pDageV3.TargetBoss == "Dage the Dark Lord"
            && pDageV3.CompletionSyncFile == "UltraDageCompletion.sync"
            && pDageV3.ClassSlots.Length == 4
            && pDageV3.TauntClasses.Contains("Verus DoomKnight")
            && pDageV3.DecayClasses.Contains("Lord of Order");

        bool okDarkon = pDarkonV4.ClassSyncFile == "ultra_darkon_v4_class.sync"
            && pDarkonV4.WaitSyncFile == "ultra_darkon_v4_wait.sync"
            && pDarkonV4.TargetMap == "ultradarkon";

        bool okDageV1 = pDageV1.ClassSyncFile == "dage_class.sync"
            && pDageV1.WaitSyncFile == "ultra_dage.sync"
            && pDageV1.ClassSlots.Length == 4
            && pDageV1.ClassSlots[2].Contains("StoneCrusher");

        bool okAstral = pAstral.WaitSyncFile == "AstralEmpyrean.sync"
            && pAstral.TargetMap == "astralshrine";

        Console.WriteLine($"  UltraSpeakerv2 (.cfg + v2 sync): {okV2}");
        Console.WriteLine($"  10UltraSpeakerv3 (v3 sync):      {okV3}");
        Console.WriteLine($"  UltraSpeaker v1 (v1 sync):       {okV1}");
        Console.WriteLine($"  9UltraDagev3 (multi-boss):       {okDage}");
        Console.WriteLine($"  UltraDarkonv4 (const syncs):     {okDarkon}");
        Console.WriteLine($"  UltraDage v1 (local string[]):   {okDageV1}");
        Console.WriteLine($"  AstralEmpyrean (nested parens):  {okAstral}");

        return okV2 && okV3 && okV1 && okDage && okDarkon && okDageV1 && okAstral;
    }

    private static async Task<bool> RunUltraSpeakerV2SimAsync(string workDir, CancellationToken ct)
    {
        Console.WriteLine("\n[Suite 2] 4-Account UltraSpeakerv2.cs (2-Phase EquipClassSync + Post-Join WaitForArmy)...");
        Directory.CreateDirectory(workDir);
        string skuaDir = Path.Combine(workDir, "Skua");
        SkuaSyncCoordinator sync = new(skuaDir);
        SkuaBotProfile profile = SkuaScriptProfileParser.ParseSource(SampleUltraSpeakerV2, "UltraSpeakerv2.cs", workDir);

        ConcurrentBag<(string User, string Packet)> serverPackets = new();
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using CancellationTokenSource simCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task serverTask = Task.Run(() => RunMultiClientMockServerAsync(listener, "ultraspeaker-98745", "ultraspeaker", "The First Speaker", "Boss", pushSpeakerTurns: false, serverPackets, simCts.Token), CancellationToken.None);

        string launcherFullMap = "whitemap-90728";
        string? LauncherMapProvider(string query) =>
            query.StartsWith("map:", StringComparison.OrdinalIgnoreCase)
                ? (launcherFullMap.StartsWith(query["map:".Length..] + "-", StringComparison.OrdinalIgnoreCase) ? launcherFullMap : null)
                : launcherFullMap;

        bool launcherClassSyncDone = false;
        bool launcherWaitForArmyDone = false;

        // Mock Launcher running UltraSpeakerv2.cs (2-phase EquipClassSync WITHOUT initial READY|, then Join, then WaitForArmy)
        Task launcherTask = Task.Run(async () =>
        {
            string classSyncPath = Path.Combine(sync.OptionsDir, "speaker_class-v2.sync");
            long ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            // Phase 1: write WITHOUT "READY|" prefix (exact EquipClassSync behavior!)
            File.WriteAllText(classSyncPath, $"vergstratos:ArchPaladin,StoneCrusher,Lord of Order,Verus DoomKnight:{ts}\n");

            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(15);
            while (DateTimeOffset.UtcNow < deadline && !simCts.IsCancellationRequested)
            {
                string[] lines = File.Exists(classSyncPath) ? File.ReadAllLines(classSyncPath) : [];
                if (lines.Count(l => l.Split(':').Length >= 3) >= 4)
                    break;
                await Task.Delay(100, simCts.Token);
            }

            // Phase 2: flip vergstratos to READY|
            List<string> updated = File.ReadAllLines(classSyncPath)
                .Where(l => !l.StartsWith("vergstratos:", StringComparison.OrdinalIgnoreCase))
                .ToList();
            updated.Add($"vergstratos:READY|ArchPaladin,StoneCrusher,Lord of Order,Verus DoomKnight:{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}");
            File.WriteAllLines(classSyncPath, updated);

            deadline = DateTimeOffset.UtcNow.AddSeconds(15);
            while (DateTimeOffset.UtcNow < deadline && !simCts.IsCancellationRequested)
            {
                if (File.ReadAllLines(classSyncPath).Count(l => l.Contains("READY|")) >= 4)
                {
                    launcherClassSyncDone = true;
                    break;
                }
                await Task.Delay(100, simCts.Token);
            }

            // UltraSpeakerv2 joins ultraspeaker BEFORE WaitForArmy!
            await Task.Delay(300, simCts.Token);
            launcherFullMap = "ultraspeaker-98745";

            string waitPath = Path.Combine(sync.SkuaDataDir, "ultra_speaker.sync");
            File.WriteAllText(waitPath, $"vergstratos|Verus DoomKnight:1:{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}\n");

            deadline = DateTimeOffset.UtcNow.AddSeconds(15);
            while (DateTimeOffset.UtcNow < deadline && !simCts.IsCancellationRequested)
            {
                if (File.ReadAllLines(waitPath).Count(l => l.Contains(":1:")) >= 4)
                {
                    launcherWaitForArmyDone = true;
                    break;
                }
                await Task.Delay(100, simCts.Token);
            }
        }, simCts.Token);

        string[] skadiUsers = ["artieestratos", "lunastratos", "mariestratos"];
        await RunSkadiClientsAsync(skadiUsers, port, profile, sync, LauncherMapProvider, durationSec: 6, simCts.Token);
        await launcherTask;
        await simCts.CancelAsync();
        try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2), ct); } catch { }

        bool wrongV3FileNotCreated = !File.Exists(Path.Combine(sync.OptionsDir, "ultra_speaker_class-v3.sync"));
        bool allJoinedExact = skadiUsers.All(u => serverPackets.Any(p => p.User == u && p.Packet.Contains("%tfer%" + u + "%ultraspeaker-98745%", StringComparison.OrdinalIgnoreCase)));
        bool noWrong9999 = !serverPackets.Any(p => p.Packet.Contains("ultraspeaker-9999", StringComparison.OrdinalIgnoreCase));
        bool noGoto = !serverPackets.Any(p => p.Packet.Contains("%goto%", StringComparison.OrdinalIgnoreCase));
        bool timerTauntFired = serverPackets.Any(p => p.Packet.Contains("i1>m:1", StringComparison.Ordinal));

        Console.WriteLine($"  2-Phase EquipClassSync 4/4:       {launcherClassSyncDone}");
        Console.WriteLine($"  Post-Join WaitForArmy 4/4:        {launcherWaitForArmyDone}");
        Console.WriteLine($"  Zero stale v3 sync file created:  {wrongV3FileNotCreated}");
        Console.WriteLine($"  All 3 joined ultraspeaker-98745:  {allJoinedExact}");
        Console.WriteLine($"  Zero -9999 & zero /goto:          {noWrong9999 && noGoto}");
        Console.WriteLine($"  Timer taunt (i1) fired:           {timerTauntFired}");

        return launcherClassSyncDone && launcherWaitForArmyDone && wrongV3FileNotCreated && allJoinedExact && noWrong9999 && noGoto && timerTauntFired;
    }

    private static async Task<bool> RunUltraSpeakerV3SimAsync(string workDir, CancellationToken ct)
    {
        Console.WriteLine("\n[Suite 3] 4-Account 10UltraSpeakerv3.cs (1-Phase CustomClassSync + Pre/Post WaitForArmy)...");
        Directory.CreateDirectory(workDir);
        string skuaDir = Path.Combine(workDir, "Skua");
        SkuaSyncCoordinator sync = new(skuaDir);
        SkuaBotProfile profile = SkuaScriptProfileParser.ParseSource(SampleUltraSpeakerV3, "10UltraSpeakerv3.cs", workDir);

        ConcurrentBag<(string User, string Packet)> serverPackets = new();
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using CancellationTokenSource simCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task serverTask = Task.Run(() => RunMultiClientMockServerAsync(listener, "ultraspeaker-79277", "ultraspeaker", "The First Speaker", "Boss", pushSpeakerTurns: true, serverPackets, simCts.Token), CancellationToken.None);

        string launcherFullMap = "whitemap-32411";
        string? LauncherMapProvider(string query) =>
            query.StartsWith("map:", StringComparison.OrdinalIgnoreCase)
                ? (launcherFullMap.StartsWith(query["map:".Length..] + "-", StringComparison.OrdinalIgnoreCase) ? launcherFullMap : null)
                : launcherFullMap;

        bool launcherPhase1Reached = false;
        Task launcherTask = Task.Run(async () =>
        {
            long ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            string classSyncPath = Path.Combine(sync.OptionsDir, "ultra_speaker_class-v3.sync");
            File.WriteAllText(classSyncPath, $"vergstratos:READY|ArchPaladin,Lord of Order,StoneCrusher,Verus DoomKnight:{ts}\n");

            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(15);
            while (DateTimeOffset.UtcNow < deadline && !simCts.IsCancellationRequested)
            {
                if (File.ReadAllLines(classSyncPath).Count(l => l.Contains("READY|")) >= 4)
                    break;
                await Task.Delay(100, simCts.Token);
            }

            string waitPath = Path.Combine(sync.SkuaDataDir, "ultra_speaker.sync");
            File.WriteAllText(waitPath, $"vergstratos|Verus DoomKnight:1:{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}\n");

            deadline = DateTimeOffset.UtcNow.AddSeconds(15);
            while (DateTimeOffset.UtcNow < deadline && !simCts.IsCancellationRequested)
            {
                if (File.ReadAllLines(waitPath).Count(l => l.Contains(":1:")) >= 4)
                {
                    launcherPhase1Reached = true;
                    break;
                }
                await Task.Delay(100, simCts.Token);
            }

            await Task.Delay(250, simCts.Token);
            launcherFullMap = "ultraspeaker-79277";
        }, simCts.Token);

        string[] skadiUsers = ["artieestratos", "lunastratos", "mariestratos"];
        await RunSkadiClientsAsync(skadiUsers, port, profile, sync, LauncherMapProvider, durationSec: 7, simCts.Token);
        await launcherTask;
        await simCts.CancelAsync();
        try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2), ct); } catch { }

        string waitContent = File.Exists(Path.Combine(sync.SkuaDataDir, "ultra_speaker.sync"))
            ? File.ReadAllText(Path.Combine(sync.SkuaDataDir, "ultra_speaker.sync"))
            : string.Empty;

        bool noUserPipe = !waitContent.Contains("UserPipeClass", StringComparison.OrdinalIgnoreCase);
        bool allJoinedExact = skadiUsers.All(u => serverPackets.Any(p => p.User == u && p.Packet.Contains("%tfer%" + u + "%ultraspeaker-79277%", StringComparison.OrdinalIgnoreCase)));
        bool listenTaunt = serverPackets.Any(p => p.User == "artieestratos" && p.Packet.Contains("i1>m:1", StringComparison.Ordinal));
        bool truthTaunt1 = serverPackets.Any(p => p.User == "lunastratos" && p.Packet.Contains("i1>m:1", StringComparison.Ordinal));
        bool truthTaunt2 = serverPackets.Any(p => p.User == "mariestratos" && p.Packet.Contains("i1>m:1", StringComparison.Ordinal));

        Console.WriteLine($"  Pre-Join WaitForArmy 4/4:         {launcherPhase1Reached}");
        Console.WriteLine($"  Zero UserPipeClass:               {noUserPipe}");
        Console.WriteLine($"  All 3 joined ultraspeaker-79277:  {allJoinedExact}");
        Console.WriteLine($"  Listen + Truth1 + Truth2 taunts:  {listenTaunt && truthTaunt1 && truthTaunt2}");

        return launcherPhase1Reached && noUserPipe && allJoinedExact && listenTaunt && truthTaunt1 && truthTaunt2;
    }

    private static async Task<bool> RunUltraDageV3SimAsync(string workDir, CancellationToken ct)
    {
        Console.WriteLine("\n[Suite 4] 4-Account 9UltraDagev3.cs (Different Boss, Auto-ChooseBestCell, CompletionSync)...");
        Directory.CreateDirectory(workDir);
        string skuaDir = Path.Combine(workDir, "Skua");
        SkuaSyncCoordinator sync = new(skuaDir);
        SkuaBotProfile profile = SkuaScriptProfileParser.ParseSource(SampleUltraDageV3, "9UltraDagev3.cs", workDir);

        ConcurrentBag<(string User, string Packet)> serverPackets = new();
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using CancellationTokenSource simCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task serverTask = Task.Run(() => RunMultiClientMockServerAsync(listener, "ultradage-54321", "ultradage", "Dage the Dark Lord", "Boss", pushSpeakerTurns: false, serverPackets, simCts.Token), CancellationToken.None);

        string launcherFullMap = "whitemap-11111";
        string? LauncherMapProvider(string query) =>
            query.StartsWith("map:", StringComparison.OrdinalIgnoreCase)
                ? (launcherFullMap.StartsWith(query["map:".Length..] + "-", StringComparison.OrdinalIgnoreCase) ? launcherFullMap : null)
                : launcherFullMap;

        bool launcherWaitOk = false;
        Task launcherTask = Task.Run(async () =>
        {
            long ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            string classSyncPath = Path.Combine(sync.OptionsDir, "ultra_dage_class-v3.sync");
            File.WriteAllText(classSyncPath, $"vergstratos:READY|ArchPaladin,King's Echo,Lord of Order,Verus DoomKnight:{ts}\n");

            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(15);
            while (DateTimeOffset.UtcNow < deadline && !simCts.IsCancellationRequested)
            {
                if (File.ReadAllLines(classSyncPath).Count(l => l.Contains("READY|")) >= 4)
                    break;
                await Task.Delay(100, simCts.Token);
            }

            string waitPath = Path.Combine(sync.SkuaDataDir, "ultra_dage.sync");
            File.WriteAllText(waitPath, $"vergstratos|King's Echo:1:{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}\n");

            deadline = DateTimeOffset.UtcNow.AddSeconds(15);
            while (DateTimeOffset.UtcNow < deadline && !simCts.IsCancellationRequested)
            {
                if (File.ReadAllLines(waitPath).Count(l => l.Contains(":1:")) >= 4)
                {
                    launcherWaitOk = true;
                    break;
                }
                await Task.Delay(100, simCts.Token);
            }

            await Task.Delay(250, simCts.Token);
            launcherFullMap = "ultradage-54321";
        }, simCts.Token);

        string[] skadiUsers = ["artieestratos", "lunastratos", "mariestratos"];
        await RunSkadiClientsAsync(skadiUsers, port, profile, sync, LauncherMapProvider, durationSec: 6, simCts.Token);
        await launcherTask;
        await simCts.CancelAsync();
        try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2), ct); } catch { }

        bool allJoinedDage = skadiUsers.All(u => serverPackets.Any(p => p.User == u && p.Packet.Contains("%tfer%" + u + "%ultradage-54321%", StringComparison.OrdinalIgnoreCase)));
        bool allJumpedBossCell = skadiUsers.All(u => serverPackets.Any(p => p.User == u && p.Packet.Contains("%moveToCell%77%Boss%", StringComparison.OrdinalIgnoreCase)));
        bool completionSeeded = File.Exists(Path.Combine(sync.OptionsDir, "UltraDageCompletion.sync"));
        bool attackedBoss = serverPackets.Any(p => p.Packet.Contains(">m:1%wvz%", StringComparison.Ordinal));

        Console.WriteLine($"  ultra_dage_class-v3 + Wait 4/4:   {launcherWaitOk}");
        Console.WriteLine($"  All 3 joined ultradage-54321:     {allJoinedDage}");
        Console.WriteLine($"  Auto ChooseBestCell -> Boss:      {allJumpedBossCell}");
        Console.WriteLine($"  UltraDageCompletion.sync seeded:  {completionSeeded}");
        Console.WriteLine($"  Boss combat skills cast:          {attackedBoss}");

        return launcherWaitOk && allJoinedDage && allJumpedBossCell && completionSeeded && attackedBoss;
    }

    private static async Task<bool> RunBugRegressionSuiteAsync(string workDir, CancellationToken ct)
    {
        Console.WriteLine("\n[Suite 5] 8-Bug Audit Regression Verification...");
        Directory.CreateDirectory(workDir);

        // 1) JSON uotls updates OtherPlayers cell/pad
        GameState st = new() { Username = "artieestratos", UserId = 141444 };
        GameStateUpdater upd = new(st);
        string otherUotls = """{"t":"xt","b":{"r":77,"o":{"cmd":"uotls","unm":"vergstratos","o":{"strFrame":"Boss","strPad":"Left"}}}}""";
        upd.Apply(new DecodedPacket(DateTimeOffset.UtcNow, PacketKind.JsonExt, false, "uotls", otherUotls, otherUotls.Length));
        bool jsonOtherPlayerTracked = st.OtherPlayers.TryGetValue("vergstratos", out var pos) && pos.Cell == "Boss" && pos.Pad == "Left";

        // 2) Stale WaitForArmy entries from 120s ago must NOT phantom-pass
        SkuaSyncCoordinator sync = new(Path.Combine(workDir, "Skua"));
        long oldTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 120;
        string staleWaitFile = Path.Combine(sync.SkuaDataDir, "stale_test.sync");
        File.WriteAllLines(staleWaitFile, [
            $"a1|ArchPaladin:1:{oldTs}",
            $"a2|Lord of Order:1:{oldTs}",
            $"a3|StoneCrusher:1:{oldTs}",
            $"a4|Verus DoomKnight:1:{oldTs}"
        ]);
        using CancellationTokenSource shortCts = new(TimeSpan.FromMilliseconds(900));
        bool staleDidNotPhantomPass = false;
        try
        {
            bool res = await sync.RunWaitForArmyAsync(st, "ArchPaladin", armySize: 4, "stale_test.sync", log: null, shortCts.Token);
            staleDidNotPhantomPass = !res;
        }
        catch (OperationCanceledException)
        {
            staleDidNotPhantomPass = true; // Correctly waited instead of phantom-passing!
        }

        // 3) CastScrollOfEnrageAsync must NEVER redirect to p:{UserId} even when sAct has i1 as Potions(f)
        ConcurrentBag<(string User, string Packet)> bag = new();
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using CancellationTokenSource srvCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task srvTask = Task.Run(() => RunMultiClientMockServerAsync(listener, "ultraspeaker-98745", "ultraspeaker", "The First Speaker", "Boss", false, bag, srvCts.Token), CancellationToken.None);

        bool scrollForcedHostile = false;
        bool equippedStateUpdated = false;
        bool exactAreaVerified = false;
        bool geiaScrollSent = false;
        bool respawnSent = false;
        await using (SmartFoxClient sfs = new())
        {
            GameState cState = new() { Username = "artieestratos" };
            GameStateUpdater cUpd = new(cState);
            sfs.PacketReceived += cUpd.Apply;
            await sfs.ConnectAndHandshakeAsync("127.0.0.1", port, "artieestratos", "tok", ct: ct);
            await Task.Delay(150, ct);
            await sfs.SendRawAsync($"%xt%zm%retrieveInventory%2%{cState.UserId}%", ct);
            await Task.Delay(200, ct);

            // Verify EquipUsableItemAsync sends real AQW geia packet (scroll/517) instead of ignored equipItem
            AqwActions actions = new(sfs, cState);
            await actions.EquipUsableItemAsync("Scroll of Enrage", ct);
            geiaScrollSent = bag.Any(p => p.Packet.Contains("%geia%2%scroll%517%", StringComparison.Ordinal));

            // Simulate live Twilly sAct sending i1:Potions(f)
            cState.Skills[5].TargetType = "f";
            await actions.CastScrollOfEnrageAsync(1, ct);
            await Task.Delay(150, ct);
            scrollForcedHostile = bag.Any(p => p.Packet.Contains("i1>m:1%wvz%", StringComparison.Ordinal))
                && !bag.Any(p => p.Packet.Contains("i1>p:", StringComparison.Ordinal));

            // Verify RespawnAsync sends %xt%zm%resPlayerTimed%
            await actions.RespawnAsync(ct);
            await Task.Delay(100, ct);
            respawnSent = bag.Any(p => p.Packet.Contains("%resPlayerTimed%", StringComparison.Ordinal));

            // Simulate equipItem updating GameState.Inventory.Equipped
            await actions.EquipClassByNameAsync("ArchPaladin", ct);
            equippedStateUpdated = SkuaSyncCoordinator.GetRealEquippedClass(cState) == "ArchPaladin";

            // Exact room check: pretend already in ultraspeaker-11111, must wait for ultraspeaker-98745
            lock (cState.SyncRoot)
            {
                cState.MapName = "ultraspeaker";
                cState.AreaName = "ultraspeaker-11111";
            }
            bool joined = await actions.JoinAndWaitAsync("ultraspeaker-98745", "Boss", "Left", ct: ct);
            exactAreaVerified = joined && cState.AreaName == "ultraspeaker-98745";
        }

        await srvCts.CancelAsync();
        try { await srvTask.WaitAsync(TimeSpan.FromSeconds(2), ct); } catch { }

        // 4) QuestIds & DropNames parsing
        SkuaBotProfile v2Quest = SkuaScriptProfileParser.ParseSource(SampleUltraSpeakerV2WithQuest, "UltraSpeakerv2.cs", workDir);
        bool questAndDropParsed = v2Quest.QuestIds.Contains(9173) && v2Quest.DropNames.Contains("The First Speaker Silenced");

        Console.WriteLine($"  Bug #1 Scroll i1 forced m:1 (not p:self): {scrollForcedHostile}");
        Console.WriteLine($"  Bug #2 Stale WaitForArmy ignored:         {staleDidNotPhantomPass}");
        Console.WriteLine($"  Bug #3 Exact AreaName room verified:      {exactAreaVerified}");
        Console.WriteLine($"  Bug #4 EquipClass updates GameState:      {equippedStateUpdated}");
        Console.WriteLine($"  Bug #5 JSON uotls updates OtherPlayers:   {jsonOtherPlayerTracked}");
        Console.WriteLine($"  Bug #7 QuestIds & DropNames parsed:       {questAndDropParsed}");
        Console.WriteLine($"  Live #1 Consumable geia (scroll/517):     {geiaScrollSent}");
        Console.WriteLine($"  Live #2 Auto-Respawn resPlayerTimed:      {respawnSent}");

        return scrollForcedHostile && staleDidNotPhantomPass && exactAreaVerified &&
               equippedStateUpdated && jsonOtherPlayerTracked && questAndDropParsed &&
               geiaScrollSent && respawnSent;
    }

    private static Task RunSkadiClientsAsync(
        string[] skadiUsers,
        int port,
        SkuaBotProfile profile,
        SkuaSyncCoordinator sync,
        Func<string, string?> launcherMapProvider,
        int durationSec,
        CancellationToken ct)
    {
        Task[] tasks = skadiUsers.Select(user => Task.Run(async () =>
        {
            await using SmartFoxClient sfs = new();
            GameState state = new() { Username = user };
            GameStateUpdater updater = new(state);
            sfs.PacketReceived += updater.Apply;

            await sfs.ConnectAndHandshakeAsync("127.0.0.1", port, user, "mock_tok", ct: ct);

            await Task.Delay(180, ct);
            await sfs.SendRawAsync($"%xt%zm%retrieveInventory%2%{state.UserId}%", ct);
            DateTimeOffset invDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
            while (!state.InventoryLoaded && DateTimeOffset.UtcNow < invDeadline)
                await Task.Delay(40, ct);

            AqwActions actions = new(sfs, state);
            SkadiBotRunner bot = new();
            await bot.RunBotAsync(
                profile,
                state,
                actions,
                sfs,
                sync,
                fallbackArmySize: 4,
                launcherMapProvider: launcherMapProvider,
                skillPreset: null,
                log: _ => { },
                endAt: DateTimeOffset.UtcNow.AddSeconds(durationSec),
                ct: ct);
        }, ct)).ToArray();

        return Task.WhenAll(tasks);
    }

    private static async Task RunMultiClientMockServerAsync(
        TcpListener listener,
        string expectedBossRoom,
        string expectedBossMap,
        string bossName,
        string bossCell,
        bool pushSpeakerTurns,
        ConcurrentBag<(string User, string Packet)> logBag,
        CancellationToken ct)
    {
        int nextUid = 1000;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client = await listener.AcceptTcpClientAsync(ct);
                int uid = Interlocked.Increment(ref nextUid);
                _ = Task.Run(() => HandleClientAsync(client, uid, expectedBossRoom, expectedBossMap, bossName, bossCell, pushSpeakerTurns, logBag, ct), CancellationToken.None);
            }
        }
        catch { }
    }

    private static async Task HandleClientAsync(
        TcpClient client,
        int uid,
        string expectedBossRoom,
        string expectedBossMap,
        string bossName,
        string bossCell,
        bool pushSpeakerTurns,
        ConcurrentBag<(string User, string Packet)> logBag,
        CancellationToken ct)
    {
        using (client)
        using (NetworkStream stream = client.GetStream())
        {
            byte[] buf = new byte[4096];
            List<byte> frame = new();
            string username = "unknown";
            bool bossFlowStarted = false;

            try
            {
                while (!ct.IsCancellationRequested)
                {
                    int read = await stream.ReadAsync(buf, ct);
                    if (read == 0) break;

                    for (int i = 0; i < read; i++)
                    {
                        if (buf[i] != 0)
                        {
                            frame.Add(buf[i]);
                            continue;
                        }

                        string msg = Encoding.UTF8.GetString(frame.ToArray());
                        frame.Clear();

                        if (msg.Contains("action='verChk'"))
                        {
                            await SendAsync(stream, "<msg t='sys'><body action='apiOK' r='0'></body></msg>", ct);
                        }
                        else if (msg.Contains("action='login'"))
                        {
                            int s = msg.IndexOf("SPIDER#0001~", StringComparison.Ordinal);
                            if (s >= 0)
                            {
                                string rest = msg[(s + "SPIDER#0001~".Length)..];
                                int tilde = rest.IndexOf('~');
                                if (tilde > 0) username = rest[..tilde];
                            }
                            logBag.Add((username, msg));
                            await SendAsync(stream, $"%xt%loginResponse%-1%true%{uid}%{username}%Welcome%", ct);
                        }
                        else
                        {
                            logBag.Add((username, msg));

                            if (msg.Contains("%firstJoin%"))
                            {
                                string battleon = """
                                {"t":"xt","b":{"r":2,"o":{"cmd":"moveToArea","strMapName":"battleon","areaName":"battleon-1","areaId":2,"mondef":[],"monmap":[],"monBranch":[],"uoBranch":[{"uoName":"__USER__","entID":__UID__,"intHP":4000,"intHPMax":4000,"intMP":100,"intMPMax":100,"intState":1,"strFrame":"Enter","strPad":"Spawn"}]}}}
                                """.Trim().Replace("__USER__", username).Replace("__UID__", uid.ToString());
                                await SendAsync(stream, AqwPacketCodec.PackZPacket(battleon), ct);
                            }
                            else if (msg.Contains("%retrieveInventory%"))
                            {
                                string inv = """
                                {"t":"xt","b":{"r":2,"o":{"cmd":"loadInventoryBig","items":[{"ItemID":1,"CharItemID":1,"sName":"UserPipeClass","iQty":1,"bEquip":0,"sType":"Class"},{"ItemID":101,"CharItemID":11,"sName":"ArchPaladin","iQty":1,"bEquip":0,"sType":"Class"},{"ItemID":102,"CharItemID":12,"sName":"Lord of Order","iQty":1,"bEquip":0,"sType":"Class"},{"ItemID":103,"CharItemID":13,"sName":"StoneCrusher","iQty":1,"bEquip":1,"sType":"Class"},{"ItemID":104,"CharItemID":14,"sName":"Verus DoomKnight","iQty":1,"bEquip":0,"sType":"Class"},{"ItemID":105,"CharItemID":15,"sName":"King's Echo","iQty":1,"bEquip":0,"sType":"Class"},{"ItemID":12917,"CharItemID":21,"sName":"Scroll of Enrage","iQty":99,"bEquip":0,"sType":"Item","sLink":"scroll","sMeta":"517"},{"ItemID":12918,"CharItemID":22,"sName":"Scroll of Decay","iQty":99,"bEquip":0,"sType":"Item","sLink":"scroll","sMeta":"518"}]}}}
                                """.Trim();
                                await SendAsync(stream, inv, ct);
                                await SendAsync(stream, "%xt%server%-1%Character load complete.%", ct);
                            }
                            else if (msg.Contains("%tfer%") && msg.Contains(expectedBossRoom) && !bossFlowStarted)
                            {
                                bossFlowStarted = true;
                                string area = """
                                {"t":"xt","b":{"r":77,"o":{"cmd":"moveToArea","strMapName":"__MAP__","areaName":"__ROOM__","areaId":77,"mondef":[{"MonID":500,"strMonName":"__BOSS__"}],"monmap":[{"MonMapID":1,"MonID":500,"strFrame":"__CELL__"}],"monBranch":[{"MonMapID":1,"intHP":10000000,"intHPMax":10000000,"intState":2}],"uoBranch":[{"uoName":"__USER__","entID":__UID__,"intHP":4000,"intHPMax":4000,"intMP":100,"intMPMax":100,"intState":2,"strFrame":"Enter","strPad":"Spawn"}]}}}
                                """.Trim()
                                    .Replace("__MAP__", expectedBossMap)
                                    .Replace("__ROOM__", expectedBossRoom)
                                    .Replace("__BOSS__", bossName)
                                    .Replace("__CELL__", bossCell)
                                    .Replace("__USER__", username)
                                    .Replace("__UID__", uid.ToString());
                                await SendAsync(stream, AqwPacketCodec.PackZPacket(area), ct);
                                if (pushSpeakerTurns)
                                    _ = Task.Run(() => PushBossTurnsAsync(stream, ct), CancellationToken.None);
                            }
                        }
                    }
                }
            }
            catch { }
        }
    }

    private static async Task PushBossTurnsAsync(NetworkStream stream, CancellationToken ct)
    {
        try
        {
            await Task.Delay(700, ct);
            await SendAsync(stream, """{"t":"xt","b":{"r":77,"o":{"cmd":"ct","anims":[{"cInf":"m:1","msg":"You shall listen."}]}}}""", ct);
            await Task.Delay(600, ct);
            await SendAsync(stream, """{"t":"xt","b":{"r":77,"o":{"cmd":"ct","anims":[{"cInf":"m:1","msg":"I will make you see the truth."}]}}}""", ct);
            await Task.Delay(600, ct);
            await SendAsync(stream, """{"t":"xt","b":{"r":77,"o":{"cmd":"ct","anims":[{"cInf":"m:1","msg":"I will make you see the truth."}]}}}""", ct);
        }
        catch { }
    }

    private static async Task SendAsync(NetworkStream stream, string payload, CancellationToken ct)
    {
        byte[] frame = AqwPacketCodec.EncodeFrame(payload);
        await stream.WriteAsync(frame, ct);
        await stream.FlushAsync(ct);
    }

    private const string SampleUltraSpeakerV2 = """
        public class UltraSpeakerv2 {
            public string OptionsStorage = "UltraSpeaker-v2";
            private double tauntOffsetSeconds = 0;
            private const double tauntIntervalSeconds = 12.0;
            public List<IOption> Options = new() {
                new Option<int>("ArmySize", "Army Size", "How many", 4),
                new Option<string>("Taunter1", "T1", "desc", "Lord of Order"),
                new Option<string>("Taunter2", "T2", "desc", "StoneCrusher"),
                new Option<string>("Taunter3", "T3", "desc", "ArchPaladin"),
                new Option<string>("Class1", "C1", "desc", "ArchPaladin"),
                new Option<string>("Class2", "C2", "desc", "StoneCrusher"),
                new Option<string>("Class3", "C3", "desc", "Lord of Order"),
                new Option<string>("Class4", "C4", "desc", "Verus DoomKnight"),
            };
            void Prep() { UltraGeneral.EquipPresetClasses(Ultra, Bot, "speaker_class-v2.sync"); }
            void Fight() {
                Core.Join("ultraspeaker");
                Ultra.WaitForArmy(armySize - 1, "ultra_speaker.sync");
                Core.ChooseBestCell("The First Speaker");
            }
        }
        """;

    private const string SampleUltraSpeakerV3 = """
        public class UltraSpeakerv3 {
            private const string ListenTaunter = "ArchPaladin";
            private const string TruthTaunter1 = "Lord of Order";
            private const string TruthTaunter2 = "StoneCrusher";
            private const string TruthTaunter3 = "Verus DoomKnight";
            private static readonly string[][] UltraClassesByRole = {
                new[] { ListenTaunter },
                new[] { TruthTaunter1 },
                new[] { TruthTaunter2 },
                new[] { TruthTaunter3 }
            };
            void Prep() { UltraCustomClassSync.CustomClassSync(Ultra, Bot, classSlots, 4, "ultra_speaker_class-v3.sync", false); }
            void Fight() {
                const string map = "ultraspeaker";
                const string boss = "The First Speaker";
                const string waitSyncFile = "ultra_speaker.sync";
                C.Join("Whitemap");
                UltraWaitForArmy.Instance.NewWaitForArmy(armySize - 1, waitSyncFile, useSkill: false);
                Engine.Join(map);
                UltraWaitForArmy.Instance.NewWaitForArmy(armySize - 1, waitSyncFile, useSkill: true);
            }
        }
        """;

    private const string SampleUltraSpeakerV1 = """
        public class UltraSpeaker {
            void Prep() {
                string[] classes = comp switch {
                    _ => new[] { "ArchPaladin", "Legion Revenant", "Lord of Order", "Verus DoomKnight" },
                };
                Ultra.EquipClassSync(classes, 4, "speaker_class.sync");
            }
            void Kill() {
                Core.Join("ultraspeaker");
                Ultra.WaitForArmy(3, "ultra_speaker.sync");
                Core.ChooseBestCell("The First Speaker");
            }
        }
        """;

    private const string SampleUltraDageV3 = """
        public class UltraDagev3 {
            private const string Taunter1 = "Verus DoomKnight";
            private const string Taunter2 = "ArchPaladin";
            private const string Decayer = "Lord of Order";
            private const string Dps1 = "King's Echo";
            private static readonly string[][] UltraClassesByRole = {
                new[] { Taunter1 },
                new[] { Taunter2 },
                new[] { Decayer },
                new[] { Dps1 }
            };
            void Prep() { UltraCustomClassSync.CustomClassSync(Ultra, Bot, classSlots, 4, "ultra_dage_class-v3.sync", false); }
            void Fight() {
                const string map = "ultradage";
                const string boss = "Dage the Dark Lord";
                const string waitSyncFile = "ultra_dage.sync";
                const string completionSyncFile = "UltraDageCompletion.sync";
                int armySize = 4;
                C.Join("Whitemap");
                UltraWaitForArmy.Instance.NewWaitForArmy(armySize - 1, waitSyncFile, useSkill: false);
                Engine.Join(map);
                UltraWaitForArmy.Instance.NewWaitForArmy(armySize - 1, waitSyncFile, useSkill: true);
                Engine.ChooseBestCell(boss);
            }
        }
        """;

    private const string SampleUltraDarkonV4 = """
        public class UltraDarkonv4 {
            private const string ClassSyncFile = "ultra_darkon_v4_class.sync";
            private const string WaitSyncFile = "ultra_darkon_v4_wait.sync";
            void Fight() {
                Engine.Join("ultradarkon");
            }
        }
        """;

    private const string SampleUltraDageV1 = """
        public class UltraDage {
            void Prep() {
                string[] dpsOptions = new[] { "Archfiend", "Infinity Knight", "StoneCrusher" };
                string[][] classes = new[] {
                    new[] { "Chaos Avenger" },
                    new[] { "ArchPaladin" },
                    dpsOptions,
                    dpsOptions
                };
                Ultra.EquipClassSync(classes, 4, "dage_class.sync");
            }
            void Kill() {
                Core.Join("ultradage");
                Ultra.WaitForArmy(3, "ultra_dage.sync");
            }
        }
        """;

    private const string SampleAstralV1 = """
        public class AstralEmpyrean {
            void Fight() {
                const string map = "astralshrine";
                Core.Join(map);
                Ultra.WaitForArmy((int)Bot.Config!.Get<Players>("PlayerCount") - 1, "AstralEmpyrean.sync");
            }
        }
        """;

    private const string SampleUltraSpeakerV2WithQuest = """
        public class UltraSpeakerv2 {
            void Fight() {
                C.EnsureAccept(9173);
                C.AddDrop("The First Speaker Silenced");
                Core.Join("ultraspeaker");
                Ultra.WaitForArmy(3, "ultra_speaker.sync");
            }
        }
        """;
}
