using System.Diagnostics;
using System.Net;

namespace WiimControl;

sealed partial class WiimController
{
    internal const string PinkNoiseTitle = "Pink noise";
    private const int PinkNoiseRate = 48000;
    private const int PinkNoiseLead = PinkNoiseRate / 5;
    private PcAudioServer? _pinkServer;
    private CancellationTokenSource? _pinkStop;
    private string? _pinkIp;
    private static readonly TimeSpan SourceSettle = TimeSpan.FromMilliseconds(500);
    private const int SourceChecks = 8;
    private MeasureSaved? _measureSaved;
    private MicCalibration? _micCalibration;
    private string _micDevice = string.Empty;

    internal MicCalibration? MicCalibration
    {
        get => _micCalibration;
        set
        {
            _micCalibration = value;
            SaveConfig();
        }
    }

    internal string MicDevice
    {
        get => _micDevice;
        set
        {
            if (_micDevice == value) return;
            _micDevice = value;
            SaveConfig();
        }
    }

    private sealed record MeasureSaved(string Ip, string Source, string? EqPlugin, bool RoomFit, bool? Loudness, bool? VirtualX, DynamicBassInfo? Bass);

    internal bool IsPlayingPinkNoise(string ip) => _pinkIp == ip;

    internal async Task<bool> StartPinkNoiseAsync(string ip)
    {
        await StopPinkNoiseAsync();
        if (_pcAudioIp == ip)
        {
            StopPcAudio();
            SyncPcAudioUi();
        }
        if (LocalAddressFor(ip) is not { } local) return false;
        string before = (await GetEqStateAsync(ip))?.Source ?? string.Empty;
        var server = new PcAudioServer(PinkNoiseRate) { AllowedClient = IPAddress.TryParse(ip, out var device) ? device : null };
        var stop = new CancellationTokenSource();
        _pinkServer = server;
        _pinkStop = stop;
        _pinkIp = ip;
        new Thread(() => FeedPinkNoise(server, stop.Token)) { IsBackground = true, Name = "Pink noise" }.Start();
        string url = $"http://{local}:{server.Port}{PcAudioServer.StreamPath}";
        if (!CommandSucceeded(await SendToDeviceAsync(ip, $"setPlayerCmd:play:{url}")))
        {
            StopPinkNoise();
            return false;
        }
        await TurnEffectsOffAsync(ip, before);
        return true;
    }

    internal async Task StopPinkNoiseAsync()
    {
        string? ip = _pinkIp;
        StopPinkNoise();
        if (ip != null) await SendToDeviceAsync(ip, "setPlayerCmd:stop");
        await RestoreEffectsAsync();
        if (ip != null && LoudnessActive(ip)) RequestLoudness(ip, null);
    }

    private async Task TurnEffectsOffAsync(string ip, string before)
    {
        string source = before;
        for (int i = 0; i < SourceChecks; i++)
        {
            await Task.Delay(SourceSettle);
            if ((await GetEqStateAsync(ip))?.Source is { Length: > 0 } now && now != before)
            {
                source = now;
                break;
            }
        }
        var modes = await GetEqSourceModesAsync(ip);
        string? plugin = modes?.FirstOrDefault(m => m.Source == source) is { Enabled: true } mode ? mode.PluginUri : null;
        bool roomFit = (await GetRoomFitStateAsync(ip))?.Enabled == true;
        bool? loudness = await GetLoudnessAsync(ip);
        bool? virtualX = HasVirtualX(_deviceProjects.GetValueOrDefault(ip)) ? ParseVirtualX(await SendToDeviceAsync(ip, "get_virtualx_enable")) : null;
        var bass = await GetDynamicBassAsync(ip);
        _measureSaved = new MeasureSaved(ip, source, plugin, roomFit, loudness, virtualX, bass);
        if (plugin != null) await TurnEqOffAsync(ip, source, plugin);
        if (roomFit) await SetRoomFitEnabledAsync(ip, false);
        if (loudness == true) await SetLoudnessAsync(ip, false);
        if (virtualX == true) await SetVirtualXAsync(ip, false);
        if (bass != null && bass.Level > bass.Min) await SetDynamicBassAsync(ip, bass.Min);
        EqualizerChangedBehindPage(ip);
    }

    private async Task RestoreEffectsAsync(bool notify = true)
    {
        if (Interlocked.Exchange(ref _measureSaved, null) is not { } saved) return;
        string ip = saved.Ip;
        if (saved.EqPlugin != null) await SetEqTypeAsync(ip, saved.Source, saved.EqPlugin);
        if (saved.RoomFit) await SetRoomFitEnabledAsync(ip, true);
        if (saved.Loudness == true) await SetLoudnessAsync(ip, true);
        if (saved.VirtualX == true) await SetVirtualXAsync(ip, true);
        if (saved.Bass != null && saved.Bass.Level > saved.Bass.Min) await SetDynamicBassAsync(ip, saved.Bass.Level);
        if (notify) EqualizerChangedBehindPage(ip);
    }

    private void FinishMeasureForExit()
    {
        string? ip = _pinkIp;
        if (ip == null && _measureSaved == null) return;
        StopPinkNoise();
        try
        {
            Task.Run(async () =>
            {
                if (ip != null) await SendToDeviceAsync(ip, "setPlayerCmd:stop").ConfigureAwait(false);
                await RestoreEffectsAsync(notify: false).ConfigureAwait(false);
            }).Wait(TimeSpan.FromSeconds(4));
        }
        catch (AggregateException) { }
    }

    private void StopPinkNoise()
    {
        _pinkStop?.Cancel();
        _pinkStop?.Dispose();
        _pinkServer?.Dispose();
        _pinkStop = null;
        _pinkServer = null;
        _pinkIp = null;
    }

    private static void FeedPinkNoise(PcAudioServer server, CancellationToken token)
    {
        var noise = new PinkNoise(Environment.TickCount);
        var clock = Stopwatch.StartNew();
        long sent = 0;
        try
        {
            while (!token.IsCancellationRequested)
            {
                long due = (long)(clock.Elapsed.TotalSeconds * PinkNoiseRate) + PinkNoiseLead;
                if (due > sent)
                {
                    int frames = (int)Math.Min(due - sent, PinkNoiseRate / 2);
                    server.Write(noise.Pcm24Stereo(frames));
                    sent += frames;
                }
                Thread.Sleep(10);
            }
        }
        catch (ObjectDisposedException) { }
    }
}
