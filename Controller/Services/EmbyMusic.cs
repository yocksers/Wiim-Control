using System.Globalization;
using System.Net;
using System.Text.Json;

namespace WiimControl;

sealed partial class WiimController
{
    private const string EmbyQueryPrefix = "query:";
    private const string EmbyMusicFields =
        "Fields=ChildCount,Container,AlbumArtist,AlbumArtists,Artists,ArtistItems,Album,AlbumId,AlbumPrimaryImageTag,ImageTags,RunTimeTicks,ProductionYear,PrimaryImageAspectRatio" +
        "&EnableImageTypes=Primary&ImageTypeLimit=1&EnableUserData=true";
    private const int EmbyShelfCount = 16, EmbyBrowseCount = 24, EmbySearchCount = 40, EmbyPopularTracks = 10, EmbyMixTracks = 100;

    private bool? _embyMusicEnabled;
    private string _embyMusicServer = string.Empty;

    internal bool EmbyMusicEnabled
    {
        get => _embyMusicEnabled ?? _embyServers.Count > 0;
        set
        {
            _embyMusicEnabled = value;
            SaveConfig();
            _settingsWindow?.OnEmbyMusicEnabledChanged();
        }
    }

    internal MediaServer? EmbyMusicServer => EmbyServers.FirstOrDefault(s => s.Udn == _embyMusicServer) ?? EmbyServers.FirstOrDefault();

    internal string EmbyMusicTitle => EmbyMusicServer is { } server ? EmbyProductOf(server.Udn) : "Emby / Jellyfin";

    internal void SetEmbyMusicServer(string udn)
    {
        if (udn == _embyMusicServer) return;
        _embyMusicServer = udn;
        SaveConfig();
    }

    private static string EmbyUser(EmbyServer s) => "/Users/" + Uri.EscapeDataString(s.UserId);

    private static string EmbyId(string id) => Uri.EscapeDataString(id);

    private static string EmbyAlbumTracks(EmbyServer s, string id) =>
        $"{EmbyUser(s)}/Items?ParentId={EmbyId(id)}&SortBy=ParentIndexNumber,IndexNumber,SortName";

    private static string EmbyArtistAlbums(EmbyServer s, string id) =>
        $"{EmbyUser(s)}/Items?IncludeItemTypes=MusicAlbum&Recursive=true&ArtistIds={EmbyId(id)}&SortBy=ProductionYear,SortName&SortOrder=Descending";

    private static string EmbyArtistTracks(EmbyServer s, string id) =>
        $"{EmbyUser(s)}/Items?IncludeItemTypes=Audio&Recursive=true&ArtistIds={EmbyId(id)}&SortBy=ProductionYear,Album,ParentIndexNumber,IndexNumber,SortName";

    private static string EmbyGenreAlbums(EmbyServer s, string id) =>
        $"{EmbyUser(s)}/Items?IncludeItemTypes=MusicAlbum&Recursive=true&GenreIds={EmbyId(id)}&SortBy=SortName";

    private static string EmbyGenreTracks(EmbyServer s, string id) =>
        $"{EmbyUser(s)}/Items?IncludeItemTypes=Audio&Recursive=true&GenreIds={EmbyId(id)}&SortBy=AlbumArtist,Album,ParentIndexNumber,IndexNumber,SortName";

    private static string EmbyMixOf(EmbyServer s, string id) =>
        $"/Items/{EmbyId(id)}/InstantMix?UserId={Uri.EscapeDataString(s.UserId)}";

    private static bool EmbyFavorite(JsonElement item) =>
        item.TryGetProperty("UserData", out var data) && data.ValueKind == JsonValueKind.Object &&
        data.TryGetProperty("IsFavorite", out var favorite) && favorite.ValueKind == JsonValueKind.True;

    private static (string Id, string Name) EmbyFirstArtist(JsonElement item)
    {
        foreach (string list in new[] { "AlbumArtists", "ArtistItems" })
            if (item.TryGetProperty(list, out var artists) && artists.ValueKind == JsonValueKind.Array &&
                artists.EnumerateArray().FirstOrDefault() is { ValueKind: JsonValueKind.Object } first && EmbyText(first, "Id") is { Length: > 0 } id)
                return (id, EmbyText(first, "Name") ?? string.Empty);
        return (string.Empty, EmbyText(item, "AlbumArtist") ?? string.Empty);
    }

