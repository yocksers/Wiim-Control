using Avalonia.Controls;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class LibraryPage
        {
            private const string AddPlexText = "Add Plex";
            private readonly Button _btnAddPlex = Pill(AddPlexText);
            private CancellationTokenSource? _plexLinking;

            private bool RemovableServer => SelectedLibraryServer is { IsShare: true } or { IsEmbyJellyfin: true } or { IsPlex: true };

            private async Task AddPlexAsync()
            {
                if (_plexLinking != null)
                {
                    _plexLinking.Cancel();
                    return;
                }
                _plexLinking = new CancellationTokenSource();
                _btnAddPlex.Content = "Waiting for Plex… click to cancel";
                _lblLibraryStatus.Text = "Sign in to Plex in your browser and allow Wiim Control";
                PlexSignIn? result;
                try { result = await window._owner.SignInPlexAsync(_plexLinking.Token); }
                catch (OperationCanceledException) { result = null; }
                finally
                {
                    _plexLinking.Dispose();
                    _plexLinking = null;
                    _btnAddPlex.Content = AddPlexText;
                }
                if (result == null)
                {
                    UpdateLibraryStatus();
                    return;
                }
                if (result.Problem != null)
                {
                    UpdateLibraryStatus();
                    await Dialogs.MessageAsync(window, result.Problem, window._scale);
                    return;
                }
                var added = window._owner.AddPlexServers(result.Servers);
                if (added.Count > 0) window._owner.SetLibraryServer(added[0].Udn);
                await RefillLibraryServersAsync();
            }
        }
    }
}
