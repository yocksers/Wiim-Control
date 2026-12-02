using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace WiimControl;

sealed record DeezerItem(string Kind, string Id, string Name, string Subtitle, string ImageUrl, string LargeImageUrl = "", int DurationMs = 0,
    bool Explicit = false, string Album = "", string AlbumId = "", string ArtistId = "", string ArtistName = "", int Count = 0);

sealed record DeezerList(List<DeezerItem> Items, string? Next);

sealed record DeezerDetail(DeezerItem Item, List<DeezerItem> Tracks, List<DeezerItem> Albums, List<DeezerItem> Related, string Info);

sealed record DeezerHome(List<DeezerItem> Tracks, List<DeezerItem> Releases, List<DeezerItem> Albums, List<DeezerItem> Playlists, List<DeezerItem> Artists);

sealed partial class WiimController
{
    private const string DeezerApi = "https://api.deezer.com";
    private const string DeezerSource = "Deezer2";
    internal const int DeezerPageSize = 25;
    private const int DeezerMostTracks = 100;
    private static readonly HttpClient DeezerHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    private bool _deezerEnabled;

    internal bool DeezerEnabled
    {
        get => _deezerEnabled;
        set
        {
            _deezerEnabled = value;
            SaveConfig();
            _settingsWindow?.OnDeezerEnabledChanged();
        }
    }

    internal static string DeezerLink(DeezerItem item) => $"https://www.deezer.com/{item.Kind}/{item.Id}";

