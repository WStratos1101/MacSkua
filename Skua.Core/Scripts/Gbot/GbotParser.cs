// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
using System.Globalization;
using System.Text.Json;

namespace Skua.Core.Scripts.Gbot;

/// <summary>
/// Zero-dependency <see cref="System.Text.Json"/> parser for Grimoire / Grimlite <c>.gbot</c> files.
/// Handles both Newtonsoft <c>{ "$type": "...", "$values": [...] }</c> wrappers and plain JSON arrays,
/// plus trailing commas commonly found in community <c>.gbot</c> files.
/// </summary>
public static class GbotParser
{
    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    /// <summary>
    /// Parses a <c>.gbot</c> JSON document into a <see cref="GbotConfig"/>.
    /// </summary>
    public static GbotConfig Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new FormatException("Empty .gbot file.");

        string trimmed = json.TrimStart('\uFEFF').Trim();
        if (!trimmed.StartsWith('{'))
            throw new FormatException("Invalid .gbot file: root JSON element must be an object.");

        using JsonDocument doc = JsonDocument.Parse(trimmed, ParseOptions);
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("Invalid .gbot file: root JSON element must be an object.");

        var cfg = new GbotConfig
        {
            Author = GetString(root, "Author"),
            Description = GetString(root, "Description"),
            BotDelay = GetInt(root, "BotDelay", 800),
            SkillDelay = GetInt(root, "SkillDelay", 500),
            DropDelay = GetInt(root, "DropDelay", 0),
            EnablePickup = GetBool(root, "EnablePickup", true),
            EnableRejection = GetBool(root, "EnableRejection", false),
            EnablePickupAll = GetBool(root, "EnablePickupAll", false),
            EnablePickupAcTagged = GetBool(root, "EnablePickupAcTagged", false),
            AutoRelogin = GetBool(root, "AutoRelogin", false),
            AutoReloginAny = GetBool(root, "AutoReloginAny", false),
            Server = ParseServerName(root),
            RelogDelay = GetInt(root, "RelogDelay", 5000),
            RelogRetryUponFailure = GetBool(root, "RelogRetryUponFailure", false),
            InfiniteAttackRange = GetBool(root, "InfiniteAttackRange", false),
            ProvokeMonsters = GetBool(root, "ProvokeMonsters", false),
            EnemyMagnet = GetBool(root, "EnemyMagnet", false),
            LagKiller = GetBool(root, "LagKiller", false),
            HidePlayers = GetBool(root, "HidePlayers", false),
            SkipCutscenes = GetBool(root, "SkipCutscenes", false),
            DisableAnimations = GetBool(root, "DisableAnimations", false),
            WalkSpeed = GetInt(root, "WalkSpeed", 8),
            WalkSpeedEnabled = GetBool(root, "WalkSpeedEnabled", false),
            AntiCounter = GetBool(root, "AntiCounter", true),
            RestartUponDeath = GetBool(root, "RestartUponDeath", false),
            RestartOnAfk = GetBool(root, "RestartOnAFK", GetBool(root, "RestartOnAfk", false)),
            ExitCombatBeforeRest = GetBool(root, "ExitCombatBeforeRest", true),
            ExitCombatBeforeQuest = GetBool(root, "ExitCombatBeforeQuest", false),
            SkipDelayIndexIf = GetBool(root, "SkipDelayIndexIf", true)
        };

        foreach (JsonElement item in EnumerateNetList(root, "Drops"))
        {
            string s = item.ValueKind == JsonValueKind.String ? item.GetString() ?? string.Empty : item.ToString();
            if (!string.IsNullOrWhiteSpace(s))
                cfg.Drops.Add(GbotVars.NormalizeName(s));
        }

        foreach (JsonElement item in EnumerateNetList(root, "Items"))
        {
            string s = item.ValueKind == JsonValueKind.String ? item.GetString() ?? string.Empty : item.ToString();
            if (!string.IsNullOrWhiteSpace(s))
                cfg.Items.Add(GbotVars.NormalizeName(s));
        }

