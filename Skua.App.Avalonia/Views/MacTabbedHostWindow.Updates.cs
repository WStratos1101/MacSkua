using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.DependencyInjection;
using Skua.Core.Interfaces;
using Skua.Core.Models;
using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Views;

public partial class MacTabbedHostWindow
{
#if !IS_WINDOWS
    private const string AutoCheckUpdatesSettingKey = "AutoCheckUpdatesOnLaunch";
    private const string LastAutoUpdateCheckSettingKey = "LastAutoUpdateCheckUtc";
    private const string SnoozeUpdatesUntilUtcSettingKey = "SnoozeUpdatesUntilUtc";
    private const string SkippedMacUpdateTagSettingKey = "SkippedMacUpdateTag";
    private const string SkippedSkadiUpdateTagSettingKey = "SkippedSkadiUpdateTag";
    private static readonly TimeSpan AutoUpdateCheckCooldown = TimeSpan.FromHours(12);

    private static string FormatReleaseNotesPreview(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
            return string.Empty;

        string[] lines = notes.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var sb = new StringBuilder();
        int kept = 0;
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("```", StringComparison.Ordinal))
                continue;
            if (line.StartsWith("### SHA", StringComparison.OrdinalIgnoreCase))
                break;
            sb.AppendLine(line);
            kept++;
            if (kept >= 8 || sb.Length >= 480)
                break;
        }
        string preview = sb.ToString().Trim();
        return string.IsNullOrWhiteSpace(preview) ? string.Empty : $"\n\nWhat's new:\n{preview}";
    }

    private string? _pendingMacUpdateTag;
    private string? _pendingSkadiUpdateTag;

    private NativeMenuItem? FindNativeMenuItemByHeader(string header)
    {
        static NativeMenuItem? Search(NativeMenu? menu, string target)
        {
            if (menu is null) return null;
            foreach (NativeMenuItemBase item in menu.Items)
            {
                if (item is NativeMenuItem mi)
                {
                    if (string.Equals(mi.Header, target, StringComparison.OrdinalIgnoreCase))
                        return mi;
                    NativeMenuItem? nested = Search(mi.Menu, target);
                    if (nested is not null)
                        return nested;
                }
            }
            return null;
        }
        return Search(NativeMenu.GetMenu(this), header);
    }

    private void SyncAutoCheckUpdatesMenuState()
    {
        try
        {
            ISettingsService? settings = Ioc.Default.GetService<ISettingsService>();
            bool enabled = settings?.Get(AutoCheckUpdatesSettingKey, true) ?? true;
            NativeMenuItem? item = FindNativeMenuItemByHeader("Auto-Check Updates on Launch");
            if (item is not null)
                item.IsChecked = enabled;
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[MacTabbedHostWindow] SyncAutoCheckUpdatesMenuState failed: {ex.Message}");
        }
    }

    private void NativeToggleAutoCheckUpdates_Click(object? sender, EventArgs e)
    {
        try
        {
            ISettingsService? settings = Ioc.Default.GetService<ISettingsService>();
            bool current = settings?.Get(AutoCheckUpdatesSettingKey, true) ?? true;
            bool next = !current;
            settings?.Set(AutoCheckUpdatesSettingKey, next);
            NativeMenuItem? item = sender as NativeMenuItem ?? FindNativeMenuItemByHeader("Auto-Check Updates on Launch");
            if (item is not null)
                item.IsChecked = next;
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[MacTabbedHostWindow] NativeToggleAutoCheckUpdates failed: {ex.Message}");
        }
    }

    private void RefreshUpdateBadgeUi()
    {
        if (UpdateBadgeButton is null || UpdateBadgeText is null)
            return;

        bool hasMac = !string.IsNullOrWhiteSpace(_pendingMacUpdateTag);
        bool hasSkadi = !string.IsNullOrWhiteSpace(_pendingSkadiUpdateTag);
        if (!hasMac && !hasSkadi)
        {
            UpdateBadgeButton.IsVisible = false;
            return;
        }

        if (hasMac && hasSkadi)
            UpdateBadgeText.Text = $"Updates: MacSkua {_pendingMacUpdateTag} + SKADI {_pendingSkadiUpdateTag}";
        else if (hasSkadi)
            UpdateBadgeText.Text = $"SKADI {_pendingSkadiUpdateTag} available";
        else
            UpdateBadgeText.Text = $"MacSkua {_pendingMacUpdateTag} available";

        UpdateBadgeButton.IsVisible = true;
    }

    private void UpdateBadgeButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_pendingSkadiUpdateTag))
            NativeCheckSkadiUpdates_Click(sender, EventArgs.Empty);
        else if (!string.IsNullOrWhiteSpace(_pendingMacUpdateTag))
            NativeCheckUpdates_Click(sender, EventArgs.Empty);
    }

    private async Task RunSilentStartupUpdateCheckAsync(CancellationToken ct)
    {
        try
        {
            ISettingsService? settings = Ioc.Default.GetService<ISettingsService>();
            if (settings is not null)
            {
                if (!settings.Get(AutoCheckUpdatesSettingKey, true))
                    return;

                string snoozeRaw = settings.Get(SnoozeUpdatesUntilUtcSettingKey, string.Empty) ?? string.Empty;
                if (DateTimeOffset.TryParse(snoozeRaw, out DateTimeOffset snoozeUntil) &&
                    DateTimeOffset.UtcNow < snoozeUntil)
                {
                    return;
                }

                string lastRaw = settings.Get(LastAutoUpdateCheckSettingKey, string.Empty) ?? string.Empty;
                if (DateTimeOffset.TryParse(lastRaw, out DateTimeOffset lastCheck) &&
                    (DateTimeOffset.UtcNow - lastCheck) < AutoUpdateCheckCooldown)
                {
                    return;
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(6), ct).ConfigureAwait(false);
            if (_closing || ct.IsCancellationRequested)
                return;

            settings?.Set(LastAutoUpdateCheckSettingKey, DateTimeOffset.UtcNow.ToString("O"));

            using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

            string? macTag = null;
            string? skadiTag = null;
            string skippedMac = settings?.Get(SkippedMacUpdateTagSettingKey, string.Empty) ?? string.Empty;
            string skippedSkadi = settings?.Get(SkippedSkadiUpdateTagSettingKey, string.Empty) ?? string.Empty;

            try
            {
                var (macRel, macNewer, _) = await Skua.App.Avalonia.Services.MacAppUpdaterService
                    .CheckForUpdateAsync(timeoutCts.Token).ConfigureAwait(false);
                if (macNewer && macRel is not null &&
                    !string.Equals(macRel.TagName, skippedMac, StringComparison.OrdinalIgnoreCase))
                    macTag = macRel.TagName;
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[MacTabbedHostWindow] Silent MacSkua update check failed: {ex.Message}");
            }

            try
            {
                var (skadiRel, skadiNewer, _) = await Skua.App.Avalonia.Services.SkadiUpdaterService
                    .CheckForUpdateAsync(timeoutCts.Token).ConfigureAwait(false);
                if (skadiNewer && skadiRel is not null &&
                    !string.Equals(skadiRel.TagName, skippedSkadi, StringComparison.OrdinalIgnoreCase))
                    skadiTag = skadiRel.TagName;
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[MacTabbedHostWindow] Silent SKADI update check failed: {ex.Message}");
            }

            if (_closing || ct.IsCancellationRequested)
                return;

            if (!string.IsNullOrWhiteSpace(macTag) || !string.IsNullOrWhiteSpace(skadiTag))
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (_closing)
                        return;
                    _pendingMacUpdateTag = macTag;
                    _pendingSkadiUpdateTag = skadiTag;
                    RefreshUpdateBadgeUi();
                });
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[MacTabbedHostWindow] RunSilentStartupUpdateCheckAsync stopped: {ex.Message}");
        }
    }

    private void MenuCheckUpdates_Click(object? sender, RoutedEventArgs e) => NativeCheckUpdates_Click(sender, EventArgs.Empty);
    private void MenuCheckSkadiUpdates_Click(object? sender, RoutedEventArgs e) => NativeCheckSkadiUpdates_Click(sender, EventArgs.Empty);

    private async void NativeCheckSkadiUpdates_Click(object? sender, EventArgs e)
    {
        IDialogService dialog = Ioc.Default.GetRequiredService<IDialogService>();
        StatusText.Text = "Checking GitHub Releases for SKADI Assistant updates...";
        var (release, isNewer, error) = await Skua.App.Avalonia.Services.SkadiUpdaterService.CheckForUpdateAsync();
        if (!string.IsNullOrEmpty(error) || release is null)
        {
            UpdateStatusBar();
            dialog.ShowMessageBox($"Could not check for SKADI updates:\n{error ?? "Unknown error"}", "SKADI Assistant Update");
            return;
        }

        string currentVer = Skua.App.Avalonia.Services.SkadiUpdaterService.CurrentVersionString;
        if (!isNewer)
        {
            _pendingSkadiUpdateTag = null;
            RefreshUpdateBadgeUi();
            UpdateStatusBar();
            dialog.ShowMessageBox($"SKADI Assistant v{currentVer} is up to date (latest: {release.TagName}).", "SKADI Assistant Update");
            return;
        }

        _pendingSkadiUpdateTag = release.TagName;
        RefreshUpdateBadgeUi();

        double kb = release.DllSizeBytes / 1024.0;
        string notesPreview = FormatReleaseNotesPreview(release.ReleaseNotes);
        DialogResult choice = dialog.ShowMessageBox(
            $"SKADI Assistant {release.TagName} is available (current: {currentVer}).\n\n" +
            $"Module: MacSkua.Skadi.dll ({kb:F0} KB)\n" +
            $"Install path: {Skua.App.Avalonia.Services.SkadiUpdaterService.UserModulesDir}" +
            notesPreview,
            "SKADI Update Available",
            "Update Now", "Later (24h)", "Skip Version");
        if (choice.Text == "Later (24h)")
        {
            Ioc.Default.GetService<ISettingsService>()?.Set(SnoozeUpdatesUntilUtcSettingKey, DateTimeOffset.UtcNow.AddHours(24).ToString("O"));
            _pendingSkadiUpdateTag = null;
            RefreshUpdateBadgeUi();
            UpdateStatusBar();
            return;
        }
        if (choice.Text == "Skip Version")
        {
            Ioc.Default.GetService<ISettingsService>()?.Set(SkippedSkadiUpdateTagSettingKey, release.TagName);
            _pendingSkadiUpdateTag = null;
            RefreshUpdateBadgeUi();
            UpdateStatusBar();
            return;
        }
        if (choice.Text != "Update Now")
        {
            UpdateStatusBar();
            return;
        }

        var (ok, needsRestart, msg) = await Skua.App.Avalonia.Services.SkadiUpdaterService.DownloadAndInstallAsync(
            release,
            status => Dispatcher.UIThread.Post(() => StatusText.Text = status));
        if (ok)
        {
            _pendingSkadiUpdateTag = null;
            RefreshUpdateBadgeUi();
        }
        UpdateStatusBar();
        if (ok && !needsRestart)
            TryApplySkadiToolbarIcon();
        dialog.ShowMessageBox(msg, ok ? "SKADI Update Installed" : "SKADI Update Failed");
    }

    private async void NativeCheckUpdates_Click(object? sender, EventArgs e)
    {
        IDialogService dialog = Ioc.Default.GetRequiredService<IDialogService>();
        StatusText.Text = "Checking GitHub Releases for MacSkua updates...";
        var (release, isNewer, error) = await Skua.App.Avalonia.Services.MacAppUpdaterService.CheckForUpdateAsync();
        if (!string.IsNullOrEmpty(error) || release is null)
        {
            UpdateStatusBar();
            dialog.ShowMessageBox($"Could not check for updates:\n{error ?? "Unknown error"}", "MacSkua Update");
            return;
        }

        if (!isNewer)
        {
            _pendingMacUpdateTag = null;
            RefreshUpdateBadgeUi();
            UpdateStatusBar();
            dialog.ShowMessageBox($"MacSkua v{Skua.App.Avalonia.Services.MacAppUpdaterService.CurrentVersionString} is up to date (latest: {release.TagName}).", "MacSkua Update");
            return;
        }

        _pendingMacUpdateTag = release.TagName;
        RefreshUpdateBadgeUi();

        double mb = release.AssetSize / (1024.0 * 1024.0);
        string notesPreview = FormatReleaseNotesPreview(release.ReleaseNotes);
        DialogResult choice = dialog.ShowMessageBox(
            $"MacSkua {release.TagName} is available (current: v{Skua.App.Avalonia.Services.MacAppUpdaterService.CurrentVersionString}).\n\n" +
            $"Package: {release.AssetName} ({mb:F1} MB)\n" +
            $"Your current version will be backed up automatically for 1-click Rollback." +
            notesPreview,
            "Update Available",
            "Update Now", "Later (24h)", "Skip Version");
        if (choice.Text == "Later (24h)")
        {
            Ioc.Default.GetService<ISettingsService>()?.Set(SnoozeUpdatesUntilUtcSettingKey, DateTimeOffset.UtcNow.AddHours(24).ToString("O"));
            _pendingMacUpdateTag = null;
            RefreshUpdateBadgeUi();
            UpdateStatusBar();
            return;
        }
        if (choice.Text == "Skip Version")
        {
            Ioc.Default.GetService<ISettingsService>()?.Set(SkippedMacUpdateTagSettingKey, release.TagName);
            _pendingMacUpdateTag = null;
            RefreshUpdateBadgeUi();
            UpdateStatusBar();
            return;
        }
        if (choice.Text != "Update Now")
        {
            UpdateStatusBar();
            return;
        }

        var (ok, msg) = await Skua.App.Avalonia.Services.MacAppUpdaterService.DownloadAndStageUpdateAsync(
            release,
            status => Dispatcher.UIThread.Post(() => StatusText.Text = status));
        if (!ok)
        {
            UpdateStatusBar();
            dialog.ShowMessageBox(msg, "Update Failed");
            return;
        }

        Close();
    }

    private void NativeRollback_Click(object? sender, EventArgs e)
    {
        IDialogService dialog = Ioc.Default.GetRequiredService<IDialogService>();
        var backups = Skua.App.Avalonia.Services.MacAppUpdaterService.GetAvailableBackups();
        if (backups.Count == 0)
        {
            dialog.ShowMessageBox(
                $"No previous MacSkua backup found yet.\nBackups are created automatically in:\n{Skua.App.Avalonia.Services.MacAppUpdaterService.BackupsDir}",
                "Rollback");
            return;
        }

        var latest = backups[0];
        bool? confirm = dialog.ShowMessageBox(
            $"Go back to previous version MacSkua v{latest.VersionString}?\n" +
            $"(Backed up on {latest.BackupTimeLocal:yyyy-MM-dd HH:mm})\n\n" +
            "MacSkua will restore that version, run xattr -cr, and restart.",
            "Rollback to Previous Version",
            yesAndNo: true);
        if (confirm != true)
            return;

        var (ok, msg) = Skua.App.Avalonia.Services.MacAppUpdaterService.RollbackToBackup(latest);
        if (!ok)
        {
            dialog.ShowMessageBox(msg, "Rollback Failed");
            return;
        }

        Close();
    }
#endif
}
