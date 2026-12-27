using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private static readonly int[] StampedeRows = [8, 7, 5, 3, 1];
        private const double StampedeScale = 0.36;
        private const double StampedeSpacing = 56;
        private const double StampedeRise = 46;
        private const double StampedeSpeed = 520;
        private const double StampedeHalfWidth = (8 - 1) / 2.0 * StampedeSpacing + 36;
        private const double StampedeStartX = MascotStageWidth + StampedeHalfWidth + 40;
        private const double StampedeEndX = -StampedeHalfWidth - 80;
        private const double StampedeMascotCenter = MascotDanceSpot + MascotWidth / 2;
        private const double StampedeArriveAt = (MascotDanceSpot - MascotEnterStart) / MascotWalkSpeed;
        private const double StampedeCrowdAt = StampedeArriveAt + 0.3;
        private const double StampedeShockAt = StampedeCrowdAt + 0.35;
        private const double StampedeHitAt = StampedeCrowdAt + (StampedeStartX - (StampedeMascotCenter + 60 + StampedeHalfWidth)) / StampedeSpeed;
        private const double StampedeScoopSeconds = 0.45;
        private const double StraggleSpeed = 430;
        private const double StraggleStartX = StampedeStartX + StampedeHalfWidth + 60;
        private const double StraggleStopX = 70;
        private const double StraggleBrakeSeconds = 0.3;
        private const double StraggleStopAt = StampedeCrowdAt + (StraggleStartX - StraggleStopX) / StraggleSpeed;
        private const double StraggleLaughAt = StraggleStopAt + 0.2;
        private const double StraggleLaughSeconds = 2.0;
        private const double StraggleLeaveAt = StraggleLaughAt + StraggleLaughSeconds;
        private const double StraggleExitX = -80;
        private const double StampedeSeconds = StraggleLeaveAt + (StraggleStopX - StraggleExitX) / StampedeSpeed;
        private const double StampedeRideLift = 240;
        private const double StampedeShockLeft = 128;
        private const double StampedeShockTop = -130;

        private readonly Canvas _stampede = new() { IsVisible = false, IsHitTestVisible = false };
        private readonly List<(Canvas Box, MascotRig Rig, double X, double Y, double Phase)> _stampeders = [];
        private readonly MascotRig _straggleRig = new();
        private readonly Canvas _straggler = new()
        {
            Width = MascotWidth, Height = MascotHeight, IsHitTestVisible = false,
            RenderTransformOrigin = new RelativePoint(0.5, 0.94, RelativeUnit.Relative),
            RenderTransform = new ScaleTransform(StampedeScale, StampedeScale)
        };
        private readonly TextBlock _glyphLaugh = new()
        {
            Text = "Ha ha!", FontSize = 26, FontWeight = FontWeight.Bold, Foreground = Brushes.White, IsVisible = false, IsHitTestVisible = false,
            RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative)
        };
        private readonly TextBlock _glyphShock = new()
        {
            Text = "!", FontSize = 64, FontWeight = FontWeight.Black, Foreground = new SolidColorBrush(Color.Parse("#FFD166")), IsVisible = false,
            IsHitTestVisible = false, RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative)
        };

        private void BuildStampedeCrowd()
        {
            if (_stampeders.Count > 0) return;
            for (int row = StampedeRows.Length - 1; row >= 0; row--)
            {
                int count = StampedeRows[row];
                for (int i = 0; i < count; i++)
                {
                    int seed = row * 31 + i * 17;
                    double jitterX = (seed * 37 % 19 - 9) * 1.2;
                    double jitterY = (seed * 53 % 11 - 5) * 1.0;
                    var rig = new MascotRig();
                    var box = new Canvas
                    {
                        Width = MascotWidth, Height = MascotHeight, IsHitTestVisible = false,
                        RenderTransformOrigin = new RelativePoint(0.5, 0.94, RelativeUnit.Relative),
                        RenderTransform = new ScaleTransform(StampedeScale, StampedeScale)
                    };
                    box.Children.Add(BuildMascotFigure(rig, null, null));
                    _stampede.Children.Add(box);
                    _stampeders.Add((box, rig, (i - (count - 1) / 2.0) * StampedeSpacing + jitterX, row * StampedeRise + jitterY, seed % 7 * 0.11));
                }
            }
            _straggler.Children.Add(BuildMascotFigure(_straggleRig, null, null));
            _stampede.Children.Add(_straggler);
            _stampede.Children.Add(_glyphLaugh);
        }

        private static double StraggleX(double s)
        {
            if (s >= StraggleLeaveAt) return StraggleStopX - (s - StraggleLeaveAt) * StampedeSpeed;
            if (s >= StraggleStopAt) return StraggleStopX;
            double left = StraggleStopAt - s;
            if (left < StraggleBrakeSeconds) return StraggleStopX + StraggleSpeed * left * left / (2 * StraggleBrakeSeconds);
            return StraggleStartX - Math.Max(0, s - StampedeCrowdAt) * StraggleSpeed;
        }

        private void StepStraggler(double s)
        {
            double x = StraggleX(s);
            var rig = _straggleRig;
            rig.Facing.ScaleX = -1;
            rig.Brows.IsVisible = false;
            Canvas.SetLeft(_straggler, x - MascotWidth / 2);
            double footY = StageCover;
            bool laughing = s >= StraggleLaughAt && s < StraggleLeaveAt;
            if (laughing)
            {
                double since = s - StraggleLaughAt;
                double giggle = Math.Abs(Math.Sin(since * 16));
                double doubled = Phase(s, StraggleLaughAt + 0.8, 0.3) * (1 - Phase(s, StraggleLeaveAt - 0.4, 0.3));
                rig.Pose(lean: -10 - 18 * doubled - giggle * 4, bounce: -giggle * 7, arms: (-95 + giggle * 10, 35 - giggle * 15), legs: (-6, 6));
                rig.Eyes.ScaleX = 1.1;
                rig.Eyes.ScaleY = 0.25;
                rig.Gaze.X = 0;
                rig.Gaze.Y = 0;
                footY -= giggle * 6;
            }
            else
            {
                double brake = s >= StraggleStopAt - StraggleBrakeSeconds && s < StraggleLeaveAt ? Phase(s, StraggleStopAt - StraggleBrakeSeconds, StraggleBrakeSeconds) : 0;
                double stride = Math.Sin(s * 26) * (1 - brake);
                rig.Pose(lean: 14 * (1 - brake), bounce: -Math.Abs(stride) * 8, arms: (-70 + stride * 55, 70 - stride * 55),
                    legs: brake >= 1 ? (0, 0) : Run(s, 26, 50 * (1 - brake)));
                rig.Eyes.ScaleX = rig.Eyes.ScaleY = 1.1;
                rig.Gaze.X = 6;
                rig.Gaze.Y = 0;
                footY -= Math.Abs(stride) * 6;
            }
            Canvas.SetTop(_straggler, footY - MascotHeight * 0.94);
            _glyphLaugh.IsVisible = laughing;
            if (!laughing) return;
            double pop = Phase(s, StraggleLaughAt, 0.25);
            if (_glyphLaugh.RenderTransform is not ScaleTransform scale) _glyphLaugh.RenderTransform = scale = new ScaleTransform();
            scale.ScaleX = scale.ScaleY = pop < 1 ? BackOut(pop) : 1 + Math.Abs(Math.Sin((s - StraggleLaughAt) * 16)) * 0.08;
            _glyphLaugh.Opacity = 1 - Phase(s, StraggleLeaveAt - 0.25, 0.25);
            Canvas.SetLeft(_glyphLaugh, x - 40);
            Canvas.SetTop(_glyphLaugh, StageCover - 150);
        }

        private void StartMascotStampede()
        {
            BuildStampedeCrowd();
            _straggler.IsVisible = true;
            _mascotFromRight = false;
            _mascotRunFrom = MascotEnterStart;
            Canvas.SetLeft(_mascot, MascotEnterStart);
            SetMascotState(MascotState.Act);
            UpdateMascotTimer();
        }

        private static double StampedeCrowdX(double s) => StampedeStartX - Math.Max(0, s - StampedeCrowdAt) * StampedeSpeed;

        private void StepStampedeCrowd(double s)
        {
            double centre = StampedeCrowdX(s);
            _stampede.IsVisible = s >= StampedeCrowdAt && s < StampedeSeconds;
            if (!_stampede.IsVisible) return;
            StepStraggler(s);
            foreach (var (box, rig, x, y, phase) in _stampeders)
            {
                double t = s + phase;
                double stride = Math.Sin(t * 30);
                Canvas.SetLeft(box, centre + x - MascotWidth / 2);
                Canvas.SetTop(box, StageCover - y - Math.Abs(stride) * 6 - MascotHeight * 0.94);
                rig.Facing.ScaleX = -1;
                rig.Pose(lean: 14, bounce: -Math.Abs(stride) * 8, arms: (-70 + stride * 55, 70 - stride * 55), legs: Run(t, 30, 50));
                rig.Eyes.ScaleX = rig.Eyes.ScaleY = 1.1;
                rig.Gaze.X = 6;
                rig.Gaze.Y = 0;
                rig.Brows.IsVisible = false;
            }
        }

        private double StepMascotStampede(double s)
        {
            StepStampedeCrowd(s);
            double centre = StampedeMascotCenter;
            double offset = 0;
            _mascotFacing.ScaleX = 1;
            bool shocked = s >= StampedeShockAt && s < StampedeHitAt + StampedeScoopSeconds;
            if (s < StampedeArriveAt)
            {
                centre = MascotEnterStart + MascotWidth / 2 + s * MascotWalkSpeed;
                WalkPose(s, 1);
            }
            else if (s < StampedeShockAt)
            {
                double look = Phase(s, StampedeCrowdAt, StampedeShockAt - StampedeCrowdAt);
                Pose(lean: 0, bounce: 0, arms: (20, -20), legs: (0, 0));
                _mascotEyes.ScaleX = _mascotEyes.ScaleY = 1 + 0.2 * look;
                (_mascotGaze.X, _mascotGaze.Y) = (6 * look, 0);
            }
            else if (s < StampedeHitAt)
            {
                double jump = Phase(s, StampedeShockAt, 0.4);
                double tremble = Math.Sin(s * 70) * 3 * Phase(s, StampedeShockAt + 0.4, 0.2);
                Pose(lean: -8 + tremble, bounce: -Math.Sin(jump * Math.PI) * 34, arms: (150, -150), legs: (-10 + tremble * 2, 10 - tremble * 2));
                _mascotEyes.ScaleX = _mascotEyes.ScaleY = 1.6;
                (_mascotGaze.X, _mascotGaze.Y) = (6 + Math.Sin(s * 40) * 1.2, -1);
            }
            else
            {
                double crowd = StampedeCrowdX(s);
                double scoop = Ease(Phase(s, StampedeHitAt, StampedeScoopSeconds));
                double startRel = StampedeMascotCenter - StampedeCrowdX(StampedeHitAt);
                centre = crowd + startRel * (1 - scoop);
                double ride = s - StampedeHitAt;
                offset = -StampedeRideLift * scoop - Math.Sin(scoop * Math.PI) * 50 - Math.Abs(Math.Sin(ride * 15)) * 8 * scoop;
                double flail = Math.Sin(ride * 22);
                Pose(lean: Math.Sin(ride * 9) * 22, bounce: 0, arms: (130 + flail * 40, -130 + flail * 40), legs: (-30 + flail * 30, 30 + flail * 30));
                _mascotEyes.ScaleX = _mascotEyes.ScaleY = 1.6;
                (_mascotGaze.X, _mascotGaze.Y) = (Math.Sin(ride * 13) * 5, -3);
            }
            ShowStampedeShock(shocked ? Phase(s, StampedeShockAt, 0.25) : -1, s);
            Canvas.SetLeft(_mascot, centre - MascotWidth / 2);
            return offset;
        }

        private void ShowStampedeShock(double pop, double s)
        {
            _glyphShock.IsVisible = pop >= 0;
            if (pop < 0) return;
            if (_glyphShock.RenderTransform is not ScaleTransform scale) _glyphShock.RenderTransform = scale = new ScaleTransform();
            scale.ScaleX = scale.ScaleY = pop < 1 ? BackOut(pop) : 1 + Math.Sin(s * 20) * 0.06;
            Canvas.SetLeft(_glyphShock, StampedeShockLeft);
            Canvas.SetTop(_glyphShock, StampedeShockTop);
        }

        private void EndMascotStampede()
        {
            _stampede.IsVisible = false;
            _glyphShock.IsVisible = false;
            SetMascotState(MascotState.Gone);
            UpdateMascotTimer();
        }
    }
}
