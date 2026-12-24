// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.Net.Sockets;
using System.Text;

namespace MacSkua.PacketPoC.Protocol;

public sealed class SmartFoxLoginRejectedException : InvalidOperationException
{
    public string? RequiredVersion { get; }

    public SmartFoxLoginRejectedException(string serverMessage, string? requiredVersion = null)
        : base($"SmartFox login rejected: {serverMessage}")
    {
        RequiredVersion = requiredVersion;
    }
}

public sealed class SmartFoxClient : IAsyncDisposable
{
    private readonly PacketLogger? _logger;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private TcpClient? _tcp;
    private NetworkStream? _stream;
    private CancellationTokenSource? _sessionCts;
    private Task? _readLoopTask;
    private Task? _keepAliveTask;

    private TaskCompletionSource<bool>? _apiOkTcs;
    private TaskCompletionSource<string>? _loginResponseTcs;

    public bool IsConnected => _tcp?.Connected == true && _stream is not null;
    public DateTimeOffset ConnectedAtUtc { get; private set; }
    public DateTimeOffset LastInboundUtc { get; private set; }
    public string? DisconnectedReason { get; private set; }

    public event Action<DecodedPacket>? PacketReceived;
    public event Action<string>? Disconnected;

    public SmartFoxClient(PacketLogger? logger = null)
    {
        _logger = logger;
    }

    public async Task ConnectAndHandshakeAsync(
        string host,
        int port,
        string username,
        string token,
        int sfsVersion = 157,
        string clientVersion = "5.31",
        bool sendAutoJoin = false,
        bool sendFirstJoin = true,
        Action<string>? onStepLog = null,
        CancellationToken ct = default)
    {
        await DisconnectAsync().ConfigureAwait(false);

        _tcp = new TcpClient { NoDelay = true };
        _tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);

        await _tcp.ConnectAsync(host, port, ct).ConfigureAwait(false);
        _stream = _tcp.GetStream();
        ConnectedAtUtc = DateTimeOffset.UtcNow;
        LastInboundUtc = ConnectedAtUtc;
        DisconnectedReason = null;
        onStepLog?.Invoke($"[TCP] Socket connected to {host}:{port}");

        _apiOkTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _loginResponseTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        _sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _readLoopTask = Task.Run(() => ReadLoopAsync(_sessionCts.Token), CancellationToken.None);

        // 1. SmartFoxServer 1.x version check
        string verChk = $"<msg t='sys'><body action='verChk' r='0'><ver v='{sfsVersion}' /></body></msg>";
        await SendRawAsync(verChk, ct).ConfigureAwait(false);
        onStepLog?.Invoke($"[TCP] Sent verChk (v={sfsVersion}), waiting for apiOK...");

        using (CancellationTokenSource verTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            verTimeout.CancelAfter(TimeSpan.FromSeconds(15));
            await _apiOkTcs.Task.WaitAsync(verTimeout.Token).ConfigureAwait(false);
        }
        onStepLog?.Invoke("[TCP] Received apiOK.");

        // 2. SmartFoxServer login into AQW zone_master
        // AQW production servers require the SPIDER#0001~{username}~{version} nick envelope.
        string safeClientVer = string.IsNullOrWhiteSpace(clientVersion) ? "5.31" : clientVersion.Trim();
        string sfsNick = $"SPIDER#0001~{username}~{safeClientVer}";
        string loginXml =
            $"<msg t='sys'><body action='login' r='0'><login z='zone_master'>" +
            $"<nick><![CDATA[{sfsNick}]]></nick>" +
            $"<pword><![CDATA[{token}]]></pword>" +
            $"</login></body></msg>";
        await SendRawAsync(loginXml, ct).ConfigureAwait(false);
        onStepLog?.Invoke($"[TCP] Sent login ({sfsNick}), waiting for loginResponse...");

        string loginResp;
        using (CancellationTokenSource loginTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            loginTimeout.CancelAfter(TimeSpan.FromSeconds(20));
            loginResp = await _loginResponseTcs.Task.WaitAsync(loginTimeout.Token).ConfigureAwait(false);
        }

        string[] lrParts = loginResp.Split('%', StringSplitOptions.None);
        // Format: "" | "xt" | "loginResponse" | roomId | okFlag ("true"/"1" or "false"/"0") | userId | ... | message
        string okFlag = lrParts.Length > 4 ? lrParts[4].Trim() : string.Empty;
        bool loginOk = okFlag.Equals("true", StringComparison.OrdinalIgnoreCase) || okFlag == "1";
        if (!loginOk)
        {
            string serverMsg = lrParts.Length > 7 ? string.Join(" ", lrParts.Skip(7)).Trim() : loginResp;
            throw new SmartFoxLoginRejectedException(serverMsg, TryParseRequiredVersion(serverMsg));
        }
        onStepLog?.Invoke("[TCP] Received loginResponse (OK).");

