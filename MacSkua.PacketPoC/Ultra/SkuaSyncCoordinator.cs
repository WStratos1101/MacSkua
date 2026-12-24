// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.Text;
using MacSkua.PacketPoC.State;

namespace MacSkua.PacketPoC.Ultra;

/// <summary>
/// System-level implementation of Skua's army sync protocols (compatible with Ultras v1, Ultrasv2, Ultrasv3, ChallengeBosses, Ultrav4):
/// 1) Class Sync ({SkuaDataDir}/Options/{classSyncFile}):
///    - Compatible with BOTH 2-phase EquipClassSync (v1/v2: "{user}:{classes}:{ts}" -> "{user}:READY|{classes}:{ts}")
///      AND 1-phase UltraCustomClassSync (v3/v4: "{user}:READY|{classes}:{ts}").
///    - Supports preferred username assignments ("ClassName,Username") and deterministic greedy slot assignment.
/// 2) WaitForArmy / NewWaitForArmy ({SkuaDataDir}/{waitSyncFile}):
///    - Format: "{user}|{realClass}:1:{ts}"
/// 3) Turn / Completion Sync ({SkuaDataDir}/Options/*.sync):
///    - Turn: "{user}:{turn}:{ts}"
///    - Completion: "{user}|{realClass}:{0|1}:{ts}"
/// </summary>
public sealed class SkuaSyncCoordinator
{
    private static readonly object _fileLock = new();

