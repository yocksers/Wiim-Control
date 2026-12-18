using System.Text.Json;

namespace WiimControl;

sealed record SpotifyHome(List<SpotifyItem>? Recent, List<SpotifyItem>? TopTracks, List<SpotifyItem>? TopArtists, List<SpotifyItem>? Albums,
    List<SpotifyItem>? Liked = null, List<SpotifyItem>? FollowedArtists = null, List<SpotifyItem>? Shows = null, List<SpotifyItem>? RecentlyPlayed = null);

sealed partial class WiimController
{
    private const int SpotifyHomeTracks = 10;
    private const int SpotifyHomeCards = 12;
    private const int SpotifyRecentTiles = 8;
    internal const string SpotifyDjUri = "spotify:playlist:37i9dQZF1EYkqdzj48dyYq";

    internal async Task<SpotifyHome> SpotifyHomeAsync()
    {
        var recent = SpotifyGetAsync("/me/player/recently-played?limit=50");
        var topTracks = SpotifyGetAsync($"/me/top/tracks?limit={SpotifyHomeTracks}&time_range=short_term");
        var topArtists = SpotifyGetAsync($"/me/top/artists?limit={SpotifyHomeCards}&time_range=medium_term");
        var albums = SpotifyGetAsync($"/me/albums?limit={SpotifyHomeCards}&market=from_token");
        var followed = SpotifyGetAsync($"/me/following?type=artist&limit={SpotifyHomeCards}");
        var shows = SpotifyGetAsync($"/me/shows?limit={SpotifyHomeCards}");
        await Task.WhenAll(recent, topTracks, topArtists, albums, followed, shows).ConfigureAwait(false);
        var played = recent.Result is { } history ? await SpotifyRecentlyPlayedAsync(history).ConfigureAwait(false) : null;
        List<SpotifyItem>? Items(System.Text.Json.JsonElement? json, string? inner = null) => json is { } j
            ? SpotifyArray(j, "items").Select(i => ParseSpotifyItem(inner == null ? i : SpotifyObject(i, inner))).OfType<SpotifyItem>().ToList()
            : null;
        return new SpotifyHome(
            Items(recent.Result, "track")?.DistinctBy(t => t.Uri).Take(SpotifyHomeTracks).ToList(),
            Items(topTracks.Result),
            Items(topArtists.Result),
            Items(albums.Result, "album"),
            null,
            followed.Result is { } following ? Items(SpotifyObject(following, "artists")) : null,
            Items(shows.Result, "show"),
            played);
    }

    private async Task<List<SpotifyItem>> SpotifyRecentlyPlayedAsync(JsonElement history)
    {
        var order = new List<string>();
        var known = new Dictionary<string, SpotifyItem>();
        foreach (var entry in SpotifyArray(history, "items"))
        {
            var track = SpotifyObject(entry, "track");
            var context = SpotifyObject(entry, "context");
            string type = SpotifyText(context, "type"), uri = SpotifyText(context, "uri");
            if (type is not ("artist" or "album" or "playlist") || uri.Length == 0)
            {
                var artist = SpotifyArray(track, "artists").FirstOrDefault();
                uri = SpotifyText(artist, "uri");
                type = "artist";
            }
            if (uri.Length == 0 || order.Contains(uri)) continue;
            order.Add(uri);
            if (type == "album" && SpotifyText(SpotifyObject(track, "album"), "uri") == uri && ParseSpotifyItem(SpotifyObject(track, "album")) is { } album)
                known[uri] = album;
            if (order.Count == SpotifyRecentTiles) break;
        }
        static string IdOf(string uri) => uri[(uri.LastIndexOf(':') + 1)..];
        var artistIds = order.Where(u => u.StartsWith("spotify:artist:", StringComparison.Ordinal)).Select(IdOf).ToList();
        var albumIds = order.Where(u => u.StartsWith("spotify:album:", StringComparison.Ordinal) && !known.ContainsKey(u)).Select(IdOf).ToList();
        var playlistIds = order.Where(u => u.StartsWith("spotify:playlist:", StringComparison.Ordinal) && u != SpotifyDjUri).Select(IdOf).ToList();
        var artistsTask = artistIds.Count > 0 ? SpotifyGetAsync("/artists?ids=" + string.Join(',', artistIds)) : Task.FromResult<JsonElement?>(null);
        var albumsTask = albumIds.Count > 0 ? SpotifyGetAsync("/albums?market=from_token&ids=" + string.Join(',', albumIds)) : Task.FromResult<JsonElement?>(null);
        var playlistTasks = playlistIds.Select(id =>
            SpotifyGetAsync($"/playlists/{Uri.EscapeDataString(id)}?fields=id,uri,name,type,images,collaborative,owner(id,display_name)")).ToList();
        await Task.WhenAll(playlistTasks.Append(artistsTask).Append(albumsTask)).ConfigureAwait(false);
        foreach (var (task, list) in new[] { (artistsTask, "artists"), (albumsTask, "albums") })
            if (task.Result is { } json)
                foreach (var item in SpotifyArray(json, list).Select(e => ParseSpotifyItem(e)).OfType<SpotifyItem>())
                    known[item.Uri] = item;
        foreach (var task in playlistTasks)
            if (task.Result is { } json && ParseSpotifyItem(json) is { } playlist)
                known[playlist.Uri] = playlist;
        if (order.Contains(SpotifyDjUri))
            known[SpotifyDjUri] = new SpotifyItem("dj", IdOf(SpotifyDjUri), SpotifyDjUri, "DJ", "All kinds of music, picked by Spotify's AI DJ", string.Empty);
        var missing = order.Where(u => u.StartsWith("spotify:artist:", StringComparison.Ordinal) && !known.ContainsKey(u)).ToList();
        var singles = await Task.WhenAll(missing.Select(u => SpotifyGetAsync("/artists/" + Uri.EscapeDataString(IdOf(u))))).ConfigureAwait(false);
        foreach (var json in singles)
            if (json is { } j && ParseSpotifyItem(j) is { } artist)
                known[artist.Uri] = artist;
        return order.Where(known.ContainsKey).Select(u => known[u]).ToList();
    }
}
