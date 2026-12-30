// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
// MIT License — MacSkua Host Plugin Contracts (Host-level, single-instance plugins).

using Avalonia.Controls;
using System;
using System.Collections.Generic;

namespace Skua.App.Avalonia.Bridges.HostPlugins;

/// <summary>
/// Read-only telemetry snapshot for a single squad member (either a Launcher Tab or a SKADI slot).
/// </summary>
public sealed record HostPluginTelemetryMember(
    string Name,
    string Source,
    bool Online,
    string Map,
    string Cell,
    string ClassName,
    string Role,
    int Hp,
    int MaxHp,
    string ScriptName,
    bool ScriptRunning,
    bool Abyssal,
    int DeathCount,
    int DisconnectCount,
    TimeSpan Uptime);

/// <summary>
/// Read-only event entry stored in the host's bounded ring buffer (max 150 entries).
/// </summary>
public sealed record HostPluginTelemetryEvent(
    DateTime TimestampUtc,
    string MemberName,
    string Category,
    string Message);

/// <summary>
/// Point-in-time read-only snapshot served by MacTabbedHostWindow without triggering any Flash IPC poll.
/// </summary>
public sealed record HostPluginSnapshot(
    DateTime CapturedUtc,
    string ActiveTabName,
    string SkadiSummaryHeader,
    IReadOnlyList<HostPluginTelemetryMember> Members,
    IReadOnlyList<HostPluginTelemetryEvent> RecentEvents);

/// <summary>
/// Read-only host context handed to Host Plugins when opened on demand.
/// </summary>
public interface IHostPluginContext
{
    Window HostWindow { get; }
    HostPluginSnapshot GetSnapshot();
    void ClearRecentEvents();
}

/// <summary>
/// Entry point implemented by standalone Host-level plugins loaded once into MacTabbedHostWindow.
/// </summary>
public interface IHostPlugin
{
    string Name { get; }
    string Version { get; }
    string Description { get; }

    void Open(IHostPluginContext context);
    void Close();
}
