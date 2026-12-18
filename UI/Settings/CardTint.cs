using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private static readonly TimeSpan CardTintFade = TimeSpan.FromMilliseconds(900);
        private static readonly TimeSpan CardTintClearDelay = TimeSpan.FromMilliseconds(1500);
        private const double CardBlurOpacity = 0.42;
        private const double CardGlowBlur = 30;
        private const byte CardGlowAlpha = 0x60;
        private const byte CardTrackAlpha = 0x33;
        private static readonly SolidColorBrush CardTintTrack = new();

        private sealed class CardTint(Border card, Border front, Border back)
        {
            public Border Card { get; } = card;
            public Border Front { get; set; } = front;
            public Border Back { get; set; } = back;
            public Color? Color { get; set; }
            public int Version { get; set; }

            public bool Shows(Bitmap bitmap) => ReferenceEquals(BlurOf(Front), bitmap) || ReferenceEquals(BlurOf(Back), bitmap);
        }

        private readonly Dictionary<string, CardTint> _cardTints = new();
        private bool _cardTintThemeHooked;

        private static Transitions CardBlurTransitions() => new() { new DoubleTransition { Property = Visual.OpacityProperty, Duration = CardTintFade } };

        private static Border CardBlurImage() => new() { Opacity = 0, IsHitTestVisible = false, Transitions = CardBlurTransitions() };

        private static Bitmap? BlurOf(Border layer) => (layer.Background as ImageBrush)?.Source as Bitmap;

        private static void SetBlur(Border layer, Bitmap bitmap) =>
            layer.Background = new ImageBrush { Source = bitmap, Stretch = Stretch.UniformToFill };

        private static LinearGradientBrush CardBlurFade() => new()
        {
            StartPoint = new RelativePoint(0, 0.2, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0.8, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Colors.Black, 0), new GradientStop(Color.FromArgb(0xC0, 0, 0, 0), 0.25),
                new GradientStop(Color.FromArgb(0x40, 0, 0, 0), 0.5), new GradientStop(Colors.Transparent, 0.7)
            }
        };

        private void TintCardFromArt(string ip, Border card, ArtworkView art)
        {
            art.FlipOnChange = true;
            var front = CardBlurImage();
            var back = CardBlurImage();
            var layer = new Border
            {
                ClipToBounds = true, IsHitTestVisible = false, OpacityMask = CardBlurFade(), Child = new Panel { Children = { back, front } }
            };
            void FitLayer()
            {
                var padding = card.Padding;
                layer.CornerRadius = card.CornerRadius;
                layer.Margin = new Thickness(-padding.Left, -padding.Top, -padding.Right, -padding.Bottom);
            }
            card.PropertyChanged += (_, e) =>
            {
                if (e.Property == Border.CornerRadiusProperty || e.Property == Decorator.PaddingProperty) FitLayer();
            };
            FitLayer();
            if (card.Child is { } content)
            {
                card.Child = null;
                card.Child = new Panel { Children = { layer, content } };
            }

            var previous = _cardTints.GetValueOrDefault(ip);
            var tint = new CardTint(card, front, back) { Color = previous?.Color };
            if (previous != null && BlurOf(previous.Front) is { } shown && previous.Front.Opacity > 0)
            {
                front.Transitions = null;
                SetBlur(front, shown);
                front.Opacity = CardBlurOpacity;
                front.Transitions = CardBlurTransitions();
            }
            _cardTints[ip] = tint;
            card.Transitions ??= [];
            card.Transitions.Add(new BoxShadowsTransition { Property = Border.BoxShadowProperty, Duration = CardTintFade });
            if (!_cardTintThemeHooked)
            {
                ThemeEngine.Changed += ReapplyCardTints;
                _cardTintThemeHooked = true;
            }
            foreach (var slider in card.GetLogicalDescendants().OfType<LevelSlider>()) slider.TrackBrush = CardTintTrack;
            PaintCardTint(tint);
            art.BitmapChanged += () => _ = FollowArtAsync(tint, art.Bitmap, art.ImageUrl);
            if (art.Bitmap != null) _ = FollowArtAsync(tint, art.Bitmap, art.ImageUrl);
        }

        private async Task FollowArtAsync(CardTint tint, Bitmap? bitmap, string url)
        {
            int version = ++tint.Version;
            Color? color = null;
            Bitmap? blur = null;
            if (bitmap == null) await Task.Delay(CardTintClearDelay);
            else
            {
                var finding = ArtColorAsync(bitmap);
                blur = url.Length > 0 ? await _owner.GetBackdropAsync(url) : null;
                color = await finding;
            }
            if (version != tint.Version) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (version != tint.Version) return;
                ShowCardBlur(tint, blur);
                if (tint.Color == color) return;
                tint.Color = color;
                PaintCardTint(tint);
            });
        }

        private static void ShowCardBlur(CardTint tint, Bitmap? blur)
        {
            if (blur == null)
            {
                tint.Front.Opacity = tint.Back.Opacity = 0;
                return;
            }
            if (ReferenceEquals(BlurOf(tint.Front), blur) && tint.Front.Opacity > 0) return;
            (tint.Front, tint.Back) = (tint.Back, tint.Front);
            SetBlur(tint.Front, blur);
            tint.Front.Opacity = CardBlurOpacity;
            tint.Back.Opacity = 0;
            if (tint.Front.Parent is Panel panel)
            {
                panel.Children.Remove(tint.Front);
                panel.Children.Add(tint.Front);
            }
        }

        private void ReapplyCardTints() => Dispatcher.UIThread.Post(() =>
        {
            foreach (var tint in _cardTints.Values) PaintCardTint(tint);
        });

        private static void PaintCardTint(CardTint tint)
        {
            var text = Palette.Text.Color;
            CardTintTrack.Color = Color.FromArgb(CardTrackAlpha, text.R, text.G, text.B);
            var glow = tint.Color is { } c ? Color.FromArgb(CardGlowAlpha, c.R, c.G, c.B) : Colors.Transparent;
            tint.Card.BoxShadow = new BoxShadows(new BoxShadow { Blur = CardGlowBlur, Color = glow });
        }

        private bool IsCardBlur(Bitmap bitmap) => _cardTints.Values.Any(t => t.Shows(bitmap));
    }
}
