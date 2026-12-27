using Avalonia;
using Avalonia.Controls;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const int CarryCount = 5;
        private const double CarryGap = 120;
        private const double CarryFirstSpot = MascotCoverLeft + 60;
        private const double CarryEntry = MascotStageWidth + 70;
        private const double CarryRunSpeed = 950;
        private const double CarryStagger = 0.12;
        private const double CarryTurnAt = 1.45;
        private const double CarryLiftAt = 1.6;
        private const double CarryLiftSeconds = 0.45;
        private const double CarryLift = 58;
        private const double CarryGoAt = CarryLiftAt + CarryLiftSeconds + 0.2;
        private const double CarrySpeed = 560;
        private const double CarryStartSeconds = 0.4;
        private const double CarryAway = MascotStageWidth - MascotCoverLeft + 160;
        private const double CarrySeconds = CarryGoAt + CarryAway / CarrySpeed + CarryStartSeconds / 2 + 0.05;
        private const double CarrySurprisedSeconds = 0.5;

        private readonly List<(Canvas Box, MascotRig Rig, double Phase)> _carriers = [];
        private double _carryMascotFrom = double.NaN;

        private Control[] BuildCarriers()
        {
            for (int i = 0; i < CarryCount; i++)
            {
                var rig = new MascotRig();
                var box = new Canvas
                {
                    Width = MascotWidth, Height = MascotHeight, IsVisible = false, IsHitTestVisible = false,
                    RenderTransformOrigin = new RelativePoint(0.5, 0.94, RelativeUnit.Relative),
                    RenderTransform = new Avalonia.Media.ScaleTransform(MiniScale, MiniScale)
                };
                box.Children.Add(BuildMascotFigure(rig, null, null));
                _carriers.Add((box, rig, i * 0.37));
            }
            return [.. _carriers.Select(c => (Control)c.Box)];
        }

        private void StartMascotCarry()
        {
            _carryMascotFrom = _mascotState == MascotState.Gone ? double.NaN : Canvas.GetLeft(_mascot);
            Canvas.SetLeft(_npCoverCard, MascotCoverLeft);
            SetMascotState(MascotState.Carry);
            UpdateMascotTimer();
        }

        private static double CarrySpot(int i) => CarryFirstSpot + i * CarryGap;

        private static double CarryShift(double s)
        {
            double t = s - CarryGoAt;
            if (t <= 0) return 0;
            return t < CarryStartSeconds ? CarrySpeed * t * t / (2 * CarryStartSeconds) : CarrySpeed * (t - CarryStartSeconds / 2);
        }

        private double StepMascotCarry(double s)
        {
            double lift = Ease(Phase(s, CarryLiftAt, CarryLiftSeconds));
            double shift = CarryShift(s);
            bool going = s >= CarryGoAt;
            double bob = going ? -Math.Abs(Math.Sin(s * 14)) * 5 : 0;
            double wobble = s is >= CarryLiftAt and < CarryGoAt ? Math.Sin(s * 30) * 4 * (1 - Phase(s, CarryLiftAt + 0.2, 0.4)) : 0;
            PlaceCover(new Point(CoverMiddle.X + shift, CoverMiddle.Y - CarryLift * lift + bob + wobble), 1);
            _npCoverTurn.Angle = going ? Math.Sin(s * 7) * 1.5 : 0;

            for (int i = 0; i < _carriers.Count; i++)
            {
                var (box, rig, phase) = _carriers[i];
                double spot = CarrySpot(i);
                double start = i * CarryStagger;
                double runSeconds = (CarryEntry - spot) / CarryRunSpeed;
                double arrive = Phase(s, start, runSeconds);
                double x = going ? spot + shift : CarryEntry + (spot - CarryEntry) * (1 - Math.Pow(1 - arrive, 2));
                double t = s + phase;
                double stride = Math.Sin(t * 30);
                double footY = StageCover;
                rig.Brows.IsVisible = false;
                rig.Eyes.ScaleX = rig.Eyes.ScaleY = 1.1;
                if (s < start + runSeconds)
                {
                    rig.Facing.ScaleX = -1;
                    rig.Pose(lean: 14, bounce: -Math.Abs(stride) * 8, arms: (-70 + stride * 55, 70 - stride * 55), legs: Run(t, 30, 50));
                    rig.Gaze.X = 6;
                    rig.Gaze.Y = 0;
                    footY -= Math.Abs(stride) * 6;
                }
                else if (s < CarryLiftAt)
                {
                    rig.Facing.ScaleX = s < CarryTurnAt + i * 0.03 ? -1 : 1;
                    double reach = Ease(Phase(s, CarryTurnAt, 0.15));
                    rig.Pose(lean: 0, bounce: 0, arms: (20 + 150 * reach, -20 - 150 * reach), legs: (0, 0));
                    rig.Gaze.X = 2;
                    rig.Gaze.Y = -6;
                }
                else if (!going)
                {
                    rig.Facing.ScaleX = 1;
                    double strain = Math.Sin(s * 30 + phase * 4);
                    rig.Pose(lean: strain * 2, bounce: 4 * lift, arms: (170 + strain * 4, -170 - strain * 4), legs: (-8 * lift, 8 * lift));
                    rig.Eyes.ScaleY = 1.1 - 0.6 * lift;
                    rig.Gaze.X = 0;
                    rig.Gaze.Y = -4;
                }
                else
                {
                    rig.Facing.ScaleX = 1;
                    rig.Pose(lean: 8, bounce: -Math.Abs(stride) * 5, arms: (168 + stride * 6, -168 + stride * 6), legs: Run(t, 30, 44));
                    rig.Gaze.X = 6;
                    rig.Gaze.Y = -2;
                    footY -= Math.Abs(stride) * 4;
                }
                Canvas.SetLeft(box, x - MascotWidth / 2);
                Canvas.SetTop(box, footY - MascotHeight * 0.94);
                box.IsVisible = x < MascotStageWidth + 120;
            }

            StepCarryMascot(s);
            if (s >= CarrySeconds)
            {
                _npCoverOld.Opacity = 0;
                foreach (var (_, faded) in _npArtShapes) faded.Opacity = 0;
                ResetCoverPlacement();
                _mascotFromRight = false;
                StartMascotPush();
            }
            return 0;
        }

        private void StepCarryMascot(double s)
        {
            const double offstage = MascotWalkTarget - MascotWidth;
            if (double.IsNaN(_carryMascotFrom))
            {
                Canvas.SetLeft(_mascot, offstage);
                return;
            }
            if (s < CarrySurprisedSeconds)
            {
                Canvas.SetLeft(_mascot, _carryMascotFrom);
                double jump = Phase(s, 0, 0.35);
                Pose(lean: -6, bounce: -Math.Sin(jump * Math.PI) * 30, arms: (140, -140), legs: (-12, 12));
                _mascotEyes.ScaleX = _mascotEyes.ScaleY = 1.5;
                (_mascotGaze.X, _mascotGaze.Y) = (7, -1);
                return;
            }
            double x = Math.Max(offstage, _carryMascotFrom - (s - CarrySurprisedSeconds) * MascotRushSpeed);
            Canvas.SetLeft(_mascot, x);
            if (x <= offstage) return;
            _mascotFacing.ScaleX = -1;
            _mascotSpeed.Opacity = 1;
            RunPose(s, -1);
        }
    }
}
