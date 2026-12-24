// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.Text;

namespace MacSkua.PacketPoC.Ultra;

/// <summary>
/// Lightweight shared .sync file coordinator for hybrid 1v3 runs (1 PoC account + 3 MacSkua tabs).
/// Supports line-based key=value or token entries compatible with Skua army sync files.
/// </summary>
public sealed class SyncFileBridge
{
    public string FilePath { get; }

    public SyncFileBridge(string filePath)
    {
        FilePath = filePath;
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);
    }

    public async Task WriteKeyAsync(string key, string value, CancellationToken ct = default)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Dictionary<string, string> map = ReadAllInternal();
                map[key] = value;

                string tempPath = FilePath + $".tmp.{Environment.ProcessId}.{attempt}";
                StringBuilder sb = new();
                foreach (KeyValuePair<string, string> kv in map.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                {
                    sb.Append(kv.Key).Append('=').AppendLine(kv.Value);
                }

                await File.WriteAllTextAsync(tempPath, sb.ToString(), Encoding.UTF8, ct).ConfigureAwait(false);
                File.Move(tempPath, FilePath, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < 4)
            {
                await Task.Delay(50 * (attempt + 1), ct).ConfigureAwait(false);
            }
        }
    }

    public string? ReadKey(string key)
    {
        Dictionary<string, string> map = ReadAllInternal();
        return map.TryGetValue(key, out string? val) ? val : null;
    }

    public IReadOnlyDictionary<string, string> ReadAll() => ReadAllInternal();

    public async Task<bool> WaitForReadyCountAsync(int expectedPlayers, TimeSpan timeout, CancellationToken ct = default)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            Dictionary<string, string> map = ReadAllInternal();
            int ready = map.Count(kv =>
                kv.Key.StartsWith("ready:", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(kv.Value, "1", StringComparison.OrdinalIgnoreCase));

            if (ready >= expectedPlayers)
                return true;

            await Task.Delay(250, ct).ConfigureAwait(false);
        }

        return false;
    }

    private Dictionary<string, string> ReadAllInternal()
    {
        Dictionary<string, string> result = new(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(FilePath))
            return result;

        try
        {
            using FileStream fs = new(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using StreamReader sr = new(fs, Encoding.UTF8);
            string? line;
            while ((line = sr.ReadLine()) is not null)
            {
                line = line.Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                    continue;

                int eq = line.IndexOf('=');
                if (eq > 0)
                {
                    result[line[..eq].Trim()] = line[(eq + 1)..].Trim();
                }
                else
                {
                    result[line] = "1";
                }
            }
        }
        catch (IOException)
        {
            // Transient lock from another MacSkua tab
        }

        return result;
    }
}
