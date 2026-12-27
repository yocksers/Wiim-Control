using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double ChaseMiniStart = -120;
        private const double ChaseMiniSpeed = 600;
        private const double ChaseTauntSpot = MascotStageWidth * 0.66;
        private const double ChaseTauntSeconds = 0.7;
        private const double ChaseDashSpeed = 1150;
        private const double ChaseTauntAt = (ChaseTauntSpot - ChaseMiniStart) / ChaseMiniSpeed;
        private const double ChaseDashAt = ChaseTauntAt + ChaseTauntSeconds;
        private const double ChaseMascotDelay = 0.9;
        private const double ChaseMascotStart = MascotEnterStart + MascotWidth / 2;
        private const double ChaseMascotSpeed = 540;
        private const double ChaseDiveSeconds = 0.4;
        private const double ChaseDive = 200;
        private const double ChaseFlatSeconds = 0.8;
        private const double ChaseUpSeconds = 0.5;
        private const double ChaseDiveFrom = ChaseMascotStart + ChaseMascotSpeed * (ChaseDashAt - ChaseMascotDelay);
        private const double ChaseLand = ChaseDiveFrom + ChaseDive;
        private const double ChaseUpAt = ChaseDashAt + ChaseDiveSeconds + ChaseFlatSeconds;
        private const double ChaseLeaveAt = ChaseUpAt + ChaseUpSeconds;
        private const double ChaseLeaveSpeed = 620;
        private const double ChaseSeconds = ChaseLeaveAt + (MascotStageWidth + MascotWidth - ChaseLand) / ChaseLeaveSpeed;
        private const int ChaseReturnChance = 3;
        private const double ChaseReturnPause = 1.0;
        private const double ChaseReturnAt = ChaseSeconds + ChaseReturnPause;
        private const double ChaseReturnSpeed = 720;
        private const double ChaseReturnFrom = MascotStageWidth + MascotWidth;
        private const double ChaseMobGap = 150;
        private const double ChaseMobDepth = 250;
        private const double ChaseMiniBackFrom = ChaseReturnFrom + ChaseMobGap + ChaseMobDepth + 260;
        private const double ChaseMiniBackSpeed = 560;
        private const double ChaseMiniStop = MascotStageWidth * 0.45;
        private const double ChaseMiniBrake = 0.3;
        private const double ChaseMiniStopAt = ChaseReturnAt + (ChaseMiniBackFrom - ChaseMiniStop) / ChaseMiniBackSpeed + ChaseMiniBrake / 2;
        private const double ChaseMiniLaughAt = ChaseMiniStopAt + 0.15;
        private const double ChaseMiniLaughSeconds = 2.0;
        private const double ChaseMiniGoAt = ChaseMiniLaughAt + ChaseMiniLaughSeconds;
        private const double ChaseReturnSeconds = ChaseMiniGoAt + (ChaseMiniStop + 160) / ChaseMiniBackSpeed;

        private bool _chaseReturn;

        private readonly TextBlock _glyphMiniLaugh = new()
        {
            Text = "Ha ha!", FontSize = 24, FontWeight = FontWeight.Bold, Foreground = Brushes.White, IsVisible = false, IsHitTestVisible = false,
            RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative), RenderTransform = new ScaleTransform()
        };

        private void StartMascotChase()
        {
            _chaseReturn = Random.Shared.Next(ChaseReturnChance) == 0;
            _mascotRunFrom = MascotWalkTarget - MascotWidth;
            Canvas.SetLeft(_mascot, MascotWalkTarget - MascotWidth);
            SetMascotState(MascotState.Act);
            UpdateMascotTimer();
        }

        private double ChaseLength() => _chaseReturn ? ChaseReturnSeconds : ChaseSeconds;

        private void EndMascotChase()
        {
            _stampede.IsVisible = false;
            _straggler.IsVisible = true;
            _mini.IsVisible = false;
            _glyphMiniLaugh.IsVisible = false;
        }

        private static double ChaseMiniBackAlong(double s)
        {
            if (s >= ChaseMiniGoAt) return ChaseMiniStop - (s - ChaseMiniGoAt) * ChaseMiniBackSpeed;
            if (s >= ChaseMiniStopAt) return ChaseMiniStop;
            double left = ChaseMiniStopAt - s;
            if (left < ChaseMiniBrake) return ChaseMiniStop + ChaseMiniBackSpeed * left * left / (2 * ChaseMiniBrake);
            return ChaseMiniBackFrom - (s - ChaseReturnAt) * ChaseMiniBackSpeed;
        }

        private void StepChaseMiniBack(double s)
        {
            double along = ChaseMiniBackAlong(s);
            double dir = _mascotFromRight ? -1 : 1;
            double x = ChaseX(along);
            double footY = MiniFloor;
            var rig = _miniRig;
            _miniTurn.Angle = 0;
            rig.Brows.IsVisible = false;
            rig.Facing.ScaleX = -dir;
            bool laughing = s >= ChaseMiniLaughAt && s < ChaseMiniGoAt;
            if (laughing)
            {
                double since = s - ChaseMiniLaughAt;
                double giggle = Math.Abs(Math.Sin(since * 16));
                double doubled = Phase(s, ChaseMiniLaughAt + 0.7, 0.3) * (1 - Phase(s, ChaseMiniGoAt - 0.4, 0.3));
                rig.Pose(lean: -10 - 18 * doubled - giggle * 4, bounce: -giggle * 7, arms: (-95 + giggle * 10, 35 - giggle * 15), legs: (-6, 6));
                rig.Eyes.ScaleX = 1.1;
                rig.Eyes.ScaleY = 0.25;
                rig.Gaze.X = 0;
                rig.Gaze.Y = 0;
                footY -= giggle * 6;
                double pop = Phase(s, ChaseMiniLaughAt, 0.25);
                var scale = (ScaleTransform)_glyphMiniLaugh.RenderTransform!;
                scale.ScaleX = scale.ScaleY = pop < 1 ? BackOut(pop) : 1 + giggle * 0.08;
                _glyphMiniLaugh.Opacity = 1 - Phase(s, ChaseMiniGoAt - 0.25, 0.25);
                Canvas.SetLeft(_glyphMiniLaugh, x - 38);
                Canvas.SetTop(_glyphMiniLaugh, MiniFloor - 140);
            }
            else
            {
                double brake = s >= ChaseMiniStopAt - ChaseMiniBrake && s < ChaseMiniGoAt ? Phase(s, ChaseMiniStopAt - ChaseMiniBrake, ChaseMiniBrake) : 0;
                double stride = Math.Sin(s * 28) * (1 - brake);
                rig.Pose(lean: 14 * (1 - brake), bounce: -Math.Abs(stride) * 8, arms: (-70 + stride * 55, 70 - stride * 55),
                    legs: brake >= 1 ? (0, 0) : Run(s, 28, 50 * (1 - brake)));
                rig.Eyes.ScaleX = rig.Eyes.ScaleY = 1.1;
                rig.Gaze.X = 6;
                rig.Gaze.Y = 0;
                footY -= Math.Abs(stride) * 6;
            }
            _glyphMiniLaugh.IsVisible = laughing;
            Canvas.SetLeft(_mini, x - MascotWidth / 2);
            Canvas.SetTop(_mini, footY - MascotHeight * 0.94);
            _mini.IsVisible = true;
        }

        private double ChaseX(double along) => _mascotFromRight ? MascotStageWidth - along : along;

        private static double ChaseMiniAlong(double s) =>
            s < ChaseTauntAt ? ChaseMiniStart + s * ChaseMiniSpeed
            : s < ChaseDashAt ? ChaseTauntSpot
            : ChaseTauntSpot + (s - ChaseDashAt) * ChaseDashSpeed;

        private void StepChaseMini(double s)
        {
            double along = ChaseMiniAlong(s);
            if (along > MascotStageWidth + 160) return;
            double dir = _mascotFromRight ? -1 : 1;
            double x = ChaseX(along);
            double footY = MiniFloor;
            var rig = _miniRig;
            _miniTurn.Angle = 0;
            rig.Brows.IsVisible = false;
            bool taunting = s >= ChaseTauntAt && s < ChaseDashAt;
            if (taunting)
            {
                double since = s - ChaseTauntAt;
                double hop = Math.Abs(Math.Sin(since * 13));
                rig.Facing.ScaleX = -dir;
                rig.Pose(lean: 0, bounce: -hop * 14, arms: (150 + Math.Sin(since * 26) * 25, -150 - Math.Sin(since * 26) * 25), legs: (-hop * 10, hop * 10));
                rig.Eyes.ScaleX = 1.1;
                rig.Eyes.ScaleY = 0.35;
                rig.Gaze.X = 0;
                rig.Gaze.Y = 0;
                double pop = Phase(s, ChaseTauntAt, 0.25);
                var scale = (ScaleTransform)_glyphMiniLaugh.RenderTransform!;
                scale.ScaleX = scale.ScaleY = pop < 1 ? BackOut(pop) : 1 + hop * 0.06;
                _glyphMiniLaugh.Opacity = 1 - Phase(s, ChaseDashAt - 0.15, 0.15);
                _glyphMiniLaugh.IsVisible = true;
                Canvas.SetLeft(_glyphMiniLaugh, x - 38);
                Canvas.SetTop(_glyphMiniLaugh, MiniFloor - 140);
            }
            else
            {
                double speed = s >= ChaseDashAt ? 40 : 30;
                double stride = Math.Sin(s * speed);
                rig.Facing.ScaleX = dir;
                rig.Pose(lean: s >= ChaseDashAt ? 20 : 14, bounce: -Math.Abs(stride) * 8, arms: (-70 + stride * 55, 70 - stride * 55), legs: Run(s, speed, 50));
                rig.Eyes.ScaleX = rig.Eyes.ScaleY = 1.1;
                rig.Gaze.X = s < ChaseTauntAt && s > 0.6 && s < 1.0 ? -6 : 6;
                rig.Gaze.Y = 0;
                footY -= Math.Abs(stride) * 6;
            }
            Canvas.SetLeft(_mini, x - MascotWidth / 2);
            Canvas.SetTop(_mini, footY - MascotHeight * 0.94);
            _mini.IsVisible = true;
        }

        private void StepChaseMob(double s, double mascotAlong)
        {
            BuildStampedeCrowd();
            double dir = _mascotFromRight ? -1 : 1;
            _straggler.IsVisible = false;
            _glyphLaugh.IsVisible = false;
            _stampede.IsVisible = true;
            for (int i = 0; i < _stampeders.Count; i++)
            {
                var (box, rig, _, _, phase) = _stampeders[i];
                int seed = i * 37 + 11;
                double back = ChaseMobGap + (double)(i * 7 % _stampeders.Count) / _stampeders.Count * ChaseMobDepth + (seed * 13 % 23 - 11) * 1.2;
                double lift = seed * 7 % 5 * 6;
                double t = s + phase;
                double speed = 30 + seed % 4 * 2;
                double stride = Math.Sin(t * speed);
                double hop = i % 5 == 0 ? Math.Abs(Math.Sin(t * 9)) * 18 : 0;
                Canvas.SetLeft(box, ChaseX(mascotAlong + back) - MascotWidth / 2);
                Canvas.SetTop(box, MiniFloor - lift - hop - Math.Abs(stride) * 6 - MascotHeight * 0.94);
                box.ZIndex = (int)(10 - lift);
                rig.Facing.ScaleX = -dir;
                bool fists = i % 3 == 0;
                rig.Pose(lean: 16, bounce: -Math.Abs(stride) * 8,
                    arms: fists ? (150 + stride * 25, -150 + stride * 25) : (-70 + stride * 55, 70 - stride * 55), legs: Run(t, speed, 50));
                rig.Eyes.ScaleX = 1.1;
                rig.Eyes.ScaleY = 0.8;
                rig.Gaze.X = 6;
                rig.Gaze.Y = 0;
                rig.Brows.IsVisible = true;
            }
        }

        private double StepMascotChaseReturn(double s)
        {
            double dir = _mascotFromRight ? -1 : 1;
            double along = ChaseReturnFrom - (s - ChaseReturnAt) * ChaseReturnSpeed;
            StepChaseMob(s, along);
            StepChaseMiniBack(s);
            _mascot.ZIndex = 1;
            _mascotFacing.ScaleX = -dir;
            double stride = Math.Sin(s * 26);
            double flail = Math.Sin(s * 19);
            Pose(lean: -20 * dir, bounce: -Math.Abs(stride) * 10, arms: (150 + flail * 25, -150 + flail * 25), legs: Run(s, 26, 50));
            _mascotEyes.ScaleX = _mascotEyes.ScaleY = 1.5;
            _mascotBrows.IsVisible = false;
            _mascotSpeed.Opacity = 1;
            bool glance = Math.Sin(s * 4) > 0.2;
            (_mascotGaze.X, _mascotGaze.Y) = (glance ? -6 : 6, -1);
            Canvas.SetLeft(_mascot, ChaseX(along) - MascotWidth / 2);
            return 0;
        }

        private double StepMascotChase(double s)
        {
            if (s >= ChaseSeconds)
            {
                if (!_chaseReturn || s < ChaseReturnAt)
                {
                    _mascotFacing.ScaleX = _mascotFromRight ? 1 : -1;
                    Canvas.SetLeft(_mascot, ChaseX(ChaseReturnFrom) - MascotWidth / 2);
                    return 0;
                }
                return StepMascotChaseReturn(s);
            }
            StepChaseMini(s);
            double dir = _mascotFromRight ? -1 : 1;
            double offset = 0;
            double along;
            _mascotFacing.ScaleX = dir;
            _mascot.ZIndex = 1;
            if (s < ChaseMascotDelay)
            {
                Canvas.SetLeft(_mascot, MascotWalkTarget - MascotWidth);
                return 0;
            }
            if (s < ChaseDashAt)
            {
                along = ChaseMascotStart + ChaseMascotSpeed * (s - ChaseMascotDelay);
                double stride = Math.Sin(s * 24);
                Pose(lean: 18 * dir, bounce: -Math.Abs(stride) * 8, arms: (-100 + stride * 14, -80 - stride * 14), legs: Run(s, 24, 45));
                _mascotSpeed.Opacity = 1;
                _mascotBrows.IsVisible = true;
                (_mascotGaze.X, _mascotGaze.Y) = (6, 0);
            }
            else if (s < ChaseDashAt + ChaseDiveSeconds)
            {
                double p = Phase(s, ChaseDashAt, ChaseDiveSeconds);
                along = ChaseDiveFrom + ChaseDive * Ease(p);
                offset = -Math.Sin(p * Math.PI) * 60;
                Pose(lean: 80 * p * dir, bounce: 0, arms: (-95, -85), legs: (30 * p, 40 * p));
                _mascotEyes.ScaleX = _mascotEyes.ScaleY = 1.3;
                _mascotBrows.IsVisible = true;
                (_mascotGaze.X, _mascotGaze.Y) = (6, 0);
            }
            else if (s < ChaseUpAt)
            {
                along = ChaseLand;
                double twitch = Math.Sin(s * 22) * Phase(s, ChaseDashAt + ChaseDiveSeconds + 0.3, 0.2);
                Pose(lean: 84 * dir, bounce: 0, arms: (-95, -85), legs: (30 + twitch * 12, 40 - twitch * 12));
                _mascotEyes.ScaleY = 0.15;
            }
            else if (s < ChaseLeaveAt)
            {
                double up = Ease(Phase(s, ChaseUpAt, ChaseUpSeconds));
                along = ChaseLand;
                Pose(lean: 84 * (1 - up) * dir + Math.Sin(s * 18) * 4 * up, bounce: 0, arms: (30 + 40 * (1 - up), -30 - 40 * (1 - up)), legs: (0, 0));
                _mascotEyes.ScaleY = 0.4 + 0.6 * up;
                (_mascotGaze.X, _mascotGaze.Y) = (Math.Sin(s * 14) * 4, -2);
            }
            else
            {
                along = ChaseLand + (s - ChaseLeaveAt) * ChaseLeaveSpeed;
                RunPose(s, dir, 20);
                _mascotSpeed.Opacity = 1;
                _mascotBrows.IsVisible = true;
            }
            Canvas.SetLeft(_mascot, ChaseX(along) - MascotWidth / 2);
            return offset;
        }
    }
}
