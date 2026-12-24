// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using MacSkua.PacketPoC.Runner;
using Material.Icons;
using System;
using System.Text;
using System.Threading;

namespace Skua.App.Avalonia.Views;

public partial class RawTcpSlotItem : ObservableObject
{
    public static readonly string[] AvailableRoles = ["TruthTaunter", "ListenTaunter", "DPS", "Support", "Observe"];

    public Guid SlotId { get; } = Guid.NewGuid();
    public StringBuilder LogBuffer { get; } = new();

    public CancellationTokenSource? RunCts { get; set; }
    public RawTcpSessionRunner? ActiveRunner { get; set; }
    public System.Diagnostics.Process? BackendProcess { get; set; }
    public int BackendPort { get; set; }
    public bool BackendConnected { get; set; }
    public bool ScriptRunning { get; set; }
    public double GcMb { get; set; }

    [ObservableProperty] private string _username = string.Empty;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _displayName = string.Empty;
    [ObservableProperty] private string _role = "TruthTaunter";
    [ObservableProperty] private string _truthTurns = "2,4,6,8,10";
    [ObservableProperty] private string _statusText = "Idle";
    [ObservableProperty] private string _mapText = "-";
    [ObservableProperty] private string _hpText = "-";
    [ObservableProperty] private string _packetText = "0/0";
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private IBrush _statusBrush = new SolidColorBrush(Color.Parse("#525866"));

    public string HeaderName => string.IsNullOrWhiteSpace(DisplayName) ? Username : DisplayName;

    public string ShortRole => Role switch
    {
        "TruthTaunter" => "Truth",
        "ListenTaunter" => "Listen",
        "Support" => "Sup",
        "Observe" => "Obs",
        _ => Role
    };

    public MaterialIconKind ActionIconKind => IsRunning ? MaterialIconKind.Stop : MaterialIconKind.Play;

    partial void OnRoleChanged(string value) => OnPropertyChanged(nameof(ShortRole));
    partial void OnDisplayNameChanged(string value) => OnPropertyChanged(nameof(HeaderName));
    partial void OnUsernameChanged(string value) => OnPropertyChanged(nameof(HeaderName));
    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(ActionIconKind));

    public void CycleRole()
    {
        int idx = Array.IndexOf(AvailableRoles, Role);
        Role = AvailableRoles[(idx + 1) % AvailableRoles.Length];
    }

    public void SetState(string stateKind, string statusLabel)
    {
        StatusText = statusLabel;
        StatusBrush = stateKind switch
        {
            "online" => new SolidColorBrush(Color.Parse("#4ADE80")),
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
