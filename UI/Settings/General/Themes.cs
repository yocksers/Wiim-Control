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
        private sealed partial class ThemesPage(SettingsWindow window)
        {
            private readonly StackPanel _themeRows = new();
            private bool _themesHooked;

            private static readonly (string Label, Func<Theme, string> Get, Func<Theme, string, Theme> Set)[] ThemeColors =
            [
                ("Window background", t => t.Window, (t, v) => t with { Window = v }),
                ("Menu", t => t.Sidebar, (t, v) => t with { Sidebar = v }),
                ("Cards", t => t.Card, (t, v) => t with { Card = v }),
                ("Buttons and fields", t => t.Control, (t, v) => t with { Control = v }),
                ("Text", t => t.Text, (t, v) => t with { Text = v }),
                ("Secondary text", t => t.Muted, (t, v) => t with { Muted = v }),
                ("Accent", t => t.Accent, (t, v) => t with { Accent = v }),
                ("Menu scrollbar", t => ThemeEngine.Hex(ThemeEngine.ScrollbarColor(t)),
                    (t, v) => t with { Scrollbar = v })
            ];

            public Control Build()
            {
                var page = window.Page("Themes", null, [], _themeRows);
                page.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && page.IsVisible) RebuildThemes(); };
                if (!_themesHooked)
                {
                    ThemeEngine.Changed += () => { if (page.IsVisible) RebuildThemes(); };
                    _themesHooked = true;
                }
                return page;
            }

            private static IBrush BrushOf(string hex) => new SolidColorBrush(ThemeEngine.ColorOf(hex, Colors.Gray));

            internal static Control ThemeTile(Theme theme, bool active, Action<Theme> use)
            {
                var accent = new Border { Width = 34, Height = 10, CornerRadius = new CornerRadius(5), Background = BrushOf(theme.Accent) };
                var lines = new StackPanel
                {
                    Spacing = 5, Margin = new Thickness(8),
                    Children =
                    {
                        new TextBlock { Text = "Aa", FontWeight = FontWeight.Bold, Foreground = BrushOf(theme.Text) },
                        new Border { Height = 4, Width = 60, CornerRadius = new CornerRadius(2), Background = BrushOf(theme.Muted), HorizontalAlignment = HorizontalAlignment.Left },
                        accent
                    }
                };
                var card = new Border { Background = BrushOf(theme.Card), CornerRadius = new CornerRadius(6), Margin = new Thickness(6), Child = lines };
                var sidebar = new Border { Width = 26, Background = BrushOf(theme.Sidebar), CornerRadius = new CornerRadius(6, 0, 0, 6) };
                var preview = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
                preview.Children.Add(sidebar);
                Grid.SetColumn(card, 1);
                preview.Children.Add(card);
                var frame = new Border
                {
                    Width = 150, Height = 96, CornerRadius = new CornerRadius(8), Background = BrushOf(theme.Window), ClipToBounds = true, Child = preview,
                    BorderThickness = new Thickness(3), BorderBrush = active ? Palette.Accent : Brushes.Transparent
                };
                var caption = new TextBlock
                {
                    Text = theme.Name, Classes = { "small" }, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0),
                    MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = active ? Palette.AccentText : Palette.TextMuted
                };
                var tile = new StackPanel
                {
                    Margin = new Thickness(0, 0, 10, 10), Cursor = new Cursor(StandardCursorType.Hand), Background = Brushes.Transparent,
                    Children = { frame, caption }
                };
                ToolTip.SetTip(tile, active ? $"{theme.Name} (in use)" : $"Use {theme.Name}");
                tile.Tapped += (_, _) => { if (!active) use(theme); };
                return tile;
            }

            private void EditTheme(Func<Theme, Theme> change)
            {
                var current = ThemeEngine.Current;
                var updated = change(current);
                if (current.BuiltIn)
                {
                    window._owner.SaveTheme(updated with { Name = window._owner.FreeThemeName("My theme") });
                    return;
                }
                window._owner.SaveTheme(updated, current.Name);
            }

            private Control ThemeColorButton(string label, string hex, Func<string, Theme> apply)
            {
                var swatch = new Border
                {
                    Width = 22, Height = 22, CornerRadius = new CornerRadius(5), Background = BrushOf(hex),
                    BorderBrush = Palette.TextDim, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center
                };
                var button = new Button
                {
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 10,
                        Children = { swatch, new TextBlock { Text = hex.ToUpperInvariant(), VerticalAlignment = VerticalAlignment.Center } }
                    }
                };
                button.Classes.Add("pill");
                button.Click += async (_, _) =>
                {
                    if (await window.PickColorAsync(hex.TrimStart('#'), label) is { } picked) EditTheme(_ => apply("#" + picked.ToUpperInvariant()));
                };
                return button;
            }

            private FitComboBox BuildScaleChoice()
            {
                var scale = new FitComboBox();
                foreach (int percent in new[] { 80, 90, 100, 110, 125, 150, 175, 200 }) scale.Items.Add(ComboItem(percent, $"{percent}%"));
                var current = scale.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is int p && p == window._owner._uiScalePercent);
                if (current == null)
                {
                    current = ComboItem(window._owner._uiScalePercent, $"{window._owner._uiScalePercent}%");
                    scale.Items.Add(current);
                }
                scale.SelectedItem = current;
                scale.SelectionChanged += (_, _) =>
                {
                    if ((scale.SelectedItem as ComboBoxItem)?.Tag is not int percent || percent == window._owner._uiScalePercent) return;
                    window._owner.SetUiScale(percent);
                    window.ApplyScale(percent);
                };
                return scale;
            }

            private void RebuildThemes()
            {
                var current = ThemeEngine.Current;
                var tiles = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                foreach (var theme in window._owner.AllThemes) tiles.Children.Add(ThemeTile(theme, theme.Name == current.Name, window._owner.UseTheme));
                var cards = new List<Control>
                {
                    Card("Themes", tiles)
                };

                var rows = new List<Control>();
                foreach (var (label, get, set) in ThemeColors)
                    rows.Add(LabeledRow(label, ThemeColorButton(label, get(current), value => set(ThemeEngine.Current, value))));
                var roundness = AmpSlider(ThemeEngine.MinRoundness, ThemeEngine.MaxRoundness, current.Roundness, v => $"{v}%", false, out var roundnessRow);
                roundness.ValueCommitted += (_, _) =>
                {
                    if (roundness.Value != ThemeEngine.Current.Roundness) EditTheme(t => t with { Roundness = roundness.Value });
                };
                rows.Add(LabeledRow("Rounded corners", roundnessRow));

                var saveAs = Pill("Save as new theme");
                saveAs.Click += async (_, _) =>
                {
                    string? name = await Dialogs.PromptAsync(window, "Name for the new theme:", window._owner.FreeThemeName(ThemeEngine.Current.Name), window._scale);
                    if (string.IsNullOrWhiteSpace(name)) return;
                    name = name.Trim();
                    if (window._owner.ThemeNameTaken(name))
                    {
                        await Dialogs.MessageAsync(window, $"There's already a theme called {name}. Choose another name.", window._scale);
                        return;
                    }
                    window._owner.SaveTheme(ThemeEngine.Current with { Name = name });
                };
                var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 10, 0, 0), Children = { saveAs } };
                if (!current.BuiltIn)
                {
                    var rename = Pill("Rename");
                    rename.Click += async (_, _) =>
                    {
                        string old = ThemeEngine.Current.Name;
                        string? name = await Dialogs.PromptAsync(window, "New name for the theme:", old, window._scale);
                        if (string.IsNullOrWhiteSpace(name) || name.Trim() == old) return;
                        name = name.Trim();
                        if (window._owner.ThemeNameTaken(name, old))
                        {
                            await Dialogs.MessageAsync(window, $"There's already a theme called {name}. Choose another name.", window._scale);
                            return;
                        }
                        window._owner.SaveTheme(ThemeEngine.Current with { Name = name }, old);
                    };
                    var delete = Pill("Delete");
                    delete.Click += async (_, _) =>
                    {
                        string name = ThemeEngine.Current.Name;
                        if (!await Dialogs.ConfirmAsync(window, $"Delete the theme {name}? Wiim Control switches back to Dark.", window._scale)) return;
                        window._owner.DeleteTheme(name);
                    };
                    actions.Children.Add(rename);
                    actions.Children.Add(delete);
                }
                rows.Add(actions);
                cards.Add(Card(Loc.F("Edit {0}", Loc.T(current.Name)), rows.ToArray()));
                var borderless = new ToggleSwitch { IsChecked = window._owner.UsesOwnTitleBar, IsEnabled = !TitleBarForced };
                if (TitleBarForced) ToolTip.SetTip(borderless, "GNOME doesn't draw title bars for Wayland apps, so Wiim Control draws its own here.");
                borderless.IsCheckedChanged += (_, _) =>
                {
                    window._owner.BorderlessWindow = borderless.IsChecked == true;
                    window.ApplyBorderless();
                };
                cards.Add(Card("Window", LabeledRow("Scale", BuildScaleChoice()), ToggleRow("Borderless window", borderless)));
                SetRows(_themeRows, cards);
            }
        }
    }
}
