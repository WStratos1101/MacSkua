// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
// MIT License — Dynamic loader for standalone Host-level plugins (HostPlugins/*.dll).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace Skua.App.Avalonia.Bridges.HostPlugins;

public static class HostPluginLoader
{
    private static readonly object Sync = new();
    private static bool _loaded;
    private static IReadOnlyList<IHostPlugin> _plugins = Array.Empty<IHostPlugin>();

    public static IReadOnlyList<IHostPlugin> LoadAll()
    {
        lock (Sync)
        {
            if (_loaded)
                return _plugins;

            _loaded = true;
            var discovered = new Dictionary<string, (string Path, int Priority, Version Version)>(StringComparer.OrdinalIgnoreCase);

            var dirList = new List<string>(Services.MacBundlePaths.GetBundledSubdirectories("HostPlugins"));
            dirList.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "MacSkua", "HostPlugins"));
            dirList.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "MacSkua", "HostPlugins"));
            string[] dirs = dirList.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

            for (int priority = 0; priority < dirs.Length; priority++)
            {
                string dir = dirs[priority];
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                    continue;

                string[] dlls;
                try
                {
                    dlls = Directory.GetFiles(dir, "*.dll", SearchOption.TopDirectoryOnly);
                }
                catch
                {
                    continue;
                }

                foreach (string dll in dlls)
                {
                    string fileName = Path.GetFileName(dll);
                    Version ver = TryReadAssemblyVersion(dll);
                    if (!discovered.TryGetValue(fileName, out var existing)
                        || ver > existing.Version
                        || (ver == existing.Version && priority < existing.Priority))
                    {
                        discovered[fileName] = (dll, priority, ver);
                    }
                }
            }

            var loaded = new List<IHostPlugin>();
            foreach (var entry in discovered.Values.OrderBy(v => Path.GetFileName(v.Path), StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    Assembly asm = AssemblyLoadContext.Default.LoadFromAssemblyPath(entry.Path);
                    foreach (Type t in asm.GetTypes().Where(t => t.IsClass && !t.IsAbstract && typeof(IHostPlugin).IsAssignableFrom(t)))
                    {
                        if (Activator.CreateInstance(t) is IHostPlugin plugin)
                            loaded.Add(plugin);
                    }
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"[HostPluginLoader] Failed to load '{entry.Path}': {ex.Message}");
                }
            }

            _plugins = loaded;
            return _plugins;
        }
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
