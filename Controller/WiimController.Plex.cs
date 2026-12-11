using System.Globalization;
using System.Net;
using System.Text.Json;

namespace WiimControl;

sealed record PlexServer(string Name, string Url, string ServerId, string Token, string AccountToken);

sealed record PlexSignIn(List<PlexServer> Servers, string? Problem);

sealed partial class WiimController
{
    private const string PlexTv = "https://plex.tv/api/v2";
    private const string PlexRootId = "0";
    private const string PlexPlaylistsId = "playlists";
    private const string PlexSectionPrefix = "section:";
    private const string PlexAlbumsPrefix = "albums:";
    private const string PlexArtistsPrefix = "artists:";
    private const string PlexFoldersPrefix = "folders:";
    private const string PlexAlbumPrefix = "album:";
    private const string PlexArtistPrefix = "artist:";
    private const string PlexPlaylistPrefix = "playlist:";
    private const string PlexFolderPrefix = "folder:";
    private const string PlexTracksPrefix = "tracks:";
    private const string PlexGenresPrefix = "genres:";
    private const string PlexGenrePrefix = "genre:";
    private const int PlexArtSize = 600;
    private static readonly TimeSpan PlexPinPoll = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PlexPinWait = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PlexConnectionTest = TimeSpan.FromSeconds(4);

