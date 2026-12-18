using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;

namespace WiimControl;

sealed record TidalItem(string Kind, string Id, string Name, string Subtitle, string ImageUrl, string LargeImageUrl = "", int DurationMs = 0,
    bool Explicit = false, string Album = "", string AlbumId = "", string ArtistId = "", string ArtistName = "", int Count = 0, string ItemId = "");

sealed record TidalList(List<TidalItem> Items, string? Next);

sealed record TidalSearch(string Id, Dictionary<string, TidalList> Groups, TidalItem? Top);

sealed record TidalDetail(TidalItem Item, List<TidalItem> Tracks, List<TidalItem> Albums, string Info, bool Mine = false,
    List<TidalItem>? Similar = null, List<TidalItem>? Radio = null);

sealed partial class WiimController
{
    internal const string TidalRedirectUri = "http://localhost:43822/callback";
    private const int TidalRedirectPort = 43822;
    internal const string TidalDashboardUrl = "https://developer.tidal.com/dashboard";
    private const string TidalApi = "https://openapi.tidal.com/v2";
    private const string TidalAuthorize = "https://login.tidal.com/authorize";
    private const string TidalTokenUrl = "https://auth.tidal.com/v1/oauth2/token";
    private const string TidalScopes = "user.read collection.read collection.write playlists.read playlists.write search.read recommendations.read";
    private const string TidalSecretId = "tidal";
    private const string TidalJson = "application/vnd.api+json";
    private const int TidalBatch = 20;
    internal const int TidalMostTracks = 100;
    internal const string TidalMyTracks = "mytracks";
    private static readonly TimeSpan TidalLinkTimeout = TimeSpan.FromMinutes(5);
    private static readonly HttpClient TidalHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    private bool _tidalEnabled;
    private string _tidalClientId = string.Empty;
    private string _tidalRefreshToken = string.Empty;
    private string _tidalUser = string.Empty;
    private string _tidalCountry = string.Empty;
    private string _tidalAccessToken = string.Empty;
    private DateTime _tidalTokenExpires;
    private readonly SemaphoreSlim _tidalTokenGate = new(1, 1);
    private readonly ConcurrentDictionary<string, TidalItem> _tidalAlbums = new();
    private readonly ConcurrentDictionary<string, TidalItem> _tidalArtists = new();
    private readonly ConcurrentDictionary<string, bool> _tidalCollected = new();

    internal bool TidalEnabled
    {
        get => _tidalEnabled;
        set
        {
            _tidalEnabled = value;
            SaveConfig();
            _settingsWindow?.OnTidalEnabledChanged();
        }
    }

    internal string TidalClientId
    {
        get => _tidalClientId;
        set
        {
            if (value.Trim() == _tidalClientId) return;
            _tidalClientId = value.Trim();
            SaveConfig();
        }
    }

    internal bool TidalLinked => _tidalRefreshToken.Length > 0;
    internal string TidalUser => _tidalUser;
    private string TidalCountry => _tidalCountry.Length == 2 ? _tidalCountry : "US";

    private string SaveTidalToken() => SecretStore.Protect(_tidalRefreshToken, TidalSecretId, "Wiim Control TIDAL access");

    private void LoadTidalToken(string value) => _tidalRefreshToken = SecretStore.IsSealed(value) ? SecretStore.Unprotect(value) : value;

    internal void UnlinkTidal()
    {
        _tidalRefreshToken = _tidalAccessToken = _tidalUser = _tidalCountry = _tidalScopes = string.Empty;
        _tidalTokenExpires = default;
        _tidalCollected.Clear();
        _tidalMyPlaylists = null;
        SecretStore.Forget(TidalSecretId);
        SaveConfig();
    }

    internal static string TidalLink(TidalItem item) => $"https://tidal.com/browse/{item.Kind}/{item.Id}";

