using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double PrankWidth = 240;
        private const double PrankHeight = 64;
        private const double PrankTop = 300;
        private const double PrankLeft = StageCover / 2 - PrankWidth / 2;
        private const double PrankRight = MascotCoverLeft + PrankLeft + PrankWidth;
        private static readonly Vector PrankPole = new(-30, -104);
        private const double PrankHandX = 8.3;
        private const double PrankHandY = 66.8;
        private const double PrankSneakSeconds = 1.3;
        private const double PrankDrawAt = PrankSneakSeconds;
        private const double PrankDrawSeconds = 2.0;
        private const double PrankAdmireAt = PrankDrawAt + PrankDrawSeconds;
        private const double PrankFleeAt = PrankAdmireAt + 0.8;
        private const double PrankMascotInAt = PrankFleeAt + 0.5;
        private const double PrankMascotArrive = PrankMascotInAt + (MascotDanceSpot - MascotEnterStart) / MascotWalkSpeed;
        private const double PrankShockAt = PrankMascotArrive + 0.4;
        private const double PrankStompAt = PrankShockAt + 0.6;
        private const double PrankScrubLeft = MascotCoverLeft + PrankLeft + PrankWidth / 2 - 200;
        private const double PrankScrubAt = PrankStompAt + 0.4 + (PrankScrubLeft - MascotDanceSpot) / 480;
        private const double PrankScrubSeconds = 2.2;
        private const double PrankBackAt = PrankScrubAt + PrankScrubSeconds;
        private const double PrankBackSeconds = (PrankScrubLeft - MascotDanceSpot) / 480;
        private const double PrankProudAt = PrankBackAt + PrankBackSeconds;
        private const double PrankSeconds = PrankProudAt + 1.2;

        private readonly Canvas _prankMark = new() { Width = StageCover, Height = StageCover, IsVisible = false, IsHitTestVisible = false };
        private readonly Path _prankMoustache = new()
        {
            Data = Geometry.Parse("M42,6 C36,1 26,2 20,8 C15,13 9,14 5,10 C2,7 3,2 6,1 C2,1 -1,7 2,13 C7,21 18,22 28,18 C34,16 39,13 42,13 " +
                                  "C45,13 50,16 56,18 C66,22 77,21 82,13 C85,7 82,1 78,1 C81,2 82,7 79,10 C75,14 69,13 64,8 C58,2 48,1 42,6 Z"),
            Fill = new SolidColorBrush(Color.Parse("#111216")), Width = PrankWidth, Height = PrankHeight, Stretch = Stretch.Fill
        };
        private readonly Line _prankPoleLine = new() { Stroke = new SolidColorBrush(Color.Parse("#8B5E34")), StrokeThickness = 5, StrokeLineCap = PenLineCap.Round, IsVisible = false, IsHitTestVisible = false };
        private readonly Line _prankMarker = new() { Stroke = new SolidColorBrush(Color.Parse("#111216")), StrokeThickness = 11, StrokeLineCap = PenLineCap.Round, IsVisible = false, IsHitTestVisible = false };
        private readonly RectangleGeometry[] _prankClips = [new(), new()];
        private int _prankClipTurn;

        private Control[] BuildPrank()
        {
            _prankMark.Children.Add(Place(_prankMoustache, PrankLeft, PrankTop));
            return [_prankPoleLine, _prankMarker];
        }

        private void StartMascotPrank()
        {
            if (!_npCoverContent.Children.Contains(_prankMark)) _npCoverContent.Children.Add(_prankMark);
            ResetRival(facingLeft: true);
            _mascotFromRight = false;
            _mascotRunFrom = MascotEnterStart;
            Canvas.SetLeft(_mascot, MascotWalkTarget - MascotWidth);
            SetMascotState(MascotState.Act);
            UpdateMascotTimer();
        }

        private double StepMascotPrank(double s)
        {
            double drawn = Phase(s, PrankDrawAt, PrankDrawSeconds);
            double wiped = Phase(s, PrankScrubAt + 0.1, PrankScrubSeconds - 0.2);
            if (drawn > 0 && wiped < 1)
            {
                var clip = _prankClips[_prankClipTurn ^= 1];
                clip.Rect = new Rect(PrankWidth * (1 - drawn), -10, PrankWidth * drawn + 10, PrankHeight + 20);
                _prankMoustache.Clip = clip;
                _prankMoustache.Opacity = 1 - wiped;
                _prankMark.IsVisible = true;
            }
            StepPrankRival(s, drawn);
            return StepPrankMascot(s);
        }

        private void StepPrankRival(double s, double drawn)
        {
            double tipX = PrankRight - PrankWidth * drawn;
            double drawLeft = tipX - PrankPole.X - PrankHandX;
            double rivalX;
            if (s < PrankSneakSeconds) rivalX = MascotWhooshEnd + (PrankRight - PrankPole.X - PrankHandX - MascotWhooshEnd) * Ease(s / PrankSneakSeconds);
            else if (s < PrankAdmireAt) rivalX = drawLeft;
            else if (s < PrankFleeAt) rivalX = drawLeft + 60 * Ease(Phase(s, PrankAdmireAt, 0.4));
            else rivalX = drawLeft + 60 + (s - PrankFleeAt) * MascotRushSpeed;
            _rival.IsVisible = rivalX < MascotWhooshEnd + 40;
            if (!_rival.IsVisible) return;
            Canvas.SetLeft(_rival, rivalX);
            Canvas.SetTop(_rival, MascotOffsetTop());
            var hand = new Point(rivalX + PrankHandX, MascotOffsetTop() + PrankHandY);
            if (s < PrankSneakSeconds)
            {
                double step = Math.Sin(s * 10);
                _rivalRig.Facing.ScaleX = -1;
                _rivalRig.Pose(lean: -6, bounce: -Math.Abs(step) * 5, arms: (30, -160), legs: Run(s, 10, 18));
                RivalFace(squint: 0.7, lookX: 6, lookY: -2);
                ShowPrankPole(hand, hand + PrankPole, false);
            }
            else if (s < PrankAdmireAt)
            {
                double scribble = Math.Sin(s * 28);
                var tip = new Point(tipX, MascotCoverTop + PrankTop + PrankHeight / 2 + scribble * 10);
                _rivalRig.Facing.ScaleX = -1;
                _rivalRig.Pose(lean: -4, bounce: -Math.Abs(scribble) * 3, arms: (30, -160), legs: (-6, 6));
                RivalFace(squint: 0.6, lookX: 5, lookY: -5);
                ShowPrankPole(hand, tip, true);
            }
            else if (s < PrankFleeAt)
            {
                double snicker = Math.Abs(Math.Sin((s - PrankAdmireAt) * 18));
                _rivalRig.Facing.ScaleX = -1;
                _rivalRig.Pose(lean: 8 + snicker * 4, bounce: -snicker * 6, arms: (40, -30), legs: (0, 0));
                RivalFace(eyes: 1.1, squint: 0.3, lookX: 5, lookY: -3);
            }
            else
            {
                RivalRun(s, 1);
                RivalFace(eyes: 1.1, squint: 0.4, lookX: 6);
                ShowRivalLaugh(rivalX, Phase(s, PrankFleeAt, 0.25), s - PrankFleeAt, 1);
            }
        }

        private const double MascotCoverTop = 0;

        private void ShowPrankPole(Point hand, Point tip, bool drawing)
        {
            var along = tip - hand;
            double length = Math.Max(1, Math.Sqrt(along.X * along.X + along.Y * along.Y));
            var unit = along / length;
            _prankPoleLine.StartPoint = hand;
            _prankPoleLine.EndPoint = tip - unit * 14;
            _prankMarker.StartPoint = tip - unit * 18;
            _prankMarker.EndPoint = tip;
            _prankPoleLine.IsVisible = _prankMarker.IsVisible = true;
            _prankMarker.Opacity = drawing ? 1 : 0.95;
        }

        private double StepPrankMascot(double s)
        {
            _mascotFacing.ScaleX = 1;
            if (s < PrankMascotInAt)
            {
                Canvas.SetLeft(_mascot, MascotWalkTarget - MascotWidth);
                return 0;
            }
            _mascot.ZIndex = 1;
            if (s < PrankMascotArrive)
            {
                Canvas.SetLeft(_mascot, MascotEnterStart + (s - PrankMascotInAt) * MascotWalkSpeed);
                WalkPose(s, 1);
                return 0;
            }
            if (s < PrankShockAt)
            {
                Canvas.SetLeft(_mascot, MascotDanceSpot);
                Pose(lean: 0, bounce: 0, arms: (20, -20), legs: (0, 0));
                (_mascotGaze.X, _mascotGaze.Y) = (6 * Phase(s, PrankMascotArrive, 0.2), -4);
                return 0;
            }
            if (s < PrankStompAt)
            {
                Canvas.SetLeft(_mascot, MascotDanceSpot);
                double jolt = Phase(s, PrankShockAt, 0.35);
                Pose(lean: -8, bounce: -Math.Sin(jolt * Math.PI) * 34, arms: (150, -150), legs: (-14, 14));
                _mascotEyes.ScaleX = _mascotEyes.ScaleY = 1.5;
                (_mascotGaze.X, _mascotGaze.Y) = (6, -4);
                ShowStampedeShock(jolt, s);
                return 0;
            }
            _mascotBrows.IsVisible = s < PrankBackAt;
            double walkAt = PrankStompAt + 0.4;
            if (s < walkAt)
            {
                Canvas.SetLeft(_mascot, MascotDanceSpot);
                double stomp = Math.Sin((s - PrankStompAt) * 16);
                Pose(lean: 4, bounce: -Math.Abs(stomp) * 8, arms: (-40, -150 + stomp * 20), legs: (0, 0));
                return 0;
            }
            if (s < PrankScrubAt)
            {
                Canvas.SetLeft(_mascot, MascotDanceSpot + (s - walkAt) * 480);
                double stomp = Math.Sin(s * 7);
                Pose(lean: 9, bounce: -Math.Abs(stomp) * 10, arms: (35 - stomp * 10, -35 - stomp * 10), legs: Run(s, 7, 34));
                return 0;
            }
            if (s < PrankBackAt)
            {
                double since = s - PrankScrubAt;
                Canvas.SetLeft(_mascot, PrankScrubLeft + Math.Sin(since * 3) * 40);
                double scrub = -150 + Math.Sin(since * 24) * 22;
                Pose(lean: 0, bounce: 0, arms: (120, scrub), legs: (-10, 10));
                Center(_propCloth, Hand(true, scrub, 48));
                _mascotEyes.ScaleY = 0.7;
                return -Math.Abs(Math.Sin(since * 6)) * 110;
            }
            if (s < PrankProudAt)
            {
                double back = Phase(s, PrankBackAt, PrankBackSeconds);
                Canvas.SetLeft(_mascot, PrankScrubLeft + (MascotDanceSpot - PrankScrubLeft) * back);
                _mascotFacing.ScaleX = -1;
                WalkPose(s, -1);
                return 0;
            }
            Canvas.SetLeft(_mascot, MascotDanceSpot);
            double proud = s - PrankProudAt;
            Pose(lean: -4, bounce: -Math.Abs(Math.Sin(proud * 6)) * 4, arms: (35, -35), legs: (0, 0));
            _mascotEyes.ScaleY = 0.75;
            for (int i = 0; i < _glyphSparkles.Count; i++)
            {
                var sparkle = _glyphSparkles[i];
                sparkle.IsVisible = true;
                sparkle.Opacity = Math.Max(0, Math.Sin(proud * 5 + i * 2.1));
                Canvas.SetLeft(sparkle, 230 + i * 60);
                Canvas.SetTop(sparkle, -60 - i * 70 + (i % 2) * 40);
            }
            return 0;
        }
    }
}
