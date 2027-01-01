using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Services;

public sealed record MacReleaseInfo(
    string TagName,
    string VersionString,
    Version ParsedVersion,
    string AssetName,
    string DownloadUrl,
    long AssetSize,
    string ReleaseNotes);

public sealed record MacBackupInfo(
    string VersionString,
    string BundlePath,
    DateTime BackupTimeLocal);

public static class MacAppUpdaterService
{
    private const string LatestReleaseApi = "https://api.github.com/repos/WStratos1101/MacSkua/releases/latest";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        HttpClient client = new(new Skua.Core.Utils.HostAllowlistHandler(new HttpClientHandler()))
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"MacSkua-Updater/{CurrentVersionString}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static string UpdatesRootDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacSkua", "updates");

    public static string BackupsDir => Path.Combine(UpdatesRootDir, "backups");

    public static Version CurrentVersion
    {
        get
        {
            Version? v = Assembly.GetEntryAssembly()?.GetName().Version
                ?? typeof(MacAppUpdaterService).Assembly.GetName().Version;
            if (v is null)
                return new Version(2, 4, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    public static string CurrentVersionString => $"{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";

    public static string ResolveInstalledAppBundlePath()
    {
        try
        {
            string baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            DirectoryInfo? dir = new(baseDir);
            while (dir is not null)
            {
                if (dir.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        catch { }

        return "/Applications/MacSkua.app";
    }

    public static bool TryParseVersion(string? raw, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        string cleaned = raw.Trim();
        if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[1..];
        int dash = cleaned.IndexOf('-');
        if (dash >= 0)
            cleaned = cleaned[..dash];

        string[] parts = cleaned.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2
            || !int.TryParse(parts[0], out int major)
            || !int.TryParse(parts[1], out int minor))
            return false;

        int patch = parts.Length >= 3 && int.TryParse(parts[2], out int p) ? p : 0;
        version = new Version(major, minor, patch);
        return true;
    }

    public static async Task<(MacReleaseInfo? Release, bool IsNewer, string? Error)> CheckForUpdateAsync(CancellationToken ct = default)
    {
        try
        {
            using HttpResponseMessage resp = await Http.GetAsync(LatestReleaseApi, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return (null, false, $"GitHub API returned HTTP {(int)resp.StatusCode}.");

            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? string.Empty) : string.Empty;
            string notes = root.TryGetProperty("body", out var bodyEl) ? (bodyEl.GetString() ?? string.Empty) : string.Empty;
            if (!TryParseVersion(tag, out Version remoteVersion))
                return (null, false, $"Could not parse release tag '{tag}'.");

            string archToken = OperatingSystem.IsMacOS()
                ? MacHardwareProfileService.ProbeHardwareCore().DetectedArch
                : (RuntimeInformation.ProcessArchitecture == Architecture.X64 ? "x64" : "arm64");
            List<(string Name, string Url, long Size)> candidates = new();

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement asset in assetsEl.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? string.Empty) : string.Empty;
                    string url = asset.TryGetProperty("browser_download_url", out var uEl) ? (uEl.GetString() ?? string.Empty) : string.Empty;
                    long size = asset.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out long parsedSize) ? parsedSize : 0;
                    candidates.Add((name, url, size));
                }
            }

            var selected = SelectBestMacAsset(candidates, archToken);
            if (selected is null)
                return (null, false, $"Release {tag} does not include a macos-universal.zip or macos-{archToken}.zip package.");

            MacReleaseInfo info = new(
                tag,
                $"{remoteVersion.Major}.{remoteVersion.Minor}.{remoteVersion.Build}",
                remoteVersion,
                selected.Value.Name,
                selected.Value.Url,
                selected.Value.Size,
                notes);

            return (info, remoteVersion > CurrentVersion, null);
        }
        catch (Exception ex)
        {
            return (null, false, ex.Message);
        }
    }

    internal static (string Name, string Url, long Size)? SelectBestMacAsset(
        IEnumerable<(string Name, string Url, long Size)> assets,
        string archToken)
    {
        (string Name, string Url, long Size)? archMatch = null;
        foreach (var asset in assets)
        {
            if (string.IsNullOrWhiteSpace(asset.Name) || string.IsNullOrWhiteSpace(asset.Url))
                continue;
            if (!asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!asset.Url.StartsWith("https://github.com/WStratos1101/MacSkua/releases/download/", StringComparison.OrdinalIgnoreCase))
                continue;

            if (asset.Name.Contains("macos-universal", StringComparison.OrdinalIgnoreCase))
                return asset;

            if (archMatch is null && asset.Name.Contains($"macos-{archToken}", StringComparison.OrdinalIgnoreCase))
                archMatch = asset;
        }
        return archMatch;
    }

    public static List<MacBackupInfo> GetAvailableBackups()
    {
        List<MacBackupInfo> result = new();
        try
        {
            if (!Directory.Exists(BackupsDir))
                return result;

            foreach (string dir in Directory.GetDirectories(BackupsDir, "MacSkua-*.app"))
            {
                string exe = Path.Combine(dir, "Contents", "MacOS", "MacSkua");
                if (!File.Exists(exe))
                    continue;
                string name = Path.GetFileName(dir);
                string ver = name["MacSkua-".Length..^".app".Length];
                result.Add(new MacBackupInfo(ver, dir, Directory.GetLastWriteTime(dir)));
            }

            result.Sort((a, b) => b.BackupTimeLocal.CompareTo(a.BackupTimeLocal));
        }
        catch { }

        return result;
    }

    public static async Task<(bool Ok, string Message)> DownloadAndStageUpdateAsync(
        MacReleaseInfo release,
        Action<string>? onStatus = null,
        CancellationToken ct = default)
    {
        if (!OperatingSystem.IsMacOS())
            return (false, "Self-update is only supported on macOS.");

        string targetApp = ResolveInstalledAppBundlePath();
        if (!Directory.Exists(targetApp) || !targetApp.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
            return (false, $"Installed app bundle not found at '{targetApp}'.");

        string stageRoot = Path.Combine(UpdatesRootDir, "stage");
        string safeAssetName = Path.GetFileName(release.AssetName);
        if (string.IsNullOrWhiteSpace(safeAssetName))
            return (false, "Invalid update asset filename.");
        string zipPath = Path.Combine(stageRoot, safeAssetName);
        string extractDir = Path.Combine(stageRoot, "extracted");

        try
        {
            if (Directory.Exists(stageRoot))
                Directory.Delete(stageRoot, recursive: true);
            Directory.CreateDirectory(extractDir);

            onStatus?.Invoke($"Downloading {release.AssetName}...");
            using (HttpResponseMessage resp = await Http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                await using Stream netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using FileStream fs = new(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                await netStream.CopyToAsync(fs, ct).ConfigureAwait(false);
            }

            onStatus?.Invoke("Extracting update package...");
            if (!await RunProcessAsync("/usr/bin/ditto", new[] { "-x", "-k", zipPath, extractDir }, ct).ConfigureAwait(false))
                return (false, "Failed to extract update archive via ditto.");

            string? newApp = FindAppBundle(extractDir);
            if (newApp is null || !File.Exists(Path.Combine(newApp, "Contents", "MacOS", "MacSkua")))
                return (false, "Update archive did not contain a valid MacSkua.app.");

            onStatus?.Invoke($"Backing up current MacSkua v{CurrentVersionString}...");
            Directory.CreateDirectory(BackupsDir);
            string backupPath = Path.Combine(BackupsDir, $"MacSkua-{CurrentVersionString}.app");
            if (Directory.Exists(backupPath))
                Directory.Delete(backupPath, recursive: true);

            if (!await RunProcessAsync("/usr/bin/ditto", new[] { targetApp, backupPath }, ct).ConfigureAwait(false))
                return (false, "Failed to create rollback backup of current MacSkua.app.");

            PruneOldBackups(keepCount: 2);

            onStatus?.Invoke("Applying update and relaunching MacSkua...");
            LaunchSwapHelper(newApp, targetApp, cleanupSourceDir: stageRoot);
            return (true, $"Update to v{release.VersionString} staged. MacSkua will now restart.");
        }
        catch (Exception ex)
        {
            return (false, $"Update failed: {ex.Message}");
        }
    }

    public static (bool Ok, string Message) RollbackToBackup(MacBackupInfo backup)
    {
        if (!OperatingSystem.IsMacOS())
            return (false, "Rollback is only supported on macOS.");

        string targetApp = ResolveInstalledAppBundlePath();
        if (!Directory.Exists(backup.BundlePath) || !File.Exists(Path.Combine(backup.BundlePath, "Contents", "MacOS", "MacSkua")))
            return (false, $"Backup bundle for v{backup.VersionString} is missing or incomplete.");

        string restoreStage = Path.Combine(UpdatesRootDir, "rollback-stage");
        string stagedApp = Path.Combine(restoreStage, "MacSkua.app");
        try
        {
            if (Directory.Exists(restoreStage))
                Directory.Delete(restoreStage, recursive: true);
            Directory.CreateDirectory(restoreStage);

            ProcessStartInfo dittoPsi = new("/usr/bin/ditto") { UseShellExecute = false };
            dittoPsi.ArgumentList.Add(backup.BundlePath);
            dittoPsi.ArgumentList.Add(stagedApp);
            using Process? proc = Process.Start(dittoPsi);
            proc?.WaitForExit();
            if (proc is null || proc.ExitCode != 0)
                return (false, "Failed to prepare rollback copy.");

            LaunchSwapHelper(stagedApp, targetApp, cleanupSourceDir: restoreStage);
            return (true, $"Rolling back to v{backup.VersionString}. MacSkua will now restart.");
        }
        catch (Exception ex)
        {
            return (false, $"Rollback failed: {ex.Message}");
        }
    }

    private static string? FindAppBundle(string rootDir)
    {
        string direct = Path.Combine(rootDir, "MacSkua.app");
        if (Directory.Exists(direct))
            return direct;
        return Directory.GetDirectories(rootDir, "*.app", SearchOption.AllDirectories).FirstOrDefault();
    }

    private static void PruneOldBackups(int keepCount)
    {
        try
        {
            List<MacBackupInfo> backups = GetAvailableBackups();
            for (int i = keepCount; i < backups.Count; i++)
            {
                try { Directory.Delete(backups[i].BundlePath, recursive: true); } catch { }
            }
        }
        catch { }
    }

    private static async Task<bool> RunProcessAsync(string fileName, string[] args, CancellationToken ct)
    {
        ProcessStartInfo psi = new(fileName)
        {
            UseShellExecute = false
        };
        foreach (string arg in args)
            psi.ArgumentList.Add(arg);

        using Process? proc = Process.Start(psi);
        if (proc is null)
            return false;
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        return proc.ExitCode == 0;
    }

    private static void LaunchSwapHelper(string sourceApp, string targetApp, string cleanupSourceDir)
    {
        int pid = Environment.ProcessId;
        string scriptPath = Path.Combine(Path.GetTempPath(), $"macskua-swap-{pid}.sh");
        string script = new StringBuilder()
            .AppendLine("#!/bin/sh")
            .AppendLine("set -e")
            .AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"PID={pid}")
            .AppendLine("i=0")
            .AppendLine("while kill -0 \"$PID\" 2>/dev/null && [ \"$i\" -lt 120 ]; do")
            .AppendLine("  sleep 0.25")
            .AppendLine("  i=$((i + 1))")
            .AppendLine("done")
            .AppendLine("if kill -0 \"$PID\" 2>/dev/null; then")
            .AppendLine("  kill -TERM \"$PID\" 2>/dev/null || true")
            .AppendLine("  j=0")
            .AppendLine("  while kill -0 \"$PID\" 2>/dev/null && [ \"$j\" -lt 20 ]; do")
            .AppendLine("    sleep 0.25")
            .AppendLine("    j=$((j + 1))")
            .AppendLine("  done")
            .AppendLine("fi")
            .AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"TARGET={ShellQuote(targetApp)}")
            .AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"SRC={ShellQuote(sourceApp)}")
            .AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"CLEAN={ShellQuote(cleanupSourceDir)}")
            .AppendLine("if kill -0 \"$PID\" 2>/dev/null; then")
            .AppendLine("  rm -rf \"$CLEAN\"")
            .AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"  rm -f {ShellQuote(scriptPath)}")
            .AppendLine("  exit 1")
            .AppendLine("fi")
            .AppendLine("OLD=\"${TARGET}.old.$$\"")
            .AppendLine("if [ -d \"$TARGET\" ]; then mv \"$TARGET\" \"$OLD\"; fi")
            .AppendLine("if mv \"$SRC\" \"$TARGET\"; then")
            .AppendLine("  rm -rf \"$OLD\" \"$CLEAN\"")
            .AppendLine("else")
            .AppendLine("  if [ -d \"$OLD\" ] && [ ! -d \"$TARGET\" ]; then mv \"$OLD\" \"$TARGET\"; fi")
            .AppendLine("  exit 1")
            .AppendLine("fi")
            .AppendLine("/usr/bin/xattr -dr com.apple.quarantine \"$TARGET\" 2>/dev/null || true")
            .AppendLine("/usr/bin/open -n \"$TARGET\"")
            .AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"rm -f {ShellQuote(scriptPath)}")
            .ToString();

        File.WriteAllText(scriptPath, script, new UTF8Encoding(false));

        ProcessStartInfo psi = new("/bin/sh")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add(scriptPath);
        Process.Start(psi);
    }

    private static string ShellQuote(string value) =>
        "'" + value.Replace("'", "'\"'\"'") + "'";
}
