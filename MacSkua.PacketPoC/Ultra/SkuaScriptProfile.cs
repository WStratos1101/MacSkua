// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.Text.RegularExpressions;

namespace MacSkua.PacketPoC.Ultra;

public enum BotMechanicKind
{
    GenericBot,
    StandardUltra,
    UltraSpeaker,
    UltraDage
}

public sealed class SkuaBotProfile
{
    public string ScriptPath { get; init; } = string.Empty;
    public string ScriptName { get; init; } = string.Empty;
    public string OptionsStorage { get; init; } = string.Empty;

    public string? ClassSyncFile { get; init; }
    public string[][] ClassSlots { get; init; } = Array.Empty<string[]>();
    public Dictionary<string, string> PreferredAssignments { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public bool AllowDuplicateClasses { get; init; }

    public string? WaitSyncFile { get; init; }
    public bool HasPreJoinWait { get; init; }
    public int? ScriptArmySize { get; init; }

    public string TargetMap { get; init; } = string.Empty;
    public string TargetBoss { get; init; } = string.Empty;
    public string DefaultCell { get; init; } = "Enter";
    public string DefaultPad { get; init; } = "Spawn";

    public List<string> TauntClasses { get; init; } = new();
    public List<string> DecayClasses { get; init; } = new();
    public bool UsesTimerTaunt { get; init; }
    public double TauntIntervalSeconds { get; init; } = 12.0;

    public string? TruthTurnSyncFile { get; init; }
    public string? ListenTurnSyncFile { get; init; }
    public string? CompletionSyncFile { get; init; }
    public List<int> QuestIds { get; init; } = new();
    public List<string> DropNames { get; init; } = new();

    public BotMechanicKind Mechanic { get; init; } = BotMechanicKind.GenericBot;

    public bool RequiresSyncedRunner =>
        !string.IsNullOrWhiteSpace(ClassSyncFile) ||
        !string.IsNullOrWhiteSpace(WaitSyncFile) ||
        Mechanic is BotMechanicKind.UltraSpeaker or BotMechanicKind.UltraDage or BotMechanicKind.StandardUltra;
}

/// <summary>
/// System-level static + .cfg analyzer for Skua C# scripts (Ultras v1, Ultrasv2, Ultrasv3, ChallengeBosses, Ultrav4, Army).
/// Extracts exact sync file names, class slots, preferred username bindings, WaitForArmy ordering, target map/boss, and roles
/// without hardcoding individual bot filenames.
/// </summary>
public static class SkuaScriptProfileParser
{
    private static readonly HashSet<string> SafePrepMaps = new(StringComparer.OrdinalIgnoreCase)
    {
        "whitemap", "battleon", "battleontown", "alchemyacademy", "yulgar", "house"
    };

    public static SkuaBotProfile ParseFile(string scriptPath, string? macSkuaOptionsDir = null)
    {
        string scriptName = Path.GetFileName(scriptPath);
        if (string.IsNullOrWhiteSpace(scriptPath) || !File.Exists(scriptPath))
            return new SkuaBotProfile { ScriptPath = scriptPath, ScriptName = scriptName };

        string code = File.ReadAllText(scriptPath);
        return ParseSource(code, scriptPath, macSkuaOptionsDir);
    }

    public static SkuaBotProfile ParseSource(string code, string scriptPath, string? macSkuaOptionsDir = null)
    {
        string scriptName = Path.GetFileName(scriptPath);
        string optionsDir = !string.IsNullOrWhiteSpace(macSkuaOptionsDir)
            ? macSkuaOptionsDir
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "MacSkua", "options");

        // Strip single-line comments to avoid matching commented-out sync calls
        string cleaned = Regex.Replace(code, @"//[^\r\n]*", string.Empty);

        // 1. Resolve all const/static string fields in the script so identifier references resolve cleanly
        Dictionary<string, string> stringConsts = ExtractStringConstants(cleaned);

        // 2. OptionsStorage & saved .cfg overrides (e.g. MacSkua/options/UltraSpeaker-v2.cfg)
        string optionsStorage = ExtractOptionsStorage(cleaned);
        Dictionary<string, string> cfgOptions = LoadCfgOptions(optionsDir, optionsStorage);

