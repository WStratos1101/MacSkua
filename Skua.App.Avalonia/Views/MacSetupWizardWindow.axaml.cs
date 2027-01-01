// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
#if !IS_WINDOWS
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Skua.App.Avalonia.Services;
using System;

namespace Skua.App.Avalonia.Views;

public partial class MacSetupWizardWindow : Window
{
    private readonly Action? _onCompleted;
    private readonly bool _reconfigureMode;
    private MacHardwareSnapshot _hardware;
    private int _step = 1;
    private string _selectedArch = "arm64";
    private MacOperatingProfile _selectedProfile = MacOperatingProfile.AutoRecommended;
    private bool _archValidated;
    private bool _isInitializing = true;

    public bool Completed { get; private set; }

    internal (TextBlock Model, TextBlock Ram, TextBlock Cpu, TextBlock Os, TextBlock Disk) QaSpecControls =>
        (SpecModelText, SpecRamText, SpecCpuText, SpecOsText, SpecDiskText);

    internal void QaSetStep(int step)
    {
        _step = Math.Clamp(step, 1, 3);
        UpdateStepUi();
    }

    public MacSetupWizardWindow() : this(null, reconfigureMode: false)
    {
    }

    public MacSetupWizardWindow(Action? onCompleted, bool reconfigureMode = false)
    {
        _onCompleted = onCompleted;
        _reconfigureMode = reconfigureMode;
        _hardware = MacHardwareProfileService.ProbeHardware();

        InitializeComponent();

        HeaderTitleText.Text = $"MacSkua {MacAppUpdaterService.CurrentVersionString} Setup";
        Title = $"MacSkua {MacAppUpdaterService.CurrentVersionString} — Hardware & Setup Wizard";

        PopulateHardwareView();
        ApplyInitialSelections();

        _isInitializing = false;
        RunArchitectureDoubleCheck();
        UpdateProfilePreview();
        UpdateStepUi();
    }

    private void PopulateHardwareView()
    {
        SpecModelText.Text = $"{_hardware.ModelIdentifier} ({_hardware.LogicalCores} threads)";
        SpecRamText.Text = $"{_hardware.TotalRamGb:0.#} GB";
        SpecCpuText.Text = _hardware.CpuBrand;
        SpecOsText.Text = $"{_hardware.OsVersionText} · {_hardware.FriendlyProcessMode}";
        SpecDiskText.Text = $"{_hardware.InstallDriveFreeGb:0.#} GB free";

        StorageAppPathText.Text = $"{_hardware.InstallPath} ({_hardware.InstallDriveFreeGb:0.#} GB free)";
        StorageDataPathText.Text = $"{_hardware.DataPath} ({_hardware.DataDriveFreeGb:0.#} GB free)";

        if (!_hardware.IsAppleSiliconHardware)
        {
            ProfileIntelCoolLabel.Text = "Intel 15W Cool & Quiet  [Recommended]";
            ProfileAutoLabel.Text = "Auto Recommended (Intel x86_64 Cool Defaults)";
            ProfileAutoDesc.Text = _hardware.IsLegacyIntelOrOclp
                ? "Detected older Intel Mac / 15W Broadwell class: crisp 4x MSAA, 24fps native, low GPU power."
                : "Detected Intel Mac: crisp 4x MSAA, native 24fps to minimize heat and fan noise.";
        }
        else
        {
            ProfileAutoLabel.Text = "Auto Recommended (Apple Silicon)  [Recommended]";
            ProfileAutoDesc.Text = _hardware.TotalRamGb <= 8.5
                ? "Detected Apple Silicon (8 GB RAM): balanced smooth 60fps with 512 MB player trim."
                : "Detected Apple Silicon: balanced smooth 60fps interpolation with 768 MB player trim.";
            ProfileIntelCoolLabel.Text = "Intel 15W Cool & Quiet";
        }
    }

    private void ApplyInitialSelections()
    {
        _selectedArch = _hardware.DetectedArch;
        ArchArm64Radio.IsChecked = _hardware.IsAppleSiliconHardware;
        ArchX64Radio.IsChecked = !_hardware.IsAppleSiliconHardware;

        MacSetupProfileConfig? saved = MacHardwareProfileService.LoadSavedConfig();
        if (saved is not null && Enum.TryParse<MacOperatingProfile>(saved.SelectedProfile, ignoreCase: true, out var savedProfile))
            _selectedProfile = savedProfile;
        else
            _selectedProfile = MacHardwareProfileService.RecommendProfile(_hardware);

        ProfileAutoRadio.IsChecked = _selectedProfile == MacOperatingProfile.AutoRecommended;
        ProfileIntelCoolRadio.IsChecked = _selectedProfile == MacOperatingProfile.IntelCool;
        ProfileRamSaverRadio.IsChecked = _selectedProfile == MacOperatingProfile.RamSaver8GB;
        ProfileMaxVisualRadio.IsChecked = _selectedProfile == MacOperatingProfile.MaxVisual;
    }

    private void RunArchitectureDoubleCheck()
    {
        MacArchitectureValidation result = MacHardwareProfileService.ValidateArchitectureChoice(_hardware, _selectedArch);
        _archValidated = result.IsValid;
        ValidationTitleText.Text = result.Title;
        ValidationMessageText.Text = result.Message;
        AutoFixArchButton.IsVisible = !result.IsValid;

        if (result.IsValid)
        {
            ValidationBanner.Background = Brush.Parse("#0F1F18");
            ValidationBanner.BorderBrush = Brush.Parse("#1E4A36");
            ValidationTitleText.Foreground = Brush.Parse("#34D399");
            ValidationMessageText.Foreground = Brush.Parse("#D1FAE5");
        }
        else
        {
            ValidationBanner.Background = Brush.Parse("#261217");
            ValidationBanner.BorderBrush = Brush.Parse("#7F1D1D");
            ValidationTitleText.Foreground = Brush.Parse("#F87171");
            ValidationMessageText.Foreground = Brush.Parse("#FECACA");
        }

        if (_step == 1)
            NextOrDoneButton.IsEnabled = _archValidated;
    }

