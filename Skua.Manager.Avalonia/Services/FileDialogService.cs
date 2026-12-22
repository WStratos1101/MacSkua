using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Skua.Core.Interfaces;
using Skua.Core.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Skua.Manager.Avalonia.Services;

public class FileDialogService : IFileDialogService
{
    private const string DefaultFilter = "Text Files (*.txt)|*.txt";

    public string? OpenFile() => OpenFile(ClientFileSources.SkuaDIR, string.Empty);

    public string? OpenFile(string filters) => OpenFile(ClientFileSources.SkuaDIR, filters);

    public string? OpenFile(string initialDirectory, string filters)
    {
        return RunOnUiSync(() => OpenFileAsync(initialDirectory, filters));
    }

    private static async Task<string?> OpenFileAsync(string initialDirectory, string filters)
    {
        IStorageProvider? provider = GetStorageProvider();
        if (provider == null)
            return null;

        FilePickerOpenOptions options = new()
        {
            AllowMultiple = false,
            SuggestedStartLocation = await ResolveFolderAsync(provider, initialDirectory),
            FileTypeFilter = ParseFilters(filters)
        };

        IReadOnlyList<IStorageFile> files = await provider.OpenFilePickerAsync(options);
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public string? OpenFolder() => OpenFolder(ClientFileSources.SkuaDIR);

    public string? OpenFolder(string initialDirectory)
        => RunOnUiSync(() => OpenFolderAsync(initialDirectory));

    public Task<string?> OpenFolderAsync() => OpenFolderAsync(ClientFileSources.SkuaDIR);

    public async Task<string?> OpenFolderAsync(string initialDirectory)
    {
        IStorageProvider? provider = GetStorageProvider();
        if (provider == null)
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
        return string.IsNullOrWhiteSpace(path) ? null : File.ReadAllLines(path);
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
        if (provider == null)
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
            async Task ExecuteAsync()
            {
                try { result = await asyncOp(); }
                catch { }
                finally { frame.Continue = false; }
            }
            _ = ExecuteAsync();
            Dispatcher.UIThread.PushFrame(frame);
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
        List<FilePickerFileType> results = [];
        string[] parts = input.Split('|', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            string label = parts[i];
            string[] patterns = parts[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            results.Add(new FilePickerFileType(label) { Patterns = patterns });
        }
        if (results.Count == 0)
            results.Add(new FilePickerFileType("All files") { Patterns = ["*.*"] });
        return results;
    }
}
