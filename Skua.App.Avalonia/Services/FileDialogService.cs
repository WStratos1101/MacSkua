using Skua.Core.Interfaces;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Services;

#if IS_WINDOWS
using Skua.Core.Models;
using System.IO;
using System.Linq;
using global::Avalonia.Platform.Storage;
using WinForms = System.Windows.Forms;
public class FileDialogService : IFileDialogService
{
    private const string DefaultFilter = "Text Files (*.txt)|*.txt";

    public string? OpenFile() => OpenFile(ClientFileSources.SkuaDIR, "All Files (*.*)|*.*");

    public string? OpenFile(string filters) => OpenFile(ClientFileSources.SkuaDIR, filters);

    public string? OpenFile(string initialDirectory, string filters)
    {
        using WinForms.OpenFileDialog dialog = new()
        {
            InitialDirectory = initialDirectory,
            Filter = string.IsNullOrWhiteSpace(filters) ? "All Files (*.*)|*.*" : filters
        };

        return dialog.ShowDialog() == WinForms.DialogResult.OK ? dialog.FileName : null;
    }

    public string? OpenFolder() => OpenFolder(ClientFileSources.SkuaDIR);

    public string? OpenFolder(string initialDirectory)
    {
        using WinForms.FolderBrowserDialog dialog = new()
        {
            Description = "Select the folder.",
            UseDescriptionForTitle = true,
            InitialDirectory = initialDirectory,
            AutoUpgradeEnabled = true
        };

        return dialog.ShowDialog() == WinForms.DialogResult.OK ? dialog.SelectedPath : null;
    }

    public Task<string?> OpenFolderAsync() => OpenFolderAsync(ClientFileSources.SkuaDIR);

    public async Task<string?> OpenFolderAsync(string initialDirectory)
    {
        if (global::Avalonia.Application.Current?.ApplicationLifetime is global::Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop &&
            desktop.MainWindow?.StorageProvider is global::Avalonia.Platform.Storage.IStorageProvider provider)
        {
            var options = new global::Avalonia.Platform.Storage.FolderPickerOpenOptions
            {
                AllowMultiple = false,
                SuggestedStartLocation = !string.IsNullOrWhiteSpace(initialDirectory)
                    ? await provider.TryGetFolderFromPathAsync(initialDirectory)
                    : null
            };
            var folders = await provider.OpenFolderPickerAsync(options);
            string? localPath = folders.FirstOrDefault()?.TryGetLocalPath();
            if (!string.IsNullOrEmpty(localPath))
                return localPath;
            if (folders.Count == 0)
                return null;
        }

        return OpenFolder(initialDirectory);
    }

    public IEnumerable<string>? OpenText()
    {
        string? path = OpenFile(ClientFileSources.SkuaDIR, DefaultFilter);
        return string.IsNullOrWhiteSpace(path) ? null : File.ReadAllLines(path);
    }

    public string? Save() => Save(ClientFileSources.SkuaDIR, DefaultFilter);

    public string? Save(string filters) => Save(ClientFileSources.SkuaDIR, filters);

    public string? Save(string initialDirectory, string filters)
    {
        using WinForms.SaveFileDialog dialog = new()
        {
            InitialDirectory = initialDirectory,
            Filter = string.IsNullOrWhiteSpace(filters) ? DefaultFilter : filters
        };

        return dialog.ShowDialog() == WinForms.DialogResult.OK ? dialog.FileName : null;
    }

    public void SaveText(string contents)
    {
        string? path = Save();
        if (!string.IsNullOrWhiteSpace(path))
            File.WriteAllText(path, contents);
    }

    public void SaveText(IEnumerable<string> contents)
    {
        string? path = Save();
        if (!string.IsNullOrWhiteSpace(path))
            File.WriteAllLines(path, contents);
    }
}
#else
using Skua.Core.Models;
using System;
using System.IO;
using System.Linq;
using global::Avalonia;
using global::Avalonia.Controls;
using global::Avalonia.Controls.ApplicationLifetimes;
using global::Avalonia.Platform.Storage;
using global::Avalonia.Threading;

public class FileDialogService : IFileDialogService
{
    private const string DefaultFilter = "Text Files (*.txt)|*.txt";

    public string? OpenFile() => OpenFile(ClientFileSources.SkuaDIR, "All Files (*.*)|*.*");

    public string? OpenFile(string filters) => OpenFile(ClientFileSources.SkuaDIR, filters);

    public string? OpenFile(string initialDirectory, string filters)
    {
        return RunOnUiSync(() => OpenFileAsync(initialDirectory, filters));
    }

