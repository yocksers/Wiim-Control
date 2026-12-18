using Avalonia;
using Avalonia.Controls;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double HingeCreakAt = 0.35;
        private const double HingeSwingAt = 0.9;
        private const double HingeDropAt = HingeSwingAt + 3.3;
        private const double HingeFallSeconds = 1.1;
        private const double HingeRestAngle = 135;
        private const double HingeSwingRate = 2 * Math.PI / 1.5;
        private const double HingeDamping = 0.85;
        private const double HingeGravity = 4200;
        private static readonly Point HingePivot = new(MascotCoverLeft, StageCover);

        private void StartMascotHinge()
        {
            Canvas.SetLeft(_npCoverCard, MascotCoverLeft);
            _mascotRunFrom = _mascotState == MascotState.Gone ? MascotWalkTarget - MascotWidth : Canvas.GetLeft(_mascot);
            SetMascotState(MascotState.Hinge);
            UpdateMascotTimer();
        }

        private static double HingeSwing(double t) =>
            HingeRestAngle * (1 - Math.Exp(-HingeDamping * t) * (Math.Cos(HingeSwingRate * t) + HingeDamping / HingeSwingRate * Math.Sin(HingeSwingRate * t)));

        private static double HingeSwingSpeed(double t) =>
            HingeRestAngle * Math.Exp(-HingeDamping * t) * (HingeDamping * HingeDamping / HingeSwingRate + HingeSwingRate) * Math.Sin(HingeSwingRate * t);

        private static Point AroundHinge(Point from, double angle)
        {
            double radians = angle * Math.PI / 180, c = Math.Cos(radians), sn = Math.Sin(radians);
            double x = from.X - HingePivot.X, y = from.Y - HingePivot.Y;
            return new Point(HingePivot.X + x * c - y * sn, HingePivot.Y + x * sn + y * c);
        }

        private void TurnCoverAroundHinge(double angle, double drop)
        {
            _npCoverTurn.Angle = angle;
            var middle = AroundHinge(CoverMiddle, angle);
            _mascotCoverShift.X = middle.X - CoverMiddle.X;
            _mascotCoverShift.Y = middle.Y - CoverMiddle.Y + drop;
        }

        private double StepMascotHinge(double s)
        {
            double x = Math.Max(MascotWalkTarget - MascotWidth, _mascotRunFrom - s * MascotRushSpeed);
            Canvas.SetLeft(_mascot, x);
            if (x > MascotWalkTarget - MascotWidth)
            {
                _mascotFacing.ScaleX = -1;
                _mascotSpeed.Opacity = 1;
                RunPose(s, -1);
            }
            _npStage.ZIndex = 1;

            double angle, drop = 0;
            if (s < HingeSwingAt)
            {
                double creak = Phase(s, HingeCreakAt, HingeSwingAt - HingeCreakAt);
                angle = s < HingeCreakAt ? 0 : 2.2 * Math.Sin((s - HingeCreakAt) * 42) * creak;
            }
            else if (s < HingeDropAt) angle = HingeSwing(s - HingeSwingAt);
            else
            {
                double fall = s - HingeDropAt;
                angle = HingeSwing(HingeDropAt - HingeSwingAt) + (HingeSwingSpeed(HingeDropAt - HingeSwingAt) + 90) * fall;
                drop = HingeGravity * fall * fall / 2;
            }
            TurnCoverAroundHinge(angle, drop);

            if (s >= HingeDropAt + HingeFallSeconds)
            {
                _npCoverOld.Opacity = 0;
                foreach (var (_, faded) in _npArtShapes) faded.Opacity = 0;
                ResetCoverPlacement();
                StartMascotPush();
            }
            return 0;
        }
    }
}
