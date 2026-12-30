// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using Skua.Core.Models;
using Skua.Core.Utils;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Flash;

/// <summary>
/// Extracts full map cell (frame label) lists directly from AQW map SWF files for headless SKADI
/// sessions without running Flash. Parses SWF tag 86 (DefineSceneAndFrameLabelData) and tag 43
/// (FrameLabel) from uncompressed (FWS) and zlib-compressed (CWS) SWFs, and persists results to
/// an atomic local JSON cache so each map SWF is downloaded at most once.
/// </summary>
public static class SwfMapCellsProvider
{
    private const string MapBaseUrl = "https://game.aq.com/game/gamefiles/maps/";
    private static readonly string CachePath = Path.Combine(ClientFileSources.SkuaDIR, "mapcells.json");

    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly object CacheIoLock = new();
    private static readonly ConcurrentDictionary<string, string[]> MemoryCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, Task<string[]>> InFlight = new(StringComparer.OrdinalIgnoreCase);
    private static int _cacheLoaded;

    private static HttpClient CreateHttpClient()
    {
        HttpClient client = new(new HostAllowlistHandler(new HttpClientHandler()))
        {
            Timeout = TimeSpan.FromSeconds(8)
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://game.aq.com/game/gamefiles/");
        return client;
    }

    /// <summary>
    /// Returns the frame labels (cell names) for a map SWF path such as
    /// <c>Battleon/town-Battleon-7Nov23.swf</c>, or an empty array on timeout/unsupported format.
    /// Never throws.
    /// </summary>
    public static Task<string[]> GetLabelsAsync(string? mapFile, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(mapFile))
            return Task.FromResult(Array.Empty<string>());

        string key = mapFile.Split('?', 2)[0].Trim().TrimStart('/');
        if (string.IsNullOrEmpty(key) || key.Contains("..", StringComparison.Ordinal))
            return Task.FromResult(Array.Empty<string>());

        EnsureDiskCacheLoaded();
        if (MemoryCache.TryGetValue(key, out string[]? cached))
            return Task.FromResult(cached);

        return InFlight.GetOrAdd(key, k => FetchAndCacheAsync(k, ct));
    }

