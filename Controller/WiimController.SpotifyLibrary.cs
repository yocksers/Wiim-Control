using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace WiimControl;

sealed record SpotifyPlaylistSettings(string Name, string Description, bool Public, bool Collaborative);

sealed record SpotifyQueue(SpotifyItem? Current, List<SpotifyItem> Next);

sealed partial class WiimController
{
    private const int SpotifyCoverMostBytes = 256 * 1024;
    private static readonly int[] SpotifyCoverSizes = [640, 512, 400, 300];

    internal bool SpotifyCanEdit(SpotifyItem playlist) =>
        playlist.Kind == "playlist" && (playlist.Collaborative || (playlist.OwnerId.Length > 0 && playlist.OwnerId == _spotifyUserId));

    internal async Task<SpotifyPlaylistSettings?> SpotifyPlaylistSettingsAsync(string playlistId)
    {
        if (await SpotifyGetAsync($"/playlists/{Uri.EscapeDataString(playlistId)}?fields=name,description,public,collaborative").ConfigureAwait(false) is not { } json)
            return null;
        return new SpotifyPlaylistSettings(SpotifyText(json, "name"), WebUtilityDecode(SpotifyText(json, "description")),
            SpotifyObject(json, "public").ValueKind == JsonValueKind.True, SpotifyObject(json, "collaborative").ValueKind == JsonValueKind.True);
    }

    private static string WebUtilityDecode(string text) => System.Net.WebUtility.HtmlDecode(text);

    internal Task<string?> SpotifyEditPlaylistAsync(string playlistId, SpotifyPlaylistSettings settings) =>
        SpotifyCommandAsync(HttpMethod.Put, $"/playlists/{Uri.EscapeDataString(playlistId)}", new Dictionary<string, object>
        {
            ["name"] = settings.Name, ["description"] = settings.Description, ["public"] = settings.Public, ["collaborative"] = settings.Collaborative && !settings.Public
        });

    internal async Task<string?> SpotifyPlaylistCoverAsync(string playlistId, byte[] picture)
    {
        string? encoded = null;
        foreach (int size in SpotifyCoverSizes)
        {
            if (PrepareWallpaper(picture, size, size) is not { } jpeg) return "That file isn't a picture Wiim Control can read.";
            encoded = Convert.ToBase64String(jpeg);
            if (encoded.Length <= SpotifyCoverMostBytes) break;
            encoded = null;
        }
        if (encoded == null) return "The picture is too detailed for Spotify's size limit. Try a simpler picture.";
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (await SpotifyAccessTokenAsync(renew: attempt > 0).ConfigureAwait(false) is not { } token) return "Spotify isn't linked any more. Link your account again on the Spotify page.";
            using var request = new HttpRequestMessage(HttpMethod.Put, $"{SpotifyApi}/playlists/{Uri.EscapeDataString(playlistId)}/images");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Content = new StringContent(encoded, Encoding.ASCII);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            try
            {
                using var response = await SpotifyHttp.SendAsync(request).ConfigureAwait(false);
                int status = (int)response.StatusCode;
                if (status == 401 && attempt == 0) continue;
                if (status is >= 200 and < 300) return null;
                string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                JsonElement? reply = null;
                try { using var doc = JsonDocument.Parse(text); reply = doc.RootElement.Clone(); }
                catch (JsonException) { }
                return SpotifyProblem(status, reply);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return "Spotify couldn't be reached.";
            }
        }
        return "Spotify isn't linked any more. Link your account again on the Spotify page.";
    }

    internal Task<string?> SpotifyRemoveFromPlaylistAsync(string playlistId, string uri) =>
        SpotifyCommandAsync(HttpMethod.Delete, $"/playlists/{Uri.EscapeDataString(playlistId)}/items",
            new Dictionary<string, object> { ["items"] = new[] { new Dictionary<string, string> { ["uri"] = uri } } });

    internal Task<string?> SpotifyMoveInPlaylistAsync(string playlistId, int from, int to) =>
        SpotifyCommandAsync(HttpMethod.Put, $"/playlists/{Uri.EscapeDataString(playlistId)}/items",
            new Dictionary<string, object> { ["range_start"] = from, ["insert_before"] = to > from ? to + 1 : to, ["range_length"] = 1 });

    internal async Task<(List<SpotifyItem> Tracks, int Total)?> SpotifyLikedSongsAsync(int offset, int limit)
    {
        string path = string.Create(CultureInfo.InvariantCulture, $"/me/tracks?limit={limit}&offset={offset}&market=from_token");
        if (await SpotifyGetAsync(path).ConfigureAwait(false) is not { } json) return null;
        var tracks = SpotifyArray(json, "items").Select(i => ParseSpotifyItem(SpotifyObject(i, "track"))).OfType<SpotifyItem>().ToList();
        return (tracks, Math.Max(SpotifyNumber(json, "total"), offset + tracks.Count));
    }

    internal async Task<(List<SpotifyItem> Artists, int Total, string? After)?> SpotifyFollowedArtistsAsync(string? after, int limit)
    {
        string path = string.Create(CultureInfo.InvariantCulture, $"/me/following?type=artist&limit={limit}") +
                      (after is { Length: > 0 } ? "&after=" + Uri.EscapeDataString(after) : string.Empty);
        if (await SpotifyGetAsync(path).ConfigureAwait(false) is not { } json) return null;
        var artists = SpotifyObject(json, "artists");
        var items = SpotifyArray(artists, "items").Select(i => ParseSpotifyItem(i)).OfType<SpotifyItem>().ToList();
        string next = SpotifyText(SpotifyObject(artists, "cursors"), "after");
        return (items, Math.Max(SpotifyNumber(artists, "total"), items.Count), next.Length > 0 ? next : null);
    }

    internal async Task<SpotifyQueue?> SpotifyQueueListAsync()
    {
        if (await SpotifyGetAsync("/me/player/queue").ConfigureAwait(false) is not { } json) return null;
        return new SpotifyQueue(ParseSpotifyItem(SpotifyObject(json, "currently_playing")),
            SpotifyArray(json, "queue").Select(i => ParseSpotifyItem(i)).OfType<SpotifyItem>().ToList());
    }

    internal async Task<string?> SpotifyFollowArtistAsync(string artistId, bool follow)
    {
        var method = follow ? HttpMethod.Put : HttpMethod.Delete;
        if (await SpotifyCommandAsync(method, "/me/library?uris=" + Uri.EscapeDataString($"spotify:artist:{artistId}")).ConfigureAwait(false) is not { } problem)
            return null;
        return await SpotifyCommandAsync(method, "/me/following?type=artist&ids=" + Uri.EscapeDataString(artistId)).ConfigureAwait(false) == null ? null : problem;
    }
}
