using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private const double BombSize = 56;
        private const double BlastEnterSeconds = 1.1;
        private const double BlastPlantLeft = MascotCoverLeft + StageCover - 70;
        private const double BlastPlantSeconds = 0.5;
        private const double BlastLightAt = BlastEnterSeconds + BlastPlantSeconds + 0.1;
        private const double BlastFleeAt = BlastLightAt + 0.6;
        private const double BlastFleeSeconds = 0.45;
        private const double BlastHideLeft = MascotStageWidth - 150;
        private const double BlastBoomAt = BlastFleeAt + 1.5;
        private const double BlastFlashSeconds = 0.35;
        private const double BlastShardSeconds = 1.7;
        private const double BlastLeaveAt = BlastBoomAt + 1.6;
        private const double BlastMascotInAt = BlastBoomAt + 0.7;
        private const double BlastMascotRush = 1100;
        private const double BlastMascotStop = MascotDanceSpot;
        private const double BlastMascotArrive = BlastMascotInAt + (BlastMascotStop - MascotEnterStart) / BlastMascotRush;
        private const double BlastShockSeconds = 0.7;
        private const double BlastFistSeconds = 0.9;
        private const double BlastMascotOutAt = BlastMascotArrive + BlastShockSeconds + BlastFistSeconds;
        private const double BlastPushAt = BlastMascotOutAt + (BlastMascotStop - (MascotWalkTarget - MascotWidth)) / BlastMascotRush;
        private const int BlastSide = 4;
        private const double BlastPiece = StageCover / BlastSide;
        private const double BlastGravity = 1500;
        private static readonly Point BombFloor = new(BlastPlantLeft - 46, StageCover - BombSize / 2);

        private readonly Canvas _bomb = new() { Width = BombSize, Height = BombSize, IsVisible = false, IsHitTestVisible = false };
        private readonly Polyline _bombFuse = new() { Stroke = new SolidColorBrush(Color.Parse("#C9A76B")), StrokeThickness = 3, StrokeLineCap = PenLineCap.Round, IsVisible = false, IsHitTestVisible = false };
        private readonly Ellipse _bombSpark = new()
        {
            Width = 22, Height = 22, IsVisible = false, IsHitTestVisible = false,
            Fill = new RadialGradientBrush { GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Color.Parse("#FFD166"), 0.35), new GradientStop(Color.FromArgb(0, 255, 120, 40), 1) } }
        };
        private readonly Ellipse _blastFlash = new()
        {
            IsVisible = false, IsHitTestVisible = false,
            Fill = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop(Colors.White, 0), new GradientStop(Color.Parse("#FFE29A"), 0.25), new GradientStop(Color.Parse("#FF8A3D"), 0.55),
                    new GradientStop(Color.FromArgb(0, 200, 60, 20), 1)
                }
            }
        };
        private readonly List<Ellipse> _blastSmoke = [];
        private readonly List<(Border Piece, RotateTransform Turn)> _blastShards = [];
        private readonly List<(double Vx, double Vy, double Spin)> _blastFlight = [];
        private readonly TextBlock _glyphRivalLaugh = new()
        {
            Text = "Ha ha!", FontSize = 30, FontWeight = FontWeight.Bold, Foreground = Brushes.White, IsVisible = false, IsHitTestVisible = false,
            RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative), RenderTransform = new ScaleTransform()
        };
        private RenderTargetBitmap? _blastOld;
        private bool _blastReady;

        private Control[] BuildBlast()
        {
            _bomb.Children.Add(new Ellipse
            {
                Width = BombSize, Height = BombSize,
                Fill = new RadialGradientBrush
                {
                    Center = new RelativePoint(0.35, 0.3, RelativeUnit.Relative), GradientOrigin = new RelativePoint(0.35, 0.3, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.Parse("#5A5E66"), 0), new GradientStop(Color.Parse("#1A1B1E"), 0.6), new GradientStop(Color.Parse("#0B0B0D"), 1) }
                }
            });
            _bomb.Children.Add(Place(new Ellipse { Width = 12, Height = 8, Fill = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)) }, 14, 12));
            _bomb.Children.Add(Place(new Rectangle { Width = 16, Height = 10, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(Color.Parse("#70767E")) }, BombSize / 2 - 2, -6));

            var smoke = new RadialGradientBrush
            {
                GradientStops = { new GradientStop(Color.FromArgb(230, 88, 92, 100), 0), new GradientStop(Color.FromArgb(160, 66, 70, 77), 0.55), new GradientStop(Color.FromArgb(0, 50, 53, 58), 1) }
            };
            for (int i = 0; i < 12; i++)
            {
                var puff = new Ellipse { Width = 100, Height = 100, Fill = smoke, IsVisible = false, IsHitTestVisible = false };
                _blastSmoke.Add(puff);
            }
            for (int i = 0; i < BlastSide * BlastSide; i++)
            {
                var turn = new RotateTransform();
                var piece = new Border
                {
                    Width = BlastPiece, Height = BlastPiece, IsVisible = false, IsHitTestVisible = false,
                    RenderTransformOrigin = RelativePoint.Center, RenderTransform = turn
                };
                _blastShards.Add((piece, turn));
                _blastFlight.Add((0, 0, 0));
            }
            return [.. _blastShards.Select(s => (Control)s.Piece), .. _blastSmoke, _blastFlash, _bombFuse, _bomb, _bombSpark, _glyphRivalLaugh];
        }

        private void StartMascotBlast()
        {
            ResetRival(facingLeft: true);
            _blastReady = false;
            _carryMascotFrom = _mascotState == MascotState.Gone ? double.NaN : Canvas.GetLeft(_mascot);
            Canvas.SetLeft(_npCoverCard, MascotCoverLeft);
            SetMascotState(MascotState.Blast);
            UpdateMascotTimer();
        }

        private void PrepareBlastShards()
        {
            _blastOld?.Dispose();
            _blastOld = SnapshotCoverAsShown();
            IBrush fallback = new SolidColorBrush(Color.Parse("#ECE8DC"));
            for (int i = 0; i < _blastShards.Count; i++)
            {
                int column = i % BlastSide, row = i / BlastSide;
                var (piece, _) = _blastShards[i];
                piece.Background = _blastOld is { } old
                    ? new ImageBrush(old) { Stretch = Stretch.Fill, SourceRect = new RelativeRect(column / (double)BlastSide, row / (double)BlastSide, 1.0 / BlastSide, 1.0 / BlastSide, RelativeUnit.Relative) }
                    : fallback;
                double dx = column + 0.5 - BlastSide / 2.0, dy = row + 0.5 - BlastSide / 2.0;
                double length = Math.Max(0.5, Math.Sqrt(dx * dx + dy * dy));
                double speed = 380 + Random.Shared.NextDouble() * 420;
                _blastFlight[i] = (dx / length * speed + (Random.Shared.NextDouble() - 0.5) * 160, dy / length * speed * 0.6 - 520 - Random.Shared.NextDouble() * 260,
                    (Random.Shared.Next(2) == 0 ? -1 : 1) * (240 + Random.Shared.NextDouble() * 480));
            }
        }

        private Point RivalHand(bool right, double angle, double reach = 46)
        {
            var hand = Hand(right, angle, reach);
            double x = _rivalRig.Facing.ScaleX < 0 ? MascotWidth - hand.X : hand.X;
            return new Point(Canvas.GetLeft(_rival) + x, Canvas.GetTop(_rival) + hand.Y);
        }

        private void PlaceBomb(Point centre, double burnt, bool lit, double s)
        {
            Canvas.SetLeft(_bomb, centre.X - BombSize / 2);
            Canvas.SetTop(_bomb, centre.Y - BombSize / 2);
            _bomb.IsVisible = true;
            double top = centre.Y - BombSize / 2;
            var start = new Point(centre.X + 6, top - 4);
            var bend = new Point(centre.X + 28, top - 6);
            var end = new Point(centre.X + 30, top - 34);
            Point Along(double u) => new((1 - u) * (1 - u) * start.X + 2 * (1 - u) * u * bend.X + u * u * end.X,
                (1 - u) * (1 - u) * start.Y + 2 * (1 - u) * u * bend.Y + u * u * end.Y);
            double left = 1 - burnt;
            var points = new Points();
            for (int i = 0; i <= 8; i++) points.Add(Along(left * i / 8));
            _bombFuse.Points = points;
            _bombFuse.IsVisible = left > 0.02;
            if (!lit) return;
            double flicker = 1 + Math.Sin(s * 47) * 0.25 + Math.Sin(s * 31) * 0.15;
            _bombSpark.Width = _bombSpark.Height = 22 * flicker;
            Center(_bombSpark, Along(left));
        }

        private double StepMascotBlast(double s)
        {
            StepBlastRival(s);
            StepBlastBoom(s);
            StepBlastMascot(s);
            if (s >= BlastPushAt)
            {
                _npCoverOld.Opacity = 0;
                foreach (var (_, faded) in _npArtShapes) faded.Opacity = 0;
                ResetCoverPlacement();
                _mascotFromRight = false;
                _mascotAngry = true;
                StartMascotPush();
            }
            return 0;
        }

        private void StepBlastRival(double s)
        {
            double rivalX;
            if (s < BlastEnterSeconds) rivalX = MascotWhooshEnd + (BlastPlantLeft - MascotWhooshEnd) * Ease(s / BlastEnterSeconds);
            else if (s < BlastFleeAt) rivalX = BlastPlantLeft;
            else if (s < BlastLeaveAt) rivalX = BlastPlantLeft + (BlastHideLeft - BlastPlantLeft) * Ease(Phase(s, BlastFleeAt, BlastFleeSeconds));
            else rivalX = BlastHideLeft + (s - BlastLeaveAt) * MascotRushSpeed;
            _rival.IsVisible = rivalX < MascotWhooshEnd + 40;
            Canvas.SetLeft(_rival, rivalX);
            Canvas.SetTop(_rival, MascotOffsetTop());
            if (s < BlastEnterSeconds)
            {
                double step = Math.Sin(s * 10);
                _rivalRig.Facing.ScaleX = -1;
                _rivalRig.Pose(lean: -6, bounce: -Math.Abs(step) * 5, arms: (-80 + step * 6, -80 - step * 6), legs: Run(s, 10, 18));
                RivalFace(squint: 0.7, lookX: 6);
                var hand = RivalHand(true, -80, 50);
                PlaceBomb(new Point(hand.X - 24, hand.Y + 6), 0, false, s);
            }
            else if (s < BlastLightAt)
            {
                double bend = Ease(Phase(s, BlastEnterSeconds, BlastPlantSeconds));
                _rivalRig.Facing.ScaleX = -1;
                _rivalRig.Pose(lean: -22 * bend, bounce: 6 * bend, arms: (-80 + 50 * bend, -80 + 50 * bend), legs: (-6 * bend, 6 * bend));
                RivalFace(squint: 0.7, lookX: 5, lookY: 4 * bend);
                var hand = RivalHand(true, -80, 50);
                PlaceBomb(Lerp(new Point(hand.X - 24, hand.Y + 6), BombFloor, bend), 0, false, s);
            }
            else if (s < BlastFleeAt)
            {
                double snicker = Math.Abs(Math.Sin((s - BlastLightAt) * 18));
                _rivalRig.Facing.ScaleX = -1;
                _rivalRig.Pose(lean: -10 + snicker * 4, bounce: -snicker * 6, arms: (-60, 40 + snicker * 10), legs: (0, 0));
                RivalFace(eyes: 1.1, squint: 0.3, lookX: 4, lookY: 3);
            }
            else if (s < BlastFleeAt + BlastFleeSeconds) RivalRun(s, 1);
            else if (s < BlastBoomAt)
            {
                double tremble = Math.Sin(s * 60) * 2;
                _rivalRig.Facing.ScaleX = -1;
                _rivalRig.Pose(lean: tremble, bounce: 18, arms: (155, -155), legs: (-24, 24));
                RivalFace(squint: 0.25, lookX: 5);
            }
            else if (s < BlastLeaveAt)
            {
                double since = s - BlastBoomAt;
                double jump = Phase(s, BlastBoomAt + 0.1, 0.4);
                double giggle = Math.Abs(Math.Sin(since * 16));
                _rivalRig.Facing.ScaleX = -1;
                _rivalRig.Pose(lean: 10 + giggle * 4, bounce: -Math.Sin(jump * Math.PI) * 40 - giggle * 6, arms: (100 + giggle * 30, -100 - giggle * 30), legs: (-8, 8));
                RivalFace(eyes: 1.1, squint: 0.25, lookX: 4, lookY: 0);
                ShowRivalLaugh(rivalX, Phase(s, BlastBoomAt + 0.2, 0.25), since, 1 - Phase(s, BlastLeaveAt - 0.2, 0.2));
            }
            else
            {
                RivalRun(s, 1, 20);
                RivalFace(eyes: 1.1, squint: 0.4, lookX: 6);
            }
            if (s >= BlastLightAt && s < BlastBoomAt) PlaceBomb(BombFloor, Phase(s, BlastLightAt, BlastBoomAt - BlastLightAt), true, s);
        }

        private void ShowRivalLaugh(double rivalX, double pop, double since, double fade)
        {
            if (pop <= 0 || fade <= 0) return;
            var scale = (ScaleTransform)_glyphRivalLaugh.RenderTransform!;
            scale.ScaleX = scale.ScaleY = pop < 1 ? BackOut(pop) : 1 + Math.Abs(Math.Sin(since * 16)) * 0.08;
            _glyphRivalLaugh.Opacity = fade;
            _glyphRivalLaugh.IsVisible = true;
            Canvas.SetLeft(_glyphRivalLaugh, rivalX + 40);
            Canvas.SetTop(_glyphRivalLaugh, MascotOffsetTop() - 40);
        }

        private void StepBlastBoom(double s)
        {
            if (s < BlastBoomAt)
            {
                _npCoverCard.Opacity = 1;
                return;
            }
            double since = s - BlastBoomAt;
            if (!_blastReady)
            {
                _blastReady = true;
                PrepareBlastShards();
            }
            _npCoverCard.Opacity = 0;

            double flash = Phase(s, BlastBoomAt, BlastFlashSeconds);
            double flashFade = Phase(s, BlastBoomAt + 0.1, 0.5);
            if (flashFade < 1)
            {
                double size = 200 + 900 * (1 - Math.Pow(1 - flash, 3));
                _blastFlash.Width = _blastFlash.Height = size;
                _blastFlash.Opacity = 1 - flashFade;
                Center(_blastFlash, new Point(BombFloor.X - 80, CoverMiddle.Y + 60));
            }

            for (int i = 0; i < _blastShards.Count; i++)
            {
                if (since >= BlastShardSeconds) break;
                var (piece, turn) = _blastShards[i];
                var (vx, vy, spin) = _blastFlight[i];
                int column = i % BlastSide, row = i / BlastSide;
                double startX = MascotCoverLeft + column * BlastPiece, startY = row * BlastPiece;
                Canvas.SetLeft(piece, startX + vx * since);
                Canvas.SetTop(piece, startY + vy * since + BlastGravity * since * since / 2);
                turn.Angle = spin * since;
                piece.Opacity = 1 - Phase(since, BlastShardSeconds - 0.6, 0.6);
                piece.IsVisible = true;
            }

            var centre = new Point(BombFloor.X - 60, StageCover - 120);
            for (int i = 0; i < _blastSmoke.Count; i++)
            {
                double age = Phase(since, 0.04 + i % 4 * 0.05, 1.5 + i % 3 * 0.25);
                if (age is <= 0 or >= 1) continue;
                var puff = _blastSmoke[i];
                double angle = i * 2.4;
                double reach = 90 + i % 5 * 45;
                double spread = 1 - Math.Pow(1 - age, 3);
                double size = (70 + i % 4 * 30) * (1 + 1.6 * spread);
                puff.Width = puff.Height = size;
                Canvas.SetLeft(puff, centre.X + Math.Cos(angle) * reach * spread - size / 2);
                Canvas.SetTop(puff, centre.Y + Math.Sin(angle) * reach * 0.6 * spread - 220 * age * (0.6 + i % 3 * 0.2) - size / 2);
                puff.Opacity = Math.Min(1, age * 8) * (1 - age);
                puff.IsVisible = true;
            }
        }

        private void StepBlastMascot(double s)
        {
            const double offstage = MascotWalkTarget - MascotWidth;
            if (s < BlastMascotInAt)
            {
                StepCarryMascot(s);
                return;
            }
            _mascotBrows.IsVisible = s >= BlastMascotArrive + BlastShockSeconds;
            if (s < BlastMascotArrive)
            {
                Canvas.SetLeft(_mascot, MascotEnterStart + (s - BlastMascotInAt) * BlastMascotRush);
                _mascotSpeed.Opacity = 1;
                RunPose(s, 1);
                return;
            }
            if (s < BlastMascotArrive + BlastShockSeconds)
            {
                Canvas.SetLeft(_mascot, BlastMascotStop);
                double jolt = Phase(s, BlastMascotArrive, 0.35);
                Pose(lean: -8, bounce: -Math.Sin(jolt * Math.PI) * 36, arms: (150, -150), legs: (-14, 14));
                _mascotEyes.ScaleX = _mascotEyes.ScaleY = 1.6;
                (_mascotGaze.X, _mascotGaze.Y) = (6, 0);
                ShowStampedeShock(jolt, s);
                return;
            }
            if (s < BlastMascotOutAt)
            {
                Canvas.SetLeft(_mascot, BlastMascotStop);
                double fist = Math.Sin(s * 16);
                Pose(lean: 6, bounce: -Math.Abs(fist) * 4, arms: (-40, -150 + fist * 22), legs: (-8, 8));
                (_mascotGaze.X, _mascotGaze.Y) = (7, -2);
                double show = Math.Max(0, Math.Sin((s - BlastMascotArrive - BlastShockSeconds) * 5));
                _glyphCurseMain.IsVisible = show > 0.2;
                _glyphCurseMain.Opacity = show;
                Canvas.SetLeft(_glyphCurseMain, BlastMascotStop + 40);
                Canvas.SetTop(_glyphCurseMain, MascotOffsetTop() - 50 - show * 14);
                return;
            }
            double x = Math.Max(offstage, BlastMascotStop - (s - BlastMascotOutAt) * BlastMascotRush);
            Canvas.SetLeft(_mascot, x);
            _mascotFacing.ScaleX = -1;
            _mascotSpeed.Opacity = 1;
            RunPose(s, -1);
        }
    }
}