    private static async Task<string[]> FetchAndCacheAsync(string key, CancellationToken ct)
    {
        try
        {
            if (!Uri.TryCreate(MapBaseUrl + key, UriKind.Absolute, out Uri? uri) || !HostAllowlist.IsAllowedUri(uri))
                return Array.Empty<string>();

            using HttpResponseMessage resp = await Http.GetAsync(uri, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return Array.Empty<string>();

            byte[] swfBytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            string[] labels = ParseSwfLabels(swfBytes);
            if (labels.Length > 0)
            {
                MemoryCache[key] = labels;
                SaveDiskCache();
            }
            return labels;
        }
        catch
        {
            return Array.Empty<string>();
        }
        finally
        {
            InFlight.TryRemove(key, out _);
        }
    }

    /// <summary>
    /// Parses SWF main-timeline frame labels from an uncompressed (FWS) or zlib-compressed (CWS) SWF buffer.
    /// Returns an empty array for LZMA (ZWS) or malformed buffers so callers fall back cleanly.
    /// </summary>
    public static string[] ParseSwfLabels(ReadOnlySpan<byte> swf)
    {
        if (swf.Length < 12)
            return Array.Empty<string>();

        byte[] body;
        if (swf[0] == (byte)'F' && swf[1] == (byte)'W' && swf[2] == (byte)'S')
        {
            body = swf.Slice(8).ToArray();
        }
        else if (swf[0] == (byte)'C' && swf[1] == (byte)'W' && swf[2] == (byte)'S')
        {
            try
            {
                using MemoryStream compressed = new(swf.Slice(8).ToArray(), writable: false);
                using ZLibStream zlib = new(compressed, CompressionMode.Decompress);
                using MemoryStream output = new();
                zlib.CopyTo(output);
                body = output.ToArray();
            }
            catch
            {
                return Array.Empty<string>();
            }
        }
        else
        {
            // ZWS (LZMA) or unknown header: fall back cleanly.
            return Array.Empty<string>();
        }

        if (body.Length < 6)
            return Array.Empty<string>();

        int nbits = body[0] >> 3;
        int rectBytes = (5 + nbits * 4 + 7) / 8;
        int pos = rectBytes + 4; // RECT + frameRate (2) + frameCount (2)
        if (pos < 0 || pos >= body.Length)
            return Array.Empty<string>();

        List<string> labels43 = new();
        List<string>? labels86 = null;

        while (pos + 2 <= body.Length)
        {
            ushort head = (ushort)(body[pos] | (body[pos + 1] << 8));
            pos += 2;
            int code = head >> 6;
            int len = head & 0x3F;
            if (len == 0x3F)
            {
                if (pos + 4 > body.Length)
                    break;
                len = body[pos] | (body[pos + 1] << 8) | (body[pos + 2] << 16) | (body[pos + 3] << 24);
                pos += 4;
            }

            if (len < 0 || pos + len > body.Length)
                break;

            int end = pos + len;
            if (code == 0)
                break;

            if (code == 43) // FrameLabel
            {
                string label = ReadNullTerminatedUtf8(body, ref pos, end);
                if (!string.IsNullOrWhiteSpace(label))
                    labels43.Add(label);
            }
            else if (code == 86) // DefineSceneAndFrameLabelData
            {
                int sceneCount = ReadEncodedU32(body, ref pos, end);
                for (int i = 0; i < sceneCount && pos < end; i++)
                {
                    _ = ReadEncodedU32(body, ref pos, end);
                    _ = ReadNullTerminatedUtf8(body, ref pos, end);
                }

                int labelCount = ReadEncodedU32(body, ref pos, end);
                labels86 = new List<string>(Math.Clamp(labelCount, 0, 256));
                for (int i = 0; i < labelCount && pos < end; i++)
                {
                    _ = ReadEncodedU32(body, ref pos, end);
                    string label = ReadNullTerminatedUtf8(body, ref pos, end);
                    if (!string.IsNullOrWhiteSpace(label))
                        labels86.Add(label);
                }
            }

            pos = end;
        }

        List<string> chosen = labels86 is { Count: > 0 } ? labels86 : labels43;
        if (chosen.Count == 0)
            return Array.Empty<string>();

        return chosen.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static int ReadEncodedU32(byte[] buf, ref int pos, int end)
    {
        uint result = 0;
        for (int shift = 0; shift < 35 && pos < end; shift += 7)
        {
            byte b = buf[pos++];
            result |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                break;
        }
        return unchecked((int)result);
    }

    private static string ReadNullTerminatedUtf8(byte[] buf, ref int pos, int end)
    {
        int start = pos;
        while (pos < end && buf[pos] != 0)
            pos++;
        string text = pos > start ? Encoding.UTF8.GetString(buf, start, pos - start) : string.Empty;
        if (pos < end && buf[pos] == 0)
            pos++;
        return text;
    }

    private static void EnsureDiskCacheLoaded()
    {
        if (Interlocked.Exchange(ref _cacheLoaded, 1) != 0)
            return;

        lock (CacheIoLock)
        {
            try
            {
                if (!File.Exists(CachePath))
                    return;
                string json = File.ReadAllText(CachePath);
                Dictionary<string, string[]>? data = JsonSerializer.Deserialize<Dictionary<string, string[]>>(json);
                if (data is null)
                    return;
                foreach (KeyValuePair<string, string[]> kv in data)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value is { Length: > 0 })
                        MemoryCache[kv.Key] = kv.Value;
                }
            }
            catch
            {
            }
        }
    }

    private static void SaveDiskCache()
    {
        lock (CacheIoLock)
        {
            try
            {
                string? dir = Path.GetDirectoryName(CachePath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                Dictionary<string, string[]> snapshot = MemoryCache.ToDictionary(k => k.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
                string tmp = CachePath + $".{Environment.ProcessId}.tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot));
                File.Move(tmp, CachePath, overwrite: true);
            }
            catch
            {
            }
        }
    }
}
