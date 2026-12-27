namespace WiimControl;

internal sealed record PlayedSong(string Title, string Artist, string Album, string ArtUrl)
{
    internal string Key => $"{Title.Trim()}\n{Artist.Trim()}".ToUpperInvariant();

    internal bool Same(PlayedSong? other) => other != null && Key == other.Key;
}

internal sealed class PlayHistory
{
    private const int Limit = 8;
    internal static readonly TimeSpan LateArtist = TimeSpan.FromSeconds(4);
    private readonly Dictionary<string, (List<PlayedSong> Songs, DateTime Since)> _devices = [];

    internal void Note(string ip, PlayedSong song, DateTime now)
    {
        if (song.Title.Trim().Length == 0) return;
        if (!_devices.TryGetValue(ip, out var device))
        {
            _devices[ip] = ([song], now);
            return;
        }
        var songs = device.Songs;
        var last = songs[^1];
        if (last.Same(song))
        {
            if (last.ArtUrl.Length == 0 && song.ArtUrl.Length > 0) songs[^1] = song;
            return;
        }
        bool late = now - device.Since < LateArtist && last.Title.Trim().Equals(song.Title.Trim(), StringComparison.OrdinalIgnoreCase);
        if (late) songs[^1] = song;
        else if (songs.Count > 1 && songs[^2].Same(song)) songs.RemoveAt(songs.Count - 1);
        else songs.Add(song);
        if (songs.Count > Limit) songs.RemoveAt(0);
        _devices[ip] = (songs, now);
    }

    internal void SetArt(string ip, string url)
    {
        if (url.Length > 0 && _devices.TryGetValue(ip, out var device)) device.Songs[^1] = device.Songs[^1] with { ArtUrl = url };
    }

    internal void Forget(string ip, PlayedSong song)
    {
        if (_devices.TryGetValue(ip, out var device) && device.Songs.Count > 1 && device.Songs[^2].Same(song)) device.Songs.RemoveAt(device.Songs.Count - 2);
    }

    internal List<PlayedSong> Before(string ip) => _devices.TryGetValue(ip, out var device) ? device.Songs[..^1] : [];

    internal HashSet<string> Keys() => _devices.Values.SelectMany(d => d.Songs).Select(s => s.Key).ToHashSet();
}
