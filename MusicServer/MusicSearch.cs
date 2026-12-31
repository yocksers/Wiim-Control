using System.Globalization;

namespace WiimControl;

static class MusicSearch
{
    internal const string Capabilities = "@id,@parentID,upnp:class,dc:title,dc:creator,dc:date,upnp:artist,upnp:album,upnp:genre";
    internal const string SortCapabilities = "dc:title,dc:creator,dc:date,upnp:artist,upnp:album,upnp:originalTrackNumber";
    private const int MostTerms = 200;
    private const int MostNesting = 20;
    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;
    private const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    internal static Func<MusicNode, bool>? Parse(string criteria)
    {
        if (criteria.Trim() is "" or "*") return _ => true;
        if (Split(criteria) is not { Count: > 0 and <= MostTerms * 5 } words) return null;
        int at = 0;
        var result = Either(words, ref at, 0);
        return at == words.Count ? result : null;
    }

    private static List<(string Text, bool Quoted)>? Split(string text)
    {
        var words = new List<(string, bool)>();
        int at = 0;
        while (at < text.Length)
        {
            char c = text[at];
            if (char.IsWhiteSpace(c)) at++;
            else if (c is '(' or ')')
            {
                words.Add((c.ToString(), false));
                at++;
            }
            else if (c == '"')
            {
                var value = new System.Text.StringBuilder();
                for (at++; at < text.Length && text[at] != '"'; at++)
                {
                    if (text[at] == '\\' && at + 1 < text.Length) at++;
                    value.Append(text[at]);
                }
                if (at >= text.Length) return null;
                at++;
                words.Add((value.ToString(), true));
            }
            else if (c is '=' or '!' or '<' or '>')
            {
                int length = at + 1 < text.Length && text[at + 1] == '=' ? 2 : 1;
                words.Add((text.Substring(at, length), false));
                at += length;
            }
            else
            {
                int start = at;
                while (at < text.Length && !char.IsWhiteSpace(text[at]) && text[at] is not ('(' or ')' or '"' or '=' or '!' or '<' or '>')) at++;
                words.Add((text[start..at], false));
            }
        }
        return words;
    }

    private static bool Is(List<(string Text, bool Quoted)> words, int at, string word) =>
        at < words.Count && !words[at].Quoted && words[at].Text.Equals(word, StringComparison.OrdinalIgnoreCase);

    private static Func<MusicNode, bool>? Either(List<(string Text, bool Quoted)> words, ref int at, int depth)
    {
        var left = Both(words, ref at, depth);
        while (left != null && Is(words, at, "or"))
        {
            at++;
            var (a, b) = (left, Both(words, ref at, depth));
            if (b == null) return null;
            left = n => a(n) || b(n);
        }
        return left;
    }

    private static Func<MusicNode, bool>? Both(List<(string Text, bool Quoted)> words, ref int at, int depth)
    {
        var left = One(words, ref at, depth);
        while (left != null && Is(words, at, "and"))
        {
            at++;
            var (a, b) = (left, One(words, ref at, depth));
            if (b == null) return null;
            left = n => a(n) && b(n);
        }
        return left;
    }

    private static Func<MusicNode, bool>? One(List<(string Text, bool Quoted)> words, ref int at, int depth)
    {
        if (depth > MostNesting) return null;
        if (Is(words, at, "("))
        {
            at++;
            var inside = Either(words, ref at, depth + 1);
            if (!Is(words, at, ")")) return null;
            at++;
            return inside;
        }
        if (at + 2 >= words.Count) return null;
        string property = words[at].Text, test = words[at + 1].Text.ToLowerInvariant(), value = words[at + 2].Text;
        at += 3;
        if (test == "exists")
        {
            bool wanted = value.Equals("true", StringComparison.OrdinalIgnoreCase);
            return n => Values(n, property).Any(v => v.Length > 0) == wanted;
        }
        if (property.Equals("upnp:class", StringComparison.OrdinalIgnoreCase))
            return test switch
            {
                "=" => n => n.Class.Equals(value, StringComparison.OrdinalIgnoreCase),
                "!=" => n => !n.Class.Equals(value, StringComparison.OrdinalIgnoreCase),
                "derivedfrom" => n => n.Class.Equals(value, StringComparison.OrdinalIgnoreCase) || n.Class.StartsWith(value + ".", StringComparison.OrdinalIgnoreCase),
                "contains" => n => n.Class.Contains(value, StringComparison.OrdinalIgnoreCase),
                _ => null
            };
        return test switch
        {
            "=" => n => Values(n, property).Any(v => Compare.Compare(v, value, Loose) == 0),
            "!=" => n => Values(n, property).All(v => Compare.Compare(v, value, Loose) != 0),
            "contains" => n => Values(n, property).Any(v => Compare.IndexOf(v, value, Loose) >= 0),
            "doesnotcontain" => n => Values(n, property).All(v => Compare.IndexOf(v, value, Loose) < 0),
            "startswith" => n => Values(n, property).Any(v => Compare.IsPrefix(v, value, Loose)),
            "<" => n => Values(n, property).Any(v => v.Length > 0 && string.CompareOrdinal(v, value) < 0),
            "<=" => n => Values(n, property).Any(v => v.Length > 0 && string.CompareOrdinal(v, value) <= 0),
            ">" => n => Values(n, property).Any(v => string.CompareOrdinal(v, value) > 0),
            ">=" => n => Values(n, property).Any(v => string.CompareOrdinal(v, value) >= 0),
            _ => null
        };
    }

    private static string[] Values(MusicNode node, string property) => property.ToLowerInvariant() switch
    {
        "dc:title" => [node.Title],
        "dc:creator" => [node.Creator],
        "upnp:artist" => node.Track is { } track ? [track.Artist, track.AlbumArtist] : [node.Artist],
        "upnp:album" => [node.Album],
        "upnp:genre" => node.Track?.Genres ?? [node.Genre],
        "dc:date" => [node.Year > 0 ? MusicDidl.Date(node.Year) : string.Empty],
        "@id" => [node.Id],
        "@parentid" => [node.ParentId],
        _ => [string.Empty]
    };

    internal static IEnumerable<MusicNode>? Sort(IEnumerable<MusicNode> nodes, string order)
    {
        var known = SortCapabilities.Split(',');
        var names = StringComparer.Create(CultureInfo.InvariantCulture, Loose);
        foreach (string part in order.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Reverse())
        {
            bool down = part[0] == '-';
            string property = part.TrimStart('+', '-');
            if (!known.Contains(property)) return null;
            if (property == "upnp:originalTrackNumber")
            {
                (int, int) Number(MusicNode n) => (n.Track?.Disc ?? 0, n.Track?.Number ?? 0);
                nodes = down ? nodes.OrderByDescending(Number) : nodes.OrderBy(Number);
                continue;
            }
            string Key(MusicNode n) => Values(n, property)[0];
            nodes = down ? nodes.OrderByDescending(Key, names) : nodes.OrderBy(Key, names);
        }
        return nodes;
    }
}