        // 3. Optional autoJoin & AQW firstJoin
        if (sendAutoJoin)
        {
            await SendRawAsync("<msg t='sys'><body action='autoJoin' r='-1'></body></msg>", ct).ConfigureAwait(false);
        }

        if (sendFirstJoin)
        {
            await SendRawAsync("%xt%zm%firstJoin%1%", ct).ConfigureAwait(false);
            await SendRawAsync("%xt%zm%cmd%1%ignoreList%$clearAll%", ct).ConfigureAwait(false);
            onStepLog?.Invoke("[TCP] Sent firstJoin.");
        }

        _keepAliveTask = Task.Run(() => KeepAliveLoopAsync(_sessionCts.Token), CancellationToken.None);
    }

    public async Task SendRawAsync(string payload, CancellationToken ct = default)
    {
        if (_stream is null || !IsConnected)
            throw new InvalidOperationException("SmartFox TCP client is not connected.");

        byte[] frame = AqwPacketCodec.EncodeFrame(payload);
        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _stream.WriteAsync(frame, ct).ConfigureAwait(false);
            await _stream.FlushAsync(ct).ConfigureAwait(false);
            _logger?.LogOutbound(payload);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        byte[] readBuffer = new byte[8192];
        List<byte> frameBuffer = new(4096);
        string reason = "closed";

        try
        {
            NetworkStream stream = _stream!;
            while (!ct.IsCancellationRequested)
            {
                int bytesRead = await stream.ReadAsync(readBuffer, ct).ConfigureAwait(false);
                if (bytesRead == 0)
                {
                    reason = "remote EOF";
                    break;
                }

                LastInboundUtc = DateTimeOffset.UtcNow;

                for (int i = 0; i < bytesRead; i++)
                {
                    byte b = readBuffer[i];
                    if (b != 0)
                    {
                        frameBuffer.Add(b);
                        continue;
                    }

                    if (frameBuffer.Count == 0)
                        continue;

                    byte[] packetBytes = frameBuffer.ToArray();
                    frameBuffer.Clear();

                    DecodedPacket packet = AqwPacketCodec.DecodeFrame(packetBytes);
                    _logger?.LogInbound(packet);
                    HandleHandshakeSignals(packet);

                    try
                    {
                        PacketReceived?.Invoke(packet);
                    }
                    catch
                    {
                        // Keep transport loop resilient to subscriber exceptions
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            reason = "cancelled";
        }
        catch (Exception ex)
        {
            reason = $"{ex.GetType().Name}: {ex.Message}";
        }
        finally
        {
            DisconnectedReason = reason;
            _apiOkTcs?.TrySetException(new IOException($"Disconnected before apiOK ({reason})."));
            _loginResponseTcs?.TrySetException(new IOException($"Disconnected before loginResponse ({reason})."));
            Disconnected?.Invoke(reason);
        }
    }

    private void HandleHandshakeSignals(DecodedPacket packet)
    {
        if (packet.Kind == PacketKind.Xml)
        {
            if (packet.Command == "apiOK" || packet.Content.Contains("action='apiOK'", StringComparison.Ordinal) || packet.Content.Contains("action=\"apiOK\"", StringComparison.Ordinal))
            {
                _apiOkTcs?.TrySetResult(true);
            }
            else if (packet.Command == "apiKO")
            {
                _apiOkTcs?.TrySetException(new InvalidOperationException($"SmartFox apiKO: {packet.Content}"));
            }
            else if (packet.Command == "logKO")
            {
                _loginResponseTcs?.TrySetException(new InvalidOperationException($"SmartFox logKO: {packet.Content}"));
            }
        }
        else if (packet.Kind == PacketKind.StringExt && packet.Command == "loginResponse")
        {
            _loginResponseTcs?.TrySetResult(packet.Content);
        }
    }

    public static string? TryParseRequiredVersion(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return null;

        System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(
            message,
            @"version\s+(\d+(?:\.\d+)+)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    private async Task KeepAliveLoopAsync(CancellationToken ct)
    {
        try
        {
            using PeriodicTimer timer = new(TimeSpan.FromSeconds(45));
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                if (!IsConnected)
                    break;

                // Lightweight AQW idle heartbeat (prevents AFK kick during 15-30m observe runs)
                await SendRawAsync("%xt%zm%afk%1%false%", ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // ReadLoop handles disconnect reporting
        }
    }

    public async Task DisconnectAsync()
    {
        if (_sessionCts is not null)
        {
            try { await _sessionCts.CancelAsync().ConfigureAwait(false); } catch { }
        }

        try { _stream?.Close(); } catch { }
        try { _tcp?.Close(); } catch { }

        if (_readLoopTask is not null)
        {
            try { await _readLoopTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
        }

        if (_keepAliveTask is not null)
        {
            try { await _keepAliveTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
        }

        _stream?.Dispose();
        _tcp?.Dispose();
        _sessionCts?.Dispose();

        _stream = null;
        _tcp = null;
        _sessionCts = null;
        _readLoopTask = null;
        _keepAliveTask = null;
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
        _sendLock.Dispose();
    }
}
