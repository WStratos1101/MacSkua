// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using Newtonsoft.Json.Linq;
using Skua.Core.Models.Skills;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Skua.App.Avalonia.Services;

/// <summary>
/// Live-verified aura-aware skill presets, per-class mode discovery from AdvancedSkills.json,
/// and AQW class abbreviation search for SKADI.
/// </summary>
public static class SkadiAuraSkillCatalog
{
    public readonly record struct AuraSkillPreset(string Skills, SkillUseMode UseMode = SkillUseMode.UseIfAvailable, int Timeout = 100);

    public const string PresetAuto = "Auto (Optimized)";
    public const string PresetCssMaxDamage = "CSS Max-Damage (Fire Spam)";
    public const string PresetCssStandard = "CSS Standard (No Fire)";
    public const string PresetAiOptimized = "AI 22-Stack (Optimized)";
    public const string PresetDefault1234 = "Default (1-2-3-4)";

    private static readonly string[] UniversalSkillModes =
    [
        PresetAuto,
        "Solo",
        "Farm",
        "Supp",
        "Def",
        "Atk",
        "Dodge",
        PresetDefault1234
    ];

    private static readonly string[] FallbackCommonClasses =
    [
        "Arcana Invoker", "Chrono ShadowSlayer", "Chrono ShadowHunter",
        "ArchPaladin", "Lord of Order", "StoneCrusher", "Legion Revenant",
        "Verus DoomKnight", "Chaos Avenger", "Void Highlord", "ArchMage",
        "Dragon of Time", "Yami no Ronin", "ShadowWeaver of Time",
        "Chrono Prime", "Quantum Chronomancer", "Paladin Chronomancer",
        "TimeKeeper", "King's Echo", "LightCaster", "Frostval Barbarian",
        "Lich", "Glacial Warlord", "Legendary Hero", "Blaze Binder"
    ];

