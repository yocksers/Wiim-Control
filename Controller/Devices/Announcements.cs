using System.Collections.Concurrent;
using System.Text.Json;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private static readonly TimeSpan OwnChangeQuiet = TimeSpan.FromSeconds(3);
    private readonly ConcurrentDictionary<string, DateTime> _ownEqChanges = new();
    private static readonly AsyncLocal<bool> BackgroundEqWrite = new();

    private void NoteOwnEqChange(string ip, string command)
    {
        if (BackgroundEqWrite.Value) return;
        if (command.StartsWith("EQGet", StringComparison.Ordinal) || command.StartsWith("EQv2Get", StringComparison.Ordinal)) return;
        _ownEqChanges[ip] = DateTime.UtcNow;
    }

    private bool ChangedEqJustNow(string ip) => _ownEqChanges.TryGetValue(ip, out var when) && DateTime.UtcNow - when < OwnChangeQuiet;

    private void OnCommonEvent(string ip, string json)
    {
        string category;
        JsonElement body;
        try
        {
            using var doc = JsonDocument.Parse(json);
            category = Prop(doc.RootElement, "category").ToString();
            var found = Prop(doc.RootElement, "body");
            body = found.ValueKind == JsonValueKind.Undefined ? default : found.Clone();
        }
        catch (JsonException) { return; }
        switch (category)
        {
            case "equaliser":
                LoudnessEqEvent(ip);
                if (!ChangedEqJustNow(ip)) Settle($"{ip}|eq", () => _settingsWindow?.OnEqualizerChanged(ip));
                break;
            case "hardware" when Prop(body, "output_mode").ValueKind == JsonValueKind.String:
                Settle($"{ip}|output", () => _settingsWindow?.OnOutputChanged(ip));
                break;
            case "lpmrm":
                Settle("groups", () => _settingsWindow?.OnGroupsChanged());
                break;
            case "screen_config":
                Settle($"{ip}|screen", () => _settingsWindow?.OnScreenChanged(ip));
                break;
            case "volume_change_rejected" when Prop(body, "reason").ToString() == "volume_jump":
                VolumeJumpBlocked(ip, int.TryParse(Prop(body, "currentVolume").ToString(), out int kept) ? kept : null);
                break;
        }
    }

    private const int VolumeNoticeMs = 4000;

    private void VolumeJumpBlocked(string ip, int? kept)
    {
        if (kept is int stays && ip == _cachedIp && _cachedVolume != null) _cachedVolume = stays;
        if ((kept ?? (ip == _cachedIp ? _cachedVolume : null)) is int volume)
        {
            string notice = ip == _deviceIp ? Loc.T("Sudden volume increase blocked") : Loc.F("{0}: sudden volume increase blocked", DeviceNameOf(ip));
            bool muted = ip == _cachedIp && _cachedMuted == true;
            Dispatcher.UIThread.Post(() =>
            {
                _osd ??= new VolumeOsdWindow();
                _osd.ShowVolumeNotice(volume, muted, notice, _osdCorner, Math.Max(_osdDurationMs, VolumeNoticeMs), _osdScalePercent / 100.0);
            });
        }
        Dispatcher.UIThread.Post(() => _settingsWindow?.OnVolumeRejected(ip, kept));
    }

    private void EqualizerChangedBehindPage(string ip) =>
        Dispatcher.UIThread.Post(() => Settle($"{ip}|eq", () => _settingsWindow?.OnEqualizerChanged(ip)));

    private void Settle(string key, Action action)
    {
        if (!_eventRefreshPending.Add(key)) return;
        DispatcherTimer.RunOnce(() =>
        {
            _eventRefreshPending.Remove(key);
            action();
        }, EventRefreshDelay);
    }
}
