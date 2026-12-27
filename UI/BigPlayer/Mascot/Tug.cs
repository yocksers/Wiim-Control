using Avalonia;
using Avalonia.Controls;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double TugMascotGrab = 212;
        private const double TugRivalGrab = 612;
        private const double TugGrabAt = 1.4;
        private const double TugCatch = 300;
        private const double TugRivalInAt = 0.5;
        private const double TugCoverMiddle = 306;
        private const double TugPullAt = TugGrabAt + 0.6;
        private const double TugHelpAt = TugPullAt + 2.6;
        private const double TugHelpSeconds = 1.0;
        private const double TugHeaveAt = TugHelpAt + TugHelpSeconds + 0.4;
        private const double TugHeaveSeconds = 0.6;
        private const double TugLooseAt = TugHeaveAt + TugHeaveSeconds * 0.45;
        private const double TugCheerAt = TugHeaveAt + TugHeaveSeconds + 0.9;
        private const double TugLeaveAt = TugCheerAt + 1.0;
        private const double TugSeconds = TugLeaveAt + 1.3;
        private const double TugChainGap = 48;
        private const double TugMiniEntry = -160;
        private const double TugDrift = 70;

        private void StartMascotTug()
        {
            ResetRival(facingLeft: true);
            _npCoverOld.Opacity = 0;
            Canvas.SetLeft(_npCoverCard, MascotOffstage);
            SetMascotState(MascotState.Tug);
            UpdateMascotTimer();
        }

        private static double TugCoverX(double s)
        {
            if (s < TugGrabAt) return MascotOffstage + (TugCatch - MascotOffstage) * (1 - Math.Pow(1 - s / TugGrabAt, 1.6));
            if (s < TugPullAt) return TugCatch + (TugCoverMiddle + TugDrift * 0.2 - TugCatch) * Ease(Phase(s, TugGrabAt, 0.3));
            if (s < TugHeaveAt) return TugHeld(s);
            double from = TugHeld(TugHeaveAt);
            return from + (MascotCoverLeft - from) * Ease(Phase(s, TugHeaveAt, TugHeaveSeconds));
        }

        private static double TugHeld(double s)
        {
            double drift = TugDrift * (0.2 + 0.8 * Phase(s, TugPullAt, TugHelpAt + TugHelpSeconds - TugPullAt));
            double calm = 1 - Phase(s, TugHelpAt + TugHelpSeconds, 0.4);
            double sway = Math.Sin((s - TugPullAt) * 5) * 22 * Math.Min(1, (s - TugPullAt) / 0.4) * calm;
            return TugCoverMiddle + drift + sway - 14 * (1 - calm);
        }

        private double StepMascotTug(double s)
        {
            double x = TugCoverX(s);
            Canvas.SetLeft(_npCoverCard, x);
            if (_npBackdropOld.Source != null) BlendBackdrops(1 - Phase(s, 0, TugHeaveAt + TugHeaveSeconds));
            double offset = StepTugMascot(s, x);
            StepTugRival(s, x);
            StepTugMinis(s);
            if (s >= TugSeconds)
            {
                Canvas.SetLeft(_npCoverCard, MascotCoverLeft);
                _mascotFromRight = false;
                EndMascotTrick(MascotState.WalkOff);
            }
            return offset;
        }

        private double TugMascotLeft(double s, double coverX)
        {
            const double pushing = MascotWidth - 14;
            if (s < TugGrabAt) return coverX - pushing;
            if (s < TugHeaveAt + TugHeaveSeconds) return coverX - pushing - (TugMascotGrab - pushing) * Ease(Phase(s, TugGrabAt, 0.3));
            return MascotCoverLeft - TugMascotGrab - 40 * Ease(Phase(s, TugHeaveAt + TugHeaveSeconds, 0.2));
        }

        private double StepTugMascot(double s, double coverX)
        {
            double left = TugMascotLeft(s, coverX);
            Canvas.SetLeft(_mascot, left);
            _mascotFacing.ScaleX = 1;
            double fallen = Phase(s, TugHeaveAt + TugHeaveSeconds * 0.8, 0.25) * (1 - Phase(s, TugCheerAt - 0.5, 0.4));
            if (s < TugGrabAt)
            {
                Pose(lean: 14, bounce: -Math.Abs(Math.Sin(s * 14)) * 5, arms: (-95, -85), legs: Run(s, 16, 38));
                return 0;
            }
            if (s < TugPullAt)
            {
                double jolt = Phase(s, TugGrabAt, 0.35);
                Pose(lean: -6, bounce: -Math.Sin(jolt * Math.PI) * 24, arms: (-90, -90), legs: (-10, 10));
                _mascotEyes.ScaleX = _mascotEyes.ScaleY = 1.5;
                (_mascotGaze.X, _mascotGaze.Y) = (7, 0);
                ShowStampedeShock(jolt, s);
                return 0;
            }
            if (s < TugHeaveAt + TugHeaveSeconds * 0.8)
            {
                double strain = Math.Sin(s * 30);
                bool heave = s >= TugHeaveAt;
                Pose(lean: heave ? -30 : -18 + strain * 2, bounce: 0, arms: (-85 + strain * 3, -95 - strain * 3), legs: (-26, 20));
                _mascotBrows.IsVisible = true;
                _mascotEyes.ScaleY = s >= TugHelpAt ? 0.35 : 0.6;
                return 0;
            }
            if (s < TugCheerAt)
            {
                Pose(lean: -78 * fallen, bounce: 0, arms: (120, -120), legs: (-30 * fallen, -46 * fallen));
                _mascotEyes.ScaleY = 0.3 + 0.7 * (1 - fallen);
                return 30 * fallen;
            }
            CheerDance(s);
            return 0;
        }

        private void StepTugRival(double s, double coverX)
        {
            double rivalX;
            double top = MascotOffsetTop();
            if (s < TugRivalInAt) rivalX = MascotWhooshEnd + 200;
            else if (s < TugGrabAt) rivalX = MascotWhooshEnd + 100 + (TugCatch + TugRivalGrab - MascotWhooshEnd - 100) * Ease(Phase(s, TugRivalInAt, TugGrabAt - TugRivalInAt));
            else if (s < TugLooseAt) rivalX = coverX + TugRivalGrab;
            else
            {
                double since = s - TugLooseAt;
                rivalX = coverX + TugRivalGrab + since * 900;
                top -= Math.Sin(Math.Min(1, since / 0.9) * Math.PI) * 160;
            }
            _rival.IsVisible = rivalX < MascotWhooshEnd + 200;
            Canvas.SetLeft(_rival, rivalX);
            Canvas.SetTop(_rival, top);
            if (s < TugGrabAt)
            {
                RivalRun(s, -1);
                _rivalRig.LeftArm.Angle = _rivalRig.RightArm.Angle = -90;
                RivalFace(squint: 0.6, lookX: 6);
            }
            else if (s < TugPullAt)
            {
                double laugh = Math.Abs(Math.Sin((s - TugGrabAt) * 18));
                _rivalRig.Facing.ScaleX = -1;
                _rivalRig.Pose(lean: 6, bounce: -laugh * 6, arms: (-90, -90), legs: (0, 0));
                RivalFace(eyes: 1.1, squint: 0.3, lookX: 6);
            }
            else if (s < TugLooseAt)
            {
                double strain = Math.Sin(s * 30 + 1);
                bool losing = s >= TugHelpAt + TugHelpSeconds;
                _rivalRig.Facing.ScaleX = -1;
                _rivalRig.Pose(lean: losing ? 4 + strain * 4 : 18 + strain * 2, bounce: 0, arms: (-85, -95), legs: (-20, 26));
                RivalFace(eyes: losing ? 1.4 : 1, squint: losing ? 1 : 0.5, lookX: 6);
            }
            else
            {
                double since = s - TugLooseAt;
                _rivalRig.Facing.ScaleX = -1;
                _rivalRig.Pose(lean: since * 720, bounce: 0, arms: (150 + Math.Sin(s * 30) * 25, -150 - Math.Sin(s * 30) * 25), legs: (-30, 30));
                RivalFace(eyes: 1.5, lookX: 0, lookY: -3);
            }
        }

        private void StepTugMinis(double s)
        {
            double mascotLeft = Canvas.GetLeft(_mascot);
            double fallen = Phase(s, TugHeaveAt + TugHeaveSeconds * 0.8, 0.25) * (1 - Phase(s, TugCheerAt - 0.5, 0.4));
            for (int i = 0; i < _carriers.Count; i++)
            {
                var (box, rig, phase) = _carriers[i];
                double chain = mascotLeft + 20 - TugChainGap * (i + 1);
                double start = TugHelpAt + i * 0.08;
                double arrive = Phase(s, start, TugHelpSeconds - 0.3);
                double x = s < TugLeaveAt ? TugMiniEntry + (chain - TugMiniEntry) * (1 - Math.Pow(1 - arrive, 2)) : chain - (s - TugLeaveAt) * 700;
                if (s < start)
                {
                    box.IsVisible = false;
                    continue;
                }
                double t = s + phase;
                double stride = Math.Sin(t * 30);
                double footY = StageCover;
                rig.Facing.ScaleX = s < TugLeaveAt ? 1 : -1;
                rig.Brows.IsVisible = false;
                rig.Eyes.ScaleX = rig.Eyes.ScaleY = 1.1;
                rig.Gaze.X = 6;
                rig.Gaze.Y = 0;
                if (arrive < 1 || s >= TugLeaveAt)
                {
                    rig.Pose(lean: 14, bounce: -Math.Abs(stride) * 8, arms: (-70 + stride * 55, 70 - stride * 55), legs: Run(t, 30, 50));
                    footY -= Math.Abs(stride) * 6;
                }
                else if (s < TugHeaveAt + TugHeaveSeconds * 0.8)
                {
                    double strain = Math.Sin(s * 30 + phase * 5);
                    rig.Pose(lean: s >= TugHeaveAt ? -30 : -16 + strain * 3, bounce: 0, arms: (-85, -95), legs: (-24, 18));
                    rig.Eyes.ScaleY = 0.35;
                }
                else if (s < TugCheerAt)
                {
                    rig.Pose(lean: -80 * fallen, bounce: 0, arms: (120, -120), legs: (-30 * fallen, -40 * fallen));
                    footY += 8 * fallen;
                }
                else
                {
                    double hop = Math.Abs(Math.Sin((s - TugCheerAt) * 9 + phase * 3));
                    rig.Pose(lean: 0, bounce: -hop * 14, arms: (150, -150), legs: (-hop * 10, hop * 10));
                }
                Canvas.SetLeft(box, x - MascotWidth / 2);
                Canvas.SetTop(box, footY - MascotHeight * 0.94);
                box.IsVisible = x > -200;
            }
        }
    }
}