    private static async Task<JsonElement?> DeezerGetAsync(string pathOrUrl)
    {
        string url = pathOrUrl.StartsWith("https://", StringComparison.Ordinal) ? pathOrUrl : DeezerApi + pathOrUrl;
        if (!url.StartsWith(DeezerApi + "/", StringComparison.Ordinal)) return null;
        try
        {
            using var response = await DeezerHttp.GetAsync(url).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out _)) return null;
            return doc.RootElement.Clone();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }

    private static int DeezerNumber(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long n)
            ? (int)Math.Min(n, int.MaxValue) : 0;

    private static string DeezerId(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty("id", out var id)
            ? id.ValueKind == JsonValueKind.Number ? id.GetRawText() : id.GetString() ?? string.Empty
            : string.Empty;

    internal static DeezerItem? ParseDeezerItem(JsonElement e, DeezerItem? album = null)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        string id = DeezerId(e);
        if (id.Length == 0) return null;
        string kind = SpotifyText(e, "type");
        var artist = SpotifyObject(e, "artist");
        string artistId = DeezerId(artist), artistName = SpotifyText(artist, "name");
        switch (kind)
        {
            case "track":
                var a = SpotifyObject(e, "album");
                string title = SpotifyText(e, "title");
                return new DeezerItem(kind, id, title, artistName,
                    album?.ImageUrl ?? SpotifyText(a, "cover_medium"), album?.LargeImageUrl ?? SpotifyText(a, "cover_xl"),
                    DeezerNumber(e, "duration") * 1000, SpotifyObject(e, "explicit_lyrics").ValueKind == JsonValueKind.True,
                    album?.Name ?? SpotifyText(a, "title"), album?.Id ?? DeezerId(a), artistId, artistName);
            case "album":
                string year = SpotifyText(e, "release_date") is { Length: >= 4 } date ? date[..4] : string.Empty;
                return new DeezerItem(kind, id, SpotifyText(e, "title"), string.Join(" • ", new[] { year, artistName }.Where(s => s.Length > 0)),
                    SpotifyText(e, "cover_medium"), SpotifyText(e, "cover_xl"), DeezerNumber(e, "duration") * 1000,
                    SpotifyObject(e, "explicit_lyrics").ValueKind == JsonValueKind.True, ArtistId: artistId, ArtistName: artistName,
                    Count: DeezerNumber(e, "nb_tracks"));
            case "artist":
                return new DeezerItem(kind, id, SpotifyText(e, "name"), "Artist", SpotifyText(e, "picture_medium"), SpotifyText(e, "picture_xl"));
            case "playlist":
                int count = DeezerNumber(e, "nb_tracks");
                string owner = SpotifyText(SpotifyObject(e, "user"), "name") is { Length: > 0 } user ? user : SpotifyText(SpotifyObject(e, "creator"), "name");
                string subtitle = string.Join(" • ", new[] { owner.Length > 0 ? $"By {owner}" : "Playlist", count > 0 ? Songs(count) : string.Empty }.Where(s => s.Length > 0));
                return new DeezerItem(kind, id, SpotifyText(e, "title"), subtitle, SpotifyText(e, "picture_medium"), SpotifyText(e, "picture_xl"), Count: count);
            default:
                return null;
        }
    }

    private static List<DeezerItem> DeezerItems(JsonElement? json, DeezerItem? album = null) =>
        json is { } j ? SpotifyArray(j, "data").Select(e => ParseDeezerItem(e, album)).OfType<DeezerItem>().ToList() : [];

    private static string? DeezerNext(JsonElement? json) => json is { } j && SpotifyText(j, "next") is { Length: > 0 } next ? next : null;

    internal async Task<DeezerHome?> DeezerHomeAsync()
    {
        var chart = DeezerGetAsync("/chart/0?limit=12");
        var releases = DeezerGetAsync("/editorial/0/releases?limit=12");
        await Task.WhenAll(chart, releases).ConfigureAwait(false);
        if (chart.Result is not { } c && releases.Result == null) return null;
        JsonElement? Part(string name) => chart.Result is { } j && SpotifyObject(j, name) is { ValueKind: JsonValueKind.Object } part ? part : null;
        return new DeezerHome(DeezerItems(Part("tracks")), DeezerItems(releases.Result), DeezerItems(Part("albums")), DeezerItems(Part("playlists")),
            DeezerItems(Part("artists")));
    }

    internal async Task<Dictionary<string, DeezerList>?> DeezerSearchAsync(string query)
    {
        string q = Uri.EscapeDataString(query);
        var kinds = new[] { "track", "album", "artist", "playlist" };
        var calls = kinds.ToDictionary(k => k, k => DeezerGetAsync($"/search/{k}?q={q}&limit={DeezerPageSize}"));
        await Task.WhenAll(calls.Values).ConfigureAwait(false);
        if (calls.Values.All(c => c.Result == null)) return null;
        return kinds.ToDictionary(k => k, k => new DeezerList(DeezerItems(calls[k].Result), DeezerNext(calls[k].Result)));
    }

    internal static async Task<DeezerList?> DeezerMoreAsync(string next)
    {
        if (await DeezerGetAsync(next).ConfigureAwait(false) is not { } json) return null;
        return new DeezerList(DeezerItems(json), DeezerNext(json));
    }

    internal async Task<DeezerDetail?> DeezerDetailAsync(DeezerItem item) => item.Kind switch
    {
        "album" => await DeezerAlbumAsync(item.Id).ConfigureAwait(false),
        "playlist" => await DeezerPlaylistAsync(item.Id).ConfigureAwait(false),
        "artist" => await DeezerArtistAsync(item).ConfigureAwait(false),
        _ => null
    };

    private async Task<DeezerDetail?> DeezerAlbumAsync(string id)
    {
        var album = DeezerGetAsync($"/album/{Uri.EscapeDataString(id)}");
        var tracks = DeezerGetAsync($"/album/{Uri.EscapeDataString(id)}/tracks?limit=500");
        await Task.WhenAll(album, tracks).ConfigureAwait(false);
        if (album.Result is not { } json || ParseDeezerItem(json) is not { } shown) return null;
        var list = DeezerItems(tracks.Result, shown);
        if (list.Count == 0) list = DeezerItems(SpotifyObject(json, "tracks"), shown);
        var related = shown.ArtistId.Length > 0 ? await DeezerGetAsync($"/artist/{Uri.EscapeDataString(shown.ArtistId)}/albums?limit=13").ConfigureAwait(false) : null;
        string year = shown.Subtitle.Length >= 4 && char.IsDigit(shown.Subtitle[0]) ? shown.Subtitle[..4] : string.Empty;
        string info = string.Join(" • ", new[] { shown.ArtistName, year, Songs(list.Count) }.Where(s => s.Length > 0));
        return new DeezerDetail(shown, list, [], DeezerItems(related).Where(a => a.Id != shown.Id).Take(12).ToList(), info);
    }

    private async Task<DeezerDetail?> DeezerPlaylistAsync(string id)
    {
        var playlist = DeezerGetAsync($"/playlist/{Uri.EscapeDataString(id)}");
        var tracks = DeezerGetAsync($"/playlist/{Uri.EscapeDataString(id)}/tracks?limit={DeezerMostTracks}");
        await Task.WhenAll(playlist, tracks).ConfigureAwait(false);
        if (playlist.Result is not { } json || ParseDeezerItem(json) is not { } shown) return null;
        var list = DeezerItems(tracks.Result);
        int total = Math.Max(shown.Count, list.Count);
        return new DeezerDetail(shown, list, [], [], total > list.Count ? $"{Songs(total)} • the first {list.Count} are shown" : Songs(total));
    }

    private async Task<DeezerDetail?> DeezerArtistAsync(DeezerItem item)
    {
        string id = Uri.EscapeDataString(item.Id);
        var artist = DeezerGetAsync($"/artist/{id}");
        var top = DeezerGetAsync($"/artist/{id}/top?limit=10");
        var albums = DeezerGetAsync($"/artist/{id}/albums?limit=50");
        var related = DeezerGetAsync($"/artist/{id}/related?limit=12");
        await Task.WhenAll(artist, top, albums, related).ConfigureAwait(false);
        if (artist.Result == null && top.Result == null && albums.Result == null) return null;
        var shown = artist.Result is { } a && ParseDeezerItem(a) is { } parsed ? parsed : item;
        int fans = artist.Result is { } j ? DeezerNumber(j, "nb_fan") : 0;
        string info = fans > 0 ? $"{fans.ToString("N0", CultureInfo.CurrentCulture)} fans" : "Artist";
        return new DeezerDetail(shown, DeezerItems(top.Result), DeezerItems(albums.Result), DeezerItems(related.Result), info);
    }

    internal async Task<int> DeezerAlbumPositionAsync(DeezerItem track)
    {
        if (track.AlbumId.Length == 0) return 0;
        var tracks = DeezerItems(await DeezerGetAsync($"/album/{Uri.EscapeDataString(track.AlbumId)}/tracks?limit=500").ConfigureAwait(false));
        return Math.Max(0, tracks.FindIndex(t => t.Id == track.Id));
    }

    private async Task<(string BaseUrl, string User)?> DeezerAccountAsync(string ip)
    {
        var response = await QueueCallAsync(ip, "GetUserInfo", ("AccountSource", DeezerSource)).ConfigureAwait(false);
        if (response == null) return null;
        try
        {
            using var doc = JsonDocument.Parse(Child(response, "Result"));
            return (SpotifyText(doc.RootElement, "baseUrl").TrimEnd('/'), SpotifyText(doc.RootElement, "userName"));
        }
        catch (JsonException)
        {
            return (string.Empty, string.Empty);
        }
    }

    internal async Task<string?> PlayDeezerAsync(string ip, string kind, string id, string name, int start)
    {
        if (await DeezerAccountAsync(ip).ConfigureAwait(false) is not { } account)
            return "The device didn't answer. Check that it's switched on and reachable.";
        if (account.BaseUrl.Length == 0 || account.User.Length == 0)
            return "Deezer isn't signed in on this device. Sign in to Deezer in the WiiM Home app (Browse, then Deezer) first.";
        string listName = name.Length > 0 ? name : "Deezer";
        var list = new XElement("PlayList",
            new XElement("ListName", listName),
            new XElement("ListInfo",
                new XElement("SourceName", DeezerSource),
                new XElement("SearchUrl", $"{account.BaseUrl}/deezer/{kind}/{id}"),
                new XElement("requestQuality", "LOSSLESS"),
                new XElement("Login_username", account.User)),
            new XElement("Tracks"));
        string context = "<?xml version=\"1.0\" encoding=\"utf-8\"?>" + list.ToString(SaveOptions.DisableFormatting);
        if (await QueueCallAsync(ip, "CreateQueue", ("QueueContext", context)).ConfigureAwait(false) == null)
            return "The device didn't accept the music. Check that it's switched on and reachable.";
        await Task.Delay(1000).ConfigureAwait(false);
        if (await QueueCallAsync(ip, "PlayQueueWithIndex", ("QueueName", listName), ("Index", Number(start + 1))).ConfigureAwait(false) == null)
            return "The device didn't start the music.";
        if (ip == _deviceIp) OnWiimRequestSucceeded();
        return null;
    }
}
