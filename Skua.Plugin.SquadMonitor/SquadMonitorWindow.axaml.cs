// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
// MIT License — On-demand Squad Monitor window (0% CPU when closed).

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Skua.App.Avalonia.Bridges.HostPlugins;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Skua.Plugin.SquadMonitor;

public partial class SquadMonitorWindow : Window
{
    private readonly IHostPluginContext? _context;
    private DispatcherTimer? _refreshTimer;
    private HostPluginSnapshot? _lastSnapshot;
    private string _selectedCategory = "All";
    private bool _isClosed;

    private static readonly IBrush BrushOnline = new SolidColorBrush(Color.Parse("#4ADE80"));
    private static readonly IBrush BrushOffline = new SolidColorBrush(Color.Parse("#64748B"));
    private static readonly IBrush BrushTabBadge = new SolidColorBrush(Color.Parse("#1E3A5F"));
    private static readonly IBrush BrushSkadiBadge = new SolidColorBrush(Color.Parse("#3B2259"));
    private static readonly IBrush BrushAbyssalBadge = new SolidColorBrush(Color.Parse("#1F3A3D"));
    private static readonly IBrush BrushRowBg = new SolidColorBrush(Color.Parse("#1C202B"));
    private static readonly IBrush BrushMuted = new SolidColorBrush(Color.Parse("#8E96A8"));
    private static readonly IBrush BrushText = new SolidColorBrush(Color.Parse("#E6EAF2"));
    private static readonly IBrush BrushDanger = new SolidColorBrush(Color.Parse("#F87171"));
    private static readonly IBrush BrushWarn = new SolidColorBrush(Color.Parse("#FBBF24"));
    private static readonly IBrush BrushAccent = new SolidColorBrush(Color.Parse("#93C5FD"));

    public SquadMonitorWindow()
    {
        InitializeComponent();
    }

