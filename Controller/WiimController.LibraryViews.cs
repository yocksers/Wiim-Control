using System.Collections.Concurrent;
using System.Globalization;

namespace WiimControl;

enum LibraryView { Folders, Albums, Artists, Genres, Tracks }

enum LibrarySort { Server, AToZ, ZToA }

sealed partial class WiimController
{
    internal const string LibraryViewPrefix = "\u0002view:";
    internal const string LibrarySortPrefix = "\u0003sort:";

    private LibrarySort _librarySort = LibrarySort.Server;
    private readonly ConcurrentDictionary<string, Task<string?>> _upnpSortCaps = new();
    private readonly ConcurrentDictionary<string, Task<bool?>> _upnpViews = new();

    internal LibrarySort LibrarySortOrder
    {
        get => _librarySort;
        set
        {
            if (_librarySort == value) return;
            _librarySort = value;
            SaveConfig();
        }
    }

    internal static readonly LibraryView[] LibraryViews = [LibraryView.Folders, LibraryView.Albums, LibraryView.Artists, LibraryView.Genres, LibraryView.Tracks];

    internal static string LibraryViewName(LibraryView view) => view.ToString();

    internal static bool IsLibraryView(string id) => id.StartsWith(LibraryViewPrefix, StringComparison.Ordinal);

    internal static string LibraryViewId(LibraryView view) => LibraryViewPrefix + view.ToString().ToLowerInvariant();

    internal static LibraryView? LibraryViewOf(string id) =>
        IsLibraryView(id) && Enum.TryParse<LibraryView>(id[LibraryViewPrefix.Length..], true, out var view) && view != LibraryView.Folders ? view : null;

    internal static string SortedLibraryId(LibrarySort sort, string id) =>
        sort == LibrarySort.Server ? id : $"{LibrarySortPrefix}{(sort == LibrarySort.AToZ ? "az" : "za")}:{id}";

    internal static (LibrarySort Sort, string Id) ParseSortedLibraryId(string id)
    {
        if (!id.StartsWith(LibrarySortPrefix, StringComparison.Ordinal)) return (LibrarySort.Server, id);
        string rest = id[LibrarySortPrefix.Length..];
        return rest.StartsWith("az:", StringComparison.Ordinal) ? (LibrarySort.AToZ, rest[3..])
            : rest.StartsWith("za:", StringComparison.Ordinal) ? (LibrarySort.ZToA, rest[3..])
            : (LibrarySort.Server, rest);
    }

    internal static List<MediaEntry> SortLibraryEntries(IEnumerable<MediaEntry> entries, LibrarySort sort, bool search)
    {
        var compare = StringComparer.Create(CultureInfo.CurrentCulture, true);
        int Title(MediaEntry a, MediaEntry b)
        {
            bool aEmpty = a.Title.Length == 0, bEmpty = b.Title.Length == 0;
            if (aEmpty || bEmpty) return aEmpty.CompareTo(bEmpty);
            int result = compare.Compare(SortTitle(a.Title), SortTitle(b.Title));
            if (result == 0) result = compare.Compare(a.Artist, b.Artist);
            return sort == LibrarySort.ZToA ? -result : result;
        }
        int Group(MediaEntry e) => search ? Array.IndexOf(LibrarySearchGroups, LibrarySearchGroup(e)) : e.IsContainer ? 0 : 1;
        var list = entries.ToList();
        var order = list.Select((e, i) => (Entry: e, Index: i)).ToList();
        order.Sort((a, b) =>
        {
            int result = Group(a.Entry).CompareTo(Group(b.Entry));
            if (result == 0) result = Title(a.Entry, b.Entry);
            return result != 0 ? result : a.Index.CompareTo(b.Index);
        });
        return order.Select(o => o.Entry).ToList();
    }