    internal async Task<string?> LinkTidalAsync(CancellationToken cancel)
    {
        string clientId = _tidalClientId;
        if (clientId.Length == 0) return "Enter your Client ID first.";
        string verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        string state = Base64Url(RandomNumberGenerator.GetBytes(16));
        var listeners = new List<TcpListener>();
        foreach (var address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
        {
            var listener = new TcpListener(address, TidalRedirectPort);
            try
            {
                listener.Start();
                listeners.Add(listener);
            }
            catch (SocketException) { }
        }
        var accepts = new List<Task<TcpClient>>();
        if (listeners.Count == 0)
            return $"Another program on this computer is using port {TidalRedirectPort}, which TIDAL sends its answer to. Close it and try again.";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TidalLinkTimeout);
        try
        {
            OpenUrl($"{TidalAuthorize}?" + SpotifyQuery(("response_type", "code"), ("client_id", clientId), ("redirect_uri", TidalRedirectUri),
                ("scope", TidalScopes), ("code_challenge_method", "S256"), ("code_challenge", challenge), ("state", state)));
            accepts.AddRange(listeners.Select(l => l.AcceptTcpClientAsync(timeout.Token).AsTask()));
            while (true)
            {
                var done = await Task.WhenAny(accepts).ConfigureAwait(false);
                int which = accepts.IndexOf(done);
                using var client = await done.ConfigureAwait(false);
                accepts[which] = listeners[which].AcceptTcpClientAsync(timeout.Token).AsTask();
                var stream = client.GetStream();
                string? line;
                using (var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true))
                {
                    line = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
                    for (string? header = line; !string.IsNullOrEmpty(header);) header = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
                }
                string target = line?.Split(' ') is [_, var t, ..] ? t : string.Empty;
                if (!target.StartsWith("/callback", StringComparison.Ordinal))
                {
                    await AnswerBrowserAsync(stream, 404, string.Empty).ConfigureAwait(false);
                    await CloseGentlyAsync(client).ConfigureAwait(false);
                    continue;
                }
                var fields = ParseQueryText(target.Contains('?') ? target[(target.IndexOf('?') + 1)..] : string.Empty);
                if (fields.GetValueOrDefault("state") != state)
                {
                    await AnswerBrowserAsync(stream, 400, "This answer doesn't belong to the link request from Wiim Control. Start linking again.").ConfigureAwait(false);
                    await CloseGentlyAsync(client).ConfigureAwait(false);
                    continue;
                }
                string? problem = fields.TryGetValue("error", out var error)
                    ? error == "access_denied" ? "Linking was cancelled in TIDAL." : $"TIDAL answered: {fields.GetValueOrDefault("error_description") ?? error}"
                    : await RedeemTidalCodeAsync(clientId, fields.GetValueOrDefault("code") ?? string.Empty, verifier).ConfigureAwait(false);
                await AnswerBrowserAsync(stream, 200, problem == null
                    ? "TIDAL is now linked to Wiim Control. You can close this tab."
                    : "TIDAL wasn't linked: " + problem).ConfigureAwait(false);
                await CloseGentlyAsync(client).ConfigureAwait(false);
                return problem;
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return "TIDAL didn't answer in time. Try linking again.";
        }
        finally
        {
            foreach (var listener in listeners) listener.Stop();
            foreach (var pending in accepts) _ = pending.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }
    }

    private async Task<string?> RedeemTidalCodeAsync(string clientId, string code, string verifier)
    {
        var (json, error, _) = await TidalTokenRequestAsync(("grant_type", "authorization_code"), ("client_id", clientId), ("code", code),
            ("redirect_uri", TidalRedirectUri), ("code_verifier", verifier)).ConfigureAwait(false);
        if (json is not { } token) return error;
        ApplyTidalToken(token);
        if (_tidalScopes.Length == 0) NoteTidalScopes(TidalScopes);
        if (await TidalGetAsync("/users/me").ConfigureAwait(false) is { } me)
        {
            var attributes = SpotifyObject(SpotifyObject(me, "data"), "attributes");
            _tidalUser = new[] { SpotifyText(attributes, "username"), SpotifyText(attributes, "firstName"), SpotifyText(attributes, "email") }
                .FirstOrDefault(s => s.Length > 0) ?? string.Empty;
            _tidalCountry = SpotifyText(attributes, "country").ToUpperInvariant();
        }
        SaveConfig();
        return null;
    }

