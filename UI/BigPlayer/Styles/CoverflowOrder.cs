namespace WiimControl;

internal static class CoverflowOrder
{
    internal const int Shown = 3;

    internal static bool SameTitle(string a, string b)
    {
        string x = a.Trim(), y = b.Trim();
        if (x.Length == 0 || y.Length == 0) return false;
        return x.Equals(y, StringComparison.OrdinalIgnoreCase) ||
               (Math.Min(x.Length, y.Length) >= 3 && (x.Contains(y, StringComparison.OrdinalIgnoreCase) || y.Contains(x, StringComparison.OrdinalIgnoreCase)));
    }

    internal static double FlipAngle(double resting, double turn)
    {
        double angle = resting + 180 * turn;
        return angle > 90 ? angle - 180 : angle;
    }

    internal static List<PlayedSong> Before(IReadOnlyList<PlayedSong> history, IReadOnlyList<PlayedSong> queueBefore, PlayedSong? now)
    {
        var shown = history.TakeLast(Shown).ToList();
        for (int i = queueBefore.Count - 1; i >= 0 && shown.Count < Shown; i--)
        {
            var song = queueBefore[i];
            if (shown.Any(s => SameTitle(s.Title, song.Title)) || (now != null && SameTitle(now.Title, song.Title))) continue;
            shown.Insert(0, song);
        }
        return shown;
    }

    internal static int Step(IReadOnlyList<PlayedSong> shownBefore, IReadOnlyList<PlayedSong> history, PlayedSong old, PlayedSong now)
    {
        if (shownBefore.Count > 0 && SameSong(shownBefore[^1], now)) return -1;
        return history.Count > 0 && history[^1].Same(old) ? 1 : 0;
    }

    internal static (PlayedSong? Known, List<PlayedSong> After) Move(IReadOnlyList<PlayedSong> before, IReadOnlyList<PlayedSong> after, PlayedSong old, PlayedSong now, int step)
    {
        if (step < 0) return (before[^1], after.Prepend(old).ToList());
        if (step == 0) return (null, after.ToList());
        for (int i = 0; i < after.Count; i++)
            if (SameSong(after[i], now)) return (after[i], after.Skip(i + 1).ToList());
        return (null, []);
    }

    private static bool SameSong(PlayedSong a, PlayedSong b) => a.Same(b) || SameTitle(a.Title, b.Title);
}
