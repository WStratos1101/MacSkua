using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Threading;
using Skua.Core.Interfaces;
using Skua.Core.Utils;

namespace Skua.Shared.Avalonia.ViewModels;

public class AboutViewModel : BotControlViewModelBase
{
    private string _markDownContent = "Loading content...";

    public AboutViewModel(IProcessService? processService) : base("About")
    {
        _processService = processService;
        AppVersion = ResolveAppVersion();
        MacSkuaSubtitle = $"Version {AppVersion} · Metal";
        SkadiSubtitle = $"Version {AppVersion} · Abyssal System";
        _markDownContent = BuildAboutContent(AppVersion);

        NavigateCommand = new RelayCommand<string>(NavigateToUrl);
    }

    private readonly IProcessService? _processService;

    public string AppVersion { get; }

    public string MacSkuaSubtitle { get; }

    public string SkadiSubtitle { get; }

    public string MarkdownDoc
    {
        get => _markDownContent; set => SetProperty(ref _markDownContent, value);
    }

    public IRelayCommand NavigateCommand { get; }

    private static string ResolveAppVersion()
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(AboutViewModel).Assembly;
        var infoVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            int plusIndex = infoVersion.IndexOf('+');
            return plusIndex > 0 ? infoVersion[..plusIndex] : infoVersion;
        }

        var ver = assembly.GetName().Version;
        if (ver is not null)
            return $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";

        return "2.2.0";
    }

    private void NavigateToUrl(string? url)
    {
        if (string.IsNullOrEmpty(url))
            return;

        try
        {
            if (url.StartsWith("./"))
            {
                _processService?.OpenLink($"https://github.com/auqw/Skua/blob/master/{url.Substring(2)}");
            }
            else
            {
                _processService?.OpenLink(url);
            }
        }
        catch
        {
            /* ignored */
        }
    }

    private static string BuildAboutContent(string version)
    {
        return $@"MacSkua v{version}
Skua for Universal Mac Users — A native macOS (arm64 + Metal primary; untested Intel x86_64 build available) multi-account AQW client and automation toolkit built on the Skua & VibeSkua framework, featuring Skadi Assistant.

What's New in v{version}
• Skadi Assistant (Abyssal System): Inspired by Skadi & the Seaborn (Arknights) — keep 1 visible game tab while up to 7 companion accounts run seamlessly in the background at 0% GPU.
• Native Metal Player (MacSkuaPlayer): Built on Ruffle + Metal — native macOS graphics with no Wine or Flash plugin required.
• 8 GB RAM Optimization: Proactive memory conservation and graphics cache trimming keep multi-account sessions cool and responsive.
• Unified macOS App: Multi-tab client, Skadi Assistant, and integrated Manager (Accounts, Army Queue, Task Scheduler, Script Repo) in one app.

Unofficial Fork & Note
• This port was built independently under the open-source MIT License without prior permission from the owners or authors of VibeSkua and Skua.
• Engineered and live-tested on 8 GB RAM macOS systems by Wstratos & Nguyen Gia Bao (NGB).

Credits & Copyright
• Skadi Assistant: © 2026 Wstratos & Nguyen Gia Bao (NGB). All rights reserved.
• auqw/skua — Original Skua framework, AS3 bridge, and community script ecosystem.
• ArrowDev123/Skua — Cross-platform Avalonia UI foundation.
• NinjaXz / VibeSkua — Multi-tab workspace, OMNISCOPE, Manager, and Army Scheduler.
• Ruffle & skua-mugetsu — Native Rust/Metal Flash engine powering MacSkuaPlayer.
• Wstratos & Nguyen Gia Bao (NGB) — Native macOS port, Skadi Assistant, and live testing.

License & Disclaimer
Distributed ""as is"" under the upstream MIT License (MacSkuaPlayer follows Ruffle MIT/Apache-2.0 and skua-mugetsu GPL-3.0). Educational and personal use only; use at your own risk.";
    }
}