    private static string SortTitle(string title)
    {
        string trimmed = title.TrimStart();
        return trimmed.StartsWith("The ", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 4 ? trimmed[4..] : trimmed;
    }

    internal async Task<List<LibraryView>> LibraryViewsAsync(MediaServer server)
    {
        if (server.IsShare || server.IsRoon || server.UsbPending) return [];
        if (server.IsLyrion || server.IsEmbyJellyfin || server.IsPlex) return [.. LibraryViews];
        if (await UpnpSearchCapsAsync(server).ConfigureAwait(false) is not { Length: > 0 } caps || !Upnp.SearchesClass(caps)) return [];
        var task = _upnpViews.GetOrAdd(server.Udn, _ => UpnpAnswersViewsAsync(server));
        bool? answers = await task.ConfigureAwait(false);
        if (answers == null) _upnpViews.TryRemove(new KeyValuePair<string, Task<bool?>>(server.Udn, task));
        return answers == true ? [.. LibraryViews] : [];
    }

    private static async Task<bool?> UpnpAnswersViewsAsync(MediaServer server)
    {
        var albums = Upnp.SearchAsync(server, "upnp:class = \"object.container.album.musicAlbum\"", 0, 1);
        var tracks = Upnp.SearchAsync(server, "upnp:class derivedfrom \"object.item.audioItem\"", 0, 1);
        await Task.WhenAll(albums, tracks).ConfigureAwait(false);
        if (albums.Result == null && tracks.Result == null) return await Upnp.BrowseAsync(server, "0", 0, 1).ConfigureAwait(false) == null ? null : false;
        return albums.Result is { Total: > 0 } || tracks.Result is { Total: > 0 };
    }

    private async Task<string?> UpnpSortCapsAsync(MediaServer server)
    {
        var task = _upnpSortCaps.GetOrAdd(server.Udn, _ => Upnp.SortCapabilitiesAsync(server));
        string? caps = await task.ConfigureAwait(false);
        if (caps == null) _upnpSortCaps.TryRemove(new KeyValuePair<string, Task<string?>>(server.Udn, task));
        return caps;
    }

    internal async Task<BrowsePage?> BrowseLibraryViewAsync(MediaServer server, LibraryView view, int start, int count)
    {
        if (server.IsLyrion)
            return await Lms.BrowseAsync(server, view switch
            {
                LibraryView.Albums => "albums", LibraryView.Artists => "artists", LibraryView.Genres => "genres", _ => "tracks"
            }, start, count).ConfigureAwait(false);
        if (server.IsEmbyJellyfin) return await BrowseEmbyViewAsync(server, view, start, count).ConfigureAwait(false);
        if (server.IsPlex) return await BrowsePlexViewAsync(server, view, start, count).ConfigureAwait(false);
        string sort = await UpnpSortCapsAsync(server).ConfigureAwait(false) is { } caps && Upnp.SortsBy(caps, "dc:title") ? "+dc:title" : string.Empty;
        string criteria = view switch
        {
            LibraryView.Albums => "upnp:class = \"object.container.album.musicAlbum\"",
            LibraryView.Artists => "upnp:class = \"object.container.person.musicArtist\"",
            LibraryView.Genres => "upnp:class = \"object.container.genre.musicGenre\"",
            _ => "upnp:class derivedfrom \"object.item.audioItem\""
        };
        var page = await Upnp.SearchAsync(server, criteria, start, count, sort).ConfigureAwait(false);
        if (page == null && sort.Length > 0) page = await Upnp.SearchAsync(server, criteria, start, count).ConfigureAwait(false);
        if (page == null || view == LibraryView.Tracks) return page;
        return page with { Entries = page.Entries.Where(e => e.IsContainer).DistinctBy(e => (e.Title.ToUpperInvariant(), e.Artist.ToUpperInvariant())).ToList() };
    }

    private static async Task<BrowsePage?> ConcatLibraryPagesAsync(IReadOnlyList<string> ids, Func<string, int, int, Task<BrowsePage?>> browse, int start, int count)
    {
        if (ids.Count == 0) return new BrowsePage([], 0);
        if (ids.Count == 1) return await browse(ids[0], start, count).ConfigureAwait(false);
        var sizes = await Task.WhenAll(ids.Select(id => browse(id, 0, 1))).ConfigureAwait(false);
        if (sizes.All(s => s == null)) return null;
        int total = sizes.Sum(s => s?.Total ?? 0);
        var entries = new List<MediaEntry>();
        int offset = 0;
        for (int i = 0; i < ids.Count && entries.Count < count; i++)
        {
            int size = sizes[i]?.Total ?? 0;
            int from = Math.Max(0, start + entries.Count - offset);
            if (from < size)
            {
                var page = await browse(ids[i], from, Math.Min(count - entries.Count, size - from)).ConfigureAwait(false);
                if (page != null) entries.AddRange(page.Entries);
            }
            offset += size;
        }
        return new BrowsePage(entries, Math.Max(total, start + entries.Count));
    }
}
