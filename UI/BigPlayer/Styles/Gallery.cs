using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double DesignWidth = 1600;
        private const double DesignHeight = 900;
        private const double GalleryMargin = 44;

        private readonly Grid _npGallery = new() { IsVisible = false, ClipToBounds = true };
        private readonly Panel _npGalleryArt = new();
        private readonly Border _npGalleryCard = new()
        {
            Width = 640, Padding = new Thickness(26, 20), CornerRadius = new CornerRadius(22),
            Background = new SolidColorBrush(Color.FromArgb(165, 14, 14, 18)), BorderBrush = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
            BorderThickness = new Thickness(1), BoxShadow = BoxShadows.Parse("0 18 50 0 #80000000")
        };
        private readonly LayoutTransformControl _npGalleryCorner = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
        private readonly ScaleTransform _npGalleryCardScale = new();
        private bool _npGalleryDrifting;

        private static bool IsGallery(NowPlayingStyle style) => style == NowPlayingStyle.Gallery;

        private void BuildGallery()
        {
            var art = new Rectangle { Fill = Palette.Input };
            var old = new Rectangle { Opacity = 0, IsHitTestVisible = false };
            _npArtShapes.Add((art, old));
            _npGalleryArt.Children.Add(art);
            _npGalleryArt.Children.Add(old);
            _npGallery.Children.Add(new Rectangle { Fill = Brushes.Black, IsHitTestVisible = false });
            _npGallery.Children.Add(_npGalleryArt);
            _npGallery.Children.Add(new Rectangle
            {
                IsHitTestVisible = false,
                Fill = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0.5, 0.4, RelativeUnit.Relative), EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0), new GradientStop(Color.FromArgb(190, 0, 0, 0), 1) }
                }
            });
            _npGalleryCorner.LayoutTransform = _npGalleryCardScale;
            _npGalleryCorner.Child = _npGalleryCard;
            _npGallery.Children.Add(_npGalleryCorner);
            _npGallery.SizeChanged += (_, _) => FitGalleryCard();
            _npPlayerBar.PropertyChanged += (_, e) =>
            {
                if (e.Property == BoundsProperty || e.Property == IsVisibleProperty) FitGalleryCard();
            };
            _npGalleryArt.SizeChanged += (_, _) =>
            {
                if (ElementComposition.GetElementVisual(_npGalleryArt) is { } visual)
                    visual.CenterPoint = new Vector3D(_npGalleryArt.Bounds.Width / 2, _npGalleryArt.Bounds.Height / 2, 0);
            };
        }

        private static double DesignScale(Rect bounds) =>
            bounds.Width <= 0 || bounds.Height <= 0 ? 1 : Math.Clamp(Math.Min(bounds.Width / DesignWidth, bounds.Height / DesignHeight), 0.45, 3);

        private void FitGalleryCard()
        {
            _npGalleryCardScale.ScaleX = _npGalleryCardScale.ScaleY = DesignScale(_npGallery.Bounds);
            _npGalleryCorner.Margin = new Thickness(GalleryMargin, GalleryMargin, GalleryMargin, GalleryMargin + NpPlayerBarHeight);
        }

        private void UpdateGalleryDrift(bool drift)
        {
            if (drift == _npGalleryDrifting || ElementComposition.GetElementVisual(_npGalleryArt) is not { } visual) return;
            _npGalleryDrifting = drift;
            visual.StopAnimation("Scale");
            visual.StopAnimation("Offset");
            visual.Scale = new Vector3D(1, 1, 1);
            if (!drift) return;
            visual.CenterPoint = new Vector3D(_npGalleryArt.Bounds.Width / 2, _npGalleryArt.Bounds.Height / 2, 0);
            var scale = visual.Compositor.CreateVector3DKeyFrameAnimation();
            scale.InsertKeyFrame(0, new Vector3D(1.04, 1.04, 1), new SineEaseInOut());
            scale.InsertKeyFrame(0.5f, new Vector3D(1.14, 1.14, 1), new SineEaseInOut());
            scale.InsertKeyFrame(1, new Vector3D(1.04, 1.04, 1), new SineEaseInOut());
            scale.Duration = TimeSpan.FromSeconds(40);
            scale.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("Scale", scale);
        }
    }
}
