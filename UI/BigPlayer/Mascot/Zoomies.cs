using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double MiniScale = 0.36;
        private const double MiniSpeed = 1300;
        private const double MiniCorner = 34;
        private const double MiniStartX = -160;
        private const double MiniEndX = MascotStageWidth + 160;
        private const double MiniFloor = StageCover;
        private const double ZoomiesMascotFrom = MascotEnterStart;
        private const double ZoomiesMascotInAt = 0.3;
        private const double ZoomiesHurrySpeed = 450;
        private const double ZoomiesArriveAt = ZoomiesMascotInAt + (MascotDanceSpot - ZoomiesMascotFrom) / ZoomiesHurrySpeed;
        private const double ZoomiesEyeX = 100;
        private const double ZoomiesEyeY = 72;
        private const double ZoomiesGazeReach = 6;
        private const double ZoomiesJumpSeconds = 0.4;
        private const double ZoomiesPuzzledSeconds = 2.2;
        private const double ZoomiesFadeSeconds = 0.35;
        private const double ZoomiesQuestionLeft = 118;
        private const double ZoomiesQuestionTop = -120;
        private static readonly double ZoomiesSeconds = Math.Max(ZoomiesArriveAt, MiniRunSeconds) + ZoomiesPuzzledSeconds;

        private readonly MascotRig _miniRig = new();
        private readonly RotateTransform _miniTurn = new();
        private readonly Canvas _mini = new()
        {
            Width = MascotWidth, Height = MascotHeight, IsVisible = false, IsHitTestVisible = false,
            RenderTransformOrigin = new RelativePoint(0.5, 0.94, RelativeUnit.Relative)
        };

        private enum MiniLeg { Line, Arc }

        private readonly record struct MiniSegment(MiniLeg Kind, Point From, Point To, Point Centre, double Radius, double StartAngle, double EndAngle,
            double TurnFrom, double TurnTo, double Length);

        private static readonly MiniSegment[] MiniPath = BuildMiniPath();

        private static MiniSegment Line(Point from, Point to, double turn) =>
            new(MiniLeg.Line, from, to, default, 0, 0, 0, turn, turn, Math.Sqrt(Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2)));

        private static MiniSegment Arc(Point centre, double radius, double startDegrees, double endDegrees, double turnFrom, double turnTo) =>
            new(MiniLeg.Arc, default, default, centre, radius, startDegrees, endDegrees, turnFrom, turnTo, Math.Abs(endDegrees - startDegrees) * Math.PI / 180 * radius);

        private static MiniSegment[] BuildMiniPath()
        {
            const double left = MascotCoverLeft, right = MascotCoverLeft + StageCover, top = 0, r = MiniCorner;
            return
            [
                Line(new Point(MiniStartX, MiniFloor), new Point(left - r, MiniFloor), 0),
                Arc(new Point(left - r, MiniFloor - r), r, 90, 0, 0, -90),
                Line(new Point(left, MiniFloor - r), new Point(left, top + r), -90),
                Arc(new Point(left + r, top + r), r, 180, 270, -90, 0),
                Line(new Point(left + r, top), new Point(right - r, top), 0),
                Arc(new Point(right - r, top + r), r, 270, 360, 0, 90),
                Line(new Point(right, top + r), new Point(right, MiniFloor - r), 90),
                Arc(new Point(right + r, MiniFloor - r), r, 180, 90, 90, 0),
                Line(new Point(right + r, MiniFloor), new Point(MiniEndX, MiniFloor), 0)
            ];
        }

        private static readonly double MiniRunSeconds = MiniPath.Sum(p => p.Length) / MiniSpeed;

        private static (Point At, double Turn) MiniPosition(double distance)
        {
            foreach (var segment in MiniPath)
            {
                if (distance > segment.Length)
                {
                    distance -= segment.Length;
                    continue;
                }
                double t = segment.Length <= 0 ? 1 : distance / segment.Length;
                double turn = segment.TurnFrom + (segment.TurnTo - segment.TurnFrom) * t;
                if (segment.Kind == MiniLeg.Line)
                    return (new Point(segment.From.X + (segment.To.X - segment.From.X) * t, segment.From.Y + (segment.To.Y - segment.From.Y) * t), turn);
                double angle = (segment.StartAngle + (segment.EndAngle - segment.StartAngle) * t) * Math.PI / 180;
                return (new Point(segment.Centre.X + Math.Cos(angle) * segment.Radius, segment.Centre.Y + Math.Sin(angle) * segment.Radius), turn);
            }
            var last = MiniPath[^1];
            return (last.To, last.TurnTo);
        }

        private void BuildMini()
        {
            var figure = BuildMascotFigure(_miniRig, null, null);
            _mini.Children.Add(figure);
            _mini.RenderTransform = new TransformGroup { Children = { new ScaleTransform(MiniScale, MiniScale), _miniTurn } };
        }

        private void StartMascotZoomies()
        {
            _mascotFromRight = false;
            _mascotRunFrom = ZoomiesMascotFrom;
            Canvas.SetLeft(_mascot, ZoomiesMascotFrom);
            SetMascotState(MascotState.Act);
            UpdateMascotTimer();
        }

        private void StepMini(double s)
        {
            _mini.IsVisible = s < MiniRunSeconds;
            if (!_mini.IsVisible) return;
            var (at, turn) = MiniPosition(s * MiniSpeed);
            _miniTurn.Angle = turn;
            Canvas.SetLeft(_mini, at.X - MascotWidth / 2);
            Canvas.SetTop(_mini, at.Y - MascotHeight * 0.94);
            double stride = Math.Sin(s * 34);
            _miniRig.Facing.ScaleX = 1;
            _miniRig.Pose(lean: 14, bounce: -Math.Abs(stride) * 10, arms: (-70 + stride * 55, 70 - stride * 55), legs: Run(s, 34, 50));
            _miniRig.Eyes.ScaleX = _miniRig.Eyes.ScaleY = 1.15;
            _miniRig.Gaze.X = 6;
            _miniRig.Gaze.Y = 0;
            _miniRig.Brows.IsVisible = false;
        }

        private double StepMascotZoomies(double s)
        {
            StepMini(s);
            double mascotX = MascotDanceSpot;
            _mascotFacing.ScaleX = 1;
            if (s < ZoomiesArriveAt)
            {
                mascotX = ZoomiesMascotFrom + Math.Max(0, s - ZoomiesMascotInAt) * ZoomiesHurrySpeed;
                if (s < ZoomiesMascotInAt) Pose(lean: 0, bounce: 0, arms: (20, -20), legs: (0, 0));
                else WalkPose(s * ZoomiesHurrySpeed / MascotWalkSpeed, 1);
                _mascotEyes.ScaleX = _mascotEyes.ScaleY = 1.2;
            }
            else
            {
                double jump = Phase(s, ZoomiesArriveAt, ZoomiesJumpSeconds);
                double settle = Phase(s, ZoomiesArriveAt + ZoomiesJumpSeconds, 0.5);
                double arms = 140 - 70 * Ease(settle);
                Pose(lean: -8 + 4 * settle, bounce: -Math.Sin(jump * Math.PI) * 30, arms: (arms, -arms), legs: (-12 * (1 - settle), 12 * (1 - settle)));
                _mascotEyes.ScaleX = _mascotEyes.ScaleY = 1.45;
                ShowZoomiesQuestion(Phase(s, ZoomiesArriveAt, 0.3), Phase(s, ZoomiesSeconds - ZoomiesFadeSeconds, ZoomiesFadeSeconds));
            }
            FollowMini(s, mascotX);
            Canvas.SetLeft(_mascot, mascotX);
            return 0;
        }

        private void FollowMini(double s, double mascotX)
        {
            var (at, turn) = MiniPosition(Math.Min(s, MiniRunSeconds) * MiniSpeed);
            double rad = turn * Math.PI / 180;
            double lift = MascotHeight * MiniScale * 0.5;
            double dx = at.X + Math.Sin(rad) * lift - (mascotX + ZoomiesEyeX);
            double dy = at.Y - Math.Cos(rad) * lift - (MascotOffsetTop() + ZoomiesEyeY);
            double length = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            _mascotGaze.X = dx / length * ZoomiesGazeReach;
            _mascotGaze.Y = dy / length * ZoomiesGazeReach;
        }

        private void ShowZoomiesQuestion(double pop, double fade)
        {
            _glyphQuestion.IsVisible = fade < 1;
            _glyphQuestion.Opacity = 1 - fade;
            _glyphQuestion.RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative);
            if (_glyphQuestion.RenderTransform is not ScaleTransform scale) _glyphQuestion.RenderTransform = scale = new ScaleTransform();
            scale.ScaleX = scale.ScaleY = pop < 1 ? BackOut(pop) : 1;
            Canvas.SetLeft(_glyphQuestion, ZoomiesQuestionLeft);
            Canvas.SetTop(_glyphQuestion, ZoomiesQuestionTop - Math.Sin(pop * Math.PI) * 6);
        }
    }
}