    public SquadMonitorWindow(IHostPluginContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        InitializeComponent();

        Opened += OnWindowOpened;
        Closed += OnWindowClosed;
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        RefreshSnapshot();
        _refreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(2500)
        };
        _refreshTimer.Tick += (_, _) => RefreshSnapshot();
        _refreshTimer.Start();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        if (_refreshTimer is not null)
        {
            _refreshTimer.Stop();
            _refreshTimer = null;
        }
        _lastSnapshot = null;
        MembersPanel.Children.Clear();
        EventsPanel.Children.Clear();
    }

    private void RefreshButton_Click(object? sender, RoutedEventArgs e) => RefreshSnapshot();

    private void ClearEventsButton_Click(object? sender, RoutedEventArgs e)
    {
        _context?.ClearRecentEvents();
        RefreshSnapshot();
    }

    private async void CopySummaryButton_Click(object? sender, RoutedEventArgs e)
    {
        HostPluginSnapshot? snap = _lastSnapshot;
        if (snap is null || Clipboard is null)
            return;

        var sb = new StringBuilder();
        sb.AppendLine($"Squad Monitor Snapshot ({snap.CapturedUtc.ToLocalTime():HH:mm:ss})");
        if (!string.IsNullOrWhiteSpace(snap.SkadiSummaryHeader))
            sb.AppendLine(snap.SkadiSummaryHeader);
        foreach (HostPluginTelemetryMember m in snap.Members)
        {
            string hp = m.MaxHp > 0 ? $"{m.Hp}/{m.MaxHp}" : "-";
            string script = m.ScriptRunning ? m.ScriptName : (m.Abyssal ? "Abyssal" : "Idle");
            sb.AppendLine($"- [{m.Source}] {m.Name} | {(m.Online ? "Online" : "Offline")} | {m.Map} ({m.Cell}) | {m.ClassName} | HP {hp} | {script} | D:{m.DeathCount} DC:{m.DisconnectCount}");
        }

        try
        {
            await Clipboard.SetTextAsync(sb.ToString());
            if (!_isClosed)
                FooterStatusText.Text = $"Copied squad summary at {DateTime.Now:HH:mm:ss}";
        }
        catch
        {
        }
    }

    private void EventFilterBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (EventFilterBox?.SelectedItem is ComboBoxItem item && item.Content is string cat)
        {
            _selectedCategory = cat;
            if (_lastSnapshot is not null)
                RenderEvents(_lastSnapshot.RecentEvents);
        }
    }

    private void RefreshSnapshot()
    {
        if (_context is null)
            return;
        HostPluginSnapshot snap;
        try
        {
            snap = _context.GetSnapshot();
        }
        catch (Exception ex)
        {
            FooterStatusText.Text = $"Snapshot error: {ex.Message}";
            return;
        }

        _lastSnapshot = snap;

        int total = snap.Members.Count;
        int online = snap.Members.Count(m => m.Online);
        int tabCount = snap.Members.Count(m => string.Equals(m.Source, "TAB", StringComparison.OrdinalIgnoreCase));
        int skadiCount = snap.Members.Count(m => string.Equals(m.Source, "SKADI", StringComparison.OrdinalIgnoreCase));
        int scriptsActive = snap.Members.Count(m => m.ScriptRunning);
        int deaths = snap.Members.Sum(m => m.DeathCount);
        int disconnects = snap.Members.Sum(m => m.DisconnectCount);

        KpiOnlineText.Text = $"{online} / {total}";
        KpiSourcesText.Text = $"{tabCount} / {skadiCount}";
        KpiScriptsText.Text = scriptsActive.ToString();
        KpiDeathsText.Text = deaths.ToString();
        KpiDisconnectsText.Text = disconnects.ToString();

        SubtitleText.Text = string.IsNullOrWhiteSpace(snap.SkadiSummaryHeader)
            ? $"Active tab: {snap.ActiveTabName} · Host cache only · 0 Flash IPC polls"
            : $"Active tab: {snap.ActiveTabName} · {snap.SkadiSummaryHeader}";

        RenderMembers(snap.Members);
        RenderEvents(snap.RecentEvents);

        FooterStatusText.Text = $"Updated {snap.CapturedUtc.ToLocalTime():HH:mm:ss} · {snap.RecentEvents.Count}/150 buffered events";
    }

    private void RenderMembers(IReadOnlyList<HostPluginTelemetryMember> members)
    {
        MembersPanel.Children.Clear();
        if (members.Count == 0)
        {
            MembersPanel.Children.Add(new TextBlock
            {
                Text = "No active accounts yet. Open a tab or add SKADI slots.",
                FontSize = 12,
                Foreground = BrushMuted,
                Margin = new Thickness(4, 8)
            });
            return;
        }

        foreach (HostPluginTelemetryMember m in members)
        {
            var grid = new Grid
            {
                ColumnDefinitions = ColumnDefinitions.Parse("150,70,150,120,100,*,75"),
                VerticalAlignment = VerticalAlignment.Center
            };

            // Col 0: Dot + Name
            var namePanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center
            };
            namePanel.Children.Add(new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = m.Online ? BrushOnline : BrushOffline,
                VerticalAlignment = VerticalAlignment.Center
            });
            namePanel.Children.Add(new TextBlock
            {
                Text = m.Name,
                FontSize = 12,
                FontWeight = FontWeight.Medium,
                Foreground = BrushText,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(namePanel, 0);
            grid.Children.Add(namePanel);

            // Col 1: Source badge
            bool isSkadi = string.Equals(m.Source, "SKADI", StringComparison.OrdinalIgnoreCase);
            var badge = new Border
            {
                Background = isSkadi ? BrushSkadiBadge : BrushTabBadge,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = m.Source,
                    FontSize = 10,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = BrushText
                }
            };
            Grid.SetColumn(badge, 1);
            grid.Children.Add(badge);

            // Col 2: Map / Cell
            string mapText = string.IsNullOrWhiteSpace(m.Map)
                ? "-"
                : (string.IsNullOrWhiteSpace(m.Cell) ? m.Map : $"{m.Map} ({m.Cell})");
            var mapTb = new TextBlock
            {
                Text = mapText,
                FontSize = 12,
                Foreground = BrushText,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(mapTb, 2);
            grid.Children.Add(mapTb);

            // Col 3: Class / Role
            string clsText = string.IsNullOrWhiteSpace(m.ClassName) ? "-" : m.ClassName;
            if (!string.IsNullOrWhiteSpace(m.Role))
                clsText = $"{clsText} [{m.Role}]";
            var clsTb = new TextBlock
            {
                Text = clsText,
                FontSize = 12,
                Foreground = BrushMuted,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(clsTb, 3);
            grid.Children.Add(clsTb);

            // Col 4: HP
            string hpText = m.MaxHp > 0 ? $"{m.Hp}/{m.MaxHp}" : "-";
            var hpTb = new TextBlock
            {
                Text = hpText,
                FontSize = 11,
                Foreground = m.MaxHp > 0 && m.Hp == 0 ? BrushDanger : BrushText,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(hpTb, 4);
            grid.Children.Add(hpTb);

            // Col 5: Script / Abyssal
            var modePanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (m.Abyssal)
            {
                modePanel.Children.Add(new Border
                {
                    Background = BrushAbyssalBadge,
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1),
                    Child = new TextBlock
                    {
                        Text = "Abyssal",
                        FontSize = 10,
                        Foreground = BrushAccent
                    }
                });
            }
            bool isAssistMode = !m.ScriptRunning && !string.IsNullOrWhiteSpace(m.ScriptName) &&
                (m.ScriptName.StartsWith("Assist", StringComparison.OrdinalIgnoreCase) ||
                 m.ScriptName.StartsWith("Ultra", StringComparison.OrdinalIgnoreCase));
            bool isRelogging = !m.ScriptRunning && string.Equals(m.ScriptName, "Relogging", StringComparison.OrdinalIgnoreCase);

            string scriptLabel = m.ScriptRunning
                ? (string.IsNullOrWhiteSpace(m.ScriptName) ? "Running" : m.ScriptName)
                : (isAssistMode || isRelogging
                    ? m.ScriptName
                    : (string.IsNullOrWhiteSpace(m.ScriptName) ? "Idle" : $"Idle ({m.ScriptName})"));
            IBrush scriptBrush = m.ScriptRunning
                ? BrushOnline
                : (isRelogging ? BrushWarn : (isAssistMode ? BrushAccent : BrushMuted));

            modePanel.Children.Add(new TextBlock
            {
                Text = scriptLabel,
                FontSize = 12,
                Foreground = scriptBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(modePanel, 5);
            grid.Children.Add(modePanel);

            // Col 6: Deaths / Disconnects
            var ddcTb = new TextBlock
            {
                Text = $"{m.DeathCount} / {m.DisconnectCount}",
                FontSize = 12,
                Foreground = m.DeathCount > 0 ? BrushDanger : (m.DisconnectCount > 0 ? BrushWarn : BrushMuted),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(ddcTb, 6);
            grid.Children.Add(ddcTb);

            MembersPanel.Children.Add(new Border
            {
                Background = BrushRowBg,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6),
                Child = grid
            });
        }
    }

    private void RenderEvents(IReadOnlyList<HostPluginTelemetryEvent> events)
    {
        EventsPanel.Children.Clear();
        IEnumerable<HostPluginTelemetryEvent> filtered = string.Equals(_selectedCategory, "All", StringComparison.OrdinalIgnoreCase)
            ? events
            : events.Where(ev => string.Equals(ev.Category, _selectedCategory, StringComparison.OrdinalIgnoreCase));

        List<HostPluginTelemetryEvent> list = filtered.Reverse().ToList();
        EventsHeaderText.Text = $"Recent Events ({list.Count} shown · Ring Buffer {events.Count}/150)";

        if (list.Count == 0)
        {
            EventsPanel.Children.Add(new TextBlock
            {
                Text = "No events recorded yet.",
                FontSize = 11,
                Foreground = BrushMuted,
                Margin = new Thickness(4, 6)
            });
            return;
        }

        foreach (HostPluginTelemetryEvent ev in list)
        {
            IBrush catBrush = ev.Category switch
            {
                "Death" => BrushDanger,
                "Disconnect" => BrushWarn,
                "Reconnect" => BrushOnline,
                _ => BrushAccent
            };

            var row = new Grid
            {
                ColumnDefinitions = ColumnDefinitions.Parse("66,78,120,*")
            };

            var t0 = new TextBlock
            {
                Text = ev.TimestampUtc.ToLocalTime().ToString("HH:mm:ss"),
                FontSize = 11,
                Foreground = BrushMuted
            };
            var t1 = new TextBlock
            {
                Text = $"[{ev.Category}]",
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = catBrush
            };
            var t2 = new TextBlock
            {
                Text = ev.MemberName,
                FontSize = 11,
                Foreground = BrushText,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var t3 = new TextBlock
            {
                Text = ev.Message,
                FontSize = 11,
                Foreground = BrushMuted,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            Grid.SetColumn(t0, 0);
            Grid.SetColumn(t1, 1);
            Grid.SetColumn(t2, 2);
            Grid.SetColumn(t3, 3);
            row.Children.Add(t0);
            row.Children.Add(t1);
            row.Children.Add(t2);
            row.Children.Add(t3);

            EventsPanel.Children.Add(row);
        }
    }
}