        // 3. Extract script Option<T> defaults from Options = new() { ... }
        Dictionary<string, string> scriptStringDefaults = ExtractOptionStringDefaults(cleaned);
        Dictionary<string, int> scriptIntDefaults = ExtractOptionIntDefaults(cleaned);

        // 4. Class sync file name
        string? classSyncFile = ExtractClassSyncFile(cleaned, stringConsts);

        // 5. WaitForArmy sync file name & pre-join vs post-join ordering
        (string? waitSyncFile, int firstWaitPos, int waitCallCount, int? waitArgArmySize) = ExtractWaitForArmyInfo(cleaned, stringConsts);

        // 6. Target map & first boss-map join position
        (string targetMap, int firstBossJoinPos) = ExtractTargetMap(cleaned, stringConsts);

        // 7. Target boss name
        string targetBoss = ExtractTargetBoss(cleaned, stringConsts);

        // 8. Army size
        int? armySize = ResolveArmySize(cfgOptions, scriptIntDefaults, cleaned, waitArgArmySize);

        // 9. Class slots + preferred assignments + allowDuplicates
        (string[][] classSlots, Dictionary<string, string> preferred, bool allowDupes) = ExtractClassSlots(
            cleaned,
            stringConsts,
            cfgOptions,
            scriptStringDefaults,
            armySize);

        // 10. Taunter / Decayer classes & timer-taunt detection
        List<string> tauntClasses = ExtractRoleClasses(cleaned, stringConsts, cfgOptions, scriptStringDefaults, isDecay: false);
        List<string> decayClasses = ExtractRoleClasses(cleaned, stringConsts, cfgOptions, scriptStringDefaults, isDecay: true);
        bool usesTimerTaunt = cleaned.Contains("tauntOffsetSeconds", StringComparison.OrdinalIgnoreCase) ||
                              cleaned.Contains("tauntIntervalSeconds", StringComparison.OrdinalIgnoreCase);

        double tauntInterval = 12.0;
        Match intervalMatch = Regex.Match(cleaned, @"tauntIntervalSeconds\s*=\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
        if (intervalMatch.Success && double.TryParse(intervalMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out double parsedIntv))
            tauntInterval = parsedIntv;

        // 11. Auxiliary sync files (Turn, Completion), QuestIds & DropNames
        string? truthTurnSync = ExtractNamedSyncFile(cleaned, stringConsts, "TruthTurn");
        string? listenTurnSync = ExtractNamedSyncFile(cleaned, stringConsts, "ListenTurn");
        string? completionSync = ExtractNamedSyncFile(cleaned, stringConsts, "Completion");
        List<int> questIds = ExtractQuestIds(cleaned);
        List<string> dropNames = ExtractDropNames(cleaned);

        // 12. Pre-join wait detection: true if WaitForArmy is called before boss Join OR called >= 2 times
        bool hasPreJoinWait = waitCallCount >= 2 ||
                              (firstWaitPos >= 0 && firstBossJoinPos >= 0 && firstWaitPos < firstBossJoinPos);

        // 13. Mechanic kind & default cell
        BotMechanicKind mechanic = DetectMechanic(targetMap, scriptName, classSyncFile, waitSyncFile);
        string defaultCell = targetMap.Equals("ultraspeaker", StringComparison.OrdinalIgnoreCase) ? "Boss" : "Enter";
        string defaultPad = targetMap.Equals("ultraspeaker", StringComparison.OrdinalIgnoreCase) ? "Left" : "Spawn";

        return new SkuaBotProfile
        {
            ScriptPath = scriptPath,
            ScriptName = scriptName,
            OptionsStorage = optionsStorage,
            ClassSyncFile = classSyncFile,
            ClassSlots = classSlots,
            PreferredAssignments = preferred,
            AllowDuplicateClasses = allowDupes,
            WaitSyncFile = waitSyncFile,
            HasPreJoinWait = hasPreJoinWait,
            ScriptArmySize = armySize,
            TargetMap = targetMap,
            TargetBoss = targetBoss,
            DefaultCell = defaultCell,
            DefaultPad = defaultPad,
            TauntClasses = tauntClasses,
            DecayClasses = decayClasses,
            UsesTimerTaunt = usesTimerTaunt,
            TauntIntervalSeconds = tauntInterval,
            TruthTurnSyncFile = truthTurnSync,
            ListenTurnSyncFile = listenTurnSync,
            CompletionSyncFile = completionSync,
            QuestIds = questIds,
            DropNames = dropNames,
            Mechanic = mechanic
        };
    }

