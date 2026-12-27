using Skua.Core.Models;
using System.Reflection;
using System.Runtime.Loader;

namespace Skua.Core;

public class ScriptLoadContext : AssemblyLoadContext
{
    private static readonly string _cacheDirectory = Path.Combine(ClientFileSources.SkuaScriptsDIR, "Cached-Scripts");
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _knownAssemblyPaths = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _isUnloading;

    public ScriptLoadContext() : base(isCollectible: true)
    {
        Unloading += context => _isUnloading = true;
    }

    public void RegisterKnownAssembly(string assemblyName, string dllPath)
    {
        _knownAssemblyPaths[assemblyName] = dllPath;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name == null)
            return null;

        if (_isUnloading)
            return null;

        try
        {
            return Default.LoadFromAssemblyName(assemblyName);
        }
        catch
        {
        }

        if (_isUnloading)
            return null;

        if (_knownAssemblyPaths.TryGetValue(assemblyName.Name, out string? knownPath))
        {
            Assembly? loaded = TryLoadSharedWithRetry(knownPath, maxAttempts: 8, delayMs: 250);
            if (loaded is not null)
                return loaded;
        }

        if (!Directory.Exists(_cacheDirectory))
            return null;

        // Retry briefly in case a sibling MacSkua / SKADI process is atomically replacing a cached include DLL.
        for (int waitAttempt = 0; waitAttempt < 8 && !_isUnloading; waitAttempt++)
        {
            string[] matchingFiles = Directory.GetFiles(_cacheDirectory, $"*-{assemblyName.Name}.dll");
            if (matchingFiles.Length > 0)
            {
                string latestFile = matchingFiles.OrderByDescending(f => File.GetLastWriteTimeUtc(f)).First();
                Assembly? loaded = TryLoadSharedWithRetry(latestFile, maxAttempts: 8, delayMs: 250);
                if (loaded is not null)
                    return loaded;
            }

            if (waitAttempt < 7)
                Thread.Sleep(250);
        }

        return null;
    }

    private Assembly? TryLoadSharedWithRetry(string path, int maxAttempts, int delayMs)
    {
        for (int attempt = 0; attempt < maxAttempts && !_isUnloading; attempt++)
        {
            if (File.Exists(path))
            {
                try
                {
                    using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (stream.Length > 0)
                        return LoadFromStream(stream);
                }
                catch (IOException)
                {
                }
                catch (BadImageFormatException)
                {
                }
                catch
                {
                    return null;
                }
            }

            if (attempt + 1 < maxAttempts)
                Thread.Sleep(delayMs);
        }

        return null;
    }
}