using System.Globalization;
using System.Text.Json;

namespace WiimControl;

sealed record MusicItem(string Kind, string Id, string Name, string Subtitle, string ImageUrl, string Key,
    string AlbumId = "", string Album = "", string ArtistId = "", string ArtistName = "", int DurationMs = 0, MediaEntry? Track = null, bool Favorite = false);

sealed record MusicShelf(string Title, string Kind, List<MusicItem> Items, MusicItem? All = null, bool Tiles = false);

sealed record MusicDetail(MusicItem Item, string Info, string Summary, List<MusicItem> Tracks, List<MusicShelf> Shelves);

sealed partial class WiimController
{
    internal const int MusicRecentTiles = 8;
    private const int PlexHubCount = 12, PlexPopularTracks = 10, PlexSearchCount = 20, PlexPlaylistsShown = 50;
    private static readonly string[] PlexSearchOrder = ["artist", "album", "track", "playlist"];

    private bool? _plexEnabled;
    private string _plexServer = string.Empty;

    internal bool PlexEnabled
    {
        get => _plexEnabled ?? _plexServers.Count > 0;
        set
        {
            _plexEnabled = value;
            SaveConfig();
            _settingsWindow?.OnPlexEnabledChanged();
        }
    }

    internal MediaServer? PlexMusicServer => PlexServers.FirstOrDefault(s => s.Udn == _plexServer) ?? PlexServers.FirstOrDefault();

    internal void SetPlexServer(string udn)
    {
        if (udn == _plexServer) return;
        _plexServer = udn;
        SaveConfig();
    }

    internal void SignOutPlex()
    {
        foreach (var server in PlexServers.ToList()) RemovePlexServer(server);
        _plexServer = string.Empty;
        SaveConfig();
    }

    internal static string PlexPlayKey(MusicItem item) => item.Kind == "artist" ? $"/library/metadata/{item.Id}/allLeaves" : item.Key;

    internal static string PlexPlayId(MusicItem item) => item.Kind switch
    {
        "album" => PlexAlbumPrefix + item.Id,
        "playlist" => PlexPlaylistPrefix + item.Id,
        _ => PlexFolderPrefix + PlexPlayKey(item)
    };

    internal static MusicItem PlexAlbumOf(MusicItem track) =>
        new("album", track.AlbumId, track.Album, track.ArtistName, track.ImageUrl, $"/library/metadata/{track.AlbumId}/children", track.AlbumId, track.Album,
            track.ArtistId, track.ArtistName);

    internal static MusicItem PlexArtistOf(string id, string name) => new("artist", id, name, "Artist", string.Empty, $"/library/metadata/{id}/children", ArtistId: id, ArtistName: name);

    private static string PlexYear(JsonElement item) => PlexNumber(item, "year") is int y and > 0 ? y.ToString(CultureInfo.InvariantCulture) : string.Empty;

    private static MusicItem? PlexItemOf(PlexServer s, JsonElement item)
    {
        string type = PlexText(item, "type") ?? string.Empty;
        string id = PlexText(item, "ratingKey") ?? string.Empty;
        string title = PlexText(item, "title") ?? string.Empty;
        string key = PlexText(item, "key") ?? string.Empty;
        string Art(params string[] names) => PlexArtUrl(s, names.Select(n => PlexText(item, n)).FirstOrDefault(t => t is { Length: > 0 }) ?? string.Empty);
        switch (type)
        {
            case "track":
                if (PlexEntry(s, item) is not { } track) return null;
                return new MusicItem("track", id, title, track.Artist, track.ArtUrl, key, PlexText(item, "parentRatingKey") ?? string.Empty,
                    PlexText(item, "parentTitle") ?? string.Empty, PlexText(item, "grandparentRatingKey") ?? string.Empty,
                    PlexText(item, "grandparentTitle") ?? string.Empty, PlexNumber(item, "duration") ?? 0, track);
            case "album":
                if (id.Length == 0) return null;
                string artist = PlexText(item, "parentTitle") ?? string.Empty;
                return new MusicItem("album", id, title, string.Join(" • ", new[] { PlexYear(item), artist }.Where(t => t.Length > 0)), Art("thumb"),
                    $"/library/metadata/{id}/children", id, title, PlexText(item, "parentRatingKey") ?? string.Empty, artist);
            case "artist":
                return id.Length == 0 ? null : PlexArtistOf(id, title) with { ImageUrl = Art("thumb") };
            case "playlist":
                if (id.Length == 0 || (PlexText(item, "playlistType") is { } kind && kind != "audio")) return null;
                string count = PlexNumber(item, "leafCount") is int n ? n == 1 ? "1 track" : $"{n} tracks" : "Playlist";
                return new MusicItem("playlist", id, title, count, Art("composite", "thumb"), $"/playlists/{id}/items");
            default:
                if (!key.StartsWith('/') || title.Length == 0) return null;
                return new MusicItem("mix", id.Length > 0 ? id : key, title, PlexText(item, "summary") is { Length: > 0 } summary ? summary : "Mix",
                    Art("composite", "thumb", "art"), key);
        }
    }

