// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
#if !IS_WINDOWS
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.DependencyInjection;
using Skua.App.Avalonia.ViewModels.Options;
using Skua.App.Avalonia.Views;
using Skua.Core.Interfaces;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Services;

internal static class MacQaSelfTestRunner
{
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    private static extern IntPtr ObjC_RegisterName(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr ObjC_MsgSend(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern bool ObjC_MsgSend_Bool_Ptr(IntPtr receiver, IntPtr selector, IntPtr arg);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern long ObjC_MsgSend_Long(IntPtr receiver, IntPtr selector);

    private sealed record QaCheckResult(string Name, bool Passed, string Details);

    public static async Task RunAsync(IClassicDesktopStyleApplicationLifetime desktop, string[] args)
    {
        string screenshotDir = ParseOption(args, "--qa-screenshots-dir")
            ?? Path.Combine(Path.GetTempPath(), $"macskua_qa_{Environment.ProcessId}");
        bool skipFullscreen = args.Any(a => string.Equals(a, "--qa-skip-fullscreen", StringComparison.OrdinalIgnoreCase));
        Directory.CreateDirectory(screenshotDir);

        List<QaCheckResult> results = new();
        List<string> screenshots = new();

        void Record(string name, bool ok, string details)
        {
            results.Add(new QaCheckResult(name, ok, details));
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}: {details}");
        }

        try
        {
            Console.WriteLine($"=== MacSkua QA Self-Test (arch={RuntimeInformation.ProcessArchitecture}, out={screenshotDir}) ===");

            MacSetupWizardWindow wizard = new(onCompleted: null, reconfigureMode: true);
            wizard.Show();
            wizard.Activate();
            await WaitUiAsync(450);

            var specs = wizard.QaSpecControls;
            bool osFits = specs.Os.Bounds.Width > 0 && specs.Os.DesiredSize.Width <= specs.Os.Bounds.Width + 1.5;
            bool diskFits = specs.Disk.Bounds.Width > 0 && specs.Disk.DesiredSize.Width <= specs.Disk.Bounds.Width + 1.5;
            bool ramFits = specs.Ram.Bounds.Width > 0 && specs.Ram.DesiredSize.Width <= specs.Ram.Bounds.Width + 1.5;
            Record("Wizard.Step1.OsRuntimeNoClip", osFits,
                $"SpecOsText='{specs.Os.Text}' desired={specs.Os.DesiredSize.Width:0.0}px bounds={specs.Os.Bounds.Width:0.0}px");
            Record("Wizard.Step1.DiskNoClip", diskFits,
                $"SpecDiskText='{specs.Disk.Text}' desired={specs.Disk.DesiredSize.Width:0.0}px bounds={specs.Disk.Bounds.Width:0.0}px");
            Record("Wizard.Step1.RamNoClip", ramFits,
                $"SpecRamText='{specs.Ram.Text}' desired={specs.Ram.DesiredSize.Width:0.0}px bounds={specs.Ram.Bounds.Width:0.0}px");

            if (TryCaptureWindow(wizard, Path.Combine(screenshotDir, "01_wizard_step1.png"), out string p1))
                screenshots.Add(p1);

            wizard.QaSetStep(2);
            await WaitUiAsync(300);
            if (TryCaptureWindow(wizard, Path.Combine(screenshotDir, "02_wizard_step2.png"), out string p2))
                screenshots.Add(p2);

            wizard.QaSetStep(3);
            await WaitUiAsync(300);
            if (TryCaptureWindow(wizard, Path.Combine(screenshotDir, "03_wizard_step3.png"), out string p3))
                screenshots.Add(p3);

            wizard.Close();
            await WaitUiAsync(200);

            MacTabbedHostWindow host = new(new[] { "--no-initial-tab", "--qa-self-test" });
            desktop.MainWindow = host;
            host.Show();
            host.Activate();
            await WaitUiAsync(500);

            host.QaToggleSkadi();
            await WaitUiAsync(650);
            bool skadiLoaded = host.IsSkadiDocksVisible;
            Record("Host.SkadiDockOpen", skadiLoaded,
                $"IsSkadiDocksVisible={host.IsSkadiDocksVisible}, LeftVis={host.SkadiLeftDockHost.IsVisible}, RightVis={host.SkadiRightDockHost.IsVisible}");

            if (skadiLoaded)
            {
                CheckNoSkadiOverlap(host, "Host.SkadiDocked.NoOverlap", Record);
                if (TryCaptureWindow(host, Path.Combine(screenshotDir, "04_host_skadi_docked.png"), out string p4))
                    screenshots.Add(p4);

                host.QaToggleLeftWing();
                await WaitUiAsync(500);
                Record("Host.SkadiLeftWingCollapsed", !host.SkadiLeftDockHost.IsVisible && host.SkadiRightDockHost.IsVisible,
                    $"LeftVis={host.SkadiLeftDockHost.IsVisible}, RightVis={host.SkadiRightDockHost.IsVisible}");
                CheckNoSkadiOverlap(host, "Host.SkadiLeftCollapsed.NoOverlap", Record);
                if (TryCaptureWindow(host, Path.Combine(screenshotDir, "05_host_skadi_left_collapsed.png"), out string p5))
                    screenshots.Add(p5);

                host.QaToggleRightWing();
                await WaitUiAsync(500);
                Record("Host.SkadiBothWingsCollapsed", !host.SkadiLeftDockHost.IsVisible && !host.SkadiRightDockHost.IsVisible,
                    $"LeftVis={host.SkadiLeftDockHost.IsVisible}, RightVis={host.SkadiRightDockHost.IsVisible}");
                CheckNoSkadiOverlap(host, "Host.SkadiBothCollapsed.NoOverlap", Record);

                host.QaToggleLeftWing();
                host.QaToggleRightWing();
                await WaitUiAsync(500);
                host.QaTogglePopout();
                await WaitUiAsync(550);
                bool poppedOk = host.IsSkadiPoppedOut
                    && !host.SkadiLeftDockHost.IsVisible
                    && !host.SkadiRightDockHost.IsVisible
                    && host.QaFloatingSkadiWindow?.IsVisible == true;
                Record("Host.SkadiPopout", poppedOk,
                    $"PoppedOut={host.IsSkadiPoppedOut}, FloatVis={host.QaFloatingSkadiWindow?.IsVisible}");

                host.QaTogglePopout();
                await WaitUiAsync(650);
                bool redockedOk = !host.IsSkadiPoppedOut
                    && host.IsSkadiDocksVisible
                    && host.SkadiLeftDockHost.IsVisible
                    && host.SkadiRightDockHost.IsVisible;
                Record("Host.SkadiRedock", redockedOk,
                    $"PoppedOut={host.IsSkadiPoppedOut}, LeftVis={host.SkadiLeftDockHost.IsVisible}, RightVis={host.SkadiRightDockHost.IsVisible}");
                CheckNoSkadiOverlap(host, "Host.SkadiRedocked.NoOverlap", Record);
            }

            WindowState stateBeforeOfficial = host.WindowState;
            host.QaToggleOfficialMode();
            await WaitUiAsync(450);
            bool officialOn = host.IsOfficialModeActive
                && host.WindowState == stateBeforeOfficial
                && string.Equals(host.Title, "Artix Game Launcher", StringComparison.Ordinal)
                && host.OfficialTitleBarBorder.IsVisible
                && Math.Abs(host.Width - 960) <= 2
                && Math.Abs(host.Height - 580) <= 2
                && !host.TabBarBorder.IsVisible
                && !host.ToolbarBorder.IsVisible
                && !host.StatusBarBorder.IsVisible
                && !host.SkadiLeftDockHost.IsVisible
                && !host.SkadiRightDockHost.IsVisible;
            Record("Host.OfficialMode.AeTitlebarAndSize", officialOn,
                $"Active={host.IsOfficialModeActive}, State={host.WindowState}, Size={host.Width:0}x{host.Height:0}, AeBarVis={host.OfficialTitleBarBorder.IsVisible}, Title='{host.Title}'");
            if (TryCaptureWindow(host, Path.Combine(screenshotDir, "06_host_official_mode.png"), out string p6))
                screenshots.Add(p6);

            if (!skipFullscreen)
            {
                host.QaToggleFullScreen();
                await WaitUiAsync(1100);
                Record("Host.FullScreen.PreservesOfficialMode", host.IsOfficialModeActive,
                    $"OfficialActive={host.IsOfficialModeActive}, WindowState={host.WindowState}");

                host.QaToggleFullScreen();
                await WaitUiAsync(1100);
                Record("Host.ExitFullScreen.PreservesOfficialMode", host.IsOfficialModeActive && host.WindowState != WindowState.FullScreen,
                    $"OfficialActive={host.IsOfficialModeActive}, WindowState={host.WindowState}");
            }

            host.QaToggleOfficialMode();
            await WaitUiAsync(550);
            bool officialOff = !host.IsOfficialModeActive
                && host.TabBarBorder.IsVisible
                && host.ToolbarBorder.IsVisible
                && host.StatusBarBorder.IsVisible
                && (!skadiLoaded || (host.SkadiLeftDockHost.IsVisible && host.SkadiRightDockHost.IsVisible));
            Record("Host.OfficialMode.CleanExit", officialOff,
                $"Active={host.IsOfficialModeActive}, TabBar={host.TabBarBorder.IsVisible}, SkadiLeft={host.SkadiLeftDockHost.IsVisible}");
            if (skadiLoaded)
                CheckNoSkadiOverlap(host, "Host.AfterOfficialExit.NoOverlap", Record);

            try
            {
                var appOptsVm = Ioc.Default.GetService<ApplicationOptionsViewModel>();
                if (appOptsVm is not null)
                {
                    var generalSec = appOptsVm.Sections.FirstOrDefault(s => s.ShortTitle == "General");
                    if (generalSec is not null)
                        appOptsVm.SelectedSection = generalSec;
                    Window optsWin = new()
                    {
                        Title = "Application Options — General",
                        Width = 600,
                        Height = 640,
                        Content = new ApplicationOptionsView { DataContext = appOptsVm },
                        WindowStartupLocation = WindowStartupLocation.CenterScreen
                    };
                    optsWin.Show();
                    optsWin.Activate();
                    await WaitUiAsync(450);
                    bool hasExportImport = generalSec?.Items.Any(i => i.Tag == "ExportSettingsJson") == true
                        && generalSec.Items.Any(i => i.Tag == "ImportSettingsJson");
                    Record("Options.General.HasExportImport", hasExportImport,
                        $"GeneralItems={generalSec?.Items.Count ?? 0}");
                    if (TryCaptureWindow(optsWin, Path.Combine(screenshotDir, "07_options_general.png"), out string p7))
                        screenshots.Add(p7);
                    optsWin.Close();
                    await WaitUiAsync(150);
                }
            }
            catch (Exception ex)
            {
                Record("Options.General.Render", false, ex.Message);
            }

            string pluginsDir = Path.Combine(MacBundlePaths.ResolveBundleResourcesDirectory(AppContext.BaseDirectory), "plugins");
            await CapturePluginWindowAsync(
                Path.Combine(pluginsDir, "Skua.Plugin.DailyTracker.dll"),
                "Skua.Plugin.DailyTracker.DailyTrackerWindow",
                Path.Combine(screenshotDir, "08_daily_tracker.png"),
                "Plugin.DailyTracker.Render",
                Record, screenshots);

            await CapturePluginWindowAsync(
                Path.Combine(pluginsDir, "Skua.Plugin.Cosmetics.dll"),
                "Skua.Plugin.Cosmetics.Views.CosmeticsWindow",
                Path.Combine(screenshotDir, "09_cosmetics.png"),
                "Plugin.Cosmetics.Render",
                Record, screenshots);

            host.Close();
            await WaitUiAsync(250);
        }
        catch (Exception ex)
        {
            Record("Runner.UnhandledException", false, ex.ToString());
        }

        int passCount = results.Count(r => r.Passed);
        int failCount = results.Count(r => !r.Passed);
        var report = new
        {
            TimestampUtc = DateTime.UtcNow,
            ProcessArch = RuntimeInformation.ProcessArchitecture.ToString(),
            Passed = passCount,
            Failed = failCount,
            Screenshots = screenshots,
            Checks = results
        };
        string reportPath = Path.Combine(screenshotDir, "qa_self_test_report.json");
        File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"=== QA Self-Test Complete: {passCount}/{results.Count} PASSED, {failCount} FAILED (report: {reportPath}) ===");

        desktop.Shutdown(failCount == 0 ? 0 : 1);
    }

