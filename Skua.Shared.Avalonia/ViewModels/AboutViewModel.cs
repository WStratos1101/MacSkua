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
        SkadiVersion = ResolveSkadiVersion();
        MacSkuaSubtitle = $"Version {AppVersion} · Universal (arm64 + x86_64)";
        SkadiSubtitle = $"Version {SkadiVersion} · Abyssal System";
        _markDownContent = BuildAboutContent(AppVersion, SkadiVersion);

        NavigateCommand = new RelayCommand<string>(NavigateToUrl);
    }

    private readonly IProcessService? _processService;

    public string AppVersion { get; }

    public string SkadiVersion { get; }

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

        return "2.7.0";
    }

    private static string ResolveSkadiVersion()
    {
        try
        {
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (string.Equals(asm.GetName().Name, "MacSkua.Skadi", StringComparison.OrdinalIgnoreCase))
                {
                    var infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                    if (!string.IsNullOrWhiteSpace(infoVer))
                    {
                        int plus = infoVer.IndexOf('+');
                        return plus > 0 ? infoVer[..plus] : infoVer;
                    }
                    var ver = asm.GetName().Version;
                    if (ver is not null)
                        return $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
                }
            }
        }
        catch { }

        return "2.8.5";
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

    private static string BuildAboutContent(string version, string skadiVersion)
    {
        return $@"MacSkua v{version}
Skua for Universal Mac Users — A native Universal macOS (Apple Silicon arm64 + Intel x86_64) multi-account AQW client and automation toolkit built on the Skua & VibeSkua framework, featuring SKADI Assistant.

What's New in v{version}
• Universal macOS Bundle & First-Run Hardware Setup Wizard: Single .dmg supporting native Apple Silicon (arm64) and Intel (x86_64) with anti-Rosetta auto-reexec, hardware auto-detection, and thermal/performance presets.
• Official Mode (⌘0 / Shift+F11): Distraction-free Artix Game Launcher chrome with native Metal-IOSurface Full Screen, automatic SKADI hide/restore, and self-healing viewport layout.
• SKADI Assistant v{skadiVersion}: Collapsible Left/Right wings (◀/▶), floating Pop-out window (⧉), Raw TCP + Flash unified quest telemetry, and Ultra Boss Assistant presets at 0% GPU.
• Cosmetics, DailyTracker & Options: Cosmetics Apply to Self/Target + Revert, DailyTracker EST/EDT DST-exact reset countdown & Ultra Weekly filter, streamlined Manager, and secret-safe Settings Export/Import.
• Upgraded Metal Player (MacSkuaPlayer): Mugetsu 3.0.0 runtime with --open-url-mode allow, live two-way player tuning, AES-256-GCM (enc2:) account protection, and 1-click Self-Update & Rollback.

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
