using System.Globalization;
using System.Text.RegularExpressions;

namespace WiimControl;

sealed record MusicTitles(string Folders, string Albums, string Artists, string Genres, string Tracks)
{
    internal static readonly MusicTitles English = new("Folders", "Albums", "Artists", "Genres", "Tracks");
}

sealed class MusicNode(string id, string parentId, string title, string upnpClass)
{
    public string Id => id;
    public string ParentId => parentId;
    public string Title => title;
    public string Class => upnpClass;
    public string Artist { get; init; } = string.Empty;
    public string Genre { get; init; } = string.Empty;
    public int Year { get; init; }
    public MusicTrack? Track { get; init; }
    public MusicTrack? Cover { get; init; }
    public List<MusicNode> Children { get; } = [];
    public string Creator => Track?.Artist ?? Artist;
    public string Album => Track?.Album ?? (Class == MusicCatalog.AlbumClass ? Title : string.Empty);
}

sealed partial class MusicCatalog
{
    internal const string Root = "0", Folders = "folders", Albums = "albums", Artists = "artists", Genres = "genres", Tracks = "tracks";
    internal const string ContainerClass = "object.container", FolderClass = "object.container.storageFolder", AlbumClass = "object.container.album.musicAlbum",
        ArtistClass = "object.container.person.musicArtist", GenreClass = "object.container.genre.musicGenre", TrackClass = "object.item.audioItem.musicTrack";
    private const string SeveralArtists = "Various Artists";