    private void UpdateProfilePreview()
    {
        MacProfileTuning tuning = MacHardwareProfileService.ResolveTuning(_hardware, _selectedProfile);
        TuningPreviewText.Text = tuning.Summary;
        SummaryArchText.Text = $"{_hardware.FriendlyHardwareChip}  (Hardware Double-Checked)";
        SummaryProfileText.Text = _selectedProfile.ToString();
        SummaryTuningText.Text = tuning.Summary;
    }

    private void UpdateStepUi()
    {
        Step1Panel.IsVisible = _step == 1;
        Step2Panel.IsVisible = _step == 2;
        Step3Panel.IsVisible = _step == 3;

        BackButton.IsVisible = _step > 1;
        ReprobeButton.IsVisible = _step == 1;
        NextOrDoneButton.Content = _step == 3 ? (_reconfigureMode ? "Save & Close" : "Done & Launch") : "Next";
        NextOrDoneButton.IsEnabled = _step != 1 || _archValidated;

        if (_step == 3)
        {
            Step3StatusBanner.Background = Brush.Parse("#0F1F18");
            Step3StatusBanner.BorderBrush = Brush.Parse("#1E4A36");
            Step3StatusText.Foreground = Brush.Parse("#D1FAE5");
            Step3StatusText.Text = _reconfigureMode
                ? "Click Save & Close to apply updated MacSkuaPlayer settings. Quality and Power changes take effect on newly opened tabs."
                : "Click Done & Launch to save your hardware profile, apply MacSkuaPlayer settings immediately, and open MacSkua.";
        }

        SetBadgeActive(Step1Badge, Step1BadgeText, _step == 1, _step > 1);
        SetBadgeActive(Step2Badge, Step2BadgeText, _step == 2, _step > 2);
        SetBadgeActive(Step3Badge, Step3BadgeText, _step == 3, false);
    }

    private static void SetBadgeActive(Border badge, TextBlock text, bool active, bool done)
    {
        if (active)
        {
            badge.Background = Brush.Parse("#F1F5F9");
            text.Foreground = Brush.Parse("#0D0E11");
        }
        else if (done)
        {
            badge.Background = Brush.Parse("#132A20");
            text.Foreground = Brush.Parse("#34D399");
        }
        else
        {
            badge.Background = Brush.Parse("#1A1D26");
            text.Foreground = Brush.Parse("#94A3B8");
        }
    }

    private void ArchSelection_Changed(object? sender, RoutedEventArgs e)
    {
        if (_isInitializing)
            return;

        if (ArchArm64Radio.IsChecked == true)
            _selectedArch = "arm64";
        else if (ArchX64Radio.IsChecked == true)
            _selectedArch = "x64";

        RunArchitectureDoubleCheck();
    }

    private void AutoFixArch_Click(object? sender, RoutedEventArgs e)
    {
        _isInitializing = true;
        _selectedArch = _hardware.DetectedArch;
        ArchArm64Radio.IsChecked = _hardware.IsAppleSiliconHardware;
        ArchX64Radio.IsChecked = !_hardware.IsAppleSiliconHardware;
        _isInitializing = false;
        RunArchitectureDoubleCheck();
    }

    private void ReprobeHardware_Click(object? sender, RoutedEventArgs e)
    {
        _hardware = MacHardwareProfileService.ProbeHardware();
        PopulateHardwareView();
        RunArchitectureDoubleCheck();
        UpdateProfilePreview();
    }

    private void ProfileSelection_Changed(object? sender, RoutedEventArgs e)
    {
        if (_isInitializing)
            return;

        if (ProfileAutoRadio.IsChecked == true)
            _selectedProfile = MacOperatingProfile.AutoRecommended;
        else if (ProfileIntelCoolRadio.IsChecked == true)
            _selectedProfile = MacOperatingProfile.IntelCool;
        else if (ProfileRamSaverRadio.IsChecked == true)
            _selectedProfile = MacOperatingProfile.RamSaver8GB;
        else if (ProfileMaxVisualRadio.IsChecked == true)
            _selectedProfile = MacOperatingProfile.MaxVisual;

        UpdateProfilePreview();
    }

    private void Back_Click(object? sender, RoutedEventArgs e)
    {
        if (_step > 1)
        {
            _step--;
            UpdateStepUi();
        }
    }

    private void NextOrDone_Click(object? sender, RoutedEventArgs e)
    {
        if (_step == 1)
        {
            RunArchitectureDoubleCheck();
            if (!_archValidated)
                return;
            _step = 2;
            UpdateProfilePreview();
            UpdateStepUi();
            return;
        }

        if (_step == 2)
        {
            _step = 3;
            UpdateProfilePreview();
            UpdateStepUi();
            return;
        }

        // Step 3: Save profile, apply MacSkuaPlayer settings, and hand off to main window.
        try
        {
            MacHardwareProfileService.SaveAndApplyProfile(_hardware, _selectedProfile);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"[MacSetupWizard] Failed to save profile: {ex.Message}");
            Step3StatusBanner.Background = Brush.Parse("#261217");
            Step3StatusBanner.BorderBrush = Brush.Parse("#7F1D1D");
            Step3StatusText.Foreground = Brush.Parse("#FECACA");
            Step3StatusText.Text = $"Could not save profile to '{MacHardwareProfileService.ProfileFilePath}': {ex.Message}";
            return;
        }

        Completed = true;
        _onCompleted?.Invoke();
        Close();
    }
}
#endif
