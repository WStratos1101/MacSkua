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
        MacSkuaSubtitle = $"v{AppVersion} · Metal · Open-Source (MIT)";
        SkadiSubtitle = $"v{AppVersion} · Partner Module (All Rights Reserved)";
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

        return "2.5.0";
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
        return $@"MacSkua × SKADI Assistant v{version}
Two independent projects distributed together under strict module-level license separation.

────────────────────────────────────────
1. MacSkua (Open-Source Host — MIT)
────────────────────────────────────────
Native macOS port of Skua & VibeSkua (Apple Silicon arm64 + Metal IOSurface primary; Intel x86_64 build available, untested on real hardware).

What's New in MacSkua v{version}
• True Single-Window Metal IOSurface: Replaced the 2-window overlay with a triple-buffer IOSurface pipeline — no toolbar flicker, window drift, or black backdrop flashes.
• Mugetsu 3.0.0-skua.1 Core (Ruffle 0.8.0): Cleaner MacSkuaPlayer patch set, no-sharp-snapshots for crisp aura icons, and Abyssal Zero-Render mode (~0.3–0.4% CPU/tab hidden) with proactive VRAM/heap cleanup.
• Native .gbot Runner: Built-in Grimoire .gbot parser and runner alongside Skua .cs scripts.
• Bundled Cosmetics Plugin: Skua.Plugin.Cosmetics.dll ships inside MacSkua.app with client-side Override Preview and CustomCosmetics support.
• Multi-Tab Stability & Security: Persistent loopback TCP IPC, log credential redaction, Hardened Runtime signing, and automated release audit (12/12 PASS).

Open-Source Scope & Upstream Credits
• auqw/skua — Original Skua framework, AS3 bridge, and community script ecosystem (MIT).
• ArrowDev123/Skua — Cross-platform Avalonia UI foundation (MIT).
• NinjaXz/VibeSkua — Multi-tab workspace, OMNISCOPE, Manager, and Army Scheduler (MIT).
• Ruffle & skua-mugetsu — Flash runtime core inside MacSkuaPlayer (MIT/Apache-2.0 & GPL-3.0).
• Wstratos & Nguyen Gia Bao — macOS port, IOSurface host, .gbot engine, 1-click updater, and testing.
• Bridge Interfaces: Skua.App.Avalonia/Bridges/Skadi/ (MIT).

────────────────────────────────────────
2. SKADI Assistant (Proprietary Partner Module — All Rights Reserved)
────────────────────────────────────────
© 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
Canonical Repository: https://github.com/WStratos1101/SKADI

Module Highlights
• Independent binary loaded dynamically at runtime via the thin MIT host bridge (Modules/SKADI/MacSkua.Skadi.dll).
• Does NOT link into MacSkuaPlayer (GPL-3.0) and contains no open-source MIT/GPL-3.0 grant.
• Launcher Autopilot (Auto combat, aura-aware skill rotation, Anti-Counter, Smart Heal) and dedicated Ultra Boss core (Ultra Speaker strategy).
• Multi-account Raw-TCP companion engine (Bot .cs & Assistant Follow/Leech modes at 0% GPU).

License Boundary
• Governed exclusively by LICENSE-SKADI (All Rights Reserved).
• The MIT License of MacSkua grants zero rights to copy, fork, modify, redistribute, or reverse engineer SKADI Assistant.

────────────────────────────────────────
Unofficial Fork & Disclaimer
• MacSkua was ported independently under the open-source MIT License without prior permission from the upstream authors of VibeSkua and Skua.
• AdventureQuest Worlds (AQW) and all game assets belong to Artix Entertainment, LLC.
• Software is provided ""as is"" without warranty, for personal and educational use only; use at your own risk.";
    }
}