    private static readonly StringComparer Names = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase);
    private readonly Dictionary<string, MusicNode> _nodes = new(StringComparer.Ordinal);

    [GeneratedRegex(@"^(cd|disc|disk)[\s._-]*\d+\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DiscFolder();

    internal static readonly MusicCatalog Empty = new([], [], MusicTitles.English);

    public int TrackCount { get; }

    public MusicNode? Find(string id) => _nodes.GetValueOrDefault(id);

    public IEnumerable<MusicNode> Everything => _nodes.Values;

    public MusicCatalog(IReadOnlyList<MusicTrack> tracks, IReadOnlyList<string> folders, MusicTitles titles)
    {
        TrackCount = tracks.Count;
        var root = Add(new MusicNode(Root, "-1", "Root", ContainerClass));
        MusicNode Section(string id, string title)
        {
            var section = Add(new MusicNode(id, Root, title, ContainerClass));
            root.Children.Add(section);
            return section;
        }
        var byFolder = Section(Folders, titles.Folders);
        var byAlbum = Section(Albums, titles.Albums);
        var byArtist = Section(Artists, titles.Artists);
        var byGenre = Section(Genres, titles.Genres);
        var everyTrack = Section(Tracks, titles.Tracks);

        foreach (string folder in folders) AddFolder(byFolder, folder, tracks.Where(t => MusicScanner.IsInside(t.Path, folder)).ToList());
        var items = tracks.ToDictionary(t => t.Path, t => _nodes.GetValueOrDefault(t.Id) ?? Add(TrackNode(t, Tracks)));

        var albums = new List<(MusicNode Node, List<MusicTrack> Tracks)>();
        foreach (var group in tracks.Where(t => t.Album.Length > 0).GroupBy(AlbumKey, StringComparer.OrdinalIgnoreCase))
        {
            var songs = group.OrderBy(t => t.Disc).ThenBy(t => t.Number).ThenBy(t => t.Path, Names).ToList();
            string artist = songs.Select(t => t.MainArtist).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToList() is [var only] ? only : SeveralArtists;
            var node = Add(new MusicNode(MusicIds.Of("al", group.Key.ToUpperInvariant()), Albums, songs[0].Album, AlbumClass)
            {
                Artist = artist, Year = songs.Select(t => t.Year).FirstOrDefault(y => y > 0), Cover = songs.FirstOrDefault(t => t.HasCover),
                Genre = songs.SelectMany(t => t.Genres).FirstOrDefault() ?? string.Empty
            });
            node.Children.AddRange(songs.Select(t => items[t.Path]));
            albums.Add((node, songs));
        }
        albums.Sort((a, b) => Names.Compare(SortName(a.Node.Title), SortName(b.Node.Title)) is var order and not 0 ? order : Names.Compare(a.Node.Artist, b.Node.Artist));
        byAlbum.Children.AddRange(albums.Select(a => a.Node));

        var loose = tracks.Where(t => t.Album.Length == 0).ToList();
        var albumsOf = albums.Select(a => a.Node).ToLookup(a => a.Artist, StringComparer.OrdinalIgnoreCase);
        var looseOf = loose.ToLookup(t => t.MainArtist, StringComparer.OrdinalIgnoreCase);
        foreach (string name in albums.Select(a => a.Node.Artist).Concat(loose.Select(t => t.MainArtist)).Where(a => a.Length > 0)
                     .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(SortName, Names))
        {
            var node = Add(new MusicNode(MusicIds.Of("ar", name.ToUpperInvariant()), Artists, name, ArtistClass) { Artist = name });
            node.Children.AddRange(albumsOf[name].OrderBy(a => a.Year));
            node.Children.AddRange(looseOf[name].OrderBy(t => t.Title, Names).Select(t => items[t.Path]));
            byArtist.Children.Add(node);
        }

        foreach (string name in tracks.SelectMany(t => t.Genres).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, Names))
        {
            bool Has(MusicTrack t) => t.Genres.Contains(name, StringComparer.OrdinalIgnoreCase);
            var node = Add(new MusicNode(MusicIds.Of("ge", name.ToUpperInvariant()), Genres, name, GenreClass) { Genre = name });
            node.Children.AddRange(albums.Where(a => a.Tracks.Any(Has)).Select(a => a.Node));
            node.Children.AddRange(loose.Where(Has).OrderBy(t => t.Title, Names).Select(t => items[t.Path]));
            byGenre.Children.Add(node);
        }

        everyTrack.Children.AddRange(tracks.OrderBy(t => SortName(t.Title), Names).ThenBy(t => t.Artist, Names).Select(t => items[t.Path]));
    }

    private MusicNode Add(MusicNode node) => _nodes.TryAdd(node.Id, node) ? node : _nodes[node.Id];

    private static MusicNode TrackNode(MusicTrack track, string parent) => new(track.Id, parent, track.Title, TrackClass)
    {
        Track = track, Year = track.Year, Genre = track.Genres.FirstOrDefault() ?? string.Empty, Cover = track.HasCover ? track : null
    };

    private void AddFolder(MusicNode parent, string path, List<MusicTrack> tracks)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        var node = Add(new MusicNode(MusicIds.Of("fo", path), parent.Id, name.Length > 0 ? name : path, FolderClass)
        {
            Cover = tracks.FirstOrDefault(t => t.FolderCover.Length > 0 && Path.GetDirectoryName(t.Path) is { } folder && MusicScanner.IsInside(path, folder))
        });
        parent.Children.Add(node);
        var here = new List<MusicTrack>();
        var below = new Dictionary<string, List<MusicTrack>>(StringComparer.Ordinal);
        string root = Path.TrimEndingDirectorySeparator(path);
        foreach (var track in tracks)
        {
            string rest = track.Path[root.Length..].TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            int cut = rest.IndexOf(Path.DirectorySeparatorChar);
            if (cut < 0) here.Add(track);
            else
            {
                string next = Path.Combine(path, rest[..cut]);
                if (!below.TryGetValue(next, out var list)) below[next] = list = [];
                list.Add(track);
            }
        }
        foreach (var (next, list) in below.OrderBy(b => b.Key, Names)) AddFolder(node, next, list);
        foreach (var track in here.OrderBy(t => t.Disc).ThenBy(t => t.Number).ThenBy(t => t.Path, Names)) node.Children.Add(Add(TrackNode(track, node.Id)));
    }

    private static string AlbumKey(MusicTrack track)
    {
        if (track.AlbumArtist.Length > 0) return $"{track.AlbumArtist}\n{track.Album}";
        string folder = Path.GetDirectoryName(track.Path) ?? string.Empty;
        if (DiscFolder().IsMatch(Path.GetFileName(folder))) folder = Path.GetDirectoryName(folder) ?? folder;
        return $"{folder}\n\n{track.Album}";
    }

    private static string SortName(string name) => name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) && name.Length > 4 ? name[4..] : name;
}