    private static void CheckNoSkadiOverlap(
        MacTabbedHostWindow host,
        string checkName,
        Action<string, bool, string> record)
    {
        Rect? vpRect = GetRectInWindow(host.ViewportContainer, host);
        Rect? surfRect = GetRectInWindow(host.GameSurfaceHost, host);
        Rect? leftRect = host.SkadiLeftDockHost.IsVisible ? GetRectInWindow(host.SkadiLeftDockHost, host) : null;
        Rect? rightRect = host.SkadiRightDockHost.IsVisible ? GetRectInWindow(host.SkadiRightDockHost, host) : null;

        bool ok = vpRect.HasValue && vpRect.Value.Width > 180 && vpRect.Value.Height > 180;
        if (ok && surfRect.HasValue)
        {
            if (leftRect.HasValue && surfRect.Value.Left < leftRect.Value.Right - 1.5)
                ok = false;
            if (rightRect.HasValue && surfRect.Value.Right > rightRect.Value.Left + 1.5)
                ok = false;
        }
        if (ok && vpRect.HasValue)
        {
            if (leftRect.HasValue && vpRect.Value.Left < leftRect.Value.Right - 1.5)
                ok = false;
            if (rightRect.HasValue && vpRect.Value.Right > rightRect.Value.Left + 1.5)
                ok = false;
        }

        string desc = $"vp={Fmt(vpRect)} surf={Fmt(surfRect)} left={Fmt(leftRect)} right={Fmt(rightRect)}";
        record(checkName, ok, desc);
    }

