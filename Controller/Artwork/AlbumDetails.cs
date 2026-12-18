using System.Globalization;
using System.Text.Json;

namespace WiimControl;

internal sealed record AlbumCredit(string Role, string Names, string AllNames);

internal sealed record AlbumDetails(string Year, string Label, IReadOnlyList<string> Genres, int Disc, int Discs, int Track, int Tracks, int LengthMs,
    IReadOnlyList<AlbumCredit> Credits);

sealed partial class WiimController
{
    private const int MaxAlbumDetailsCached = 200;
    private const int MaxAlbumGenres = 2;
    private const int MaxPerformerRows = 3;
    private const int MaxCreditNames = 4;
    private static readonly HashSet<string> CreditModifiers = new(StringComparer.OrdinalIgnoreCase) { "additional", "guest", "solo", "minor", "co" };

    private sealed record ReleaseTrack(string Recording, string Title, int Disc, int Number, int DiscTracks);

    private sealed record ReleaseFacts(string Year, string Label, IReadOnlyList<string> Genres, IReadOnlyList<string> Producers,
        IReadOnlyList<ReleaseTrack> Tracks, int Discs, int LengthMs);

    private sealed record RecordingFacts(IReadOnlyList<string> Producers, IReadOnlyList<AlbumCredit> Writers,
        IReadOnlyList<AlbumCredit> Performers, IReadOnlyList<string> Genres);

    private readonly Dictionary<string, AlbumDetails?> _albumDetails = new();
    private readonly Dictionary<string, ReleaseFacts> _releaseFacts = new();
    private bool _nowPlayingAlbumDetails;

    internal bool NowPlayingAlbumDetails
    {
        get => _nowPlayingAlbumDetails;
        set
        {
            if (_nowPlayingAlbumDetails == value) return;
            _nowPlayingAlbumDetails = value;
            SaveConfig();
        }
    }

    internal async Task<(AlbumDetails? Details, bool Failed)> GetAlbumDetailsAsync(string title, string artist, string album)
    {
        if (SearchTitle(title).Length == 0 || ArtistNames(artist).Count == 0 || SearchTitle(album).Length == 0) return (null, false);
        string key = $"{Comparable(title)}\n{Comparable(artist)}\n{Comparable(album)}";
        lock (_albumDetails)
            if (_albumDetails.TryGetValue(key, out var known)) return (known, false);
        var (found, failed) = await FindAlbumRecordingAsync(title, artist, album).ConfigureAwait(false);
        AlbumDetails? details = null;
        if (found is { } match)
        {
            var recording = await RecordingFactsAsync(match.Recording).ConfigureAwait(false);
            var release = await ReleaseFactsAsync(match.Release, match.Group).ConfigureAwait(false);
            if (recording == null || release == null) return (null, true);
            details = CombineAlbumDetails(match.Recording, title, recording, release);
        }
        else if (failed) return (null, true);
        lock (_albumDetails)
        {
            if (_albumDetails.Count >= MaxAlbumDetailsCached) _albumDetails.Clear();
            _albumDetails[key] = details;
        }
        return (details, false);
    }

    private static AlbumDetails? CombineAlbumDetails(string recordingId, string title, RecordingFacts recording, ReleaseFacts release)
    {
        var wanted = TitleForms(title);
        var track = release.Tracks.FirstOrDefault(t => t.Recording == recordingId)
                    ?? release.Tracks.FirstOrDefault(t => TitleForms(t.Title).Any(f => wanted.Any(w => SameText(f, w))));
        var credits = new List<AlbumCredit>();
        var producers = recording.Producers.Count > 0 ? recording.Producers : release.Producers;
        if (producers.Count > 0) credits.Add(Credit("Produced by", producers));
        credits.AddRange(recording.Writers);
        credits.AddRange(recording.Performers.Take(MaxPerformerRows));
        var genres = release.Genres.Count > 0 ? release.Genres : recording.Genres;
        var details = new AlbumDetails(release.Year, release.Label, genres, track?.Disc ?? 0, release.Discs, track?.Number ?? 0, track?.DiscTracks ?? 0,
            release.LengthMs, credits);
        bool empty = details.Year.Length == 0 && details.Label.Length == 0 && genres.Count == 0 && details.Track == 0 && details.LengthMs == 0 && credits.Count == 0;
        return empty ? null : details;
    }

