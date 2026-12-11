namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class LibraryPage
        {
            private bool RemovableServer => SelectedLibraryServer is { IsShare: true } or { IsEmbyJellyfin: true };
        }
    }
}
