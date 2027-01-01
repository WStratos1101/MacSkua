// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Skua.App.Avalonia.Services;

/// <summary>
/// Resolves shared bundle asset paths transparently across:
/// - Apple-compliant Universal layout: Contents/MacOS/{MacSkua,MacSkua.Manager,MacSkuaPlayer}
///   + Contents/Resources/{runtime/{arm64|x64},Modules/SKADI,HostPlugins,QuestData.json,skua.swf}
/// - Legacy Contents/MacOS/{arm64|x64}/ layout
/// - Single-arch / dev layout (assets directly in AppContext.BaseDirectory)
/// </summary>
public static class MacBundlePaths
{
    public const string BundleMacOsEnvVar = "MACSKUA_BUNDLE_MACOS_DIR";
    public const string BundleResourcesEnvVar = "MACSKUA_BUNDLE_RESOURCES_DIR";

    public static string ResolveBundleMacOsDirectory(string? baseDirectory = null, string? envOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(envOverride))
            return envOverride.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        string effectiveBase = (baseDirectory ?? AppContext.BaseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (!string.IsNullOrWhiteSpace(effectiveBase))
        {
            string? contentsDir = FindBundleContentsDirectory(effectiveBase);
            if (!string.IsNullOrEmpty(contentsDir))
            {
                string macOsCandidate = Path.Combine(contentsDir, "MacOS");
                if (Directory.Exists(macOsCandidate) || IsSliceSubdirectory(effectiveBase))
                    return macOsCandidate;
            }
        }

        string? envDir = Environment.GetEnvironmentVariable(BundleMacOsEnvVar);
        if (!string.IsNullOrWhiteSpace(envDir))
        {
            string trimmedEnv = envDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.IsNullOrWhiteSpace(trimmedEnv) && Directory.Exists(trimmedEnv))
                return trimmedEnv;
        }

        return effectiveBase;
    }

    public static string ResolveBundleResourcesDirectory(string? baseDirectory = null, string? envOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(envOverride))
            return envOverride.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        string effectiveBase = (baseDirectory ?? AppContext.BaseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (!string.IsNullOrWhiteSpace(effectiveBase))
        {
            string? contentsDir = FindBundleContentsDirectory(effectiveBase);
            if (!string.IsNullOrEmpty(contentsDir))
            {
                string resCandidate = Path.Combine(contentsDir, "Resources");
                if (Directory.Exists(resCandidate) || IsSliceSubdirectory(effectiveBase))
                    return resCandidate;
            }
        }

        string? envDir = Environment.GetEnvironmentVariable(BundleResourcesEnvVar);
        if (!string.IsNullOrWhiteSpace(envDir))
        {
            string trimmedEnv = envDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.IsNullOrWhiteSpace(trimmedEnv) && Directory.Exists(trimmedEnv))
                return trimmedEnv;
        }

        return ResolveBundleMacOsDirectory(effectiveBase);
    }

    public static string[] GetBundledSubdirectories(string relativeSubpath, string? baseDirectory = null, string? envOverride = null)
    {
        List<string> results = new();
        string effectiveBase = (baseDirectory ?? AppContext.BaseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string sharedResources = ResolveBundleResourcesDirectory(effectiveBase, envOverride);
        string sharedMacOs = ResolveBundleMacOsDirectory(effectiveBase, envOverride);

        if (!string.IsNullOrWhiteSpace(effectiveBase))
            results.Add(Path.Combine(effectiveBase, relativeSubpath));
        if (!string.IsNullOrWhiteSpace(sharedResources))
            results.Add(Path.Combine(sharedResources, relativeSubpath));
        if (!string.IsNullOrWhiteSpace(sharedMacOs))
            results.Add(Path.Combine(sharedMacOs, relativeSubpath));

        return results.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool IsSliceSubdirectory(string path)
    {
        string leaf = Path.GetFileName(path);
        return leaf.Equals("arm64", StringComparison.OrdinalIgnoreCase)
            || leaf.Equals("x64", StringComparison.OrdinalIgnoreCase)
            || leaf.Equals("x86_64", StringComparison.OrdinalIgnoreCase);
    }

    private static string? FindBundleContentsDirectory(string path)
    {
        DirectoryInfo? dir = new(path);
        for (int i = 0; i < 6 && dir is not null; i++)
        {
            if (dir.Name.Equals("Contents", StringComparison.OrdinalIgnoreCase))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }
}