    private static async Task<(JsonElement? Json, string Error, string Code)> TidalTokenRequestAsync(params (string Name, string Value)[] fields)
    {
        try
        {
            using var content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
            using var response = await TidalHttp.PostAsync(TidalTokenUrl, content).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            if (response.IsSuccessStatusCode) return (doc.RootElement.Clone(), string.Empty, string.Empty);
            string code = SpotifyText(doc.RootElement, "error");
            string description = new[] { SpotifyText(doc.RootElement, "error_description"), SpotifyText(doc.RootElement, "userMessage") }
                .FirstOrDefault(s => s.Length > 0) ?? string.Empty;
            return (null, description.Length > 0 ? description : code.Length > 0 ? code : $"error {(int)response.StatusCode}", code);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return (null, "TIDAL couldn't be reached.", string.Empty);
        }
    }

    private void ApplyTidalToken(JsonElement token)
    {
        _tidalAccessToken = SpotifyText(token, "access_token");
        int seconds = token.TryGetProperty("expires_in", out var expires) && expires.TryGetInt32(out int s) ? s : 3600;
        _tidalTokenExpires = DateTime.UtcNow.AddSeconds(Math.Max(60, seconds - 60));
        NoteTidalScopes(SpotifyText(token, "scope"));
        string refresh = SpotifyText(token, "refresh_token");
        if (refresh.Length > 0 && refresh != _tidalRefreshToken)
        {
            _tidalRefreshToken = refresh;
            SaveConfig();
        }
    }

