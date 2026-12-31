using System.Security.Cryptography;
using System.Text;

namespace WiimControl;

sealed record MusicTrack(string Path, long Size, DateTime Modified, string Title, string Artist, string AlbumArtist, string Album, string[] Genres,
    int Year, int Disc, int Number, long DurationMs, int BitRate, int SampleRate, int Bits, int Channels, bool HasPicture)
{
    private string? _id;

    [System.Text.Json.Serialization.JsonIgnore] public string Id => _id ??= MusicIds.Of("tr", Path);
    [System.Text.Json.Serialization.JsonIgnore] public string FolderCover { get; init; } = string.Empty;
    [System.Text.Json.Serialization.JsonIgnore] public bool HasCover => HasPicture || FolderCover.Length > 0;
    [System.Text.Json.Serialization.JsonIgnore] public string MainArtist => AlbumArtist.Length > 0 ? AlbumArtist : Artist;
}

static class MusicIds
{
    internal static string Of(string kind, string key) =>
        $"{kind}-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 10))}";
}