        foreach (JsonElement qEl in EnumerateNetList(root, "Quests"))
        {
            if (qEl.ValueKind == JsonValueKind.Number && qEl.TryGetInt32(out int qidNum))
            {
                cfg.Quests.Add(new GbotQuest { Id = qidNum });
            }
            else if (qEl.ValueKind == JsonValueKind.Object)
            {
                int qid = GetInt(qEl, "Id", GetInt(qEl, "QuestID", GetInt(qEl, "ID", 0)));
                if (qid > 0)
                {
                    int? itemId = TryGetNullableInt(qEl, "ItemId", "ItemID");
                    cfg.Quests.Add(new GbotQuest { Id = qid, ItemId = itemId });
                }
            }
        }

        foreach (JsonElement sEl in EnumerateNetList(root, "Skills"))
        {
            if (sEl.ValueKind != JsonValueKind.Object)
                continue;
            cfg.Skills.Add(new GbotSkill
            {
                Index = GetString(sEl, "Index"),
                Text = GetString(sEl, "Text"),
                Type = GetInt(sEl, "Type", 0),
                SafeHealth = GetInt(sEl, "SafeHealth", 60),
                SafeMp = GetBool(sEl, "SafeMp", false),
                Wait = GetBool(sEl, "Wait", false)
            });
        }

        foreach (JsonElement cEl in EnumerateNetList(root, "Commands"))
        {
            if (cEl.ValueKind == JsonValueKind.Object)
                cfg.Commands.Add(ParseCommand(cEl));
        }

