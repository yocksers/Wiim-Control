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
        private const double EggWidth = 26;
        private const double EggHeight = 32;
        private const double EggFloor = StageCover - EggHeight / 2;
        private const double EggRunSpeed = 650;
        private const double EggFoundSeconds = 0.4;
        private const double EggTossSeconds = 0.35;
        private const double EggEntry = MascotStageWidth + 80;
        private const double EggExit = MascotStageWidth + 160;
        private const double EggMascotArrive = (MascotDanceSpot - MascotEnterStart) / MascotWalkSpeed;
        private static readonly double[] EggSpots = [300, 450, 640, 880, 980];
        private static readonly int[][] EggTrips = [[0, 1], [2, 3], [4]];
        private static readonly string[] EggColors = ["#F9A8D4", "#A5D8FF", "#FFE066", "#B2F2BB", "#D0BFFF"];

        private enum EggLeg { Enter, Run, Found, Back, Toss, Cheer, Leave }

        private readonly record struct EggStep(EggLeg Leg, double Start, double End, double From, double To, int Egg);

        private static readonly EggStep[][] EggPlans = BuildEggPlans();
        private static readonly double EggAllIn = EggPlans.SelectMany(p => p).Where(p => p.Leg == EggLeg.Toss).Max(p => p.End);
        private static readonly double EggHuntSeconds = Math.Max(EggPlans.Max(p => p[^1].End), EggAllIn + 1.6);

        private readonly List<(Canvas Egg, ScaleTransform Size)> _eggs = [];
        private readonly Canvas _eggBasket = new() { Width = 64, Height = 46, IsVisible = false, IsHitTestVisible = false };

        private static double EggDrop(int mini) => 290 + mini * 34;

        private static EggStep[][] BuildEggPlans()
        {
            var plans = new EggStep[EggTrips.Length][];
            for (int mini = 0; mini < EggTrips.Length; mini++)
            {
                var steps = new List<EggStep>();
                double t = 1.0 + mini * 0.25, x = EggEntry;
                foreach (int egg in EggTrips[mini])
                {
                    double target = EggSpots[egg];
                    double run = Math.Abs(target - x) / EggRunSpeed;
                    steps.Add(new EggStep(steps.Count == 0 ? EggLeg.Enter : EggLeg.Run, t, t + run, x, target, egg));
                    t += run;
                    steps.Add(new EggStep(EggLeg.Found, t, t + EggFoundSeconds, target, target, egg));
                    t += EggFoundSeconds;
                    double drop = EggDrop(mini);
                    double back = Math.Abs(target - drop) / EggRunSpeed;
                    steps.Add(new EggStep(EggLeg.Back, t, t + back, target, drop, egg));
                    t += back;
                    steps.Add(new EggStep(EggLeg.Toss, t, t + EggTossSeconds, drop, drop, egg));
                    t += EggTossSeconds;
                    x = drop;
                }
                steps.Add(new EggStep(EggLeg.Cheer, t, t + 0.8, x, x, -1));
                t += 0.8;
                steps.Add(new EggStep(EggLeg.Leave, t, t + (EggExit - x) / EggRunSpeed, x, EggExit, -1));
                plans[mini] = [.. steps];
            }
            return plans;
        }

        private Control[] BuildEggHunt()
        {
            var straw = new SolidColorBrush(Color.Parse("#B7791F"));
            _eggBasket.Children.Add(new Path { Data = Geometry.Parse("M8,20 C8,-8 56,-8 56,20"), Stroke = straw, StrokeThickness = 4 });
            _eggBasket.Children.Add(Place(new Polygon { Points = [new Point(0, 18), new Point(64, 18), new Point(56, 46), new Point(8, 46)], Fill = new SolidColorBrush(Color.Parse("#D69E2E")) }, 0, 0));
            foreach (double y in new[] { 26.0, 34.0, 42.0 })
                _eggBasket.Children.Add(new Line { StartPoint = new Point(3 + (y - 18) * 0.25, y), EndPoint = new Point(61 - (y - 18) * 0.25, y), Stroke = straw, StrokeThickness = 2 });
            for (int i = 0; i < EggSpots.Length; i++)
            {
                var color = Color.Parse(EggColors[i]);
                var egg = new Canvas { Width = EggWidth, Height = EggHeight, IsVisible = false, IsHitTestVisible = false, RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative) };
                var size = new ScaleTransform();
                egg.RenderTransform = size;
                egg.Children.Add(new Ellipse
                {
                    Width = EggWidth, Height = EggHeight, Stroke = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), StrokeThickness = 1,
                    Fill = new LinearGradientBrush
                    {
                        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                        GradientStops =
                        {
                            new GradientStop(color, 0), new GradientStop(color, 0.36), new GradientStop(Colors.White, 0.36), new GradientStop(Colors.White, 0.46),
                            new GradientStop(color, 0.46), new GradientStop(color, 0.6), new GradientStop(Color.Parse("#FF6B6B"), 0.6), new GradientStop(Color.Parse("#FF6B6B"), 0.68),
                            new GradientStop(color, 0.68), new GradientStop(color, 1)
                        }
                    }
                });
                egg.Children.Add(Place(new Ellipse { Width = 7, Height = 9, Fill = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)) }, 6, 5));
                _eggs.Add((egg, size));
            }
            return [_eggBasket, .. _eggs.Select(e => (Control)e.Egg)];
        }

        private void StartMascotEggHunt()
        {
            _mascotFromRight = false;
            _mascotRunFrom = MascotEnterStart;
            Canvas.SetLeft(_mascot, MascotEnterStart);
            SetMascotState(MascotState.Act);
            UpdateMascotTimer();
        }

        private static EggStep EggStepAt(EggStep[] plan, double s) => plan.FirstOrDefault(p => s < p.End, plan[^1]);

        private Point EggBasketSpot(int slot) => new(Canvas.GetLeft(_eggBasket) + 8 + slot * 10, Canvas.GetTop(_eggBasket) + 16 - slot % 2 * 4);

        private double StepMascotEggHunt(double s)
        {
            _mascotFacing.ScaleX = 1;
            double offset = 0;
            if (s < EggMascotArrive)
            {
                Canvas.SetLeft(_mascot, MascotEnterStart + s * MascotWalkSpeed);
                WalkPose(s, 1);
            }
            else
            {
                Canvas.SetLeft(_mascot, MascotDanceSpot);
                double landed = EggPlans.SelectMany(p => p).Where(p => p.Leg == EggLeg.Toss).Select(p => s - p.End).Where(d => d is >= 0 and < 0.4).DefaultIfEmpty(-1).Max();
                if (s >= EggAllIn) CheerDance(s);
                else if (landed >= 0) Pose(lean: 0, bounce: -Math.Sin(landed / 0.4 * Math.PI) * 24, arms: (150, -60), legs: (-10, 10));
                else Pose(lean: 0, bounce: Math.Sin(s * 2) * 2, arms: (20, -60), legs: (0, 0));
                (_mascotGaze.X, _mascotGaze.Y) = (6, 2);
            }
            var hand = StageHand(true, _mascotRightArm.Angle, 46);
            Canvas.SetLeft(_eggBasket, hand.X - _eggBasket.Width / 2);
            Canvas.SetTop(_eggBasket, hand.Y - 6);
            _eggBasket.IsVisible = true;

            int inBasket = 0;
            var landedEggs = new bool[_eggs.Count];
            foreach (var step in EggPlans.SelectMany(p => p).Where(p => p.Leg == EggLeg.Toss && s >= p.End).OrderBy(p => p.End))
                landedEggs[step.Egg] = true;
            for (int i = 0; i < _eggs.Count; i++)
            {
                var (egg, size) = _eggs[i];
                if (landedEggs[i])
                {
                    size.ScaleX = size.ScaleY = 0.7;
                    var spot = EggBasketSpot(inBasket++);
                    Canvas.SetLeft(egg, spot.X - EggWidth / 2);
                    Canvas.SetTop(egg, spot.Y - EggHeight);
                    egg.IsVisible = true;
                    continue;
                }
                double pop = Phase(s, 0.3 + i * 0.12, 0.35);
                size.ScaleX = size.ScaleY = pop < 1 ? BackOut(pop) : 1;
                Canvas.SetLeft(egg, EggSpots[i] - EggWidth / 2);
                Canvas.SetTop(egg, StageCover - EggHeight);
                egg.IsVisible = pop > 0;
            }

            for (int mini = 0; mini < EggPlans.Length; mini++) StepEggMini(mini, s, ref inBasket);
            return offset;
        }

        private void StepEggMini(int mini, double s, ref int inBasket)
        {
            var plan = EggPlans[mini];
            var (box, rig, phase) = _carriers[mini];
            if (s < plan[0].Start || s >= plan[^1].End)
            {
                box.IsVisible = false;
                return;
            }
            var step = EggStepAt(plan, s);
            double p = Phase(s, step.Start, step.End - step.Start);
            double x = step.From + (step.To - step.From) * p;
            double t = s + phase;
            double stride = Math.Sin(t * 30);
            double footY = StageCover;
            double facing = step.To < step.From ? -1 : step.Leg is EggLeg.Toss or EggLeg.Cheer ? -1 : step.Leg == EggLeg.Found ? (step.From < EggDrop(mini) ? 1 : -1) : 1;
            rig.Facing.ScaleX = facing;
            rig.Brows.IsVisible = false;
            rig.Eyes.ScaleX = rig.Eyes.ScaleY = 1.1;
            rig.Gaze.X = 6;
            rig.Gaze.Y = step.Leg == EggLeg.Found ? 4 : 0;
            switch (step.Leg)
            {
                case EggLeg.Enter or EggLeg.Run or EggLeg.Leave:
                    rig.Pose(lean: 14 * facing, bounce: -Math.Abs(stride) * 8, arms: (-70 + stride * 55, 70 - stride * 55), legs: Run(t, 30, 50));
                    footY -= Math.Abs(stride) * 6;
                    break;
                case EggLeg.Found:
                {
                    double hop = Math.Sin(p * Math.PI);
                    rig.Pose(lean: 0, bounce: -hop * 20, arms: (150 * p, -150 * p), legs: (-hop * 10, hop * 10));
                    rig.Eyes.ScaleX = rig.Eyes.ScaleY = 1.4;
                    var (egg, size) = _eggs[step.Egg];
                    size.ScaleX = size.ScaleY = 1;
                    Canvas.SetLeft(egg, x - EggWidth / 2);
                    Canvas.SetTop(egg, StageCover - EggHeight - (p > 0.4 ? 50 + hop * 20 : 0));
                    egg.IsVisible = true;
                    break;
                }
                case EggLeg.Back:
                {
                    rig.Pose(lean: 10 * facing, bounce: -Math.Abs(stride) * 6, arms: (160, -160), legs: Run(t, 30, 44));
                    var (egg, size) = _eggs[step.Egg];
                    size.ScaleX = size.ScaleY = 1;
                    Canvas.SetLeft(egg, x - EggWidth / 2);
                    Canvas.SetTop(egg, StageCover - EggHeight - 58 - Math.Abs(stride) * 6);
                    egg.IsVisible = true;
                    footY -= Math.Abs(stride) * 5;
                    break;
                }
                case EggLeg.Toss:
                {
                    rig.Pose(lean: -6, bounce: 0, arms: (160 - 90 * p, -160 + 90 * p), legs: (0, 0));
                    var (egg, size) = _eggs[step.Egg];
                    var from = new Point(x, StageCover - 58 - EggHeight / 2);
                    var to = EggBasketSpot(inBasket);
                    var at = Lerp(from, new Point(to.X, to.Y - EggHeight / 2), p);
                    size.ScaleX = size.ScaleY = 1 - 0.3 * p;
                    Canvas.SetLeft(egg, at.X - EggWidth / 2);
                    Canvas.SetTop(egg, at.Y - EggHeight / 2 - Math.Sin(p * Math.PI) * 60);
                    egg.IsVisible = true;
                    break;
                }
                case EggLeg.Cheer:
                {
                    double hop = Math.Abs(Math.Sin(p * Math.PI * 2));
                    rig.Pose(lean: 0, bounce: -hop * 16, arms: (150, -150), legs: (-hop * 10, hop * 10));
                    break;
                }
            }
            Canvas.SetLeft(box, x - MascotWidth / 2);
            Canvas.SetTop(box, footY - MascotHeight * 0.94);
            box.IsVisible = x < MascotStageWidth + 120;
        }
    }
}