    private MusicItem? EmbyMusicItemOf(EmbyServer s, JsonElement item)
    {
        if (EmbyText(item, "Id") is not { Length: > 0 } id) return null;
        string type = EmbyText(item, "Type") ?? string.Empty;
        string name = EmbyText(item, "Name") ?? string.Empty;
        string art = EmbyArtUrl(s, item, id);
        bool favorite = EmbyFavorite(item);
        string year = item.TryGetProperty("ProductionYear", out var y) && y.TryGetInt32(out int number) && number > 0
            ? number.ToString(CultureInfo.InvariantCulture)
            : string.Empty;
        var (artistId, artistName) = EmbyFirstArtist(item);
        switch (type)
        {
            case "Audio":
                if (EmbyEntry(s, item) is not { } track) return null;
                return new MusicItem("track", id, name, track.Artist, art, string.Empty, EmbyText(item, "AlbumId") ?? string.Empty, track.Album, artistId,
                    artistName.Length > 0 ? artistName : track.Artist, (int)track.Duration.TotalMilliseconds, track, favorite);
            case "MusicAlbum":
                return new MusicItem("album", id, name, string.Join(" • ", new[] { year, artistName }.Where(t => t.Length > 0)), art, EmbyAlbumTracks(s, id),
                    id, name, artistId, artistName, Favorite: favorite);
            case "MusicArtist":
                return new MusicItem("artist", id, name, "Artist", art, EmbyArtistAlbums(s, id), ArtistId: id, ArtistName: name, Favorite: favorite);
            case "Playlist":
                string count = item.TryGetProperty("ChildCount", out var c) && c.TryGetInt32(out int n) ? n == 1 ? "1 track" : $"{n} tracks" : "Playlist";
                return new MusicItem("playlist", id, name, count, art, $"{EmbyUser(s)}/Items?ParentId={EmbyId(id)}", Favorite: favorite);
            case "MusicGenre" or "Genre":
                return new MusicItem("genre", id, name, "Genre", art, EmbyGenreAlbums(s, id));
            default:
                return null;
        }
    }

