// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
using System.Globalization;
using Skua.Core.Interfaces;

namespace Skua.Core.Scripts.Gbot;

/// <summary>
/// Evaluates Grimoire / Grimlite conditional statements against <see cref="IScriptInterface"/> and <see cref="GbotVars"/>.
/// Convention: returning <c>true</c> executes the next command (<c>idx + 1</c>); returning <c>false</c> skips it (<c>idx + 2</c>).
/// </summary>
public static class GbotStatements
{
    private static readonly HashSet<string> KnownStatementNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // Inventory / Temp / Bank / Drops
        "CmdInInventory", "CmdNotInInventory",
        "CmdInTemp", "CmdNotInTemp",
        "CmdInBank", "CmdNotInBank",
        "CmdInBankOrInvent", "CmdNotInBankOrInvent",
        "CmdInBankAndInvent", "CmdNotInBankAndInvent",
        "CmdItemPickupable", "CmdItemNotPickupable",
        "CmdIsMaxStack", "CmdIsNotMaxStack",
        "CmdEquipped", "CmdNotEquipped",

        // Quest
        "CmdQuestAvailable", "CmdQuestNotAvailable",
        "CmdQuestCompleted", "CmdQuestNotCompleted",
        "CmdQuestInProgress", "CmdQuestNotInProgress",

        // Map / Cell / Monster / Player
        "CmdMapIs", "CmdMapIsNot",
        "CmdCellIs", "CmdCellIsNot",
        "CmdInCell", "CmdNotInCell",
        "CmdInCombat", "CmdNotInCombat",
        "CmdMonsterInRoom", "CmdMonsterNotInRoom",
        "CmdMonstersGreaterThan", "CmdMonstersLessThan",
        "CmdMonsterHealthGreaterThan", "CmdMonsterHealthLessThan",
        "CmdTargetHealthBetween",
        "CmdPlayerInRoom", "CmdPlayerNotInRoom",
        "CmdPlayersGreaterThan", "CmdPlayersLessThan",
        "CmdPlayersHPLessThan",
        "CmdNameEquals", "CmdNameNotEquals",
        "CmdIsMember", "CmdIsNotMember",

        // Stats
        "CmdHealthGreaterThan", "CmdHealthLessThan",
        "CmdHealthPercentageGreaterThan", "CmdHealthPercentageLessThan",
        "CmdManaGreaterThan", "CmdManaLessThan",
        "CmdManaPercentageGreaterThan", "CmdManaPercentageLessThan",
        "CmdLevelGreaterThan", "CmdLevelLessThan",
        "CmdLevelIs", "CmdLevelIsNot",
        "CmdGoldGreaterThan", "CmdGoldLessThan",

        // Faction / Reputation
        "CmdFactionRankLessThan", "CmdFactionRankGreaterThan",
        "CmdFactionRankEqual", "CmdFactionRankIs",
        "CmdFactionRankNotEqual", "CmdFactionRankIsNot",

        // Auras
        "CmdPlayerAuraEquals", "CmdPlayerAuraIs",
        "CmdPlayerAuraNotEquals", "CmdPlayerAuraIsNot",
        "CmdPlayerAuraGreaterThan", "CmdPlayerAuraLessThan",
        "CmdTargetAuraEquals", "CmdTargetAuraIs",
        "CmdTargetAuraNotEquals", "CmdTargetAuraIsNot",
        "CmdTargetAuraGreaterThan", "CmdTargetAuraLessThan",