    // Common AQW player abbreviations -> canonical class names (multiple aliases supported)
    private static readonly Dictionary<string, string[]> ClassAbbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["css"] = ["Chrono ShadowSlayer"],
        ["csh"] = ["Chrono ShadowHunter"],
        ["ai"] = ["Arcana Invoker"],
        ["ap"] = ["ArchPaladin"],
        ["loo"] = ["Lord of Order"],
        ["sc"] = ["StoneCrusher"],
        ["vdk"] = ["Verus DoomKnight"],
        ["lr"] = ["Legion Revenant"],
        ["vhl"] = ["Void Highlord", "Void HighLord"],
        ["cav"] = ["Chaos Avenger"],
        ["am"] = ["ArchMage"],
        ["dot"] = ["Dragon of Time"],
        ["ynr"] = ["Yami no Ronin"],
        ["swot"] = ["ShadowWeaver of Time"],
        ["ssot"] = ["ShadowStalker of Time"],
        ["qcm"] = ["Quantum Chronomancer"],
        ["pcm"] = ["Paladin Chronomancer"],
        ["tk"] = ["TimeKeeper", "TimeKiller"],
        ["cmp"] = ["Chrono Prime"],
        ["ncm"] = ["NeChronomancer"],
        ["tcm"] = ["Timeless Chronomancer"],
        ["ucm"] = ["Underworld Chronomancer"],
        ["ecm"] = ["Eternal Chronomancer"],
        ["icm"] = ["Immortal Chronomancer"],
        ["ccm"] = ["Corrupted Chronomancer"],
        ["ocm"] = ["Overworld Chronomancer"],
        ["lc"] = ["LightCaster"],
        ["fb"] = ["Frostval Barbarian"],
        ["ke"] = ["King's Echo"],
        ["lh"] = ["Legendary Hero"],
        ["gw"] = ["Glacial Warlord"],
        ["gt"] = ["Great Thief"],
        ["bb"] = ["Blaze Binder"],
        ["hbv"] = ["Hollowborn Vindicator"],
        ["it"] = ["Infinity Titan"],
        ["ldk"] = ["Legion DoomKnight"],
        ["shaman"] = ["Shaman", "Evolved Shaman"],
    };

    // CSS Max-Damage (FMJ-only + Gunslinger Stance Fire! rapid-fire -> Chaos Rift -> Silver Bullet Nuke -> Reload)
    private static readonly AuraSkillPreset CssMaxDamagePreset = new(
        "0 A>\"Gunslinger Stance\" 1 | 1 MA>\"Temporal Rift\" 4& MA<\"Chaos Rift\" 1 | 4 MA>\"Chaos Rift\" 1& MA<\"Gunslinger Stance\" 1 | 1 A>\"Rounds Empty\" 1 | 1 M<5# | 3 M>5#",
        SkillUseMode.UseIfAvailable,
        100);

    // CSS Standard (No Fire spam, FMJ-only -> Temporal Rift x4 -> Silver Bullet Nuke -> Reload)
    private static readonly AuraSkillPreset CssStandardPreset = new(
        "1 A>\"Rounds Empty\" 1 | 1 M<5# | 4 A>\"Temporal Rift\" 4 | 3 M>5#",
        SkillUseMode.UseIfAvailable,
        100);

    // Arcana Invoker (live-verified: 0 - The Fool -> XX - Judgement -> XXI - The World -> hold Skill 1 until End of the World >= 22)
    private static readonly AuraSkillPreset AiOptimizedPreset = new(
        "1 MA<\"XXI - The World\" 0& MA<\"0 - The Fool\" 0 | 1 A>\"XX - Judgement\" 0.5 | 1 A>\"End of the World\" 22 | 2 | 3 | 2 | 4",
        SkillUseMode.UseIfAvailable,
        100);

    private static readonly Dictionary<string, AuraSkillPreset> VerifiedAuraClassDefaults = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Arcana Invoker"] = AiOptimizedPreset,
        ["Chrono ShadowSlayer"] = CssMaxDamagePreset,
        ["Chrono ShadowHunter"] = CssMaxDamagePreset,
    };

    private static readonly object CatalogLock = new();
    private static Dictionary<string, List<string>>? _classModesCache;
    private static string[]? _allClassesCache;

    private static void EnsureCatalogLoaded()
    {
        if (_classModesCache is not null && _allClassesCache is not null)
            return;

        lock (CatalogLock)
        {
            if (_classModesCache is not null && _allClassesCache is not null)
                return;

            var modesByClass = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var classNames = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string cls in FallbackCommonClasses)
                classNames.Add(cls);

            string appSupport = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "MacSkua");

            foreach (string fileName in new[] { "AdvancedSkills.json", "UserAdvancedSkills.json" })
            {
                string path = Path.Combine(appSupport, fileName);
                if (!File.Exists(path))
                    continue;
                try
                {
                    JObject root = JObject.Parse(File.ReadAllText(path));
                    foreach (JProperty clsProp in root.Properties())
                    {
                        string clsName = clsProp.Name.Trim();
                        if (string.IsNullOrWhiteSpace(clsName))
                            continue;
                        classNames.Add(clsName);

                        if (clsProp.Value is not JObject modeObj)
                            continue;

                        if (!modesByClass.TryGetValue(clsName, out List<string>? list))
                        {
                            list = new List<string>();
                            modesByClass[clsName] = list;
                        }

                        foreach (JProperty modeProp in modeObj.Properties())
                        {
                            string modeName = modeProp.Name.Trim();
                            if (string.IsNullOrWhiteSpace(modeName))
                                continue;
                            if (!list.Any(m => m.Equals(modeName, StringComparison.OrdinalIgnoreCase)))
                                list.Add(modeName);
                        }
                    }
                }
                catch { }
            }

            _classModesCache = modesByClass;
            _allClassesCache = classNames.ToArray();
        }
    }

    public static string[] GetAllClassNames()
    {
        EnsureCatalogLoaded();
        return _allClassesCache ?? FallbackCommonClasses;
    }

    public static bool IsCssClass(string? className)
    {
        if (string.IsNullOrWhiteSpace(className))
            return false;
        string trimmed = className.Trim();
        return trimmed.Equals("Chrono ShadowSlayer", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Chrono ShadowHunter", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsArcanaInvoker(string? className)
    {
        return !string.IsNullOrWhiteSpace(className)
            && className.Trim().Equals("Arcana Invoker", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns ONLY the skill presets and modes relevant to the given class.
    /// Never mixes class-specific presets (like CSS Fire Spam) into unrelated classes.
    /// </summary>
    public static string[] GetSkillChoicesForClass(string? className)
    {
        if (string.IsNullOrWhiteSpace(className))
            return UniversalSkillModes;

        EnsureCatalogLoaded();
        string trimmed = className.Trim();
        var choices = new List<string> { PresetAuto };

        if (IsCssClass(trimmed))
        {
            choices.Add(PresetCssMaxDamage);
            choices.Add(PresetCssStandard);
        }
        else if (IsArcanaInvoker(trimmed))
        {
            choices.Add(PresetAiOptimized);
        }

        if (_classModesCache is not null && _classModesCache.TryGetValue(trimmed, out List<string>? jsonModes))
        {
            foreach (string mode in jsonModes)
            {
                if (!choices.Any(c => c.Equals(mode, StringComparison.OrdinalIgnoreCase)))
                    choices.Add(mode);
            }
        }
        else
        {
            // Fallback generic modes if class is not in AdvancedSkills.json
            foreach (string mode in new[] { "Solo", "Farm", "Supp", "Def", "Atk" })
            {
                if (!choices.Any(c => c.Equals(mode, StringComparison.OrdinalIgnoreCase)))
                    choices.Add(mode);
            }
        }

        if (!choices.Any(c => c.Equals(PresetDefault1234, StringComparison.OrdinalIgnoreCase)))
            choices.Add(PresetDefault1234);

        return choices.ToArray();
    }

    /// <summary>
    /// Custom AutoCompleteBox filter supporting substring match, AQW abbreviations (css, ap, loo, vdk, ai...),
    /// and automatic CamelCase / word-initial acronym matching.
    /// </summary>
    public static bool MatchesClassQuery(string? query, object? item)
    {
        string candidate = item?.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(query))
            return true;

        string q = query.Trim();
        if (candidate.Contains(q, StringComparison.OrdinalIgnoreCase))
            return true;

        // Compact alphanumeric query for abbreviation matching
        string compactQ = StripNonAlnum(q);
        if (compactQ.Length == 0)
            return true;

        // 1. Explicit AQW abbreviation table
        if (ClassAbbreviations.TryGetValue(compactQ, out string[]? targets))
        {
            if (targets.Any(t => candidate.Equals(t, StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        foreach (KeyValuePair<string, string[]> kv in ClassAbbreviations)
        {
            if (kv.Key.StartsWith(compactQ, StringComparison.OrdinalIgnoreCase) &&
                kv.Value.Any(t => candidate.Equals(t, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        // 2. Automatic acronym from word initials & CamelCase capitals (e.g. "ArchPaladin" -> "ap", "Chrono ShadowSlayer" -> "css")
        string acronym = BuildAcronym(candidate);
        if (acronym.StartsWith(compactQ, StringComparison.OrdinalIgnoreCase))
            return true;

        // 3. Compact substring without spaces (e.g. "archpal" -> "ArchPaladin")
        string compactCand = StripNonAlnum(candidate);
        return compactCand.Contains(compactQ, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resolves a typed abbreviation or partial class name into its canonical AQW class name if unambiguous.
    /// </summary>
    public static string ResolveClassName(string? rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
            return string.Empty;

        string trimmed = rawInput.Trim();
        string[] all = GetAllClassNames();

        // Exact match first
        string? exact = all.FirstOrDefault(c => c.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
            return exact;

        string compact = StripNonAlnum(trimmed);
        if (ClassAbbreviations.TryGetValue(compact, out string[]? mapped))
        {
            foreach (string target in mapped)
            {
                string? found = all.FirstOrDefault(c => c.Equals(target, StringComparison.OrdinalIgnoreCase));
                if (found is not null)
                    return found;
            }
            return mapped[0];
        }

        // Unique acronym match
        string[] acronymMatches = all.Where(c => BuildAcronym(c).Equals(compact, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (acronymMatches.Length == 1)
            return acronymMatches[0];

        return trimmed;
    }

    private static string StripNonAlnum(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char ch in s)
        {
            if (char.IsLetterOrDigit(ch))
                sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    private static string BuildAcronym(string name)
    {
        var sb = new StringBuilder(8);
        bool prevWasSep = true;
        char prevChar = '\0';
        foreach (char ch in name)
        {
            if (!char.IsLetterOrDigit(ch))
            {
                prevWasSep = true;
                prevChar = ch;
                continue;
            }

            if (prevWasSep || (char.IsUpper(ch) && char.IsLower(prevChar)))
                sb.Append(char.ToLowerInvariant(ch));

            prevWasSep = false;
            prevChar = ch;
        }
        return sb.ToString();
    }

    public static bool TryGetOptimizedForClass(string? className, out AuraSkillPreset preset)
    {
        if (!string.IsNullOrWhiteSpace(className) && VerifiedAuraClassDefaults.TryGetValue(className.Trim(), out preset))
            return true;
        preset = default;
        return false;
    }

    public static bool TryResolveNamedPreset(string? presetName, out AuraSkillPreset preset, out ClassUseMode? classUseMode)
    {
        preset = default;
        classUseMode = null;
        if (string.IsNullOrWhiteSpace(presetName) ||
            presetName.Equals(PresetAuto, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string trimmed = presetName.Trim();
        if (trimmed.Equals(PresetCssMaxDamage, StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("CSS Gunslinger Max-DPS", StringComparison.OrdinalIgnoreCase))
        {
            preset = CssMaxDamagePreset;
            return true;
        }
        if (trimmed.Equals(PresetCssStandard, StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("CSS Safe Nuke", StringComparison.OrdinalIgnoreCase))
        {
            preset = CssStandardPreset;
            return true;
        }
        if (trimmed.Equals(PresetAiOptimized, StringComparison.OrdinalIgnoreCase))
        {
            preset = AiOptimizedPreset;
            return true;
        }
        if (trimmed.Equals(PresetDefault1234, StringComparison.OrdinalIgnoreCase))
        {
            preset = new AuraSkillPreset("1 | 2 | 3 | 4", SkillUseMode.UseIfAvailable, 100);
            return true;
        }
        if (Enum.TryParse<ClassUseMode>(trimmed, ignoreCase: true, out ClassUseMode parsedMode))
        {
            classUseMode = parsedMode;
            return true;
        }

        // Raw custom Skua advanced skill string (e.g. "1 | 2 | 3 | 4")
        preset = new AuraSkillPreset(trimmed, SkillUseMode.UseIfAvailable, 100);
        return true;
    }
}
