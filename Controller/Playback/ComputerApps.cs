namespace WiimControl;

sealed partial class WiimController
{
    internal const string WebBrowserApp = "web browser";

    private static readonly (string Part, string Name)[] ComputerAppNames =
    [
        ("spotify", "Spotify"), ("tidal", "TIDAL"), ("applemusic", "Apple Music"), ("itunes", "Apple Music"), ("amazon", "Amazon Music"),
        ("deezer", "Deezer"), ("qobuz", "Qobuz"), ("youtube", "YouTube Music")
    ];

    internal static string? ComputerAppName(string appId)
    {
        string id = appId.Trim().ToLowerInvariant();
        if (id == "music") return "Apple Music";
        foreach (var (part, name) in ComputerAppNames)
            if (id.Contains(part, StringComparison.Ordinal)) return name;
        return IsBrowserApp(appId) ? WebBrowserApp : null;
    }

    internal static string ComputerQueueReason(string? appName) => appName switch
    {
        null => Loc.T("The app on this computer doesn't share its queue."),
        WebBrowserApp => Loc.T("Music in a web browser doesn't share its queue."),
        _ => Loc.F("The {0} app doesn't share its queue.", appName)
    };
}