    private static List<MusicItem> PlexItemsOf(PlexServer s, JsonElement container) =>
        PlexItems(container).Select(i => PlexItemOf(s, i)).OfType<MusicItem>().ToList();

    private static List<MusicShelf> PlexHubsOf(PlexServer s, JsonElement container)
    {
        var hubs = new List<MusicShelf>();
        if (!container.TryGetProperty("Hub", out var list) || list.ValueKind != JsonValueKind.Array) return hubs;
        foreach (var hub in list.EnumerateArray())
        {
            var items = PlexItemsOf(s, hub).DistinctBy(i => (i.Kind, i.Id)).ToList();
            if (items.Count == 0) continue;
            string kind = items.All(i => i.Kind == "track") ? "track" : items[0].Kind;
            string title = PlexText(hub, "title") ?? string.Empty;
            var all = PlexFlag(hub, "more") && PlexText(hub, "key") is { } key && key.StartsWith('/') ? new MusicItem("mix", key, title, string.Empty, string.Empty, key) : null;
            hubs.Add(new MusicShelf(title, kind, items, all));
        }
        return hubs;
    }

    private static string PlexTags(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var tags) && tags.ValueKind == JsonValueKind.Array
            ? string.Join(", ", tags.EnumerateArray().Select(t => PlexText(t, "tag")).OfType<string>().Where(t => t.Length > 0).Take(3))
            : string.Empty;

    internal static string PlexLength(IEnumerable<MusicItem> tracks)
    {
        var list = tracks.ToList();
        var total = TimeSpan.FromMilliseconds(list.Sum(t => (long)t.DurationMs));
        string count = list.Count == 1 ? "1 track" : $"{list.Count} tracks";
        if (total <= TimeSpan.Zero) return count;
        string length = total.TotalHours >= 1 ? $"{(int)total.TotalHours} hr {total.Minutes} min" : $"{Math.Max(1, (int)total.TotalMinutes)} min";
        return $"{count}, {length}";
    }

    internal async Task<List<MusicShelf>?> PlexHomeAsync(MediaServer server)
    {
        if (PlexOf(server) is not { } s || await PlexMusicSectionsAsync(s).ConfigureAwait(false) is not { } sections) return null;
        var hubTasks = sections.Select(x => PlexGetAsync(s,
            string.Create(CultureInfo.InvariantCulture, $"/hubs/sections/{Uri.EscapeDataString(x.Key)}?count={PlexHubCount}&includeLibraryPlaylists=1&includeStations=1"))).ToList();
        var playlistsTask = PlexGetAsync(s, "/playlists?playlistType=audio", 0, PlexPlaylistsShown);
        await Task.WhenAll(hubTasks.Append(playlistsTask)).ConfigureAwait(false);
        var hubs = new List<MusicShelf>();
        for (int i = 0; i < sections.Count; i++)
        {
            if (hubTasks[i].Result is not { } container) continue;
            foreach (var hub in PlexHubsOf(s, container))
                hubs.Add(sections.Count > 1 ? hub with { Title = $"{hub.Title} · {sections[i].Title}" } : hub);
        }
        if (playlistsTask.Result is { } playlists && !hubs.Any(h => h.Kind == "playlist") && PlexItemsOf(s, playlists) is { Count: > 0 } lists)
            hubs.Add(new MusicShelf("Playlists", "playlist", lists));
        if (hubs.Count == 0 && hubTasks.All(t => t.Result == null) && playlistsTask.Result == null) return null;
        var recent = hubs.Where(h => h.Kind != "track" && h.Title.StartsWith("Recently Played", StringComparison.OrdinalIgnoreCase)).ToList();
        return recent.Select(h => h with { Items = h.Items.Take(MusicRecentTiles).ToList(), Tiles = true }).Concat(hubs.Except(recent)).ToList();
    }