    private static readonly HashSet<string> IgnoredPlaceholderClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "UserPipeClass", "No Class", "Blank", "Default"
    };

    public string SkuaDataDir { get; }
    public string OptionsDir => Path.Combine(SkuaDataDir, "Options");

    public SkuaSyncCoordinator(string? skuaDataDirOverride = null)
    {
        SkuaDataDir = string.IsNullOrWhiteSpace(skuaDataDirOverride)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Skua")
            : skuaDataDirOverride;
        Directory.CreateDirectory(SkuaDataDir);
        Directory.CreateDirectory(OptionsDir);
    }

    public static List<string> GetRealOwnedClasses(GameState state)
    {
        lock (state.SyncRoot)
        {
            return state.Inventory.Values
                .Concat(state.Bank.Values)
                .Where(i =>
                    i.Category.Equals("Class", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(i.Name) &&
                    !IgnoredPlaceholderClasses.Contains(i.Name.Trim()))
                .Select(i => i.Name.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public static string GetRealEquippedClass(GameState state, string? fallbackAssignedClass = null)
    {
        if (!string.IsNullOrWhiteSpace(fallbackAssignedClass) &&
            !IgnoredPlaceholderClasses.Contains(fallbackAssignedClass.Trim()))
        {
            return fallbackAssignedClass.Trim();
        }

        lock (state.SyncRoot)
        {
            string? eq = state.Inventory.Values
                .FirstOrDefault(i =>
                    i.Category.Equals("Class", StringComparison.OrdinalIgnoreCase) &&
                    i.Equipped &&
                    !string.IsNullOrWhiteSpace(i.Name) &&
                    !IgnoredPlaceholderClasses.Contains(i.Name.Trim()))?.Name;
            if (!string.IsNullOrWhiteSpace(eq))
                return eq.Trim();

            string? any = state.Inventory.Values
                .FirstOrDefault(i =>
                    i.Category.Equals("Class", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(i.Name) &&
                    !IgnoredPlaceholderClasses.Contains(i.Name.Trim()))?.Name;
            if (!string.IsNullOrWhiteSpace(any))
                return any.Trim();
        }

        return "ArchPaladin";
    }

    /// <summary>
    /// Backwards-compatible wrapper for RunClassSyncAsync.
    /// </summary>
    public Task<string?> RunCustomClassSyncAsync(
        GameState state,
        string[][] classSlots,
        int armySize,
        string syncFileName,
        Action<string>? log,
        CancellationToken ct)
    {
        return RunClassSyncAsync(
            state,
            classSlots,
            armySize,
            syncFileName,
            allowDuplicates: armySize > classSlots.Length,
            preferredUsernameAssignments: null,
            log: log,
            ct: ct);
    }

    /// <summary>
    /// Universal class sync compatible with BOTH:
    /// - 2-phase EquipClassSync (Ultras v1/v2, UltraGeneral.EquipPresetClasses, ChallengeBosses)
    /// - 1-phase UltraCustomClassSync (Ultrasv3 / Ultrav4)
    /// Writes "{user}:READY|{classes}:{ts}" which satisfies Phase 1 registration AND Phase 2 READY checks,
    /// then waits until all armySize accounts are registered AND marked READY before computing deterministic assignments.
    /// </summary>
    public async Task<string?> RunClassSyncAsync(
        GameState state,
        string[][] classSlots,
        int armySize,
        string syncFileName,
        bool allowDuplicates,
        Dictionary<string, string>? preferredUsernameAssignments,
        Action<string>? log,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(syncFileName) || armySize < 1)
            return null;

        string fileNameOnly = Path.GetFileName(syncFileName);
        string syncFile = Path.Combine(OptionsDir, fileNameOnly);
        string username;
        lock (state.SyncRoot) { username = state.Username; }
        if (string.IsNullOrWhiteSpace(username))
            return null;

        HashSet<string> allNeeded = new(StringComparer.OrdinalIgnoreCase);
        foreach (string[] slot in classSlots)
            foreach (string cls in slot)
                allNeeded.Add(cls);

        List<string> owned = GetRealOwnedClasses(state);
        List<string> myNeeded = allNeeded.Count > 0
            ? owned.Where(c => allNeeded.Contains(c)).ToList()
            : owned;
        if (myNeeded.Count == 0)
            myNeeded = owned;

        string readyPayload = $"READY|{string.Join(",", myNeeded)}";
        UpsertColonEntry(syncFile, username, $"{username}:{readyPayload}");
        log?.Invoke($"[ClassSync] ({fileNameOnly}) Owns: {(myNeeded.Count > 0 ? string.Join(",", myNeeded) : "none")} -> waiting for {armySize}/{armySize}");

        const int staleSec = 600;
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMinutes(5);
        DateTimeOffset lastWriteUtc = DateTimeOffset.UtcNow;
        int lastTotal = -1;
        int lastReady = -1;
        Dictionary<string, List<string>> playerClasses = new(StringComparer.OrdinalIgnoreCase);

        while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < deadline)
        {
            (Dictionary<string, List<string>> allMap, int readyCount) = ReadClassSyncEntries(syncFile, staleSec);
            playerClasses = allMap;

            if (allMap.Count != lastTotal || readyCount != lastReady)
            {
                lastTotal = allMap.Count;
                lastReady = readyCount;
                log?.Invoke($"[ClassSync] ({fileNameOnly}) Registered: {lastTotal}/{armySize} (Ready: {lastReady}/{armySize})");
            }

            if (allMap.Count >= armySize && readyCount >= armySize)
                break;

            DateTimeOffset now = DateTimeOffset.UtcNow;
            bool selfMissing = !allMap.ContainsKey(username);
            if (selfMissing || (now - lastWriteUtc).TotalMilliseconds >= 2000)
            {
                UpsertColonEntry(syncFile, username, $"{username}:{readyPayload}");
                lastWriteUtc = now;
            }
            await Task.Delay(250, ct).ConfigureAwait(false);
        }

        if (playerClasses.Count < armySize)
        {
            log?.Invoke($"[ClassSync] ({fileNameOnly}) Timed out ({playerClasses.Count}/{armySize}).");
            return null;
        }

        // Flush settle matching CoreUltrav3.EquipClassSync & UltraCustomClassSync
        await Task.Delay(500, ct).ConfigureAwait(false);
        (playerClasses, _) = ReadClassSyncEntries(syncFile, staleSec);

        if (classSlots.Length == 0)
            return GetRealEquippedClass(state);

        Dictionary<string, string> assignments = ComputeDeterministicAssignments(
            playerClasses,
            classSlots,
            allowDuplicates,
            preferredUsernameAssignments);

        if (assignments.TryGetValue(username, out string? assigned))
        {
            log?.Invoke($"[ClassSync] ({fileNameOnly}) Assigned -> {assigned}");
            return assigned;
        }

        return null;
    }

    public static Dictionary<string, string> ComputeDeterministicAssignments(
        Dictionary<string, List<string>> playerClasses,
        string[][] classSlots,
        bool allowDuplicates,
        Dictionary<string, string>? preferredUsernameAssignments = null)
    {
        Dictionary<string, int> classMaxCount = new(StringComparer.OrdinalIgnoreCase);
        if (allowDuplicates)
        {
            foreach (string[] slot in classSlots)
                foreach (string cls in slot)
                    classMaxCount[cls] = classMaxCount.GetValueOrDefault(cls, 0) + 1;
        }

        Dictionary<string, string> assignments = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> assignedPlayers = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> classUsedCount = new(StringComparer.OrdinalIgnoreCase);
        HashSet<int> filledSlots = new();

        List<string> sortedPlayers = playerClasses.Keys
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Phase A: Honor explicit preferred username bindings ("ClassName,Username") matching CoreUltrav3.EquipClassSync
        if (preferredUsernameAssignments is { Count: > 0 })
        {
            foreach (KeyValuePair<string, string> pref in preferredUsernameAssignments)
            {
                string targetUser = sortedPlayers.FirstOrDefault(p => p.Equals(pref.Key, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
                if (string.IsNullOrWhiteSpace(targetUser) || assignedPlayers.Contains(targetUser))
                    continue;
                if (!playerClasses[targetUser].Any(c => c.Equals(pref.Value, StringComparison.OrdinalIgnoreCase)))
                    continue;

                int matchingSlot = -1;
                for (int s = 0; s < classSlots.Length; s++)
                {
                    if (filledSlots.Contains(s)) continue;
                    if (classSlots[s].Any(c => c.Equals(pref.Value, StringComparison.OrdinalIgnoreCase)))
                    {
                        matchingSlot = s;
                        break;
                    }
                }

                if (matchingSlot >= 0)
                {
                    assignments[targetUser] = pref.Value;
                    assignedPlayers.Add(targetUser);
                    classUsedCount[pref.Value] = classUsedCount.GetValueOrDefault(pref.Value, 0) + 1;
                    filledSlots.Add(matchingSlot);
                }
            }
        }

        // Phase B: Deterministic greedy assignment for remaining slots
        for (int s = 0; s < classSlots.Length; s++)
        {
            if (filledSlots.Contains(s))
                continue;

            foreach (string acceptedClass in classSlots[s])
            {
                int used = classUsedCount.GetValueOrDefault(acceptedClass, 0);
                if (allowDuplicates)
                {
                    if (used >= classMaxCount.GetValueOrDefault(acceptedClass, 0))
                        continue;
                }
                else if (used >= 1)
                {
                    continue;
                }

                List<string> candidates = sortedPlayers
                    .Where(p =>
                        !assignedPlayers.Contains(p) &&
                        playerClasses[p].Any(c => c.Equals(acceptedClass, StringComparison.OrdinalIgnoreCase)))
                    .ToList();

                if (candidates.Count == 0)
                    continue;

                string best = candidates
                    .OrderBy(p =>
                    {
                        int canFill = 0;
                        for (int s2 = 0; s2 < classSlots.Length; s2++)
                        {
                            if (filledSlots.Contains(s2)) continue;
                            if (classSlots[s2].Any(c => playerClasses[p].Any(pc => pc.Equals(c, StringComparison.OrdinalIgnoreCase))))
                                canFill++;
                        }
                        return canFill;
                    })
                    .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .First();

                assignments[best] = acceptedClass;
                assignedPlayers.Add(best);
                classUsedCount[acceptedClass] = used + 1;
                filledSlots.Add(s);
                break;
            }
        }

        return assignments;
    }

    /// <summary>
    /// Runs WaitForArmy / NewWaitForArmy barrier ({SkuaDataDir}/{waitSyncFileName}), writing {username}|{className}:1:{ts}
    /// and waiting until at least <paramref name="armySize"/> distinct players are ready.
    /// </summary>
    public async Task<bool> RunWaitForArmyAsync(
        GameState state,
        string className,
        int armySize,
        string waitSyncFileName,
        Action<string>? log,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(waitSyncFileName) || armySize < 1)
            return true;

        string fileNameOnly = Path.GetFileName(waitSyncFileName);
        string syncFile = Path.Combine(SkuaDataDir, fileNameOnly);
        string username;
        lock (state.SyncRoot) { username = state.Username; }
        if (string.IsNullOrWhiteSpace(username))
            return false;

        string safeClass = GetRealEquippedClass(state, className);
        // Only count entries from the current run window (within 30s before this barrier started)
        // so stale 4/4 entries left over from a previous run <10m ago cannot cause a phantom pass.
        long minFreshTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 30;
        UpsertWaitForArmyEntry(syncFile, username, safeClass);
        log?.Invoke($"[WaitForArmy] ({fileNameOnly}) Ready as {username}|{safeClass} -> waiting for {armySize}/{armySize}");

        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMinutes(5);
        DateTimeOffset lastWriteUtc = DateTimeOffset.UtcNow;
        int lastReady = -1;

        while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < deadline)
        {
            (int ready, bool selfPresent) = CountWaitForArmyReady(syncFile, username, staleSec: 600, minTimestamp: minFreshTimestamp);
            if (ready != lastReady)
            {
                lastReady = ready;
                log?.Invoke($"[WaitForArmy] ({fileNameOnly}) Ready: {ready}/{armySize}");
            }

            if (ready >= armySize)
                return true;

            DateTimeOffset now = DateTimeOffset.UtcNow;
            if (!selfPresent || (now - lastWriteUtc).TotalMilliseconds >= 2000)
            {
                UpsertWaitForArmyEntry(syncFile, username, safeClass);
                lastWriteUtc = now;
            }
            await Task.Delay(250, ct).ConfigureAwait(false);
        }

        return false;
    }

    public void WriteCompletionEntry(string completionSyncFileName, string username, string className, bool completed)
    {
        if (string.IsNullOrWhiteSpace(completionSyncFileName) || string.IsNullOrWhiteSpace(username))
            return;

        string path = Path.Combine(OptionsDir, Path.GetFileName(completionSyncFileName));
        string key = $"{username}|{className}".Replace(":", "-");
        UpsertWaitForArmyEntryWithValue(path, username, key, completed ? "1" : "0");
    }

    public void WriteTurn(string turnSyncFileName, string username, int turn)
    {
        string path = Path.Combine(OptionsDir, Path.GetFileName(turnSyncFileName));
        UpsertColonEntry(path, username, $"{username}:{turn}");
    }

    public int ReadMaxTurn(string turnSyncFileName)
    {
        string path = Path.Combine(OptionsDir, Path.GetFileName(turnSyncFileName));
        if (!File.Exists(path))
            return 0;

        int maxTurn = 0;
        foreach (string line in ReadAllLinesSafe(path))
        {
            string[] parts = line.Split(':');
            if (parts.Length >= 3 && int.TryParse(parts[1], out int t) && t > maxTurn)
                maxTurn = t;
        }
        return maxTurn;
    }

    private static (Dictionary<string, List<string>> AllUsers, int ReadyCount) ReadClassSyncEntries(string filePath, int staleSec)
    {
        Dictionary<string, List<string>> map = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> readyUsers = new(StringComparer.OrdinalIgnoreCase);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        foreach (string line in ReadAllLinesSafe(filePath))
        {
            string[] parts = line.Split(':');
            if (parts.Length < 3) continue;
            if (!long.TryParse(parts[^1], out long ts)) continue;
            if (now - ts > staleSec) continue;

            string user = parts[0].Trim();
            if (string.IsNullOrWhiteSpace(user)) continue;

            string payload = parts[1];
            bool isReady = payload.StartsWith("READY|", StringComparison.OrdinalIgnoreCase);
            string classCsv = isReady ? payload["READY|".Length..] : payload;

            List<string> classes = classCsv
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(c => !IgnoredPlaceholderClasses.Contains(c))
                .ToList();

            map[user] = classes;
            if (isReady)
                readyUsers.Add(user);
        }

        return (map, readyUsers.Count);
    }

    private static (int ReadyCount, bool SelfPresent) CountWaitForArmyReady(
        string filePath,
        string selfUsername,
        int staleSec,
        long minTimestamp = 0)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        HashSet<string> readyUsers = new(StringComparer.OrdinalIgnoreCase);

        foreach (string line in ReadAllLinesSafe(filePath))
        {
            string[] parts = line.Split(':');
            if (parts.Length < 3) continue;
            if (parts[1].Trim() != "1") continue;
            if (!long.TryParse(parts[2], out long ts)) continue;
            if (staleSec > 0 && now - ts > staleSec) continue;
            if (minTimestamp > 0 && ts < minTimestamp) continue;

            string user = parts[0].Split('|')[0].Trim();
            if (!string.IsNullOrWhiteSpace(user))
                readyUsers.Add(user);
        }

        return (readyUsers.Count, readyUsers.Contains(selfUsername));
    }

    private static string[] ReadAllLinesSafe(string filePath)
    {
        if (!File.Exists(filePath))
            return Array.Empty<string>();

        lock (_fileLock)
        {
            try
            {
                using FileStream fs = new(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using StreamReader sr = new(fs, Encoding.UTF8);
                List<string> lines = new();
                string? line;
                while ((line = sr.ReadLine()) is not null)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        lines.Add(line.Trim());
                }
                return lines.ToArray();
            }
            catch
            {
                return Array.Empty<string>();
            }
        }
    }

    private static bool UpsertColonEntry(string filePath, string username, string prefixWithoutTimestamp)
    {
        lock (_fileLock)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            List<string> lines = new();
            bool existed = false;

            if (File.Exists(filePath))
            {
                try
                {
                    using FileStream fs = new(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using StreamReader sr = new(fs, Encoding.UTF8);
                    string? line;
                    while ((line = sr.ReadLine()) is not null)
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        string[] parts = line.Split(':');
                        if (parts.Length >= 1 && string.Equals(parts[0].Trim(), username, StringComparison.OrdinalIgnoreCase))
                        {
                            existed = true;
                            continue;
                        }
                        lines.Add(line);
                    }
                }
                catch { return false; }
            }

            lines.Add($"{prefixWithoutTimestamp}:{now}");
            return WriteLinesAtomic(filePath, lines) && !existed;
        }
    }

    private static bool UpsertWaitForArmyEntry(string filePath, string username, string className)
    {
        string key = $"{username}|{className}".Replace(":", "-");
        return UpsertWaitForArmyEntryWithValue(filePath, username, key, "1");
    }

    private static bool UpsertWaitForArmyEntryWithValue(string filePath, string username, string key, string value)
    {
        lock (_fileLock)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            List<string> lines = new();
            bool existed = false;

            if (File.Exists(filePath))
            {
                try
                {
                    using FileStream fs = new(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using StreamReader sr = new(fs, Encoding.UTF8);
                    string? line;
                    while ((line = sr.ReadLine()) is not null)
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        string[] parts = line.Split(':');
                        if (parts.Length >= 1)
                        {
                            string existingUser = parts[0].Split('|')[0].Trim();
                            if (string.Equals(existingUser, username, StringComparison.OrdinalIgnoreCase))
                            {
                                existed = true;
                                continue;
                            }
                        }
                        lines.Add(line);
                    }
                }
                catch { return false; }
            }

            lines.Add($"{key}:{value}:{now}");
            return WriteLinesAtomic(filePath, lines) && !existed;
        }
    }

    private static bool WriteLinesAtomic(string filePath, List<string> lines)
    {
        try
        {
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            string tmp = $"{filePath}.skadi.{Environment.ProcessId}.{Environment.CurrentManagedThreadId}.tmp";
            File.WriteAllLines(tmp, lines, new UTF8Encoding(false));
            File.Move(tmp, filePath, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