    private static async Task<string?> OpenFileAsync(string initialDirectory, string filters)
    {
        IStorageProvider? provider = GetStorageProvider();
        if (provider is null)
            return null;

        FilePickerOpenOptions options = new()
        {
            AllowMultiple = false,
            SuggestedStartLocation = await ResolveFolderAsync(provider, initialDirectory),
            // macOS Sequoia NSOpenPanel grays out unregistered extensions like .gbot whenever
            // allowedContentTypes is set; leave FileTypeFilter null so .cs and .gbot are both selectable.
            FileTypeFilter = OperatingSystem.IsMacOS() && filters.Contains(".gbot", StringComparison.OrdinalIgnoreCase)
                ? null
                : ParseFilters(filters)
        };

        IReadOnlyList<IStorageFile> files = await provider.OpenFilePickerAsync(options);
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public string? OpenFolder() => OpenFolder(ClientFileSources.SkuaDIR);

    public string? OpenFolder(string initialDirectory)
    {
        return RunOnUiSync(() => OpenFolderAsync(initialDirectory));
    }

    public Task<string?> OpenFolderAsync() => OpenFolderAsync(ClientFileSources.SkuaDIR);

    public async Task<string?> OpenFolderAsync(string initialDirectory)
    {
        IStorageProvider? provider = GetStorageProvider();
        if (provider is null)
            return null;

        FolderPickerOpenOptions options = new()
        {
            AllowMultiple = false,
            SuggestedStartLocation = await ResolveFolderAsync(provider, initialDirectory)
        };

        IReadOnlyList<IStorageFolder> folders = await provider.OpenFolderPickerAsync(options);
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public IEnumerable<string>? OpenText()
    {
        string? path = OpenFile(ClientFileSources.SkuaDIR, DefaultFilter);
        return string.IsNullOrWhiteSpace(path) || !File.Exists(path) ? null : File.ReadAllLines(path);
    }

    public string? Save() => Save(ClientFileSources.SkuaDIR, DefaultFilter);

    public string? Save(string filters) => Save(ClientFileSources.SkuaDIR, filters);

    public string? Save(string initialDirectory, string filters)
    {
        return RunOnUiSync(() => SaveAsync(initialDirectory, filters));
    }

    private static async Task<string?> SaveAsync(string initialDirectory, string filters)
    {
        IStorageProvider? provider = GetStorageProvider();
        if (provider is null)
            return null;

        FilePickerSaveOptions options = new()
        {
            SuggestedStartLocation = await ResolveFolderAsync(provider, initialDirectory),
            FileTypeChoices = ParseFilters(filters)
        };

        IStorageFile? file = await provider.SaveFilePickerAsync(options);
        return file?.TryGetLocalPath();
    }

    public void SaveText(string contents)
    {
        string? path = Save();
        if (!string.IsNullOrWhiteSpace(path))
            File.WriteAllText(path, contents);
    }

    public void SaveText(IEnumerable<string> contents)
    {
        string? path = Save();
        if (!string.IsNullOrWhiteSpace(path))
            File.WriteAllLines(path, contents);
    }

    private static T? RunOnUiSync<T>(Func<Task<T?>> asyncOp)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            DispatcherFrame frame = new();
            T? result = default;
            Exception? captured = null;

            async Task ExecuteAsync()
            {
                try
                {
                    result = await asyncOp();
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
                finally
                {
                    frame.Continue = false;
                }
            }

            _ = ExecuteAsync();
            Dispatcher.UIThread.PushFrame(frame);

            if (captured is not null)
                System.Diagnostics.Trace.WriteLine($"[FileDialogService] Dialog error: {captured}");

            return result;
        }

        return Dispatcher.UIThread.InvokeAsync(asyncOp).GetAwaiter().GetResult();
    }

    private static IStorageProvider? GetStorageProvider()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return null;

        Window? active = desktop.Windows.FirstOrDefault(w => w.IsActive)
            ?? desktop.MainWindow
            ?? desktop.Windows.FirstOrDefault();
        return active?.StorageProvider;
    }

    private static async Task<IStorageFolder?> ResolveFolderAsync(IStorageProvider provider, string initialDirectory)
    {
        if (string.IsNullOrWhiteSpace(initialDirectory) || !Directory.Exists(initialDirectory))
            return null;

        try
        {
            return await provider.TryGetFolderFromPathAsync(initialDirectory);
        }
        catch
        {
            return null;
        }
    }

    private static List<FilePickerFileType> ParseFilters(string filters)
    {
        string input = string.IsNullOrWhiteSpace(filters) ? DefaultFilter : filters;
        List<FilePickerFileType> results = new();
        string[] parts = input.Split('|', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            string label = parts[i].Trim();
            string[] patterns = parts[i + 1]
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (patterns.Length > 0)
            {
                FilePickerFileType ft = new(label) { Patterns = patterns };
                // macOS NSOpenPanel grays out custom extensions without a registered system UTType
                // (such as .gbot). Including public.item ensures custom extensions remain selectable.
                if (OperatingSystem.IsMacOS() && patterns.Any(p => p.EndsWith(".gbot", StringComparison.OrdinalIgnoreCase)))
                {
                    ft.AppleUniformTypeIdentifiers = new[] { "public.item" };
                }
                results.Add(ft);
            }
        }

        if (results.Count == 0)
            results.Add(new FilePickerFileType("All Files") { Patterns = new[] { "*.*" } });

        return results;
    }
}
#endif