    private static Dictionary<string, string> ExtractStringConstants(string code)
    {
        Dictionary<string, string> map = new(StringComparer.OrdinalIgnoreCase);
        MatchCollection matches = Regex.Matches(
            code,
            @"(?:const|readonly|static)\s+string\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*""([^""]*)""");
        foreach (Match m in matches)
        {
            map[m.Groups[1].Value] = m.Groups[2].Value;
        }
        return map;
    }

    private static string ExtractOptionsStorage(string code)
    {
        Match m = Regex.Match(code, @"OptionsStorage\s*=\s*""([^""]+)""");
        return m.Success ? m.Groups[1].Value.Trim() : string.Empty;
    }

    private static Dictionary<string, string> LoadCfgOptions(string optionsDir, string optionsStorage)
    {
        Dictionary<string, string> dict = new(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(optionsStorage))
            return dict;

        string cfgPath = Path.Combine(optionsDir, $"{optionsStorage}.cfg");
        if (!File.Exists(cfgPath))
            return dict;

        try
        {
            foreach (string rawLine in File.ReadAllLines(cfgPath))
            {
                string line = rawLine.Trim();
                if (!line.StartsWith("Options:", StringComparison.OrdinalIgnoreCase))
                    continue;
                int eq = line.IndexOf('=');
                if (eq <= "Options:".Length)
                    continue;
                string key = line["Options:".Length..eq].Trim();
                string val = line[(eq + 1)..].Trim();
                dict[key] = val;
            }
        }
        catch { }

        return dict;
    }

    private static Dictionary<string, string> ExtractOptionStringDefaults(string code)
    {
        Dictionary<string, string> dict = new(StringComparer.OrdinalIgnoreCase);
        // Matches: new Option<string>("Key", "Display", "Desc" + ..., "DefaultVal") without bleeding into the next Option
        MatchCollection matches = Regex.Matches(
            code,
            @"new\s+Option<string>\s*\(\s*""([^""]+)""\s*,(?:(?!new\s+Option)[\s\S])*?,\s*""([^""]*)""\s*\)");
        foreach (Match m in matches)
        {
            string key = m.Groups[1].Value.Trim();
            string val = m.Groups[2].Value.Trim();
            if (!dict.ContainsKey(key))
                dict[key] = val;
        }
        return dict;
    }

    private static Dictionary<string, int> ExtractOptionIntDefaults(string code)
    {
        Dictionary<string, int> dict = new(StringComparer.OrdinalIgnoreCase);
        MatchCollection matches = Regex.Matches(
            code,
            @"new\s+Option<int>\s*\(\s*""([^""]+)""\s*,[^;]*?,\s*(\d+)\s*\)");
        foreach (Match m in matches)
        {
            string key = m.Groups[1].Value.Trim();
            if (int.TryParse(m.Groups[2].Value, out int val) && !dict.ContainsKey(key))
                dict[key] = val;
        }
        return dict;
    }

