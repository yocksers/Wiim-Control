using System.Security;
using System.Text.Json;
using System.Xml.Linq;

namespace WiimControl;

sealed partial class WiimController
{
    private const int TidalQueueMost = 100;
    private const int TidalWriteBatch = 50;
    private const string TidalSource = "Tidal";

    private static string TidalProblem(int status, JsonElement? reply)
    {
        string detail = reply is { } r ? SpotifyArray(r, "errors").Select(e => SpotifyText(e, "detail")).FirstOrDefault(d => d.Length > 0) ?? string.Empty : string.Empty;
        return status switch
        {
            0 => "TIDAL couldn't be reached.",
            401 => "TIDAL isn't linked any more. Link your account again on the TIDAL page.",
            403 => "TIDAL didn't allow this. Unlink TIDAL on the Services page, then link it again on the TIDAL page.",
            429 => "TIDAL has had too many requests from Wiim Control for now. Wait a minute and try again.",
            _ => $"TIDAL didn't do it{(detail.Length > 0 ? ": " + detail : ".")}"
        };
    }

    private async Task<string?> TidalWriteAsync(HttpMethod method, string path, string type, IReadOnlyList<string> ids)
    {
        for (int i = 0; i < ids.Count; i += TidalWriteBatch)
        {
            var body = new Dictionary<string, object>
            {
                ["data"] = ids.Skip(i).Take(TidalWriteBatch).Select(id => new Dictionary<string, string> { ["id"] = id, ["type"] = type }).ToList()
            };
            var (status, reply) = await TidalCallAsync(method, path, body).ConfigureAwait(false);
            if (status is < 200 or >= 300) return TidalProblem(status, reply);
        }
        return null;
    }

    internal async Task<string?> TidalCollectAsync(TidalItem item, bool add)
    {
        string? problem = await TidalWriteAsync(add ? HttpMethod.Post : HttpMethod.Delete, CollectionPath(item.Kind), item.Kind + "s", [item.Id]).ConfigureAwait(false);
        if (problem == null) _tidalCollected[$"{item.Kind}/{item.Id}"] = add;
        return problem;
    }

    private HashSet<string>? _tidalMyPlaylists;

    private async Task<HashSet<string>> TidalMyPlaylistIdsAsync()
    {
        if (_tidalMyPlaylists is { } known) return known;
        return (await TidalMyPlaylistsAsync().ConfigureAwait(false))?.Select(p => p.Id).ToHashSet() ?? [];
    }

    internal async Task<(TidalItem? Playlist, string? Problem)> TidalCreatePlaylistAsync(string name)
    {
        var body = new Dictionary<string, object>
        {
            ["data"] = new Dictionary<string, object> { ["type"] = "playlists", ["attributes"] = new Dictionary<string, string> { ["name"] = name } }
        };
        var (status, reply) = await TidalCallAsync(HttpMethod.Post, "/playlists", body).ConfigureAwait(false);
        if (status is < 200 or >= 300) return (null, TidalProblem(status, reply));
        var created = reply is { } r ? ParseTidalPlaylist(SpotifyObject(r, "data"), []) : null;
        if (created is not { Id.Length: > 0 }) return (null, "TIDAL didn't say which playlist it made. Look for it under Your playlists.");
        _tidalMyPlaylists?.Add(created.Id);
        _tidalCollected[$"playlist/{created.Id}"] = true;
        return (created with { Name = created.Name.Length > 0 ? created.Name : name }, null);
    }

    internal async Task<string?> TidalDeletePlaylistAsync(string id)
    {
        var (status, reply) = await TidalCallAsync(HttpMethod.Delete, $"/playlists/{Uri.EscapeDataString(id)}").ConfigureAwait(false);
        if (status is < 200 or >= 300) return TidalProblem(status, reply);
        _tidalMyPlaylists?.Remove(id);
        _tidalCollected.TryRemove($"playlist/{id}", out _);
        return null;
    }

    internal async Task<string?> TidalRemoveFromPlaylistAsync(string playlistId, IReadOnlyList<TidalItem> tracks)
    {
        var entries = tracks.Where(t => t.ItemId.Length > 0).ToList();
        if (entries.Count == 0) return "TIDAL didn't say where this track is in the playlist. Open the playlist again and try once more.";
        for (int i = 0; i < entries.Count; i += TidalWriteBatch)
        {
            var body = new Dictionary<string, object>
            {
                ["data"] = entries.Skip(i).Take(TidalWriteBatch).Select(t => new Dictionary<string, object>
                {
                    ["id"] = t.Id, ["type"] = "tracks", ["meta"] = new Dictionary<string, string> { ["itemId"] = t.ItemId }
                }).ToList()
            };
            var (status, reply) = await TidalCallAsync(HttpMethod.Delete, $"/playlists/{Uri.EscapeDataString(playlistId)}/relationships/items", body).ConfigureAwait(false);
            if (status is < 200 or >= 300) return TidalProblem(status, reply);
        }
        return null;
    }

