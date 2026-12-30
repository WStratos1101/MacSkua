// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
// MIT License — On-demand Squad Monitor Host Plugin for MacSkua x SKADI.

using Avalonia.Controls;
using Skua.App.Avalonia.Bridges.HostPlugins;

namespace Skua.Plugin.SquadMonitor;

public sealed class SquadMonitorPlugin : IHostPlugin
{
    private SquadMonitorWindow? _window;

    public string Name => "Squad Monitor";
    public string Version => "1.0.0";
    public string Description => "On-demand squad telemetry monitor for Launcher tabs and SKADI slots (0% CPU when closed).";

    public void Open(IHostPluginContext context)
    {
        if (_window is not null)
        {
            if (_window.WindowState == WindowState.Minimized)
                _window.WindowState = WindowState.Normal;
            _window.Activate();
            return;
        }

        _window = new SquadMonitorWindow(context);
        _window.Closed += (_, _) => _window = null;
        _window.Show();
        _window.Activate();
    }

    public void Close()
    {
        if (_window is null)
            return;

        SquadMonitorWindow win = _window;
        _window = null;
        try
        {
            win.Close();
        }
        catch
        {
        }
    }
}
