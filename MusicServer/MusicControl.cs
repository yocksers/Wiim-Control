using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace WiimControl;

static class MusicControl
{
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Fault = "urn:schemas-upnp-org:control-1-0";
    private const int MostEntries = 5000;
    private const int InvalidAction = 401, InvalidArguments = 402, NoSuchObject = 701, BadSearch = 708, BadSort = 709, NoSuchContainer = 710;

    internal sealed record Reply(bool Ok, string Body);

    internal static Reply Answer(string request, string service, MusicCatalog catalog, uint updateId, string baseUrl)
    {
        XElement? action;
        try
        {
            using var reader = XmlReader.Create(new StringReader(request), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            action = XDocument.Load(reader).Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "Body")?.Elements().FirstOrDefault();
        }
        catch (XmlException) { return Failed(InvalidArguments, "Invalid Args"); }
        if (action == null) return Failed(InvalidAction, "Invalid Action");
        string Value(string name) => action.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value ?? string.Empty;
        Reply Done(params (string Name, object Value)[] values) => Succeeded(service, action.Name.LocalName, values);

        if (service == MusicDescription.ConnectionType)
            return action.Name.LocalName switch
            {
                "GetProtocolInfo" => Done(("Source", string.Join(',', MusicScanner.AudioTypes.Values.Distinct().Select(m => $"http-get:*:{m}:*"))), ("Sink", "")),
                "GetCurrentConnectionIDs" => Done(("ConnectionIDs", "0")),
                "GetCurrentConnectionInfo" => Done(("RcsID", -1), ("AVTransportID", -1), ("ProtocolInfo", ""), ("PeerConnectionManager", ""), ("PeerConnectionID", -1),
                    ("Direction", "Output"), ("Status", "OK")),
                _ => Failed(InvalidAction, "Invalid Action")
            };
        switch (action.Name.LocalName)
        {
            case "GetSearchCapabilities": return Done(("SearchCaps", MusicSearch.Capabilities));
            case "GetSortCapabilities": return Done(("SortCaps", MusicSearch.SortCapabilities));
            case "GetSystemUpdateID": return Done(("Id", updateId));
            case "Browse" when Value("BrowseFlag") == "BrowseMetadata":
                return catalog.Find(Value("ObjectID")) is { } single
                    ? Done(("Result", MusicDidl.Write([single], baseUrl)), ("NumberReturned", 1), ("TotalMatches", 1), ("UpdateID", updateId))
                    : Failed(NoSuchObject, "No such object");
            case "Browse" when Value("BrowseFlag") == "BrowseDirectChildren":
                return catalog.Find(Value("ObjectID")) is { Track: null } folder ? Page(folder.Children, folder.Id) : Failed(NoSuchObject, "No such object");
            case "Browse": return Failed(InvalidArguments, "Invalid Args");
            case "Search":
                if (catalog.Find(Value("ContainerID")) is not { Track: null } inside) return Failed(NoSuchContainer, "No such container");
                if (MusicSearch.Parse(Value("SearchCriteria")) is not { } wanted) return Failed(BadSearch, "Unsupported or invalid search criteria");
                return Page((inside.Id == MusicCatalog.Root ? Ordered(catalog) : Below(inside)).Where(wanted), null);
            default: return Failed(InvalidAction, "Invalid Action");
        }

        Reply Page(IEnumerable<MusicNode> nodes, string? parentId)
        {
            if (!TryCount(Value("StartingIndex"), out int start) || !TryCount(Value("RequestedCount"), out int count)) return Failed(InvalidArguments, "Invalid Args");
            if (MusicSearch.Sort(nodes, Value("SortCriteria")) is not { } sorted) return Failed(BadSort, "Unsupported or invalid sort criteria");
            var all = sorted.ToList();
            var page = all.Skip(start).Take(count == 0 ? MostEntries : Math.Min(count, MostEntries)).ToList();
            return Done(("Result", MusicDidl.Write(page, baseUrl, parentId)), ("NumberReturned", page.Count), ("TotalMatches", all.Count), ("UpdateID", updateId));
        }
    }

    private static IEnumerable<MusicNode> Ordered(MusicCatalog catalog) =>
        new[] { MusicCatalog.Artists, MusicCatalog.Albums, MusicCatalog.Genres, MusicCatalog.Tracks }
            .SelectMany(id => catalog.Find(id)?.Children ?? [])
            .Concat(catalog.Everything.Where(n => n.Class == MusicCatalog.FolderClass));

    private static List<MusicNode> Below(MusicNode container)
    {
        var found = new Dictionary<string, MusicNode>(StringComparer.Ordinal);
        var waiting = new Stack<MusicNode>([container]);
        while (waiting.TryPop(out var next))
            foreach (var child in next.Children)
                if (found.TryAdd(child.Id, child)) waiting.Push(child);
        return [.. found.Values];
    }

    private static bool TryCount(string text, out int value)
    {
        value = 0;
        return text.Length == 0 || int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static Reply Succeeded(string service, string action, (string Name, object Value)[] values)
    {
        XNamespace ns = service;
        return new Reply(true, Envelope(new XElement(ns + (action + "Response"), new XAttribute(XNamespace.Xmlns + "u", ns), values.Select(v => new XElement(v.Name, v.Value)))));
    }

    private static Reply Failed(int code, string text) => new(false, Envelope(new XElement(Soap + "Fault",
        new XElement("faultcode", "s:Client"), new XElement("faultstring", "UPnPError"),
        new XElement("detail", new XElement(Fault + "UPnPError", new XElement(Fault + "errorCode", code), new XElement(Fault + "errorDescription", text))))));

    private static string Envelope(XElement body) => "<?xml version=\"1.0\" encoding=\"utf-8\"?>" + new XElement(Soap + "Envelope",
        new XAttribute(XNamespace.Xmlns + "s", Soap), new XAttribute(Soap + "encodingStyle", "http://schemas.xmlsoap.org/soap/encoding/"),
        new XElement(Soap + "Body", body)).ToString(SaveOptions.DisableFormatting);
}
