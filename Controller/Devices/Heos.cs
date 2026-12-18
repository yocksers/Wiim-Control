using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace WiimControl;

sealed partial class WiimController
{
    private const int HeosPort = 1255;
    private const int HeosTidal = 10;
    private const int HeosDeezer = 5;
    private const int HeosAlbumSearch = 2;
    private const int HeosTrackSearch = 3;
    private const int HeosPlaylistSearch = 6;
    private const int HeosReplaceAndPlay = 4;
    private const int HeosAddToEnd = 3;
    private const int HeosMostTracks = 50;
    private const string HeosAlbumPrefix = "LIBALBUM-";
    private const string HeosPlaylistPrefix = "LIBPLAYLIST-";
    private static readonly TimeSpan HeosTimeout = TimeSpan.FromSeconds(15);
    private readonly ConcurrentDictionary<string, string> _heosPlayers = new();

    private sealed record HeosReply(bool Ok, string Message, JsonElement Payload);

    private sealed class HeosSession : IDisposable
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly StringBuilder _pending = new();
        private readonly byte[] _buffer = new byte[64 * 1024];

        private HeosSession(TcpClient client)
        {
            _client = client;
            _stream = client.GetStream();
        }

        public static async Task<HeosSession?> OpenAsync(string ip)
        {
            var client = new TcpClient();
            try
            {
                using var timeout = new CancellationTokenSource(DenonTimeout);
                await client.ConnectAsync(ip, HeosPort, timeout.Token).ConfigureAwait(false);
                return new HeosSession(client);
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException)
            {
                client.Dispose();
                return null;
            }
        }

        public async Task<HeosReply?> AskAsync(string command)
        {
            string wanted = command["heos://".Length..].Split('?')[0];
            using var timeout = new CancellationTokenSource(HeosTimeout);
            try
            {
                await _stream.WriteAsync(Encoding.UTF8.GetBytes(command + "\r\n"), timeout.Token).ConfigureAwait(false);
                while (true)
                {
                    string text = _pending.ToString();
                    int end;
                    while ((end = text.IndexOf("\r\n", StringComparison.Ordinal)) >= 0)
                    {
                        string line = text[..end];
                        text = text[(end + 2)..];
                        _pending.Clear().Append(text);
                        if (Parse(line, wanted) is { } reply) return reply;
                    }
                    int read = await _stream.ReadAsync(_buffer, timeout.Token).ConfigureAwait(false);
                    if (read == 0) return null;
                    _pending.Append(Encoding.UTF8.GetString(_buffer, 0, read));
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { return null; }
        }

        private static HeosReply? Parse(string line, string wanted)
        {
            if (line.Trim().Length == 0) return null;
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (!doc.RootElement.TryGetProperty("heos", out var heos) || JsonText(heos, "command") != wanted) return null;
                string message = JsonText(heos, "message");
                if (message.Contains("command under process", StringComparison.OrdinalIgnoreCase)) return null;
                var payload = doc.RootElement.TryGetProperty("payload", out var found) ? found.Clone() : default;
                return new HeosReply(JsonText(heos, "result") == "success", message, payload);
            }
            catch (JsonException) { return null; }
        }

        public void Dispose()
        {
            _stream.Dispose();
            _client.Dispose();
        }
    }

    private static string HeosValue(string text) =>
        text.Replace("%", "%25").Replace("&", "%26").Replace("=", "%3D");

    private async Task<string?> HeosPlayerAsync(HeosSession session, string ip)
    {
        if (_heosPlayers.TryGetValue(ip, out var known)) return known;
        if (await session.AskAsync("heos://player/get_players").ConfigureAwait(false) is not { Ok: true, Payload.ValueKind: JsonValueKind.Array } reply)
            return null;
        string? pid = null;
        foreach (var player in reply.Payload.EnumerateArray())
        {
            string id = player.TryGetProperty("pid", out var p) ? p.ToString() : string.Empty;
            if (id.Length == 0) continue;
            pid ??= id;
            if (JsonText(player, "ip") == ip)
            {
                pid = id;
                break;
            }
        }
        if (pid != null) _heosPlayers[ip] = pid;
        return pid;
    }

