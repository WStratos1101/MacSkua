using Newtonsoft.Json;
using Skua.Core.Interfaces;

namespace Skua.Core.Flash;

/// <summary>
/// Reads a large game list (bank, inventory, quests) with stamp-based diffing when supported by Flash,
/// falling back cleanly to direct GetGameObject on older SWFs or Raw TCP.
/// </summary>
internal sealed class FlashListReader
{
    private sealed record Copy(string Stamp, string Json);

    private readonly string _path;
    private readonly string _kind;
    private Copy? _copy;
    private bool _stampUnsupported;

    public FlashListReader(string path, string kind)
    {
        _path = path;
        _kind = kind;
    }

    public string? ReadJson(IFlashUtil flash)
    {
        if (Volatile.Read(ref _stampUnsupported))
            return flash.GetGameObject(_path);

        Copy? copy = Volatile.Read(ref _copy);
        string? result;
        try
        {
            result = flash.Call("getListIfChanged", _path, _kind, copy?.Stamp ?? string.Empty);
        }
        catch (NotSupportedException)
        {
            Volatile.Write(ref _stampUnsupported, true);
            return flash.GetGameObject(_path);
        }
        if (result == "=" && copy is not null)
            return copy.Json;

        int split = result?.IndexOf('|') ?? -1;
        if (split <= 0)
            return flash.GetGameObject(_path);

        string json = result![(split + 1)..];
        Interlocked.CompareExchange(ref _copy, new Copy(result[..split], json), copy);
        return json;
    }

    public void Forget(string json)
    {
        Copy? copy = Volatile.Read(ref _copy);
        if (copy is not null && ReferenceEquals(copy.Json, json))
            Interlocked.CompareExchange(ref _copy, null, copy);
    }
}

internal sealed class FlashItemsReader<T> where T : class
{
    private sealed record Parsed(string Json, List<T> Items);

    private readonly FlashListReader _reader;
    private readonly Func<T, T> _clone;
    private volatile Parsed? _parsed;

    public FlashItemsReader(string path, Func<T, T> clone)
    {
        _reader = new(path, "items");
        _clone = clone;
    }

    public List<T>? Read(IFlashUtil flash)
    {
        string? json = _reader.ReadJson(flash);
        if (string.IsNullOrWhiteSpace(json) || json is "null" or "undefined")
            return null;

        Parsed? parsed = _parsed;
        if (parsed is null || !ReferenceEquals(parsed.Json, json))
        {
            List<T> parsedItems;
            try
            {
                parsedItems = JsonConvert.DeserializeObject<List<T>>(json) ?? new();
            }
            catch
            {
                _reader.Forget(json);
                throw;
            }
            _parsed = parsed = new(json, parsedItems);
        }

        List<T> items = new(parsed.Items.Count);
        foreach (T item in parsed.Items)
            items.Add(item is null ? item! : _clone(item));
        return items;
    }
}
