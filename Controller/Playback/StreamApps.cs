namespace WiimControl;

sealed partial class WiimController
{
    private const int ShortestAppName = 3;

    private static readonly (string Id, string Name)[] PlayerIdAliases =
    [
        ("308046b0af4a39cb", "firefox"), ("chromium", "chrome"), ("zunemusic", "microsoftmediaplayer")
    ];

    private bool _streamOnlyApps;
    private List<AudioApp> _streamApps = [];

    internal bool StreamOnlyApps => _streamOnlyApps;
    internal IReadOnlyList<AudioApp> StreamApps => _streamApps;

    private bool StreamsOnlyApps => _streamOnlyApps && _streamApps.Count > 0 && AppSounds.Supported;

    private string StreamAppNames => string.Join(", ", _streamApps.Select(a => a.Name));

    internal async Task<bool> StreamChoiceAsync(string ip, bool onlyApps, IReadOnlyList<AudioApp> apps)
    {
        bool changed = onlyApps != _streamOnlyApps || onlyApps && !apps.Select(a => a.Key).ToHashSet().SetEquals(_streamApps.Select(a => a.Key));
        _streamOnlyApps = onlyApps;
        _streamApps = [.. apps];
        SaveConfig();
        if (!IsPlayingPcAudio(ip)) return await SetPcAudioAsync(ip, true);
        bool ok = !changed || await RestartPcCaptureAsync();
        SyncPcAudioUi();
        return ok;
    }

    internal static bool IsPlayerOf(string playerId, string appKey)
    {
        string id = PlainAppName(playerId), name = PlainAppName(appKey.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? appKey[..^4] : appKey);
        return name.Length >= ShortestAppName && (id.Contains(name, StringComparison.Ordinal) ||
            PlayerIdAliases.Any(a => id.Contains(a.Id, StringComparison.Ordinal) && name.Contains(a.Name, StringComparison.Ordinal)));
    }

    private static string PlainAppName(string text) => string.Concat(text.Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();

    private Func<string, bool>? StreamedPlayers()
    {
        if (_pcAudioIp == null || !StreamsOnlyApps) return null;
        var apps = _streamApps;
        return player => apps.Any(a => IsPlayerOf(player == LocalIp ? nameof(WiimControl) : player, a.Key));
    }

    private bool IsStreamed(ComputerTrack track) => StreamedPlayers()?.Invoke(track.Key.Split('\n')[0]) != false;
}
