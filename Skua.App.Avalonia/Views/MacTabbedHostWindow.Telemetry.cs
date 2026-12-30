using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Skua.App.Avalonia.Bridges.HostPlugins;
using Skua.App.Avalonia.Bridges.Skadi;
using Skua.Core.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Views;

public partial class MacTabbedHostWindow
{
#if !IS_WINDOWS
    private const int MaxTelemetryEvents = 150;
    private readonly Queue<HostPluginTelemetryEvent> _telemetryEvents = new(MaxTelemetryEvents);
    private IReadOnlyList<IHostPlugin> _hostPlugins = Array.Empty<IHostPlugin>();

    Window IHostPluginContext.HostWindow => this;

    void IHostPluginContext.ClearRecentEvents()
    {
        _telemetryEvents.Clear();
    }

    private void RecordTelemetryEvent(string memberName, string category, string message)
    {
        if (_telemetryEvents.Count >= MaxTelemetryEvents)
            _telemetryEvents.Dequeue();
        _telemetryEvents.Enqueue(new HostPluginTelemetryEvent(
            DateTime.UtcNow,
            string.IsNullOrWhiteSpace(memberName) ? "Account" : memberName,
            category,
            message));
    }

    HostPluginSnapshot IHostPluginContext.GetSnapshot()
    {
        var members = new List<HostPluginTelemetryMember>(_tabs.Count + 7);
        DateTime nowUtc = DateTime.UtcNow;

        foreach (TabSession tab in _tabs)
        {
            if (tab.IsClosing)
                continue;
            members.Add(new HostPluginTelemetryMember(
                Name: tab.DisplayName,
                Source: "TAB",
                Online: tab.LoggedIn && !IsProcessExited(tab.Process),
                Map: string.IsNullOrWhiteSpace(tab.FullMap) ? tab.Map : tab.FullMap,
                Cell: tab.Cell,
                ClassName: tab.ClassName,
                Role: tab == _activeTab ? "Active" : (tab.Abyssal ? "Abyssal" : "Bg"),
                Hp: tab.Hp,
                MaxHp: tab.MaxHp,
                ScriptName: tab.ScriptName,
                ScriptRunning: tab.ScriptRunning,
                Abyssal: tab.Abyssal,
                DeathCount: tab.DeathCount,
                DisconnectCount: tab.DisconnectCount,
                Uptime: nowUtc - tab.CreatedUtc));
        }

        string skadiHeader = string.Empty;
        if (_rawTcpWindow is not null)
        {
            try
            {
                IReadOnlyList<SkadiTelemetryEvent> skadiEvents = _rawTcpWindow.DrainTelemetryEvents();
                foreach (SkadiTelemetryEvent ev in skadiEvents)
                {
                    if (_telemetryEvents.Count >= MaxTelemetryEvents)
                        _telemetryEvents.Dequeue();
                    _telemetryEvents.Enqueue(new HostPluginTelemetryEvent(
                        ev.TimestampUtc,
                        ev.Username,
                        ev.Category,
                        ev.Message));
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[MacTabbedHostWindow] DrainTelemetryEvents failed: {ex.Message}");
            }

            IReadOnlyList<SkadiSlotTelemetry> structured = Array.Empty<SkadiSlotTelemetry>();
            try
            {
                structured = _rawTcpWindow.GetSquadTelemetry();
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[MacTabbedHostWindow] GetSquadTelemetry failed: {ex.Message}");
            }

            if (structured.Count > 0)
            {
                try
                {
                    string diag = _rawTcpWindow.GetDiagnosticSummary();
                    if (!string.IsNullOrWhiteSpace(diag))
                    {
                        int nl = diag.IndexOf('\n');
                        skadiHeader = (nl >= 0 ? diag[..nl] : diag).Trim();
                    }
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"[MacTabbedHostWindow] GetDiagnosticSummary header failed: {ex.Message}");
                }

                foreach (SkadiSlotTelemetry s in structured)
                {
                    string modeOrScript = s.ScriptRunning
                        ? s.ScriptName
                        : (!string.IsNullOrWhiteSpace(s.AssistLabel) ? s.AssistLabel : s.ScriptName);
                    members.Add(new HostPluginTelemetryMember(
                        Name: s.Username,
                        Source: "SKADI",
                        Online: s.Online,
                        Map: s.Map,
                        Cell: s.Cell,
                        ClassName: s.ClassName,
                        Role: s.Role,
                        Hp: s.Hp,
                        MaxHp: s.MaxHp,
                        ScriptName: modeOrScript,
                        ScriptRunning: s.ScriptRunning,
                        Abyssal: false,
                        DeathCount: s.DeathCount,
                        DisconnectCount: s.DisconnectCount,
                        Uptime: s.ConnectedUtc != DateTime.MinValue ? (nowUtc - s.ConnectedUtc) : TimeSpan.Zero));
                }
            }
            else
            {
                try
                {
                    string diag = _rawTcpWindow.GetDiagnosticSummary();
                    if (!string.IsNullOrWhiteSpace(diag))
                    {
                        string[] lines = diag.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                        if (lines.Length > 0)
                            skadiHeader = lines[0].Trim();

                        for (int i = 1; i < lines.Length; i++)
                        {
                            string line = lines[i].Trim();
                            if (!line.StartsWith("- ", StringComparison.Ordinal))
                                continue;
                            string[] parts = line[2..].Split('|', StringSplitOptions.TrimEntries);
                            if (parts.Length < 2)
                                continue;
                            string name = parts[0];
                            bool online = string.Equals(parts[1], "Online", StringComparison.OrdinalIgnoreCase);
                            string map = parts.Length > 2 && parts[2].StartsWith("Map:", StringComparison.OrdinalIgnoreCase) ? parts[2][4..].Trim() : string.Empty;
                            string cls = parts.Length > 3 && parts[3].StartsWith("Class:", StringComparison.OrdinalIgnoreCase) ? parts[3][6..].Trim() : string.Empty;
                            string role = parts.Length > 4 && parts[4].StartsWith("Role:", StringComparison.OrdinalIgnoreCase) ? parts[4][5..].Trim() : string.Empty;
                            members.Add(new HostPluginTelemetryMember(
                                Name: name,
                                Source: "SKADI",
                                Online: online,
                                Map: map == "-" ? string.Empty : map,
                                Cell: string.Empty,
                                ClassName: cls == "-" ? string.Empty : cls,
                                Role: role,
                                Hp: 0,
                                MaxHp: 0,
                                ScriptName: string.Empty,
                                ScriptRunning: false,
                                Abyssal: false,
                                DeathCount: 0,
                                DisconnectCount: 0,
                                Uptime: TimeSpan.Zero));
                        }
                    }
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"[MacTabbedHostWindow] GetDiagnosticSummary fallback failed: {ex.Message}");
                }
            }
        }