    private static Rect? GetRectInWindow(Control ctrl, Window win)
    {
        Point? origin = ctrl.TranslatePoint(new Point(0, 0), win);
        if (!origin.HasValue)
            return null;
        return new Rect(origin.Value, ctrl.Bounds.Size);
    }

    private static string Fmt(Rect? r) => r.HasValue
        ? $"[{r.Value.X:0},{r.Value.Y:0} {r.Value.Width:0}x{r.Value.Height:0}]"
        : "hidden";

    private static async Task CapturePluginWindowAsync(
        string dllPath,
        string typeName,
        string outputPng,
        string checkName,
        Action<string, bool, string> record,
        List<string> screenshots)
    {
        try
        {
            if (!File.Exists(dllPath))
            {
                record(checkName, false, $"Missing plugin DLL: {dllPath}");
                return;
            }

            Assembly asm = Assembly.LoadFrom(dllPath);
            Type? winType = asm.GetType(typeName);
            if (winType is null || Activator.CreateInstance(winType) is not Window win)
            {
                record(checkName, false, $"Could not instantiate {typeName}");
                return;
            }

            win.Show();
            win.Activate();
            await WaitUiAsync(450);
            bool ok = win.Bounds.Width > 200 && win.Bounds.Height > 200;
            record(checkName, ok, $"Rendered {winType.Name} ({win.Bounds.Width:0}x{win.Bounds.Height:0})");
            if (TryCaptureWindow(win, outputPng, out string saved))
                screenshots.Add(saved);
            win.Close();
            await WaitUiAsync(150);
        }
        catch (Exception ex)
        {
            record(checkName, false, ex.Message);
        }
    }

