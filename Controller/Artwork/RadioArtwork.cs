using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private const string InternetRadioAlbum = "Internet radio";
    private const int RadioArtLinkCacheSize = 200;
    private readonly ConcurrentDictionary<string, bool> _stationGivesArtwork = new();
    private readonly ConcurrentDictionary<string, byte> _radioArtProbing = new();
    private readonly HashSet<string> _radioLookups = [];

    private static readonly string[] RadioVendorWords = ["radio", "tunein", "vtuner", "hotmix"];
    private static readonly Regex StationTalk = new(
        @"\bwww\.|https?://|\.(com|net|org|fm|co\.uk|radio)\b|\b\d{2,3}([.,]\d{1,2})?\s*(fm|mhz)\b|\b(fm|dab)\s*\d{2,3}\b|" +
        @"\byou(?:'re| are) listening\b|\bcommercial break\b|\badvert(isement)?s?\b|\bstation id\b",
        RegexOptions.IgnoreCase);

    internal static bool IsInternetRadio(DeviceStatus status) =>
        status.DurationMs <= 0 &&
        (status.Album.Trim().Equals(InternetRadioAlbum, StringComparison.OrdinalIgnoreCase) || IsRadioVendor(status.Vendor));

    private static readonly Regex ItemTag = new(@"<item\b[^>]*>", RegexOptions.IgnoreCase);
    private static readonly Regex TagAttribute = new(@"(\w+)\s*=\s*""([^""]*)""");

    internal static string RadioStationOf(string metadata)
    {
        if (ItemTag.Match(metadata) is not { Success: true } item) return string.Empty;
        var attributes = TagAttribute.Matches(item.Value).ToDictionary(m => m.Groups[1].Value.ToLowerInvariant(), m => m.Groups[2].Value);
        if (attributes.GetValueOrDefault("type") is not { } type || !(type.Equals("radio", StringComparison.OrdinalIgnoreCase) || type.Equals("station", StringComparison.OrdinalIgnoreCase))) return string.Empty;
        string name = System.Net.WebUtility.HtmlDecode(attributes.GetValueOrDefault("name") ?? string.Empty).Trim();
        return name.Equals("unknow", StringComparison.OrdinalIgnoreCase) || name.Equals("unknown", StringComparison.OrdinalIgnoreCase) ? string.Empty : name;
    }

    internal static string RadioStation(DeviceStatus status) =>
        status.StationName.Length > 0 ? status.StationName
        : status.Album.Trim().Equals(InternetRadioAlbum, StringComparison.OrdinalIgnoreCase) ? status.Artist.Trim()
        : string.Empty;

    internal static bool IsRadioVendor(string vendor)
    {
        string key = vendor.Replace(" ", string.Empty).Replace("_", string.Empty).Replace(".", string.Empty).ToLowerInvariant();
        return key.Length > 0 && !key.Contains(':') && !key.Contains('/') && RadioVendorWords.Any(key.Contains);
    }

    private const int BlurbArtistLength = 120;
    private const int BlurbTitleLength = 150;
    private static readonly TimeSpan RadioSongHold = TimeSpan.FromMinutes(10);
    private readonly ConcurrentDictionary<string, (DateTime At, int Mode, string Vendor, string Title, string Artist, string Album, bool Split)> _radioLastSong = new();
    private static readonly TimeSpan StationCoverHold = TimeSpan.FromMinutes(30);
    private readonly ConcurrentDictionary<string, (string Cover, DateTime At)> _stationLastCover = new();
    private static readonly TimeSpan QueueLogoHold = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<string, (string Key, DateTime At, string Logo)> _queueLogos = new();

    internal static string QueueLogoOf(string queueContext, string vendor)
    {
        try
        {
            var info = XDocument.Parse(queueContext).Root?.Element("ListInfo");
            if (info?.Element("SourceName")?.Value.Trim().Equals(vendor.Trim(), StringComparison.OrdinalIgnoreCase) != true) return string.Empty;
            string logo = info.Element("PicUrl")?.Value.Trim() ?? string.Empty;
            return logo.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || logo.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? logo : string.Empty;
        }
        catch (XmlException) { return string.Empty; }
    }

    private async Task<string> RadioQueueLogoAsync(string ip, string vendor, string station)
    {
        string key = $"{vendor}|{station}";
        if (_queueLogos.TryGetValue(ip, out var known) && known.Key == key && DateTime.UtcNow - known.At < QueueLogoHold) return known.Logo;
        var response = await QueueCallAsync(ip, "BrowseQueue", ("QueueName", CurrentQueue)).ConfigureAwait(false);
        string logo = QueueLogoOf(Child(response, "QueueContext"), vendor);
        _queueLogos[ip] = (key, DateTime.UtcNow, logo);
        return logo;
    }

    internal static bool IsStationBlurb(string title, string artist) =>
        title.Contains('\n') || title.Length > BlurbTitleLength || artist.Contains('\n') || artist.Length > BlurbArtistLength;

    internal static string RadioArtist(string artist) => artist.TrimStart('/', ' ', '\t').Trim();

    internal static (string Title, string Artist, string Album, bool Stale)? RadioTitleParts(string station, string title, string artist, string album)
    {
        string plain = NormalizePunctuation(title).Trim();
        bool spaced = TitleDash.IsMatch(plain);
        var parts = (spaced ? TitleDash.Split(plain) : UnspacedHyphen.Split(plain)).Select(p => p.Trim()).ToList();
        if (parts.Count < 2 || parts.Any(p => !p.Any(char.IsLetterOrDigit))) return null;
        string first = Comparable(parts[0]), named = Comparable(artist);
        bool missing = named.Length == 0 || named == Comparable(station) || artist.Trim().Equals(InternetRadioAlbum, StringComparison.OrdinalIgnoreCase) ||
            (station.Trim().Length == 0 && album.Trim().Equals(InternetRadioAlbum, StringComparison.OrdinalIgnoreCase));
        bool inTitle = !missing && (first.Contains(named, StringComparison.Ordinal) || named.Contains(first, StringComparison.Ordinal));
        bool songLike = !missing && !inTitle && named != Comparable(title) && LooksLikeSong(artist);
        bool stale = !missing && !inTitle && (parts.Count >= 3 || songLike);
        bool apply = parts.Count >= 3 || spaced ? missing || inTitle || stale : stale;
        if (!apply) return null;
        bool withAlbum = parts.Count >= 3;
        string song = string.Join(spaced ? " - " : "-", parts.Skip(1).Take(parts.Count - (withAlbum ? 2 : 1)));
        return (song, parts[0], withAlbum && IsPlaceholderAlbum(album) ? parts[^1] : album, stale);
    }

    private static bool LooksLikeSong(string text)
    {
        string plain = NormalizePunctuation(text).Trim();
        var parts = TitleDash.IsMatch(plain) ? TitleDash.Split(plain, 2) : UnspacedHyphen.Split(plain, 2);
        return parts.Length == 2 && parts.All(p => p.Any(char.IsLetterOrDigit));
    }

    private static bool IsPlaceholderAlbum(string album) =>
        album.Trim() is "" || album.Trim().Equals("unknown", StringComparison.OrdinalIgnoreCase) ||
        album.Trim().Equals("unknow", StringComparison.OrdinalIgnoreCase) || album.Trim().Equals(InternetRadioAlbum, StringComparison.OrdinalIgnoreCase);

    private (string Title, string Artist, string Album, bool Split, bool StaleArt) RadioSongShown(string ip, int mode, int durationMs, string vendor, string station,
        string title, string artist, string album)
    {
        if (durationMs > 0 || !IsRadioVendor(vendor)) return (title, artist, album, false, false);
        artist = RadioArtist(artist);
        if (IsStationBlurb(title, artist))
            return _radioLastSong.TryGetValue(ip, out var last) && last.Mode == mode && last.Vendor == vendor && DateTime.UtcNow - last.At < RadioSongHold
                ? (last.Title, last.Artist, last.Album, last.Split, false)
                : (title, artist, album, false, false);
        bool split = false, stale = false;
        if (RadioTitleParts(station, title, artist, album) is { } song)
        {
            (title, artist, album, stale) = song;
            split = true;
        }
        if (title.Length > 0) _radioLastSong[ip] = (DateTime.UtcNow, mode, vendor, title, artist, album, split);
        return (title, artist, album, split, stale);
    }

    internal static bool IsStationTalk(string title, string album)
    {
        if (StationTalk.IsMatch(title)) return true;
        string station = Comparable(album);
        return station.Length > 0 && !album.Trim().Equals(InternetRadioAlbum, StringComparison.OrdinalIgnoreCase) && Comparable(title) == station;
    }

    internal static (string Title, string Artist)? RadioSong(string title, string artist)
    {
        title = System.Net.WebUtility.HtmlDecode(title).Trim();
        artist = System.Net.WebUtility.HtmlDecode(artist).Trim();
        if (StationTalk.IsMatch(artist)) artist = string.Empty;
        if (title.Length == 0) return null;
        if (artist.Length > 0) return (title, artist);
        var parts = TitleDash.Split(NormalizePunctuation(title), 2);
        if (parts.Length == 2 && parts[0].Trim().Length > 0 && parts[1].Trim().Length > 0) return (parts[1].Trim(), parts[0].Trim());
        return HyphenCandidates(title).FirstOrDefault() is { Artist.Length: > 0 } split ? (title, split.Artist) : null;
    }

    internal DeviceStatus WithOnlineArtwork(DeviceStatus status)
    {
        if (!_onlineArtwork) return status;
        if (IsInternetRadio(status)) return WithRadioArtwork(status);
        if (status.ArtUrl.Trim().Length > 0 || status.Title.Trim().Length == 0 || status.Artist.Trim().Length == 0) return status;
        var track = new ComputerTrack(string.Empty, status.Title.Trim(), status.Artist.Trim(), status.Album.Trim(), status.IsPlaying, 0, 0,
            DateTime.UtcNow, string.Empty, null);
        _radioLookups.Add(OnlineArtworkKey(track));
        return OnlineArtworkFor(track) is { Length: > 0 } cover ? status with { ArtUrl = cover } : status;
    }

    private DeviceStatus WithRadioArtwork(DeviceStatus status)
    {
        if (!_onlineArtwork || !IsInternetRadio(status) || IsStationTalk(status.Title, status.RadioSplit ? string.Empty : status.Album) ||
            IsStationBlurb(status.Title, status.Artist)) return status;
        if (RadioSong(status.Title, status.Artist) is not var (songTitle, songArtist)) return status;
        string link = status.ArtUrl.Trim();
        if (link.Length > 0 && !link.StartsWith(ComputerArtPrefix, StringComparison.Ordinal))
        {
            if (!_stationGivesArtwork.TryGetValue(link, out bool stationArt))
            {
                if (_radioArtProbing.TryAdd(link, 0)) _ = ProbeRadioArtLinkAsync(link);
                return status with { ArtUrl = string.Empty };
            }
            if (stationArt) return status;
        }
        var track = new ComputerTrack(string.Empty, songTitle, songArtist, status.RadioSplit ? status.Album : string.Empty, status.IsPlaying, 0, 0, DateTime.UtcNow,
            string.Empty, null);
        _radioLookups.Add(OnlineArtworkKey(track));
        string? found = OnlineArtworkFor(track, bothOrders: !status.RadioSplit);
        bool stationPicture = link.Length > 0 && !link.StartsWith(ComputerArtPrefix, StringComparison.Ordinal);
        string logo = status.QueueLogo.Length > 0 ? status.QueueLogo : stationPicture ? link : string.Empty;
        if (found is { Length: > 0 } cover)
        {
            if (stationPicture) _stationLastCover[link] = (cover, DateTime.UtcNow);
            return status with { ArtUrl = cover, StationLogo = logo == cover ? string.Empty : logo };
        }
        if (found != null && stationPicture && _stationLastCover.TryGetValue(link, out var last) && DateTime.UtcNow - last.At < StationCoverHold)
            return status with { ArtUrl = last.Cover, StationLogo = logo == last.Cover ? string.Empty : logo };
        if (found is { Length: 0 } && stationPicture) return status with { ArtUrl = string.Empty };
        return status;
    }

    private async Task ProbeRadioArtLinkAsync(string link)
    {
        bool stationArt = false;
        try
        {
            var bytes = await HttpFor(link).GetByteArrayAsync(link).ConfigureAwait(false);
            if (LooksLikeJson(bytes))
            {
                var (apple, picture) = ParseStationArtwork(bytes);
                stationArt = apple != null || picture != null;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException) { }
        if (_stationGivesArtwork.Count >= RadioArtLinkCacheSize) _stationGivesArtwork.Clear();
        _stationGivesArtwork[link] = stationArt;
        _radioArtProbing.TryRemove(link, out _);
        RefreshRadioArtwork();
    }

    private void RefreshRadioArtwork() => Dispatcher.UIThread.Post(() =>
    {
        _settingsWindow?.OnComputerPlaybackChanged();
        if (LocalRadio) NotifyLocalPlayer();
        foreach (var window in _miniPlayers.Values.ToList()) window.RefreshNow();
        _ = RefreshNowPlayingAsync();
    });
}