    private static async Task<bool> HeosPlayContainerAsync(HeosSession session, string pid, int sid, string cid, int start)
    {
        string container = $"pid={pid}&sid={sid}&cid={HeosValue(cid)}";
        if (start <= 0)
            return await session.AskAsync($"heos://browse/add_to_queue?{container}&aid={HeosReplaceAndPlay}").ConfigureAwait(false) is { Ok: true };
        if (await session.AskAsync($"heos://player/clear_queue?pid={pid}").ConfigureAwait(false) is not { Ok: true }) return false;
        if (await session.AskAsync($"heos://browse/add_to_queue?{container}&aid={HeosAddToEnd}").ConfigureAwait(false) is not { Ok: true }) return false;
        return await session.AskAsync($"heos://player/play_queue?pid={pid}&qid={start + 1}").ConfigureAwait(false) is { Ok: true };
    }

    private static async Task<bool> HeosAddTrackAsync(HeosSession session, string pid, int sid, string cid, string mid, int aid) =>
        await session.AskAsync($"heos://browse/add_to_queue?pid={pid}&sid={sid}&cid={HeosValue(cid)}&mid={HeosValue(mid)}&aid={aid}")
            .ConfigureAwait(false) is { Ok: true };

    private static async Task<List<JsonElement>> HeosSearchAsync(HeosSession session, int sid, int scid, string text)
    {
        if (text.Trim().Length == 0) return [];
        var reply = await session.AskAsync($"heos://browse/search?sid={sid}&search={HeosValue(text.Trim())}&scid={scid}&range=0,19").ConfigureAwait(false);
        return reply is { Ok: true, Payload.ValueKind: JsonValueKind.Array } ? [.. reply.Payload.EnumerateArray()] : [];
    }

    private static bool SameName(string found, string wanted) =>
        found.Length > 0 && wanted.Length > 0 && Comparable(Uri.UnescapeDataString(found)) == Comparable(wanted);

    private static bool SameArtistName(string found, string wanted) =>
        wanted.Trim().Length == 0 || ArtistForms(Uri.UnescapeDataString(found)).Any(f => ArtistForms(wanted).Any(w => SameArtist(f, w)));

    private static async Task<string?> HeosFindContainerAsync(HeosSession session, int sid, bool album, string name, string artist)
    {
        var results = await HeosSearchAsync(session, sid, album ? HeosAlbumSearch : HeosPlaylistSearch, album && artist.Length > 0 ? $"{name} {artist}" : name)
            .ConfigureAwait(false);
        if (results.Count == 0 && album && artist.Length > 0)
            results = await HeosSearchAsync(session, sid, HeosAlbumSearch, name).ConfigureAwait(false);
        var match = results.FirstOrDefault(r => SameName(JsonText(r, "name"), name) && (!album || SameArtistName(JsonText(r, "artist"), artist)));
        return match.ValueKind == JsonValueKind.Object && JsonText(match, "cid") is { Length: > 0 } cid ? cid : null;
    }

    private static async Task<(string Cid, string Mid)?> HeosFindTrackAsync(HeosSession session, int sid, string title, string artist)
    {
        var results = await HeosSearchAsync(session, sid, HeosTrackSearch, artist.Length > 0 ? $"{title} {artist}" : title).ConfigureAwait(false);
        if (results.Count == 0) results = await HeosSearchAsync(session, sid, HeosTrackSearch, title).ConfigureAwait(false);
        foreach (var r in results)
        {
            if (!SameName(JsonText(r, "name"), title) || !SameArtistName(JsonText(r, "artist"), artist)) continue;
            string mid = JsonText(r, "mid");
            string cid = JsonText(r, "cid") is { Length: > 0 } own ? own : JsonText(r, "album_id") is { Length: > 0 } albumId ? HeosAlbumPrefix + albumId : string.Empty;
            if (mid.Length > 0 && cid.Length > 0) return (cid, mid);
        }
        return null;
    }

    private string HeosProblem(string ip, string service) =>
        $"{DeviceNameOf(ip)} couldn't play this from {service}. Check that {service} is signed in in the HEOS app, and that the receiver is switched on.";

