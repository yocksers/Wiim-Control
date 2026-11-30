using System.Diagnostics;

namespace WiimControl;

sealed partial class WiimController
{
    private static bool? _tidalAppInstalled;

    private static bool TidalAppInstalled => _tidalAppInstalled ??= FindTidalApp();

    private static bool FindTidalApp()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"tidal\shell\open\command");
                return key?.GetValue(null) is string { Length: > 0 };
            }
            if (OperatingSystem.IsMacOS())
                return Directory.Exists("/Applications/TIDAL.app") ||
                       Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications", "TIDAL.app"));
            using var query = Process.Start(new ProcessStartInfo("xdg-mime", "query default x-scheme-handler/tidal")
            {
                RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true
            });
            if (query == null) return false;
            string handler = query.StandardOutput.ReadToEnd().Trim();
            query.WaitForExit(2000);
            return handler.Length > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string TidalRoute(TidalItem item) => item.Kind == TidalMyTracks ? "my-collection/tracks" : $"{item.Kind}/{item.Id}";

    internal static bool OpenInTidal(TidalItem item)
    {
        bool app = TidalAppInstalled;
        OpenUrl(app ? $"tidal://{TidalRoute(item)}" : $"https://listen.tidal.com/{TidalRoute(item)}");
        return app;
    }
}
