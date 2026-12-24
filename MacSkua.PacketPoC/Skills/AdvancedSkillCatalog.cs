// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.Text.Json;
using MacSkua.PacketPoC.State;

namespace MacSkua.PacketPoC.Skills;

public sealed record SkillRuleSpec(
    string Type,       // Health | Mana | Aura
    double Value,
    string Comparison, // greater | less
    bool IsPercentage,
    string AuraName,
    string AuraTarget); // self | target

public sealed record SkillStepSpec(
    int SkillId,
    IReadOnlyList<SkillRuleSpec> Rules);

public sealed record SkillPreset(
    string Key,
    string ClassName,
    string ModeName,
    IReadOnlyList<SkillStepSpec> Steps)
{
    public override string ToString() => Key;
}

public static class AdvancedSkillCatalog
{
    private static readonly object _lock = new();
    private static IReadOnlyList<SkillPreset>? _cached;

    public static IReadOnlyList<SkillPreset> LoadAll(string? jsonPath = null)
    {
        lock (_lock)
        {
            if (_cached is not null)
                return _cached;

            string path = jsonPath ?? FindAdvancedSkillsJson();
            List<SkillPreset> presets = new();

            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                try
                {
                    using FileStream fs = File.OpenRead(path);
                    using JsonDocument doc = JsonDocument.Parse(fs);

                    foreach (JsonProperty classProp in doc.RootElement.EnumerateObject())
                    {
                        if (classProp.Value.ValueKind != JsonValueKind.Object)
                            continue;

                        string clsName = classProp.Name;
                        foreach (JsonProperty modeProp in classProp.Value.EnumerateObject())
                        {
                            if (modeProp.Value.ValueKind != JsonValueKind.Object)
                                continue;

                            if (!modeProp.Value.TryGetProperty("skills", out JsonElement skillsEl) ||
                                skillsEl.ValueKind != JsonValueKind.Array)
                                continue;

                            List<SkillStepSpec> steps = new();
                            foreach (JsonElement sk in skillsEl.EnumerateArray())
                            {
                                if (!sk.TryGetProperty("skillId", out JsonElement idEl) || !idEl.TryGetInt32(out int sid))
                                    continue;

                                List<SkillRuleSpec> rules = new();
                                if (sk.TryGetProperty("rules", out JsonElement rulesEl) && rulesEl.ValueKind == JsonValueKind.Array)
                                {
                                    foreach (JsonElement r in rulesEl.EnumerateArray())
                                    {
                                        string type = r.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
                                        double val = r.TryGetProperty("value", out var v) && v.TryGetDouble(out double dv) ? dv : 0;
                                        string cmp = r.TryGetProperty("comparison", out var c) ? c.GetString() ?? "greater" : "greater";
                                        bool isPct = r.TryGetProperty("isPercentage", out var p) && p.ValueKind == JsonValueKind.True;
                                        string aura = r.TryGetProperty("auraName", out var a) ? a.GetString() ?? "" : "";
                                        string tgt = r.TryGetProperty("auraTarget", out var at) ? at.GetString() ?? "self" : "self";
                                        rules.Add(new SkillRuleSpec(type, val, cmp, isPct, aura, tgt));
                                    }
                                }

                                steps.Add(new SkillStepSpec(sid, rules));
                            }

                            if (steps.Count > 0)
                            {
                                presets.Add(new SkillPreset($"{clsName} · {modeProp.Name}", clsName, modeProp.Name, steps));
                            }
                        }
                    }
                }
                catch
                {
                    // Return empty if file unreadable
                }
            }

            _cached = presets.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToArray();
            return _cached;
        }
    }

    public static SkillPreset? FindByKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return null;
        return LoadAll().FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
    }

    public static bool EvaluateRules(SkillStepSpec step, GameState state, MonsterState? target)
    {
        if (step.Rules.Count == 0)
            return true;

        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (SkillRuleSpec rule in step.Rules)
        {
            switch (rule.Type)
            {
                case "Health":
                {
                    double cur = rule.IsPercentage && state.MaxHp > 0
                        ? (state.Hp * 100.0 / state.MaxHp)
                        : state.Hp;
                    if (!Compare(cur, rule.Value, rule.Comparison))
                        return false;
                    break;
                }
                case "Mana":
                {
                    double cur = rule.IsPercentage && state.MaxMp > 0
                        ? (state.Mp * 100.0 / state.MaxMp)
                        : state.Mp;
                    if (!Compare(cur, rule.Value, rule.Comparison))
                        return false;
                    break;
                }
                case "Aura":
                {
                    double cur = 0;
                    if (rule.AuraTarget.Equals("target", StringComparison.OrdinalIgnoreCase))
                    {
                        if (target is not null && target.Auras.TryGetValue(rule.AuraName, out AuraEntry? entry) && entry.IsActive(now))
                            cur = entry.Value;
                    }
                    else
                    {
                        cur = state.GetPlayerAuraValue(rule.AuraName);
                    }

                    if (!Compare(cur, rule.Value, rule.Comparison))
                        return false;
                    break;
                }
            }
        }

        return true;
    }

    private static bool Compare(double actual, double expected, string comparison)
    {
        return comparison.Equals("less", StringComparison.OrdinalIgnoreCase)
            ? actual <= expected
            : actual >= expected;
    }

    private static string FindAdvancedSkillsJson()
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "AdvancedSkills.json"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacSkua", "AdvancedSkills.json"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Skua", "AdvancedSkills.json")
        ];
        return candidates.FirstOrDefault(File.Exists) ?? string.Empty;
    }
}
