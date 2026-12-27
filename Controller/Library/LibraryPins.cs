namespace WiimControl;

sealed record LibraryPin(string ServerUdn, string ServerName, IReadOnlyList<(string Id, string Title)> Path)
{
    public string Title => Path[^1].Title;
    public string FolderId => Path[^1].Id;
}

sealed partial class WiimController
{
    private List<LibraryPin> _libraryPins = [];

    internal IReadOnlyList<LibraryPin> LibraryPins => _libraryPins;

    internal bool IsLibraryPinned(string serverUdn, string folderId) => _libraryPins.Any(p => p.ServerUdn == serverUdn && p.FolderId == folderId);

    internal void SetLibraryPin(LibraryPin pin, bool pinned)
    {
        _libraryPins.RemoveAll(p => p.ServerUdn == pin.ServerUdn && p.FolderId == pin.FolderId);
        if (pinned) _libraryPins.Add(pin);
        SaveConfig();
    }

    internal static string SerializeLibraryPins(IEnumerable<LibraryPin> pins) =>
        string.Join('\u0002', pins.Select(p => string.Join('\u0001',
            new[] { CleanField(p.ServerUdn), CleanField(p.ServerName) }.Concat(p.Path.SelectMany(f => new[] { CleanField(f.Id), CleanField(f.Title) })))));

    internal static List<LibraryPin> ParseLibraryPins(string value) =>
        value.Split('\u0002', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('\u0001'))
            .Where(parts => parts.Length >= 6 && parts.Length % 2 == 0 && parts[0].Length > 0)
            .Select(parts => new LibraryPin(parts[0], parts[1],
                [.. Enumerable.Range(0, (parts.Length - 2) / 2).Select(i => (parts[2 + i * 2], parts[3 + i * 2]))]))
            .ToList();
}