        return cfg;
    }

    private static GbotCommand ParseCommand(JsonElement el)
    {
        string rawType = GetString(el, "$type");
        string shortType = ExtractShortTypeName(rawType);
        bool isStatementNamespace = rawType.Contains(".Statements.", StringComparison.OrdinalIgnoreCase);

        var cmd = new GbotCommand { RawType = string.IsNullOrEmpty(shortType) ? rawType : shortType };

        switch (shortType)
        {
            // --- Combat ---
            case "CmdKill":
                cmd.Kind = GbotCommandKind.Kill;
                cmd.Monster = GetString(el, "Monster", "*");
                cmd.KillDelayMs = GetInt(el, "KillDelay", 0);
                break;

            case "CmdKillFor":
                cmd.Kind = GbotCommandKind.KillFor;
                cmd.Monster = GetString(el, "Monster", "*");
                cmd.ItemName = GetString(el, "ItemName");
                cmd.Quantity = GetString(el, "Quantity", "1");
                cmd.IsTempItem = ParseIsTempItem(el);
                cmd.AfterKills = GetString(el, "AfterKills");
                break;

            case "CmdShortHunt":
            case "CmdQuestHunt":
            case "CmdHunt":
                cmd.Kind = GbotCommandKind.Hunt;
                cmd.Monster = GetString(el, "Monster", "*");
                cmd.ItemName = GetString(el, "ItemName");
                cmd.Quantity = GetString(el, "Quantity", "1");
                cmd.IsTempItem = ParseIsTempItem(el);
                cmd.MapName = GetString(el, "Map");
                cmd.Cell = GetString(el, "Cell", "Enter");
                cmd.Pad = GetString(el, "Pad", "Spawn");
                break;

            case "CmdAttack":
                cmd.Kind = GbotCommandKind.Attack;
                cmd.Monster = GetString(el, "Monster", "*");
                break;

            case "CmdUseSkill":
                cmd.Kind = GbotCommandKind.UseSkill;
                cmd.SkillIndex = ParseSkillIndex(el);
                cmd.SafeHealth = GetInt(el, "SafeHp", GetInt(el, "SafeHealth", 100));
                cmd.SafeMana = GetInt(el, "SafeMp", 100);
                cmd.Monster = GetString(el, "Monster", GetString(el, "Target", "*"));
                cmd.UseSkillWait = GetBool(el, "Wait", false);
                cmd.UseSkillForce = GetBool(el, "Force", false);
                break;

            case "CmdUseSkill2":
                cmd.Kind = GbotCommandKind.UseSkillSafe;
                cmd.SkillIndex = ParseSkillIndex(el);
                cmd.SafeHealth = GetInt(el, "SafeHp", GetInt(el, "SafeHealth", 100));
                cmd.SafeMana = GetInt(el, "SafeMp", 100);
                cmd.Monster = GetString(el, "Monster", GetString(el, "Target", "*"));
                cmd.UseSkillWait = GetBool(el, "Wait", false);
                cmd.UseSkillForce = GetBool(el, "Force", false);
                break;

            case "CmdCancelAutoAttack":
                cmd.Kind = GbotCommandKind.CancelAutoAttack;
                break;

            case "CmdCancelTarget":
                cmd.Kind = GbotCommandKind.CancelTarget;
                break;

            case "CmdRest":
                cmd.Kind = GbotCommandKind.Rest;
                cmd.FullRest = GetBool(el, "Full", true);
                cmd.ExitCombat = GetBool(el, "ExitCombat", true);
                break;

            case "CmdSkillSet":
                cmd.Kind = GbotCommandKind.SkillSet;
                cmd.SkillSetName = GetString(el, "Name");
                break;

            // --- Map ---
            case "CmdJoin":
            case "CmdJoin2":
                cmd.Kind = GbotCommandKind.Join;
                cmd.MapName = GetString(el, "Map");
                cmd.Cell = GetString(el, "Cell", "Enter");
                cmd.Pad = GetString(el, "Pad", "Spawn");
                break;

            case "CmdMoveToCell":
                cmd.Kind = GbotCommandKind.MoveToCell;
                cmd.Cell = GetString(el, "Cell", "Enter");
                cmd.Pad = GetString(el, "Pad", "Spawn");
                break;

            case "CmdWalk":
                cmd.Kind = GbotCommandKind.Walk;
                cmd.X = GetInt(el, "X", 0);
                cmd.Y = GetInt(el, "Y", 0);
                cmd.WalkToPoint = !GetString(el, "Type").Equals("Random", StringComparison.OrdinalIgnoreCase);
                break;

            case "CmdSetSpawn":
                cmd.Kind = GbotCommandKind.SetSpawn;
                break;

            case "CmdYulgar":
                cmd.Kind = GbotCommandKind.Yulgar;
                break;

            case "CmdGotoPlayer":
                cmd.Kind = GbotCommandKind.GotoPlayer;
                cmd.PlayerName = GetString(el, "PlayerName");
                break;

            // --- Item / Shop / Bank ---
            case "CmdGetDrop":
                cmd.Kind = GbotCommandKind.GetDrop;
                cmd.ItemName = GetString(el, "ItemName");
                break;

            case "CmdLoad":
            case "CmdLoadShop":
                cmd.Kind = GbotCommandKind.LoadShop;
                cmd.ShopId = GetInt(el, "ShopId", GetInt(el, "ShopID", 0));
                break;

            case "CmdBuy":
            case "CmdBuyFast":
                cmd.Kind = GbotCommandKind.Buy;
                cmd.ShopId = GetInt(el, "ShopId", GetInt(el, "ShopID", 0));
                cmd.ItemName = GetString(el, "ItemName");
                cmd.ItemId = GetInt(el, "ItemId", GetInt(el, "ItemID", 0));
                cmd.ShopItemId = GetInt(el, "ShopItemId", GetInt(el, "ShopItemID", -1));
                cmd.Quantity = GetString(el, "Qty", GetString(el, "Quantity", "1"));
                break;

            case "CmdSell":
                cmd.Kind = GbotCommandKind.Sell;
                cmd.ItemName = GetString(el, "ItemName");
                cmd.SellQuantity = GetString(el, "Qty", GetString(el, "Quantity", "-1"));
                break;

            case "CmdEquip":
            case "CmdEquipSet":
                cmd.Kind = GbotCommandKind.Equip;
                cmd.ItemName = GetString(el, "ItemName");
                cmd.ItemId = GetInt(el, "ItemId", GetInt(el, "ItemID", 0));
                cmd.EquipSafe = GetBool(el, "Safe", false);
                break;

            case "CmdBankTransfer":
                cmd.Kind = GbotCommandKind.BankTransfer;
                cmd.ItemName = GetString(el, "ItemName");
                cmd.BankToInventory = GetBool(el, "TransferFromBank", false);
                break;

            case "CmdBankSwap":
                cmd.Kind = GbotCommandKind.BankSwap;
                cmd.BankSwapBankItem = GetString(el, "BankItemName");
                cmd.BankSwapInvItem = GetString(el, "InventoryItemName");
                break;

            case "CmdMapItem":
                cmd.Kind = GbotCommandKind.MapItem;
                cmd.ItemId = GetInt(el, "ItemId", GetInt(el, "ItemID", 0));
                cmd.Quantity = GetString(el, "Quantity", "1");
                break;

            case "CmdWhitelist":
                cmd.Kind = GbotCommandKind.Whitelist;
                cmd.ItemName = GetString(el, "ItemName", GetString(el, "Item"));
                string state = GetString(el, "State", "Add");
                cmd.WhitelistAdd = !state.Equals("Remove", StringComparison.OrdinalIgnoreCase)
                    && !state.Equals("Off", StringComparison.OrdinalIgnoreCase);
                break;

            // --- Quest ---
            case "CmdAcceptQuest":
            case "CmdAcceptQuest2":
                cmd.Kind = GbotCommandKind.AcceptQuest;
                ParseQuestTarget(el, cmd);
                break;

            case "CmdCompleteQuest":
            case "CmdCompleteQuest2":
                cmd.Kind = GbotCommandKind.CompleteQuest;
                ParseQuestTarget(el, cmd);
                cmd.CompleteInBlank = GetBool(el, "InBlank", false);
                cmd.CompleteTry = Math.Max(1, GetInt(el, "CompleteTry", 1));
                cmd.ReAcceptQuest = GetBool(el, "ReAccept", false);
                cmd.DelayMs = GetInt(el, "Delay", 0);
                break;

            case "CmdAddQuestList":
                cmd.Kind = GbotCommandKind.AddQuestList;
                ParseQuestTarget(el, cmd);
                break;

            case "CmdRemoveQuestList":
                cmd.Kind = GbotCommandKind.RemoveQuestList;
                ParseQuestTarget(el, cmd);
                break;

            // --- Misc ---
            case "CmdLabel":
                cmd.Kind = GbotCommandKind.Label;
                cmd.Label = GetString(el, "Name");
                break;

            case "CmdGotoLabel":
                cmd.Kind = GbotCommandKind.GotoLabel;
                cmd.Label = GetString(el, "Label");
                break;

            case "CmdIndex":
                cmd.Kind = GbotCommandKind.Index;
                cmd.IndexDelta = GetInt(el, "Index", 1);
                cmd.IndexUp = ParseIndexUp(el);
                break;

            case "CmdDelay":
                cmd.Kind = GbotCommandKind.Delay;
                cmd.DelayMs = GetInt(el, "Delay", 500);
                break;

            case "CmdPacket":
                cmd.Kind = GbotCommandKind.Packet;
                cmd.PacketText = GetString(el, "Packet");
                cmd.IsClientPacket = GetBool(el, "ForClient", GetBool(el, "Client", false));
                cmd.PacketSpamTimes = Math.Max(1, GetInt(el, "SpamTimes", 1));
                cmd.DelayMs = GetInt(el, "Delay", 0);
                break;

            case "CmdClientPacket":
                cmd.Kind = GbotCommandKind.Packet;
                cmd.PacketText = GetString(el, "Packet");
                cmd.IsClientPacket = true;
                cmd.PacketSpamTimes = Math.Max(1, GetInt(el, "SpamTimes", 1));
                cmd.DelayMs = GetInt(el, "Delay", 0);
                break;

            case "CmdSetVar":
            case "CmdUpdateVar":
                cmd.Kind = GbotCommandKind.SetVar;
                // Grimoire/Grimlite CmdSetVar inherits StatementCommand: Value1 = variable name, Value2 = value.
                // Older/custom variants may use VariableName + Value.
                cmd.VarName = GetString(el, "VariableName", GetString(el, "Value1"));
                cmd.VarValue = GetString(el, "Value", GetString(el, "Value2"));
                break;

            case "CmdInt":
                cmd.Kind = GbotCommandKind.IntOp;
                cmd.VarName = GetString(el, "Int");
                // Newtonsoft omits default int value 0; fallback MUST be "0", not "1".
                cmd.VarValue = GetString(el, "Value", "0");
                cmd.IntOperator = ParseIntOperator(el);
                break;

            case "CmdProvoke":
                cmd.Kind = GbotCommandKind.Provoke;
                cmd.ProvokeSet = GetBool(el, "Set", false);
                break;

            case "CmdToggleProvoke":
                cmd.Kind = GbotCommandKind.ToggleProvoke;
                break;

            case "CmdBotDelay":
                cmd.Kind = GbotCommandKind.BotDelay;
                cmd.DelayMs = GetInt(el, "Delay", 0);
                break;

            case "CmdSetFPS":
                cmd.Kind = GbotCommandKind.SetFps;
                cmd.Fps = GetInt(el, "FPS", 30);
                break;

            case "CmdClearTemp":
                cmd.Kind = GbotCommandKind.ClearTemp;
                break;

            case "CmdLog":
                cmd.Kind = GbotCommandKind.Log;
                cmd.LogText = GetString(el, "Text");
                break;

            case "CmdStop":
                cmd.Kind = GbotCommandKind.Stop;
                break;

            case "CmdLoadBot":
                cmd.Kind = GbotCommandKind.LoadBot;
                cmd.BotPath = GetString(el, "BotFileName", GetString(el, "BotFilePath"));
                break;

            case "CmdLogout":
                cmd.Kind = GbotCommandKind.Logout;
                break;

            case "CmdBlank":
            case "CmdBlank2":
            case "CmdBlank3":
                cmd.Kind = GbotCommandKind.Blank;
                cmd.LogText = GetString(el, "Text");
                break;

            default:
                if (isStatementNamespace || GbotStatements.IsKnownStatement(shortType))
                {
                    cmd.Kind = GbotCommandKind.Statement;
                    cmd.StatementName = shortType;
                    cmd.Value1 = GetString(el, "Value1");
                    cmd.Value2 = GetString(el, "Value2");
                }
                else
                {
                    cmd.Kind = GbotCommandKind.Unsupported;
                }
                break;
        }

        return cmd;
    }

    private static void ParseQuestTarget(JsonElement el, GbotCommand cmd)
    {
        if (TryGetPropertyCI(el, "Quest", out JsonElement qObj) && qObj.ValueKind == JsonValueKind.Object)
        {
            cmd.QuestId = GetInt(qObj, "Id", GetInt(qObj, "QuestID", 0));
            cmd.RewardItemId = TryGetNullableInt(qObj, "ItemId", "ItemID");
            return;
        }

        cmd.QuestIdExpr = GetString(el, "QuestID", GetString(el, "QuestId"));
        if (int.TryParse(cmd.QuestIdExpr.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedId))
            cmd.QuestId = parsedId;

        cmd.RewardItemIdExpr = GetString(el, "ItemID", GetString(el, "ItemId"));
        if (int.TryParse(cmd.RewardItemIdExpr.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedReward) && parsedReward > 0)
            cmd.RewardItemId = parsedReward;
    }

    private static bool ParseIsTempItem(JsonElement el)
    {
        if (TryGetPropertyCI(el, "ItemType", out JsonElement it))
        {
            if (it.ValueKind == JsonValueKind.Number && it.TryGetInt32(out int num))
                return num == 1; // Grimoire ItemType: 0 = Items, 1 = TempItems
            if (it.ValueKind == JsonValueKind.String)
            {
                string s = it.GetString() ?? string.Empty;
                return s.Contains("Temp", StringComparison.OrdinalIgnoreCase) || s == "1";
            }
        }
        return GetBool(el, "IsTemp", false);
    }

    private static string ParseSkillIndex(JsonElement el)
    {
        if (TryGetPropertyCI(el, "Skill", out JsonElement sEl))
        {
            if (sEl.ValueKind == JsonValueKind.String)
                return sEl.GetString() ?? "1";
            if (sEl.ValueKind == JsonValueKind.Number)
                return sEl.ToString();
            if (sEl.ValueKind == JsonValueKind.Object)
                return GetString(sEl, "Index", "1");
        }
        return GetString(el, "Index", "1");
    }

    private static bool ParseIndexUp(JsonElement el)
    {
        if (TryGetPropertyCI(el, "Type", out JsonElement tEl))
        {
            if (tEl.ValueKind == JsonValueKind.Number && tEl.TryGetInt32(out int n))
                return n == 0; // Grimoire IndexCommand: 0 = Up, 1 = Down
            if (tEl.ValueKind == JsonValueKind.String)
                return (tEl.GetString() ?? string.Empty).Equals("Up", StringComparison.OrdinalIgnoreCase);
        }
        // Newtonsoft.Json DefaultValueHandling.Ignore omits enum default 0 (IndexCommand.Up).
        return true;
    }

    private static string ParseIntOperator(JsonElement el)
    {
        if (TryGetPropertyCI(el, "type", out JsonElement tEl))
        {
            if (tEl.ValueKind == JsonValueKind.Number && tEl.TryGetInt32(out int n))
            {
                return n switch
                {
                    0 => "Set",
                    1 => "Increase",
                    2 => "Decrease",
                    _ => "Set"
                };
            }
            if (tEl.ValueKind == JsonValueKind.String)
                return tEl.GetString() ?? "Set";
        }
        return "Set";
    }

    private static string ParseServerName(JsonElement root)
    {
        if (!TryGetPropertyCI(root, "Server", out JsonElement sEl))
            return string.Empty;

        if (sEl.ValueKind == JsonValueKind.String)
            return sEl.GetString()?.Trim() ?? string.Empty;

        if (sEl.ValueKind == JsonValueKind.Object)
        {
            string s = GetString(sEl, "sName");
            if (!string.IsNullOrWhiteSpace(s))
                return s.Trim();
            return GetString(sEl, "Name").Trim();
        }

        return string.Empty;
    }

    private static string ExtractShortTypeName(string rawType)
    {
        if (string.IsNullOrWhiteSpace(rawType))
            return string.Empty;
        int comma = rawType.IndexOf(',');
        string full = comma >= 0 ? rawType[..comma].Trim() : rawType.Trim();
        int dot = full.LastIndexOf('.');
        return dot >= 0 ? full[(dot + 1)..] : full;
    }

    private static IEnumerable<JsonElement> EnumerateNetList(JsonElement parent, string propName)
    {
        if (!TryGetPropertyCI(parent, propName, out JsonElement el))
            yield break;

        if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in el.EnumerateArray())
                yield return item;
            yield break;
        }

        if (el.ValueKind == JsonValueKind.Object && TryGetPropertyCI(el, "$values", out JsonElement vals) && vals.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in vals.EnumerateArray())
                yield return item;
        }
    }

    private static bool TryGetPropertyCI(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            if (obj.TryGetProperty(name, out value))
                return true;
            foreach (JsonProperty p in obj.EnumerateObject())
            {
                if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = p.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    private static string GetString(JsonElement obj, string name, string fallback = "")
    {
        if (!TryGetPropertyCI(obj, name, out JsonElement el))
            return fallback;
        return el.ValueKind switch
        {
            JsonValueKind.String => el.GetString() ?? fallback,
            JsonValueKind.Number => el.ToString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => fallback
        };
    }

    private static int GetInt(JsonElement obj, string name, int fallback)
    {
        if (!TryGetPropertyCI(obj, name, out JsonElement el))
            return fallback;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int v))
            return v;
        if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sv))
            return sv;
        return fallback;
    }

    private static int? TryGetNullableInt(JsonElement obj, params string[] names)
    {
        foreach (string name in names)
        {
            if (!TryGetPropertyCI(obj, name, out JsonElement el))
                continue;
            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int v) && v > 0)
                return v;
            if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sv) && sv > 0)
                return sv;
        }
        return null;
    }

    private static bool GetBool(JsonElement obj, string name, bool fallback)
    {
        if (!TryGetPropertyCI(obj, name, out JsonElement el))
            return fallback;
        if (el.ValueKind == JsonValueKind.True) return true;
        if (el.ValueKind == JsonValueKind.False) return false;
        if (el.ValueKind == JsonValueKind.String && bool.TryParse(el.GetString()?.Trim(), out bool b))
            return b;
        return fallback;
    }
}