        // Variables
        "CmdVarEqualTo", "CmdVarNotEqualTo",
        "CmdVarEqualVar", "CmdVarNotEqualVar",
        "CmdIntEqual", "CmdIntNotEqual", "CmdIntIs", "CmdIntIsNot",
        "CmdIntGreaterThan", "CmdIntIsGreaterThan",
        "CmdIntLessThan", "CmdIntIsLessThan"
    };

    public static bool IsKnownStatement(string shortTypeName) =>
        !string.IsNullOrEmpty(shortTypeName) && KnownStatementNames.Contains(shortTypeName);

    public static bool Evaluate(
        IScriptInterface bot,
        GbotVars vars,
        string statementName,
        string rawValue1,
        string rawValue2,
        out bool supported)
    {
        supported = true;
        string playerName = bot.Player.Username ?? string.Empty;
        string v1 = vars.Resolve(rawValue1, playerName).Trim();
        string v2 = vars.Resolve(rawValue2, playerName).Trim();
        string name1 = GbotVars.NormalizeName(v1);

        switch (statementName)
        {
            // --- Inventory / Temp / Bank ---
            case "CmdInInventory":
                return HasInventoryItem(bot, name1, v2);
            case "CmdNotInInventory":
                return !HasInventoryItem(bot, name1, v2);

            case "CmdInTemp":
                return HasTempItem(bot, name1, v2);
            case "CmdNotInTemp":
                return !HasTempItem(bot, name1, v2);

            case "CmdInBank":
                return HasBankItem(bot, name1, v2);
            case "CmdNotInBank":
                return !HasBankItem(bot, name1, v2);

            case "CmdInBankOrInvent":
            case "CmdInBankAndInvent":
                return HasInventoryItem(bot, name1, v2) || HasBankItem(bot, name1, v2);
            case "CmdNotInBankOrInvent":
            case "CmdNotInBankAndInvent":
                return !HasInventoryItem(bot, name1, v2) && !HasBankItem(bot, name1, v2);

            case "CmdItemPickupable":
                return bot.Drops.Exists(name1);
            case "CmdItemNotPickupable":
                return !bot.Drops.Exists(name1);

            case "CmdIsMaxStack":
                return bot.Inventory.IsMaxStack(name1) || bot.TempInv.IsMaxStack(name1);
            case "CmdIsNotMaxStack":
                return !bot.Inventory.IsMaxStack(name1) && !bot.TempInv.IsMaxStack(name1);

            case "CmdEquipped":
                return bot.Inventory.IsEquipped(name1);
            case "CmdNotEquipped":
                return !bot.Inventory.IsEquipped(name1);

            // --- Quest ---
            case "CmdQuestAvailable":
                return TryParseInt(v1, out int qaId) && bot.Quests.IsAvailable(qaId);
            case "CmdQuestNotAvailable":
                return !TryParseInt(v1, out int qnaId) || !bot.Quests.IsAvailable(qnaId);

            case "CmdQuestCompleted":
                return TryParseInt(v1, out int qcId) && (bot.Quests.CanComplete(qcId) || bot.Quests.CanCompleteFullCheck(qcId));
            case "CmdQuestNotCompleted":
                return !TryParseInt(v1, out int qncId) || (!bot.Quests.CanComplete(qncId) && !bot.Quests.CanCompleteFullCheck(qncId));

            case "CmdQuestInProgress":
                return TryParseInt(v1, out int qpId) && bot.Quests.IsInProgress(qpId);
            case "CmdQuestNotInProgress":
                return !TryParseInt(v1, out int qnpId) || !bot.Quests.IsInProgress(qnpId);

            // --- Map / Cell / Combat / Monsters / Players ---
            case "CmdMapIs":
                return MapEquals(bot.Map.Name, v1);
            case "CmdMapIsNot":
                return !MapEquals(bot.Map.Name, v1);

            case "CmdCellIs":
            case "CmdInCell":
                return string.Equals(bot.Player.Cell, v1, StringComparison.OrdinalIgnoreCase);
            case "CmdCellIsNot":
            case "CmdNotInCell":
                return !string.Equals(bot.Player.Cell, v1, StringComparison.OrdinalIgnoreCase);

            case "CmdInCombat":
                return bot.Player.State == 2;
            case "CmdNotInCombat":
                return bot.Player.State != 2;

            case "CmdMonsterInRoom":
                return bot.Monsters.Exists(name1);
            case "CmdMonsterNotInRoom":
                return !bot.Monsters.Exists(name1);

            case "CmdMonstersGreaterThan":
                return TryParseInt(v1, out int mg) && bot.Monsters.CurrentAvailableMonsters.Count > mg;
            case "CmdMonstersLessThan":
                return TryParseInt(v1, out int ml) && bot.Monsters.CurrentAvailableMonsters.Count < ml;

            case "CmdMonsterHealthGreaterThan":
                return TryParseInt(v2, out int mhg) && GetMonsterHealth(bot, name1) > mhg;
            case "CmdMonsterHealthLessThan":
                return TryParseInt(v2, out int mhl) && GetMonsterHealth(bot, name1) < mhl;

            case "CmdTargetHealthBetween":
                return IsTargetHealthBetween(bot, v1, v2);

            case "CmdPlayerInRoom":
                return bot.Map.PlayerExists(v1);
            case "CmdPlayerNotInRoom":
                return !bot.Map.PlayerExists(v1);

            case "CmdPlayersGreaterThan":
                return TryParseInt(v1, out int pg) && bot.Map.PlayerCount > pg;
            case "CmdPlayersLessThan":
                return TryParseInt(v1, out int pl) && bot.Map.PlayerCount < pl;

            case "CmdPlayersHPLessThan":
                return TryParseInt(v1, out int phl) && AnyCellPlayerHpLessThan(bot, phl);

            case "CmdNameEquals":
                return string.Equals(bot.Player.Username, v1, StringComparison.OrdinalIgnoreCase);
            case "CmdNameNotEquals":
                return !string.Equals(bot.Player.Username, v1, StringComparison.OrdinalIgnoreCase);

            case "CmdIsMember":
                return bot.Player.IsMember;
            case "CmdIsNotMember":
                return !bot.Player.IsMember;

            // --- Stats ---
            case "CmdHealthGreaterThan":
                return TryParseInt(v1, out int hg) && bot.Player.Health > hg;
            case "CmdHealthLessThan":
                return TryParseInt(v1, out int hl) && bot.Player.Health < hl;

            case "CmdHealthPercentageGreaterThan":
                return TryParseInt(v1, out int hpg) && GetPercent(bot.Player.Health, bot.Player.MaxHealth) > hpg;
            case "CmdHealthPercentageLessThan":
                return TryParseInt(v1, out int hpl) && GetPercent(bot.Player.Health, bot.Player.MaxHealth) < hpl;

            case "CmdManaGreaterThan":
                return TryParseInt(v1, out int mng) && bot.Player.Mana > mng;
            case "CmdManaLessThan":
                return TryParseInt(v1, out int mnl) && bot.Player.Mana < mnl;

            case "CmdManaPercentageGreaterThan":
                return TryParseInt(v1, out int mpg) && GetPercent(bot.Player.Mana, bot.Player.MaxMana) > mpg;
            case "CmdManaPercentageLessThan":
                return TryParseInt(v1, out int mpl) && GetPercent(bot.Player.Mana, bot.Player.MaxMana) < mpl;

            case "CmdLevelGreaterThan":
                return TryParseInt(v1, out int lg) && bot.Player.Level > lg;
            case "CmdLevelLessThan":
                return TryParseInt(v1, out int ll) && bot.Player.Level < ll;
            case "CmdLevelIs":
                return TryParseInt(v1, out int le) && bot.Player.Level == le;
            case "CmdLevelIsNot":
                return !TryParseInt(v1, out int lne) || bot.Player.Level != lne;

            case "CmdGoldGreaterThan":
                return TryParseInt(v1, out int gg) && bot.Player.Gold > gg;
            case "CmdGoldLessThan":
                return TryParseInt(v1, out int gl) && bot.Player.Gold < gl;

            // --- Faction / Reputation ---
            case "CmdFactionRankLessThan":
                return TryParseInt(v2, out int frl) && bot.Reputation.GetRank(name1) < frl;
            case "CmdFactionRankGreaterThan":
                return TryParseInt(v2, out int frg) && bot.Reputation.GetRank(name1) > frg;
            case "CmdFactionRankEqual":
            case "CmdFactionRankIs":
                return TryParseInt(v2, out int fre) && bot.Reputation.GetRank(name1) == fre;
            case "CmdFactionRankNotEqual":
            case "CmdFactionRankIsNot":
                return !TryParseInt(v2, out int frne) || bot.Reputation.GetRank(name1) != frne;

            // --- Player & Target Auras ---
            case "CmdPlayerAuraEquals":
            case "CmdPlayerAuraIs":
                return TryParseInt(v2, out int pae) && GetAuraCount(bot.Self, name1) == pae;
            case "CmdPlayerAuraNotEquals":
            case "CmdPlayerAuraIsNot":
                return !TryParseInt(v2, out int pane) || GetAuraCount(bot.Self, name1) != pane;
            case "CmdPlayerAuraGreaterThan":
                return TryParseInt(v2, out int pag) && GetAuraCount(bot.Self, name1) > pag;
            case "CmdPlayerAuraLessThan":
                return TryParseInt(v2, out int pal) && GetAuraCount(bot.Self, name1) < pal;

            case "CmdTargetAuraEquals":
            case "CmdTargetAuraIs":
                return TryParseInt(v2, out int tae) && GetAuraCount(bot.Target, name1) == tae;
            case "CmdTargetAuraNotEquals":
            case "CmdTargetAuraIsNot":
                return !TryParseInt(v2, out int tane) || GetAuraCount(bot.Target, name1) != tane;
            case "CmdTargetAuraGreaterThan":
                return TryParseInt(v2, out int tag) && GetAuraCount(bot.Target, name1) > tag;
            case "CmdTargetAuraLessThan":
                return TryParseInt(v2, out int tal) && GetAuraCount(bot.Target, name1) < tal;

            // --- Variables ---
            case "CmdVarEqualTo":
                return string.Equals(LookupVarString(vars, v1), v2, StringComparison.OrdinalIgnoreCase);
            case "CmdVarNotEqualTo":
                return !string.Equals(LookupVarString(vars, v1), v2, StringComparison.OrdinalIgnoreCase);
            case "CmdVarEqualVar":
                return string.Equals(LookupVarString(vars, v1), LookupVarString(vars, v2), StringComparison.OrdinalIgnoreCase);
            case "CmdVarNotEqualVar":
                return !string.Equals(LookupVarString(vars, v1), LookupVarString(vars, v2), StringComparison.OrdinalIgnoreCase);

            case "CmdIntEqual":
            case "CmdIntIs":
                return LookupVarInt(vars, v1) == ParseInt(v2, 0);
            case "CmdIntNotEqual":
            case "CmdIntIsNot":
                return LookupVarInt(vars, v1) != ParseInt(v2, 0);
            case "CmdIntGreaterThan":
            case "CmdIntIsGreaterThan":
                return LookupVarInt(vars, v1) > ParseInt(v2, 0);
            case "CmdIntLessThan":
            case "CmdIntIsLessThan":
                return LookupVarInt(vars, v1) < ParseInt(v2, 0);

            default:
                supported = false;
                return false;
        }
    }

    private static bool HasInventoryItem(IScriptInterface bot, string name, string qtyExpr)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        int qty = ParseQty(qtyExpr);
        return bot.Inventory.Contains(name, qty);
    }

    private static bool HasTempItem(IScriptInterface bot, string name, string qtyExpr)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        int qty = ParseQty(qtyExpr);
        return bot.TempInv.Contains(name, qty);
    }

    private static bool HasBankItem(IScriptInterface bot, string name, string qtyExpr)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        int qty = ParseQty(qtyExpr);
        return bot.Bank.Contains(name, qty);
    }

    private static int ParseQty(string qtyExpr)
    {
        if (string.IsNullOrWhiteSpace(qtyExpr) || qtyExpr == "*")
            return 1;
        return TryParseInt(qtyExpr, out int q) && q > 0 ? q : 1;
    }

    private static bool MapEquals(string? currentMap, string target)
    {
        if (string.IsNullOrWhiteSpace(currentMap) || string.IsNullOrWhiteSpace(target))
            return false;
        string cleanTarget = target.Split('-')[0].Trim();
        return string.Equals(currentMap.Trim(), cleanTarget, StringComparison.OrdinalIgnoreCase);
    }

    private static int GetPercent(int cur, int max) => max > 0 ? (int)Math.Round(cur * 100.0 / max) : 100;

    private static int GetAuraCount(IScriptAuras auras, string auraName)
    {
        if (string.IsNullOrWhiteSpace(auraName))
            return 0;
        int stacks = auras.GetAuraStacks(auraName);
        int val = (int)Math.Round(auras.GetAuraValue(auraName));
        return Math.Max(stacks, val);
    }

    private static int GetMonsterHealth(IScriptInterface bot, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name == "*")
            return bot.Player.Target?.HP ?? bot.Monsters.CurrentAvailableMonsters.FirstOrDefault()?.HP ?? 0;
        var mon = bot.Monsters.CurrentAvailableMonsters.FirstOrDefault(m =>
            string.Equals(m.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase));
        if (mon is not null)
            return mon.HP;
        return bot.Monsters.TryGetMonster(name, out var mapMon) && mapMon is not null ? mapMon.HP : 0;
    }

    private static bool IsTargetHealthBetween(IScriptInterface bot, string v1, string v2)
    {
        int hp = bot.Player.Target?.HP ?? 0;
        if (hp <= 0) return false;
        if (TryParseInt(v1, out int lo) && TryParseInt(v2, out int hi))
            return hp >= Math.Min(lo, hi) && hp <= Math.Max(lo, hi);
        if (v1.Contains('-'))
        {
            string[] parts = v1.Split('-', 2);
            if (TryParseInt(parts[0], out int a) && TryParseInt(parts[1], out int b))
                return hp >= Math.Min(a, b) && hp <= Math.Max(a, b);
        }
        return false;
    }

    private static bool AnyCellPlayerHpLessThan(IScriptInterface bot, int threshold)
    {
        var players = bot.Map.CellPlayers;
        if (players is null || players.Count == 0)
            return GetPercent(bot.Player.Health, bot.Player.MaxHealth) < threshold;
        foreach (var p in players)
        {
            int pct = GetPercent(p.HP, p.MaxHP);
            if (pct < threshold || (threshold > 100 && p.HP < threshold))
                return true;
        }
        return false;
    }

    private static string LookupVarString(GbotVars vars, string key)
    {
        if (vars.Strings.TryGetValue(key, out string? s))
            return s;
        if (vars.Ints.TryGetValue(key, out int n))
            return n.ToString(CultureInfo.InvariantCulture);
        return key;
    }

    private static int LookupVarInt(GbotVars vars, string key)
    {
        if (vars.Ints.TryGetValue(key, out int n))
            return n;
        if (vars.Strings.TryGetValue(key, out string? s) && TryParseInt(s, out int sn))
            return sn;
        return ParseInt(key, 0);
    }

    private static bool TryParseInt(string s, out int v) =>
        int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v);

    private static int ParseInt(string s, int fallback) =>
        TryParseInt(s, out int v) ? v : fallback;
}
