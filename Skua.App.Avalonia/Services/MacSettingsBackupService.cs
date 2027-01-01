// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Skua.Core.Models;

namespace Skua.App.Avalonia.Services;

public static class MacSettingsBackupService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> ExcludedSensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "ManagedAccounts",
        "AccountGroups",
        "UserGitHubToken",
        "GitHubToken",
        "RemoteControlAuthToken",
        "DiscordWebhookUrl",
        "NexusWebhookUrl",
        "Password",
        "Token",
        "sToken",
        "LastPassword"
    };

    private static readonly string[] SensitiveKeySuffixes =
    {
        "Password",
        "Token",
        "Secret",
        "ApiKey",
        "WebhookUrl",
        "Credentials"
    };

    private static bool IsSensitiveKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;
        if (ExcludedSensitiveKeys.Contains(key))
            return true;
        foreach (string suffix in SensitiveKeySuffixes)
        {
            if (key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static readonly string[] PlayerSettingFiles =
    {
        "mugetsu-performance.txt",
        "mugetsu-interpolation.txt",
        "mugetsu-uncapped.txt",
        "mugetsu-fps-limit.txt",
        "mugetsu-memory-limit.txt",
        "mugetsu-show-fps.txt"
    };

    public sealed class SettingsBundleDto
    {
        public int SchemaVersion { get; set; } = 1;
        public string AppVersion { get; set; } = string.Empty;
        public DateTime ExportedUtc { get; set; }
        public JsonObject? SkuaSettings { get; set; }
        public JsonObject? MacSetupProfile { get; set; }
        public JsonObject? SkadiSettings { get; set; }
        public Dictionary<string, string>? PlayerSettings { get; set; }
    }

    public static (bool Ok, string Message) ExportToFile(
        string destinationPath,
        string? overrideSkuaDir = null,
        string? overridePlayerDir = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(destinationPath))
                return (false, "No destination path selected.");

            string skuaDir = string.IsNullOrWhiteSpace(overrideSkuaDir) ? ClientFileSources.SkuaDIR : overrideSkuaDir;
            string playerDir = string.IsNullOrWhiteSpace(overridePlayerDir) ? MacHardwareProfileService.PlayerConfigDirectory : overridePlayerDir;
            string profilePath = Path.Combine(skuaDir, Path.GetFileName(MacHardwareProfileService.ProfileFilePath));

            SettingsBundleDto bundle = new()
            {
                SchemaVersion = 1,
                AppVersion = MacAppUpdaterService.CurrentVersionString,
                ExportedUtc = DateTime.UtcNow,
                SkuaSettings = ReadSanitizedJsonObject(Path.Combine(skuaDir, "Skua.settings.json"), ExcludedSensitiveKeys),
                MacSetupProfile = ReadSanitizedJsonObject(profilePath, ExcludedSensitiveKeys),
                SkadiSettings = ReadSanitizedJsonObject(Path.Combine(skuaDir, "skadi_settings.json"), ExcludedSensitiveKeys),
                PlayerSettings = ReadPlayerSettings(playerDir)
            };

            WriteAtomic(destinationPath, JsonSerializer.Serialize(bundle, JsonOptions));
            return (true, $"Exported MacSkua settings (excluding account passwords & tokens) to:\n{destinationPath}");
        }
        catch (Exception ex)
        {
            return (false, $"Export failed: {ex.Message}");
        }
    }

    public static (bool Ok, string Message) ImportFromFile(
        string sourcePath,
        string? overrideSkuaDir = null,
        string? overridePlayerDir = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                return (false, "Selected settings file does not exist.");

            string raw = File.ReadAllText(sourcePath);
            SettingsBundleDto? bundle = JsonSerializer.Deserialize<SettingsBundleDto>(raw, JsonOptions);
            if (bundle is null || bundle.SchemaVersion <= 0)
                return (false, "Invalid MacSkua settings backup file.");

            string skuaDir = string.IsNullOrWhiteSpace(overrideSkuaDir) ? ClientFileSources.SkuaDIR : overrideSkuaDir;
            string playerDir = string.IsNullOrWhiteSpace(overridePlayerDir) ? MacHardwareProfileService.PlayerConfigDirectory : overridePlayerDir;
            string profilePath = Path.Combine(skuaDir, Path.GetFileName(MacHardwareProfileService.ProfileFilePath));

            int restoredSections = 0;

            if (bundle.SkuaSettings is not null)
            {
                string target = Path.Combine(skuaDir, "Skua.settings.json");
                WithSettingsFileLock(() =>
                {
                    JsonObject merged = ReadSanitizedJsonObject(target, null) ?? new JsonObject();
                    DeepMergePreservingSecrets(merged, bundle.SkuaSettings, ExcludedSensitiveKeys);
                    if (File.Exists(target))
                    {
                        try { WriteAtomic(target + ".bak", File.ReadAllText(target)); } catch { }
                    }
                    WriteAtomic(target, merged.ToJsonString(JsonOptions));
                });
                restoredSections++;
            }

            if (bundle.MacSetupProfile is not null)
            {
                JsonObject profileToWrite = (JsonObject)bundle.MacSetupProfile.DeepClone();
                ScrubKeysRecursively(profileToWrite, ExcludedSensitiveKeys);
                if (OperatingSystem.IsMacOS())
                {
                    // Keep the target Mac's physical hardware identity accurate while importing SelectedProfile.
                    MacHardwareSnapshot currentHw = MacHardwareProfileService.ProbeHardwareCore();
                    SetPropertyCaseInsensitive(profileToWrite, "ConfirmedArch", MacHardwareProfileService.NormalizeArch(currentHw.DetectedArch));
                    SetPropertyCaseInsensitive(profileToWrite, "HardwareModel", currentHw.ModelIdentifier);
                    SetPropertyCaseInsensitive(profileToWrite, "CpuBrand", currentHw.CpuBrand);
                }
                WriteAtomic(profilePath, profileToWrite.ToJsonString(JsonOptions));
                restoredSections++;
            }

            if (bundle.SkadiSettings is not null)
            {
                string target = Path.Combine(skuaDir, "skadi_settings.json");
                JsonObject mergedSkadi = ReadSanitizedJsonObject(target, null) ?? new JsonObject();
                DeepMergePreservingSecrets(mergedSkadi, bundle.SkadiSettings, ExcludedSensitiveKeys);
                WriteAtomic(target, mergedSkadi.ToJsonString(JsonOptions));
                restoredSections++;
            }

            if (bundle.PlayerSettings is not null && bundle.PlayerSettings.Count > 0)
            {
                Dictionary<string, string> normalizedPlayerSettings = new(StringComparer.OrdinalIgnoreCase);
                foreach (var kvp in bundle.PlayerSettings)
                {
                    if (!string.IsNullOrWhiteSpace(kvp.Key))
                        normalizedPlayerSettings[kvp.Key.Trim()] = kvp.Value ?? string.Empty;
                }

                Directory.CreateDirectory(playerDir);
                foreach (string fileName in PlayerSettingFiles)
                {
                    string path = Path.Combine(playerDir, fileName);
                    if (normalizedPlayerSettings.TryGetValue(fileName, out string? value) && !string.IsNullOrWhiteSpace(value))
                    {
                        WriteAtomic(path, value.Trim() + "\n");
                    }
                    else if (File.Exists(path))
                    {
                        try { File.Delete(path); } catch { }
                    }
                }
                restoredSections++;
            }

            return restoredSections > 0
                ? (true, $"Imported {restoredSections} settings section(s) from:\n{sourcePath}\n\nExisting saved accounts and tokens were preserved. Restart MacSkua to ensure all app options reload cleanly.")
                : (false, "Settings file did not contain any recognized sections.");
        }
        catch (Exception ex)
        {
            return (false, $"Import failed: {ex.Message}");
        }
    }

    private static JsonObject? ReadSanitizedJsonObject(string path, HashSet<string>? excludedKeys)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            JsonNode? node = JsonNode.Parse(File.ReadAllText(path));
            if (node is not JsonObject obj)
                return null;

            if (excludedKeys is not null)
                ScrubKeysRecursively(obj, excludedKeys);

            return obj;
        }
        catch
        {
            return null;
        }
    }

    private static void ScrubKeysRecursively(JsonNode? node, HashSet<string> excludedKeys)
    {
        if (node is JsonObject obj)
        {
            List<string> toRemove = new();
            foreach (var kvp in obj)
            {
                if (excludedKeys.Contains(kvp.Key) || IsSensitiveKey(kvp.Key))
                    toRemove.Add(kvp.Key);
            }
            foreach (string key in toRemove)
                obj.Remove(key);

            foreach (var kvp in obj)
                ScrubKeysRecursively(kvp.Value, excludedKeys);
        }
        else if (node is JsonArray arr)
        {
            foreach (JsonNode? child in arr)
                ScrubKeysRecursively(child, excludedKeys);
        }
    }

    private static void DeepMergePreservingSecrets(JsonObject target, JsonObject incoming, HashSet<string> excludedKeys)
    {
        foreach (var kvp in incoming)
        {
            if (excludedKeys.Contains(kvp.Key) || IsSensitiveKey(kvp.Key))
                continue;

            string? existingKey = FindKeyCaseInsensitive(target, kvp.Key);
            string destKey = existingKey ?? kvp.Key;

            if (kvp.Value is JsonObject incomingChild)
            {
                if (target[destKey] is JsonObject existingChild)
                {
                    DeepMergePreservingSecrets(existingChild, incomingChild, excludedKeys);
                }
                else
                {
                    JsonObject cloned = (JsonObject)incomingChild.DeepClone();
                    ScrubKeysRecursively(cloned, excludedKeys);
                    target[destKey] = cloned;
                }
            }
            else if (kvp.Value is not null)
            {
                JsonNode cloned = kvp.Value.DeepClone();
                ScrubKeysRecursively(cloned, excludedKeys);
                target[destKey] = cloned;
            }
            else
            {
                target[destKey] = null;
            }
        }
    }

    private static string? FindKeyCaseInsensitive(JsonObject obj, string key)
    {
        foreach (var kvp in obj)
        {
            if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
                return kvp.Key;
        }
        return null;
    }

    private static void SetPropertyCaseInsensitive(JsonObject obj, string key, JsonNode? value)
    {
        string destKey = FindKeyCaseInsensitive(obj, key) ?? key;
        obj[destKey] = value;
    }

    private static void WithSettingsFileLock(Action action)
    {
        Mutex? mutex = null;
        bool acquired = false;
        try
        {
            try
            {
                mutex = new Mutex(false, @"Global\VibeSkua.Settings.IO");
                try
                {
                    acquired = mutex.WaitOne(TimeSpan.FromSeconds(3));
                }
                catch (AbandonedMutexException)
                {
                    acquired = true;
                }
            }
            catch
            {
                acquired = false;
            }

            action();
        }
        finally
        {
            if (acquired && mutex is not null)
            {
                try { mutex.ReleaseMutex(); } catch { }
            }
            try { mutex?.Dispose(); } catch { }
        }
    }

    private static Dictionary<string, string> ReadPlayerSettings(string dir)
    {
        Dictionary<string, string> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (string fileName in PlayerSettingFiles)
        {
            try
            {
                string path = Path.Combine(dir, fileName);
                if (File.Exists(path))
                {
                    string content = File.ReadAllText(path).Trim();
                    if (!string.IsNullOrEmpty(content))
                        result[fileName] = content;
                }
            }
            catch { }
        }
        return result;
    }

    private static void WriteAtomic(string path, string content)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir ?? ".", $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tmp, content);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tmp))
                    File.Delete(tmp);
            }
            catch { }
        }
    }
}
