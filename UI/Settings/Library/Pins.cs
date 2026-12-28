using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class LibraryPage
        {
            private readonly WrapPanel _libraryPinRow = new() { Margin = new Thickness(0, 0, 0, 10), IsVisible = false };
            private Button? _btnLibraryPin;
            private PathIcon? _libraryPinIcon;

            private bool PathCanBePinned => SelectedLibraryServer is { IsRoon: false } && !_libraryPath.Any(f => IsLibrarySearch(f.Id));

            private bool CanPinHere => _libraryPath.Count > 1 && PathCanBePinned;

            private IEnumerable<DropdownChoice> PinChoices(MediaEntry entry)
            {
                if (!entry.IsContainer || !PathCanBePinned || SelectedLibraryServer is not { } server) yield break;
                bool pinned = window._owner.IsLibraryPinned(server.Udn, entry.Id);
                yield return DropdownAction(pinned ? "Remove from shortcuts" : "Pin to shortcuts", () =>
                {
                    PinLibraryFolder(entry, !pinned);
                    return Task.CompletedTask;
                });
            }

            private bool PinnedHere => CanPinHere && SelectedLibraryServer is { } server && window._owner.IsLibraryPinned(server.Udn, _libraryPath[^1].Id);

            private Button BuildLibraryPinButton()
            {
                var (button, icon) = IconButton(Icons.PinOutline);
                button.VerticalAlignment = VerticalAlignment.Center;
                button.Click += (_, _) =>
                {
                    if (!CanPinHere || SelectedLibraryServer is not { } server) return;
                    window._owner.SetLibraryPin(new LibraryPin(server.Udn, server.Name, [.. _libraryPath]), !PinnedHere);
                    UpdateLibraryPins();
                };
                _btnLibraryPin = button;
                _libraryPinIcon = icon;
                return button;
            }

            private void PinLibraryFolder(MediaEntry folder, bool pinned)
            {
                if (SelectedLibraryServer is not { } server) return;
                window._owner.SetLibraryPin(new LibraryPin(server.Udn, server.Name, [.. _libraryPath, (folder.Id, folder.Title)]), pinned);
                UpdateLibraryPins();
            }

            private void UpdateLibraryPins()
            {
                if (_btnLibraryPin != null && _libraryPinIcon != null)
                {
                    bool pinned = PinnedHere;
                    _btnLibraryPin.IsVisible = CanPinHere;
                    _libraryPinIcon.Data = pinned ? Icons.Pin : Icons.PinOutline;
                    ToolTip.SetTip(_btnLibraryPin, pinned ? "Remove this folder from the shortcuts" : "Pin this folder to the shortcuts above the list");
                }
                _libraryPinRow.Children.Clear();
                var pins = window._owner.LibraryPins;
                _libraryPinRow.IsVisible = pins.Count > 0;
                var current = SelectedLibraryServer;
                foreach (var pin in pins)
                {
                    bool here = current?.Udn == pin.ServerUdn && _libraryPath.Count == pin.Path.Count && _libraryPath[^1].Id == pin.FolderId;
                    _libraryPinRow.Children.Add(LibraryPinChip(pin, here));
                }
            }

            private Border LibraryPinChip(LibraryPin pin, bool here)
            {
                var title = new ContentText
                {
                    Text = pin.Title, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis
                };
                var (remove, removeIcon) = IconButton(Icons.Close);
                removeIcon.Width = removeIcon.Height = 12;
                remove.Width = remove.Height = 22;
                remove.Padding = new Thickness(0);
                remove.VerticalAlignment = VerticalAlignment.Center;
                ToolTip.SetTip(remove, "Remove this shortcut");
                remove.Click += (_, _) =>
                {
                    window._owner.SetLibraryPin(pin, false);
                    UpdateLibraryPins();
                };
                var chip = new Border
                {
                    CornerRadius = new CornerRadius(16), Padding = new Thickness(10, 3, 4, 3), Margin = new Thickness(0, 0, 8, 6),
                    Background = here ? Palette.CardActive : Palette.Card, Cursor = new Cursor(StandardCursorType.Hand),
                    Child = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 6,
                        Children =
                        {
                            new PathIcon { Data = Icons.Pin, Width = 13, Height = 13, Foreground = Palette.AccentText, VerticalAlignment = VerticalAlignment.Center },
                            title, remove
                        }
                    }
                };
                ToolTip.SetTip(chip, Loc.F("Open {0}", string.Join(" › ", pin.Path.Select(f => f.Title))));
                chip.PointerEntered += (_, _) => chip.Background = Palette.CardActive;
                chip.PointerExited += (_, _) => chip.Background = here ? Palette.CardActive : Palette.Card;
                chip.Tapped += async (_, e) =>
                {
                    if (e.Source is Avalonia.Visual source && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<Button>(source, includeSelf: true) != null) return;
                    await OpenLibraryPinAsync(pin);
                };
                return chip;
            }

            private async Task OpenLibraryPinAsync(LibraryPin pin)
            {
                var item = _cboLibraryServer.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as MediaServer)?.Udn == pin.ServerUdn);
                if (item?.Tag is not MediaServer server)
                {
                    await Dialogs.MessageAsync(window, Loc.F("{0} isn't available right now. Check that it's switched on, then click Find servers / USB.", pin.ServerName), window._scale);
                    return;
                }
                if (!ReferenceEquals(_cboLibraryServer.SelectedItem, item))
                {
                    _libraryFilling = true;
                    try { _cboLibraryServer.SelectedItem = item; }
                    finally { _libraryFilling = false; }
                    window._owner.SetLibraryServer(server.Udn);
                }
                await OpenLibraryPathAsync(server, [("0", server.Name), .. pin.Path.Skip(1)]);
            }
        }
    }
}
