using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace WiimControl;

static class Loc
{
    internal const string English = "en";
    internal static readonly (string Code, string Name)[] Languages =
    [
        (English, "English"), ("da", "Dansk"), ("de", "Deutsch"), ("es", "Español"), ("fr", "Français"), ("it", "Italiano"),
        ("nl", "Nederlands"), ("pl", "Polski"), ("sv", "Svenska"), ("ja", "日本語")
    ];

    internal static readonly AttachedProperty<bool> KeepProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, bool>("Keep", typeof(Loc));

    private static readonly Regex Placeholder = new(@"\{(\d+)\}", RegexOptions.CultureInvariant);
    private const int CacheLimit = 4000;
    private static Dictionary<string, string> _exact = new(StringComparer.Ordinal);
    private static List<(Regex Pattern, string Target, bool NumbersOnly)> _templates = [];
    private static readonly Regex NumberValue = new(@"^[\d\s.,:%+\-−]+$", RegexOptions.CultureInvariant);
    private static readonly Regex Phrase = new(@"\p{L}+\s+\p{L}+|[:?!()·•“”""…]", RegexOptions.CultureInvariant);
    private static readonly Dictionary<string, string?> _cache = new(StringComparer.Ordinal);
    private static bool _applying;
    private static bool _hooked;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _names = new(StringComparer.Ordinal);
    private const int ContentLimit = 5000;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _content = new(StringComparer.Ordinal);

    internal static Func<string, bool>? IsName { get; set; }

    internal static void KeepName(string name)
    {
        if (name.Length > 0) _names[name] = 0;
    }

    internal static void NoteContent(string text)
    {
        if (text.Length == 0 || _content.ContainsKey(text)) return;
        if (_content.Count >= ContentLimit) _content.Clear();
        _content[text] = 0;
        if (_exact.ContainsKey(text)) _cache.Clear();
    }

    internal static bool IsContent(string text) => _content.ContainsKey(text);

    private static bool IsKept(string text)
    {
        if (_names.ContainsKey(text)) return true;
        try { return IsName?.Invoke(text) == true; }
        catch (InvalidOperationException) { return false; }
    }

    internal static string Current { get; private set; } = English;

    internal static string NameOf(string code) => Languages.FirstOrDefault(l => l.Code == code).Name ?? "English";

    internal static string SystemLanguage()
    {
        string code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return Languages.Any(l => l.Code == code) ? code : English;
    }

    internal static T Keep<T>(T block) where T : TextBlock
    {
        block.SetValue(KeepProperty, true);
        return block;
    }

    internal static void Load(string code)
    {
        Current = Languages.Any(l => l.Code == code) ? code : English;
        var exact = new Dictionary<string, string>(StringComparer.Ordinal);
        var templates = new List<(Regex Pattern, string Target, bool NumbersOnly, int Weight)>();
        if (Current != English)
        {
            try
            {
                using var stream = AssetLoader.Open(new Uri($"avares://WiimControl/Assets/Lang/{Current}.json"));
                var map = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
                foreach (var (source, target) in map)
                {
                    if (string.IsNullOrEmpty(target) || source == target) continue;
                    exact[source] = target;
                    if (!Placeholder.IsMatch(source)) continue;
                    string fixedText = Placeholder.Replace(source, string.Empty);
                    if (fixedText.Count(char.IsLetter) < 2) continue;
                    templates.Add((Pattern(source), target, !Phrase.IsMatch(fixedText), fixedText.Length));
                }
            }
            catch (Exception e)
            {
                ErrorLog.Write("Language", e);
            }
        }
        _exact = exact;
        _templates = templates.OrderByDescending(t => t.Weight).Select(t => (t.Pattern, t.Target, t.NumbersOnly)).ToList();
        _cache.Clear();
    }

    private static Regex Pattern(string source)
    {
        var pattern = new StringBuilder("^");
        int last = 0;
        foreach (Match m in Placeholder.Matches(source))
        {
            pattern.Append(Regex.Escape(source[last..m.Index])).Append("(?<p").Append(m.Groups[1].Value).Append(">.*?)");
            last = m.Index + m.Length;
        }
        pattern.Append(Regex.Escape(source[last..])).Append('$');
        return new Regex(pattern.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant);
    }

    internal static string T(string text) => T(text, loose: false);

    private static readonly HashSet<string> KindWords = new(StringComparer.Ordinal)
    {
        "Artist", "Album", "Playlist", "Mix", "Genre", "Track", "Song", "Radio", "Station", "Podcast", "Episode", "Folder", "Audiobook"
    };

    internal static string Detail(string text) =>
        Current == English || string.IsNullOrEmpty(text) ? text : KindWords.Contains(text) ? T(text) : T(text, loose: false, whole: false);

    private static string T(string text, bool loose, bool whole = true)
    {
        if (Current == English || string.IsNullOrEmpty(text)) return text;
        if (whole && IsKept(text)) return text;
        if (whole && _exact.TryGetValue(text, out var hit)) return hit;
        if (_templates.Count == 0 || !text.Any(char.IsLetter)) return text;
        if (!loose && whole && _cache.TryGetValue(text, out var cached)) return cached ?? text;
        string? result = null;
        foreach (var (pattern, target, numbersOnly) in _templates)
        {
            var m = pattern.Match(text);
            if (!m.Success) continue;
            if (numbersOnly && !loose && m.Groups.Values.Skip(1).Any(g => g.Success && g.Length > 0 && !NumberValue.IsMatch(g.Value))) continue;
            result = Placeholder.Replace(target, p =>
            {
                var group = m.Groups["p" + p.Groups[1].Value];
                if (!group.Success) return p.Value;
                if (IsKept(group.Value) || IsContent(group.Value)) return group.Value;
                return _exact.TryGetValue(group.Value, out var part) ? part : group.Value;
            });
            break;
        }
        if (loose || !whole) return result ?? text;
        if (_cache.Count >= CacheLimit) _cache.Clear();
        _cache[text] = result;
        return result ?? text;
    }

    internal static string F(string template, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(template), args);

    internal static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        TextBlock.TextProperty.Changed.AddClassHandler<TextBlock>((block, e) =>
        {
            if (block is ContentText) return;
            if (block is ScrollingText || block.GetValue(KeepProperty))
            {
                if (e.NewValue is string kept) NoteContent(kept);
                return;
            }
            Apply(block, TextBlock.TextProperty, e.NewValue as string);
        });
        Window.TitleProperty.Changed.AddClassHandler<Window>((window, e) => Apply(window, Window.TitleProperty, e.NewValue as string));
        NativeMenuItem.HeaderProperty.Changed.AddClassHandler<NativeMenuItem>((item, e) => Apply(item, NativeMenuItem.HeaderProperty, e.NewValue as string));
        ToolTip.TipProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            if (_applying || Current == English || e.NewValue is not string tip || tip.Length == 0 || IsContent(tip)) return;
            string translated = T(tip, loose: true);
            if (translated == tip) return;
            _applying = true;
            try { control.SetCurrentValue(ToolTip.TipProperty, translated); }
            finally { _applying = false; }
        });
    }

    private static void Apply(AvaloniaObject target, StyledProperty<string?> property, string? value)
    {
        if (_applying || Current == English || string.IsNullOrEmpty(value)) return;
        string translated = T(value);
        if (translated == value) return;
        _applying = true;
        try { target.SetCurrentValue(property, translated); }
        finally { _applying = false; }
    }
}
