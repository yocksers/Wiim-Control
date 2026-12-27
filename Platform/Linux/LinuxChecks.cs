using System.Text.RegularExpressions;
using Tmds.DBus.Protocol;

namespace WiimControl;

enum LinuxFamily { Debian, Ubuntu, Fedora, Arch, Suse, Other }

sealed record LinuxProblem(string Key, string Title, string Detail, string Command);

static class LinuxChecks
{
    internal const string TrayKey = "tray";
    internal const string ParecKey = "parec";
    internal const string SoundServerKey = "pulse";
    private const string TrayWatcher = "org.kde.StatusNotifierWatcher";
    private const string OsReleasePath = "/etc/os-release";

    internal static LinuxFamily FamilyOf(string osRelease)
    {
        string Field(string name) =>
            Regex.Match(osRelease, $@"^{name}=""?([^""\r\n]*)""?\s*$", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value.Trim().ToLowerInvariant() : string.Empty;
        string id = Field("ID");
        if (id == "ubuntu") return LinuxFamily.Ubuntu;
        var names = new[] { id }.Concat(Field("ID_LIKE").Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
        if (names.Any(n => n is "debian" or "ubuntu")) return LinuxFamily.Debian;
        if (names.Any(n => n is "fedora" or "rhel" or "centos")) return LinuxFamily.Fedora;
        if (names.Any(n => n is "arch" or "manjaro" or "endeavouros")) return LinuxFamily.Arch;
        if (names.Any(n => n.Contains("suse", StringComparison.Ordinal))) return LinuxFamily.Suse;
        return LinuxFamily.Other;
    }

    internal static LinuxFamily Family()
    {
        try
        {
            return File.Exists(OsReleasePath) ? FamilyOf(File.ReadAllText(OsReleasePath)) : LinuxFamily.Other;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return LinuxFamily.Other; }
    }

    private static string Install(LinuxFamily family, string apt, string dnf, string pacman, string zypper) => family switch
    {
        LinuxFamily.Debian or LinuxFamily.Ubuntu => $"sudo apt install {apt}",
        LinuxFamily.Fedora => $"sudo dnf install {dnf}",
        LinuxFamily.Arch => $"sudo pacman -S --needed {pacman}",
        LinuxFamily.Suse => $"sudo zypper install {zypper}",
        _ => string.Empty
    };

    internal static string ParecCommand(LinuxFamily family) => Install(family, "pulseaudio-utils", "pulseaudio-utils", "libpulse", "pulseaudio-utils");

    internal static string SoundServerCommand(LinuxFamily family) => Install(family, "pipewire-pulse", "pipewire-pulseaudio", "pipewire-pulse", "pipewire-pulseaudio");

    internal static string TrayCommand(LinuxFamily family) => family == LinuxFamily.Ubuntu
        ? "gnome-extensions enable ubuntu-appindicators@ubuntu.com"
        : Install(family, "gnome-shell-extension-appindicator", "gnome-shell-extension-appindicator", "gnome-shell-extension-appindicator", "gnome-shell-extension-appindicator");

    internal static List<LinuxProblem> Problems(bool? trayHost, bool gnome, bool parec, bool soundServer, LinuxFamily family)
    {
        var problems = new List<LinuxProblem>();
        if (trayHost == false)
        {
            string detail = !gnome
                ? "This desktop doesn't show tray icons, so Wiim Control's tray icon and menu aren't available. To open Wiim Control after closing its window, start it again."
                : family == LinuxFamily.Ubuntu
                    ? "GNOME only shows tray icons when the Ubuntu AppIndicators extension is switched on. Until it is, start Wiim Control again to open it after closing its window."
                    : "GNOME needs the AppIndicator extension to show tray icons. Install it, log out and back in, then switch on AppIndicator and KStatusNotifierItem Support in the Extensions app. Until then, start Wiim Control again to open it after closing its window.";
            problems.Add(new LinuxProblem(TrayKey, "The tray icon can't be shown", detail, gnome ? TrayCommand(family) : string.Empty));
        }
        if (!parec)
            problems.Add(new LinuxProblem(ParecKey, "parec isn't installed",
                "Playing this computer's sound on a WiiM, and the VU meter and spectrum styles in the big player, need parec. It comes with the PulseAudio tools.",
                ParecCommand(family)));
        else if (!soundServer)
            problems.Add(new LinuxProblem(SoundServerKey, "No PulseAudio sound service is running",
                "parec needs PulseAudio, or PipeWire's PulseAudio service, to capture this computer's sound. Install it, then log out and back in.",
                SoundServerCommand(family)));
        return problems;
    }

    internal static bool HasSoundServer(Func<string, string?> env)
    {
        if (!string.IsNullOrWhiteSpace(env("PULSE_SERVER"))) return true;
        string runtime = env("XDG_RUNTIME_DIR")?.Trim() ?? string.Empty;
        return runtime.Length == 0 || File.Exists(Path.Combine(runtime, "pulse", "native"));
    }

    internal static async Task<bool?> HasTrayHostAsync()
    {
        if (string.IsNullOrEmpty(DBusAddress.Session)) return null;
        using var connection = new DBusConnection(DBusAddress.Session!);
        try
        {
            await connection.ConnectAsync().ConfigureAwait(false);
            return await connection.CallMethodAsync(NameHasOwnerMessage(connection), (Message m, object? _) => m.GetBodyReader().ReadBool(), null)
                .ConfigureAwait(false);
        }
        catch (Exception) { return null; }
    }

    private static MessageBuffer NameHasOwnerMessage(DBusConnection connection)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner", "s", MessageFlags.None);
        writer.WriteString(TrayWatcher);
        return writer.CreateMessage();
    }
}
