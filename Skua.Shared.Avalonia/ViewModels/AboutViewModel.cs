using CommunityToolkit.Mvvm.Input;
using Avalonia.Threading;
using Skua.Core.Interfaces;
using Skua.Core.Utils;

namespace Skua.Shared.Avalonia.ViewModels;

public class AboutViewModel : BotControlViewModelBase
{
    private string _markDownContent = "Loading content...";

    public AboutViewModel(IProcessService processService) : base("About")
    {
        _processService = processService;
        _markDownContent = string.Empty;

        Task.Run(async () => await GetAboutContent());

        NavigateCommand = new RelayCommand<string>(NavigateToUrl);
    }

    private readonly IProcessService _processService;

    public string MarkdownDoc
    {
        get => _markDownContent; set => SetProperty(ref _markDownContent, value);
    }

    public IRelayCommand NavigateCommand { get; }

    private void NavigateToUrl(string? url)
    {
        if (string.IsNullOrEmpty(url))
            return;

        try
        {
            if (url.StartsWith("./"))
            {
                _processService.OpenLink($"https://github.com/auqw/Skua/blob/master/{url.Substring(2)}");
            }
            else
            {
                _processService.OpenLink(url);
            }
        }
        catch
        {
            /* ignored */
        }
    }

    private async Task GetAboutContent()
    {
        MarkdownDoc = @"MacSkua v2.0.0
Skua, but for Universal Mac User — A native macOS Apple Silicon (arm64 + Metal) multi-account AQW client and automation toolkit built on the Skua & VibeSkua framework.

APPLE SILICON ONLY (M1 / M2 / M3 / M4 — arm64)
Intel Macs (x86_64) are not supported and there are no plans to support them.

What's Inside
• Native Metal Player (MacSkuaPlayer): 100% Apple Silicon native (Ruffle + Metal) — no Rosetta 2, no Wine, no Flash plugin required.
• Unified macOS App: Multi-tab client and integrated Manager (Accounts, Army Queue, Task Scheduler, Script Repo) in one app.
• 8 GB RAM Friendly: Apple Silicon QoS scheduling (P-cores for active tab, E-cores for background/headless tabs) and default NoFX optimization.
• Community Scripts: Direct sync with auqw/Scripts and automatic macOS compile-time compatibility for CoreBots.cs.

Unofficial Fork & Vibe Coding Note
• This port was built independently under the open-source MIT License without prior permission from the owner or authors of VibeSkua and Skua.
• Proudly Vibe Coded — powered by AI-assisted development, pure momentum, caffeine, and ""if it compiles on Apple Silicon and doesn't melt 8 GB of RAM, ship it.""

Credits & Upstream Projects
• auqw/skua — Original Skua framework, AS3 bridge, and community script ecosystem.
• ArrowDev123/Skua — Cross-platform Avalonia UI foundation.
• NinjaXz / VibeSkua — Multi-tab workspace, OMNISCOPE, Manager, and Army Scheduler.
• Ruffle & skua-mugetsu — Native Rust/Metal Flash engine powering MacSkuaPlayer.
• Wstratos & Nguyen Gia Bao — macOS Apple Silicon port contributors (credits only; no separate copyright claimed).

License & Disclaimer
Distributed ""as-is"" under the upstream MIT License (MacSkuaPlayer follows Ruffle MIT/Apache-2.0 & skua-mugetsu GPL-3.0). Educational and personal use only; use at your own risk.";
        await Task.CompletedTask;
    }
}
