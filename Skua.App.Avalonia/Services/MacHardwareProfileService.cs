// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Skua.Core.Models;

namespace Skua.App.Avalonia.Services;

public enum MacOperatingProfile
{
    AutoRecommended = 0,
    IntelCool = 1,
    RamSaver8GB = 2,
    MaxVisual = 3
}

public sealed record MacHardwareSnapshot(
    string DetectedArch,        // "arm64" or "x64" (physical hardware)
    string ProcessArch,         // "arm64" or "x64" (current process)
    bool IsRosettaTranslated,
    string CpuBrand,
    string ModelIdentifier,
    int LogicalCores,
    double TotalRamGb,
    string OsVersionText,
    bool IsLegacyIntelOrOclp,
    string InstallPath,
    double InstallDriveFreeGb,
    string DataPath,
    double DataDriveFreeGb)
{
    public bool IsAppleSiliconHardware => string.Equals(DetectedArch, "arm64", StringComparison.OrdinalIgnoreCase);

    public string FriendlyHardwareChip => IsAppleSiliconHardware
        ? "Apple Silicon (M-series · arm64)"
        : "Intel Mac (x86_64)";

    public string FriendlyProcessMode => IsRosettaTranslated
        ? $"{ProcessArch} (via Rosetta 2)"
        : $"{ProcessArch} (Native)";
}

public sealed record MacProfileTuning(
    string PerformanceMode,     // "off" or "balanced"
    bool InterpolationEnabled,
    string FlashQuality,        // "high" or "medium"
    string PowerMode,           // "low" or "default"
    int MemoryLimitMb,
    string Summary);

public sealed record MacArchitectureValidation(
    bool IsValid,
    string Title,
    string Message,
    string RequiredArch);

public sealed class MacSetupProfileConfig
{
    public int SchemaVersion { get; set; } = 1;
    public string CompletedVersion { get; set; } = string.Empty;
    public string ConfirmedArch { get; set; } = string.Empty;
    public string SelectedProfile { get; set; } = nameof(MacOperatingProfile.AutoRecommended);
    public string HardwareModel { get; set; } = string.Empty;
    public string CpuBrand { get; set; } = string.Empty;
    public DateTime CompletedUtc { get; set; }
}

