using System.Xml.Linq;

namespace WiimControl;

static class MusicDescription
{
    internal const string ServerType = "urn:schemas-upnp-org:device:MediaServer:1";
    internal const string DirectoryType = "urn:schemas-upnp-org:service:ContentDirectory:1";
    internal const string ConnectionType = "urn:schemas-upnp-org:service:ConnectionManager:1";
    internal const string DescriptionPath = "/description.xml", DirectoryPath = "/directory.xml", ConnectionPath = "/connection.xml", IconPath = "/icon.png";
    internal const string DirectoryControl = "/control/directory", ConnectionControl = "/control/connection";
    internal const string DirectoryEvents = "/events/directory", ConnectionEvents = "/events/connection";
    private const int IconSize = 256;

    private static readonly XNamespace Device = "urn:schemas-upnp-org:device-1-0";
    private static readonly XNamespace Dlna = "urn:schemas-dlna-org:device-1-0";
    private static readonly XNamespace Service = "urn:schemas-upnp-org:service-1-0";

    internal static string ServerXml(string name, string udn, string version) => Document(new XElement(Device + "root",
        new XAttribute(XNamespace.Xmlns + "dlna", Dlna),
        Version(Device),
        new XElement(Device + "device",
            new XElement(Device + "deviceType", ServerType),
            new XElement(Device + "friendlyName", name),
            new XElement(Device + "manufacturer", "Wiim Control"),
            new XElement(Device + "modelName", "Wiim Control"),
            new XElement(Device + "modelDescription", "Music folders on this computer"),
            new XElement(Device + "modelNumber", version),
            new XElement(Device + "UDN", udn),
            new XElement(Dlna + "X_DLNADOC", "DMS-1.50"),
            new XElement(Device + "iconList", new XElement(Device + "icon",
                new XElement(Device + "mimetype", "image/png"), new XElement(Device + "width", IconSize), new XElement(Device + "height", IconSize),
                new XElement(Device + "depth", 32), new XElement(Device + "url", IconPath))),
            new XElement(Device + "serviceList",
                ServiceXml(DirectoryType, "ContentDirectory", DirectoryPath, DirectoryControl, DirectoryEvents),
                ServiceXml(ConnectionType, "ConnectionManager", ConnectionPath, ConnectionControl, ConnectionEvents)))));

    private static XElement ServiceXml(string type, string id, string description, string control, string events) => new(Device + "service",
        new XElement(Device + "serviceType", type), new XElement(Device + "serviceId", "urn:upnp-org:serviceId:" + id),
        new XElement(Device + "SCPDURL", description), new XElement(Device + "controlURL", control), new XElement(Device + "eventSubURL", events));

    private static XElement Version(XNamespace ns) => new(ns + "specVersion", new XElement(ns + "major", 1), new XElement(ns + "minor", 0));

    internal static readonly string DirectoryXml = ServiceDocument(
        [
            ("Browse", ["ObjectID:A_ARG_TYPE_ObjectID", "BrowseFlag:A_ARG_TYPE_BrowseFlag", "Filter:A_ARG_TYPE_Filter", "StartingIndex:A_ARG_TYPE_Index",
                "RequestedCount:A_ARG_TYPE_Count", "SortCriteria:A_ARG_TYPE_SortCriteria"], PageResult),
            ("Search", ["ContainerID:A_ARG_TYPE_ObjectID", "SearchCriteria:A_ARG_TYPE_SearchCriteria", "Filter:A_ARG_TYPE_Filter", "StartingIndex:A_ARG_TYPE_Index",
                "RequestedCount:A_ARG_TYPE_Count", "SortCriteria:A_ARG_TYPE_SortCriteria"], PageResult),
            ("GetSearchCapabilities", [], ["SearchCaps:SearchCapabilities"]),
            ("GetSortCapabilities", [], ["SortCaps:SortCapabilities"]),
            ("GetSystemUpdateID", [], ["Id:SystemUpdateID"])
        ],
        ["A_ARG_TYPE_ObjectID:string", "A_ARG_TYPE_Result:string", "A_ARG_TYPE_SearchCriteria:string", "A_ARG_TYPE_BrowseFlag:string", "A_ARG_TYPE_Filter:string",
            "A_ARG_TYPE_SortCriteria:string", "A_ARG_TYPE_Index:ui4", "A_ARG_TYPE_Count:ui4", "A_ARG_TYPE_UpdateID:ui4", "SearchCapabilities:string",
            "SortCapabilities:string", "*SystemUpdateID:ui4"]);

    private static string[] PageResult => ["Result:A_ARG_TYPE_Result", "NumberReturned:A_ARG_TYPE_Count", "TotalMatches:A_ARG_TYPE_Count", "UpdateID:A_ARG_TYPE_UpdateID"];

    internal static readonly string ConnectionXml = ServiceDocument(
        [
            ("GetProtocolInfo", [], ["Source:SourceProtocolInfo", "Sink:SinkProtocolInfo"]),
            ("GetCurrentConnectionIDs", [], ["ConnectionIDs:CurrentConnectionIDs"]),
            ("GetCurrentConnectionInfo", ["ConnectionID:A_ARG_TYPE_ConnectionID"],
                ["RcsID:A_ARG_TYPE_RcsID", "AVTransportID:A_ARG_TYPE_AVTransportID", "ProtocolInfo:A_ARG_TYPE_ProtocolInfo",
                    "PeerConnectionManager:A_ARG_TYPE_ConnectionManager", "PeerConnectionID:A_ARG_TYPE_ConnectionID", "Direction:A_ARG_TYPE_Direction",
                    "Status:A_ARG_TYPE_ConnectionStatus"])
        ],
        ["*SourceProtocolInfo:string", "*SinkProtocolInfo:string", "*CurrentConnectionIDs:string", "A_ARG_TYPE_ConnectionStatus:string",
            "A_ARG_TYPE_ConnectionManager:string", "A_ARG_TYPE_Direction:string", "A_ARG_TYPE_ProtocolInfo:string", "A_ARG_TYPE_ConnectionID:i4",
            "A_ARG_TYPE_AVTransportID:i4", "A_ARG_TYPE_RcsID:i4"]);

    private static string ServiceDocument((string Name, string[] In, string[] Out)[] actions, string[] variables)
    {
        XElement Argument(string text, string direction) => text.Split(':') is var parts
            ? new XElement(Service + "argument", new XElement(Service + "name", parts[0]), new XElement(Service + "direction", direction),
                new XElement(Service + "relatedStateVariable", parts[1]))
            : throw new InvalidOperationException();
        return Document(new XElement(Service + "scpd", Version(Service),
            new XElement(Service + "actionList", actions.Select(a => new XElement(Service + "action", new XElement(Service + "name", a.Name),
                new XElement(Service + "argumentList", a.In.Select(i => Argument(i, "in")), a.Out.Select(o => Argument(o, "out")))))),
            new XElement(Service + "serviceStateTable", variables.Select(v => v.TrimStart('*').Split(':') is var parts
                ? new XElement(Service + "stateVariable", new XAttribute("sendEvents", v[0] == '*' ? "yes" : "no"),
                    new XElement(Service + "name", parts[0]), new XElement(Service + "dataType", parts[1]))
                : null))));
    }

    private static string Document(XElement root) => "<?xml version=\"1.0\" encoding=\"utf-8\"?>" + root.ToString(SaveOptions.DisableFormatting);
}
