using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Messaging;
using Skua.Core.Interfaces;
using Skua.Core.Messaging;
using Skua.Core.Models;
using Skua.Core.Utils;
using System.Diagnostics;
using System.Reflection;

namespace Skua.Core.Plugins;

public delegate void PluginLoadDelegate(IPluginContainer container);

public class PluginManager : IPluginManager
{
    private Dictionary<ISkuaPlugin, IPluginContainer> _plugins = new();

    public List<IPluginContainer> Containers => _plugins.Values.ToList();

    public void Initialize()
    {
        Directory.CreateDirectory(Path.Combine(ClientFileSources.SkuaPluginsDIR, "options"));

        foreach (string localPluginsDir in GetBundledPluginDirectories())
        {
            if (!Directory.Exists(localPluginsDir))
                continue;

            foreach (string file in Directory.GetFiles(localPluginsDir, "*.dll"))
            {
                string dest = Path.Combine(ClientFileSources.SkuaPluginsDIR, Path.GetFileName(file));
                try
                {
                    if (ShouldUpdatePluginBinary(file, dest))
                        CopyFileAtomically(file, dest);
                }
                catch { }
            }
        }

        Directory.GetFiles(ClientFileSources.SkuaPluginsDIR)
            .Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .ForEach(f =>
            {
                Exception? e = Load(f);
                if (e is not null)
                    Trace.WriteLine($"Error while loading plugin '{f}': {e.Message}");
            });
    }

    internal static string[] GetBundledPluginDirectories(string? baseDirectory = null)
    {
        List<string> candidates = new();
        string effectiveBase = (baseDirectory ?? AppContext.BaseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (!string.IsNullOrWhiteSpace(effectiveBase))
            candidates.Add(Path.Combine(effectiveBase, "plugins"));

        string? envResDir = Environment.GetEnvironmentVariable("MACSKUA_BUNDLE_RESOURCES_DIR");
        if (!string.IsNullOrWhiteSpace(envResDir))
            candidates.Add(Path.Combine(envResDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), "plugins"));

        if (!string.IsNullOrWhiteSpace(effectiveBase))
        {
            DirectoryInfo? dir = new(effectiveBase);
            for (int i = 0; i < 6 && dir is not null; i++)
            {
                if (dir.Name.Equals("Contents", StringComparison.OrdinalIgnoreCase))
                {
                    candidates.Add(Path.Combine(dir.FullName, "Resources", "plugins"));
                    candidates.Add(Path.Combine(dir.FullName, "MacOS", "plugins"));
                    break;
                }
                dir = dir.Parent;
            }
        }

        return candidates.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool ShouldUpdatePluginBinary(string sourcePath, string destPath)
    {
        if (!File.Exists(destPath))
            return true;

        try
        {
            Version srcVer = AssemblyName.GetAssemblyName(sourcePath).Version ?? new Version(0, 0, 0, 0);
            Version dstVer = AssemblyName.GetAssemblyName(destPath).Version ?? new Version(0, 0, 0, 0);
            if (srcVer > dstVer)
                return true;
            if (srcVer < dstVer)
                return false;
        }
        catch { }

        FileInfo srcInfo = new(sourcePath);
        FileInfo dstInfo = new(destPath);
        return srcInfo.LastWriteTimeUtc > dstInfo.LastWriteTimeUtc || srcInfo.Length != dstInfo.Length;
    }

    private static void CopyFileAtomically(string sourcePath, string destPath)
    {
        string dir = Path.GetDirectoryName(destPath) ?? ClientFileSources.SkuaPluginsDIR;
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, $".{Path.GetFileName(destPath)}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.Copy(sourcePath, tmp, overwrite: true);
            File.Move(tmp, destPath, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tmp))
                    File.Delete(tmp);
            }
            catch { }
        }
    }

    public Exception? Load(string path)
    {
        ISkuaPlugin? plugin = null;

        try
        {
            Assembly asm = Assembly.LoadFrom(path);
            TypeInfo? type = asm.DefinedTypes.FirstOrDefault(t => typeof(ISkuaPlugin).IsAssignableFrom(t));
            if (type is null)
                return new Exception("Plugin class not found.");

            if (Activator.CreateInstance(type) is not ISkuaPlugin pluginInstance)
                return new Exception("Failed to create plugin instance.");

            plugin = pluginInstance;
            PluginContainer? container = new(plugin);

            // Add to dictionary first to ensure proper tracking
            _plugins.Add(plugin, container);

            try
            {
                plugin.Load(Ioc.Default, Ioc.Default.GetRequiredService<IPluginHelper>());
                container.OptionContainer.SetDefaults();
                container.OptionContainer.Load();
                StrongReferenceMessenger.Default.Send<PluginLoadedMessage, int>(new(container), (int)MessageChannels.Plugins);
                return null;
            }
            catch (Exception loadException)
            {
                // If plugin.Load() fails, remove from dictionary to prevent partial state
                _plugins.Remove(plugin);

                // Attempt to unload the plugin gracefully
                try
                {
                    plugin.Unload();
                }
                catch
                {
                    // Ignore unload exceptions since loading already failed
                }

                throw new Exception($"Failed to initialize plugin: {loadException.Message}", loadException);
            }
        }
        catch (Exception e)
        {
            // Ensure cleanup if we have references but something went wrong
            if (plugin != null)
            {
                _plugins.Remove(plugin);
            }

            return e;
        }
    }

    /// <summary>
    /// Unloads the given plugin.
    /// </summary>
    /// <param name="plugin">The plugin to unload.</param>
    public void Unload(ISkuaPlugin plugin)
    {
        StrongReferenceMessenger.Default.Send<PluginUnloadedMessage, int>(new(_plugins[plugin]), (int)MessageChannels.Plugins);
        plugin.Unload();
        _plugins.Remove(plugin);
    }

    /// <summary>
    /// Unloads the plugin by it's given name.
    /// </summary>
    /// <param name="pluginName">The name o the plugin to unload.</param>
    public void Unload(string pluginName)
    {
        ISkuaPlugin? plugin = Containers.Find(x => x.ToString() == pluginName)?.Plugin;
        if (plugin is null)
            return;

        StrongReferenceMessenger.Default.Send<PluginUnloadedMessage, int>(new(_plugins[plugin]), (int)MessageChannels.Plugins);
        plugin.Unload();
        _plugins.Remove(plugin);
    }

    /// <summary>
    /// Gets the container for the given plugin.
    /// </summary>
    /// <param name="plugin">The plugin to get the container for.</param>
    /// <returns>The plugin's container.</returns>
    public IPluginContainer? GetContainer(ISkuaPlugin plugin)
    {
        return _plugins.TryGetValue(plugin, out IPluginContainer? container) ? container : null;
    }

    /// <summary>
    /// Gets the container for the given plugin name.
    /// </summary>
    /// <param name="pluginName">Name of the plugin to get the container for.</param>
    /// <returns>The plugin's container</returns>
    public IPluginContainer? GetContainer(string pluginName)
    {
        return Containers.Exists(x => x.ToString() == pluginName) ? Containers.Find(x => x.ToString() == pluginName) : null;
    }

    /// <summary>
    /// Gets the container for the plugin with the given type.
    /// </summary>
    /// <typeparam name="T">The type of the plugin to get the container for.</typeparam>
    /// <returns>The container for the plugin with the given type.</returns>
    public IPluginContainer GetContainer<T>() where T : ISkuaPlugin
    {
        return _plugins.FirstOrDefault(kvp => kvp.Key is T).Value;
    }
}