    private static string? ExtractClassSyncFile(string code, Dictionary<string, string> consts)
    {
        // 1. Direct call with string literal
        Match m = Regex.Match(
            code,
            @"(?:CustomClassSync|EquipPresetClasses|EquipUltraDailyPresetClasses(?:Safe)?|EquipClassSync)\s*\([^;]*?""([^""]+\.sync)""");
        if (m.Success)
            return m.Groups[1].Value.Trim();

        // 2. Direct call with const identifier (e.g. CustomClassSync(..., ClassSyncFile, ...))
        Match mId = Regex.Match(
            code,
            @"(?:CustomClassSync|EquipPresetClasses|EquipUltraDailyPresetClasses(?:Safe)?|EquipClassSync)\s*\([^;]*?\b([A-Za-z_][A-Za-z0-9_]*Sync[A-Za-z0-9_]*)\b");
        if (mId.Success && consts.TryGetValue(mId.Groups[1].Value, out string? resolved) && resolved.EndsWith(".sync", StringComparison.OrdinalIgnoreCase))
            return resolved.Trim();

        // 3. Named const string ClassSyncFile = "...sync"
        foreach (KeyValuePair<string, string> kv in consts)
        {
            if (kv.Key.Contains("ClassSync", StringComparison.OrdinalIgnoreCase) &&
                kv.Value.EndsWith(".sync", StringComparison.OrdinalIgnoreCase))
            {
                return kv.Value.Trim();
            }
        }

        return null;
    }