    internal async Task<List<TidalItem>?> TidalMyPlaylistsAsync()
    {
        var playlists = new List<TidalItem>();
        string? cursor = null;
        do
        {
            var query = new List<(string, string)> { ("countryCode", TidalCountry), ("filter[owners.id]", "me"), ("sort", "-lastModifiedAt") };
            if (cursor != null) query.Add(("page[cursor]", cursor));
            if (await TidalGetAsync(TidalPath("/playlists", query)).ConfigureAwait(false) is not { } json) return playlists.Count > 0 ? playlists : null;
            playlists.AddRange(SpotifyArray(json, "data").Select(e => ParseTidalPlaylist(e, [])).Where(p => p.Id.Length > 0));
            cursor = TidalCursor(json);
        } while (cursor != null && playlists.Count < TidalMostTracks);
        _tidalMyPlaylists = playlists.Select(p => p.Id).ToHashSet();
        return playlists;
    }

    internal Task<string?> TidalAddToPlaylistAsync(string playlistId, IReadOnlyList<string> trackIds) =>
        TidalWriteAsync(HttpMethod.Post, $"/playlists/{Uri.EscapeDataString(playlistId)}/relationships/items", "tracks", trackIds.Take(TidalQueueMost).ToList());

    private static string TidalTrackMetadata(TidalItem track)
    {
        static string X(string value) => SecurityElement.Escape(value) ?? string.Empty;
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
               "<DIDL-Lite xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:upnp=\"urn:schemas-upnp-org:metadata-1-0/upnp/\" " +
               "xmlns:song=\"www.wiimu.com/song/\" xmlns=\"urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/\">" +
               "<upnp:class>object.item.audioItem.musicTrack</upnp:class><item id=\"\">" +
               $"<song:singerid>{X(track.ArtistId)}</song:singerid><song:albumid>{X(track.AlbumId)}</song:albumid>" +
               "<res protocolInfo=\"http-get:*:audio/mpeg:DLNA.ORG_PN=MP3;DLNA.ORG_OP=01;\" duration=\"\"></res>" +
               $"<dc:title>{X(track.Name)}</dc:title><upnp:artist>{X(track.Subtitle)}</upnp:artist><upnp:album>{X(track.Album)}</upnp:album>" +
               $"<upnp:albumArtURI>{X(track.LargeImageUrl.Length > 0 ? track.LargeImageUrl : track.ImageUrl)}</upnp:albumArtURI>" +
               "</item></DIDL-Lite>";
    }

    internal static string TidalQueueContext(string name, string pictureUrl, IReadOnlyList<TidalItem> tracks, int start)
    {
        var list = new XElement("PlayList",
            new XElement("ListName", name),
            new XElement("ListInfo",
                new XElement("QueueVersion", "2.0"),
                new XElement("SourceName", TidalSource),
                new XElement("PicUrl", pictureUrl),
                new XElement("ContentType", "songlist"),
                new XElement("SearchUrl", ""),
                new XElement("TotalNumber", tracks.Count),
                new XElement("TrackNumber", tracks.Count),
                new XElement("LastPlayIndex", start + 1)),
            new XElement("Tracks", tracks.Select((t, i) => new XElement($"Track{i + 1}",
                new XElement("Id", t.Id),
                new XElement("URL", ""),
                new XElement("Metadata", TidalTrackMetadata(t)),
                new XElement("Source", TidalSource)))));
        return "<?xml version=\"1.0\"?>" + list.ToString(SaveOptions.DisableFormatting);
    }

    internal async Task<bool> PlayTidalAsync(string ip, string name, string pictureUrl, IReadOnlyList<TidalItem> tracks, int start)
    {
        var playable = tracks.Where(t => t.Kind == "track").ToList();
        if (playable.Count == 0) return false;
        start = Math.Clamp(start, 0, playable.Count - 1);
        int from = Math.Max(0, Math.Min(start, playable.Count - TidalQueueMost));
        var queue = playable.Skip(from).Take(TidalQueueMost).ToList();
        string context = TidalQueueContext(name, pictureUrl, queue, start - from);
        bool ok = await QueueCallAsync(ip, "CreateQueue", ("QueueContext", context)).ConfigureAwait(false) != null;
        if (ok && ip == _deviceIp) OnWiimRequestSucceeded();
        return ok;
    }

    internal async Task<bool?> QueueTidalAsync(string ip, IReadOnlyList<TidalItem> tracks, bool next)
    {
        var playable = tracks.Where(t => t.Kind == "track").Take(TidalQueueMost).ToList();
        if (playable.Count == 0) return false;
        var state = await GetQueueStateAsync(ip).ConfigureAwait(false);
        if (state.Kind != QueueKind.Amp) return null;
        var response = await QueueCallAsync(ip, "BrowseQueue", ("QueueName", CurrentQueue)).ConfigureAwait(false);
        XElement? list;
        try { list = XDocument.Parse(Child(response, "QueueContext")).Root; }
        catch (Exception) { return null; }
        if (list?.Element("ListInfo")?.Element("SourceName")?.Value != TidalSource) return null;
        string name = list.Element("ListName")?.Value is { Length: > 0 } n ? n : "WiimControl";
        string context = TidalQueueContext(name, string.Empty, playable, 0);
        return await QueueCallAsync(ip, "AppendTracksInQueueEx", ("QueueContext", context), ("Direction", "1"),
            ("StartIndex", next ? Number(Math.Max(1, state.Current + 1)) : "0"), ("Play", "0"), ("Action", "")).ConfigureAwait(false) != null;
    }
}
