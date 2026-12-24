// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.Text;
using System.Text.Json;

namespace MacSkua.PacketPoC.Protocol;

public sealed class PacketLogger : IDisposable
{
    private readonly StreamWriter? _allWriter;
    private readonly StreamWriter? _interestingWriter;
    private readonly bool _diskLoggingEnabled;
    private readonly object _lock = new();
    private long _inboundCount;
    private long _outboundCount;
    private long _interestingCount;
    private long _compressedCount;

    public string AllLogPath { get; }
    public string InterestingLogPath { get; }

    public long InboundCount => Interlocked.Read(ref _inboundCount);
    public long OutboundCount => Interlocked.Read(ref _outboundCount);
    public long InterestingCount => Interlocked.Read(ref _interestingCount);
    public long CompressedCount => Interlocked.Read(ref _compressedCount);

    public PacketLogger(string logDirectory, string sessionTag, bool enableDiskLogging = true)
    {
        _diskLoggingEnabled = enableDiskLogging;
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string safeTag = SanitizeFileName(sessionTag);

        AllLogPath = Path.Combine(logDirectory, $"packets_{safeTag}_{stamp}.jsonl");
        InterestingLogPath = Path.Combine(logDirectory, $"ext_anim_aura_{safeTag}_{stamp}.jsonl");

        if (_diskLoggingEnabled)
        {
            Directory.CreateDirectory(logDirectory);
            UTF8Encoding utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
            _allWriter = new StreamWriter(new FileStream(AllLogPath, FileMode.Create, FileAccess.Write, FileShare.Read), utf8NoBom)
            {
                AutoFlush = false
            };
            _interestingWriter = new StreamWriter(new FileStream(InterestingLogPath, FileMode.Create, FileAccess.Write, FileShare.Read), utf8NoBom)
            {
                AutoFlush = false
            };
        }
    }

    public void LogInbound(DecodedPacket packet)
    {
        Interlocked.Increment(ref _inboundCount);
        if (packet.WasCompressed)
            Interlocked.Increment(ref _compressedCount);

        bool isInteresting = IsInterestingPacket(packet);
        if (isInteresting)
            Interlocked.Increment(ref _interestingCount);

        if (!_diskLoggingEnabled || _allWriter is null)
            return;

        string line = JsonSerializer.Serialize(new
        {
            ts = packet.Timestamp.ToString("O"),
            dir = "IN",
            kind = packet.Kind.ToString(),
            cmd = packet.Command,
            z = packet.WasCompressed,
            bytes = packet.RawByteLength,
            payload = packet.Content
        });

        lock (_lock)
        {
            _allWriter.WriteLine(line);
            if (isInteresting)
                _interestingWriter?.WriteLine(line);
        }
    }

    public void LogOutbound(string payload)
    {
        Interlocked.Increment(ref _outboundCount);
        if (!_diskLoggingEnabled || _allWriter is null)
            return;

        (PacketKind kind, string cmd) = AqwPacketCodec.Classify(payload);
        string line = JsonSerializer.Serialize(new
        {
            ts = DateTimeOffset.UtcNow.ToString("O"),
            dir = "OUT",
            kind = kind.ToString(),
            cmd,
            z = false,
            bytes = Encoding.UTF8.GetByteCount(payload),
            payload
        });

        lock (_lock)
        {
            _allWriter.WriteLine(line);
        }
    }

    private static bool IsInterestingPacket(DecodedPacket packet)
    {
        if (packet.Kind == PacketKind.JsonExt)
        {
            return packet.Command is "ct" or "sAct" or "event" or "moveToArea" or "mtls" or "dropItem" or "addItems" or "getDrop"
                || packet.Content.Contains("\"anims\"", StringComparison.Ordinal)
                || packet.Content.Contains("\"aura", StringComparison.Ordinal);
        }

        if (packet.Kind == PacketKind.StringExt)
        {
            return packet.Command is "uotls" or "chatm" or "warning" or "server" or "loginResponse";
        }

        return false;
    }

    private static string SanitizeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "session";
        StringBuilder sb = new(name.Length);
        foreach (char c in name)
        {
            sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_');
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _allWriter?.Flush();
            _interestingWriter?.Flush();
            _allWriter?.Dispose();
            _interestingWriter?.Dispose();
        }
    }
}
