using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace WiimControl;

sealed record LyricWord(int TimeMs, string Text);

sealed record LyricLine(int TimeMs, string Text, IReadOnlyList<LyricWord>? Words = null, int EndMs = 0);

sealed record Lyrics(IReadOnlyList<LyricLine> Synced, string Plain, bool Instrumental)
{
    public bool WordSynced => Synced.Any(line => line.Words is { Count: > 0 });
}

sealed class LyricsServiceException(bool busy) : Exception
{
    public bool Busy { get; } = busy;
}

sealed partial class WiimController
{
    private const string LyricsApi = "https://lrclib.net/api/";
    private const int LyricsDurationTolerance = 8;
    private const int LyricsRequestRetries = 2;
    private static readonly TimeSpan LyricsLongestRetryWait = TimeSpan.FromSeconds(5);
    private bool _nowPlayingLyrics;

    internal bool NowPlayingLyrics
    {
        get => _nowPlayingLyrics;
        set { _nowPlayingLyrics = value; SaveConfig(); }
    }

    private bool _nowPlayingControls = true;

    private sealed record NowPlayingLayout(bool Controls, bool Text, bool ControlsUnder, bool TextUnder, NowPlayingControlsStyle Style, bool PlayerBar = false, bool Queue = false, bool NextUp = false);

    private readonly Dictionary<NowPlayingStyle, NowPlayingLayout> _nowPlayingLayouts = new();

    internal NowPlayingStyle NowPlayingLayoutStyle { get; set; }

    private NowPlayingLayout CurrentLayout => _nowPlayingLayouts.TryGetValue(NowPlayingLayoutStyle, out var layout)
        ? layout
        : new NowPlayingLayout(_nowPlayingControls, _nowPlayingTextShown, _nowPlayingControlsUnder, _nowPlayingTextUnder, _nowPlayingControlsStyle);

    private void ChangeLayout(Func<NowPlayingLayout, NowPlayingLayout> change)
    {
        _nowPlayingLayouts[NowPlayingLayoutStyle] = change(CurrentLayout);
        SaveConfig();
    }

    private string SerializeNowPlayingLayouts() => string.Join(';', _nowPlayingLayouts.Select(p =>
        $"{p.Key}:{p.Value.Controls},{p.Value.Text},{p.Value.ControlsUnder},{p.Value.TextUnder},{p.Value.Style},{p.Value.PlayerBar},{p.Value.Queue},{p.Value.NextUp}"));

    private void ParseNowPlayingLayouts(string value)
    {
        _nowPlayingLayouts.Clear();
        foreach (string entry in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = entry.Split(':', 2);
            if (parts.Length != 2 || !Enum.TryParse<NowPlayingStyle>(parts[0], true, out var style)) continue;
            var fields = parts[1].Split(',');
            if (fields.Length is < 5 or > 8 || !Enum.TryParse<NowPlayingControlsStyle>(fields[4], true, out var controls)) continue;
            _nowPlayingLayouts[style] = new NowPlayingLayout(IsWord(fields[0], "true"), IsWord(fields[1], "true"), IsWord(fields[2], "true"),
                IsWord(fields[3], "true"), controls, fields.Length >= 6 && IsWord(fields[5], "true"),
                fields.Length >= 7 && IsWord(fields[6], "true"), fields.Length == 8 && IsWord(fields[7], "true"));
        }
    }

    internal bool NowPlayingControlsShown
    {
        get => CurrentLayout.Controls;
        set => ChangeLayout(layout => layout with { Controls = value });
    }

    internal bool NowPlayingPlayerBar
    {
        get => CurrentLayout.PlayerBar;
        set => ChangeLayout(layout => layout with { PlayerBar = value });
    }

    internal bool NowPlayingNextUp
    {
        get => CurrentLayout.NextUp;
        set => ChangeLayout(layout => layout with { NextUp = value });
    }

