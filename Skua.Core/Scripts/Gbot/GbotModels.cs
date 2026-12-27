// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
namespace Skua.Core.Scripts.Gbot;

/// <summary>
/// Supported command categories for Grimoire / Grimlite-compatible <c>.gbot</c> files.
/// </summary>
public enum GbotCommandKind
{
    // Combat
    Kill,
    KillFor,
    Hunt,
    Attack,
    UseSkill,
    UseSkillSafe,
    CancelAutoAttack,
    CancelTarget,
    Rest,
    SkillSet,

    // Map
    Join,
    MoveToCell,
    Walk,
    SetSpawn,
    Yulgar,
    GotoPlayer,

    // Item
    GetDrop,
    LoadShop,
    Buy,
    Sell,
    Equip,
    BankTransfer,
    BankSwap,
    MapItem,
    Whitelist,

    // Quest
    AcceptQuest,
    CompleteQuest,
    AddQuestList,
    RemoveQuestList,

    // Statements (If true -> idx + 1, else -> idx + 2)
    Statement,

    // Misc
    Label,
    GotoLabel,
    Index,
    Delay,
    Packet,
    SetVar,
    IntOp,
    Log,
    Stop,
    LoadBot,
    Logout,
    Provoke,
    ToggleProvoke,
    BotDelay,
    SetFps,
    ClearTemp,
    Blank,
    Unsupported
}

/// <summary>
/// Parsed configuration root of a <c>.gbot</c> JSON file.
/// </summary>
public sealed class GbotConfig
{
    public string Author { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public List<GbotCommand> Commands { get; set; } = new();
    public List<GbotSkill> Skills { get; set; } = new();
    public List<GbotQuest> Quests { get; set; } = new();
    public List<string> Drops { get; set; } = new();
    public List<string> Items { get; set; } = new();

    public int BotDelay { get; set; } = 800;
    public int SkillDelay { get; set; } = 500;
    public int DropDelay { get; set; } = 0;

    public bool EnablePickup { get; set; } = true;
    public bool EnableRejection { get; set; }
    public bool EnablePickupAll { get; set; }
    public bool EnablePickupAcTagged { get; set; }

    public bool AutoRelogin { get; set; }
    public bool AutoReloginAny { get; set; }
    public string Server { get; set; } = string.Empty;
    public int RelogDelay { get; set; } = 5000;
    public bool RelogRetryUponFailure { get; set; }

    public bool InfiniteAttackRange { get; set; }
    public bool ProvokeMonsters { get; set; }
    public bool EnemyMagnet { get; set; }
    public bool LagKiller { get; set; }
    public bool HidePlayers { get; set; }
    public bool SkipCutscenes { get; set; }
    public bool DisableAnimations { get; set; }
    public int WalkSpeed { get; set; } = 8;
    public bool WalkSpeedEnabled { get; set; }
    public bool AntiCounter { get; set; } = true;

    public bool RestartUponDeath { get; set; }
    public bool RestartOnAfk { get; set; }
    public bool ExitCombatBeforeRest { get; set; } = true;
    public bool ExitCombatBeforeQuest { get; set; }
    public bool SkipDelayIndexIf { get; set; } = true;
}

/// <summary>
/// Skill entry defined in a <c>.gbot</c> skill list.
/// </summary>
public sealed class GbotSkill
{
    public string Index { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    /// <summary>0 = normal skill, 1 = safe skill, 2 = skill set label header.</summary>
    public int Type { get; set; }
    public int SafeHealth { get; set; } = 60;
    public bool SafeMp { get; set; }
    public bool Wait { get; set; }
}

/// <summary>
/// Quest entry defined in a <c>.gbot</c> auto-quest list.
/// </summary>
public sealed class GbotQuest
{
    public int Id { get; set; }
    public int? ItemId { get; set; }
}

/// <summary>
/// Single executable step in a <c>.gbot</c> command list.
/// </summary>
public sealed class GbotCommand
{
    public GbotCommandKind Kind { get; set; } = GbotCommandKind.Unsupported;
    public string RawType { get; set; } = string.Empty;

    // Combat
    public string Monster { get; set; } = "*";
    public string ItemName { get; set; } = string.Empty;
    public string Quantity { get; set; } = "1";
    public bool IsTempItem { get; set; }
    public string SkillIndex { get; set; } = "1";
    public int SafeHealth { get; set; } = 60;
    public int SafeMana { get; set; } = 60;
    public bool SafeMp { get; set; }
    public bool UseSkillWait { get; set; }
    public bool UseSkillForce { get; set; }
    public bool FullRest { get; set; }
    public bool ExitCombat { get; set; }
    public string SkillSetName { get; set; } = string.Empty;
    public int KillDelayMs { get; set; }
    public string AfterKills { get; set; } = string.Empty;

    // Map
    public string MapName { get; set; } = string.Empty;
    public string Cell { get; set; } = "Enter";
    public string Pad { get; set; } = "Spawn";
    public int X { get; set; }
    public int Y { get; set; }
    public bool WalkToPoint { get; set; } = true;
    public string PlayerName { get; set; } = string.Empty;

    // Item / Shop / Bank
    public int ShopId { get; set; }
    public int ItemId { get; set; }
    public int ShopItemId { get; set; } = -1;
    public string SellQuantity { get; set; } = "-1";
    public bool EquipSafe { get; set; }
    public bool BankToInventory { get; set; }
    public string BankSwapInvItem { get; set; } = string.Empty;
    public string BankSwapBankItem { get; set; } = string.Empty;
    public bool WhitelistAdd { get; set; } = true;

    // Quest
    public int QuestId { get; set; }
    public string QuestIdExpr { get; set; } = string.Empty;
    public int? RewardItemId { get; set; }
    public string RewardItemIdExpr { get; set; } = string.Empty;
    public bool CompleteInBlank { get; set; }
    public int CompleteTry { get; set; } = 1;
    public bool ReAcceptQuest { get; set; }

    // Statements
    public string StatementName { get; set; } = string.Empty;
    public string Value1 { get; set; } = string.Empty;
    public string Value2 { get; set; } = string.Empty;

    // Misc
    public string Label { get; set; } = string.Empty;
    public int IndexDelta { get; set; }
    public bool IndexUp { get; set; } = true;
    public int DelayMs { get; set; }
    public string PacketText { get; set; } = string.Empty;
    public bool IsClientPacket { get; set; }
    public int PacketSpamTimes { get; set; } = 1;
    public string VarName { get; set; } = string.Empty;
    public string VarValue { get; set; } = string.Empty;
    public string IntOperator { get; set; } = "Set";
    public string LogText { get; set; } = string.Empty;
    public string BotPath { get; set; } = string.Empty;
    public bool ProvokeSet { get; set; }
    public int Fps { get; set; } = 30;
}
