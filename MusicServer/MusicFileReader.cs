namespace WiimControl;

static class MusicFileReader
{
    private static readonly char[] GenreSeparators = [';', '/', '\0'];

    private sealed class ReadOnlyFile(string path) : TagLib.File.IFileAbstraction
    {
        public string Name => path;
        public Stream ReadStream { get; } = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        public Stream WriteStream => throw new NotSupportedException();
        public void CloseStream(Stream stream) => stream.Dispose();
    }

    internal static MusicTrack Read(FileInfo file)
    {
        string name = Path.GetFileNameWithoutExtension(file.Name);
        var plain = new MusicTrack(file.FullName, file.Length, file.LastWriteTimeUtc, name, string.Empty, string.Empty, string.Empty, [], 0, 0, 0, 0, 0, 0, 0, 0, false);
        ReadOnlyFile? source = null;
        try
        {
            source = new ReadOnlyFile(file.FullName);
            using var tags = TagLib.File.Create(source, TagLib.ReadStyle.Average | TagLib.ReadStyle.PictureLazy);
            var tag = tags.Tag;
            var sound = tags.Properties;
            return plain with
            {
                Title = Clean(tag.Title) is { Length: > 0 } title ? title : name,
                Artist = Names(tag.Performers),
                AlbumArtist = Names(tag.AlbumArtists),
                Album = Clean(tag.Album),
                Genres = tag.Genres.SelectMany(g => g.Split(GenreSeparators)).Select(Clean).Where(g => g.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                Year = (int)Math.Min(tag.Year, 9999), Disc = (int)Math.Min(tag.Disc, 999), Number = (int)Math.Min(tag.Track, 99999),
                DurationMs = Math.Max(0, (long)(sound?.Duration.TotalMilliseconds ?? 0)),
                BitRate = Math.Max(0, sound?.AudioBitrate ?? 0), SampleRate = Math.Max(0, sound?.AudioSampleRate ?? 0),
                Bits = Math.Max(0, sound?.BitsPerSample ?? 0), Channels = Math.Max(0, sound?.AudioChannels ?? 0),
                HasPicture = CoverOf(tag) != null
            };
        }
        catch (Exception ex) when (ex is not (IOException or UnauthorizedAccessException))
        {
            return plain;
        }
        finally
        {
            source?.ReadStream.Dispose();
        }
    }

    internal static byte[]? ReadCover(MusicTrack track)
    {
        if (track.HasPicture)
        {
            ReadOnlyFile? source = null;
            try
            {
                source = new ReadOnlyFile(track.Path);
                using var tags = TagLib.File.Create(source, TagLib.ReadStyle.PictureLazy);
                if (CoverOf(tags.Tag)?.Data.Data is { Length: > 0 } image) return image;
            }
            catch (Exception) { }
            finally
            {
                source?.ReadStream.Dispose();
            }
        }
        if (track.FolderCover.Length == 0) return null;
        try { return File.ReadAllBytes(track.FolderCover); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static TagLib.IPicture? CoverOf(TagLib.Tag tag)
    {
        var pictures = tag.Pictures.Where(p => p.Type != TagLib.PictureType.NotAPicture).ToList();
        return pictures.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? pictures.FirstOrDefault();
    }

    private static string Names(string[] names) => string.Join(", ", names.Select(Clean).Where(n => n.Length > 0));

    private static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        return new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
    }
}