    internal bool NowPlayingQueue
    {
        get => CurrentLayout.Queue;
        set => ChangeLayout(layout => layout with { Queue = value });
    }

    internal const int VuSensitivityLimit = 10;
    private int _vuSensitivity;

    internal int VuSensitivity => _vuSensitivity;

    internal void SetVuSensitivity(int value, bool save)
    {
        _vuSensitivity = Math.Clamp(value, -VuSensitivityLimit, VuSensitivityLimit);
        if (save) SaveConfig();
    }

    private bool _analyzerBackground = true;

    internal bool AnalyzerBackground
    {
        get => _analyzerBackground;
        set { _analyzerBackground = value; SaveConfig(); }
    }

    private bool _mascotHolidays = true;

    internal bool MascotHolidays
    {
        get => _mascotHolidays;
        set
        {
            _mascotHolidays = value;
            SaveConfig();
            _settingsWindow?.OnMascotHolidaysChanged();
        }
    }

    private bool _vuFollowVolume;
    private bool _taskbarPlayer = true;

    internal bool TaskbarPlayer
    {
        get => _taskbarPlayer;
        set
        {
            if (_taskbarPlayer == value) return;
            _taskbarPlayer = value;
            SaveConfig();
        }
    }

    internal bool VuFollowVolume
    {
        get => _vuFollowVolume;
        set { _vuFollowVolume = value; SaveConfig(); }
    }

    private bool _nowPlayingAnalogClock;
    private CoverFit _nowPlayingCoverFit;

    internal const int SystemClock = 0;
    internal const int TwelveHourClock = 12;
    internal const int TwentyFourHourClock = 24;
    private int _nowPlayingClockHours = SystemClock;

    private static int ClockHoursChoice(int value) => value is TwelveHourClock or TwentyFourHourClock ? value : SystemClock;

    internal int NowPlayingClockHours
    {
        get => _nowPlayingClockHours;
        set
        {
            value = ClockHoursChoice(value);
            if (_nowPlayingClockHours == value) return;
            _nowPlayingClockHours = value;
            SaveConfig();
        }
    }

    internal bool NowPlayingAnalogClock
    {
        get => _nowPlayingAnalogClock;
        set
        {
            if (_nowPlayingAnalogClock == value) return;
            _nowPlayingAnalogClock = value;
            SaveConfig();
        }
    }

    internal CoverFit NowPlayingCoverFit
    {
        get => _nowPlayingCoverFit;
        set
        {
            if (_nowPlayingCoverFit == value) return;
            _nowPlayingCoverFit = value;
            SaveConfig();
        }
    }

    private bool _nowPlayingSplitClock = true;

    internal bool NowPlayingSplitClock
    {
        get => _nowPlayingSplitClock;
        set
        {
            if (_nowPlayingSplitClock == value) return;
            _nowPlayingSplitClock = value;
            SaveConfig();
        }
    }

    private bool _nowPlayingControlsUnder;

    internal bool NowPlayingControlsUnder
    {
        get => CurrentLayout.ControlsUnder;
        set => ChangeLayout(layout => layout with { ControlsUnder = value });
    }

    private bool _nowPlayingTextShown = true;

    internal bool NowPlayingTextShown
    {
        get => CurrentLayout.Text;
        set => ChangeLayout(layout => layout with { Text = value });
    }

    private bool _nowPlayingTextUnder;

    internal bool NowPlayingTextUnder
    {
        get => CurrentLayout.TextUnder;
        set => ChangeLayout(layout => layout with { TextUnder = value });
    }

    private NowPlayingControlsStyle _nowPlayingControlsStyle;

    internal NowPlayingControlsStyle NowPlayingControlsStyle
    {
        get => CurrentLayout.Style;
        set => ChangeLayout(layout => layout with { Style = value });
    }

    internal const int LyricsDelayLimitMs = 1000;
    private int _lyricsDelayMs;

    internal int LyricsDelayMs => _lyricsDelayMs;