    private async Task<string?> TidalAccessTokenAsync(bool renew)
    {
        await _tidalTokenGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!renew && _tidalAccessToken.Length > 0 && DateTime.UtcNow < _tidalTokenExpires) return _tidalAccessToken;
            if (_tidalRefreshToken.Length == 0 || _tidalClientId.Length == 0) return null;
            var (json, error, code) = await TidalTokenRequestAsync(("grant_type", "refresh_token"), ("refresh_token", _tidalRefreshToken),
                ("client_id", _tidalClientId)).ConfigureAwait(false);
            if (json is { } token)
            {
                ApplyTidalToken(token);
                return _tidalAccessToken;
            }
            _tidalLastProblem = $"TIDAL didn't renew Wiim Control's access: {error}";
            ErrorLog.Write("TIDAL", new HttpRequestException($"Renewing the access failed: {error} ({code})"));
            if (code is "invalid_grant" or "invalid_client") Avalonia.Threading.Dispatcher.UIThread.Post(UnlinkTidal);
            return null;
        }
        finally
        {
            _tidalTokenGate.Release();
        }
    }

    private async Task<(int Status, JsonElement? Json)> TidalCallAsync(HttpMethod method, string path, object? body = null)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (await TidalAccessTokenAsync(renew: attempt > 0).ConfigureAwait(false) is not { } token) return (401, null);
            using var request = new HttpRequestMessage(method, TidalApi + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(TidalJson));
            if (body != null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue(TidalJson);
            }
            try
            {
                using var response = await TidalHttp.SendAsync(request).ConfigureAwait(false);
                int status = (int)response.StatusCode;
                if (status == 401 && attempt == 0) continue;
                string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                JsonElement? json = null;
                if (text.Length > 0)
                    try
                    {
                        using var doc = JsonDocument.Parse(text);
                        json = doc.RootElement.Clone();
                    }
                    catch (JsonException) { }
                if (status is < 200 or >= 300) NoteTidalFailure(method, path, status, json, text);
                return (status, json);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                NoteTidalFailure(method, path, 0, null, ex.Message);
                return (0, null);
            }
        }
        return (401, null);
    }

    private string _tidalLastProblem = string.Empty;

    internal string TidalFailure(string fallback) => _tidalLastProblem.Length > 0 ? _tidalLastProblem : fallback;

    private void NoteTidalFailure(HttpMethod method, string path, int status, JsonElement? json, string text)
    {
        _tidalLastProblem = TidalProblem(status, json);
        ErrorLog.Write("TIDAL", new HttpRequestException($"{method} {path} answered {status}: {(text.Length > 800 ? text[..800] : text)}"));
    }

    private async Task<JsonElement?> TidalGetAsync(string path)
    {
        var (status, json) = await TidalCallAsync(HttpMethod.Get, path).ConfigureAwait(false);
        return status is >= 200 and < 300 ? json : null;
    }

    internal static string TidalPath(string path, IEnumerable<(string Name, string Value)> query) =>
        path + "?" + string.Join('&', query
            .SelectMany(q => q.Name == "include" ? q.Value.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => (q.Name, Value: v)) : [q])
            .Select(q => $"{q.Name}={Uri.EscapeDataString(q.Value)}"));

    private static JsonElement TidalAttributes(JsonElement e) => SpotifyObject(e, "attributes");

    private static IEnumerable<(string Type, string Id)> TidalRefs(JsonElement e, string relationship)
    {
        var data = SpotifyObject(SpotifyObject(SpotifyObject(e, "relationships"), relationship), "data");
        var list = data.ValueKind == JsonValueKind.Array ? data.EnumerateArray().ToList() : data.ValueKind == JsonValueKind.Object ? [data] : [];
        return list.Select(r => (SpotifyText(r, "type"), SpotifyText(r, "id"))).Where(r => r.Item2.Length > 0);
    }

    private static IEnumerable<(string Type, string Id)> TidalDataRefs(JsonElement document)
    {
        var data = SpotifyObject(document, "data");
        return data.ValueKind == JsonValueKind.Array
            ? data.EnumerateArray().Select(r => (SpotifyText(r, "type"), SpotifyText(r, "id"))).Where(r => r.Item2.Length > 0)
            : [];
    }

    private static string? TidalCursor(JsonElement holder) =>
        SpotifyText(SpotifyObject(SpotifyObject(holder, "links"), "meta"), "nextCursor") is { Length: > 0 } cursor ? cursor : null;

    internal static Dictionary<string, JsonElement> TidalIncluded(JsonElement document)
    {
        var found = new Dictionary<string, JsonElement>();
        foreach (var e in SpotifyArray(document, "included")) found[$"{SpotifyText(e, "type")}/{SpotifyText(e, "id")}"] = e;
        return found;
    }

    internal static (string Small, string Large) TidalArt(Dictionary<string, JsonElement> included, JsonElement owner, string relationship)
    {
        foreach (var (type, id) in TidalRefs(owner, relationship))
        {
            if (!included.TryGetValue($"{type}/{id}", out var artwork)) continue;
            var files = SpotifyArray(TidalAttributes(artwork), "files")
                .Select(f => (Url: SpotifyText(f, "href"), Width: SpotifyNumber(SpotifyObject(f, "meta"), "width")))
                .Where(f => f.Url.Length > 0).OrderBy(f => f.Width).ToList();
            if (files.Count == 0) continue;
            string Fit(int width) => files.FirstOrDefault(f => f.Width >= width).Url ?? files[^1].Url;
            return (Fit(320), Fit(640));
        }
        return (string.Empty, string.Empty);
    }

    internal static int TidalDuration(string iso)
    {
        if (iso.Length == 0) return 0;
        try { return (int)XmlConvert.ToTimeSpan(iso).TotalMilliseconds; }
        catch (FormatException) { return 0; }
    }

    private static string Songs(int count) => count == 1 ? "1 song" : $"{count} songs";

    private async Task<bool> TidalBatchAsync(string path, IEnumerable<string> ids, string include, bool country,
        Action<JsonElement, Dictionary<string, JsonElement>> each)
    {
        bool answered = true;
        var list = ids.Where(id => id.Length > 0).Distinct().ToList();
        for (int i = 0; i < list.Count; i += TidalBatch)
        {
            var query = new List<(string, string)>();
            if (country) query.Add(("countryCode", TidalCountry));
            if (include.Length > 0) query.Add(("include", include));
            query.AddRange(list.Skip(i).Take(TidalBatch).Select(id => ("filter[id]", id)));
            if (await TidalGetAsync(TidalPath(path, query)).ConfigureAwait(false) is not { } json)
            {
                answered = false;
                continue;
            }
            var included = TidalIncluded(json);
            foreach (var e in SpotifyArray(json, "data")) each(e, included);
        }
        return answered;
    }

    private async Task<List<TidalItem>> TidalAlbumsAsync(IEnumerable<string> ids)
    {
        var wanted = ids.Where(id => id.Length > 0).ToList();
        await TidalBatchAsync("/albums", wanted.Where(id => !_tidalAlbums.ContainsKey(id)), "artists,coverArt", true, (e, included) =>
        {
            var attributes = TidalAttributes(e);
            var artists = TidalRefs(e, "artists").Select(r => included.TryGetValue($"artists/{r.Id}", out var a) ? (r.Id, Name: SpotifyText(TidalAttributes(a), "name")) : (r.Id, Name: ""))
                .Where(a => a.Name.Length > 0).ToList();
            var (small, large) = TidalArt(included, e, "coverArt");
            string year = SpotifyText(attributes, "releaseDate") is { Length: >= 4 } date ? date[..4] : string.Empty;
            string names = string.Join(", ", artists.Select(a => a.Name));
            string id = SpotifyText(e, "id");
            _tidalAlbums[id] = new TidalItem("album", id, SpotifyText(attributes, "title"), string.Join(" • ", new[] { year, names }.Where(s => s.Length > 0)),
                small, large, TidalDuration(SpotifyText(attributes, "duration")), SpotifyObject(attributes, "explicit").ValueKind == JsonValueKind.True,
                ArtistId: artists.FirstOrDefault().Id ?? string.Empty, ArtistName: artists.FirstOrDefault().Name ?? string.Empty,
                Count: SpotifyNumber(attributes, "numberOfItems"));
        }).ConfigureAwait(false);
        return wanted.Select(id => _tidalAlbums.GetValueOrDefault(id)).OfType<TidalItem>().ToList();
    }

    private async Task<List<TidalItem>> TidalArtistsAsync(IEnumerable<string> ids)
    {
        var wanted = ids.Where(id => id.Length > 0).ToList();
        await TidalBatchAsync("/artists", wanted.Where(id => !_tidalArtists.ContainsKey(id)), "profileArt", true, (e, included) =>
        {
            var (small, large) = TidalArt(included, e, "profileArt");
            string id = SpotifyText(e, "id");
            _tidalArtists[id] = new TidalItem("artist", id, SpotifyText(TidalAttributes(e), "name"), "Artist", small, large);
        }).ConfigureAwait(false);
        return wanted.Select(id => _tidalArtists.GetValueOrDefault(id)).OfType<TidalItem>().ToList();
    }

    private async Task<List<TidalItem>> TidalPlaylistsAsync(IEnumerable<string> ids)
    {
        var wanted = ids.Where(id => id.Length > 0).ToList();
        var found = new Dictionary<string, TidalItem>();
        await TidalBatchAsync("/playlists", wanted, "coverArt", true, (e, included) =>
        {
            var item = ParseTidalPlaylist(e, included);
            found[item.Id] = item;
        }).ConfigureAwait(false);
        return wanted.Select(id => found.GetValueOrDefault(id)).OfType<TidalItem>().ToList();
    }

    private static TidalItem ParseTidalPlaylist(JsonElement e, Dictionary<string, JsonElement> included)
    {
        var attributes = TidalAttributes(e);
        var (small, large) = TidalArt(included, e, "coverArt");
        int count = SpotifyNumber(attributes, "numberOfItems");
        return new TidalItem("playlist", SpotifyText(e, "id"), SpotifyText(attributes, "name"), count > 0 ? $"Playlist • {Songs(count)}" : "Playlist",
            small, large, TidalDuration(SpotifyText(attributes, "duration")), Count: count);
    }

    private async Task<List<TidalItem>?> TidalTracksAsync(IEnumerable<string> ids)
    {
        var wanted = ids.Where(id => id.Length > 0).ToList();
        var found = new Dictionary<string, TidalItem>();
        bool answered = await TidalBatchAsync("/tracks", wanted, "artists,albums", true, (e, included) =>
        {
            var attributes = TidalAttributes(e);
            string title = SpotifyText(attributes, "title"), version = SpotifyText(attributes, "version");
            if (version.Length > 0 && !title.Contains(version, StringComparison.OrdinalIgnoreCase)) title += $" ({version})";
            var artists = TidalRefs(e, "artists").Select(r => included.TryGetValue($"artists/{r.Id}", out var a) ? (r.Id, Name: SpotifyText(TidalAttributes(a), "name")) : (r.Id, Name: ""))
                .Where(a => a.Name.Length > 0).ToList();
            string albumId = TidalRefs(e, "albums").Select(r => r.Id).FirstOrDefault() ?? string.Empty;
            string album = albumId.Length > 0 && included.TryGetValue($"albums/{albumId}", out var a) ? SpotifyText(TidalAttributes(a), "title") : string.Empty;
            string id = SpotifyText(e, "id");
            found[id] = new TidalItem("track", id, title, string.Join(", ", artists.Select(x => x.Name)), string.Empty, string.Empty,
                TidalDuration(SpotifyText(attributes, "duration")), SpotifyObject(attributes, "explicit").ValueKind == JsonValueKind.True,
                album, albumId, artists.FirstOrDefault().Id ?? string.Empty, artists.FirstOrDefault().Name ?? string.Empty);
        }).ConfigureAwait(false);
        if (!answered) return null;
        await TidalAlbumsAsync(found.Values.Select(t => t.AlbumId).Distinct()).ConfigureAwait(false);
        return wanted.Where(found.ContainsKey).Select(id =>
        {
            var track = found[id];
            return _tidalAlbums.TryGetValue(track.AlbumId, out var album)
                ? track with { ImageUrl = album.ImageUrl, LargeImageUrl = album.LargeImageUrl, Album = track.Album.Length > 0 ? track.Album : album.Name }
                : track;
        }).ToList();
    }

    private async Task<List<TidalItem>?> TidalResolveAsync(IReadOnlyList<(string Type, string Id)> refs)
    {
        var tracks = TidalTracksAsync(refs.Where(r => r.Type == "tracks").Select(r => r.Id));
        var albums = TidalAlbumsAsync(refs.Where(r => r.Type == "albums").Select(r => r.Id));
        var artists = TidalArtistsAsync(refs.Where(r => r.Type == "artists").Select(r => r.Id));
        var playlists = TidalPlaylistsAsync(refs.Where(r => r.Type == "playlists").Select(r => r.Id));
        await Task.WhenAll((Task)tracks, albums, artists, playlists).ConfigureAwait(false);
        if (tracks.Result == null) return null;
        var byKey = new Dictionary<string, TidalItem>();
        foreach (var item in tracks.Result.Concat(albums.Result).Concat(artists.Result).Concat(playlists.Result)) byKey[$"{item.Kind}s/{item.Id}"] = item;
        return refs.Select(r => byKey.GetValueOrDefault($"{r.Type}/{r.Id}")).OfType<TidalItem>().ToList();
    }

    private async Task<(List<(string Type, string Id)> Refs, string? Next)?> TidalRefPageAsync(string path, List<(string, string)> query, string? cursor)
    {
        var all = new List<(string, string)>(query);
        if (cursor != null) all.Add(("page[cursor]", cursor));
        if (await TidalGetAsync(TidalPath(path, all)).ConfigureAwait(false) is not { } json) return null;
        return (TidalDataRefs(json).ToList(), TidalCursor(json));
    }

    private async Task<List<(string Type, string Id)>?> TidalAllRefsAsync(string path, List<(string, string)> query, int most)
    {
        var refs = new List<(string, string)>();
        string? cursor = null;
        do
        {
            if (await TidalRefPageAsync(path, query, cursor).ConfigureAwait(false) is not { } page) return refs.Count > 0 ? refs : null;
            refs.AddRange(page.Refs);
            cursor = page.Next;
        } while (cursor != null && refs.Count < most);
        return refs.Take(most).ToList();
    }

    internal async Task<TidalSearch?> TidalSearchAsync(string query)
    {
        string path = TidalPath("/searchResults", [("filter[query]", query), ("countryCode", TidalCountry), ("explicitFilter", "INCLUDE"),
            ("include", "topHits,tracks,albums,artists,playlists")]);
        if (await TidalGetAsync(path).ConfigureAwait(false) is not { } json) return null;
        var data = SpotifyObject(json, "data");
        if (data.ValueKind == JsonValueKind.Array) data = data.EnumerateArray().FirstOrDefault();
        string id = SpotifyText(data, "id");
        var kinds = new[] { "tracks", "albums", "artists", "playlists" };
        var refs = kinds.ToDictionary(k => k, k => TidalRefs(data, k).ToList());
        var top = TidalRefs(data, "topHits").FirstOrDefault(r => kinds.Contains(r.Type));
        var lookups = kinds.ToDictionary(k => k, k => TidalResolveAsync(refs[k]));
        await Task.WhenAll(lookups.Values).ConfigureAwait(false);
        var groups = new Dictionary<string, TidalList>();
        foreach (string kind in kinds)
            groups[kind[..^1]] = new TidalList(lookups[kind].Result ?? [],
                TidalCursor(SpotifyObject(SpotifyObject(data, "relationships"), kind)));
        TidalItem? topItem = null;
        if (top.Id is { Length: > 0 })
            topItem = groups[top.Type[..^1]].Items.FirstOrDefault(i => i.Id == top.Id) ?? (await TidalResolveAsync([top]).ConfigureAwait(false))?.FirstOrDefault();
        if (groups.Values.All(g => g.Items.Count == 0))
        {
            string text = json.GetRawText();
            ErrorLog.Write("TIDAL", new HttpRequestException($"The search for \"{query}\" gave no results. TIDAL answered: {(text.Length > 1500 ? text[..1500] : text)}"));
        }
        return new TidalSearch(id, groups, topItem);
    }

    internal async Task<TidalList?> TidalSearchMoreAsync(string searchId, string kind, string cursor)
    {
        if (await TidalRefPageAsync($"/searchResults/{Uri.EscapeDataString(searchId)}/relationships/{kind}s",
                [("countryCode", TidalCountry), ("explicitFilter", "INCLUDE")], cursor).ConfigureAwait(false) is not { } page) return null;
        return await TidalResolveAsync(page.Refs).ConfigureAwait(false) is { } items ? new TidalList(items, page.Next) : null;
    }

    private static string CollectionPath(string kind) => kind switch
    {
        "playlist" => "/userCollectionPlaylists/me/relationships/items",
        "album" => "/userCollectionAlbums/me/relationships/items",
        "artist" => "/userCollectionArtists/me/relationships/items",
        _ => "/userCollectionTracks/me/relationships/items"
    };

    internal async Task<TidalList?> TidalCollectionAsync(string kind, string? cursor)
    {
        var query = new List<(string, string)> { ("sort", "-addedAt") };
        if (kind == "playlist") query.Add(("collectionView", "FLAT"));
        if (await TidalRefPageAsync(CollectionPath(kind), query, cursor).ConfigureAwait(false) is not { } page) return null;
        var refs = page.Refs.Where(r => r.Type == kind + "s").ToList();
        foreach (var r in refs) _tidalCollected[$"{kind}/{r.Id}"] = true;
        return await TidalResolveAsync(refs).ConfigureAwait(false) is { } items ? new TidalList(items, page.Next) : null;
    }

    internal bool? TidalInCollection(TidalItem item) => _tidalCollected.TryGetValue($"{item.Kind}/{item.Id}", out bool collected) ? collected : null;

    internal async Task<TidalDetail?> TidalDetailAsync(TidalItem item) => item.Kind switch
    {
        "album" => await TidalAlbumDetailAsync(item).ConfigureAwait(false),
        "playlist" => await TidalPlaylistDetailAsync(item).ConfigureAwait(false),
        "artist" => await TidalArtistDetailAsync(item).ConfigureAwait(false),
        TidalMyTracks => await TidalMyTracksAsync(item).ConfigureAwait(false),
        _ => null
    };

    private async Task<List<TidalItem>?> TidalItemsOfAsync(string path, List<(string, string)> query)
    {
        if (await TidalAllRefsAsync(path, query, TidalMostTracks).ConfigureAwait(false) is not { } refs) return null;
        return await TidalTracksAsync(refs.Where(r => r.Type == "tracks").Select(r => r.Id)).ConfigureAwait(false);
    }

    private async Task<TidalDetail?> TidalAlbumDetailAsync(TidalItem item)
    {
        var album = TidalAlbumsAsync([item.Id]);
        var tracks = TidalItemsOfAsync($"/albums/{Uri.EscapeDataString(item.Id)}/relationships/items", [("countryCode", TidalCountry)]);
        var similar = TidalRelatedAsync($"/albums/{Uri.EscapeDataString(item.Id)}/relationships/similarAlbums");
        await Task.WhenAll((Task)album, tracks, similar).ConfigureAwait(false);
        if (tracks.Result is not { } list) return null;
        var shown = album.Result.FirstOrDefault() ?? item;
        string year = shown.Subtitle.Length >= 4 && char.IsDigit(shown.Subtitle[0]) ? shown.Subtitle[..4] : string.Empty;
        string info = string.Join(" • ", new[] { shown.ArtistName, year, Songs(list.Count) }.Where(s => s.Length > 0));
        return new TidalDetail(shown, list, [], info, Similar: similar.Result);
    }

    private async Task<List<TidalItem>?> TidalPlaylistTracksAsync(string id)
    {
        var entries = new List<(string Id, string ItemId)>();
        string? cursor = null;
        do
        {
            var query = new List<(string, string)> { ("countryCode", TidalCountry) };
            if (cursor != null) query.Add(("page[cursor]", cursor));
            if (await TidalGetAsync(TidalPath($"/playlists/{Uri.EscapeDataString(id)}/relationships/items", query)).ConfigureAwait(false) is not { } json)
            {
                if (entries.Count == 0) return null;
                break;
            }
            foreach (var r in SpotifyArray(json, "data").Where(r => SpotifyText(r, "type") == "tracks"))
                entries.Add((SpotifyText(r, "id"), SpotifyText(SpotifyObject(r, "meta"), "itemId")));
            cursor = TidalCursor(json);
        } while (cursor != null && entries.Count < TidalMostTracks);
        entries = entries.Take(TidalMostTracks).ToList();
        if (await TidalTracksAsync(entries.Select(e => e.Id)).ConfigureAwait(false) is not { } tracks) return null;
        var byId = tracks.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        return entries.Where(e => byId.ContainsKey(e.Id)).Select(e => byId[e.Id] with { ItemId = e.ItemId }).ToList();
    }

    private async Task<TidalDetail?> TidalPlaylistDetailAsync(TidalItem item)
    {
        var playlist = TidalPlaylistsAsync([item.Id]);
        var tracks = TidalPlaylistTracksAsync(item.Id);
        var mine = TidalMyPlaylistIdsAsync();
        await Task.WhenAll((Task)playlist, tracks, mine).ConfigureAwait(false);
        if (tracks.Result is not { } list) return null;
        var shown = playlist.Result.FirstOrDefault() ?? item;
        int total = Math.Max(shown.Count, list.Count);
        return new TidalDetail(shown, list, [], total > list.Count ? $"{Songs(total)} • the first {list.Count} are shown" : Songs(total),
            mine.Result.Contains(item.Id));
    }

    private async Task<TidalDetail?> TidalArtistDetailAsync(TidalItem item)
    {
        string id = Uri.EscapeDataString(item.Id);
        var artist = TidalArtistsAsync([item.Id]);
        var top = TidalRefPageAsync($"/artists/{id}/relationships/tracks", [("countryCode", TidalCountry), ("collapseBy", "FINGERPRINT")], null);
        var albums = TidalRefPageAsync($"/artists/{id}/relationships/albums", [("countryCode", TidalCountry)], null);
        var similar = TidalRelatedAsync($"/artists/{id}/relationships/similarArtists");
        var radio = TidalRelatedAsync($"/artists/{id}/relationships/radio");
        await Task.WhenAll(artist, top, albums, similar, radio).ConfigureAwait(false);
        if (top.Result == null && albums.Result == null) return null;
        var tracks = top.Result is { } t ? await TidalTracksAsync(t.Refs.Where(r => r.Type == "tracks").Take(10).Select(r => r.Id)).ConfigureAwait(false) : null;
        var albumList = albums.Result is { } a ? await TidalAlbumsAsync(a.Refs.Where(r => r.Type == "albums").Select(r => r.Id)).ConfigureAwait(false) : [];
        return new TidalDetail(artist.Result.FirstOrDefault() ?? item, tracks ?? [], albumList, "Artist", Similar: similar.Result, Radio: radio.Result);
    }

    private async Task<TidalDetail?> TidalMyTracksAsync(TidalItem item)
    {
        if (await TidalAllRefsAsync(CollectionPath("track"), [("sort", "-addedAt")], TidalMostTracks).ConfigureAwait(false) is not { } refs) return null;
        foreach (var r in refs) _tidalCollected[$"track/{r.Id}"] = true;
        if (await TidalTracksAsync(refs.Where(r => r.Type == "tracks").Select(r => r.Id)).ConfigureAwait(false) is not { } tracks) return null;
        return new TidalDetail(item, tracks, [], tracks.Count >= TidalMostTracks ? $"Your {TidalMostTracks} most recently added songs" : Songs(tracks.Count));
    }
}
