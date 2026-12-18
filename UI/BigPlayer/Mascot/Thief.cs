using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double ThiefSneakSeconds = 1.6;
        private const double ThiefMascotFrom = MascotWalkTarget - MascotWidth;
        private const double ThiefNoticeAt = 3.2;
        private const double ThiefMascotInAt = ThiefNoticeAt - (MascotDanceSpot - ThiefMascotFrom) / MascotWalkSpeed;
        private const double ThiefAlarmAt = ThiefNoticeAt + 0.3;
        private const double ThiefRunAt = ThiefAlarmAt + 0.7;
        private const double ThiefTug = 60;
        private const double ThiefRunSpeed = 380;
        private const double ThiefFleeSpeed = 1100;
        private const double ThiefChaseSpeed = 700;
        private const double ThiefChaseDelay = 0.1;
        private const double ThiefCatch = (ThiefTug + ThiefChaseSpeed * ThiefChaseDelay) / (ThiefChaseSpeed - ThiefRunSpeed);
        private const double ThiefCaughtAt = ThiefRunAt + ThiefCatch;
        private const double ThiefCaughtShift = ThiefTug + ThiefRunSpeed * ThiefCatch;
        private const double ThiefShakeSeconds = 1.0;
        private const double ThiefDragSeconds = 1.3;
        private const double ThiefDragAt = ThiefCaughtAt + ThiefShakeSeconds;
        private const double ThiefProudAt = ThiefDragAt + ThiefDragSeconds;
        private const double ThiefSeconds = ThiefProudAt + 1.4;
        private const double ThiefGrabLeft = MascotCoverLeft + StageCover - 44;

        private void StartMascotThief()
        {
            _mascotFromRight = false;
            ResetRival(facingLeft: true);
            _mascotRunFrom = ThiefMascotFrom;
            Canvas.SetLeft(_mascot, ThiefMascotFrom);
            SetMascotState(MascotState.Act);
            UpdateMascotTimer();
        }

        private double StepMascotThief(double s)
        {
            double shift;
            double rivalX;
            if (s < ThiefSneakSeconds)
            {
                shift = 0;
                rivalX = MascotWhooshEnd + (ThiefGrabLeft - MascotWhooshEnd) * Ease(s / ThiefSneakSeconds);
            }
            else if (s < ThiefRunAt)
            {
                double pull = Phase(s, ThiefSneakSeconds, ThiefRunAt - ThiefSneakSeconds);
                shift = ThiefTug * Ease(pull) + Math.Max(0, Math.Sin((s - ThiefSneakSeconds) * 14)) * 8 * (1 - pull);
                rivalX = ThiefGrabLeft + shift;
            }
            else if (s < ThiefCaughtAt)
            {
                shift = ThiefTug + ThiefRunSpeed * (s - ThiefRunAt);
                rivalX = ThiefGrabLeft + shift;
            }
            else
            {
                shift = s < ThiefDragAt ? ThiefCaughtShift : ThiefCaughtShift * (1 - Ease(Phase(s, ThiefDragAt, ThiefDragSeconds)));
                rivalX = ThiefGrabLeft + ThiefCaughtShift + ThiefFleeSpeed * (s - ThiefCaughtAt);
            }

            _rival.IsVisible = rivalX < MascotWhooshEnd + 40;
            Canvas.SetLeft(_rival, rivalX);
            Canvas.SetTop(_rival, MascotOffsetTop());
            if (s < ThiefSneakSeconds)
            {
                double step = Math.Sin(s * 10);
                _rivalRig.Facing.ScaleX = -1;
                _rivalRig.Pose(lean: -8, bounce: -Math.Abs(step) * 6, arms: (-125 + step * 12, -115 - step * 12), legs: Run(s, 10, 18));
                RivalFace(squint: 0.75, lookX: 6 * Math.Sin(s * 3));
            }
            else if (s < ThiefRunAt)
            {
                double jerk = Math.Sin(s * 14);
                bool spotted = s >= ThiefAlarmAt;
                double jolt = Phase(s, ThiefAlarmAt, 0.3);
                _rivalRig.Facing.ScaleX = -1;
                _rivalRig.Pose(lean: 14 + jerk * 4, bounce: spotted ? -Math.Sin(jolt * Math.PI) * 18 : 0, arms: (-95 + jerk * 6, -85 + jerk * 6), legs: (-16, 16));
                if (spotted) RivalFace(eyes: 1.4, lookX: 7, lookY: -1);
                else RivalFace(squint: 0.8, lookX: 7);
            }
            else if (s < ThiefCaughtAt)
            {
                double stride = Math.Sin(s * 24);
                _rivalRig.Facing.ScaleX = 1;
                _rivalRig.Pose(lean: 12, bounce: -Math.Abs(stride) * 8, arms: (75 + stride * 8, 70 - stride * 8), legs: Run(s, 24, 45));
                RivalFace(eyes: 1.3, lookX: -6);
            }
            else
            {
                double flail = Math.Sin(s * 30);
                bool hop = s < ThiefCaughtAt + 0.25;
                RivalRun(s, 1, 22);
                _rivalRig.LeftArm.Angle = 150 + flail * 25;
                _rivalRig.RightArm.Angle = -150 - flail * 25;
                if (hop) _rivalRig.Bounce.Y = -Math.Sin(Phase(s, ThiefCaughtAt, 0.25) * Math.PI) * 40;
                RivalFace(eyes: 1.5, lookX: -6, lookY: -2);
            }

            bool held = s >= ThiefSneakSeconds && s < ThiefCaughtAt;
            PlaceCover(new Point(CoverMiddle.X + shift, CoverMiddle.Y), 1);
            _npCoverTurn.Angle = held ? 3 * Math.Sin(s * 9) : s < ThiefDragAt + ThiefDragSeconds && shift > 0 ? -2 * Math.Sin(s * 9) * Math.Min(1, shift / 40) : 0;

            double mascotX = MascotDanceSpot;
            _mascotFacing.ScaleX = 1;
            if (s < ThiefNoticeAt)
            {
                mascotX = ThiefMascotFrom + Math.Max(0, s - ThiefMascotInAt) * MascotWalkSpeed;
                WalkPose(s, 1);
                _mascotEyes.ScaleY = 0.35;
            }
            else if (s < ThiefAlarmAt)
            {
                double look = Phase(s, ThiefNoticeAt, 0.2);
                Pose(lean: 0, bounce: 0, arms: (25, -25), legs: (0, 0));
                (_mascotGaze.X, _mascotGaze.Y) = (7 * look, 0);
            }
            else if (s < ThiefRunAt + ThiefChaseDelay)
            {
                double jolt = Phase(s, ThiefAlarmAt, 0.35);
                double shake = Math.Sin(s * 40) * (1 - Phase(s, ThiefAlarmAt + 0.3, 0.4));
                Pose(lean: -10 + shake * 3, bounce: -Math.Sin(jolt * Math.PI) * 34, arms: (150 + shake * 12, -150 - shake * 12), legs: (-14, 14));
                _mascotEyes.ScaleX = _mascotEyes.ScaleY = 1.5;
                (_mascotGaze.X, _mascotGaze.Y) = (7, -1);
                var pop = (ScaleTransform)_glyphAlarm.RenderTransform!;
                pop.ScaleX = pop.ScaleY = jolt < 1 ? BackOut(jolt) : 1 + Math.Sin(s * 14) * 0.06;
                _glyphAlarm.IsVisible = true;
                _glyphAlarm.Opacity = 1;
                Canvas.SetLeft(_glyphAlarm, 88);
                Canvas.SetTop(_glyphAlarm, -96 - Math.Sin(jolt * Math.PI) * 34);
            }
            else if (s < ThiefCaughtAt)
            {
                mascotX = MascotDanceSpot + ThiefChaseSpeed * (s - ThiefRunAt - ThiefChaseDelay);
                _mascotSpeed.Opacity = 1;
                RunPose(s, 1, 22);
                _mascotBrows.IsVisible = true;
            }
            else if (s < ThiefDragAt)
            {
                mascotX = MascotCoverLeft + ThiefCaughtShift - MascotWidth + 14;
                double fist = Math.Sin(s * 16);
                Pose(lean: 6, bounce: -Math.Abs(fist) * 4, arms: (-40, -150 + fist * 22), legs: (-8, 8));
                _mascotBrows.IsVisible = true;
                (_mascotGaze.X, _mascotGaze.Y) = (7, -2);
                double show = Math.Max(0, Math.Sin((s - ThiefCaughtAt) * 5));
                _glyphCurseMain.IsVisible = show > 0.2;
                _glyphCurseMain.Opacity = show;
                Canvas.SetLeft(_glyphCurseMain, mascotX + 40);
                Canvas.SetTop(_glyphCurseMain, MascotOffsetTop() - 50 - show * 14);
            }
            else if (s < ThiefProudAt)
            {
                mascotX = MascotCoverLeft + shift - MascotWidth + 14;
                Pose(lean: -12, bounce: -Math.Abs(Math.Sin(s * 9)) * 3, arms: (-95, -85), legs: Run(s, 9, 24));
            }
            else
            {
                double brush = Math.Sin((s - ThiefProudAt) * 18);
                if (s < ThiefProudAt + 0.6) Pose(lean: 0, bounce: 0, arms: (-60 + brush * 20, 60 - brush * 20), legs: (0, 0));
                else Pose(lean: -4, bounce: 0, arms: (40, -40), legs: (0, 0));
                _mascotEyes.ScaleY = 0.35;
            }
            Canvas.SetLeft(_mascot, mascotX);

            if (s >= ThiefSeconds)
            {
                PlaceCover(CoverMiddle, 1);
                _npCoverTurn.Angle = 0;
            }
            return 0;
        }
    }
}
