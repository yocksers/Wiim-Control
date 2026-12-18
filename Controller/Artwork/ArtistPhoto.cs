using System.Text.Json;

namespace WiimControl;

sealed partial class WiimController
{
    private const int MaxArtistPhotoSearches = 2;
    private bool _artistPhotoFallback = true;

    internal bool ArtistPhotoFallback
    {
        get => _artistPhotoFallback;
        set
        {
            if (_artistPhotoFallback == value) return;
            _artistPhotoFallback = value;
            SaveConfig();
            _onlineArtworkFound.Clear();
            _onlineArtworkOrder.Clear();
            _onlineArtworkRetryAt.Clear();
            SetComputerTrack(_computerTrack);
            RefreshRadioArtwork();
            if (LocalNowPlaying != null) NotifyLocalPlayer();
        }
    }

    private async Task<(string? Url, bool Limited)> FindArtistPhotoAsync(IEnumerable<string> artists)
    {
        bool unanswered = false, limited = false;
        var names = artists.Select(a => a.Trim()).Where(a => Comparable(a).Length > 0).DistinctBy(Comparable).Take(MaxArtistPhotoSearches).ToList();
        foreach (string name in names)
        {
            if (!_onlineArtwork || !_artistPhotoFallback) break;
            var (doc, quota) = await GetOnlineJsonAsync($"https://api.deezer.com/search/artist?limit=10&q={Uri.EscapeDataString(name)}").ConfigureAwait(false);
            using var owned = doc;
            limited |= quota;
            if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Object || doc.RootElement.TryGetProperty("error", out _))
            {
                unanswered = true;
                if (doc != null) limited |= IsDeezerQuotaError(doc.RootElement);
                continue;
            }
            if (!doc.RootElement.TryGetProperty("data", out var results) || results.ValueKind != JsonValueKind.Array) continue;
            if (BestArtistPhoto(name, results.EnumerateArray().Select(r => (JsonText(r, "name"), JsonText(r, "picture_xl")))) is { Length: > 0 } photo)
                return (photo, false);
        }
        return (unanswered ? null : string.Empty, limited);
    }

    private const int ArtistSnapshotCacheSize = 100;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _artistSnapshots = new();

    internal async Task<string?> ArtistSnapshotUrlAsync(string artist)
    {
        string name = artist.Trim();
        if (!_onlineArtwork || Comparable(name).Length == 0) return null;
        if (_artistSnapshots.TryGetValue(name, out var known)) return known;
        var (doc, _) = await GetOnlineJsonAsync($"https://api.deezer.com/search/artist?limit=10&q={Uri.EscapeDataString(name)}").ConfigureAwait(false);
        using var owned = doc;
        if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Object || doc.RootElement.TryGetProperty("error", out _)) return null;
        string photo = doc.RootElement.TryGetProperty("data", out var results) && results.ValueKind == JsonValueKind.Array
            ? BestArtistPhoto(name, results.EnumerateArray().Select(r => (JsonText(r, "name"), JsonText(r, "picture_xl"))))
            : string.Empty;
        if (_artistSnapshots.Count >= ArtistSnapshotCacheSize) _artistSnapshots.Clear();
        _artistSnapshots[name] = photo;
        return photo;
    }

    internal static string BestArtistPhoto(string wanted, IEnumerable<(string Name, string Picture)> results)
    {
        var wantedForms = ArtistForms(wanted);
        foreach (var (name, picture) in results)
        {
            if (picture.Length == 0 || picture.Contains("/artist//", StringComparison.Ordinal)) continue;
            if (ArtistForms(name).Any(a => wantedForms.Any(w => a == w))) return picture;
        }
        return string.Empty;
    }
}
