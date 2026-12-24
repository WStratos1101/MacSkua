// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Material.Icons;
using Skua.App.Avalonia.Models;
using System;
using System.Text;
using System.Threading;

namespace Skua.App.Avalonia.Views;

public partial class RawTcpSlotItem : ObservableObject
{
    public Guid SlotId { get; } = Guid.NewGuid();
    public StringBuilder LogBuffer { get; } = new();

    public CancellationTokenSource? RunCts { get; set; }
    public System.Diagnostics.Process? BackendProcess { get; set; }
    public int BackendPort { get; set; }
    public bool BackendConnected { get; set; }
    public bool ScriptRunning { get; set; }
    public bool AssistActive { get; set; }
    public double GcMb { get; set; }

    [ObservableProperty] private string _username = string.Empty;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _displayName = string.Empty;
    [ObservableProperty] private SkadiSlotRole _slotRole = SkadiSlotRole.Auto;
    [ObservableProperty] private string _customClass = string.Empty;
    [ObservableProperty] private string _activeClassName = string.Empty;
    [ObservableProperty] private string _statusText = "Idle";
    [ObservableProperty] private string _mapText = "-";
    [ObservableProperty] private string _hpText = "-";
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private IBrush _statusBrush = new SolidColorBrush(Color.Parse("#525866"));

    public string HeaderName => string.IsNullOrWhiteSpace(DisplayName) ? Username : DisplayName;

    public string BadgeText
    {
        get
        {
            string cls = !string.IsNullOrWhiteSpace(ActiveClassName)
                ? AbbreviateClass(ActiveClassName)
                : (!string.IsNullOrWhiteSpace(CustomClass) ? AbbreviateClass(CustomClass) : string.Empty);

            string roleTag = SlotRole == SkadiSlotRole.Auto ? string.Empty : SlotRole.ToString();

            if (!string.IsNullOrWhiteSpace(cls) && !string.IsNullOrWhiteSpace(roleTag))
                return $"{cls} · {roleTag}";
            if (!string.IsNullOrWhiteSpace(cls))
                return cls;
            if (!string.IsNullOrWhiteSpace(roleTag))
                return roleTag;
            return string.Empty;
        }
    }

    public bool HasBadge => !string.IsNullOrWhiteSpace(BadgeText);

    public MaterialIconKind ActionIconKind => IsRunning ? MaterialIconKind.Stop : MaterialIconKind.Play;

    partial void OnDisplayNameChanged(string value) => OnPropertyChanged(nameof(HeaderName));
    partial void OnUsernameChanged(string value) => OnPropertyChanged(nameof(HeaderName));
    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(ActionIconKind));
    partial void OnSlotRoleChanged(SkadiSlotRole value)
    {
        OnPropertyChanged(nameof(BadgeText));
        OnPropertyChanged(nameof(HasBadge));
    }
    partial void OnCustomClassChanged(string value)
    {
        OnPropertyChanged(nameof(BadgeText));
        OnPropertyChanged(nameof(HasBadge));
    }
    partial void OnActiveClassNameChanged(string value)
    {
        OnPropertyChanged(nameof(BadgeText));
        OnPropertyChanged(nameof(HasBadge));
    }

    public static string AbbreviateClass(string className)
    {
        string trimmed = className.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return string.Empty;

        return trimmed.ToLowerInvariant() switch
        {
            "lord of order" => "LoO",
            "archpaladin" => "AP",
            "stonecrusher" => "SC",
            "verus doomknight" => "VDK",
            "legion revenant" => "LR",
            "chaos avenger" => "CAV",
            "void highlord" => "VHL",
            "archmage" => "AM",
            "dragon of time" => "DoT",
            "lightcaster" => "LC",
            "frostval barbarian" => "FB",
            "quantum chronomancer" => "QCM",
            "king's echo" => "KE",
            _ => trimmed.Length <= 10 ? trimmed : trimmed[..10]
        };
    }

    public void SetState(string stateKind, string statusLabel)
    {
        StatusText = statusLabel;
        StatusBrush = stateKind switch
        {
            "online" => new SolidColorBrush(Color.Parse("#4ADE80")),
            "assist" => new SolidColorBrush(Color.Parse("#38BDF8")),
            "connecting" => new SolidColorBrush(Color.Parse("#FBBF24")),
            "error" => new SolidColorBrush(Color.Parse("#F87171")),
            _ => new SolidColorBrush(Color.Parse("#525866"))
        };
    }

    public void AppendLog(string line)
    {
        if (LogBuffer.Length > 80_000)
            LogBuffer.Remove(0, 30_000);
        LogBuffer.AppendLine(line);
    }
}