    private static AlbumCredit Credit(string role, IReadOnlyList<string> names) =>
        new(role, string.Join(", ", names.Take(MaxCreditNames)) + (names.Count > MaxCreditNames ? $" +{names.Count - MaxCreditNames}" : string.Empty),
            string.Join(", ", names));

    private async Task<((string Recording, string Release, string Group)? Found, bool Failed)> FindAlbumRecordingAsync(string title, string artist, string album)
    {
        string queryTitle = SearchTitle(title), queryAlbum = SearchTitle(album);
        var names = ArtistNames(artist);
        string artists = string.Join(" OR ", names.Select(n => "artist:" + LuceneQuoted(n)));
        string baseQuery = $"recording:{LuceneQuoted(queryTitle)} AND ({artists})";
        bool failed = false;
        foreach (string query in new[] { $"{baseQuery} AND release:{LuceneQuoted(queryAlbum)}", baseQuery })
        {
            var (doc, _) = await GetMusicBrainzJsonAsync(
                $"https://musicbrainz.org/ws/2/recording/?fmt=json&limit=25&query={Uri.EscapeDataString(query)}").ConfigureAwait(false);
            using var owned = doc;
            if (doc == null)
            {
                failed = true;
                continue;
            }
            if (BestAlbumRecording(doc.RootElement, title, artist, album) is { } found) return (found, false);
        }
        return (null, failed);
    }

    private static (string Recording, string Release, string Group)? BestAlbumRecording(JsonElement root, string title, string artist, string album)
    {
        var wantedTitles = TitleForms(title);
        var wantedArtists = ArtistForms(artist);
        string wantedAlbum = Comparable(album);
        bool wantsCompilation = Compilation.IsMatch(album);
        (string Recording, string Release, string Group)? best = null;
        int bestScore = int.MinValue;
        string bestDate = string.Empty;
        if (!root.TryGetProperty("recordings", out var recordings) || recordings.ValueKind != JsonValueKind.Array) return null;
        foreach (var recording in recordings.EnumerateArray())
        {
            if (!TitleForms(JsonText(recording, "title")).Any(t => wantedTitles.Any(w => SameText(t, w)))) continue;
            if (!CreditNames(recording).Any(n => ArtistForms(n).Any(a => wantedArtists.Any(w => SameArtist(a, w))))) continue;
            if (!recording.TryGetProperty("releases", out var releases) || releases.ValueKind != JsonValueKind.Array) continue;
            string recordingId = JsonText(recording, "id");
            foreach (var release in releases.EnumerateArray())
            {
                string releaseId = JsonText(release, "id");
                if (recordingId.Length == 0 || releaseId.Length == 0 || !SameText(Comparable(JsonText(release, "title")), wantedAlbum)) continue;
                int score = 0;
                if (JsonText(release, "status") == "Official") score += 4;
                string groupId = string.Empty;
                if (release.TryGetProperty("release-group", out var group))
                {
                    groupId = JsonText(group, "id");
                    if (JsonText(group, "primary-type") is "Album" or "EP" or "Single") score += 2;
                    bool secondary = group.TryGetProperty("secondary-types", out var types) && types.ValueKind == JsonValueKind.Array && types.GetArrayLength() > 0;
                    if (!secondary || wantsCompilation) score += 2;
                }
                string date = JsonText(release, "date");
                if (date.Length > 0) score += 1;
                bool earlier = date.Length > 0 && (bestDate.Length == 0 || string.CompareOrdinal(date, bestDate) < 0);
                if (score > bestScore || score == bestScore && earlier)
                {
                    best = (recordingId, releaseId, groupId);
                    bestScore = score;
                    bestDate = date;
                }
            }
        }
        return best;
    }

