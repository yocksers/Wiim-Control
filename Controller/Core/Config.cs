using System.Globalization;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    internal static string ConfigDirectory => Path.GetDirectoryName(_cfgPath) ?? AppContext.BaseDirectory;

    private static readonly string _cfgPath =
        OperatingSystem.IsWindows() ? Path.Combine(AppContext.BaseDirectory, "wiim.cfg")
        : OperatingSystem.IsMacOS() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support", "Wiim Control", "wiim.cfg")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "wiim-control", "wiim.cfg");

    private static bool IsAutoStartEnabled() => AutoStart.IsEnabled();

    private const string DrawsOnCpuKey = "drawsOnCpu";

    internal static bool DrewOnCpuLastTime()
    {
        try
        {
            return File.Exists(_cfgPath) && File.ReadLines(_cfgPath).Any(line =>
                line.IndexOf('=') is var idx and > 0 && line[..idx].Trim().Equals(DrawsOnCpuKey, StringComparison.OrdinalIgnoreCase) &&
                line[(idx + 1)..].Trim().Equals("true", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private void LoadConfig()
    {
        if (!File.Exists(_cfgPath)) return;
        string[] lines;
        try { lines = File.ReadAllLines(_cfgPath); }
        catch (Exception ex)
        {
            ErrorLog.Write("Settings", ex);
            return;
        }
        LoadConfigLines(lines);
    }

    internal void LoadConfigLines(IEnumerable<string> lines)
    {
        var settings = Settings().ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            int idx = line.IndexOf('=');
            if (idx >= 0 && settings.TryGetValue(line[..idx].Trim(), out var setting)) setting.Load(line[(idx + 1)..].Trim());
        }
    }

    internal IEnumerable<string> ConfigLines() => Settings().Where(s => s.Save != null).Select(s => $"{s.Key}={s.Save!()}");

    private sealed record Setting(string Key, Func<string>? Save, Action<string> Load);

    private static Setting Text(string key, Func<string> save, Action<string> load) => new(key, save, load);

    private static Setting Legacy(string key, Action<string> load) => new(key, null, load);

    private static Setting Flag(string key, Func<bool> get, Action<bool> set, bool onUnlessFalse = false) =>
        new(key, () => get().ToString(), value => set(onUnlessFalse ? !IsWord(value, "false") : IsWord(value, "true")));

    private static Setting Number(string key, Func<int> get, Action<int> set) =>
        new(key, () => get().ToString(CultureInfo.InvariantCulture), value =>
        {
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)) set(number);
        });

    private static Setting Choice<T>(string key, Func<T> get, Action<T> set) where T : struct, Enum =>
        new(key, () => get().ToString(), value => { if (Enum.TryParse<T>(value, true, out var choice)) set(choice); });

    private static Setting Names(string key, HashSet<string> names) => new(key, () => string.Join('\u0001', names), value => ParseNameSet(names, value));

    private static bool IsWord(string value, string word) => string.Equals(value, word, StringComparison.OrdinalIgnoreCase);

    private static HashSet<string> IdSet(string value) => new(value.Split('|', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    private IEnumerable<Setting> Settings() =>
    [
        Text("ip", () => _deviceIp, value => _deviceIp = value),
        Text("deviceUuid", () => _deviceUuid, value => _deviceUuid = value),
        Flag("logStep", () => _logStep, value => _logStep = value),
        Flag("forwardMediaKeys", () => _forwardMediaKeys, value => _forwardMediaKeys = value),
        Flag("mediaControls", () => _mediaControls, value => _mediaControls = value, onUnlessFalse: true),
        Flag("groupVolumeKeys", () => _groupVolumeKeys, value => _groupVolumeKeys = value),
        Flag("upnpGroupVolume", () => _upnpGroupVolume, value => _upnpGroupVolume = value),
        Text("groupLeader", () => _groupLeaderIp, value => _groupLeaderIp = value),
        Flag("linuxPortalShortcuts", () => _linuxPortalShortcuts, value => _linuxPortalShortcuts = value),
        Text("hotkeys", SerializeHotkeys, ParseHotkeys),
        Text("windowSize", () => _windowSize is { } size ? $"{(int)size.Width}x{(int)size.Height}" : "", value =>
        {
            if (value.Split('x') is [var w, var h] && int.TryParse(w, out int width) && int.TryParse(h, out int height) && width > 0 && height > 0)
                _windowSize = new Avalonia.Size(width, height);
        }),
        Flag("windowMaximized", () => _windowMaximized, value => _windowMaximized = value),
        Text("windowPosition", () => _windowPosition is { } at ? $"{at.X},{at.Y}" : "", value =>
        {
            if (value.Split(',') is [var a, var b] && int.TryParse(a, out int x) && int.TryParse(b, out int y))
                _windowPosition = new Avalonia.PixelPoint(x, y);
        }),
        Flag(DrawsOnCpuKey, () => _drawsOnCpu, value => _drawsOnCpu = value),
        Flag("sidebarHidden", () => _sidebarHidden, value => _sidebarHidden = value),
        Flag("borderlessWindow", () => _borderlessWindow, value => _borderlessWindow = value),
        Number("clockHours", () => _nowPlayingClockHours, value => _nowPlayingClockHours = ClockHoursChoice(value)),
        Flag("nowPlayingStationLogo", () => _nowPlayingStationLogo, value => _nowPlayingStationLogo = value),
        Flag("polaroidArtistPhoto", () => _polaroidArtistPhoto, value => _polaroidArtistPhoto = value),
        Flag("pixelArtwork", () => _pixelArtwork, value => _pixelArtwork = value),
        Choice("nixieArtwork", () => _nixieArtwork, value => _nixieArtwork = value),
        Flag("nowPlayingCornerClock", () => _nowPlayingCornerClock, value => _nowPlayingCornerClock = value),
        Number("nowPlayingControlsTransparency", () => _nowPlayingControlsTransparency, value => _nowPlayingControlsTransparency = Math.Clamp(value, 0, MostControlsTransparency)),
        Flag("nowPlayingSeekBar", () => _nowPlayingSeekBar, value => _nowPlayingSeekBar = value, onUnlessFalse: true),
        Flag("nowPlayingVolumeBar", () => _nowPlayingVolumeBar, value => _nowPlayingVolumeBar = value, onUnlessFalse: true),
        Flag("nowPlayingWhiteBars", () => _nowPlayingWhiteBars, value => _nowPlayingWhiteBars = value),
        Flag("timeRemaining", () => _timeRemaining, value => _timeRemaining = value),
        Choice("nowPlayingClockCorner", () => _nowPlayingClockCorner, value => _nowPlayingClockCorner = value),
        Flag("nowPlayingTextBackdrop", () => _nowPlayingTextBackdrop, value => _nowPlayingTextBackdrop = value),
        Number("backgroundMotion", () => (int)_backgroundMotion, value => _backgroundMotion = Enum.IsDefined((BackgroundMotion)value) ? (BackgroundMotion)value : BackgroundMotion.Off),
        Text("language", () => _language, value => _language = value),
        Flag("setupDone", () => _setupDone, value => _setupDone = value, onUnlessFalse: true),
        Flag("computerWired", () => _computerWired, value => _computerWired = value, onUnlessFalse: true),
        Flag("streamOnlyApps", () => _streamOnlyApps, value => _streamOnlyApps = value),
        Text("streamApps", () => AppSounds.Save(_streamApps), value => _streamApps = AppSounds.Load(value)),
        Text("theme", () => ThemeEngine.Serialize(_activeTheme), value => { if (ThemeEngine.ParseTheme(value) is { } theme) _activeTheme = theme; }),
        Text("themes", () => ThemeEngine.Serialize(_customThemes), value => _customThemes = ThemeEngine.ParseThemes(value)),
        Number("uiScale", () => _uiScalePercent, value => { if (value is >= 50 and <= 300) _uiScalePercent = value; }),
        Flag("suppressWindowsOSD", () => _suppress, value => _suppress = value),
        Flag("volumeKeys", () => _volumeKeys, value => _volumeKeys = value, onUnlessFalse: true),
        Number("volumeStep", () => _volumeStep, value => { if (value >= 1) _volumeStep = value; }),
        Choice("osdCorner", () => _osdCorner, value => _osdCorner = value),
        Number("osdDurationMs", () => _osdDurationMs, value => { if (value >= 200) _osdDurationMs = value; }),
        Number("osdScale", () => _osdScalePercent, value => { if (value is >= 50 and <= 300) _osdScalePercent = value; }),
        Legacy("enabledOutputs", value => { if (value.Length > 0) _legacyEnabledOutputIds = IdSet(value); }),
        Text("disabledOutputs", () => string.Join('|', _disabledOutputIds), value =>
        {
            _disabledOutputIds = IdSet(value);
            _legacyEnabledOutputIds = null;
        }),
        Text("computerLinks", SerializeComputerLinks, ParseComputerLinks),
        Flag("onlineArtwork", () => _onlineArtwork, value => _onlineArtwork = value),
        Flag("artistPhotoFallback", () => _artistPhotoFallback, value => _artistPhotoFallback = value, onUnlessFalse: true),
        Flag("spotify", () => _spotifyEnabled, value => _spotifyEnabled = value),
        Text("spotifyClientId", () => _spotifyClientId, value => _spotifyClientId = value),
        Text("spotifyToken", SaveSpotifyToken, LoadSpotifyToken),
        Text("spotifyUser", () => _spotifyUser, value => _spotifyUser = value),
        Text("spotifyProduct", () => _spotifyProduct, value => _spotifyProduct = value),
        Text("spotifyUserId", () => _spotifyUserId, value => _spotifyUserId = value),
        Text("spotifyScopes", () => _spotifyScopes, value => _spotifyScopes = value),
        Flag("tidal", () => _tidalEnabled, value => _tidalEnabled = value),
        Flag("deezer", () => _deezerEnabled, value => _deezerEnabled = value),
        Text("tidalClientId", () => _tidalClientId, value => _tidalClientId = value),
        Text("tidalToken", SaveTidalToken, LoadTidalToken),
        Text("tidalUser", () => _tidalUser, value => _tidalUser = value),
        Text("tidalCountry", () => _tidalCountry, value => _tidalCountry = value),
        Text("tidalScopes", () => _tidalScopes, value => _tidalScopes = value),
        Text("libraryServer", () => _libraryServer, value => _libraryServer = value),
        Choice("librarySort", () => _librarySort, value => _librarySort = value),
        Flag("libraryTiles", () => _libraryTiles, value => _libraryTiles = value),
        Flag("radioTiles", () => _radioTiles, value => _radioTiles = value),
        Text("deviceOrder", () => string.Join('|', _deviceOrder), value => _deviceOrder = value.Split('|', StringSplitOptions.RemoveEmptyEntries).ToList()),
        Text("radioFavorites", SerializeRadioFavorites, value => _radioFavorites = ParseRadioFavorites(value)),
        Text("libraryPins", () => SerializeLibraryPins(_libraryPins), value => _libraryPins = ParseLibraryPins(value)),
        Text("recent", SerializeRecent, value => _recent = ParseRecent(value)),
        Flag("checkUpdates", () => _checkUpdates, value => _checkUpdates = value, onUnlessFalse: true),
        Flag("firmwareChecks", () => _firmwareChecks, value => _firmwareChecks = value, onUnlessFalse: true),
        Flag("instantUpdates", () => _instantUpdates, value => _instantUpdates = value, onUnlessFalse: true),
        Text("skippedVersion", () => _skippedVersion, value => _skippedVersion = value),
        Text("linuxChecksDismissed", () => _linuxChecksDismissed, value => _linuxChecksDismissed = value),
        Text("micCalibration", () => _micCalibration?.Serialize() ?? string.Empty, value => _micCalibration = MicCalibration.Deserialize(value)),
        Text("micDevice", () => _micDevice, value => _micDevice = value),
        Flag("tabletMode", () => _tabletMode, value => _tabletMode = value),
        Number("idleBigPlayer", () => _idleBigPlayerSeconds, value => _idleBigPlayerSeconds = IdleBigPlayerChoices.Contains(value) ? value : 0),
        Flag("startMinimized", () => _startMinimized, value => _startMinimized = value),
        Flag("startFullScreen", () => _startFullScreen, value => _startFullScreen = value),
        Legacy("compactDevices", value => { if (IsWord(value, "true")) _deviceLayout = DeviceLayout.Compact; }),
        Choice("deviceLayout", () => _deviceLayout, value => _deviceLayout = value),
        Legacy("nowPlayingVinyl", value => { if (IsWord(value, "true")) _nowPlayingStyle = NowPlayingStyle.Vinyl; }),
        new("nowPlayingStyle", () => _nowPlayingStyle.ToString(), value =>
        {
            if (IsWord(value, "AmbientControls")) _nowPlayingStyle = NowPlayingStyle.Ambient;
            else if (Enum.TryParse<NowPlayingStyle>(value, true, out var style)) _nowPlayingStyle = style;
            if (_nowPlayingStyle == NowPlayingStyle.VuMeters) _vuStereo = true;
            if (_nowPlayingStyle == NowPlayingStyle.StereoAnalyzer) _spectrumStereo = true;
        }),
        Flag("nowPlayingVuStereo", () => _vuStereo, value => _vuStereo = value),
        Flag("nowPlayingSpectrumStereo", () => _spectrumStereo, value => _spectrumStereo = value),
        Text("nowPlayingBackdrop", () => SerializeStyleLevels(_nowPlayingBrightness), value => ParseStyleLevels(value, _nowPlayingBrightness)),
        Flag("nowPlayingLyrics", () => _nowPlayingLyrics, value => _nowPlayingLyrics = value),
        Flag("nowPlayingControls", () => _nowPlayingControls, value => _nowPlayingControls = value, onUnlessFalse: true),
        Number("vuSensitivity", () => _vuSensitivity, value => _vuSensitivity = Math.Clamp(value, -VuSensitivityLimit, VuSensitivityLimit)),
        Flag("analyzerBackground", () => _analyzerBackground, value => _analyzerBackground = value, onUnlessFalse: true),
        Flag("mascotHolidays", () => _mascotHolidays, value => _mascotHolidays = value, onUnlessFalse: true),
        Flag("vuFollowVolume", () => _vuFollowVolume, value => _vuFollowVolume = value),
        Flag("taskbarPlayer", () => _taskbarPlayer, value => _taskbarPlayer = value, onUnlessFalse: true),
        Flag("nowPlayingSplitClock", () => _nowPlayingSplitClock, value => _nowPlayingSplitClock = value, onUnlessFalse: true),
        Flag("nowPlayingAnalogClock", () => _nowPlayingAnalogClock, value => _nowPlayingAnalogClock = value),
        Legacy("nowPlayingWholeCover", value => { if (IsWord(value, "true")) _nowPlayingCoverFit = CoverFit.Whole; }),
        Choice("nowPlayingCoverFit", () => _nowPlayingCoverFit, value => _nowPlayingCoverFit = value),
        Flag("nowPlayingAlbumDetails", () => _nowPlayingAlbumDetails, value => _nowPlayingAlbumDetails = value),
        Flag("nowPlayingControlsUnder", () => _nowPlayingControlsUnder, value => _nowPlayingControlsUnder = value),
        Flag("nowPlayingText", () => _nowPlayingTextShown, value => _nowPlayingTextShown = value, onUnlessFalse: true),
        Flag("nowPlayingTextUnder", () => _nowPlayingTextUnder, value => _nowPlayingTextUnder = value),
        Number("localPlayerVolume", () => _localVolume, value => _localVolume = Math.Clamp(value, 0, 100)),
        Flag("localPlayerMuted", () => _localMuted, value => _localMuted = value),
        Flag("localPlayerShuffle", () => _localShuffle, value => _localShuffle = value),
        Number("localPlayerRepeat", () => _localRepeat, value => _localRepeat = value is 1 or 2 ? value : 0),
        Choice("nowPlayingControlsStyle", () => _nowPlayingControlsStyle, value => _nowPlayingControlsStyle = value),
        Text("nowPlayingLayouts", SerializeNowPlayingLayouts, ParseNowPlayingLayouts),
        Number("lyricsDelay", () => _lyricsDelayMs, value => _lyricsDelayMs = Math.Clamp(value, -LyricsDelayLimitMs, LyricsDelayLimitMs)),
        Flag("miniPlayerAuto", () => _miniPlayerAuto, value => _miniPlayerAuto = value),
        Flag("miniPlayerOnTop", () => _miniPlayerOnTop, value => _miniPlayerOnTop = value),
        Flag("miniPlayerCompactOnTop", () => _miniPlayerCompactOnTop, value => _miniPlayerCompactOnTop = value),
        Text("miniPlayers", () => SerializeMiniPlayerPlacements(_miniPlayerPlacements), value => ParseMiniPlayerPlacements(value, _miniPlayerPlacements)),
        Text("miniPlayersCompact", () => SerializeMiniPlayerPlacements(_miniPlayerCompactPlacements),
            value => ParseMiniPlayerPlacements(value, _miniPlayerCompactPlacements)),
        Text("miniPlayerCompact", () => string.Join('|', _miniPlayerCompactIps),
            value => _miniPlayerCompactIps.UnionWith(value.Split('|', StringSplitOptions.RemoveEmptyEntries))),
        Text("miniPlayerNoText", () => string.Join('|', _miniPlayerNoTextIps),
            value => _miniPlayerNoTextIps.UnionWith(value.Split('|', StringSplitOptions.RemoveEmptyEntries))),
        Text("miniPlayerNoControls", () => string.Join('|', _miniPlayerNoControlsIps),
            value => _miniPlayerNoControlsIps.UnionWith(value.Split('|', StringSplitOptions.RemoveEmptyEntries))),
        Flag("trackToasts", () => _trackToasts, value => _trackToasts = value),
        Legacy("artworkBackground", _ => { }),
        Text("loudness", SerializeLoudnessSettings, ParseLoudnessSettings),
        Text("loudnessCurves", SerializeLoudnessCurves, ParseLoudnessCurves),
        Text("loudnessSavedPeq", SerializeSavedPeq, ParseSavedPeq),
        Flag("loudnessAccepted", () => _loudnessAccepted, value => _loudnessAccepted = value),
        Names("hiddenEqPresets", _hiddenEqPresets),
        Names("hiddenPeqPresets", _hiddenPeqPresets),
        Names("lockedDevices", _lockedDevices),
        Names("collapsedSections", _collapsedSections),
        Text("roonCore", () => _roonCore, value => _roonCore = value),
        Text("roonTokens", SerializeRoonTokens, ParseRoonTokens),
        Flag("musicServer", () => _musicServerOn, value => _musicServerOn = value),
        Text("musicServerName", () => _musicServerName, value => _musicServerName = value),
        Flag("musicServerAwake", () => _musicServerAwake, value => _musicServerAwake = value),
        Number("musicServerPort", () => _musicServerPort, value => { if (value is > 1023 and < 65000) _musicServerPort = value; }),
        Text("musicFolders", () => string.Join('\u0001', _musicFolders), value => _musicFolders = [.. value.Split('\u0001', StringSplitOptions.RemoveEmptyEntries)]),
        Text("sharedFolders", SerializeSharedFolders, value => _sharedFolders = ParseSharedFolders(value)),
        Text("embyServers", SerializeEmbyServers, value => _embyServers = ParseEmbyServers(value)),
        Text("embyDeviceId", () => _embyDeviceId, value => _embyDeviceId = value),
        Text("plexServers", SerializePlexServers, value => _plexServers = ParsePlexServers(value)),
        Text("plexClientId", () => _plexClientId, value => _plexClientId = value),
        Text("plex", () => _plexEnabled?.ToString() ?? string.Empty, value => _plexEnabled = value.Length == 0 ? null : IsWord(value, "true")),
        Text("plexServer", () => _plexServer, value => _plexServer = value),
        Text("embyMusic", () => _embyMusicEnabled?.ToString() ?? string.Empty, value => _embyMusicEnabled = value.Length == 0 ? null : IsWord(value, "true")),
        Text("embyMusicServer", () => _embyMusicServer, value => _embyMusicServer = value),
        Text("otherDevices", SerializeOtherDevices, ParseOtherDevices),
        Text("allowOtherDevices", () => _allowOtherDevices ? "true" : "false", LoadAllowOtherDevices),
        Text("knownDevices", () => string.Join('\u0002', _knownDevices.Select(d => string.Join('\u0001', d.Name, d.Ip, d.Uuid))), value =>
        {
            if (value.Length == 0) return;
            _knownDevices = value.Split('\u0002', StringSplitOptions.RemoveEmptyEntries)
                .Select(entry => entry.Split('\u0001'))
                .Where(parts => parts.Length is 2 or 3 && parts[1].Length > 0)
                .Select(parts => new KnownDevice(parts[0], parts[1], parts.Length == 3 ? parts[2] : string.Empty))
                .ToList();
        })
    ];

    private static readonly TimeSpan ConfigSaveDelay = TimeSpan.FromSeconds(1);
    private readonly object _configGate = new();
    private bool _configDirty;
    private bool _configSaveQueued;
    private long _configVersion;
    private long _configWritten;

    private void SaveConfig()
    {
        if (_configLocked) return;
        _configDirty = true;
        if (_configSaveQueued) return;
        _configSaveQueued = true;
        Dispatcher.UIThread.Post(() => DispatcherTimer.RunOnce(() =>
        {
            _configSaveQueued = false;
            FlushConfig(wait: false);
        }, ConfigSaveDelay));
    }

    private async Task SaveConfigNowAsync()
    {
        if (_configLocked) return;
        _configDirty = true;
        await Dispatcher.UIThread.InvokeAsync(() => FlushConfig(wait: true));
    }

    internal void FlushConfig(bool wait = true)
    {
        if (!_configDirty || _configLocked) return;
        _configDirty = false;
        long version = ++_configVersion;
        var lines = ConfigLines().ToList();
        if (wait) WriteConfigVersion(version, lines);
        else _ = Task.Run(() => WriteConfigVersion(version, lines));
    }

    private void WriteConfigVersion(long version, List<string> lines)
    {
        lock (_configGate)
        {
            if (_configLocked || version <= _configWritten) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_cfgPath)!);
                WriteConfigFile(_cfgPath, lines);
                _configWritten = version;
            }
            catch (Exception ex)
            {
                Notify($"Couldn't save settings: {ex.Message}");
            }
        }
    }

    internal static void WriteConfigFile(string path, IEnumerable<string> lines)
    {
        string temp = path + ".tmp";
        File.WriteAllLines(temp, lines);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temp, path, overwrite: true);
    }

    private void SetSuppress(bool value)
    {
        _suppress = value;
        SaveConfig();
        SyncTrayCheckboxes();
        UpdateVolumeKeyRegistration();
    }
    private void SetVolumeKeys(bool value)
    {
        _volumeKeys = value;
        SaveConfig();
        UpdateVolumeKeyRegistration();
    }
    private void SetStartMinimized(bool value)
    {
        _startMinimized = value;
        if (value) _startFullScreen = false;
        SaveConfig();
    }

    private void SetStartFullScreen(bool value)
    {
        _startFullScreen = value;
        if (value) _startMinimized = false;
        SaveConfig();
    }
    private DeviceLayout _deviceLayout;
    internal bool CompactDevices => _deviceLayout == DeviceLayout.Compact;
    internal DeviceLayout DeviceLayout
    {
        get => _deviceLayout;
        set { _deviceLayout = value; SaveConfig(); }
    }
    internal NowPlayingStyle NowPlayingStyle
    {
        get => _nowPlayingStyle;
        set { _nowPlayingStyle = value; SaveConfig(); }
    }

    private bool _vuStereo;
    private bool _spectrumStereo;

    internal static NowPlayingStyle StyleFamily(NowPlayingStyle style) => style switch
    {
        NowPlayingStyle.VuMeters => NowPlayingStyle.VuMeter,
        NowPlayingStyle.StereoAnalyzer => NowPlayingStyle.Analyzer,
        _ => style
    };

    internal static bool HasChannelChoice(NowPlayingStyle style) => StyleFamily(style) is NowPlayingStyle.VuMeter or NowPlayingStyle.Analyzer;

    internal static bool IsStereoStyle(NowPlayingStyle style) => style is NowPlayingStyle.VuMeters or NowPlayingStyle.StereoAnalyzer;

    internal static NowPlayingStyle WithChannels(NowPlayingStyle style, bool stereo) => StyleFamily(style) switch
    {
        NowPlayingStyle.VuMeter => stereo ? NowPlayingStyle.VuMeters : NowPlayingStyle.VuMeter,
        NowPlayingStyle.Analyzer => stereo ? NowPlayingStyle.StereoAnalyzer : NowPlayingStyle.Analyzer,
        var other => other
    };

    internal bool StereoChosen(NowPlayingStyle style) => StyleFamily(style) switch
    {
        NowPlayingStyle.VuMeter => _vuStereo,
        NowPlayingStyle.Analyzer => _spectrumStereo,
        _ => false
    };

    internal void ChooseStereo(NowPlayingStyle style, bool stereo)
    {
        if (StyleFamily(style) == NowPlayingStyle.VuMeter) _vuStereo = stereo;
        else if (StyleFamily(style) == NowPlayingStyle.Analyzer) _spectrumStereo = stereo;
        else return;
        _nowPlayingStyle = WithChannels(style, stereo);
        SaveConfig();
    }

    internal static int DefaultNowPlayingBrightness(NowPlayingStyle style) => style switch
    {
        NowPlayingStyle.Ambient => 63,
        NowPlayingStyle.Gallery => 100,
        _ => 18
    };

    internal int NowPlayingBrightness(NowPlayingStyle style) =>
        _nowPlayingBrightness.TryGetValue(style, out int brightness) ? brightness : DefaultNowPlayingBrightness(style);

    internal void SetNowPlayingBrightness(NowPlayingStyle style, int brightness, bool save)
    {
        _nowPlayingBrightness[style] = Math.Clamp(brightness, 0, 100);
        if (save) SaveConfig();
    }

    private static void ParseStyleLevels(string value, Dictionary<NowPlayingStyle, int> levels)
    {
        foreach (var entry in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (entry.Split(':') is [var name, var number] && Enum.TryParse<NowPlayingStyle>(name, true, out var style) &&
                int.TryParse(number, out int level))
                levels[style] = Math.Clamp(level, 0, 100);
    }

    private static string SerializeStyleLevels(Dictionary<NowPlayingStyle, int> levels) => string.Join(',', levels.Select(l => $"{l.Key}:{l.Value}"));
    private void SetAutoStartSetting(bool value) { AutoStart.SetEnabled(value); SyncTrayCheckboxes(); }
    private void SetForwardMediaKeys(bool value)
    {
        _forwardMediaKeys = value;
        if (OperatingSystem.IsWindows()) (_shellWnd as ShellHookWindow)?.SetMediaKeysEnabled(value);
        SaveConfig();
        SyncTrayCheckboxes();
    }
    private void SetVolumeStep(int value) { _volumeStep = value; SaveConfig(); SyncTrayCheckboxes(); }
    private void SetLogStep(bool value) { _logStep = value; SaveConfig(); SyncTrayCheckboxes(); }
    private void SetOsdCorner(OsdCorner value) { _osdCorner = value; SaveConfig(); SyncTrayCheckboxes(); }
    private void SetOsdDuration(int value) { _osdDurationMs = value; SaveConfig(); SyncTrayCheckboxes(); }
    private void SetOsdScale(int value) { _osdScalePercent = value; SaveConfig(); }
    private void SetGroupVolumeKeys(bool value) { _groupVolumeKeys = value; SaveConfig(); }
    private void SetGroupLeader(string ip) { _groupLeaderIp = ip; SaveConfig(); }

    private async Task<bool> SetLinuxPortalShortcutsAsync(bool enabled)
    {
        _linuxPortalShortcuts = enabled;
        SaveConfig();
        if (_linuxShortcuts == null) return false;
        if (!enabled)
        {
            _linuxShortcuts.Unregister();
            return true;
        }
        bool registered = await _linuxShortcuts.RegisterAsync(_forwardMediaKeys);
        if (!registered)
        {
            _linuxPortalShortcuts = false;
            SaveConfig();
        }
        return registered;
    }

    private void SaveWindowState(Avalonia.Size size, bool maximized, Avalonia.PixelPoint? position)
    {
        _windowSize = size;
        _windowMaximized = maximized;
        if (position != null) _windowPosition = position;
        SaveConfig();
    }

    private void SetSidebarHidden(bool hidden)
    {
        _sidebarHidden = hidden;
        SaveConfig();
    }

    private bool _borderlessWindow;
    private string _language = string.Empty;

    internal string Language => Loc.Current;

    internal void SetLanguage(string code)
    {
        if (code == Loc.Current) return;
        ApplyLanguage(code);
        ReopenSettingsWindow();
    }

    private void ApplyLanguage(string code)
    {
        _language = code;
        Loc.Load(code);
        SaveConfig();
        RebuildTrayIcon();
    }

    private bool _nowPlayingStationLogo = true;
    private bool _polaroidArtistPhoto = true;
    private bool _pixelArtwork = true;
    private NixieArtPlace _nixieArtwork;
    private bool _nowPlayingCornerClock;
    private bool _nowPlayingTextBackdrop;
    private BackgroundMotion _backgroundMotion;
    private bool _drawsOnCpu;

    private void OnRenderInfoChanged()
    {
        if (RenderInfo.Gpu is not { } gpu) return;
        if (_drawsOnCpu != !gpu)
        {
            _drawsOnCpu = !gpu;
            SaveConfig();
        }
        _settingsWindow?.OnRenderInfoChanged();
    }

    internal BackgroundMotion NowPlayingBackgroundMotion
    {
        get => _backgroundMotion;
        set
        {
            if (_backgroundMotion == value) return;
            _backgroundMotion = value;
            SaveConfig();
        }
    }

    internal bool NowPlayingTextBackdrop
    {
        get => _nowPlayingTextBackdrop;
        set
        {
            if (_nowPlayingTextBackdrop == value) return;
            _nowPlayingTextBackdrop = value;
            SaveConfig();
        }
    }

    private OsdCorner _nowPlayingClockCorner = OsdCorner.TopLeft;

    internal OsdCorner NowPlayingClockCorner
    {
        get => _nowPlayingClockCorner;
        set
        {
            if (_nowPlayingClockCorner == value) return;
            _nowPlayingClockCorner = value;
            SaveConfig();
        }
    }

    internal const int MostControlsTransparency = 90;
    private int _nowPlayingControlsTransparency;
    private bool _nowPlayingSeekBar = true;
    private bool _nowPlayingVolumeBar = true;
    private bool _nowPlayingWhiteBars;

    internal int NowPlayingControlsTransparency => _nowPlayingControlsTransparency;

    internal void SetNowPlayingControlsTransparency(int percent, bool save)
    {
        _nowPlayingControlsTransparency = Math.Clamp(percent, 0, MostControlsTransparency);
        if (save) SaveConfig();
    }

    internal bool NowPlayingSeekBar
    {
        get => _nowPlayingSeekBar;
        set
        {
            if (_nowPlayingSeekBar == value) return;
            _nowPlayingSeekBar = value;
            SaveConfig();
        }
    }

    internal bool NowPlayingVolumeBar
    {
        get => _nowPlayingVolumeBar;
        set
        {
            if (_nowPlayingVolumeBar == value) return;
            _nowPlayingVolumeBar = value;
            SaveConfig();
        }
    }

    internal bool NowPlayingWhiteBars
    {
        get => _nowPlayingWhiteBars;
        set
        {
            if (_nowPlayingWhiteBars == value) return;
            _nowPlayingWhiteBars = value;
            SaveConfig();
        }
    }

    internal bool NowPlayingCornerClock
    {
        get => _nowPlayingCornerClock;
        set
        {
            if (_nowPlayingCornerClock == value) return;
            _nowPlayingCornerClock = value;
            SaveConfig();
        }
    }

    internal NixieArtPlace NixieArtwork
    {
        get => _nixieArtwork;
        set
        {
            if (_nixieArtwork == value) return;
            _nixieArtwork = value;
            SaveConfig();
        }
    }

    internal bool PixelArtwork
    {
        get => _pixelArtwork;
        set
        {
            if (_pixelArtwork == value) return;
            _pixelArtwork = value;
            SaveConfig();
        }
    }

    internal bool PolaroidArtistPhoto
    {
        get => _polaroidArtistPhoto;
        set
        {
            if (_polaroidArtistPhoto == value) return;
            _polaroidArtistPhoto = value;
            SaveConfig();
        }
    }

    internal bool NowPlayingStationLogo
    {
        get => _nowPlayingStationLogo;
        set
        {
            if (_nowPlayingStationLogo == value) return;
            _nowPlayingStationLogo = value;
            SaveConfig();
        }
    }

    internal static bool TitleBarForced => LinuxSession.OwnTitleBar;

    internal bool UsesOwnTitleBar => _borderlessWindow || TitleBarForced;

    internal bool BorderlessWindow
    {
        get => _borderlessWindow;
        set
        {
            if (_borderlessWindow == value) return;
            _borderlessWindow = value;
            SaveConfig();
        }
    }

    private readonly HashSet<string> _collapsedSections = [];

    private bool IsSectionCollapsed(string name) => _collapsedSections.Contains(name);

    private void SetSectionCollapsed(string name, bool collapsed)
    {
        if (collapsed ? !_collapsedSections.Add(name) : !_collapsedSections.Remove(name)) return;
        SaveConfig();
    }

    private void SetUiScale(int percent)
    {
        _uiScalePercent = percent;
        SaveConfig();
    }
}
