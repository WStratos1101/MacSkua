// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace MacSkua.PacketPoC.Protocol;

public enum PacketKind
{
    Xml,
    JsonExt,
    StringExt,
    Raw
}

public sealed record DecodedPacket(
    DateTimeOffset Timestamp,
    PacketKind Kind,
    bool WasCompressed,
    string Command,
    string Content,
    int RawByteLength);

public static class AqwPacketCodec
{
    // Generous safety cap mirroring CaptureProxy.
    private const int MaxDecompressedPacketBytes = 16 * 1024 * 1024;
    private const string Base64Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

    public static bool TryUnpackZPacket(string raw, out string unpacked)
    {
        unpacked = raw;
        if (string.IsNullOrEmpty(raw) || raw[0] != 'Z')
            return false;

        try
        {
            int end = raw.Length;
            while (end > 1 && raw[end - 1] == '=')
                end--;

            byte[] compressed = new byte[(end - 1) * 3 / 4];
            if (compressed.Length < 8)
                return false;

            int bits = 0;
            int bitCount = 0;
            int count = 0;

            for (int i = 1; i < end; i++)
            {
                char c = raw[i];
                if (c > 255)
                    return false;

                bits = (bits << 6) | Math.Max(0, Base64Alphabet.IndexOf(c));
                bitCount += 6;
                if (bitCount >= 8)
                {
                    bitCount -= 8;
                    compressed[count++] = (byte)(bits >> bitCount);
                }
            }

            using MemoryStream input = new(compressed, 0, count);
            using ZLibStream zlib = new(input, CompressionMode.Decompress);
            using MemoryStream output = new();
            byte[] buffer = new byte[8192];
            int read;
            while ((read = zlib.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (read > MaxDecompressedPacketBytes - output.Length)
                    return false;
                output.Write(buffer, 0, read);
            }

            unpacked = Encoding.UTF8.GetString(output.GetBuffer().AsSpan(0, (int)output.Length));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string PackZPacket(string content)
    {
        using MemoryStream output = new();
        using (ZLibStream zlib = new(output, CompressionMode.Compress, leaveOpen: true))
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(content);
            zlib.Write(utf8, 0, utf8.Length);
        }

        return "Z" + Convert.ToBase64String(output.ToArray());
    }

    public static byte[] EncodeFrame(string payload)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(payload);
        byte[] frame = new byte[utf8.Length + 1];
        Buffer.BlockCopy(utf8, 0, frame, 0, utf8.Length);
        frame[^1] = 0; // SmartFoxServer 1.x null terminator
        return frame;
    }

    public static DecodedPacket DecodeFrame(ReadOnlySpan<byte> rawBytes)
    {
        string rawString = Encoding.UTF8.GetString(rawBytes);
        bool compressed = TryUnpackZPacket(rawString, out string content);
        (PacketKind kind, string command) = Classify(content);

        return new DecodedPacket(
            Timestamp: DateTimeOffset.UtcNow,
            Kind: kind,
            WasCompressed: compressed,
            Command: command,
            Content: content,
            RawByteLength: rawBytes.Length);
    }

    public static (PacketKind Kind, string Command) Classify(string content)
    {
        if (string.IsNullOrEmpty(content))
            return (PacketKind.Raw, string.Empty);

        char first = content[0];
        if (first == '<')
        {
            string action = ExtractXmlAttribute(content, "action");
            return (PacketKind.Xml, string.IsNullOrEmpty(action) ? "xml" : action);
        }

        if (first == '{')
        {
            string cmd = ExtractJsonCommand(content);
            return (PacketKind.JsonExt, string.IsNullOrEmpty(cmd) ? "json" : cmd);
        }

        if (content.StartsWith("%xt%", StringComparison.Ordinal))
        {
            string[] parts = content.Split('%', StringSplitOptions.RemoveEmptyEntries);
            string cmd = parts.Length >= 2 ? parts[1] : "xt";
            if (cmd == "zm" && parts.Length >= 3)
                cmd = parts[2];
            return (PacketKind.StringExt, cmd);
        }

        return (PacketKind.Raw, "raw");
    }

    private static string ExtractXmlAttribute(string xml, string attr)
    {
        string token = $"{attr}='";
        int idx = xml.IndexOf(token, StringComparison.Ordinal);
        char quote = '\'';
        if (idx < 0)
        {
            token = $"{attr}=\"";
            idx = xml.IndexOf(token, StringComparison.Ordinal);
            quote = '"';
        }
        if (idx < 0)
            return string.Empty;

        int start = idx + token.Length;
        int end = xml.IndexOf(quote, start);
        return end > start ? xml[start..end] : string.Empty;
    }

    private static string ExtractJsonCommand(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("b", out JsonElement b) &&
                b.TryGetProperty("o", out JsonElement o) &&
                o.TryGetProperty("cmd", out JsonElement cmd) &&
                cmd.ValueKind == JsonValueKind.String)
            {
                return cmd.GetString() ?? "json";
            }
        }
        catch
        {
            // Ignore malformed JSON
        }

        return "json";
    }
}