    private async Task<RecordingFacts?> RecordingFactsAsync(string id)
    {
        var (doc, _) = await GetMusicBrainzJsonAsync(
            $"https://musicbrainz.org/ws/2/recording/{id}?fmt=json&inc=artist-rels+work-rels+work-level-rels+genres").ConfigureAwait(false);
        using var owned = doc;
        if (doc == null) return null;
        var root = doc.RootElement;
        var producers = new List<string>();
        var composers = new List<string>();
        var lyricists = new List<string>();
        var writers = new List<string>();
        var performers = new List<(string Role, List<string> Names)>();
        foreach (var relation in Relations(root))
        {
            string type = JsonText(relation, "type");
            string targetType = JsonText(relation, "target-type");
            if (targetType == "work" && type == "performance" && relation.TryGetProperty("work", out var work))
            {
                foreach (var workRelation in Relations(work))
                {
                    if (JsonText(workRelation, "target-type") != "artist" || RelationArtist(workRelation) is not { Length: > 0 } person) continue;
                    var list = JsonText(workRelation, "type") switch
                    {
                        "composer" => composers,
                        "lyricist" => lyricists,
                        "writer" => writers,
                        _ => null
                    };
                    AddName(list, person);
                }
                continue;
            }
            if (targetType != "artist" || RelationArtist(relation) is not { Length: > 0 } name) continue;
            if (type == "producer")
            {
                AddName(producers, name);
                continue;
            }
            string? role = PerformerRole(type, RelationAttributes(relation));
            if (role == null) continue;
            var row = performers.FirstOrDefault(p => p.Role == role);
            if (row.Names == null)
            {
                row = (role, new List<string>());
                performers.Add(row);
            }
            AddName(row.Names, name);
        }
        var writerCredits = new List<AlbumCredit>();
        if (lyricists.Count > 0 && composers.Count > 0 && !lyricists.ToHashSet().SetEquals(composers))
        {
            writerCredits.Add(Credit("Music by", composers.Union(writers).ToList()));
            writerCredits.Add(Credit("Lyrics by", lyricists.Union(writers).ToList()));
        }
        else if (writers.Count > 0 || lyricists.Count > 0)
            writerCredits.Add(Credit("Written by", writers.Union(composers).Union(lyricists).ToList()));
        else if (composers.Count > 0)
            writerCredits.Add(Credit("Composed by", composers));
        var performerCredits = performers
            .OrderBy(p => p.Role is "Lead vocals" or "Vocals" ? 0 : p.Role.Contains("vocal", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .Select(p => Credit(p.Role, p.Names))
            .ToList();
        return new RecordingFacts(producers, writerCredits, performerCredits, TopGenres(root));
    }

    private async Task<ReleaseFacts?> ReleaseFactsAsync(string id, string groupId)
    {
        lock (_releaseFacts)
            if (_releaseFacts.TryGetValue(id, out var known)) return known;
        var (doc, _) = await GetMusicBrainzJsonAsync(
            $"https://musicbrainz.org/ws/2/release/{id}?fmt=json&inc=labels+recordings+release-groups+genres+artist-rels").ConfigureAwait(false);
        using var owned = doc;
        if (doc == null) return null;
        var root = doc.RootElement;
        string date = string.Empty;
        if (root.TryGetProperty("release-group", out var group))
        {
            date = JsonText(group, "first-release-date");
            if (groupId.Length == 0) groupId = JsonText(group, "id");
        }
        if (date.Length == 0) date = JsonText(root, "date");
        string year = date.Length >= 4 && int.TryParse(date[..4], out _) ? date[..4] : string.Empty;
        var labels = new List<string>();
        if (root.TryGetProperty("label-info", out var labelInfo) && labelInfo.ValueKind == JsonValueKind.Array)
            foreach (var info in labelInfo.EnumerateArray())
                if (info.TryGetProperty("label", out var label) && JsonText(label, "name") is { Length: > 0 } labelName && !labelName.StartsWith('['))
                    AddName(labels, labelName);
        var producers = new List<string>();
        foreach (var relation in Relations(root))
            if (JsonText(relation, "type") == "producer" && RelationArtist(relation) is { Length: > 0 } producer)
                AddName(producers, producer);
        var tracks = new List<ReleaseTrack>();
        int discs = 0;
        long length = 0;
        if (root.TryGetProperty("media", out var media) && media.ValueKind == JsonValueKind.Array)
            foreach (var medium in media.EnumerateArray())
            {
                discs++;
                int disc = JsonInt(medium, "position") is > 0 and var position ? position : discs;
                if (!medium.TryGetProperty("tracks", out var list) || list.ValueKind != JsonValueKind.Array) continue;
                int count = JsonInt(medium, "track-count") is > 0 and var total ? total : list.GetArrayLength();
                foreach (var track in list.EnumerateArray())
                {
                    length += JsonInt(track, "length");
                    string recording = track.TryGetProperty("recording", out var rec) ? JsonText(rec, "id") : string.Empty;
                    tracks.Add(new ReleaseTrack(recording, JsonText(track, "title"), disc, JsonInt(track, "position"), count));
                }
            }
        var genres = TopGenres(root);
        if (genres.Count == 0 && groupId.Length > 0)
        {
            var (groupDoc, _) = await GetMusicBrainzJsonAsync(
                $"https://musicbrainz.org/ws/2/release-group/{groupId}?fmt=json&inc=genres").ConfigureAwait(false);
            using var ownedGroup = groupDoc;
            if (groupDoc != null) genres = TopGenres(groupDoc.RootElement);
        }
        var facts = new ReleaseFacts(year, string.Join(" / ", labels.Take(2)), genres, producers, tracks, discs,
            (int)Math.Min(length, int.MaxValue));
        lock (_releaseFacts)
        {
            if (_releaseFacts.Count >= MaxAlbumDetailsCached) _releaseFacts.Clear();
            _releaseFacts[id] = facts;
        }
        return facts;
    }

    private static string? PerformerRole(string type, List<string> attributes)
    {
        var kinds = attributes.Where(a => !CreditModifiers.Contains(a)).ToList();
        string? role = type switch
        {
            "vocal" => kinds.Count > 0 ? kinds[0] : "vocals",
            "instrument" => kinds.Count > 0 ? kinds[0] : "instruments",
            "performer" => "performers",
            "conductor" => "conductor",
            "performing orchestra" => "orchestra",
            _ => null
        };
        if (role == null) return null;
        if (type == "vocal" && !role.Contains("vocal", StringComparison.OrdinalIgnoreCase)) role += " vocals";
        return Capitalized(RoleBrackets.Replace(role, string.Empty).Trim());
    }

    private static readonly System.Text.RegularExpressions.Regex RoleBrackets = new(@"\s*\([^)]*\)");

    private static string Capitalized(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];

    private static List<string> TopGenres(JsonElement root)
    {
        if (!root.TryGetProperty("genres", out var genres) || genres.ValueKind != JsonValueKind.Array) return [];
        return genres.EnumerateArray()
            .Select(g => (Name: JsonText(g, "name"), Count: JsonInt(g, "count")))
            .Where(g => g.Name.Length > 0 && g.Count > 0)
            .OrderByDescending(g => g.Count)
            .Take(MaxAlbumGenres)
            .Select(g => Capitalized(g.Name))
            .ToList();
    }

    private static IEnumerable<JsonElement> Relations(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty("relations", out var relations) && relations.ValueKind == JsonValueKind.Array
            ? relations.EnumerateArray()
            : [];

    private static string RelationArtist(JsonElement relation) =>
        relation.TryGetProperty("artist", out var artist) ? JsonText(artist, "name") : string.Empty;

    private static List<string> RelationAttributes(JsonElement relation) =>
        relation.TryGetProperty("attributes", out var attributes) && attributes.ValueKind == JsonValueKind.Array
            ? attributes.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.String).Select(a => a.GetString() ?? string.Empty)
                .Where(a => a.Length > 0).ToList()
            : [];

    private static int JsonInt(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int number) ? number : 0;

    private static void AddName(List<string>? names, string name)
    {
        if (names != null && !names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
    }
}