    private async Task<JsonElement?> EmbyJsonAsync(EmbyServer s, string path, int count)
    {
        string url = s.Url + path + (path.Contains('?') ? "&" : "?") + EmbyMusicFields;
        if (count > 0 && !path.Contains("Limit=", StringComparison.Ordinal)) url += string.Create(CultureInfo.InvariantCulture, $"&Limit={count}");
        var (body, _) = await EmbySendAsync(EmbyRequest(HttpMethod.Get, url, s.Token)).ConfigureAwait(false);
        if (body == null) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.Clone();
        }
        catch (JsonException) { return null; }
    }

    private List<MusicItem> EmbyMusicItemsOf(EmbyServer s, JsonElement root)
    {
        var list = root.ValueKind == JsonValueKind.Array ? root
            : root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Items", out var items) && items.ValueKind == JsonValueKind.Array ? items
            : default;
        return list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Select(i => EmbyMusicItemOf(s, i)).OfType<MusicItem>().ToList() : [];
    }

    private async Task<List<MusicItem>?> EmbyListAsync(EmbyServer s, string path, int count) =>
        await EmbyJsonAsync(s, path, count).ConfigureAwait(false) is { } root ? EmbyMusicItemsOf(s, root) : null;

    private static MusicItem EmbyAll(string title, string path) => new("list", path, title, string.Empty, string.Empty, path);

    internal async Task<List<MusicShelf>?> EmbyHomeAsync(MediaServer server)
    {
        if (EmbyOf(server) is not { } s) return null;
        string user = EmbyUser(s), userId = Uri.EscapeDataString(s.UserId);
        string artists = $"/Artists/AlbumArtists?UserId={userId}&SortBy=SortName";
        string albums = $"{user}/Items?IncludeItemTypes=MusicAlbum&Recursive=true&SortBy=SortName";
        string genres = $"/MusicGenres?UserId={userId}&Recursive=true&SortBy=SortName";
        string playlists = $"{user}/Items?IncludeItemTypes=Playlist&Recursive=true&SortBy=SortName";
        var views = await EmbyMusicViewsAsync(s).ConfigureAwait(false);
        var shelves = new List<(string Title, string Path, int Count, bool All)>();
        if (views is { Count: > 0 })
            foreach (var (viewId, viewName) in views)
                shelves.Add((views.Count == 1 ? "Recently added" : $"Recently added · {viewName}", $"{user}/Items/Latest?ParentId={EmbyId(viewId)}", EmbyShelfCount, false));
        else shelves.Add(("Recently added", $"{user}/Items/Latest?IncludeItemTypes=Audio", EmbyShelfCount, false));
        shelves.AddRange(
        [
            ("Recently played", $"{user}/Items?IncludeItemTypes=Audio&Recursive=true&Filters=IsPlayed&SortBy=DatePlayed&SortOrder=Descending", 50, false),
            ("Favourite artists", $"/Artists?UserId={userId}&IsFavorite=true&SortBy=SortName", EmbyBrowseCount, true),
            ("Favourite albums", $"{user}/Items?IncludeItemTypes=MusicAlbum&Recursive=true&Filters=IsFavorite&SortBy=SortName", EmbyBrowseCount, true),
            ("Favourite tracks", $"{user}/Items?IncludeItemTypes=Audio&Recursive=true&Filters=IsFavorite&SortBy=AlbumArtist,Album,ParentIndexNumber,IndexNumber", 12, true),
            ("Most played", $"{user}/Items?IncludeItemTypes=Audio&Recursive=true&Filters=IsPlayed&SortBy=PlayCount,DatePlayed&SortOrder=Descending", 12, false),
            ("Playlists", playlists, EmbyBrowseCount, true),
            ("Artists", artists, EmbyBrowseCount, true),
            ("Albums", albums, EmbyBrowseCount, true),
            ("Genres", genres, EmbyBrowseCount, true)
        ]);
        var lists = await Task.WhenAll(shelves.Select(x => EmbyListAsync(s, x.Path, x.Count))).ConfigureAwait(false);
        if (lists.All(l => l == null)) return null;
        var result = new List<MusicShelf>();
        for (int i = 0; i < shelves.Count; i++)
        {
            if (shelves[i].Title == "Recently played")
            {
                if (lists[i] is { Count: > 0 } played && await EmbyRecentAlbumsAsync(s, played).ConfigureAwait(false) is { Count: > 0 } tiles)
                    result.Insert(0, new MusicShelf("Recently played", "album", tiles, Tiles: true));
                continue;
            }
            if (lists[i] is not { Count: > 0 } found) continue;
            var items = shelves[i].Title == "Playlists" ? found.Where(t => t.Kind == "playlist").ToList() : found;
            if (items.Count == 0) continue;
            string kind = items.All(t => t.Kind == "track") ? "track" : items[0].Kind;
            var all = shelves[i].All && items.Count >= shelves[i].Count ? EmbyAll(shelves[i].Title, shelves[i].Path) : null;
            result.Add(new MusicShelf(shelves[i].Title, kind, items.DistinctBy(t => t.Id).ToList(), all));
        }
        return result;
    }

    private async Task<List<MusicItem>?> EmbyRecentAlbumsAsync(EmbyServer s, List<MusicItem> played)
    {
        var order = played.Where(t => t.AlbumId.Length > 0).Select(t => t.AlbumId).Distinct().Take(MusicRecentTiles).ToList();
        if (order.Count == 0) return null;
        var albums = await EmbyListAsync(s, $"{EmbyUser(s)}/Items?Ids={string.Join(',', order.Select(EmbyId))}", order.Count).ConfigureAwait(false);
        if (albums == null) return null;
        return order.Select(id => albums.FirstOrDefault(a => a.Id == id)).OfType<MusicItem>().ToList();
    }

    private async Task<List<(string Id, string Name)>?> EmbyMusicViewsAsync(EmbyServer s)
    {
        if (await EmbyJsonAsync(s, $"{EmbyUser(s)}/Views", 0).ConfigureAwait(false) is not { } root ||
            !root.TryGetProperty("Items", out var items) || items.ValueKind != JsonValueKind.Array) return null;
        return items.EnumerateArray()
            .Where(v => EmbyText(v, "CollectionType") == "music" && EmbyText(v, "Id") is { Length: > 0 })
            .Select(v => (EmbyText(v, "Id")!, EmbyText(v, "Name") ?? "Music"))
            .ToList();
    }

    internal async Task<List<MusicShelf>?> EmbySearchAsync(MediaServer server, string query)
    {
        if (EmbyOf(server) is not { } s) return null;
        string term = Uri.EscapeDataString(query);
        var itemsTask = EmbyListAsync(s, $"{EmbyUser(s)}/Items?SearchTerm={term}&IncludeItemTypes=MusicAlbum,Audio,Playlist&Recursive=true", EmbySearchCount);
        var artistsTask = EmbyListAsync(s, $"/Artists?UserId={Uri.EscapeDataString(s.UserId)}&SearchTerm={term}&SortBy=SortName", EmbyBrowseCount);
        await Task.WhenAll(itemsTask, artistsTask).ConfigureAwait(false);
        if (itemsTask.Result == null && artistsTask.Result == null) return null;
        var found = (artistsTask.Result ?? []).Concat(itemsTask.Result ?? []).DistinctBy(i => i.Id).ToList();
        var shelves = new List<MusicShelf>();
        foreach (var (kind, title) in new[] { ("artist", "Artists"), ("album", "Albums"), ("track", "Tracks"), ("playlist", "Playlists") })
            if (found.Where(i => i.Kind == kind).ToList() is { Count: > 0 } items) shelves.Add(new MusicShelf(title, kind, items));
        return shelves;
    }

    internal async Task<MusicDetail?> EmbyDetailAsync(MediaServer server, MusicItem item)
    {
        if (EmbyOf(server) is not { } s) return null;
        if (item.Kind is not ("artist" or "album" or "genre"))
        {
            if (await EmbyListAsync(s, item.Key, EmbyCountFor(item)).ConfigureAwait(false) is not { } list) return null;
            var tracks = list.Where(e => e.Kind == "track").ToList();
            var others = list.Where(e => e.Kind != "track").ToList();
            return new MusicDetail(item, tracks.Count > 0 ? PlexLength(tracks) : string.Empty, string.Empty, tracks,
                others.Count > 0 ? [new MusicShelf(string.Empty, others[0].Kind, others)] : []);
        }
        var metaTask = EmbyJsonAsync(s, $"{EmbyUser(s)}/Items/{EmbyId(item.Id)}", 0);
        var childrenTask = EmbyListAsync(s, item.Key, MaxQueueTracks);
        var similarTask = item.Kind == "genre" ? Task.FromResult<List<MusicItem>?>(null)
            : EmbyListAsync(s, $"/Items/{EmbyId(item.Id)}/Similar?UserId={Uri.EscapeDataString(s.UserId)}", EmbyShelfCount);
        var popularTask = item.Kind == "artist"
            ? EmbyListAsync(s, $"{EmbyUser(s)}/Items?IncludeItemTypes=Audio&Recursive=true&ArtistIds={EmbyId(item.Id)}&SortBy=PlayCount,SortName&SortOrder=Descending",
                EmbyPopularTracks)
            : Task.FromResult<List<MusicItem>?>(null);
        await Task.WhenAll(metaTask, childrenTask, similarTask, popularTask).ConfigureAwait(false);
        if (childrenTask.Result is not { } children) return null;
        var meta = metaTask.Result ?? default;
        var shown = meta.ValueKind == JsonValueKind.Object && EmbyMusicItemOf(s, meta) is { } fresh ? fresh with { Key = item.Key } : item;
        string summary = EmbyText(meta, "Overview") ?? string.Empty;
        string genres = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("Genres", out var g) && g.ValueKind == JsonValueKind.Array
            ? string.Join(", ", g.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()).Take(3))
            : string.Empty;
        var similar = (similarTask.Result ?? []).Where(i => i.Id != shown.Id).ToList();
        if (item.Kind == "genre")
            return new MusicDetail(shown, children.Count == 1 ? "1 album" : $"{children.Count} albums", summary, [],
                children.Count > 0 ? [new MusicShelf("Albums", "album", children)] : []);
        if (item.Kind == "album")
        {
            var tracks = children.Where(c => c.Kind == "track").ToList();
            if (shown.ImageUrl.Length == 0 && tracks.FirstOrDefault(t => t.ImageUrl.Length > 0) is { } pictured) shown = shown with { ImageUrl = pictured.ImageUrl };
            string year = shown.Subtitle.Split(" • ")[0];
            string info = string.Join(" • ", new[] { shown.ArtistName, year.Length == 4 ? year : string.Empty, tracks.Count > 0 ? PlexLength(tracks) : string.Empty, genres }
                .Where(t => t.Length > 0));
            var shelves = new List<MusicShelf>();
            if (shown.ArtistId.Length > 0 && await EmbyListAsync(s, EmbyArtistAlbums(s, shown.ArtistId), EmbyShelfCount).ConfigureAwait(false) is { } more &&
                more.Where(a => a.Id != shown.Id).ToList() is { Count: > 0 } others)
                shelves.Add(new MusicShelf($"More by {shown.ArtistName}", "album", others));
            if (similar.Count > 0) shelves.Add(new MusicShelf("More like this", similar[0].Kind, similar));
            return new MusicDetail(shown, info, summary, tracks, shelves);
        }
        var artistShelves = new List<MusicShelf>();
        if (children.Count > 0) artistShelves.Add(new MusicShelf("Albums", "album", children));
        if (similar.Count > 0) artistShelves.Add(new MusicShelf("Similar artists", similar[0].Kind, similar));
        return new MusicDetail(shown, genres, summary, popularTask.Result ?? [], artistShelves);
    }

    private static int EmbyCountFor(MusicItem item) => item.Kind == "mix" ? EmbyMixTracks : MaxQueueTracks;

    private static string EmbyPlayKey(EmbyServer s, MusicItem item) => item.Kind switch
    {
        "artist" => EmbyArtistTracks(s, item.Id),
        "genre" => EmbyGenreTracks(s, item.Id),
        _ => item.Key
    };

    internal string EmbyPlayId(MediaServer server, MusicItem item) =>
        EmbyOf(server) is { } s ? EmbyQueryPrefix + EmbyPlayKey(s, item) : EmbyQueryPrefix + item.Key;

    internal async Task<List<MediaEntry>?> EmbyTracksAsync(MediaServer server, MusicItem item)
    {
        if (EmbyOf(server) is not { } s || await EmbyJsonAsync(s, EmbyPlayKey(s, item), EmbyCountFor(item)).ConfigureAwait(false) is not { } root) return null;
        return EmbyMusicItemsOf(s, root).Select(i => i.Track).OfType<MediaEntry>().ToList();
    }

    internal MusicItem? EmbyInstantMix(MediaServer server, MusicItem item)
    {
        if (EmbyOf(server) is not { } s || item.Kind == "mix") return null;
        return new MusicItem("mix", "mix:" + item.Id, $"{item.Name} mix", "Instant Mix", item.ImageUrl, EmbyMixOf(s, item.Id));
    }

    internal MusicItem EmbyAlbumOf(MediaServer server, MusicItem track) =>
        EmbyOf(server) is { } s
            ? new MusicItem("album", track.AlbumId, track.Album, track.ArtistName, track.ImageUrl, EmbyAlbumTracks(s, track.AlbumId), track.AlbumId, track.Album,
                track.ArtistId, track.ArtistName)
            : track;

    internal MusicItem EmbyArtistOf(MediaServer server, string id, string name) =>
        EmbyOf(server) is { } s
            ? new MusicItem("artist", id, name, "Artist", string.Empty, EmbyArtistAlbums(s, id), ArtistId: id, ArtistName: name)
            : new MusicItem("artist", id, name, "Artist", string.Empty, string.Empty);

    internal async Task<bool> SetEmbyFavoriteAsync(MediaServer server, MusicItem item, bool favorite)
    {
        if (EmbyOf(server) is not { } s) return false;
        var method = favorite ? HttpMethod.Post : HttpMethod.Delete;
        var (body, status) = await EmbySendAsync(EmbyRequest(method, $"{s.Url}{EmbyUser(s)}/FavoriteItems/{EmbyId(item.Id)}", s.Token)).ConfigureAwait(false);
        if (body != null) return true;
        if (status is not (HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)) return false;
        (body, _) = await EmbySendAsync(EmbyRequest(method, $"{s.Url}/UserFavoriteItems/{EmbyId(item.Id)}?userId={Uri.EscapeDataString(s.UserId)}", s.Token))
            .ConfigureAwait(false);
        return body != null;
    }
}