    internal async Task<string?> PlayTidalOnHeosAsync(string ip, IReadOnlyList<TidalItem> tracks, int start, TidalItem? container)
    {
        var playable = tracks.Where(t => t.Kind == "track").ToList();
        if (playable.Count == 0) return "There's nothing to play.";
        start = Math.Clamp(start, 0, playable.Count - 1);
        EndOtherQueue(ip);
        using var session = await HeosSession.OpenAsync(ip).ConfigureAwait(false);
        if (session == null || await HeosPlayerAsync(session, ip).ConfigureAwait(false) is not { } pid)
            return $"{DeviceNameOf(ip)} didn't answer. Check that it's switched on and reachable.";
        if (container is { Kind: "album" or "playlist" } list && list.Id.Length > 0)
        {
            bool album = list.Kind == "album";
            string cid = (album ? HeosAlbumPrefix : HeosPlaylistPrefix) + list.Id;
            if (await HeosPlayContainerAsync(session, pid, HeosTidal, cid, start).ConfigureAwait(false)) return null;
            if (await HeosFindContainerAsync(session, HeosTidal, album, list.Name, album ? list.Subtitle : string.Empty).ConfigureAwait(false) is { } found &&
                await HeosPlayContainerAsync(session, pid, HeosTidal, found, start).ConfigureAwait(false)) return null;
            return HeosProblem(ip, "TIDAL");
        }
        var queue = playable.Skip(start).Take(HeosMostTracks).ToList();
        if (!await HeosAddTidalTrackAsync(session, pid, queue[0], HeosReplaceAndPlay).ConfigureAwait(false)) return HeosProblem(ip, "TIDAL");
        if (queue.Count > 1) _ = HeosAddRestAsync(ip, pid, queue.Skip(1).ToList());
        return null;
    }

    private static async Task<bool> HeosAddTidalTrackAsync(HeosSession session, string pid, TidalItem track, int aid)
    {
        if (track.AlbumId.Length > 0 && await HeosAddTrackAsync(session, pid, HeosTidal, HeosAlbumPrefix + track.AlbumId, track.Id, aid).ConfigureAwait(false))
            return true;
        return await HeosFindTrackAsync(session, HeosTidal, track.Name, track.ArtistName.Length > 0 ? track.ArtistName : track.Subtitle).ConfigureAwait(false) is { } found &&
               await HeosAddTrackAsync(session, pid, HeosTidal, found.Cid, found.Mid, aid).ConfigureAwait(false);
    }

    private static async Task HeosAddRestAsync(string ip, string pid, List<TidalItem> rest)
    {
        using var session = await HeosSession.OpenAsync(ip).ConfigureAwait(false);
        if (session == null) return;
        foreach (var track in rest) await HeosAddTidalTrackAsync(session, pid, track, HeosAddToEnd).ConfigureAwait(false);
    }

    internal async Task<string?> PlayDeezerOnHeosAsync(string ip, string kind, string id, string name, string artist, int start)
    {
        if (kind is not ("album" or "playlist")) return $"{DeviceNameOf(ip)} can only play Deezer albums and playlists.";
        EndOtherQueue(ip);
        using var session = await HeosSession.OpenAsync(ip).ConfigureAwait(false);
        if (session == null || await HeosPlayerAsync(session, ip).ConfigureAwait(false) is not { } pid)
            return $"{DeviceNameOf(ip)} didn't answer. Check that it's switched on and reachable.";
        bool album = kind == "album";
        string cid = (album ? HeosAlbumPrefix : HeosPlaylistPrefix) + id;
        if (await HeosPlayContainerAsync(session, pid, HeosDeezer, cid, start).ConfigureAwait(false)) return null;
        if (await HeosFindContainerAsync(session, HeosDeezer, album, name, album ? artist : string.Empty).ConfigureAwait(false) is { } found &&
            await HeosPlayContainerAsync(session, pid, HeosDeezer, found, start).ConfigureAwait(false)) return null;
        return HeosProblem(ip, "Deezer");
    }
}
