using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const int NpSpotifyMode = 31;
        private const int NpTidalConnectMode = 32;
        private const int NpQobuzConnectMode = 36;
        private static readonly TimeSpan NpQueueSpotifyRefresh = TimeSpan.FromSeconds(15);
        private static readonly IBrush NpQueueText = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255));
        private static readonly IBrush NpQueueMuted = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255));
        private static readonly IBrush NpQueueCurrent = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255));
        private static readonly IBrush NpQueueHover = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));
        private static readonly IBrush NpQueueArt = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));

        private sealed record NpQueueList(List<QueueEntry> Entries, int Current, string Name, QueueView? Source);

        private readonly Button _npQueueButton = new();
        private readonly Border _npQueuePanel = new()
        {
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 76, 32, 40), Padding = new Thickness(14, 18, 10, 14),
            CornerRadius = new CornerRadius(18), Background = LyricsPanelBackground, IsVisible = false
        };
        private readonly TextBlock _npQueueSubtitle = Loc.Keep(new TextBlock { FontSize = 13, Foreground = NpQueueMuted, TextTrimming = TextTrimming.CharacterEllipsis });
        private readonly StackPanel _npQueueRows = new() { Spacing = 2 };
        private readonly ScrollViewer _npQueueScroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        private readonly DispatcherTimer _npQueueTimer = new() { Interval = TimeSpan.FromSeconds(3) };
        private readonly Dictionary<string, Task<Bitmap?>> _npQueueArt = new();
        private readonly Dictionary<string, Bitmap> _npQueueBitmaps = new();
        private const int NpQueueMissLimit = 2;
        private const int NpSpotifyRetries = 3;
        private static readonly TimeSpan NpSpotifyRetryDelay = TimeSpan.FromSeconds(1.5);
        private bool _npQueueListShown;
        private int _npQueueMisses;
        private string _npQueueCheckedTitle = string.Empty;
        private QueueView _npQueueView = QueueView.Empty;
        private string _npQueueIp = string.Empty;
        private string _npQueueShownKey = string.Empty;
        private string _npQueueTitle = string.Empty;
        private DateTime _npQueueSpotifyAt = DateTime.MinValue;
        private int _npQueueVersion;
        private bool _npQueueBusy;

        private bool QueueAllowed => !LyricsOnly && !IsSplit(NpStyle);

        private bool QueueShown => _owner.NowPlayingQueue && !LyricsShown && QueueAllowed;

        private bool QueueWanted => QueueShown || NextUpShown || NpStyle is NowPlayingStyle.Coverflow or NowPlayingStyle.Glance;

        private Control BuildQueuePanel()
        {
            _npQueueButton.Classes.Add("pill");
            _npQueueButton.Click += (_, _) => ToggleQueuePanel(!QueueShown);
            var title = new TextBlock { Text = "Up next", FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = NpQueueText };
            var header = new StackPanel { Spacing = 2, Margin = new Thickness(10, 0, 10, 10), Children = { title, _npQueueSubtitle } };
            _npQueueScroll.Content = _npQueueRows;
            var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            grid.Children.Add(header);
            Grid.SetRow(_npQueueScroll, 1);
            grid.Children.Add(_npQueueScroll);
            _npQueuePanel.Child = grid;
            _npQueueTimer.Tick += async (_, _) => await RefreshQueuePanelAsync(force: false);
            return _npQueuePanel;
        }

        private void ToggleQueuePanel(bool show)
        {
            if (show && !QueueAllowed) return;
            _owner.NowPlayingQueue = show;
            if (show && _owner.NowPlayingLyrics) _owner.NowPlayingLyrics = false;
            ApplyLyricsVisibility();
        }

        private void ApplyQueueState()
        {
            bool on = QueueShown;
            _npQueueButton.IsVisible = QueueAllowed;
            _npQueueButton.Content = on ? "Hide up next" : "Up next";
            ToolTip.SetTip(_npQueueButton, on ? "Hide the queue" : "Show what played before and what plays next");
            bool wasOn = _npQueuePanel.IsVisible;
            _npQueuePanel.IsVisible = on;
            bool opened = on && (!wasOn || _npQueueRows.Children.Count == 0);
            if (opened) ShowQueueMessage("loading", "Loading…", clearNext: false);
            if (!on && wasOn) ClearQueueRows();
            if (QueueWanted)
            {
                bool starting = !_npQueueTimer.IsEnabled;
                _npQueueTimer.Start();
                if (starting || opened) Dispatcher.UIThread.Post(() => _ = RefreshQueuePanelAsync(force: true));
            }
            else _npQueueTimer.Stop();
            ApplyNextUp();
        }

        private void ClearQueueRows()
        {
            _npQueueVersion++;
            _npQueueRows.Children.Clear();
            _npQueueSubtitle.Text = string.Empty;
            _npQueueShownKey = string.Empty;
            ForgetQueueArt();
        }

        private void UpdateQueueTrack(DeviceStatus status)
        {
            string title = $"{status.Mode}\n{status.Title}\n{status.Artist}";
            if (title == _npQueueTitle) return;
            bool first = _npQueueTitle.Length == 0;
            _npQueueTitle = title;
            if (!first && QueueWanted && _npOverlay.IsVisible) _ = RefreshQueuePanelAsync(force: false, trackChanged: true);
        }

        private void ClearQueuePanel()
        {
            _npQueueTimer.Stop();
            _npQueuePanel.IsVisible = false;
            _npQueueVersion++;
            _npQueueRows.Children.Clear();
            _npQueueSubtitle.Text = string.Empty;
            _npQueueView = QueueView.Empty;
            _npQueueIp = string.Empty;
            _npQueueShownKey = string.Empty;
            _npQueueTitle = string.Empty;
            _npQueueSpotifyAt = DateTime.MinValue;
            _npQueueListShown = false;
            _npQueueMisses = 0;
            _npQueueCheckedTitle = string.Empty;
            ForgetQueueArt();
            ClearNextUp();
            ShowGlanceNext(null);
            ClearCoverflow();
        }

        private void ForgetQueueArt() => KeepQueueArtFor(new HashSet<string>());

        private void KeepQueueArtFor(IReadOnlySet<string> urls)
        {
            var gone = _npQueueArt.Keys.Where(url => !urls.Contains(url)).ToList();
            if (gone.Count == 0) return;
            var bitmaps = new List<Bitmap>();
            foreach (string url in gone)
            {
                _npQueueArt.Remove(url);
                if (_npQueueBitmaps.Remove(url, out var bitmap)) bitmaps.Add(bitmap);
            }
            if (bitmaps.Count > 0) Dispatcher.UIThread.Post(() => { foreach (var bitmap in bitmaps) bitmap.Dispose(); }, DispatcherPriority.Background);
        }

        private static bool SameTitle(string a, string b)
        {
            string x = a.Trim(), y = b.Trim();
            if (x.Length == 0 || y.Length == 0 || x.Equals(y, StringComparison.OrdinalIgnoreCase)) return true;
            return Math.Min(x.Length, y.Length) >= 3 &&
                   (x.Contains(y, StringComparison.OrdinalIgnoreCase) || y.Contains(x, StringComparison.OrdinalIgnoreCase));
        }

        private bool QueueBlip() => _npQueueListShown && ++_npQueueMisses < NpQueueMissLimit;

        private async Task RefreshQueuePanelAsync(bool force, bool trackChanged = false)
        {
            if (_npQueueBusy || !QueueWanted || !_npOverlay.IsVisible) return;
            if (_npIp is not { Length: > 0 } ip)
            {
                ShowQueueMessage("none", "No device is shown.");
                return;
            }
            _npQueueBusy = true;
            try
            {
                int mode = _statuses.TryGetValue(ip, out var status) ? status.Mode : -1;
                if (status != null && _owner.ComputerAppShownOn(status) is { } app)
                {
                    await RefreshComputerQueueAsync(ip, status, app, force || trackChanged);
                    return;
                }
                if (mode == NpSpotifyMode)
                {
                    await RefreshSpotifyQueueAsync(ip, status, force || trackChanged);
                    return;
                }
                if (NoQueueReason(mode) is { } why)
                {
                    if (ip == _npQueueIp && QueueBlip()) return;
                    _npQueueIp = ip;
                    _npQueueView = QueueView.Empty;
                    ShowQueueMessage($"none|{mode}", why, reason: why);
                    return;
                }
                if (!force && ip == _npQueueIp && _npQueueView.Kind != QueueKind.None)
                {
                    var state = await _owner.GetQueueStateAsync(ip);
                    if (_npIp != ip) return;
                    if (state.Signature == _npQueueView.Signature && state.Kind == _npQueueView.Kind && !QueueTitleChanged(ip, state.Current))
                    {
                        if (state.Current != _npQueueView.Current) _npQueueView = _npQueueView with { Current = state.Current };
                        ShowQueueList(ip, new NpQueueList(_npQueueView.Entries, _npQueueView.Current, _npQueueView.Name, _npQueueView));
                        return;
                    }
                }
                var view = await _owner.GetQueueAsync(ip);
                if (_npIp != ip || !QueueWanted) return;
                if (view.Kind == QueueKind.None || view.Entries.Count == 0)
                {
                    if (ip == _npQueueIp && QueueBlip()) return;
                    _npQueueIp = ip;
                    _npQueueView = view;
                    string? reason = NoQueueReason(mode);
                    ShowQueueMessage($"none|{mode}", reason ?? "This source has no queue.", reason: reason);
                    return;
                }
                _npQueueIp = ip;
                _npQueueView = view;
                ShowQueueList(ip, new NpQueueList(view.Entries, view.Current, view.Name, view));
            }
            catch (Exception)
            {
            }
            finally
            {
                _npQueueBusy = false;
            }
        }

        private bool QueueTitleChanged(string ip, int current)
        {
            if (!_statuses.TryGetValue(ip, out var status) || status.Title.Trim().Length == 0) return false;
            string title = status.Title.Trim();
            if (title == _npQueueCheckedTitle) return false;
            _npQueueCheckedTitle = title;
            return current >= 0 && current < _npQueueView.Entries.Count && !SameTitle(_npQueueView.Entries[current].Title, title);
        }

        private async Task RefreshComputerQueueAsync(string ip, DeviceStatus status, string app, bool now)
        {
            string? name = ComputerAppName(app);
            string why = ComputerQueueReason(name);
            if (name == "Spotify" || (name == WebBrowserApp && _owner.SpotifyLinked))
            {
                await RefreshSpotifyQueueAsync(ip, _owner.WithComputerPlayback(status), now, name == WebBrowserApp ? why : null);
                return;
            }
            _npQueueIp = ip;
            _npQueueView = QueueView.Empty;
            ShowQueueMessage($"computer|{name}", why, reason: why);
        }

        private async Task RefreshSpotifyQueueAsync(string ip, DeviceStatus? status, bool now, string? otherReason = null)
        {
            if (!_owner.SpotifyLinked)
            {
                _npQueueIp = ip;
                _npQueueView = QueueView.Empty;
                ShowQueueMessage("spotify|login", SpotifyLoginReason, reason: SpotifyLoginReason);
                return;
            }
            bool spotifyShown = _npQueueIp == ip && _npQueueView.Kind == QueueKind.None && _npQueueListShown;
            if (!now && spotifyShown && DateTime.UtcNow - _npQueueSpotifyAt < NpQueueSpotifyRefresh) return;
            _npQueueSpotifyAt = DateTime.UtcNow;
            var queue = await _owner.SpotifyQueueListAsync();
            if (_npIp != ip || !QueueWanted) return;
            string? problem = queue == null
                ? "Spotify didn't answer."
                : queue.Current is not { } playing || (status != null && !SameTitle(playing.Name, status.Title))
                    ? otherReason ?? "Spotify is playing from another account."
                    : null;
            if (problem != null)
            {
                if (spotifyShown && ++_npQueueMisses < NpSpotifyRetries)
                {
                    _ = RetrySpotifyQueueAsync(ip);
                    return;
                }
                _npQueueIp = ip;
                _npQueueView = QueueView.Empty;
                ShowQueueMessage(queue == null ? "spotify|error" : "spotify|other", problem, reason: problem);
                return;
            }
            var current = queue!.Current!;
            _npQueueIp = ip;
            _npQueueView = QueueView.Empty;
            var entries = new[] { current }.Concat(queue.Next)
                .Select(i => new QueueEntry(i.Name, i.Subtitle, i.Album, i.ImageUrl, TimeSpan.FromMilliseconds(i.DurationMs))).ToList();
            ShowQueueList(ip, new NpQueueList(entries, 0, "Spotify", null));
        }

        private async Task RetrySpotifyQueueAsync(string ip)
        {
            await Task.Delay(NpSpotifyRetryDelay);
            if (_npIp != ip || !QueueWanted || !_npOverlay.IsVisible) return;
            await RefreshQueuePanelAsync(force: false, trackChanged: true);
        }

        private const string SpotifyLoginReason = "Log in to Spotify on the Spotify page.";

        private static string? NoQueueReason(int mode) => mode switch
        {
            NpTidalConnectMode => "TIDAL Connect doesn't share its queue.",
            NpQobuzConnectMode => "Qobuz Connect doesn't share its queue.",
            1 => "AirPlay doesn't share a queue.",
            2 => "DLNA doesn't share a queue.",
            3 => "Alexa doesn't share its queue.",
            _ => null
        };

        private void ShowQueueMessage(string key, string text, bool clearNext = true, string? reason = null)
        {
            if (clearNext)
            {
                _npQueueListShown = false;
                _npQueueMisses = 0;
                SetNextUp(null, reason);
                ShowGlanceNext(null);
                ShowCoverflowQueue([], -1);
            }
            if (!QueueShown || key == _npQueueShownKey) return;
            _npQueueShownKey = key;
            _npQueueVersion++;
            _npQueueSubtitle.Text = string.Empty;
            _npQueueRows.Children.Clear();
            _npQueueRows.Children.Add(new TextBlock
            {
                Text = text, FontSize = 15, TextWrapping = TextWrapping.Wrap, Foreground = NpQueueMuted, Margin = new Thickness(10, 4, 10, 0)
            });
            ForgetQueueArt();
        }

        private void ShowQueueList(string ip, NpQueueList list)
        {
            int count = list.Entries.Count;
            _npQueueListShown = true;
            _npQueueMisses = 0;
            SetNextUp(list.Current + 1 >= 0 && list.Current + 1 < count ? list.Entries[list.Current + 1] : null);
            ShowGlanceNext(list.Current + 1 >= 0 && list.Current + 1 < count ? list.Entries[list.Current + 1] : null);
            ShowCoverflowQueue(list.Entries, list.Current);
            if (!QueueShown) return;
            string signature = string.Join("\n", list.Entries.Select(e => e.Title + "\t" + e.Artist));
            string key = $"{ip}|{list.Source?.Kind}|{list.Name}|{list.Current}|{signature}";
            if (key == _npQueueShownKey) return;
            _npQueueShownKey = key;
            int version = ++_npQueueVersion;
            string name = list.Source?.Kind is QueueKind.Lyrion or QueueKind.Roon || list.Source == null ? $" · {list.Name}" : string.Empty;
            _npQueueSubtitle.Text = (count == 1 ? Loc.T("1 track") : Loc.F("{0} tracks", count)) + name;
            _npQueueRows.Children.Clear();
            Control? currentRow = null;
            if (list.Current > 0)
            {
                _npQueueRows.Children.Add(QueueSection("Played"));
                for (int i = 0; i < list.Current && i < count; i++) _npQueueRows.Children.Add(QueueRow(ip, list, i, version));
            }
            if (list.Current >= 0 && list.Current < count)
            {
                _npQueueRows.Children.Add(QueueSection("Now playing"));
                currentRow = QueueRow(ip, list, list.Current, version);
                _npQueueRows.Children.Add(currentRow);
            }
            if (list.Current < count - 1)
            {
                _npQueueRows.Children.Add(QueueSection("Up next"));
                for (int i = Math.Max(0, list.Current + 1); i < count; i++) _npQueueRows.Children.Add(QueueRow(ip, list, i, version));
            }
            if (list.Source == null)
                _npQueueRows.Children.Add(new TextBlock
                {
                    Text = "Spotify doesn't let other apps jump to a queued track.", FontSize = 12, Foreground = NpQueueMuted,
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 12, 10, 0)
                });
            KeepQueueArtFor(list.Entries.Select(e => e.ArtUrl).Where(u => u.Length > 0).ToHashSet());
            if (currentRow != null)
            {
                void Scroll(object? sender, EventArgs e)
                {
                    _npQueueRows.LayoutUpdated -= Scroll;
                    if (version != _npQueueVersion) return;
                    var top = currentRow.TranslatePoint(new Point(0, 0), _npQueueRows);
                    if (top is { } point) _npQueueScroll.Offset = new Vector(0, Math.Max(0, point.Y - 40));
                }
                _npQueueRows.LayoutUpdated += Scroll;
            }
        }

        private static TextBlock QueueSection(string text) => new()
        {
            Text = Loc.T(text).ToUpper(CultureInfo.CurrentCulture), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = NpQueueMuted,
            Margin = new Thickness(10, 12, 0, 4)
        };

        private Control QueueRow(string ip, NpQueueList list, int index, int version)
        {
            var entry = list.Entries[index];
            bool current = index == list.Current, played = index < list.Current;
            var icon = new PathIcon
            {
                Data = Icons.Music, Width = 18, Height = 18, Foreground = NpQueueMuted,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            var art = new Image { Stretch = Stretch.UniformToFill, IsVisible = false };
            var picture = new Border
            {
                Width = 44, Height = 44, CornerRadius = new CornerRadius(6), ClipToBounds = true, Background = NpQueueArt,
                Child = new Panel { Children = { icon, art } }
            };
            var title = Loc.Keep(new TextBlock
            {
                Text = entry.Title.Length > 0 ? entry.Title : Loc.T("(untitled)"), FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = current ? FontWeight.SemiBold : FontWeight.Normal, Foreground = current ? Palette.Accent : NpQueueText
            });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0), Children = { title } };
            if (entry.Artist.Length > 0)
            {
                var artist = Loc.Keep(new TextBlock { Text = entry.Artist, FontSize = 13, Foreground = NpQueueMuted, TextTrimming = TextTrimming.CharacterEllipsis });
                text.Children.Add(artist);
            }
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            grid.Children.Add(picture);
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            if (entry.Duration > TimeSpan.Zero)
            {
                var length = new TextBlock
                {
                    Text = FormatTime((int)entry.Duration.TotalSeconds), FontSize = 13, Foreground = NpQueueMuted,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0)
                };
                Grid.SetColumn(length, 2);
                grid.Children.Add(length);
            }
            var bar = new Border
            {
                Width = 4, CornerRadius = new CornerRadius(2), Background = Palette.Accent, HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(-8, 2, 0, 2), IsVisible = current
            };
            var row = new Border
            {
                Child = new Panel { Children = { grid, bar } }, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(10),
                Background = current ? NpQueueCurrent : Brushes.Transparent, Opacity = played ? 0.55 : 1
            };
            if (!current && list.Source is { } source)
            {
                row.Cursor = new Cursor(StandardCursorType.Hand);
                ToolTip.SetTip(row, Loc.F("Play {0}", entry.Title));
                row.PointerEntered += (_, _) => row.Background = NpQueueHover;
                row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
                row.Tapped += async (_, _) => await JumpInQueueAsync(ip, source, index);
            }
            if (entry.ArtUrl.Length > 0) _ = LoadQueueArtAsync(entry.ArtUrl, art, icon, version);
            return row;
        }

        private async Task JumpInQueueAsync(string ip, QueueView view, int index)
        {
            if (await RefuseLockedAsync(ip)) return;
            if (!await _owner.QueueJumpAsync(ip, view, index))
            {
                await Dialogs.MessageAsync(_npWindow ?? (Window)this, "The device didn't accept the change to the queue.", _scale);
                return;
            }
            await Task.Delay(600);
            await RefreshQueuePanelAsync(force: true);
        }

        private async Task LoadQueueArtAsync(string url, Image art, PathIcon icon, int version)
        {
            if (!_npQueueArt.TryGetValue(url, out var download))
            {
                download = _owner.LoadThumbnailAsync(url, 112);
                _npQueueArt[url] = download;
                _ = KeepQueueArtAsync(download, url);
            }
            var bitmap = await download;
            if (bitmap == null || version != _npQueueVersion) return;
            art.Source = bitmap;
            art.IsVisible = true;
            icon.IsVisible = false;
        }

        private async Task KeepQueueArtAsync(Task<Bitmap?> download, string url)
        {
            var bitmap = await download;
            if (bitmap == null) return;
            if (_npQueueArt.TryGetValue(url, out var kept) && kept == download) _npQueueBitmaps[url] = bitmap;
            else bitmap.Dispose();
        }
    }
}
