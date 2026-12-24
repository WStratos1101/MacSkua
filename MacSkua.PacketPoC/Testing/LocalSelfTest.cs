// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.Net;
using System.Net.Sockets;
using System.Text;
using MacSkua.PacketPoC.Actions;
using MacSkua.PacketPoC.Protocol;
using MacSkua.PacketPoC.State;
using MacSkua.PacketPoC.Ultra;

namespace MacSkua.PacketPoC.Testing;

/// <summary>
/// Offline loopback self-test verifying Milestones 1, 2, and 3 end-to-end against a mock SmartFoxServer:
/// - SFS verChk/apiOK/login/loginResponse/autoJoin/firstJoin handshake
/// - Z-compressed Zlib packet decompression & logging
/// - GameState parsing (moveToArea, sAct, ct HP/MP/auras/anims, dropItem, getDrop, event zoneSet)
/// - Walk, skills 1-5 + Scroll of Enrage (i1), and Ultra Speaker hybrid TruthTaunter + .sync bridge
/// </summary>
public static class LocalSelfTest
{
    public static async Task<int> RunAsync(string logDir, int holdSeconds, CancellationToken ct)
    {
        Console.WriteLine("=== MacSkua.PacketPoC Local Loopback Self-Test ===");

        List<string> serverReceived = new();
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using CancellationTokenSource serverCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task serverTask = Task.Run(() => RunMockSfsServerAsync(listener, serverReceived, serverCts.Token), CancellationToken.None);

        string syncPath = Path.Combine(logDir, "ultraspeaker_selftest.sync");
        using PacketLogger logger = new(logDir, "selftest");
        await using SmartFoxClient client = new(logger);

        GameState state = new() { Username = "PoCTruth" };
        GameStateUpdater updater = new(state);
        client.PacketReceived += updater.Apply;

        // Milestone 1: Handshake
        await client.ConnectAndHandshakeAsync("127.0.0.1", port, "PoCTruth", "mock_token_123", ct: ct).ConfigureAwait(false);
        Console.WriteLine($"[M1] Handshake OK -> {client.IsConnected}, User={state.Username} (uid={state.UserId})");

        AqwActions actions = new(client, state);

        // Milestone 2 & 3: Ultra Speaker Hybrid Runner with .sync file
        UltraSpeakerConfig cfg = new(
            RoomMap: "ultraspeaker-9999",
            Cell: "Boss",
            Pad: "Left",
            Role: "TruthTaunter",
            TruthTauntTurns: new HashSet<int> { 2 },
            SyncFilePath: syncPath,
            ExpectedArmySize: 1,
            SafeZoneX: 220,
            SafeZoneY: 380,
            CenterX: 480,
            CenterY: 360,
            MaxDuration: TimeSpan.FromSeconds(Math.Max(3, holdSeconds)));

        UltraSpeakerHybridRunner runner = new(state, actions, cfg);
        await runner.RunAsync(ct).ConfigureAwait(false);

        // Pick up dropped item from Milestone 2
        if (state.Drops.Count > 0)
        {
            int dropId = state.Drops.Keys.First();
            await actions.PickupDropAsync(dropId, ct).ConfigureAwait(false);
            await Task.Delay(250, ct).ConfigureAwait(false);
        }

        Console.WriteLine($"[State] {state.FormatSummary()}");
        Console.WriteLine($"[Logs]  All={logger.AllLogPath} ({logger.InboundCount} in / {logger.OutboundCount} out / {logger.CompressedCount} zlib / {logger.InterestingCount} ext-anim-aura)");
        Console.WriteLine($"[Ultra] Turns={runner.TurnsObserved}, TruthTauntsCast={runner.TruthTauntsCast}, ZoneWalks={runner.ZoneWalksPerformed}");

        await client.DisconnectAsync().ConfigureAwait(false);
        await serverCts.CancelAsync().ConfigureAwait(false);
        try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false); } catch { }

        bool ok =
            state.MapName == "ultraspeaker" &&
            state.RoomId == 42 &&
            state.Hp == 3200 &&
            state.Monsters.ContainsKey(1) &&
            logger.CompressedCount >= 1 &&
            runner.TurnsObserved >= 2 &&
            runner.TruthTauntsCast >= 1 &&
            runner.ZoneWalksPerformed >= 1 &&
            serverReceived.Any(p => p.Contains("i1>m:1", StringComparison.Ordinal)) &&
            serverReceived.Any(p => p.Contains("%xt%zm%mv%", StringComparison.Ordinal)) &&
            File.Exists(syncPath);

        Console.WriteLine(ok ? "=== SELF-TEST PASSED ===" : "=== SELF-TEST FAILED ===");
        return ok ? 0 : 1;
    }

    private static async Task RunMockSfsServerAsync(TcpListener listener, List<string> received, CancellationToken ct)
    {
        try
        {
            using TcpClient accepted = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            using NetworkStream stream = accepted.GetStream();

            byte[] buf = new byte[4096];
            List<byte> frame = new();
            bool sentCombatScript = false;

            while (!ct.IsCancellationRequested)
            {
                int read = await stream.ReadAsync(buf, ct).ConfigureAwait(false);
                if (read == 0)
                    break;

                for (int i = 0; i < read; i++)
                {
                    if (buf[i] != 0)
                    {
                        frame.Add(buf[i]);
                        continue;
                    }

                    string msg = Encoding.UTF8.GetString(frame.ToArray());
                    frame.Clear();
                    received.Add(msg);

                    if (msg.Contains("action='verChk'", StringComparison.Ordinal))
                    {
                        await SendAsync(stream, "<msg t='sys'><body action='apiOK' r='0'></body></msg>", ct).ConfigureAwait(false);
                    }
                    else if (msg.Contains("action='login'", StringComparison.Ordinal))
                    {
                        await SendAsync(stream, "%xt%loginResponse%-1%true%777%PoCTruth%Welcome%2026-12-23%", ct).ConfigureAwait(false);
                    }
                    else if (msg.Contains("%tfer%", StringComparison.Ordinal) && !sentCombatScript)
                    {
                        sentCombatScript = true;
                        _ = Task.Run(() => PushMockUltraSpeakerFlowAsync(stream, ct), CancellationToken.None);
                    }
                    else if (msg.Contains("%getDrop%", StringComparison.Ordinal))
                    {
                        await SendAsync(stream, "{\"t\":\"xt\",\"b\":{\"r\":42,\"o\":{\"cmd\":\"getDrop\",\"ItemID\":9001,\"bSuccess\":1,\"iQty\":1,\"iQtyNow\":2}}}", ct).ConfigureAwait(false);
                    }
                }
            }
        }
        catch
        {
            // Expected on cancellation
        }
    }

    private static async Task PushMockUltraSpeakerFlowAsync(NetworkStream stream, CancellationToken ct)
    {
        try
        {
            // 1. moveToArea (compressed Z-packet to test zlib unpacker)
            string moveToArea = """
            {"t":"xt","b":{"r":42,"o":{"cmd":"moveToArea","strMapName":"ultraspeaker","areaName":"ultraspeaker-9999","areaId":42,"mondef":[{"MonID":500,"strMonName":"The First Speaker"}],"monmap":[{"MonMapID":1,"MonID":500,"strFrame":"Boss"}],"monBranch":[{"MonMapID":1,"intHP":1200000,"intHPMax":1200000,"intState":2}],"uoBranch":[{"uoName":"PoCTruth","intHP":3500,"intHPMax":3500,"intMP":100,"intMPMax":100,"intState":2,"strFrame":"Boss","strPad":"Left","tx":480,"ty":360}]}}}
            """.Trim();
            await SendAsync(stream, AqwPacketCodec.PackZPacket(moveToArea), ct).ConfigureAwait(false);

            // 2. sAct (skills 0..5 including i1 Scroll of Enrage)
            string sAct = """
            {"t":"xt","b":{"r":42,"o":{"cmd":"sAct","actions":{"active":[{"ref":"aa","nam":"Auto Attack","cd":2000,"mp":0,"tgt":"h"},{"ref":"a1","nam":"Skill 1","cd":3000,"mp":10,"tgt":"h"},{"ref":"a2","nam":"Skill 2","cd":5000,"mp":15,"tgt":"h"},{"ref":"a3","nam":"Skill 3","cd":8000,"mp":20,"tgt":"h"},{"ref":"a4","nam":"Skill 4","cd":12000,"mp":25,"tgt":"h"},{"ref":"i1","nam":"Scroll of Enrage","cd":10000,"mp":0,"tgt":"h"}]}}}}
            """.Trim();
            await SendAsync(stream, sAct, ct).ConfigureAwait(false);

            await Task.Delay(350, ct).ConfigureAwait(false);

            // 3. Turn 1: Listen + Equalize aura + drop
            string ct1 = """
            {"t":"xt","b":{"r":42,"o":{"cmd":"ct","p":{"poctruth":{"intHP":3200,"intHPMax":3500,"intMP":90,"intMPMax":100,"intState":2,"sta":{"$tha":0.35}}},"m":{"1":{"intHP":1150000,"intHPMax":1200000,"intState":2}},"a":[{"cmd":"aura+","tInf":"p:777","auras":[{"nam":"Equalize","val":1,"dur":6}]}],"anims":[{"cInf":"m:1","msg":"You shall listen."}]}}}
            """.Trim();
            await SendAsync(stream, ct1, ct).ConfigureAwait(false);

            string drop = """
            {"t":"xt","b":{"r":42,"o":{"cmd":"dropItem","items":{"9001":{"ItemID":9001,"sName":"Malgor Insignia","iQty":1}}}}}
            """.Trim();
            await SendAsync(stream, drop, ct).ConfigureAwait(false);

            await Task.Delay(450, ct).ConfigureAwait(false);

            // 4. Safe-zone event
            string zoneEvt = """
            {"t":"xt","b":{"r":42,"o":{"cmd":"event","args":{"zoneSet":"A"}}}}
            """.Trim();
            await SendAsync(stream, zoneEvt, ct).ConfigureAwait(false);

            await Task.Delay(350, ct).ConfigureAwait(false);

            // 5. Turn 2: Truth -> TruthTaunter should fire Scroll of Enrage (i1)
            string ct2 = """
            {"t":"xt","b":{"r":42,"o":{"cmd":"ct","p":{"poctruth":{"intHP":3200,"intHPMax":3500,"intMP":95,"intMPMax":100,"intState":2}},"m":{"1":{"intHP":1080000,"intHPMax":1200000,"intState":2}},"a":[{"cmd":"aura+","tInf":"p:777","auras":[{"nam":"Truth","val":1,"dur":8}]}],"anims":[{"cInf":"m:1","msg":"I will make you see the truth."}]}}}
            """.Trim();
            await SendAsync(stream, ct2, ct).ConfigureAwait(false);
        }
        catch
        {
            // Cancelled
        }
    }

    private static async Task SendAsync(NetworkStream stream, string payload, CancellationToken ct)
    {
        byte[] frame = AqwPacketCodec.EncodeFrame(payload);
        await stream.WriteAsync(frame, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }
}
