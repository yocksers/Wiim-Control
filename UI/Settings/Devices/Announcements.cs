namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private LazyPage? _eqPageRef;
        private LazyPage? _roomFitPageRef;
        private LazyPage? _outputPageRef;
        private OutputPage? _outputView;
        private LazyPage? _ampPageRef;
        private GeneralPage? _generalView;

        internal void OnComputerPlaybackProblem() => _generalView?.UpdateComputerProblem();

        internal void OnEqualizerChanged(string ip)
        {
            if (_eqPageRef is { IsVisible: true } && _eq.EqIp == ip) _ = _eq.RefreshEqAsync();
            if (_roomFitPageRef is { IsVisible: true, Child: not null } && _eq.RoomFitIp == ip && !_eq.RoomFitEditing) _ = _eq.RefreshRoomFitAsync(quiet: true);
        }

        internal void OnOutputChanged(string ip)
        {
            if (_dashboardIp == ip) _ = RefreshDashboardOutputsAsync();
            if (_outputPageRef is { IsVisible: true } && _outputView?.ShowsDevice(ip) == true) _ = _outputView.RefreshOutputAsync(quiet: true);
        }

        internal void OnGroupsChanged()
        {
            if (IsVisible) _ = RefreshMultiroomAsync();
        }

        internal void OnVolumeRejected(string ip, int? kept)
        {
            _pendingVolumes.Remove(ip);
            if (kept is int volume && _volumes.TryGetValue(ip, out var known))
            {
                _volumes[ip] = known with { Volume = Math.Clamp(volume, 0, 100) };
                ApplyVolume(ip);
            }
            if (IsVisible) _ = RefreshDeviceStatusesAsync();
        }

        internal void OnScreenChanged(string ip)
        {
            if (_ampPageRef is { IsVisible: true }) _amp.OnScreenChanged(ip);
        }

    }
}
