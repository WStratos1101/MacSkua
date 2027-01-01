// MacSkua (MIT) <-> SKADI Assistant (Proprietary) dynamic module loader.
// Loads the independent partner binary Modules/SKADI/MacSkua.Skadi.dll at runtime if present.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace Skua.App.Avalonia.Bridges.Skadi;

public static class SkadiModuleLoader
{
    private static readonly object Sync = new();
    private static bool _attempted;
    private static ISkadiModule? _module;
    private static string? _loadedPath;
    private static string? _lastError;

    public static string? LoadedPath => _loadedPath;
    public static string? LastError => _lastError;

    public static void ResetIfNotLoaded()
    {
        lock (Sync)
        {
            if (_module is null)
            {
                _attempted = false;
                _lastError = null;
            }
        }
    }

    public static ISkadiModule? TryLoad() => TryLoad(out _);

    public static ISkadiModule? TryLoad(out string? error)
    {
        lock (Sync)
        {
            if (_attempted)
            {
                error = _lastError;
                return _module;
            }

            _attempted = true;
            foreach (string candidate in GetCandidatePaths())
            {
                if (!File.Exists(candidate))
                    continue;

                try
                {
                    Assembly asm = AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate);
                    Type? entryType = asm.GetTypes()
                        .FirstOrDefault(t =>
                            t.IsClass &&
                            !t.IsAbstract &&
                            typeof(ISkadiModule).IsAssignableFrom(t));

                    if (entryType is null)
                    {
                        _lastError = $"Assembly '{Path.GetFileName(candidate)}' does not export an ISkadiModule entry point.";
                        continue;
                    }

                    if (Activator.CreateInstance(entryType) is ISkadiModule instance)
                    {
                        _module = instance;
                        _loadedPath = candidate;
                        _lastError = null;
                        error = null;
                        return _module;
                    }
                }
                catch (Exception ex)
                {
                    _lastError = $"Failed to load SKADI module from '{candidate}': {ex.Message}";
                }
            }

            _lastError ??= "SKADI Assistant module (Modules/SKADI/MacSkua.Skadi.dll) was not found. " +
                           "Download an official MacSkua x SKADI Assistant build or obtain MacSkua.Skadi.dll from https://github.com/WStratos1101/SKADI.";
            error = _lastError;
            return null;
        }
    }

    internal static string[] GetCandidatePaths()
    {
        string? envOverride = Environment.GetEnvironmentVariable("MACSKUA_SKADI_DLL");
        string userAppSupport = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MacSkua", "Modules", "SKADI", "MacSkua.Skadi.dll");
        string macUserSupport = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support", "MacSkua", "Modules", "SKADI", "MacSkua.Skadi.dll");
        string sharedResources = Services.MacBundlePaths.ResolveBundleResourcesDirectory();
        string bundledResPath = Path.Combine(sharedResources, "Modules", "SKADI", "MacSkua.Skadi.dll");
        string sharedMacOs = Services.MacBundlePaths.ResolveBundleMacOsDirectory();
        string bundledSharedPath = Path.Combine(sharedMacOs, "Modules", "SKADI", "MacSkua.Skadi.dll");
        string bundledPath = Path.Combine(AppContext.BaseDirectory, "Modules", "SKADI", "MacSkua.Skadi.dll");
        string siblingPath = Path.Combine(AppContext.BaseDirectory, "MacSkua.Skadi.dll");

        return OrderCandidatesByVersion(envOverride, new[] { bundledResPath, bundledSharedPath, bundledPath, siblingPath, macUserSupport, userAppSupport });
    }

    internal static string[] OrderCandidatesByVersion(string? envOverride, string[] defaultCandidates)
    {
        var list = defaultCandidates
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select((path, index) => (Path: path, Index: index, Exists: File.Exists(path), Version: TryReadAssemblyVersion(path)))
            .OrderByDescending(x => x.Exists)
            .ThenByDescending(x => x.Version)
            .ThenBy(x => x.Index) // bundledPath (index 0) wins ties over older/equal user-dir copies
            .Select(x => x.Path)
            .ToList();

        if (!string.IsNullOrWhiteSpace(envOverride))
        {
            list.RemoveAll(p => string.Equals(p, envOverride, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, envOverride);
        }

        return list.ToArray();
    }

    private static Version TryReadAssemblyVersion(string path)
    {
        try
        {
            if (File.Exists(path))
                return AssemblyName.GetAssemblyName(path).Version ?? new Version(0, 0, 0, 0);
        }
        catch
        {
        }
        return new Version(0, 0, 0, 0);
    }
}
