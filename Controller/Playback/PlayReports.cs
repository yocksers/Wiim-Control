using System.Collections.Concurrent;
using System.Globalization;
using System.Net;

namespace WiimControl;

sealed partial class WiimController
{
    private const int PlayReportShortest = 30_000, PlayReportLongest = 240_000, PlexPartsKept = 20_000;
    private const string LocalPlayReport = "computer";

    private static readonly ConcurrentDictionary<string, (string ServerId, string RatingKey)> PlexParts = new();
    private readonly ConcurrentDictionary<string, (string Uri, bool Reported)> _playReports = new();
    private readonly ConcurrentDictionary<string, DateTime> _reportedPlays = new();

    private static string PathOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsolutePath : string.Empty;

    private static void RememberPlexPart(PlexServer s, string partKey, string ratingKey)
    {
        if (PlexParts.Count > PlexPartsKept) PlexParts.Clear();
        if (PathOf(s.Url + partKey) is { Length: > 0 } path) PlexParts[path] = (s.ServerId, ratingKey);
    }

    internal static bool PlayCounts(int positionMs, int durationMs) =>
        durationMs >= PlayReportShortest && positionMs >= Math.Min(durationMs / 2, PlayReportLongest);

    private void NotePlayback(string player, string trackUri, bool playing, int positionMs, int durationMs)
    {
        if (trackUri.Length == 0) return;
        var current = _playReports.GetValueOrDefault(player);
        if (current.Uri != trackUri)
        {
            current = (trackUri, false);
            _playReports[player] = current;
        }
        if (current.Reported || !playing || !PlayCounts(positionMs, durationMs)) return;
        _playReports[player] = (trackUri, true);
        var now = DateTime.UtcNow;
        foreach (var old in _reportedPlays.Where(p => now - p.Value > TimeSpan.FromHours(1)).Select(p => p.Key).ToList()) _reportedPlays.TryRemove(old, out _);
        if (_reportedPlays.TryGetValue(trackUri, out var at) && now - at < TimeSpan.FromMilliseconds(durationMs)) return;
        _reportedPlays[trackUri] = now;
        _ = ReportPlayAsync(trackUri);
    }

    private async Task ReportPlayAsync(string trackUri)
    {
        foreach (var s in _embyServers.ToList())
            if (EmbyTrackOf(trackUri, s.Url) is var (id, _))
            {
                await ReportEmbyPlayAsync(s, id).ConfigureAwait(false);
                return;
            }
        if (PlexParts.TryGetValue(PathOf(trackUri), out var part) && _plexServers.FirstOrDefault(p => p.ServerId == part.ServerId) is { } plex &&
            ServerPathOf(trackUri, plex.Url) != null)
            await PlexSendAsync(PlexRequest(HttpMethod.Get,
                $"{plex.Url}/:/scrobble?identifier=com.plexapp.plugins.library&key={Uri.EscapeDataString(part.RatingKey)}", plex.Token)).ConfigureAwait(false);
    }

    private async Task ReportEmbyPlayAsync(EmbyServer s, string id)
    {
        string date = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var (body, status) = await EmbySendAsync(EmbyRequest(HttpMethod.Post,
            $"{s.Url}/Users/{Uri.EscapeDataString(s.UserId)}/PlayedItems/{Uri.EscapeDataString(id)}?DatePlayed={date}", s.Token)).ConfigureAwait(false);
        if (body != null || status is not (HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)) return;
        await EmbySendAsync(EmbyRequest(HttpMethod.Post,
            $"{s.Url}/UserPlayedItems/{Uri.EscapeDataString(id)}?userId={Uri.EscapeDataString(s.UserId)}&datePlayed=" +
            Uri.EscapeDataString(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)), s.Token)).ConfigureAwait(false);
    }
}
