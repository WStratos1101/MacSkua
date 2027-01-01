using Skua.App.Avalonia.Bridges.Skadi;
using Skua.Core.Utils;
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Services;

public sealed record SkadiReleaseInfo(
    string TagName,
    string VersionString,
    Version ParsedVersion,
    string DllDownloadUrl,
    long DllSizeBytes,
    string? LicenseDownloadUrl,
    string? CopyrightDownloadUrl,
    string ReleaseNotes);

public static class SkadiUpdaterService
{
    private const string LatestReleaseApi = "https://api.github.com/repos/WStratos1101/SKADI/releases/latest";
    private const string AllowedDownloadPrefix = "https://github.com/WStratos1101/SKADI/releases/download/";

    internal static bool IsAllowedDownloadUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url)
        && url.StartsWith(AllowedDownloadPrefix, StringComparison.OrdinalIgnoreCase);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        HttpClient client = new(new HostAllowlistHandler(new HttpClientHandler()))
        {
            Timeout = TimeSpan.FromMinutes(3)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"MacSkua-SkadiUpdater/{MacAppUpdaterService.CurrentVersionString}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static string UserModulesDir
    {
        get
        {
            if (OperatingSystem.IsMacOS())
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "Library", "Application Support", "MacSkua", "Modules", "SKADI");
            }
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "MacSkua", "Modules", "SKADI");
        }
    }

    public static string CurrentVersionString
    {
        get
        {
            ISkadiModule? mod = SkadiModuleLoader.TryLoad();
            return mod is not null && !string.IsNullOrWhiteSpace(mod.ModuleVersion)
                ? mod.ModuleVersion.Trim()
                : "Not installed";
        }
    }

    public static bool IsModuleLoaded => SkadiModuleLoader.TryLoad() is not null;

    public static async Task<(SkadiReleaseInfo? Release, bool IsNewer, string? Error)> CheckForUpdateAsync(CancellationToken ct = default)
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
            string body = root.TryGetProperty("body", out var bodyEl) ? (bodyEl.GetString() ?? string.Empty) : string.Empty;
            if (!MacAppUpdaterService.TryParseVersion(tag, out Version latestVer))
                return (null, false, $"Could not parse SKADI release version from tag '{tag}'.");

            string? dllUrl = null;
            long dllSize = 0;
            string? licenseUrl = null;
            string? copyrightUrl = null;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement asset in assetsEl.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? string.Empty) : string.Empty;
                    string url = asset.TryGetProperty("browser_download_url", out var uEl) ? (uEl.GetString() ?? string.Empty) : string.Empty;
                    long size = asset.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out long sz) ? sz : 0;
                    if (string.IsNullOrWhiteSpace(url))
                        continue;

                    if (name.Equals("MacSkua.Skadi.dll", StringComparison.OrdinalIgnoreCase) && IsAllowedDownloadUrl(url))
                    {
                        dllUrl = url;
                        dllSize = size;
                    }
                    else if (name.Equals("LICENSE-SKADI", StringComparison.OrdinalIgnoreCase) && IsAllowedDownloadUrl(url))
                    {
                        licenseUrl = url;
                    }
                    else if (name.Equals("COPYRIGHT-SKADI.md", StringComparison.OrdinalIgnoreCase) && IsAllowedDownloadUrl(url))
                    {
                        copyrightUrl = url;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(dllUrl))
                return (null, false, $"Release {tag} does not attach MacSkua.Skadi.dll.");

            string verStr = $"{latestVer.Major}.{latestVer.Minor}.{latestVer.Build}";
            SkadiReleaseInfo info = new(tag, verStr, latestVer, dllUrl, dllSize, licenseUrl, copyrightUrl, body);

            string currentRaw = CurrentVersionString;
            bool isNewer = !MacAppUpdaterService.TryParseVersion(currentRaw, out Version currentVer) || latestVer > currentVer;
            return (info, isNewer, null);
        }
        catch (Exception ex)
        {
            return (null, false, ex.Message);
        }
    }

    public static async Task<(bool Ok, bool NeedsRestart, string Message)> DownloadAndInstallAsync(
        SkadiReleaseInfo release,
        Action<string>? onProgress = null,
        CancellationToken ct = default)
    {
        try
        {
            if (!IsAllowedDownloadUrl(release.DllDownloadUrl))
                return (false, false, "Refused to download SKADI module from an untrusted URL.");

            bool wasAlreadyLoaded = IsModuleLoaded;
            string targetDir = UserModulesDir;
            Directory.CreateDirectory(targetDir);

            string targetDll = Path.Combine(targetDir, "MacSkua.Skadi.dll");
            string tmpDll = targetDll + ".tmp";

            try
            {
                onProgress?.Invoke($"Downloading SKADI {release.TagName} ({release.DllSizeBytes / 1024.0:F0} KB)...");
                byte[] dllBytes = await Http.GetByteArrayAsync(release.DllDownloadUrl, ct).ConfigureAwait(false);
                if (dllBytes.Length < 4096 || dllBytes[0] != (byte)'M' || dllBytes[1] != (byte)'Z')
                    return (false, false, "Downloaded MacSkua.Skadi.dll failed binary validation.");

                await File.WriteAllBytesAsync(tmpDll, dllBytes, ct).ConfigureAwait(false);
                if (File.Exists(targetDll))
                {
                    string backupDll = targetDll + ".bak";
                    try { File.Copy(targetDll, backupDll, overwrite: true); } catch { }
                }
                File.Move(tmpDll, targetDll, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(tmpDll)) File.Delete(tmpDll); } catch { }
            }

            if (IsAllowedDownloadUrl(release.LicenseDownloadUrl))
            {
                try
                {
                    byte[] licBytes = await Http.GetByteArrayAsync(release.LicenseDownloadUrl!, ct).ConfigureAwait(false);
                    await File.WriteAllBytesAsync(Path.Combine(targetDir, "LICENSE-SKADI"), licBytes, ct).ConfigureAwait(false);
                }
                catch { }
            }

            if (IsAllowedDownloadUrl(release.CopyrightDownloadUrl))
            {
                try
                {
                    byte[] copyBytes = await Http.GetByteArrayAsync(release.CopyrightDownloadUrl!, ct).ConfigureAwait(false);
                    await File.WriteAllBytesAsync(Path.Combine(targetDir, "COPYRIGHT-SKADI.md"), copyBytes, ct).ConfigureAwait(false);
                }
                catch { }
            }

            if (OperatingSystem.IsMacOS())
            {
                try
                {
                    using Process? p = Process.Start(new ProcessStartInfo
                    {
                        FileName = "/usr/bin/xattr",
                        ArgumentList = { "-cr", targetDir },
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                    p?.WaitForExit(3000);
                }
                catch { }
            }

            if (!wasAlreadyLoaded)
                SkadiModuleLoader.ResetIfNotLoaded();

            onProgress?.Invoke($"SKADI {release.TagName} installed.");
            string msg = wasAlreadyLoaded
                ? $"SKADI Assistant {release.TagName} has been installed to:\n{targetDll}\n\nRestart MacSkua to load the updated SKADI module."
                : $"SKADI Assistant {release.TagName} has been installed and is ready to use.";
            return (true, wasAlreadyLoaded, msg);
        }
        catch (Exception ex)
        {
            return (false, false, $"Failed to install SKADI update: {ex.Message}");
        }
    }
}
