// MacSkua (MIT) <-> SKADI Assistant (Proprietary) minimal bridge contracts.
// This file contains ONLY open-source host interface definitions and zero proprietary SKADI code.

using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Skua.Core.Interfaces;
using Skua.Core.Models.Skills;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Bridges.Skadi;

/// <summary>
/// Minimal contract for a headless Raw TCP Flash backend provided by an external SKADI module.
/// </summary>
public interface ISkadiRawTcpFlash : IFlashUtil
{
    string ActiveUsername { get; }
    string ActiveServerName { get; }
    string? ForcedClassOverride { get; set; }
    event Action<string>? LogEmitted;

    Task<(bool Ok, string Message)> ConnectAsync(
        string username,
        string password,
        string serverName,
        string? logDir = null,
        CancellationToken ct = default);

    Task<(bool Ok, string Message)> ConnectDirectAsync(
        string host,
        int port,
        string username,
        string token,
        CancellationToken ct = default);
}

/// <summary>
/// Minimal contract for the SKADI per-slot assist / ultra controller running in a Raw TCP backend process.
/// </summary>
public interface ISkadiAssistController : IDisposable
{
    bool IsAssistRunning { get; }
    string CurrentOwnerName { get; }
    string UltraPhaseName { get; }
    string UltraRoleName { get; }
    int UltraCounter { get; }
    string UltraBossName => string.Empty;
    int UltraBossHp => 0;
    int UltraBossMaxHp => 0;
    IReadOnlyList<(string Name, int Hp, int MaxHp)> UltraAddStatus => Array.Empty<(string, int, int)>();

    void SetMode(string mode);
    void SyncQuestFromLeader(string action, int questId);
    void UpdateLeaderMap(string leader, string fullMap, string cell, string pad, string leaderClass);
    void UpdateConfigFromJson(string configJson);
    void SetPaused(bool paused);
}

/// <summary>
/// Services exposed by the MIT-licensed MacSkua host window to the SKADI Assistant companion module.
/// </summary>
public interface ISkadiHost
{
    IReadOnlyList<string> GetOpenTabUsernames();
    string? TryGetOpenTabMap(string username);
    string? TryGetOpenTabClass(string username);
    string? TryGetFirstTabServer();
    void SnapSideBySide(Window companion);
}

/// <summary>
/// Read-only per-slot telemetry snapshot optionally exposed by SKADI for host-level monitoring plugins.
/// </summary>
public sealed record SkadiSlotTelemetry(
    string Username,
    bool Online,
    string Map,
    string Cell,
    string ClassName,
    string Role,
    int Hp,
    int MaxHp,
    string ScriptName,
    bool ScriptRunning,
    bool AssistActive,
    string AssistLabel,
    int DeathCount,
    int DisconnectCount,
    DateTime ConnectedUtc);

/// <summary>
/// Read-only telemetry event emitted by a SKADI slot (Death, Disconnect, Reconnect, Quest, Script).
/// </summary>
public sealed record SkadiTelemetryEvent(
    DateTime TimestampUtc,
    string Username,
    string Category,
    string Message);

/// <summary>
/// Handle to the companion window created by the SKADI Assistant module.
/// </summary>
public interface ISkadiWindow
{
    Window Window { get; }
    Control? LeftDockControl { get; }
    Control? RightDockControl { get; }
    string ActiveLeaderUsername { get; }
    bool HasConfiguredSlots { get; }

    void OnDockVisibilityChanged(bool visible);
    void RestoreStandaloneDocks() { }
    void RefreshLeaders();
    void ForwardLeaderQuestEvents(string leaderName, IReadOnlyList<(string Action, int QuestId)> events);
    void ForwardLeaderMap(string leaderName, string fullMap, string cell = "", string pad = "", string leaderClass = "");
    string GetDiagnosticSummary();
    IReadOnlyList<SkadiSlotTelemetry> GetSquadTelemetry() => Array.Empty<SkadiSlotTelemetry>();
    IReadOnlyList<SkadiTelemetryEvent> DrainTelemetryEvents() => Array.Empty<SkadiTelemetryEvent>();
    string SelectedSkillPreset => string.Empty;
    bool IsSkillPinnedForLauncher => false;
    event Action<string, bool>? LauncherSkillPreferenceChanged { add { } remove { } }
    Task StartAllFromHostAsync(bool calledFromLauncherHost = false);
    void StopAllFromHost();
    void LoadBotScriptFromHost(string path);
    void SetSameRoomFromHost(bool enabled, int roomNumber);
    void Close();
}

/// <summary>
/// Read-only autopilot preferences shared by SKADI with the MacSkua launcher autopilot loop.
/// </summary>
public sealed record SkadiAutopilotConfig(
    bool AntiCounter,
    bool SmartHeal,
    int SmartHealThresholdPercent,
    bool EnableDropWhitelist,
    string DropWhitelistCsv,
    bool EnableDropBlacklist,
    string DropBlacklistCsv);

/// <summary>
/// Read-only skill preset returned by the SKADI skill catalog.
/// </summary>
public sealed record SkadiSkillPreset(
    string Skills,
    int Timeout,
    SkillUseMode UseMode);

/// <summary>
/// Single entry point implemented by the independent proprietary MacSkua.Skadi.dll module.
/// </summary>
public interface ISkadiModule
{
    string ModuleVersion { get; }
    string CopyrightNotice { get; }
    Bitmap? GetToolbarIcon();
    ISkadiRawTcpFlash CreateRawTcpFlashUtil();
    ISkadiAssistController CreateAssistController(
        IScriptInterface bot,
        IScriptManager scriptManager,
        ISkadiRawTcpFlash rawFlash,
        Action<string> logCallback);
    ISkadiWindow CreateWindow(ISkadiHost host);
    SkadiAutopilotConfig LoadAutopilotConfig();
    bool TryResolveNamedSkillPreset(string presetName, out SkadiSkillPreset? preset, out ClassUseMode? useMode);
    bool TryGetOptimizedClassSkillPreset(string className, out SkadiSkillPreset? preset);
    bool TryResolveLauncherAutoSkill(
        string currentClass,
        bool skadiOpen,
        string? selectedSkillPreset,
        out SkadiSkillPreset? preset,
        out ClassUseMode? useMode)
    {
        preset = null;
        useMode = null;
        return skadiOpen && TryGetOptimizedClassSkillPreset(currentClass, out preset) && preset is not null;
    }
}
