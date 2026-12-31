using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace WiimControl;

static class MusicDidl
{
    private static readonly XNamespace Lite = "urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace UpnpNs = "urn:schemas-upnp-org:metadata-1-0/upnp/";
    private const string DlnaFlags = "DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=01700000000000000000000000000000";

    internal static string Date(int year) => string.Create(CultureInfo.InvariantCulture, $"{year:0000}-01-01");

    internal static string MimeOf(string path) => MusicScanner.AudioTypes.GetValueOrDefault(Path.GetExtension(path), "application/octet-stream");

    internal static string Features(string mime) => mime == "audio/mpeg" ? "DLNA.ORG_PN=MP3;" + DlnaFlags : DlnaFlags;

    internal static string TrackPath(MusicTrack track) => $"/music/{track.Id}{Path.GetExtension(track.Path).ToLowerInvariant()}";

    internal static string CoverPath(MusicTrack track) => $"/art/{track.Id}.jpg";

    internal static string Write(IEnumerable<MusicNode> nodes, string baseUrl, string? parentId = null)
    {
        var root = new XElement(Lite + "DIDL-Lite",
            new XAttribute(XNamespace.Xmlns + "dc", Dc), new XAttribute(XNamespace.Xmlns + "upnp", UpnpNs),
            nodes.Select(n => Entry(n, baseUrl, parentId ?? n.ParentId)));
        return root.ToString(SaveOptions.DisableFormatting);
    }

    private static XElement Entry(MusicNode node, string baseUrl, string parentId)
    {
        var track = node.Track;
        var entry = new XElement(Lite + (track == null ? "container" : "item"),
            new XAttribute("id", node.Id), new XAttribute("parentID", parentId), new XAttribute("restricted", "1"),
            track == null ? new XAttribute("childCount", node.Children.Count) : null,
            track == null ? new XAttribute("searchable", "1") : null,
            new XElement(Dc + "title", Valid(node.Title)));
        if (node.Creator.Length > 0) entry.Add(new XElement(Dc + "creator", Valid(node.Creator)), new XElement(UpnpNs + "artist", Valid(node.Creator)));
        if (track is { AlbumArtist.Length: > 0 }) entry.Add(new XElement(UpnpNs + "artist", new XAttribute("role", "AlbumArtist"), Valid(track.AlbumArtist)));
        if (node.Album.Length > 0) entry.Add(new XElement(UpnpNs + "album", Valid(node.Album)));
        foreach (string genre in track?.Genres ?? (node.Genre.Length > 0 ? [node.Genre] : [])) entry.Add(new XElement(UpnpNs + "genre", Valid(genre)));
        if (node.Year > 0) entry.Add(new XElement(Dc + "date", Date(node.Year)));
        if (track is { Number: > 0 }) entry.Add(new XElement(UpnpNs + "originalTrackNumber", track.Number));
        if (node.Cover is { } cover) entry.Add(new XElement(UpnpNs + "albumArtURI", baseUrl + CoverPath(cover)));
        entry.Add(new XElement(UpnpNs + "class", node.Class));
        if (track != null) entry.Add(Resource(track, baseUrl));
        return entry;
    }

    private static XElement Resource(MusicTrack track, string baseUrl)
    {
        string mime = MimeOf(track.Path);
        var resource = new XElement(Lite + "res", new XAttribute("protocolInfo", $"http-get:*:{mime}:{Features(mime)}"), new XAttribute("size", track.Size));
        if (track.DurationMs > 0) resource.Add(new XAttribute("duration", Duration(TimeSpan.FromMilliseconds(track.DurationMs))));
        if (track.BitRate > 0) resource.Add(new XAttribute("bitrate", track.BitRate * 125));
        if (track.SampleRate > 0) resource.Add(new XAttribute("sampleFrequency", track.SampleRate));
        if (track.Bits > 0) resource.Add(new XAttribute("bitsPerSample", track.Bits));
        if (track.Channels > 0) resource.Add(new XAttribute("nrAudioChannels", track.Channels));
        resource.Add(baseUrl + TrackPath(track));
        return resource;
    }

    private static string Duration(TimeSpan duration) =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}.{duration.Milliseconds:000}");

    private static string Valid(string text)
    {
        bool good = true;
        for (int i = 0; i < text.Length && good; i++)
        {
            if (XmlConvert.IsXmlChar(text[i])) continue;
            good = i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i]);
            i++;
        }
        return good ? text : new string(text.Where(XmlConvert.IsXmlChar).ToArray());
    }
}
