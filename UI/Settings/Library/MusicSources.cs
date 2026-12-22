using Avalonia.Controls;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private abstract class MusicSource(SettingsWindow window)
        {
            protected SettingsWindow Window => window;
            protected WiimController Owner => window._owner;

            public abstract string Title { get; }
            public abstract string ServerName { get; }
            public abstract bool Enabled { get; }
            public abstract string OffText { get; }
            public abstract IReadOnlyList<MediaServer> Servers { get; }
            public abstract MediaServer? Server { get; }
            public abstract void Select(MediaServer server);
            public abstract string SignInHeading { get; }
            public abstract string SignInText { get; }
            public abstract string AddText { get; }
            public abstract string AddTip { get; }
            public abstract bool AddWhenSignedIn { get; }
            public abstract string RemoveText { get; }
            public abstract string RemoveTip { get; }
            public abstract string SearchHint { get; }
            public abstract Task<bool> AddAsync(Button button, TextBlock status);
            public abstract Task<bool> RemoveAsync(MediaServer server);
            public abstract Task<List<MusicShelf>?> HomeAsync(MediaServer server);
            public abstract Task<List<MusicShelf>?> SearchAsync(MediaServer server, string query);
            public abstract Task<MusicDetail?> DetailAsync(MediaServer server, MusicItem item);
            public abstract Task<List<MediaEntry>?> TracksAsync(MediaServer server, MusicItem item);
            public abstract Task<bool> ReconnectAsync(MediaServer server);
            public abstract string PlayId(MediaServer server, MusicItem item);
            public abstract MusicItem AlbumOf(MediaServer server, MusicItem track);
            public abstract MusicItem ArtistOf(MediaServer server, string id, string name);
            public virtual MusicItem? MixOf(MediaServer server, MusicItem item) => null;
            public virtual bool CanFavorite => false;
            public virtual Task<bool> SetFavoriteAsync(MediaServer server, MusicItem item, bool favorite) => Task.FromResult(false);
        }

        private sealed class PlexSource(SettingsWindow window) : MusicSource(window)
        {
            private const string SignInButton = "Sign in with Plex";
            private CancellationTokenSource? _linking;

            public override string Title => "Plex";
            public override string ServerName => "Plex server";
            public override bool Enabled => Owner.PlexEnabled;
            public override string OffText => "Plex is switched off. Switch it on in Services, under Wiim Control - Plex.";
            public override IReadOnlyList<MediaServer> Servers => Owner.PlexServers.ToList();
            public override MediaServer? Server => Owner.PlexMusicServer;
            public override void Select(MediaServer server) => Owner.SetPlexServer(server.Udn);
            public override string SignInHeading => "Sign in to Plex";
            public override string SignInText =>
                "Sign in with your Plex account to browse and play the music on your Plex Media Server. " +
                "Your browser opens the Plex sign-in page. After you allow Wiim Control there, your servers with a music library show up here.";
            public override string AddText => SignInButton;
            public override string AddTip => "Opens Plex in your browser. Sign in there and allow Wiim Control";
            public override bool AddWhenSignedIn => false;
            public override string RemoveText => "Sign out";
            public override string RemoveTip => "Remove your Plex sign-in from Wiim Control";
            public override string SearchHint => "Search your Plex music";

            public override async Task<bool> AddAsync(Button button, TextBlock status)
            {
                if (_linking != null)
                {
                    _linking.Cancel();
                    return false;
                }
                _linking = new CancellationTokenSource();
                button.Content = "Waiting for Plex… click to cancel";
                status.Text = "Sign in to Plex in your browser and allow Wiim Control";
                PlexSignIn? result;
                try { result = await Owner.SignInPlexAsync(_linking.Token); }
                catch (OperationCanceledException) { result = null; }
                finally
                {
                    _linking.Dispose();
                    _linking = null;
                    button.Content = SignInButton;
                }
                status.Text = string.Empty;
                if (result?.Problem is { } problem)
                {
                    await Dialogs.MessageAsync(Window, problem, Window._scale);
                    return false;
                }
                if (result == null) return false;
                var added = Owner.AddPlexServers(result.Servers);
                if (added.Count > 0) Owner.SetPlexServer(added[0].Udn);
                return added.Count > 0;
            }

            public override async Task<bool> RemoveAsync(MediaServer server)
            {
                if (!await Dialogs.ConfirmAsync(Window, "Sign out of Plex in Wiim Control? The music on your Plex server isn't touched, and you can sign in again at any time.",
                        Window._scale)) return false;
                Owner.SignOutPlex();
                return true;
            }

            public override Task<List<MusicShelf>?> HomeAsync(MediaServer server) => Owner.PlexHomeAsync(server);
            public override Task<List<MusicShelf>?> SearchAsync(MediaServer server, string query) => Owner.PlexSearchAsync(server, query);
            public override Task<MusicDetail?> DetailAsync(MediaServer server, MusicItem item) => Owner.PlexDetailAsync(server, item);
            public override Task<List<MediaEntry>?> TracksAsync(MediaServer server, MusicItem item) => Owner.PlexTracksAsync(server, item);
            public override Task<bool> ReconnectAsync(MediaServer server) => Owner.ReconnectPlexAsync(server);
            public override string PlayId(MediaServer server, MusicItem item) => PlexPlayId(item);
            public override MusicItem AlbumOf(MediaServer server, MusicItem track) => PlexAlbumOf(track);
            public override MusicItem ArtistOf(MediaServer server, string id, string name) => PlexArtistOf(id, name);
        }

        private sealed class EmbySource(SettingsWindow window) : MusicSource(window)
        {
            public override string Title => Owner.EmbyMusicTitle;
            public override string ServerName => Server is { } server ? $"{Owner.EmbyProductOf(server.Udn)} server" : "server";
            public override bool Enabled => Owner.EmbyMusicEnabled;
            public override string OffText => "Emby and Jellyfin are switched off. Switch them on in Services, under Wiim Control - Emby / Jellyfin.";
            public override IReadOnlyList<MediaServer> Servers => Owner.EmbyServers.ToList();
            public override MediaServer? Server => Owner.EmbyMusicServer;
            public override void Select(MediaServer server) => Owner.SetEmbyMusicServer(server.Udn);
            public override string SignInHeading => "Add an Emby or Jellyfin server";
            public override string SignInText =>
                "Add your Emby or Jellyfin server to browse and play its music, with your favourites, artists, albums, playlists and Instant Mix. " +
                "The WiiM device plays the music straight from the server, so this computer doesn't need to stay on.";
            public override string AddText => "Add server";
            public override string AddTip => "Add another Emby or Jellyfin server";
            public override bool AddWhenSignedIn => true;
            public override string RemoveText => "Remove server";
            public override string RemoveTip => "Remove this server from Wiim Control";
            public override string SearchHint => Server is { } server ? $"Search your {Owner.EmbyProductOf(server.Udn)} music" : "Search your music";
            public override bool CanFavorite => true;

            public override async Task<bool> AddAsync(Button button, TextBlock status)
            {
                var address = new TextBox { PlaceholderText = "http://192.168.1.20:8096 or https://music.example.com", Width = 360 };
                var user = new TextBox { Width = 360 };
                var password = new TextBox { PasswordChar = '•', Width = 360 };
                var name = new TextBox { PlaceholderText = "Optional", Width = 360 };
                var content = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock { Text = "Add Emby or Jellyfin server", Classes = { "heading" } },
                        new TextBlock
                        {
                            Text = "The WiiM device plays the music straight from the server, so this computer doesn't need to stay on. " +
                                   "The server can be at home or on the internet, as long as the WiiM device can reach it.",
                            TextWrapping = TextWrapping.Wrap, MaxWidth = 360, Classes = { "muted" }
                        },
                        ShareField("Server address", address),
                        ShareField("User name", user),
                        ShareField("Password", password),
                        ShareField("Name in the list", name)
                    }
                };
                ToolTip.SetTip(address, "Without a port, the usual Emby and Jellyfin port 8096 is also tried");
                while (true)
                {
                    (content.Parent as Panel)?.Children.Remove(content);
                    if (!await Dialogs.ChooseAsync(Window, content, "Add", Window._scale)) return false;
                    string userName = user.Text?.Trim() ?? string.Empty;
                    if ((address.Text?.Trim() ?? string.Empty).Length == 0 || userName.Length == 0)
                    {
                        await Dialogs.MessageAsync(Window, "Please enter the server address and your user name.", Window._scale);
                        continue;
                    }
                    status.Text = "Connecting…";
                    var info = await Owner.GetEmbyServerInfoAsync(address.Text!);
                    if (info == null)
                    {
                        status.Text = string.Empty;
                        await Dialogs.MessageAsync(Window, "No Emby or Jellyfin server answered at that address. Check the address, including http:// or https:// and the port.",
                            Window._scale);
                        continue;
                    }
                    string title = name.Text?.Trim() is { Length: > 0 } given ? given : $"{info.Product} · {info.ServerName}";
                    status.Text = $"Signing in to {info.ServerName}…";
                    var result = await Owner.SignInEmbyAsync(info, userName, password.Text ?? string.Empty, title);
                    status.Text = string.Empty;
                    if (result.Server is not { } server)
                    {
                        await Dialogs.MessageAsync(Window, result.Problem ?? "The server didn't accept the sign-in.", Window._scale);
                        continue;
                    }
                    var added = Owner.AddEmbyServer(server);
                    Owner.SetEmbyMusicServer(added.Udn);
                    return true;
                }
            }

            public override async Task<bool> RemoveAsync(MediaServer server)
            {
                if (!await Dialogs.ConfirmAsync(Window, $"Remove {server.Name} from Wiim Control? The music on the server isn't touched.", Window._scale)) return false;
                await Owner.RemoveEmbyServerAsync(server);
                return true;
            }

            public override Task<List<MusicShelf>?> HomeAsync(MediaServer server) => Owner.EmbyHomeAsync(server);
            public override Task<List<MusicShelf>?> SearchAsync(MediaServer server, string query) => Owner.EmbySearchAsync(server, query);
            public override Task<MusicDetail?> DetailAsync(MediaServer server, MusicItem item) => Owner.EmbyDetailAsync(server, item);
            public override Task<List<MediaEntry>?> TracksAsync(MediaServer server, MusicItem item) => Owner.EmbyTracksAsync(server, item);

            public override async Task<bool> ReconnectAsync(MediaServer server) =>
                await Owner.EmbySignInExpiredAsync(server) && (await Owner.RenewSavedEmbySignInAsync(server) || await Window._library.AskEmbySignInAsync(server));

            public override string PlayId(MediaServer server, MusicItem item) => Owner.EmbyPlayId(server, item);
            public override MusicItem AlbumOf(MediaServer server, MusicItem track) => Owner.EmbyAlbumOf(server, track);
            public override MusicItem ArtistOf(MediaServer server, string id, string name) => Owner.EmbyArtistOf(server, id, name);
            public override MusicItem? MixOf(MediaServer server, MusicItem item) => Owner.EmbyInstantMix(server, item);
            public override Task<bool> SetFavoriteAsync(MediaServer server, MusicItem item, bool favorite) => Owner.SetEmbyFavoriteAsync(server, item, favorite);
        }
    }
}
