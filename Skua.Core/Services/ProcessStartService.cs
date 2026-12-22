using Skua.Core.Interfaces;
using Skua.Core.Models;
using System.Diagnostics;

namespace Skua.Core.Services;

public class ProcessStartService : IProcessService
{
    public ProcessStartService(ISettingsService settingsService, IDialogService dialogService)
    {
        _settingsService = settingsService;
        _dialogService = dialogService;
    }

    private readonly string _vscPath = Path.Combine(AppContext.BaseDirectory, "VSCode", "code");
    private readonly string _scriptsPath = ClientFileSources.SkuaScriptsDIR;
    private readonly ISettingsService _settingsService;
    private readonly IDialogService _dialogService;

    public void OpenLink(string link)
    {
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                ProcessStartInfo macPs = new("open") { UseShellExecute = false };
                macPs.ArgumentList.Add(link);
                Process.Start(macPs);
                return;
            }

            ProcessStartInfo ps = new(link)
            {
                UseShellExecute = true,
                Verb = "open"
            };
            Process.Start(ps);
        }
        catch
        {
        }
    }

    public void OpenVSC()
    {
        if (OperatingSystem.IsMacOS())
        {
            OpenMacEditor(_scriptsPath, isDirectory: true);
            return;
        }

        if (_settingsService.Get("UseLocalVSC", false) && File.Exists(_vscPath))
        {
            try
            {
                Process.Start(_vscPath, _scriptsPath);
                return;
            }
            catch { }
        }
        try
        {
            VSCode(string.Empty);
        }
        catch
        {
            _dialogService.ShowMessageBox("VSCode was not found. If you have VSCode, reinstall it and be sure to check it to install in you PATH folder.", "VSCode not found");
        }
    }

    public void OpenVSC(string path)
    {
        if (OperatingSystem.IsMacOS())
        {
            OpenMacEditor(path, isDirectory: false);
            return;
        }

        if (_settingsService.Get("UseLocalVSC", false) && File.Exists(_vscPath))
        {
            try
            {
                Process.Start(_vscPath, new[] { _scriptsPath, path, "--reuse-window" });
                return;
            }
            catch { }
        }
        try
        {
            VSCode(path);
        }
        catch
        {
            try
            {
                Process.Start("notepad", path);
            }
            catch { }
        }
    }

    private void OpenMacEditor(string targetPath, bool isDirectory)
    {
        // 1. Try VS Code CLI if installed
        string[] codeCandidates =
        {
            "/Applications/Visual Studio Code.app/Contents/Resources/app/bin/code",
            "/usr/local/bin/code",
            "/opt/homebrew/bin/code"
        };
        foreach (string codeBin in codeCandidates)
        {
            if (File.Exists(codeBin))
            {
                try
                {
                    ProcessStartInfo psi = new(codeBin) { UseShellExecute = false };
                    if (!isDirectory)
                    {
                        psi.ArgumentList.Add(_scriptsPath);
                        psi.ArgumentList.Add(targetPath);
                        psi.ArgumentList.Add("--reuse-window");
                    }
                    else
                    {
                        psi.ArgumentList.Add(targetPath);
                    }
                    Process.Start(psi);
                    return;
                }
                catch { }
            }
        }

        // 2. Fallback to macOS default text editor / Finder
        try
        {
            ProcessStartInfo openPsi = new("open") { UseShellExecute = false };
            if (!isDirectory)
                openPsi.ArgumentList.Add("-t");
            openPsi.ArgumentList.Add(targetPath);
            Process.Start(openPsi);
        }
        catch
        {
            _dialogService.ShowMessageBox($"Could not open editor for:\n{targetPath}", "Open Editor Failed");
        }
    }

    private void VSCode(string path)
    {
        ProcessStartInfo psi = new("code", $"{_scriptsPath} {path}")
        {
            UseShellExecute = true,
            CreateNoWindow = true
        };

        Process.Start(psi);
    }
}