    internal async Task<List<MusicShelf>?> PlexSearchAsync(MediaServer server, string query)
    {
        if (PlexOf(server) is not { } s) return null;
        if (await PlexGetAsync(s, string.Create(CultureInfo.InvariantCulture, $"/hubs/search?query={Uri.EscapeDataString(query)}&limit={PlexSearchCount}"))
                .ConfigureAwait(false) is not { } container) return null;
        return PlexHubsOf(s, container)
            .Select(h => h with { Items = h.Items.Where(i => PlexSearchOrder.Contains(i.Kind)).ToList() })
            .Where(h => h.Items.Count > 0)
            .Select(h => h with { Kind = h.Items.All(i => i.Kind == "track") ? "track" : h.Items[0].Kind })
            .OrderBy(h => Array.IndexOf(PlexSearchOrder, h.Kind))
            .ToList();
    }

    internal async Task<List<MediaEntry>?> PlexTracksAsync(MediaServer server, MusicItem item)
    {
        if (PlexOf(server) is not { } s || await PlexGetAsync(s, PlexPlayKey(item), 0, MaxQueueTracks).ConfigureAwait(false) is not { } container) return null;
        return PlexItems(container).Select(i => PlexEntry(s, i)).OfType<MediaEntry>().Where(e => e.IsAudio).ToList();
    }

    internal async Task<MusicDetail?> PlexDetailAsync(MediaServer server, MusicItem item)
    {
        if (PlexOf(server) is not { } s) return null;
        if (item.Kind is not ("artist" or "album"))
        {
            if (await PlexGetAsync(s, item.Key, 0, MaxQueueTracks).ConfigureAwait(false) is not { } list) return null;
            var entries = PlexItemsOf(s, list);
            var tracks = entries.Where(e => e.Kind == "track").ToList();
            var others = entries.Where(e => e.Kind != "track").ToList();
            return new MusicDetail(item, tracks.Count > 0 ? PlexLength(tracks) : string.Empty, PlexText(list, "summary") ?? string.Empty, tracks,
                others.Count > 0 ? [new MusicShelf(tracks.Count > 0 ? "More" : string.Empty, others[0].Kind, others)] : []);
        }
        string id = Uri.EscapeDataString(item.Id);
        var metaTask = PlexGetAsync(s, $"/library/metadata/{id}");
        var childrenTask = PlexGetAsync(s, item.Key, 0, MaxQueueTracks);
        var relatedTask = PlexGetAsync(s, string.Create(CultureInfo.InvariantCulture, $"/hubs/metadata/{id}?count={PlexHubCount}"));
        await Task.WhenAll(metaTask, childrenTask, relatedTask).ConfigureAwait(false);
        if (childrenTask.Result is not { } children) return null;
        var meta = metaTask.Result is { } m ? PlexItems(m).FirstOrDefault() : default;
        var shown = meta.ValueKind == JsonValueKind.Object && PlexItemOf(s, meta) is { } fresh ? fresh : item;
        string summary = PlexText(meta, "summary") ?? string.Empty;
        string genres = PlexTags(meta, "Genre");
        var kids = PlexItemsOf(s, children);
        var related = relatedTask.Result is { } r ? PlexHubsOf(s, r).Where(h => h.Kind != "track").ToList() : [];
        if (item.Kind == "album")
        {
            var tracks = kids.Where(k => k.Kind == "track").ToList();
            string info = string.Join(" • ", new[] { shown.ArtistName, PlexYear(meta), tracks.Count > 0 ? PlexLength(tracks) : string.Empty, genres }.Where(t => t.Length > 0));
            return new MusicDetail(shown, info, summary, tracks, related.Where(h => h.Items.Any(i => i.Id != shown.Id)).ToList());
        }
        var albums = kids.Where(k => k.Kind == "album").ToList();
        var hubs = new List<MusicShelf>();
        if (albums.Count > 0) hubs.Add(new MusicShelf("Albums", "album", albums));
        var known = albums.Select(a => a.Id).ToHashSet();
        hubs.AddRange(related.Where(h => !h.Items.All(i => known.Contains(i.Id))));
        var popular = await PlexPopularTracksAsync(s, meta, item.Id).ConfigureAwait(false);
        return new MusicDetail(shown, genres, summary, popular, hubs);
    }

    private async Task<List<MusicItem>> PlexPopularTracksAsync(PlexServer s, JsonElement meta, string artistId)
    {
        string section = PlexText(meta, "librarySectionID") ?? string.Empty;
        if (section.Length == 0) return [];
        string all = $"/library/sections/{Uri.EscapeDataString(section)}/all?type=10&artist.id={Uri.EscapeDataString(artistId)}&sort=";
        foreach (string sort in new[] { "ratingCount:desc,viewCount:desc&group=title", "viewCount:desc" })
            if (await PlexGetAsync(s, all + sort, 0, PlexPopularTracks).ConfigureAwait(false) is { } list)
                return PlexItemsOf(s, list).Where(i => i.Kind == "track").ToList();
        return [];
    }
}
