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
        MarkdownDoc = @"# MacSkua v2.0.0

A native macOS Apple Silicon (arm64 + Metal) multi-account AQW client and automation toolkit built on the Skua & VibeSkua framework, combining a tabbed Avalonia desktop workspace, native Metal MacSkuaPlayer, integrated Manager, Army Queue, Task Scheduler, scripting tools, diagnostics, and plugins.

### Key Features
* **Unified macOS App:** Multi-tab client and integrated Manager (Accounts, Army Queue, Task Scheduler, Script Repo) in a single application bundle.
* **Headless & Background Optimization:** Apple Silicon QoS scheduling (P-cores for active tabs, E-cores for background/headless tabs) and automatic background frame-rate throttling.
* **Community Script Compatibility:** Automatic macOS compile-time compatibility layer for community C# scripts.
* **Discord Integration & Scheduling:** Automated alerts, playlist queues, and scheduled multi-account pipelines.

### Acknowledgements & Credits
MacSkua is built upon the open-source foundations of:
* **[auqw/skua](https://github.com/auqw/skua)** — Original Skua framework and AS3 bridge.
* **[ArrowDev123/Skua](https://github.com/ArrowDev123/Skua)** — Cross-platform Avalonia port foundation.
* **VibeSkua** — Multi-client orchestration, Scheduler, Army Queue, and Omniscope extensions.

### License & Credits
macOS Port Contributors: Wstratos & Nguyen Gia Bao (credits only; no separate copyright claimed over upstream projects).
Provided ""as-is"" under the upstream MIT License. Educational & personal use only; use at your own risk.";
        await Task.CompletedTask;
    }
}
