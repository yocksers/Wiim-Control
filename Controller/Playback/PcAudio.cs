using System.Net;
using System.Net.Sockets;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    internal const string PcAudioTitle = "Sound from this computer";
    private static readonly TimeSpan PcAudioIdleLimit = TimeSpan.FromSeconds(20);

    private IPcAudioCapture? _pcCapture;
    private PcAudioServer? _pcServer;
    private string? _pcAudioIp;
    private readonly DispatcherTimer _pcAudioWatch = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool _pcAudioWatchHooked;

    internal static readonly bool PcAudioSupported = OperatingSystem.IsWindows() ||
        (OperatingSystem.IsLinux() && PulseMonitorCapture.Available) || (OperatingSystem.IsMacOS() && MacSoundCapture.Available);

    internal bool IsPlayingPcAudio(string ip) => _pcAudioIp == ip;

    internal static string? LocalAddressFor(string deviceIp)
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(IPAddress.Parse(deviceIp), 9);
            return (socket.LocalEndPoint as IPEndPoint)?.Address.ToString();
        }
        catch (Exception ex) when (ex is SocketException or FormatException) { return null; }
    }

    internal async Task<bool> SetPcAudioAsync(string ip, bool on)
    {
        bool ok = on ? await StartPcAudioAsync(ip) : await StopPcAudioAsync();
        SyncPcAudioUi();
        return ok;
    }

    private async Task<bool> StartPcAudioAsync(string ip)
    {
        if (!PcAudioSupported) return false;
        StopPcAudio();
        if (LocalAddressFor(ip) is not { } local) return false;
        if (!StartPcCapture()) return false;
        _pcServer!.CatchesUp = !HasStreamDelay(ip);
        _pcServer.AllowedClient = IPAddress.TryParse(ip, out var device) ? device : null;
        string url = $"http://{local}:{_pcServer.Port}{PcAudioServer.StreamPath}";
        if (!CommandSucceeded(await SendToDeviceAsync(ip, $"setPlayerCmd:play:{url}")))
        {
            StopPcAudio();
            return false;
        }
        _pcAudioIp = ip;
        if (_pcServer is { } listening) StartKeepingDelay(ip, listening);
        if (!_pcAudioWatchHooked)
        {
            _pcAudioWatchHooked = true;
            _pcAudioWatch.Tick += (_, _) => CheckPcAudioListener();
        }
        _pcAudioWatch.Start();
        return true;
    }

    private IPcAudioCapture CreatePcCapture() =>
        StreamsOnlyApps ? new AppSoundCapture(AppSounds.System(), _streamApps.Select(a => a.Key))
        : OperatingSystem.IsWindows() ? new LoopbackCapture()
        : OperatingSystem.IsMacOS() ? new MacSoundCapture()
        : new PulseMonitorCapture();

    private bool StartPcCapture(PcAudioServer? keep = null)
    {
        if (!PcAudioSupported) return false;
        try
        {
            var capture = CreatePcCapture();
            var server = keep != null && keep.SampleRate == capture.SampleRate ? keep : new PcAudioServer(capture.SampleRate);
            capture.Pcm += server.Write;
            capture.Stopped += () => Dispatcher.UIThread.Post(() => OnPcCaptureStopped(capture));
            _pcCapture?.Dispose();
            if (_pcServer != null && !ReferenceEquals(_pcServer, server)) _pcServer.Dispose();
            _pcCapture = capture;
            _pcServer = server;
            if (_pcAudioIp != null && IPAddress.TryParse(_pcAudioIp, out var target)) server.AllowedClient = target;
            return true;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException or SocketException or
                                       InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ErrorLog.Write("PC sound", ex);
            StopPcAudio();
            return false;
        }
    }

    private async Task<bool> StopPcAudioAsync()
    {
        string? ip = _pcAudioIp;
        StopPcAudio();
        return ip == null || CommandSucceeded(await SendToDeviceAsync(ip, "setPlayerCmd:stop"));
    }

    internal void StopPcAudio()
    {
        StopKeepingDelay();
        _pcAudioWatch.Stop();
        _pcCapture?.Dispose();
        _pcServer?.Dispose();
        _pcCapture = null;
        _pcServer = null;
        _pcAudioIp = null;
    }

    internal void OnInputChosen(string ip)
    {
        if (_pinkIp == ip)
        {
            StopPinkNoise();
            _ = RestoreEffectsAsync();
        }
        if (_pcAudioIp != ip) return;
        StopPcAudio();
        SyncPcAudioUi();
    }

    private void CheckPcAudioListener()
    {
        if (_pcServer is not { } server || server.ClientCount > 0 || DateTime.UtcNow - server.LastClientSeen < PcAudioIdleLimit) return;
        StopPcAudio();
        SyncPcAudioUi();
    }

    private static readonly TimeSpan PcCaptureRestartDelay = TimeSpan.FromSeconds(1.5);

    private void OnPcCaptureStopped(IPcAudioCapture capture)
    {
        if (!ReferenceEquals(capture, _pcCapture) || _pcAudioIp is not { } ip) return;
        DispatcherTimer.RunOnce(async () =>
        {
            if (!ReferenceEquals(capture, _pcCapture) || _pcAudioIp != ip) return;
            if (await RestartPcCaptureAsync()) return;
            StopPcAudio();
            SyncPcAudioUi();
            Notify("Casting this computer's sound stopped because its sound device is no longer available.");
            await SendToDeviceAsync(ip, "setPlayerCmd:stop");
        }, PcCaptureRestartDelay);
    }

    private void OnDefaultOutputChanged()
    {
        if (_pcCapture is not AppSoundCapture) _ = RestartPcCaptureAsync();
    }

    private async Task<bool> RestartPcCaptureAsync()
    {
        if (_pcAudioIp is not { } ip || _pcServer is not { } server) return false;
        if (!StartPcCapture(server))
        {
            SyncPcAudioUi();
            return false;
        }
        return ReferenceEquals(_pcServer, server) || await SetPcAudioAsync(ip, true);
    }

    private void SyncPcAudioUi()
    {
        _settingsWindow?.OnPcAudioChanged();
        _ = ReadComputerPlaybackAsync();
    }

    private DeviceStatus WithPcAudioTitle(string ip, DeviceStatus status) =>
        _pinkIp == ip && IsNetworkMode(status.Mode) &&
        (status.Title.Length == 0 || status.Title.Contains(PcAudioServer.StreamPath.TrimStart('/'), StringComparison.OrdinalIgnoreCase))
            ? status with { Title = PinkNoiseTitle, Artist = "Wiim Control", Album = string.Empty, BitDepth = PcAudioServer.StreamBits }
            : _pcAudioIp == ip && IsNetworkMode(status.Mode) &&
        (status.Title.Length == 0 || status.Title.Contains(PcAudioServer.StreamPath.TrimStart('/'), StringComparison.OrdinalIgnoreCase))
            ? status with
            {
                Title = PcAudioTitle, Artist = StreamsOnlyApps ? StreamAppNames : Environment.MachineName, Album = string.Empty, BitDepth = PcAudioServer.StreamBits, StreamFromComputer = true
            }
            : status;
}