public static class MacHardwareProfileService
{
    private const string ProfileFileName = "macos_setup_profile.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly Lazy<MacHardwareSnapshot> CachedCoreHardware = new(
        () => ProbeHardwareInternal(includeDiskSpace: false));

    public static string ProfileFilePath => Path.Combine(ClientFileSources.SkuaDIR, ProfileFileName);

    public static string PlayerConfigDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacSkuaPlayer");

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "sysctlbyname")]
    private static extern int SysctlByNameInt(
        byte[] nameUtf8,
        out int oldp,
        ref nuint oldlenp,
        IntPtr newp,
        nuint newlen);

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "sysctlbyname")]
    private static extern int SysctlByNameULong(
        byte[] nameUtf8,
        out ulong oldp,
        ref nuint oldlenp,
        IntPtr newp,
        nuint newlen);

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "sysctlbyname")]
    private static extern int SysctlByNameBytes(
        byte[] nameUtf8,
        byte[]? oldp,
        ref nuint oldlenp,
        IntPtr newp,
        nuint newlen);

    public static MacHardwareSnapshot ProbeHardware() => ProbeHardwareInternal(includeDiskSpace: true);

    public static MacHardwareSnapshot ProbeHardwareCore() => CachedCoreHardware.Value;

    private static MacHardwareSnapshot ProbeHardwareInternal(bool includeDiskSpace)
    {
        string processArch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        string detectedArch = processArch;
        bool isTranslated = false;
        string cpuBrand = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "Apple Silicon" : "Intel x86_64";
        string modelId = "Mac";
        int logicalCores = Math.Max(1, Environment.ProcessorCount);
        double totalRamGb = 8.0;
        string osVersion = Environment.OSVersion.Version.ToString();

        if (OperatingSystem.IsMacOS())
        {
            if (TryReadSysctlInt("sysctl.proc_translated", out int translated))
                isTranslated = translated == 1;

            if (TryReadSysctlInt("hw.optional.arm64", out int arm64Cap))
                detectedArch = arm64Cap == 1 ? "arm64" : "x64";
            else if (isTranslated)
                detectedArch = "arm64";

            if (TryReadSysctlString("machdep.cpu.brand_string", out string brand) && !string.IsNullOrWhiteSpace(brand))
                cpuBrand = brand.Trim();

            if (TryReadSysctlString("hw.model", out string model) && !string.IsNullOrWhiteSpace(model))
                modelId = model.Trim();

            if (TryReadSysctlInt("hw.logicalcpu", out int cores) && cores > 0)
                logicalCores = cores;

            if (TryReadSysctlULong("hw.memsize", out ulong memBytes) && memBytes > 0)
                totalRamGb = Math.Round(memBytes / (1024.0 * 1024.0 * 1024.0), 1);

            if (TryReadSysctlString("kern.osproductversion", out string macVer) && !string.IsNullOrWhiteSpace(macVer))
                osVersion = $"macOS {macVer.Trim()}";
        }

        bool isLegacyIntel = IsLegacyIntelModel(detectedArch, modelId, cpuBrand, logicalCores);
        string installPath = MacAppUpdaterService.ResolveInstalledAppBundlePath();
        string dataPath = ClientFileSources.SkuaDIR;

        return new MacHardwareSnapshot(
            DetectedArch: detectedArch,
            ProcessArch: processArch,
            IsRosettaTranslated: isTranslated,
            CpuBrand: cpuBrand,
            ModelIdentifier: modelId,
            LogicalCores: logicalCores,
            TotalRamGb: totalRamGb,
            OsVersionText: osVersion,
            IsLegacyIntelOrOclp: isLegacyIntel,
            InstallPath: installPath,
            InstallDriveFreeGb: includeDiskSpace ? GetAvailableDiskSpaceGb(installPath) : 0.0,
            DataPath: dataPath,
            DataDriveFreeGb: includeDiskSpace ? GetAvailableDiskSpaceGb(dataPath) : 0.0);
    }

    internal static bool IsLegacyIntelModel(string detectedArch, string modelId, string cpuBrand, int logicalCores)
    {
        if (!string.Equals(detectedArch, "x64", StringComparison.OrdinalIgnoreCase))
            return false;

        if (logicalCores <= 4)
            return true;

        if (cpuBrand.Contains("i5-5", StringComparison.OrdinalIgnoreCase)
            || cpuBrand.Contains("i7-5", StringComparison.OrdinalIgnoreCase)
            || cpuBrand.Contains("i5-4", StringComparison.OrdinalIgnoreCase)
            || cpuBrand.Contains("i7-4", StringComparison.OrdinalIgnoreCase))
            return true;

        if (modelId.StartsWith("MacBookAir7,", StringComparison.OrdinalIgnoreCase)
            || modelId.StartsWith("MacBookAir6,", StringComparison.OrdinalIgnoreCase)
            || modelId.StartsWith("MacBookPro11,", StringComparison.OrdinalIgnoreCase)
            || modelId.StartsWith("MacBookPro12,", StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    public static MacArchitectureValidation ValidateArchitectureChoice(MacHardwareSnapshot hw, string selectedArch)
    {
        string normalizedSelected = NormalizeArch(selectedArch);
        string normalizedDetected = NormalizeArch(hw.DetectedArch);

        if (string.Equals(normalizedSelected, normalizedDetected, StringComparison.OrdinalIgnoreCase))
        {
            string note = hw.IsRosettaTranslated && hw.IsAppleSiliconHardware
                ? "Hardware verified as Apple Silicon (arm64). Next launch will enforce native arm64 instead of Rosetta 2."
                : hw.IsAppleSiliconHardware
                    ? "Verified — Hardware matches Apple Silicon (arm64). Native Metal & P/E-core QoS enabled."
                    : hw.IsLegacyIntelOrOclp
                        ? "Verified — Hardware matches Intel Mac (x86_64). Broadwell/15W thermal guard & objc_msgSend_stret slice active."
                        : "Verified — Hardware matches Intel Mac (x86_64). Low-heat Intel profile & x86_64 slice active.";

            return new MacArchitectureValidation(
                IsValid: true,
                Title: "Double-Check Passed",
                Message: note,
                RequiredArch: normalizedDetected);
        }

        string expectedLabel = hw.IsAppleSiliconHardware ? "Apple Silicon (M-series · arm64)" : "Intel Mac (x86_64)";
        string wrongLabel = string.Equals(normalizedSelected, "arm64", StringComparison.OrdinalIgnoreCase)
            ? "Apple Silicon (arm64)"
            : "Intel Mac (x86_64)";

        return new MacArchitectureValidation(
            IsValid: false,
            Title: "Architecture Mismatch Blocked",
            Message: $"Hardware double-check detected {expectedLabel} ({hw.CpuBrand}), not {wrongLabel}. Select {expectedLabel} or click Auto-Fix to continue.",
            RequiredArch: normalizedDetected);
    }

    public static MacOperatingProfile RecommendProfile(MacHardwareSnapshot hw)
    {
        return hw.IsAppleSiliconHardware
            ? MacOperatingProfile.AutoRecommended
            : MacOperatingProfile.IntelCool;
    }

    public static MacProfileTuning ResolveTuning(MacHardwareSnapshot hw, MacOperatingProfile profile)
    {
        return profile switch
        {
            MacOperatingProfile.IntelCool => new MacProfileTuning(
                PerformanceMode: "off",
                InterpolationEnabled: false,
                FlashQuality: "high",
                PowerMode: "low",
                MemoryLimitMb: 512,
                Summary: "Quality: High (4x MSAA) · Interpolation: Off (native 24fps) · Power: Low · Trim: 512 MB"),

            MacOperatingProfile.RamSaver8GB => new MacProfileTuning(
                PerformanceMode: "balanced",
                InterpolationEnabled: false,
                FlashQuality: "medium",
                PowerMode: "low",
                MemoryLimitMb: 384,
                Summary: "Quality: Medium · Interpolation: Off · Power: Low · Trim: 384 MB (ideal for 8 GB RAM + SKADI)"),

            MacOperatingProfile.MaxVisual => new MacProfileTuning(
                PerformanceMode: "off",
                InterpolationEnabled: true,
                FlashQuality: "high",
                PowerMode: "default",
                MemoryLimitMb: 768,
                Summary: "Quality: High (crisp full-res) · Interpolation: On (60fps) · Power: Default · Trim: 768 MB"),

            _ => hw.IsAppleSiliconHardware
                ? new MacProfileTuning(
                    PerformanceMode: "balanced",
                    InterpolationEnabled: true,
                    FlashQuality: "high",
                    PowerMode: "default",
                    MemoryLimitMb: hw.TotalRamGb <= 8.5 ? 512 : 768,
                    Summary: hw.TotalRamGb <= 8.5
                        ? "Auto (Apple Silicon 8 GB): Quality High · 60fps Interpolation On · Trim 512 MB"
                        : "Auto (Apple Silicon): Quality High · 60fps Interpolation On · Trim 768 MB")
                : new MacProfileTuning(
                    PerformanceMode: "off",
                    InterpolationEnabled: false,
                    FlashQuality: "high",
                    PowerMode: "low",
                    MemoryLimitMb: 512,
                    Summary: "Auto (Intel x86_64): Quality High (crisp) · Native 24fps (Cool/Quiet) · Power Low · Trim 512 MB")
        };
    }

    public static MacSetupProfileConfig? LoadSavedConfig(string? overridePath = null)
    {
        try
        {
            string path = overridePath ?? ProfileFilePath;
            if (!File.Exists(path))
                return null;
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<MacSetupProfileConfig>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static bool ShouldShowFirstRunWizard(string[] args, MacHardwareSnapshot? hw = null, string? overridePath = null)
    {
        if (!OperatingSystem.IsMacOS())
            return false;

        bool forceWizard = false;
        foreach (string arg in args)
        {
            if (string.Equals(arg, "--skip-setup-wizard", StringComparison.OrdinalIgnoreCase)
                || string.Equals(arg, "--mac-tab", StringComparison.OrdinalIgnoreCase)
                || string.Equals(arg, "--raw-tcp", StringComparison.OrdinalIgnoreCase)
                || string.Equals(arg, "--no-initial-tab", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (string.Equals(arg, "--setup-wizard", StringComparison.OrdinalIgnoreCase))
                forceWizard = true;
        }

        if (forceWizard)
            return true;

        MacSetupProfileConfig? saved = LoadSavedConfig(overridePath);
        if (saved is null || string.IsNullOrWhiteSpace(saved.ConfirmedArch))
            return true;

        MacHardwareSnapshot snapshot = hw ?? ProbeHardwareCore();
        if (!string.Equals(NormalizeArch(saved.ConfirmedArch), NormalizeArch(snapshot.DetectedArch), StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    public static MacProfileTuning SaveAndApplyProfile(
        MacHardwareSnapshot hw,
        MacOperatingProfile profile,
        string? overrideProfilePath = null,
        string? overridePlayerCfgDir = null)
    {
        MacProfileTuning tuning = ResolveTuning(hw, profile);
        MacSetupProfileConfig cfg = new()
        {
            SchemaVersion = 1,
            CompletedVersion = MacAppUpdaterService.CurrentVersionString,
            ConfirmedArch = NormalizeArch(hw.DetectedArch),
            SelectedProfile = profile.ToString(),
            HardwareModel = hw.ModelIdentifier,
            CpuBrand = hw.CpuBrand,
            CompletedUtc = DateTime.UtcNow
        };

        string profilePath = overrideProfilePath ?? ProfileFilePath;
        WriteFileAtomically(profilePath, JsonSerializer.Serialize(cfg, JsonOptions));

        string playerDir = overridePlayerCfgDir ?? PlayerConfigDirectory;
        Directory.CreateDirectory(playerDir);
        WriteFileAtomically(Path.Combine(playerDir, "mugetsu-performance.txt"), tuning.PerformanceMode + "\n");
        WriteFileAtomically(Path.Combine(playerDir, "mugetsu-interpolation.txt"), (tuning.InterpolationEnabled ? "on" : "off") + "\n");
        WriteFileAtomically(Path.Combine(playerDir, "mugetsu-memory-limit.txt"), tuning.MemoryLimitMb + "\n");

        WriteFileAtomically(Path.Combine(playerDir, ".smooth_default_init_v2"), "1\n");
        WriteFileAtomically(Path.Combine(playerDir, ".intel_x64_profile_init_v1"), "1\n");

        return tuning;
    }

    public static MacProfileTuning ResolveActiveTuning(string? overrideProfilePath = null)
    {
        MacHardwareSnapshot hw = ProbeHardwareCore();
        MacSetupProfileConfig? saved = LoadSavedConfig(overrideProfilePath);
        if (saved is not null && Enum.TryParse<MacOperatingProfile>(saved.SelectedProfile, ignoreCase: true, out var parsed))
            return ResolveTuning(hw, parsed);

        return ResolveTuning(hw, RecommendProfile(hw));
    }

    internal static string NormalizeArch(string? arch)
    {
        if (string.IsNullOrWhiteSpace(arch))
            return "arm64";
        string trimmed = arch.Trim();
        return trimmed.Equals("x86_64", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("x64", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("intel", StringComparison.OrdinalIgnoreCase)
            ? "x64"
            : "arm64";
    }

    private static void WriteFileAtomically(string path, string content)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        string tmpPath = Path.Combine(dir ?? ".", $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tmpPath, content);
            File.Move(tmpPath, path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tmpPath))
                    File.Delete(tmpPath);
            }
            catch { }
        }
    }

    private static byte[] ToNullTerminatedUtf8(string value)
    {
        int byteCount = Encoding.UTF8.GetByteCount(value);
        byte[] buf = new byte[byteCount + 1];
        Encoding.UTF8.GetBytes(value, 0, value.Length, buf, 0);
        return buf;
    }

    private static bool TryReadSysctlInt(string name, out int value)
    {
        value = 0;
        try
        {
            nuint len = (nuint)sizeof(int);
            return SysctlByNameInt(ToNullTerminatedUtf8(name), out value, ref len, IntPtr.Zero, 0) == 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryReadSysctlULong(string name, out ulong value)
    {
        value = 0;
        try
        {
            nuint len = (nuint)sizeof(ulong);
            return SysctlByNameULong(ToNullTerminatedUtf8(name), out value, ref len, IntPtr.Zero, 0) == 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryReadSysctlString(string name, out string value)
    {
        value = string.Empty;
        try
        {
            byte[] key = ToNullTerminatedUtf8(name);
            nuint len = 0;
            if (SysctlByNameBytes(key, null, ref len, IntPtr.Zero, 0) != 0 || len == 0 || len > 1024)
                return false;
            byte[] buf = new byte[(int)len];
            if (SysctlByNameBytes(key, buf, ref len, IntPtr.Zero, 0) != 0)
                return false;
            int actual = Array.IndexOf(buf, (byte)0);
            if (actual < 0)
                actual = (int)Math.Min(len, (nuint)buf.Length);
            value = Encoding.UTF8.GetString(buf, 0, actual);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static double GetAvailableDiskSpaceGb(string path)
    {
        try
        {
            string probe = path;
            while (!string.IsNullOrEmpty(probe) && !Directory.Exists(probe))
            {
                probe = Path.GetDirectoryName(probe) ?? string.Empty;
            }
            if (string.IsNullOrEmpty(probe))
                probe = "/";

            DriveInfo drive = new(probe);
            return Math.Round(drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 1);
        }
        catch
        {
            return 0.0;
        }
    }
}
