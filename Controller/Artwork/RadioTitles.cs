using System.Text.RegularExpressions;

namespace WiimControl;

sealed partial class WiimController
{
    private const int MinAlbumLetters = 3;
    private const int MaxHyphenAlbumLookups = 2;
    private static readonly Regex SpacedDash = new(@"\s-\s");
    private static readonly Regex UnspacedHyphen = new(@"(?<=\S)-(?=\S)");
    private static readonly Regex NotTheRealAlbum = new(@"\b(unofficial|tribute|karaoke|cover|lofi|lo-fi|inspired by)\b", RegexOptions.IgnoreCase);

    internal static List<(string Artist, string Title, string Album)> RadioCandidates(string title, string artist)
    {
        var fromTitle = HyphenCandidates(title);
        if (fromTitle.Any(c => c.Album.Length > 0)) return fromTitle;
        var candidates = new List<(string Artist, string Title, string Album)>();
        string station = NormalizePunctuation(artist).Trim();
        if (UnspacedHyphen.IsMatch(station))
            candidates.AddRange(HyphenCandidates($"{station} - {NormalizePunctuation(title).Trim()}", keepSpacedDashes: true).Where(c => c.Album.Length > 0));
        candidates.AddRange(fromTitle);
        return candidates.Distinct().ToList();
    }

    internal static List<(string Artist, string Title, string Album)> HyphenCandidates(string title, bool keepSpacedDashes = false)
    {
        var candidates = new List<(string Artist, string Title, string Album)>();
        string text = NormalizePunctuation(title).Trim();
        if (!keepSpacedDashes && SpacedDash.IsMatch(text)) return candidates;
        var parts = UnspacedHyphen.Split(text).Select(p => p.Trim()).ToArray();
        if (parts.Length < 2 || parts.Any(p => p.Length == 0)) return candidates;
        string Join(int from, int to) => string.Join("-", parts[from..to]);
        void Add(int songStart, int albumStart)
        {
            if (songStart < 1 || albumStart <= songStart || albumStart > parts.Length) return;
            candidates.Add((Join(0, songStart), Join(songStart, albumStart), Join(albumStart, parts.Length)));
        }
        int count = parts.Length;
        if (count == 2) Add(1, 2);
        else
        {
            Add(1, count - 1);
            if (count >= 4) Add(2, count - 1);
            Add(1, count);
        }
        return candidates;
    }

    private async Task<(string? Url, bool Limited)> FindAlbumArtworkAsync(string album, string artist)
    {
        string wanted = Comparable(album);
        if (wanted.Length < MinAlbumLetters) return (string.Empty, false);
        var artists = ArtistForms(artist);
        string Pick(IEnumerable<(string Title, string Artist, string Art)> results)
        {
            string fallback = string.Empty;
            foreach (var result in results)
            {
                if (result.Art.Length == 0 || NotTheRealAlbum.IsMatch(result.Title) || Compilation.IsMatch(result.Title)) continue;
                if (!SameText(Comparable(result.Title), wanted)) continue;
                bool soundtrack = SoundtrackAlbum.IsMatch(result.Title);
                if (!soundtrack && !ArtistForms(result.Artist).Any(a => artists.Any(w => SameArtist(a, w)))) continue;
                if (OriginalRecording.IsMatch(result.Title)) return result.Art;
                if (fallback.Length == 0) fallback = result.Art;
            }
            return fallback;
        }

        string query = Uri.EscapeDataString(album.Trim());
        var (deezer, deezerLimited) = await GetOnlineJsonAsync($"https://api.deezer.com/search/album?limit=25&q={query}").ConfigureAwait(false);
        string? found = null;
        using (deezer)
        {
            if (deezer?.RootElement is { ValueKind: System.Text.Json.JsonValueKind.Object } root && root.TryGetProperty("data", out var data) &&
                data.ValueKind == System.Text.Json.JsonValueKind.Array)
                found = Pick(data.EnumerateArray().Select(r => (JsonText(r, "title"),
                    r.TryGetProperty("artist", out var a) ? JsonText(a, "name") : string.Empty, JsonText(r, "cover_xl"))));
        }
        if (found is { Length: > 0 }) return (found, false);

        var (apple, appleLimited) = await GetOnlineJsonAsync(
            $"https://itunes.apple.com/search?term={query}&media=music&entity=album&limit=25&country={ArtworkCountry.Value}").ConfigureAwait(false);
        using (apple)
        {
            if (apple?.RootElement is { ValueKind: System.Text.Json.JsonValueKind.Object } root && root.TryGetProperty("results", out var results) &&
                results.ValueKind == System.Text.Json.JsonValueKind.Array)
                found = Pick(results.EnumerateArray().Select(r => (JsonText(r, "collectionName"), JsonText(r, "artistName"),
                    Regex.Replace(JsonText(r, "artworkUrl100"), @"\d+x\d+bb\.", "600x600bb."))));
        }
        if (found is { Length: > 0 } || !_onlineArtwork) return (found, false);

        var musicBrainz = await FindMusicBrainzAlbumArtworkAsync(album, artist).ConfigureAwait(false);
        if (musicBrainz.Url is { Length: > 0 }) return (musicBrainz.Url, false);
        bool nobodyAnswered = deezer == null && apple == null && musicBrainz.Url == null;
        return (nobodyAnswered ? null : string.Empty, deezerLimited || appleLimited || musicBrainz.Busy);
    }

    private async Task<(string? Url, bool Busy)> FindMusicBrainzAlbumArtworkAsync(string album, string artist)
    {
        var names = ArtistNames(artist);
        string query = $"releasegroup:{LuceneQuoted(album.Trim())}" +
                       (names.Count > 0 ? $" AND ({string.Join(" OR ", names.Select(n => "artist:" + LuceneQuoted(n)))})" : string.Empty);
        var (doc, status) = await GetMusicBrainzJsonAsync(
            $"https://musicbrainz.org/ws/2/release-group/?fmt=json&limit=10&query={Uri.EscapeDataString(query)}").ConfigureAwait(false);
        using var owned = doc;
        if (doc == null) return (null, status == System.Net.HttpStatusCode.ServiceUnavailable);
        string wanted = Comparable(album);
        var artists = ArtistForms(artist);
        var groups = new List<string>();
        if (doc.RootElement.TryGetProperty("release-groups", out var found) && found.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var group in found.EnumerateArray())
            {
                string title = JsonText(group, "title");
                if (!SameText(Comparable(title), wanted) || NotTheRealAlbum.IsMatch(title) || Compilation.IsMatch(title)) continue;
                bool byArtist = CreditNames(group).Any(n => ArtistForms(n).Any(a => artists.Any(w => SameArtist(a, w))));
                if (!byArtist && !IsSoundtrackGroup(group)) continue;
                if (JsonText(group, "id") is { Length: > 0 } id) groups.Add(id);
            }
        foreach (string group in groups.Take(MaxCoverChecks))
        {
            if (!_onlineArtwork) break;
            string cover = $"https://coverartarchive.org/release-group/{group}/front-500";
            if (await CoverExistsAsync(cover).ConfigureAwait(false)) return (cover, false);
        }
        return (string.Empty, false);
    }
}
