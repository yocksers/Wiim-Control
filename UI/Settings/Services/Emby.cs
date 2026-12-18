using Avalonia.Controls;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class LibraryPage
        {
            public async Task<bool> AskEmbySignInAsync(MediaServer server)
            {
                _lblLibraryStatus.Text = $"Checking {server.Name}…";
                if (!await window._owner.EmbySignInExpiredAsync(server)) return false;
                if (await window._owner.RenewSavedEmbySignInAsync(server)) return true;
                var password = new TextBox { PasswordChar = '•', Width = 360 };
                var content = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock { Text = $"Sign in to {server.Name}", Classes = { "heading" } },
                        new TextBlock
                        {
                            Text = $"The server signed Wiim Control out. Enter the password for {window._owner.EmbyUserOf(server)} again.",
                            TextWrapping = TextWrapping.Wrap, MaxWidth = 360, Classes = { "muted" }
                        },
                        ShareField("Password", password)
                    }
                };
                password.AttachedToVisualTree += (_, _) => password.Focus();
                while (true)
                {
                    (content.Parent as Panel)?.Children.Remove(content);
                    if (!await Dialogs.ChooseAsync(window, content, "Sign in", window._scale)) return false;
                    if (await window._owner.RenewEmbySignInAsync(server, password.Text ?? string.Empty) is not { } problem) return true;
                    await Dialogs.MessageAsync(window, problem, window._scale);
                }
            }

            private Task RemoveLibraryServerAsync() => RemoveSharedFolderAsync();
        }
    }
}
