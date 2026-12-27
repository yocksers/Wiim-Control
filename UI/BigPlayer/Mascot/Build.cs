using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private void BuildMascot()
        {
            _mascot.Children.Add(Place(_mascotShadow, MascotShadowLeft, MascotShadowTop));

            for (int i = 0; i < 3; i++)
                _mascotSpeed.Children.Add(Place(new Rectangle
                {
                    Width = 70 - i * 14, Height = 4, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255))
                }, 4 - (70 - i * 14), 90 + i * 34));

            _mascotRig = new MascotRig(_mascotFacing, _mascotLean, _mascotBounce, _mascotLeftArm, _mascotRightArm, _mascotLeftLeg, _mascotRightLeg,
                _mascotCone, _mascotEyes, _mascotGaze, _mascotBrows);
            var figure = BuildMascotFigure(_mascotRig, _mascotSpeed, null);
            BuildMascotProps(figure);
            BuildMascotIdle(figure);
            _mascot.Children.Add(figure);
            _mascot.Children.Add(_mascotNotes);
            _mascotVisitTimer.Tick += (_, _) => CheckMascotVisit();
            _zipLayer.Children.Add(_zipWire);
            BuildMascotTricks(figure);
            BuildMascotExtras(figure);
            BuildMascotOops();
            BuildMascotSpin();
            BuildMascotSwaps();
            BuildMascotChores();
            BuildMascotSeason(figure);
            _mascotTimer.Host = _npOverlay;
            _mascotTimer.Tick += (_, _) => StepMascot();
            _npCoverCard.Tapped += (_, e) =>
            {
                if (NpStyle != NowPlayingStyle.Mascot || _mascotState is not (MascotState.Gone or MascotState.WalkOff)) return;
                if (e.Source is Visual source && (source.FindAncestorOfType<Button>(includeSelf: true) != null ||
                                                  source.FindAncestorOfType<RangeBase>(includeSelf: true) != null ||
                                                  source.FindAncestorOfType<LevelSlider>(includeSelf: true) != null)) return;
                _mascotEncore = true;
                _mascotAngry = false;
                StartMascotEnter(MascotState.Dance, MascotRushSpeed);
            };
        }

        private static Canvas Limb(RotateTransform turn, double x, double y, double thickness, double length, IBrush brush, bool foot)
        {
            var limb = new Canvas
            {
                Width = thickness, Height = length, RenderTransformOrigin = new RelativePoint(0.5, 0, RelativeUnit.Relative), RenderTransform = turn
            };
            limb.Children.Add(new Rectangle { Width = thickness, Height = length, RadiusX = thickness / 2, RadiusY = thickness / 2, Fill = brush });
            limb.Children.Add(foot
                ? Place(new Ellipse { Width = 28, Height = 13, Fill = new SolidColorBrush(Color.Parse("#5B5BF6")) }, thickness / 2 - 10, length - 7)
                : Place(new Ellipse { Width = 18, Height = 18, Fill = Brushes.White, Stroke = new SolidColorBrush(Color.Parse("#B8BDC4")), StrokeThickness = 1 }, thickness / 2 - 9, length - 10));
            Canvas.SetLeft(limb, x - thickness / 2);
            Canvas.SetTop(limb, y);
            return limb;
        }

        private void ApplyMascotStyle(bool on)
        {
            _mascot.IsVisible = on;
            if (!on)
            {
                _mascotTimer.Stop();
                _mascotState = MascotState.Gone;
                _mascotAngry = false;
                _npCoverFlip.AngleY = 0;
                _mascot.ZIndex = 0;
                ClearMascotNotes();
                _mascotVisitTimer.Stop();
                _npCoverCard.ClearValue(Canvas.LeftProperty);
                _npCoverCard.ClearValue(Canvas.TopProperty);
                _npCoverCard.Opacity = 1;
                _zipLayer.IsVisible = false;
                HideMascotTricks();
                HideMascotStageProps();
                HideMascotSwaps();
                HideMascotChores();
                HideMascotSeason();
                UpdateMascotAmbient(false);
                ResetCoverPlacement();
                ApplyMascotHeadroom(0);
                return;
            }
            _mascotMoodSeen = CurrentMood();
            _mascotVolumeSeen = _npIp is { } ip && _volumes.TryGetValue(TargetOf(ip), out var level) ? (level.Muted ? 0 : level.Volume) : null;
            _mascotLastActive = _mascotLastArtChange = DateTime.UtcNow;
            _npCoverCard.ClearValue(Canvas.TopProperty);
            StartMascotPush();
        }
    }
}
