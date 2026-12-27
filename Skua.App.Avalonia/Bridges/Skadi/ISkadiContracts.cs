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
/// Handle to the companion window created by the SKADI Assistant module.
/// </summary>
public interface ISkadiWindow
{
    Window Window { get; }
    string ActiveLeaderUsername { get; }
    bool HasConfiguredSlots { get; }

    void RefreshLeaders();
    void ForwardLeaderQuestEvents(string leaderName, IReadOnlyList<(string Action, int QuestId)> events);
    void ForwardLeaderMap(string leaderName, string fullMap, string cell = "", string pad = "", string leaderClass = "");
    string GetDiagnosticSummary();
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
}