    private static readonly Dictionary<string, string> PlexFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        ["flac"] = "FLAC", ["mp3"] = "MP3", ["wav"] = "WAV", ["aif"] = "AIFF", ["aiff"] = "AIFF", ["dsf"] = "DSD", ["dff"] = "DSD",
        ["ogg"] = "Vorbis", ["opus"] = "Opus", ["ape"] = "APE", ["wma"] = "WMA", ["aac"] = "AAC", ["wv"] = "WavPack"
    };

    private List<PlexServer> _plexServers = [];
    private string _plexClientId = string.Empty;

    internal IEnumerable<MediaServer> PlexServers => _plexServers.Select(s => new MediaServer(s.Name, PlexUdn(s), s.Url, string.Empty, IsPlex: true));

    private static string PlexUdn(PlexServer s) => $"plex:{s.ServerId}".ToLowerInvariant();

    private PlexServer? PlexOf(MediaServer server) => _plexServers.FirstOrDefault(s => PlexUdn(s) == server.Udn);

    private string PlexClientId
    {
        get
        {
            if (_plexClientId.Length > 0) return _plexClientId;
            _plexClientId = Guid.NewGuid().ToString("N");
            SaveConfig();
            return _plexClientId;
        }
    }

    private HttpRequestMessage PlexRequest(HttpMethod method, string url, string? token)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.TryAddWithoutValidation("X-Plex-Product", "Wiim Control");
        request.Headers.TryAddWithoutValidation("X-Plex-Version", AppVersion);
        request.Headers.TryAddWithoutValidation("X-Plex-Client-Identifier", PlexClientId);
        request.Headers.TryAddWithoutValidation("X-Plex-Device-Name", Environment.MachineName);
        request.Headers.TryAddWithoutValidation("X-Plex-Platform", OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux");
        if (token is { Length: > 0 }) request.Headers.TryAddWithoutValidation("X-Plex-Token", token);
        request.Headers.Accept.ParseAdd("application/json");
        return request;
    }

    private async Task<(string? Body, HttpStatusCode? Status)> PlexSendAsync(HttpRequestMessage request, CancellationToken cancel = default)
    {
        try
        {
            using var response = await MusicServerHttpFor(request.RequestUri!.ToString()).SendAsync(request, cancel).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return (null, response.StatusCode);
            return (await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false), response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException ||
                                   (ex is TaskCanceledException && !cancel.IsCancellationRequested)) { return (null, null); }
        finally { request.Dispose(); }
    }

    internal async Task<PlexSignIn> SignInPlexAsync(CancellationToken cancel)
    {
        var (pinBody, _) = await PlexSendAsync(PlexRequest(HttpMethod.Post, PlexTv + "/pins?strong=true", null), cancel).ConfigureAwait(false);
        if (pinBody == null || ParsePlexPin(pinBody) is not var (pinId, code)) return new PlexSignIn([], "plex.tv couldn't be reached. Check the internet connection and try again.");
        OpenUrl(PlexAuthUrl(PlexClientId, code));
        string? accountToken = null;
        var until = DateTime.UtcNow + PlexPinWait;
        while (accountToken == null && DateTime.UtcNow < until)
        {
            await Task.Delay(PlexPinPoll, cancel).ConfigureAwait(false);
            var (body, _) = await PlexSendAsync(PlexRequest(HttpMethod.Get, $"{PlexTv}/pins/{pinId}", null), cancel).ConfigureAwait(false);
            if (body != null) accountToken = ParsePlexPinToken(body);
        }
        if (accountToken == null) return new PlexSignIn([], "The Plex sign-in wasn't finished in time. Click Sign in with Plex to try again.");
        var servers = await FindPlexServersAsync(accountToken, cancel).ConfigureAwait(false);
        if (servers == null) return new PlexSignIn([], "plex.tv didn't list your servers. Try again in a moment.");
        if (servers.Count == 0)
            return new PlexSignIn([], "No Plex Media Server with a music library could be reached from this computer. Check that the server is running and on the same network.");
        return new PlexSignIn(servers, null);
    }

    internal static string PlexAuthUrl(string clientId, string code) =>
        "https://app.plex.tv/auth#?clientID=" + Uri.EscapeDataString(clientId) + "&code=" + Uri.EscapeDataString(code) +
        "&context%5Bdevice%5D%5Bproduct%5D=" + Uri.EscapeDataString("Wiim Control");

    internal static (long Id, string Code)? ParsePlexPin(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out var id) || !id.TryGetInt64(out long pin)) return null;
            return PlexText(root, "code") is { Length: > 0 } code ? (pin, code) : null;
        }
        catch (JsonException) { return null; }
    }

    internal static string? ParsePlexPinToken(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return PlexText(doc.RootElement, "authToken") is { Length: > 0 } token ? token : null;
        }
        catch (JsonException) { return null; }
    }

    internal sealed record PlexResource(string Name, string ServerId, string Token, List<string> Addresses);

    internal static List<PlexResource> ParsePlexResources(string body)
    {
        var found = new List<PlexResource>();
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return found;
            foreach (var resource in doc.RootElement.EnumerateArray())
            {
                if (!(PlexText(resource, "provides") ?? string.Empty).Split(',').Contains("server")) continue;
                if (PlexText(resource, "clientIdentifier") is not { Length: > 0 } id) continue;
                var connections = resource.TryGetProperty("connections", out var list) && list.ValueKind == JsonValueKind.Array
                    ? list.EnumerateArray().Where(c => !PlexFlag(c, "relay")).ToList()
                    : [];
                var addresses = new List<string>();
                foreach (var c in connections.Where(c => PlexFlag(c, "local")))
                    if (PlexText(c, "address") is { Length: > 0 } address && !PlexFlag(c, "IPv6") && c.TryGetProperty("port", out var p) && p.TryGetInt32(out int port))
                        addresses.Add(string.Create(CultureInfo.InvariantCulture, $"http://{address}:{port}"));
                foreach (var c in connections.OrderBy(c => PlexFlag(c, "local") ? 0 : 1))
                    if (PlexText(c, "uri") is { Length: > 0 } uri) addresses.Add(uri.TrimEnd('/'));
                found.Add(new PlexResource(PlexText(resource, "name") ?? "Plex", id, PlexText(resource, "accessToken") ?? string.Empty,
                    addresses.Distinct(StringComparer.OrdinalIgnoreCase).ToList()));
            }
        }
        catch (JsonException) { }
        return found;
    }

    private async Task<List<PlexServer>?> FindPlexServersAsync(string accountToken, CancellationToken cancel = default)
    {
        var (body, status) = await PlexSendAsync(PlexRequest(HttpMethod.Get, PlexTv + "/resources?includeHttps=1&includeRelay=0", accountToken), cancel)
            .ConfigureAwait(false);
        if (body == null) return status is HttpStatusCode.Unauthorized ? [] : null;
        var servers = await Task.WhenAll(ParsePlexResources(body).Select(async r =>
        {
            string token = r.Token.Length > 0 ? r.Token : accountToken;
            if (await FirstPlexAddressAsync(r.Addresses, token, cancel).ConfigureAwait(false) is not { } url) return null;
            var candidate = new PlexServer($"Plex · {r.Name}", url, r.ServerId, token, accountToken);
            return (await PlexMusicSectionsAsync(candidate).ConfigureAwait(false))?.Count > 0 ? candidate : null;
        })).ConfigureAwait(false);
        return servers.OfType<PlexServer>().ToList();
    }

    private async Task<string?> FirstPlexAddressAsync(List<string> addresses, string token, CancellationToken cancel)
    {
        foreach (string url in addresses)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(PlexConnectionTest);
            try
            {
                var (body, _) = await PlexSendAsync(PlexRequest(HttpMethod.Get, url + "/library/sections", token), timeout.Token).ConfigureAwait(false);
                if (body != null) return url;
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
        }
        return null;
    }

    internal List<MediaServer> AddPlexServers(List<PlexServer> servers)
    {
        foreach (var server in servers)
        {
            _plexServers.RemoveAll(s => PlexUdn(s) == PlexUdn(server));
            _plexServers.Add(server);
        }
        SaveConfig();
        var udns = servers.Select(PlexUdn).ToHashSet();
        return PlexServers.Where(s => udns.Contains(s.Udn)).ToList();
    }

    internal void RemovePlexServer(MediaServer server)
    {
        _plexServers.RemoveAll(s => PlexUdn(s) == server.Udn);
        SecretStore.Forget(server.Udn);
        SecretStore.Forget(PlexAccountId(server.Udn));
        SaveConfig();
    }

    internal async Task<bool> PlexServerAnswersAsync(MediaServer server) =>
        PlexOf(server) is { } s && (await PlexSendAsync(PlexRequest(HttpMethod.Get, s.Url + "/identity", s.Token)).ConfigureAwait(false)).Body != null;

    internal async Task<bool> ReconnectPlexAsync(MediaServer server)
    {
        if (PlexOf(server) is not { } s || s.AccountToken.Length == 0) return false;
        var (body, _) = await PlexSendAsync(PlexRequest(HttpMethod.Get, PlexTv + "/resources?includeHttps=1&includeRelay=0", s.AccountToken)).ConfigureAwait(false);
        if (body == null || ParsePlexResources(body).FirstOrDefault(r => r.ServerId.Equals(s.ServerId, StringComparison.OrdinalIgnoreCase)) is not { } resource) return false;
        string token = resource.Token.Length > 0 ? resource.Token : s.AccountToken;
        if (await FirstPlexAddressAsync(resource.Addresses, token, CancellationToken.None).ConfigureAwait(false) is not { } url) return false;
        if (url == s.Url && token == s.Token) return false;
        int index = _plexServers.FindIndex(p => PlexUdn(p) == server.Udn);
        if (index < 0) return false;
        _plexServers[index] = s with { Url = url, Token = token };
        SaveConfig();
        return true;
    }

    private async Task<JsonElement?> PlexGetAsync(PlexServer s, string query, int start = 0, int count = 0)
    {
        string url = s.Url + query;
        if (count > 0)
            url += (query.Contains('?') ? "&" : "?") + string.Create(CultureInfo.InvariantCulture, $"X-Plex-Container-Start={start}&X-Plex-Container-Size={count}");
        var (body, _) = await PlexSendAsync(PlexRequest(HttpMethod.Get, url, s.Token)).ConfigureAwait(false);
        if (body == null) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("MediaContainer", out var container) && container.ValueKind == JsonValueKind.Object ? container.Clone() : null;
        }
        catch (JsonException) { return null; }
    }

    private static IEnumerable<JsonElement> PlexItems(JsonElement container) =>
        new[] { "Directory", "Metadata" }
            .Where(name => container.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array)
            .SelectMany(name => container.GetProperty(name).EnumerateArray());

    private async Task<List<(string Key, string Title)>?> PlexMusicSectionsAsync(PlexServer s)
    {
        if (await PlexGetAsync(s, "/library/sections").ConfigureAwait(false) is not { } container) return null;
        return PlexItems(container)
            .Where(d => PlexText(d, "type") == "artist" && PlexText(d, "key") is { Length: > 0 })
            .Select(d => (PlexText(d, "key")!, PlexText(d, "title") ?? "Music"))
            .ToList();
    }

    internal async Task<BrowsePage?> BrowsePlexAsync(MediaServer server, string id, int start, int count)
    {
        if (PlexOf(server) is not { } s) return null;
        if (id == PlexRootId || id.StartsWith(PlexSectionPrefix, StringComparison.Ordinal))
        {
            var sections = await PlexMusicSectionsAsync(s).ConfigureAwait(false);
            if (sections == null) return null;
            List<MediaEntry> folders;
            if (id.StartsWith(PlexSectionPrefix, StringComparison.Ordinal)) folders = PlexSectionFolders(id[PlexSectionPrefix.Length..], false);
            else if (sections.Count == 1) folders = PlexSectionFolders(sections[0].Key, true);
            else
            {
                folders = sections.Select(x => PlexFolder(PlexSectionPrefix + x.Key, x.Title)).ToList();
                folders.Add(PlexFolder(PlexPlaylistsId, "Playlists"));
            }
            return new BrowsePage(folders.Skip(start).Take(count).ToList(), folders.Count);
        }
        string Tail(string prefix) => Uri.EscapeDataString(id[prefix.Length..]);
        if (id.StartsWith(PlexGenresPrefix, StringComparison.Ordinal)) return await PlexGenresAsync(s, id[PlexGenresPrefix.Length..], start, count).ConfigureAwait(false);
        string? query = id switch
        {
            PlexPlaylistsId => "/playlists?playlistType=audio",
            _ when id.StartsWith(PlexTracksPrefix, StringComparison.Ordinal) => $"/library/sections/{Tail(PlexTracksPrefix)}/all?type=10&sort=titleSort",
            _ when id.StartsWith(PlexGenrePrefix, StringComparison.Ordinal) && id[PlexGenrePrefix.Length..].Split('/') is [{ Length: > 0 } section, { Length: > 0 } genre] =>
                $"/library/sections/{Uri.EscapeDataString(section)}/all?type=9&genre={Uri.EscapeDataString(genre)}&sort=titleSort",
            _ when id.StartsWith(PlexAlbumsPrefix, StringComparison.Ordinal) => $"/library/sections/{Tail(PlexAlbumsPrefix)}/all?type=9&sort=titleSort",
            _ when id.StartsWith(PlexArtistsPrefix, StringComparison.Ordinal) => $"/library/sections/{Tail(PlexArtistsPrefix)}/all?type=8&sort=titleSort",
            _ when id.StartsWith(PlexFoldersPrefix, StringComparison.Ordinal) => $"/library/sections/{Tail(PlexFoldersPrefix)}/folder",
            _ when id.StartsWith(PlexArtistPrefix, StringComparison.Ordinal) => $"/library/metadata/{Tail(PlexArtistPrefix)}/children",
            _ when id.StartsWith(PlexAlbumPrefix, StringComparison.Ordinal) => $"/library/metadata/{Tail(PlexAlbumPrefix)}/children",
            _ when id.StartsWith(PlexPlaylistPrefix, StringComparison.Ordinal) => $"/playlists/{Tail(PlexPlaylistPrefix)}/items",
            _ when id.StartsWith(PlexFolderPrefix, StringComparison.Ordinal) && id[PlexFolderPrefix.Length..].StartsWith('/') => id[PlexFolderPrefix.Length..],
            _ => null
        };
        if (query == null) return null;
        return await FetchPlexPageAsync(s, query, start, count).ConfigureAwait(false);
    }

    private async Task<BrowsePage?> PlexGenresAsync(PlexServer s, string section, int start, int count)
    {
        if (await PlexGetAsync(s, $"/library/sections/{Uri.EscapeDataString(section)}/genre?type=9", start, count).ConfigureAwait(false) is not { } container) return null;
        var entries = new List<MediaEntry>();
        foreach (var item in PlexItems(container))
        {
            string key = PlexText(item, "key") ?? string.Empty;
            int at = key.IndexOf("genre=", StringComparison.Ordinal);
            string genre = at >= 0 ? key[(at + 6)..].Split('&')[0] : key;
            if (genre.Length == 0 || genre.Contains('/')) continue;
            entries.Add(new MediaEntry($"{PlexGenrePrefix}{section}/{Uri.UnescapeDataString(genre)}", PlexText(item, "title") ?? genre, true, null,
                "object.container.genre.musicGenre", string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, TimeSpan.Zero));
        }
        int total = PlexNumber(container, "totalSize") ?? PlexNumber(container, "size") ?? entries.Count;
        return new BrowsePage(entries, Math.Max(total, start + entries.Count));
    }

    private async Task<BrowsePage?> BrowsePlexViewAsync(MediaServer server, LibraryView view, int start, int count)
    {
        if (PlexOf(server) is not { } s || await PlexMusicSectionsAsync(s).ConfigureAwait(false) is not { } sections) return null;
        string prefix = view switch
        {
            LibraryView.Albums => PlexAlbumsPrefix, LibraryView.Artists => PlexArtistsPrefix, LibraryView.Genres => PlexGenresPrefix, _ => PlexTracksPrefix
        };
        return await ConcatLibraryPagesAsync(sections.Select(x => prefix + x.Key).ToList(), (id, from, size) => BrowsePlexAsync(server, id, from, size), start, count)
            .ConfigureAwait(false);
    }

    private static List<MediaEntry> PlexSectionFolders(string key, bool withPlaylists)
    {
        var folders = new List<MediaEntry> { PlexFolder(PlexAlbumsPrefix + key, "Albums"), PlexFolder(PlexArtistsPrefix + key, "Artists") };
        if (withPlaylists) folders.Add(PlexFolder(PlexPlaylistsId, "Playlists"));
        folders.Add(PlexFolder(PlexFoldersPrefix + key, "Folders"));
        return folders;
    }

    private async Task<BrowsePage?> FetchPlexPageAsync(PlexServer s, string query, int start, int count)
    {
        if (await PlexGetAsync(s, query, start, count).ConfigureAwait(false) is not { } container) return null;
        var entries = PlexItems(container).Select(item => PlexEntry(s, item)).OfType<MediaEntry>().ToList();
        int total = PlexNumber(container, "totalSize") ?? PlexNumber(container, "size") ?? entries.Count;
        return new BrowsePage(entries, Math.Max(total, start + entries.Count));
    }

    internal async Task<List<MediaEntry>?> SearchPlexAsync(MediaServer server, string query, int? year)
    {
        if (PlexOf(server) is not { } s) return null;
        var sections = await PlexMusicSectionsAsync(s).ConfigureAwait(false);
        if (sections == null) return null;
        string term = Uri.EscapeDataString(query);
        var queries = new List<(string Query, int Limit)>();
        foreach (var (key, _) in sections)
        {
            string all = $"/library/sections/{Uri.EscapeDataString(key)}/all?sort=titleSort&type=";
            queries.Add((all + $"8&title={term}", SearchArtistLimit));
            if (year is int y) queries.Add((all + string.Create(CultureInfo.InvariantCulture, $"9&year={y}"), SearchAlbumLimit));
            queries.Add((all + $"9&title={term}", SearchAlbumLimit));
            queries.Add((all + $"10&title={term}", SearchTrackLimit));
        }
        var pages = await Task.WhenAll(queries.Select(q => FetchPlexPageAsync(s, q.Query, 0, q.Limit))).ConfigureAwait(false);
        var playlists = await FetchPlexPageAsync(s, "/playlists?playlistType=audio", 0, SearchPlaylistLimit * 4).ConfigureAwait(false);
        if (pages.All(p => p == null) && playlists == null) return null;
        var found = pages.OfType<BrowsePage>().SelectMany(p => p.Entries).ToList();
        if (playlists != null)
            found.AddRange(playlists.Entries.Where(e => e.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)).Take(SearchPlaylistLimit));
        return found.DistinctBy(e => e.Id).ToList();
    }

    private static MediaEntry PlexFolder(string id, string title) =>
        new(id, title, true, null, "object.container", string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, TimeSpan.Zero);

    private static string? PlexText(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number => value.GetRawText(),
                _ => null
            }
            : null;

    private static int? PlexNumber(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int number) ? number : null;

    private static bool PlexFlag(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        (value.ValueKind == JsonValueKind.True || (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) && n != 0) ||
         (value.ValueKind == JsonValueKind.String && value.GetString() is "1" or "true"));

    internal static MediaEntry? PlexEntry(PlexServer s, JsonElement item)
    {
        string type = PlexText(item, "type") ?? string.Empty;
        string title = PlexText(item, "title") ?? string.Empty;
        string key = PlexText(item, "key") ?? string.Empty;
        string? ratingKey = PlexText(item, "ratingKey");
        if (type == "track")
        {
            if (ratingKey is not { Length: > 0 }) return null;
            var media = item.TryGetProperty("Media", out var m) && m.ValueKind == JsonValueKind.Array ? m.EnumerateArray().FirstOrDefault() : default;
            var part = media.ValueKind == JsonValueKind.Object && media.TryGetProperty("Part", out var p) && p.ValueKind == JsonValueKind.Array
                ? p.EnumerateArray().FirstOrDefault()
                : default;
            if (PlexText(part, "key") is not { Length: > 0 } partKey) return null;
            string container = PlexText(part, "container") ?? PlexText(media, "container") ?? string.Empty;
            string mime = EmbyDirectTypes.TryGetValue(container, out var known) ? known : container switch
            {
                "ogg" => "audio/ogg", "opus" => "audio/ogg", "dsf" => "audio/x-dsf", "dff" => "audio/x-dff", "wv" => "audio/x-wavpack", _ => "audio/mpeg"
            };
            string artist = PlexText(item, "originalTitle") is { Length: > 0 } trackArtist ? trackArtist : PlexText(item, "grandparentTitle") ?? string.Empty;
            var duration = PlexNumber(item, "duration") is int ms ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;
            string thumb = PlexText(item, "parentThumb") ?? PlexText(item, "thumb") ?? PlexText(item, "grandparentThumb") ?? string.Empty;
            return new MediaEntry(ratingKey, title, false, null, "object.item.audioItem.musicTrack", artist, PlexText(item, "parentTitle") ?? string.Empty,
                PlexArtUrl(s, thumb), PlexStreamUrl(s, partKey), $"http-get:*:{mime}:*", duration);
        }
        if (type is "album" or "artist" or "playlist" && ratingKey is { Length: > 0 })
        {
            var (prefix, cls) = type switch
            {
                "album" => (PlexAlbumPrefix, "object.container.album.musicAlbum"),
                "artist" => (PlexArtistPrefix, "object.container.person.musicArtist"),
                _ => (PlexPlaylistPrefix, "object.container.playlistContainer")
            };
            if (type == "playlist" && PlexText(item, "playlistType") is { } kind && kind != "audio") return null;
            int? children = type == "artist" ? null : PlexNumber(item, "leafCount");
            string thumb = PlexText(item, type == "playlist" ? "composite" : "thumb") ?? PlexText(item, "thumb") ?? string.Empty;
            return new MediaEntry(prefix + ratingKey, title, true, children, cls, type == "album" ? PlexText(item, "parentTitle") ?? string.Empty : string.Empty,
                string.Empty, PlexArtUrl(s, thumb), string.Empty, string.Empty, TimeSpan.Zero);
        }
        if (key.Contains("/folder", StringComparison.Ordinal) && key.StartsWith('/'))
            return new MediaEntry(PlexFolderPrefix + key, title, true, null, "object.container.storageFolder", string.Empty, string.Empty, string.Empty,
                string.Empty, string.Empty, TimeSpan.Zero);
        return null;
    }

    internal static string PlexStreamUrl(PlexServer s, string partKey) =>
        s.Url + partKey + (partKey.Contains('?') ? "&" : "?") + "X-Plex-Token=" + Uri.EscapeDataString(s.Token);

    internal static string PlexArtUrl(PlexServer s, string thumb) =>
        thumb.Length == 0 ? string.Empty
            : string.Create(CultureInfo.InvariantCulture,
                $"{s.Url}/photo/:/transcode?width={PlexArtSize}&height={PlexArtSize}&minSize=1&upscale=1&url={Uri.EscapeDataString(thumb)}&X-Plex-Token={Uri.EscapeDataString(s.Token)}");

    private string LibraryFormatOf(string trackUri) => EmbyFormatOf(trackUri) is { Length: > 0 } format ? format : PlexFormatOf(trackUri);

    private string PlexFormatOf(string trackUri)
    {
        foreach (var s in _plexServers.ToList())
            if (PlexFormatOf(trackUri, s.Url) is { } format) return format;
        return string.Empty;
    }

    internal static string? PlexFormatOf(string trackUri, string serverUrl)
    {
        string prefix = serverUrl + "/library/parts/";
        if (!trackUri.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        string path = trackUri[prefix.Length..].Split('?')[0];
        string extension = Path.GetExtension(Uri.UnescapeDataString(path)).TrimStart('.');
        return PlexFormats.GetValueOrDefault(extension, string.Empty);
    }

    private static string PlexAccountId(string udn) => udn + ":account";

    private string SerializePlexServers() =>
        JsonSerializer.Serialize(_plexServers.Select(s => s with
        {
            Token = SecretStore.Protect(s.Token, PlexUdn(s), "Wiim Control Plex access"),
            AccountToken = SecretStore.Protect(s.AccountToken, PlexAccountId(PlexUdn(s)), "Wiim Control Plex account")
        }).ToList());

    internal static List<PlexServer> ParsePlexServers(string value)
    {
        try
        {
            return JsonSerializer.Deserialize<List<PlexServer?>>(value)?
                .OfType<PlexServer>()
                .Where(s => s.Url is { Length: > 0 } && s.ServerId is { Length: > 0 })
                .Select(s => s with
                {
                    Name = s.Name ?? s.Url,
                    Token = SecretStore.IsSealed(s.Token ?? string.Empty) ? SecretStore.Unprotect(s.Token!) : s.Token ?? string.Empty,
                    AccountToken = SecretStore.IsSealed(s.AccountToken ?? string.Empty) ? SecretStore.Unprotect(s.AccountToken!) : s.AccountToken ?? string.Empty
                })
                .ToList() ?? [];
        }
        catch (JsonException) { return []; }
    }
}
