using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace WiimControl;

static class ServiceLogos
{
    private const string Folder = "avares://WiimControl/Assets/Services/";
    private static readonly Dictionary<string, Bitmap?> Loaded = new();
    private static readonly Dictionary<(string, int), Bitmap> Scaled = new();
    private const double Oversample = 2;

    private static readonly Dictionary<string, string> BySource = new(StringComparer.OrdinalIgnoreCase)
    {
        ["amazonmusic"] = "amazon_music", ["prime"] = "prime", ["customradio"] = "custom_radio", ["kugouhifi"] = "kugouhifi",
        ["spotify"] = "spotify", ["spotifyconnect"] = "spotify", ["alexa"] = "alexa", ["qplay"] = "qplay", ["qplay3"] = "qplay3",
        ["linkplayradio"] = "linkplay_radio", ["nugs"] = "nugs", ["plexamp"] = "plexamp", ["qobuzconnect"] = "qobuz_connect",
        ["qqmusic"] = "qqmusic", ["qqmusiclauncher"] = "roon", ["roon"] = "roon", ["roonready"] = "roon",
        ["radioparadise"] = "radio_paradise", ["radioparadise2"] = "radio_paradise2", ["squeezelite"] = "squeezelite",
        ["soundmachine"] = "sound_machine", ["soundtrack"] = "soundtrack", ["calmradio"] = "calm_radio", ["deezer"] = "deezer",
        ["deezer2"] = "deezer", ["hotmix"] = "hot_mix", ["kkbox"] = "kkbox", ["newtunein"] = "tunein", ["tunein"] = "tunein",
        ["pandora"] = "pandora2", ["pandora2"] = "pandora2", ["plex"] = "plex", ["qobuz"] = "qobuz", ["soundcloud"] = "sound_cloud",
        ["samba"] = "samba", ["tidalconnect"] = "tidal_connect", ["tidal"] = "tidal", ["upnpserver"] = "home_music",
        ["wiimradio"] = "wiim_radio", ["iheart"] = "iheart", ["iheartradio"] = "iheartradio", ["vtuner"] = "vtuner",
        ["youtubemusic"] = "youtube_source"
    };

    private static readonly HashSet<string> KeepColors = ["hot_mix", "kugouhifi", "nugs", "plexamp", "plex", "qobuz", "youtube_source"];

    internal static string? FileFor(string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return null;
        string key = new(source.Where(char.IsLetterOrDigit).ToArray());
        return BySource.TryGetValue(key, out var name) ? name : null;
    }

    private static Bitmap? Load(string name)
    {
        lock (Loaded)
        {
            if (Loaded.TryGetValue(name, out var bitmap)) return bitmap;
            try
            {
                var uri = new Uri($"{Folder}{name}_logo_small.png");
                bitmap = AssetLoader.Exists(uri) ? new Bitmap(AssetLoader.Open(uri)) : null;
            }
            catch (Exception) { bitmap = null; }
            Loaded[name] = bitmap;
            return bitmap;
        }
    }

    private static Bitmap Sharp(string name, Bitmap bitmap, double width, double height)
    {
        var size = new PixelSize((int)Math.Round(width * Oversample), (int)Math.Round(height * Oversample));
        if (size.Width >= bitmap.PixelSize.Width || size.Height >= bitmap.PixelSize.Height) return bitmap;
        lock (Scaled)
        {
            if (Scaled.TryGetValue((name, size.Height), out var cached)) return cached;
            var scaled = bitmap.CreateScaledBitmap(size, BitmapInterpolationMode.HighQuality);
            Scaled[(name, size.Height)] = scaled;
            return scaled;
        }
    }

    internal static Control? For(string? source, double height, IBrush tint, bool shadow = false)
    {
        if (FileFor(source) is not { } name || Load(name) is not { } bitmap || bitmap.Size.Height <= 0) return null;
        double width = Math.Round(height * bitmap.Size.Width / bitmap.Size.Height);
        var picture = Sharp(name, bitmap, width, height);
        Control logo = KeepColors.Contains(name)
            ? new Image { Source = picture, Width = width, Height = height, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left }
            : new Border
            {
                Width = width, Height = height, Background = tint, HorizontalAlignment = HorizontalAlignment.Left,
                OpacityMask = new ImageBrush(picture) { Stretch = Stretch.Uniform }
            };
        RenderOptions.SetBitmapInterpolationMode(logo, BitmapInterpolationMode.HighQuality);
        if (shadow) logo.Effect = new DropShadowEffect { BlurRadius = 6, OffsetX = 0, OffsetY = 1, Color = Colors.Black, Opacity = 0.9 };
        return logo;
    }
}
