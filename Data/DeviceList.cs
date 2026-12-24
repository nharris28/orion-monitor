namespace HwMonitor;

/// <summary>A card whose title is a device picker (GPU, storage, drive health). The form
/// uses this to remember each card's chosen device between launches.</summary>
internal interface IDeviceCard
{
    /// <summary>Key of the device on show. Before the hardware list has loaded this is the
    /// remembered choice, so saving early can never wipe it.</summary>
    string DeviceKey { get; }

    /// <summary>Sets the device to select when the hardware list loads.</summary>
    void PreferDevice(string? key);

    /// <summary>Raised when the user picks a different device.</summary>
    event Action? DeviceChanged;
}

/// <summary>
/// Shared list rules for the device pickers: the selected device is always first.
/// Promoting returns a NEW list instead of editing the old one, because the background
/// poll may be reading the current list at that moment.
/// </summary>
internal static class DeviceList
{
    /// <summary>Name first (stable), then an id that separates two identical models.</summary>
    internal static string Key(string? name, object? id) => $"{name}|{id}";

    /// <summary>What a picker shows for a device: the user's own name if they set one,
    /// otherwise the tidied hardware name.</summary>
    internal static string Label(string kind, string real, Func<string, string> tidy) =>
        Settings.Get(kind + "::" + real) is { Length: > 0 } renamed ? renamed : tidy(real);

    /// <summary>The list with the item at <paramref name="index"/> moved to the front.</summary>
    internal static List<T> Promote<T>(List<T> list, int index)
    {
        var result = new List<T>(list);
        if (index <= 0 || index >= result.Count) return result;
        var item = result[index];
        result.RemoveAt(index);
        result.Insert(0, item);
        return result;
    }

    /// <summary>The list with the remembered device first. Matches the exact key, then the
    /// name alone (ids can shift when hardware moves). An absent device changes nothing.</summary>
    internal static List<T> Promote<T>(List<T> list, string? key, Func<T, string> keyOf)
    {
        if (string.IsNullOrEmpty(key)) return list;
        int index = list.FindIndex(d => keyOf(d) == key);
        if (index < 0)
        {
            string name = key[..(key.LastIndexOf('|') + 1)];
            if (name.Length > 1) index = list.FindIndex(d => keyOf(d).StartsWith(name, StringComparison.Ordinal));
        }
        return Promote(list, index);
    }
}
