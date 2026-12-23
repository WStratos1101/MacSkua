using System.IO;
using System;

namespace Skua.Manager.Avalonia.Services;

internal static class SkuaExecutableLocator
{
    public static string ExecutablePath { get; } = Resolve();

    public static string WorkingDirectory =>
        Path.GetDirectoryName(ExecutablePath) ?? AppContext.BaseDirectory;

    private static string Resolve()
    {
        string ext = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
        string macName = "MacSkua" + ext;
        string vibeName = "VibeSkua" + ext;
        string skuaName = "Skua" + ext;

        string macPath = Path.Combine(AppContext.BaseDirectory, macName);
        if (File.Exists(macPath))
            return macPath;

        string vibePath = Path.Combine(AppContext.BaseDirectory, vibeName);
        if (File.Exists(vibePath))
            return vibePath;

        string deployedPath = Path.Combine(AppContext.BaseDirectory, skuaName);
        if (File.Exists(deployedPath))
            return deployedPath;

        string repositoryRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        string tfm = OperatingSystem.IsWindows() ? "net10.0-windows" : "net10.0";
        string rid = OperatingSystem.IsMacOS()
            ? (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "osx-arm64" : "osx-x64")
            : "win-x64";

        string[] candidates =
        [
            Path.Combine(repositoryRoot, "Build", macName),
            Path.Combine(repositoryRoot, "Build", vibeName),
            Path.Combine(repositoryRoot, "Build", skuaName),
            Path.Combine(repositoryRoot, "Skua.App.Avalonia", "bin", "Release", tfm, macName),
            Path.Combine(repositoryRoot, "Skua.App.Avalonia", "bin", "Release", tfm, vibeName),
            Path.Combine(repositoryRoot, "Skua.App.Avalonia", "bin", "Release", tfm, skuaName),
            Path.Combine(repositoryRoot, "Skua.App.Avalonia", "bin", "Release", tfm, rid, macName),
            Path.Combine(repositoryRoot, "Skua.App.Avalonia", "bin", "Release", tfm, rid, vibeName),
            Path.Combine(repositoryRoot, "Skua.App.Avalonia", "bin", "Release", tfm, rid, skuaName),
            Path.Combine(repositoryRoot, "Skua.App.Avalonia", "bin", "Debug", tfm, macName),
            Path.Combine(repositoryRoot, "Skua.App.Avalonia", "bin", "Debug", tfm, vibeName),
            Path.Combine(repositoryRoot, "Skua.App.Avalonia", "bin", "Debug", tfm, skuaName),
            Path.Combine(repositoryRoot, "Skua.App.Avalonia", "bin", "Debug", tfm, rid, macName),
            Path.Combine(repositoryRoot, "Skua.App.Avalonia", "bin", "Debug", tfm, rid, vibeName),
            Path.Combine(repositoryRoot, "Skua.App.Avalonia", "bin", "Debug", tfm, rid, skuaName)
        ];

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return File.Exists(macPath) ? macPath : (File.Exists(vibePath) ? vibePath : deployedPath);
    }
}
