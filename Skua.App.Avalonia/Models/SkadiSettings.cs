// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Skua.App.Avalonia.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SkadiMode
{
    Bot,
    Assist
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SkadiAssistPreset
{
    Follow,
    Leech
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SkadiSlotRole
{
    Auto,
    DPS,
    Heal,
    Leech
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SkadiParkMode
{
    Stay,
    Whitemap,
    House
}

public sealed class SkadiFollowSettings
{
    public bool CopyWalk { get; set; } = true;
    public bool PassiveAttack { get; set; } = false;
    public bool AlwaysGoto { get; set; } = true;
    public SkadiParkMode ParkMode { get; set; } = SkadiParkMode.Stay;
    public bool AutoRelogin { get; set; } = true;
}

public sealed class SkadiMaidSettings
{
    public bool AntiCounter { get; set; } = true;
    public bool SmartHeal { get; set; } = true;
    public int SmartHealThresholdPercent { get; set; } = 65;
    public bool LeaderChatCommands { get; set; } = true;
    public bool AutoClassFromCbo { get; set; } = false;
}

public sealed class SkadiLootQuestSettings
{
    public bool QuestSync { get; set; } = true;
    public bool AcceptACDrops { get; set; } = false;
    public bool AcceptAllDrops { get; set; } = false;
    public bool EnableDropWhitelist { get; set; } = false;
    public string DropWhitelistCsv { get; set; } = string.Empty;
    public bool EnableDropBlacklist { get; set; } = false;
    public string DropBlacklistCsv { get; set; } = string.Empty;

    public static string[] SplitCsv(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
            return Array.Empty<string>();
        string[] raw = csv.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        List<string> cleaned = new(raw.Length);
        foreach (string item in raw)
        {
            string trimmed = item.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
                cleaned.Add(trimmed);
        }
        return cleaned.ToArray();
    }
}

public sealed class SkadiSlotOverride
{
    public SkadiSlotRole Role { get; set; } = SkadiSlotRole.Auto;
    public string CustomClass { get; set; } = string.Empty;
    public string CustomSkillPreset { get; set; } = string.Empty;
}

public sealed class SkadiSettings
{
    public SkadiMode Mode { get; set; } = SkadiMode.Bot;
    public string Server { get; set; } = "Twilly";
    public string Leader { get; set; } = string.Empty;
    public SkadiAssistPreset AssistPreset { get; set; } = SkadiAssistPreset.Follow;
    public string DefaultClassOverride { get; set; } = string.Empty;
    public string DefaultSkillPreset { get; set; } = "Auto (Optimized)";

    public SkadiFollowSettings Follow { get; set; } = new();
    public SkadiMaidSettings Maid { get; set; } = new();
    public SkadiLootQuestSettings LootQuest { get; set; } = new();

    public Dictionary<string, SkadiSlotOverride> SlotOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string DefaultFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "Application Support", "MacSkua", "skadi_settings.json");

    public SkadiSlotOverride GetOrCreateSlotOverride(string username)
    {
        if (string.IsNullOrWhiteSpace(username))
            return new SkadiSlotOverride();

        if (!SlotOverrides.TryGetValue(username, out SkadiSlotOverride? ov) || ov is null)
        {
            ov = new SkadiSlotOverride();
            SlotOverrides[username] = ov;
        }
        return ov;
    }

    public static SkadiSettings Load(string? path = null)
    {
        string target = string.IsNullOrWhiteSpace(path) ? DefaultFilePath : path;
        try
        {
            if (File.Exists(target))
            {
                string json = File.ReadAllText(target);
                // Map legacy preset names from earlier test builds cleanly to Follow.
                using JsonDocument doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("AssistPreset", out var apEl) &&
                    apEl.ValueKind == JsonValueKind.String)
                {
                    string rawPreset = apEl.GetString() ?? string.Empty;
                    if (!rawPreset.Equals("Follow", StringComparison.OrdinalIgnoreCase) &&
                        !rawPreset.Equals("Leech", StringComparison.OrdinalIgnoreCase))
                    {
                        json = json.Replace($"\"{rawPreset}\"", "\"Follow\"");
                    }
                }

                SkadiSettings? loaded = JsonSerializer.Deserialize<SkadiSettings>(json, SerializerOptions);
                if (loaded is not null)
                {
                    loaded.Follow ??= new SkadiFollowSettings();
                    loaded.Maid ??= new SkadiMaidSettings();
                    loaded.LootQuest ??= new SkadiLootQuestSettings();
                    loaded.SlotOverrides = new Dictionary<string, SkadiSlotOverride>(
                        loaded.SlotOverrides ?? new(),
                        StringComparer.OrdinalIgnoreCase);
                    loaded.Maid.SmartHealThresholdPercent = Math.Clamp(loaded.Maid.SmartHealThresholdPercent, 15, 95);
                    return loaded;
                }
            }
        }
        catch { }

        return new SkadiSettings();
    }

    public void Save(string? path = null)
    {
        string target = string.IsNullOrWhiteSpace(path) ? DefaultFilePath : path;
        try
        {
            string? dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(this, SerializerOptions);
            File.WriteAllText(target, json);
        }
        catch { }
    }
}

/// <summary>
/// Wire payload sent over local loopback IPC from SKADI UI to a per-account MacTabBackendHost.
/// </summary>
public sealed class SkadiAssistConfigPayload
{
    public SkadiMode Mode { get; set; } = SkadiMode.Bot;
    public string Server { get; set; } = "Twilly";
    public string Leader { get; set; } = string.Empty;
    public SkadiAssistPreset Preset { get; set; } = SkadiAssistPreset.Follow;
    public SkadiSlotRole SlotRole { get; set; } = SkadiSlotRole.Auto;
    public string CustomClass { get; set; } = string.Empty;
    public string CustomSkillPreset { get; set; } = string.Empty;
    public SkadiFollowSettings Follow { get; set; } = new();
    public SkadiMaidSettings Maid { get; set; } = new();
    public SkadiLootQuestSettings LootQuest { get; set; } = new();
}
