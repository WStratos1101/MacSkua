// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

namespace MacSkua.PacketPoC.State;

public sealed record AuraEntry(
    string Name,
    double Value,
    double DurationSeconds,
    DateTimeOffset AppliedAtUtc,
    DateTimeOffset ExpiresAtUtc)
{
    public bool IsActive(DateTimeOffset now) => DurationSeconds <= 0 || ExpiresAtUtc > now;
}

public sealed class SkillSlotState
{
    public int Index { get; init; }
    public string Ref { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int CooldownMs { get; set; }
    public int MpCost { get; set; }
    public string TargetType { get; set; } = "h"; // "h" = hostile, "f" = friendly, "s" = self
    public DateTimeOffset LastUsedUtc { get; set; } = DateTimeOffset.MinValue;

    public int EffectiveCooldownMs(double haste)
    {
        double clamped = Math.Clamp(haste, -1.0, 0.5);
        return (int)Math.Round(CooldownMs * (1.0 - clamped));
    }

    public bool IsReady(DateTimeOffset now, double haste)
    {
        if (string.IsNullOrWhiteSpace(Ref))
            return false;
        return (now - LastUsedUtc).TotalMilliseconds >= EffectiveCooldownMs(haste);
    }
}

public sealed class MonsterState
{
    public int MonMapId { get; init; }
    public int MonId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Cell { get; set; } = string.Empty;
    public int Hp { get; set; }
    public int MaxHp { get; set; }
    public int State { get; set; } = 1; // 0=dead, 1=idle, 2=combat
    public Dictionary<string, AuraEntry> Auras { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsAlive => Hp > 0 && State != 0;
}

public sealed class InventoryEntry
{
    public int ItemId { get; init; }
    public int CharItemId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public bool Equipped { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Link { get; set; } = string.Empty; // sLink: "scroll", "tonic", "elixir", "potion"
    public string Meta { get; set; } = string.Empty; // sMeta: "517" (Enrage), "518" (Decay), etc.
}

public sealed class DropEntry
{
    public int ItemId { get; init; }
    public string Name { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public DateTimeOffset DroppedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record CombatEvent(
    DateTimeOffset TimestampUtc,
    string Kind,
    string Text,
    string? Source = null,
    string? Zone = null);

public sealed class GameState
{
    private readonly object _sync = new();

    public string Username { get; set; } = string.Empty;
    public string UsernameLower => Username.ToLowerInvariant();
    public int UserId { get; set; }
    public int CharId { get; set; }

    public string MapName { get; set; } = string.Empty;
    public string AreaName { get; set; } = string.Empty;
    public int RoomId { get; set; } = 1;
    public string Cell { get; set; } = "Enter";
    public string Pad { get; set; } = "Spawn";
    public int X { get; set; }
    public int Y { get; set; }

    public int Hp { get; set; }
    public int MaxHp { get; set; }
    public int Mp { get; set; }
    public int MaxMp { get; set; }
    public int PlayerState { get; set; } = 1; // 0=dead, 1=idle, 2=combat
    public double Haste { get; set; } = 0.0;
    public string CurrentZone { get; set; } = string.Empty;

    public bool IsAlive => PlayerState != 0 && (MaxHp == 0 || Hp > 0);
    public bool InventoryLoaded { get; set; }
    public bool BankLoaded { get; set; }

    public Dictionary<string, AuraEntry> PlayerAuras { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, (string Cell, string Pad)> OtherPlayers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<int, string> EntityIdToUsername { get; } = new();
    public Dictionary<string, int> PlayerTargetMonMapId { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<int, MonsterState> Monsters { get; } = new();
    public Dictionary<int, InventoryEntry> Inventory { get; } = new();
    public Dictionary<int, InventoryEntry> Bank { get; } = new();
    public Dictionary<int, DropEntry> Drops { get; } = new();
    public SkillSlotState[] Skills { get; } = CreateDefaultSkills();

    public object SyncRoot => _sync;

    public event Action<CombatEvent>? CombatEventReceived;

    private static SkillSlotState[] CreateDefaultSkills() =>
    [
        new SkillSlotState { Index = 0, Ref = "aa", Name = "Auto Attack", CooldownMs = 2000, MpCost = 0, TargetType = "h" },
        new SkillSlotState { Index = 1, Ref = "a1", Name = "Skill 1", CooldownMs = 3000, MpCost = 10, TargetType = "h" },
        new SkillSlotState { Index = 2, Ref = "a2", Name = "Skill 2", CooldownMs = 6000, MpCost = 15, TargetType = "h" },
        new SkillSlotState { Index = 3, Ref = "a3", Name = "Skill 3", CooldownMs = 8000, MpCost = 20, TargetType = "h" },
        new SkillSlotState { Index = 4, Ref = "a4", Name = "Skill 4", CooldownMs = 12000, MpCost = 25, TargetType = "h" },
        new SkillSlotState { Index = 5, Ref = "i1", Name = "Scroll of Enrage", CooldownMs = 10000, MpCost = 0, TargetType = "h" }
    ];

    public void EmitEvent(CombatEvent evt)
    {
        CombatEventReceived?.Invoke(evt);
    }

    public bool HasPlayerAura(string auraName)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        lock (_sync)
        {
            return PlayerAuras.TryGetValue(auraName, out AuraEntry? entry) && entry.IsActive(now);
        }
    }

    public double GetPlayerAuraValue(string auraName)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        lock (_sync)
        {
            if (PlayerAuras.TryGetValue(auraName, out AuraEntry? entry) && entry.IsActive(now))
                return entry.Value;
            return 0;
        }
    }

    public IReadOnlyList<string> GetActivePlayerAuraNames()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        lock (_sync)
        {
            return PlayerAuras.Values
                .Where(a => a.IsActive(now))
                .Select(a => a.Value > 1 ? $"{a.Name}x{a.Value:0}" : a.Name)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public MonsterState? FindAliveMonster(string? nameContains = null, string? cell = null)
    {
        lock (_sync)
        {
            return Monsters.Values.FirstOrDefault(m =>
                m.IsAlive &&
                (string.IsNullOrWhiteSpace(cell) || string.Equals(m.Cell, cell, StringComparison.OrdinalIgnoreCase)) &&
                (string.IsNullOrWhiteSpace(nameContains) || m.Name.Contains(nameContains, StringComparison.OrdinalIgnoreCase)));
        }
    }

    public string FormatSummary()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        lock (_sync)
        {
            int aliveMons = Monsters.Values.Count(m => m.IsAlive);
            string auras = string.Join(",", PlayerAuras.Values.Where(a => a.IsActive(now)).Select(a => a.Name));
            return $"Map={AreaName}({RoomId}) Cell={Cell}/{Pad} Pos=({X},{Y}) HP={Hp}/{MaxHp} MP={Mp}/{MaxMp} St={PlayerState} Mons={aliveMons}/{Monsters.Count} Inv={Inventory.Count} Drops={Drops.Count} Auras=[{auras}]";
        }
    }
}