    private static long GetMacWindowNumber(Window win)
    {
        if (!OperatingSystem.IsMacOS())
            return 0;
        try
        {
            IntPtr handle = win.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero) return 0;

            IntPtr nsWin = handle;
            IntPtr selResponds = ObjC_RegisterName("respondsToSelector:");
            IntPtr selWindowNumber = ObjC_RegisterName("windowNumber");
            if (!ObjC_MsgSend_Bool_Ptr(nsWin, selResponds, selWindowNumber))
            {
                IntPtr selWindow = ObjC_RegisterName("window");
                if (ObjC_MsgSend_Bool_Ptr(nsWin, selResponds, selWindow))
                    nsWin = ObjC_MsgSend(nsWin, selWindow);
            }
            if (nsWin == IntPtr.Zero) return 0;
            return ObjC_MsgSend_Long(nsWin, selWindowNumber);
        }
        catch
        {
            return 0;
        }
    }

    private static bool TryCaptureWindow(Window win, string outputPath, out string savedPath)
    {
        savedPath = outputPath;
        long winNum = GetMacWindowNumber(win);
        if (winNum > 0)
        {
            try
            {
                ProcessStartInfo psi = new("/usr/sbin/screencapture")
                {
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };
                psi.ArgumentList.Add("-x");
                psi.ArgumentList.Add("-o");
                psi.ArgumentList.Add("-l");
                psi.ArgumentList.Add(winNum.ToString());
                psi.ArgumentList.Add(outputPath);

                using Process? p = Process.Start(psi);
                p?.WaitForExit(5000);
                if (p is not null && p.ExitCode == 0 && File.Exists(outputPath) && new FileInfo(outputPath).Length > 0)
                    return true;
            }
            catch { }
        }

        try
        {
            int w = Math.Max(1, (int)Math.Ceiling(win.Bounds.Width));
            int h = Math.Max(1, (int)Math.Ceiling(win.Bounds.Height));
            using RenderTargetBitmap rtb = new(new PixelSize(w, h), new Vector(96, 96));
            rtb.Render(win);
            rtb.Save(outputPath);
            return File.Exists(outputPath) && new FileInfo(outputPath).Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static string? ParseOption(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }

    private static async Task WaitUiAsync(int delayMs)
    {
        await Task.Delay(delayMs);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}
#endif