        return new HostPluginSnapshot(
            CapturedUtc: nowUtc,
            ActiveTabName: _activeTab?.DisplayName ?? "-",
            SkadiSummaryHeader: skadiHeader,
            Members: members,
            RecentEvents: _telemetryEvents.ToArray());
    }

    private async void CopySafeDiagnosticReport_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            string report = BuildSafeDiagnosticReport();
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is not null)
                await clipboard.SetTextAsync(report);

            StatusText.Text = "Safe diagnostic report copied to clipboard";
            _ = Task.Run(async () =>
            {
                await Task.Delay(3000).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_closing)
                        UpdateStatusBar();
                });
            });
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[MacTabbedHostWindow] CopySafeDiagnosticReport failed: {ex.Message}");
        }
    }

    private async void SaveAllLogs_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            string outDir = Path.Combine(
                ClientFileSources.SkuaDIR,
                "saved_logs",
                $"logs_{DateTime.Now:yyyyMMdd_HHmmss}");
            Directory.CreateDirectory(outDir);

            int savedCount = 0;
            TabSession[] tabs = _tabs.Where(t => !t.IsClosing && t.ControlPort > 0).ToArray();
            foreach (TabSession tab in tabs)
            {
                string? resp = await SendTabCommandAsync(tab, new { cmd = "getScriptLog" }, timeoutMs: 2000);
                if (string.IsNullOrWhiteSpace(resp))
                    continue;
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(resp);
                    string text = doc.RootElement.TryGetProperty("text", out var tEl) ? (tEl.GetString() ?? string.Empty) : string.Empty;
                    string safeName = string.Concat((string.IsNullOrWhiteSpace(tab.DisplayName) ? $"tab_{tab.Id}" : tab.DisplayName)
                        .Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
                    File.WriteAllText(Path.Combine(outDir, $"{safeName}_script.log"), text);
                    savedCount++;
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"[MacTabbedHostWindow] SaveAllLogs tab #{tab.Id} parse/write failed: {ex.Message}");
                }
            }

            try
            {
                string rawLogDir = Path.Combine(ClientFileSources.SkuaDIR, "raw_tcp_logs");
                if (Directory.Exists(rawLogDir))
                {
                    FileInfo? latestSkadi = new DirectoryInfo(rawLogDir)
                        .GetFiles("skadi_session_*.log")
                        .OrderByDescending(f => f.LastWriteTimeUtc)
                        .FirstOrDefault();
                    if (latestSkadi is not null)
                    {
                        string content = Skua.Core.Utils.CredentialRedactor.Redact(File.ReadAllText(latestSkadi.FullName));
                        File.WriteAllText(Path.Combine(outDir, latestSkadi.Name), content);
                        savedCount++;
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[MacTabbedHostWindow] SaveAllLogs SKADI log copy failed: {ex.Message}");
            }

            StatusText.Text = $"Saved {savedCount} log file(s) -> {outDir}";
            try
            {
                Process.Start("open", outDir);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[MacTabbedHostWindow] SaveAllLogs open dir failed: {ex.Message}");
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[MacTabbedHostWindow] SaveAllLogs failed: {ex.Message}");
        }
    }

    public string BuildSafeDiagnosticReport()
    {
        var sb = new StringBuilder();
        string version = typeof(MacTabbedHostWindow).Assembly.GetName().Version?.ToString() ?? "unknown";
        sb.AppendLine("=== MacSkua Safe Diagnostic Report ===");
        sb.AppendLine($"Generated (UTC): {DateTimeOffset.UtcNow:O}");
        sb.AppendLine($"MacSkua Version: {version}");
        sb.AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})");
        sb.AppendLine($"Launcher Tabs: {_tabs.Count}");
        foreach (TabSession tab in _tabs)
        {
            string script = tab.ScriptRunning ? $"Running ({tab.ScriptName})" : "Idle";
            string map = string.IsNullOrWhiteSpace(tab.Map) ? "-" : tab.Map;
            sb.AppendLine($"  - Tab #{tab.Id} ({tab.DisplayName}) | Backend: {tab.Backend} | Abyssal: {tab.Abyssal} | Map: {map} | Script: {script}");
        }

        if (_rawTcpWindow is not null)
        {
            sb.AppendLine(_rawTcpWindow.GetDiagnosticSummary());
        }
        else
        {
            sb.AppendLine("SKADI Slots: window not open");
        }

        sb.AppendLine();
        sb.AppendLine("--- Recent Crash / Diagnostic Logs (last 50 lines) ---");
        try
        {
            string crashDir = Path.Combine(ClientFileSources.SkuaDIR, "crash_logs");
            if (Directory.Exists(crashDir))
            {
                FileInfo? latest = new DirectoryInfo(crashDir)
                    .GetFiles("*.log")
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .FirstOrDefault();
                if (latest is not null)
                {
                    sb.AppendLine($"Source: ~/Library/Application Support/MacSkua/crash_logs/{latest.Name}");
                    string[] lines = File.ReadAllLines(latest.FullName);
                    foreach (string line in lines.TakeLast(50))
                        sb.AppendLine(line);
                }
                else
                {
                    sb.AppendLine("(no crash logs found)");
                }
            }
            else
            {
                sb.AppendLine("(no crash_logs directory)");
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine($"(unable to read crash logs: {ex.Message})");
        }

        string safe = Skua.Core.Utils.CredentialRedactor.Redact(sb.ToString());
        string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userHome))
            safe = safe.Replace(userHome, "~", StringComparison.Ordinal);
        return safe;
    }
#endif
}