    internal void SetLyricsDelay(int delayMs, bool save)
    {
        _lyricsDelayMs = Math.Clamp(delayMs, -LyricsDelayLimitMs, LyricsDelayLimitMs);
        if (save) SaveConfig();
    }

    [GeneratedRegex(@"^\s*((?:\[\d+:\d+(?:[.:]\d+)?\]\s*)+)(.*)$")]
    private static partial Regex LyricsLine();

    [GeneratedRegex(@"\[(\d+):(\d+)(?:[.:](\d+))?\]")]
    private static partial Regex LyricsTime();

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*[\)\]]")]
    private static partial Regex TitleExtras();

    internal async Task<Lyrics?> GetLyricsAsync(string title, string artist, string album, int durationSeconds, CancellationToken cancel)
    {
        bool failed = false, busy = false;
        async Task<string?> AskAsync(string query)
        {
            try
            {
                return await QueryLyricsAsync(query, cancel).ConfigureAwait(false);
            }
            catch (LyricsServiceException e)
            {
                failed = true;
                busy |= e.Busy;
                return null;
            }
        }

        string artistQuery = Uri.EscapeDataString(artist);
        Lyrics? exactFound = null;
        if (durationSeconds > 0 && album.Length > 0 && artist.Length > 0)
        {
            string? exact = await AskAsync(
                $"get?track_name={Uri.EscapeDataString(title)}&artist_name={artistQuery}&album_name={Uri.EscapeDataString(album)}&duration={durationSeconds}")
                .ConfigureAwait(false);
            if (exact != null)
            {
                using var doc = JsonDocument.Parse(exact);
                exactFound = ToLyrics(doc.RootElement);
                if (exactFound is { WordSynced: true }) return exactFound;
            }
        }
        string simple = TitleExtras().Replace(title, string.Empty).Split(" - ")[0].Trim();
        foreach (var name in new[] { title, simple }.Where(n => n.Length > 0).Distinct())
        {
            string query = artist.Length > 0 ? $"search?track_name={Uri.EscapeDataString(name)}&artist_name={artistQuery}" : $"search?q={Uri.EscapeDataString(name)}";
            if (await AskAsync(query).ConfigureAwait(false) is not { } results) continue;
            using var doc = JsonDocument.Parse(results);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || BestLyrics(doc.RootElement, durationSeconds) is not { } best) continue;
            if (exactFound == null || best.WordSynced || exactFound.Synced.Count == 0 && best.Synced.Count > 0) return best;
            break;
        }
        if (exactFound != null) return exactFound;
        if (failed) throw new LyricsServiceException(busy);
        return null;
    }

    private async Task<string?> QueryLyricsAsync(string query, CancellationToken cancel)
    {
        for (int attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LyricsApi + query);
            request.Headers.UserAgent.ParseAdd($"WiimControl/{AppVersion}");
            using var response = await _webHttp.SendAsync(request, cancel).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (response.IsSuccessStatusCode) return await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
            bool busy = response.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests
                or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout;
            if (!busy || attempt >= LyricsRequestRetries) throw new LyricsServiceException(busy);
            var wait = response.Headers.RetryAfter?.Delta is { } hint && hint > TimeSpan.Zero
                ? (hint < LyricsLongestRetryWait ? hint : LyricsLongestRetryWait)
                : TimeSpan.FromSeconds(1.5 * (attempt + 1));
            await Task.Delay(wait, cancel).ConfigureAwait(false);
        }
    }

    private static Lyrics? BestLyrics(JsonElement results, int durationSeconds)
    {
        var candidates = results.EnumerateArray()
            .Select(r => (Lyrics: ToLyrics(r), Off: r.TryGetProperty("duration", out var d) && d.TryGetDouble(out double seconds) && durationSeconds > 0
                ? Math.Abs(seconds - durationSeconds) : 0))
            .Where(c => c.Lyrics != null && c.Off <= LyricsDurationTolerance)
            .ToList();
        return candidates.OrderBy(c => c.Lyrics!.WordSynced ? 0 : c.Lyrics.Synced.Count > 0 ? 1 : 2).ThenBy(c => c.Off).Select(c => c.Lyrics)
            .FirstOrDefault();
    }

    private static Lyrics? ToLyrics(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        bool instrumental = item.TryGetProperty("instrumental", out var flag) && flag.ValueKind == JsonValueKind.True;
        string synced = item.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() ?? "" : "";
        string plain = item.TryGetProperty("plainLyrics", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
        bool wordSync = item.TryGetProperty("hasWordSync", out var w) && w.ValueKind == JsonValueKind.True;
        string lyricsFile = item.TryGetProperty("lyricsfile", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() ?? "" : "";
        var lines = wordSync && ParseWordLyrics(lyricsFile) is { Count: > 0 } words ? words : ParseSyncedLyrics(synced);
        if (lines.Count == 0 && plain.Trim().Length == 0 && !instrumental) return null;
        return new Lyrics(lines, plain.Trim(), instrumental);
    }

    internal static List<LyricLine>? ParseWordLyrics(string text)
    {
        if (text.Trim().Length == 0) return null;
        try
        {
            var yaml = new YamlStream();
            yaml.Load(new StringReader(text));
            if (yaml.Documents.Count == 0 || yaml.Documents[0].RootNode is not YamlMappingNode root ||
                Child(root, "lines") is not YamlSequenceNode items) return null;
            var lines = new List<LyricLine>();
            foreach (var item in items.OfType<YamlMappingNode>())
            {
                var words = new List<LyricWord>();
                if (Child(item, "words") is YamlSequenceNode wordItems)
                    foreach (var word in wordItems.OfType<YamlMappingNode>())
                        if (Milliseconds(word, "start_ms") is int start && Scalar(word, "text") is { Length: > 0 } wordText)
                            words.Add(new LyricWord(start, wordText));
                words.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));
                int? lineStart = Milliseconds(item, "start_ms") ?? (words.Count > 0 ? words[0].TimeMs : null);
                if (lineStart is not int time) continue;
                string lineText = words.Count > 0 ? string.Concat(words.Select(word => word.Text)).Trim() : (Scalar(item, "text") ?? string.Empty).Trim();
                lines.Add(new LyricLine(time, lineText, words.Count > 0 ? words : null, Milliseconds(item, "end_ms") ?? 0));
            }
            return lines.Any(line => line.Words != null) ? lines.OrderBy(line => line.TimeMs).ToList() : null;
        }
        catch (Exception ex) when (ex is YamlException or InvalidOperationException)
        {
            return null;
        }
    }

    private static YamlNode? Child(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

    private static string? Scalar(YamlMappingNode node, string key) => Child(node, key) is YamlScalarNode { Value: { } value } ? value : null;

    private static int? Milliseconds(YamlMappingNode node, string key) =>
        int.TryParse(Scalar(node, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms) && ms >= 0 ? ms : null;

    internal static List<LyricLine> ParseSyncedLyrics(string text)
    {
        var lines = new List<LyricLine>();
        foreach (var raw in text.Split('\n'))
        {
            var match = LyricsLine().Match(raw.TrimEnd('\r'));
            if (!match.Success) continue;
            string words = match.Groups[2].Value.Trim();
            foreach (Match time in LyricsTime().Matches(match.Groups[1].Value))
            {
                int minutes = int.Parse(time.Groups[1].Value, CultureInfo.InvariantCulture);
                int seconds = int.Parse(time.Groups[2].Value, CultureInfo.InvariantCulture);
                string fraction = time.Groups[3].Value;
                int ms = fraction.Length == 0 ? 0 : int.Parse(fraction.PadRight(3, '0')[..3], CultureInfo.InvariantCulture);
                lines.Add(new LyricLine((minutes * 60 + seconds) * 1000 + ms, words));
            }
        }
        return lines.OrderBy(l => l.TimeMs).ToList();
    }
}