    private static (string? WaitSyncFile, int FirstWaitPos, int WaitCallCount, int? WaitArgArmySize) ExtractWaitForArmyInfo(
        string code,
        Dictionary<string, string> consts)
    {
        // Match WaitForArmy / NewWaitForArmy / WaitForArmySkills even when arg1 has nested parens like (int)Bot.Config.Get<Players>("PlayerCount") - 1
        MatchCollection calls = Regex.Matches(
            code,
            @"(?:NewWaitForArmy|WaitForArmySkills|WaitForArmy)\s*\(([^;]*?)\);");

        string? syncFile = null;
        int firstPos = -1;
        int count = 0;
        int? inferredArmySize = null;

        foreach (Match m in calls)
        {
            string argsText = m.Groups[1].Value;
            // Skip method definitions
            if (argsText.Contains("int quantity", StringComparison.Ordinal) ||
                argsText.Contains("string syncFilePath", StringComparison.Ordinal))
                continue;

            // Find string literal ending with .sync or known const identifier
            string? candidate = null;
            Match lit = Regex.Match(argsText, @"""([^""]+\.sync)""", RegexOptions.IgnoreCase);
            if (lit.Success)
            {
                candidate = lit.Groups[1].Value;
            }
            else
            {
                foreach (Match id in Regex.Matches(argsText, @"\b([A-Za-z_][A-Za-z0-9_]*)\b"))
                {
                    if (consts.TryGetValue(id.Groups[1].Value, out string? resolved) &&
                        resolved.EndsWith(".sync", StringComparison.OrdinalIgnoreCase))
                    {
                        candidate = resolved;
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(candidate))
                continue;

            if (syncFile is null || syncFile.Equals("UltraItemCheck.sync", StringComparison.OrdinalIgnoreCase))
                syncFile = candidate.Trim();

            if (firstPos < 0)
                firstPos = m.Index;
            count++;

            Match numArg = Regex.Match(argsText.TrimStart(), @"^(\d+)\s*,");
            if (inferredArmySize is null && numArg.Success && int.TryParse(numArg.Groups[1].Value, out int qty) && qty >= 1 && qty <= 10)
                inferredArmySize = qty + 1;
        }

        // Fallback: const string waitSyncFile = "..."
        if (string.IsNullOrWhiteSpace(syncFile))
        {
            foreach (KeyValuePair<string, string> kv in consts)
            {
                if (kv.Key.Contains("WaitSync", StringComparison.OrdinalIgnoreCase) &&
                    kv.Value.EndsWith(".sync", StringComparison.OrdinalIgnoreCase))
                {
                    syncFile = kv.Value.Trim();
                    break;
                }
            }
        }

        return (syncFile, firstPos, count, inferredArmySize);
    }

    private static (string TargetMap, int FirstBossJoinPos) ExtractTargetMap(string code, Dictionary<string, string> consts)
    {
        // 1. Check all Join(...) calls to find the first non-safe/non-town boss map and its position
        MatchCollection joins = Regex.Matches(
            code,
            @"(?:Core|Engine|C|Bot\.Map)\.Join\s*\(\s*([^,\)]+)");

        string? firstBossMap = null;
        int firstBossJoinPos = -1;

        foreach (Match m in joins)
        {
            string? resolved = ResolveStringArg(m.Groups[1].Value.Trim(), consts);
            if (string.IsNullOrWhiteSpace(resolved))
                continue;

            string baseMap = resolved.Split('-')[0].Trim();
            if (SafePrepMaps.Contains(baseMap))
                continue;

            firstBossMap = baseMap;
            firstBossJoinPos = m.Index;
            break;
        }

        // 2. Prefer explicit const string map = "..." if present
        if (consts.TryGetValue("map", out string? constMap) && !string.IsNullOrWhiteSpace(constMap) && !SafePrepMaps.Contains(constMap))
        {
            return (constMap.Split('-')[0].Trim(), firstBossJoinPos);
        }

        return (firstBossMap ?? string.Empty, firstBossJoinPos);
    }

    private static string ExtractTargetBoss(string code, Dictionary<string, string> consts)
    {
        if (consts.TryGetValue("boss", out string? constBoss) && !string.IsNullOrWhiteSpace(constBoss))
            return constBoss.Trim();

        Match m = Regex.Match(code, @"ChooseBestCell\s*\(\s*([^,\)]+)");
        if (m.Success)
        {
            string? resolved = ResolveStringArg(m.Groups[1].Value.Trim(), consts);
            if (!string.IsNullOrWhiteSpace(resolved))
                return resolved.Trim();
        }

        return string.Empty;
    }

    private static int? ResolveArmySize(
        Dictionary<string, string> cfgOptions,
        Dictionary<string, int> scriptIntDefaults,
        string code,
        int? waitArgArmySize)
    {
        if (cfgOptions.TryGetValue("ArmySize", out string? cfgVal) && int.TryParse(cfgVal, out int cfgSize) && cfgSize >= 1)
            return cfgSize;

        if (scriptIntDefaults.TryGetValue("ArmySize", out int optSize) && optSize >= 1)
            return optSize;

        Match m = Regex.Match(code, @"\bint\s+armySize\s*=\s*(\d+)\s*;");
        if (m.Success && int.TryParse(m.Groups[1].Value, out int literalSize) && literalSize >= 1)
            return literalSize;

        return waitArgArmySize;
    }

    private static (string[][] Slots, Dictionary<string, string> Preferred, bool AllowDupes) ExtractClassSlots(
        string code,
        Dictionary<string, string> consts,
        Dictionary<string, string> cfgOptions,
        Dictionary<string, string> scriptStringDefaults,
        int? armySize)
    {
        Dictionary<string, string> preferred = new(StringComparer.OrdinalIgnoreCase);

        // Priority 1 & 2: Class1..Class7 from .cfg overrides, falling back to script Option<string>("Class1"..) defaults
        List<string> optionClasses = new();
        for (int i = 1; i <= 7; i++)
        {
            string key = $"Class{i}";
            string? raw = null;
            if (cfgOptions.TryGetValue(key, out string? cfgVal) && !string.IsNullOrWhiteSpace(cfgVal))
                raw = cfgVal;
            else if (scriptStringDefaults.TryGetValue(key, out string? defVal) && !string.IsNullOrWhiteSpace(defVal))
                raw = defVal;

            if (string.IsNullOrWhiteSpace(raw))
                continue;

            // Support UltraGeneral's "ClassName,Username" syntax
            string[] split = raw.Split(',', 2, StringSplitOptions.TrimEntries);
            string clsName = split[0];
            if (string.IsNullOrWhiteSpace(clsName))
                continue;

            optionClasses.Add(clsName);
            if (split.Length == 2 && !string.IsNullOrWhiteSpace(split[1]) && !preferred.ContainsKey(split[1]))
                preferred[split[1]] = clsName;
        }

        if (optionClasses.Count > 0)
        {
            int targetSize = armySize ?? optionClasses.Count;
            bool allowDupes = optionClasses.Count < targetSize ||
                              optionClasses.Distinct(StringComparer.OrdinalIgnoreCase).Count() < optionClasses.Count;

            string[][] slots = optionClasses.Count >= targetSize
                ? optionClasses.Take(targetSize).Select(c => new[] { c }).ToArray()
                : Enumerable.Range(0, targetSize).Select(_ => optionClasses.ToArray()).ToArray();

            return (slots, preferred, allowDupes);
        }

        // Priority 3: UltraClassesByRole / classSlots / string[][] classes = (new[]) { new[] { ... }, dpsOptions, ... }
        Dictionary<string, string[]> localStringArrays = ExtractLocalStringArrays(code, consts);
        Match roleArr = Regex.Match(
            code,
            @"(?:UltraClassesByRole|classSlots|string\[\]\[\]\s+classes|classes)\s*=\s*(?:new(?:\s+string\[\])?\s*\[\s*\]\s*)?\{([\s\S]*?)\};");
        if (roleArr.Success)
        {
            string body = roleArr.Groups[1].Value;
            List<string[]> parsedSlots = new();

            // Scan top-level items in order: either `new[] { ... }` or a local string[] variable identifier like `dpsOptions`
            MatchCollection itemMatches = Regex.Matches(
                body,
                @"new(?:\s+string)?\s*\[\s*\]\s*\{([^}]*)\}|(?<![""A-Za-z0-9_])([A-Za-z_][A-Za-z0-9_]*)(?![""A-Za-z0-9_\(])");
            foreach (Match sm in itemMatches)
            {
                if (sm.Groups[1].Success)
                {
                    List<string> slotClasses = new();
                    foreach (string token in sm.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        string? resolved = ResolveStringArg(token, consts);
                        if (!string.IsNullOrWhiteSpace(resolved))
                            slotClasses.Add(resolved.Trim());
                    }
                    if (slotClasses.Count > 0)
                        parsedSlots.Add(slotClasses.ToArray());
                }
                else if (sm.Groups[2].Success && localStringArrays.TryGetValue(sm.Groups[2].Value, out string[]? arr) && arr.Length > 0)
                {
                    parsedSlots.Add(arr);
                }
            }

            if (parsedSlots.Count > 0)
            {
                bool allowDupes = Regex.IsMatch(code, @"allowDuplicates\s*[:=]\s*true", RegexOptions.IgnoreCase) ||
                                  (armySize.HasValue && armySize.Value > parsedSlots.Count);
                return (parsedSlots.ToArray(), preferred, allowDupes);
            }
        }

        // Priority 4: 1D string[] classes = new[] { "ArchPaladin", "Legion Revenant", ... } (Ultras v1)
        Match flatArr = Regex.Match(
            code,
            @"_\s*=>\s*new\s*\[\s*\]\s*\{([^}]+)\}");
        if (!flatArr.Success)
            flatArr = Regex.Match(code, @"string\[\]\s+classes\s*=\s*new(?:\s+string)?\[\]\s*\{([^}]+)\}");

        if (flatArr.Success)
        {
            List<string[]> slots = new();
            foreach (string token in flatArr.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string? resolved = ResolveStringArg(token, consts);
                if (!string.IsNullOrWhiteSpace(resolved))
                    slots.Add([resolved.Trim()]);
            }

            if (slots.Count > 0)
            {
                bool allowDupes = Regex.IsMatch(code, @"allowDuplicates\s*[:=]\s*true", RegexOptions.IgnoreCase);
                return (slots.ToArray(), preferred, allowDupes);
            }
        }

        return (Array.Empty<string[]>(), preferred, false);
    }

    private static Dictionary<string, string[]> ExtractLocalStringArrays(string code, Dictionary<string, string> consts)
    {
        Dictionary<string, string[]> arrays = new(StringComparer.OrdinalIgnoreCase);
        MatchCollection matches = Regex.Matches(
            code,
            @"string\[\]\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(?:new(?:\s+string)?\s*\[\s*\]\s*)?\{([^}]*)\}\s*;");
        foreach (Match m in matches)
        {
            List<string> items = new();
            foreach (string token in m.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string? resolved = ResolveStringArg(token, consts);
                if (!string.IsNullOrWhiteSpace(resolved))
                    items.Add(resolved.Trim());
            }
            if (items.Count > 0)
                arrays[m.Groups[1].Value] = items.ToArray();
        }
        return arrays;
    }

    private static List<string> ExtractRoleClasses(
        string code,
        Dictionary<string, string> consts,
        Dictionary<string, string> cfgOptions,
        Dictionary<string, string> scriptStringDefaults,
        bool isDecay)
    {
        HashSet<string> result = new(StringComparer.OrdinalIgnoreCase);

        if (isDecay)
        {
            foreach (KeyValuePair<string, string> kv in consts)
            {
                if (kv.Key.Contains("Decay", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(kv.Value))
                    result.Add(kv.Value.Trim());
            }
            return result.ToList();
        }

        // Taunter options from .cfg or script defaults (Taunter1..Taunter4)
        for (int i = 1; i <= 4; i++)
        {
            string key = $"Taunter{i}";
            if (cfgOptions.TryGetValue(key, out string? cv) && !string.IsNullOrWhiteSpace(cv))
                result.Add(cv.Trim());
            else if (scriptStringDefaults.TryGetValue(key, out string? dv) && !string.IsNullOrWhiteSpace(dv))
                result.Add(dv.Trim());
        }

        // Const taunter declarations (Taunter1, Taunter2, ListenTaunter, TruthTaunter1, etc.)
        foreach (KeyValuePair<string, string> kv in consts)
        {
            if (kv.Key.Contains("Taunt", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(kv.Value))
                result.Add(kv.Value.Trim());
        }

        return result.ToList();
    }

    private static List<int> ExtractQuestIds(string code)
    {
        HashSet<int> ids = new();
        foreach (Match m in Regex.Matches(code, @"(?:EnsureAccept|EnsureAcceptOnce|const\s+int\s+questId\s*=)\s*\(?\s*(\d{3,6})\b"))
        {
            if (int.TryParse(m.Groups[1].Value, out int qid) && qid > 0)
                ids.Add(qid);
        }
        return ids.ToList();
    }

    private static List<string> ExtractDropNames(string code)
    {
        HashSet<string> drops = new(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(code, @"(?:AddDrop|Drops\.Add)\s*\(\s*""([^""]+)"""))
        {
            string name = m.Groups[1].Value.Trim();
            if (!string.IsNullOrWhiteSpace(name))
                drops.Add(name);
        }
        return drops.ToList();
    }

    private static string? ExtractNamedSyncFile(string code, Dictionary<string, string> consts, string keyword)
    {
        foreach (KeyValuePair<string, string> kv in consts)
        {
            if (kv.Key.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                kv.Value.EndsWith(".sync", StringComparison.OrdinalIgnoreCase))
            {
                return kv.Value.Trim();
            }
        }

        Match m = Regex.Match(code, $@"""([^""]*{Regex.Escape(keyword)}[^""]*\.sync)""", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    private static string? ResolveStringArg(string raw, Dictionary<string, string> consts)
    {
        string trimmed = raw.Trim();
        if (trimmed.StartsWith('"') && trimmed.EndsWith('"') && trimmed.Length >= 2)
            return trimmed[1..^1];

        if (consts.TryGetValue(trimmed, out string? resolved))
            return resolved;

        return null;
    }

    private static BotMechanicKind DetectMechanic(string targetMap, string scriptName, string? classSyncFile, string? waitSyncFile)
    {
        if (targetMap.Equals("ultraspeaker", StringComparison.OrdinalIgnoreCase) ||
            scriptName.Contains("Speaker", StringComparison.OrdinalIgnoreCase))
            return BotMechanicKind.UltraSpeaker;

        if (targetMap.Equals("ultradage", StringComparison.OrdinalIgnoreCase) ||
            scriptName.Contains("Dage", StringComparison.OrdinalIgnoreCase))
            return BotMechanicKind.UltraDage;

        if (!string.IsNullOrWhiteSpace(classSyncFile) ||
            !string.IsNullOrWhiteSpace(waitSyncFile) ||
            targetMap.StartsWith("ultra", StringComparison.OrdinalIgnoreCase))
            return BotMechanicKind.StandardUltra;

        return BotMechanicKind.GenericBot;
    }
}
