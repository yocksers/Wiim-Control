namespace WiimControl;

sealed record SpotifyHome(List<SpotifyItem>? Recent, List<SpotifyItem>? TopTracks, List<SpotifyItem>? TopArtists, List<SpotifyItem>? Albums,
    List<SpotifyItem>? Liked = null, List<SpotifyItem>? FollowedArtists = null, List<SpotifyItem>? Shows = null);

sealed partial class WiimController
{
    private const int SpotifyHomeTracks = 10;
    private const int SpotifyHomeCards = 12;

    internal async Task<SpotifyHome> SpotifyHomeAsync()
    {
        var recent = SpotifyGetAsync("/me/player/recently-played?limit=40");
        var topTracks = SpotifyGetAsync($"/me/top/tracks?limit={SpotifyHomeTracks}&time_range=short_term");
        var topArtists = SpotifyGetAsync($"/me/top/artists?limit={SpotifyHomeCards}&time_range=medium_term");
        var albums = SpotifyGetAsync($"/me/albums?limit={SpotifyHomeCards}&market=from_token");
        var liked = SpotifyGetAsync($"/me/tracks?limit={SpotifyHomeTracks}&market=from_token");
        var followed = SpotifyGetAsync($"/me/following?type=artist&limit={SpotifyHomeCards}");
        var shows = SpotifyGetAsync($"/me/shows?limit={SpotifyHomeCards}");
        await Task.WhenAll(recent, topTracks, topArtists, albums, liked, followed, shows).ConfigureAwait(false);
        List<SpotifyItem>? Items(System.Text.Json.JsonElement? json, string? inner = null) => json is { } j
            ? SpotifyArray(j, "items").Select(i => ParseSpotifyItem(inner == null ? i : SpotifyObject(i, inner))).OfType<SpotifyItem>().ToList()
            : null;
        return new SpotifyHome(
            Items(recent.Result, "track")?.DistinctBy(t => t.Uri).Take(SpotifyHomeTracks).ToList(),
            Items(topTracks.Result),
            Items(topArtists.Result),
            Items(albums.Result, "album"),
            Items(liked.Result, "track"),
            followed.Result is { } following ? Items(SpotifyObject(following, "artists")) : null,
            Items(shows.Result, "show"));
    }
}
