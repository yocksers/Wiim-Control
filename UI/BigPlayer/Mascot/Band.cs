using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private static readonly double[] BandSpots = [420, 540, 660];
        private const double BandEntry = MascotStageWidth + 80;
        private const double BandWalkSpeed = 520;
        private const double BandReadyAt = 1.9;
        private const double BandPlayAt = 2.4;
        private const double BandFinaleAt = 7.6;
        private const double BandBowAt = 8.2;
        private const double BandLeaveAt = 8.9;
        private const double BandSeconds = 10.2;
        private const int BandNotes = 9;

        private readonly Canvas _bandDrum = new() { Width = 46, Height = 34, IsVisible = false, IsHitTestVisible = false };
        private readonly Line _bandStickLeft = new() { Stroke = new SolidColorBrush(Color.Parse("#E9D8A6")), StrokeThickness = 3, StrokeLineCap = PenLineCap.Round, IsVisible = false, IsHitTestVisible = false };
        private readonly Line _bandStickRight = new() { Stroke = new SolidColorBrush(Color.Parse("#E9D8A6")), StrokeThickness = 3, StrokeLineCap = PenLineCap.Round, IsVisible = false, IsHitTestVisible = false };
        private readonly Canvas _bandGuitar = new()
        {
            Width = 62, Height = 24, IsVisible = false, IsHitTestVisible = false, RenderTransformOrigin = RelativePoint.Center, RenderTransform = new RotateTransform(-24)
        };
        private readonly ScaleTransform _bandTrumpetFlip = new();
        private readonly RotateTransform _bandTrumpetTilt = new(-20);
        private readonly Canvas _bandTrumpet = new()
        {
            Width = 52, Height = 20, IsVisible = false, IsHitTestVisible = false, RenderTransformOrigin = new RelativePoint(0, 0.5, RelativeUnit.Relative)
        };
        private readonly List<TextBlock> _bandNotes = [];

        private Control[] BuildBand()
        {
            var shell = new SolidColorBrush(Color.Parse("#C0392B"));
            _bandDrum.Children.Add(new Rectangle { Width = 46, Height = 28, RadiusX = 4, RadiusY = 4, Fill = shell });
            _bandDrum.Children.Add(Place(new Ellipse { Width = 46, Height = 12, Fill = new SolidColorBrush(Color.Parse("#F1F1EE")), Stroke = new SolidColorBrush(Color.Parse("#B8BDC4")), StrokeThickness = 1.5 }, 0, -6));
            foreach (double x in new[] { 8.0, 23.0, 38.0 })
                _bandDrum.Children.Add(new Line { StartPoint = new Point(x - 6, 4), EndPoint = new Point(x + 6, 26), Stroke = new SolidColorBrush(Color.Parse("#F6D365")), StrokeThickness = 1.5 });

            var wood = new SolidColorBrush(Color.Parse("#8B5E34"));
            _bandGuitar.Children.Add(Place(new Rectangle { Width = 34, Height = 4, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(Color.Parse("#5A3B1E")) }, 0, 10));
            _bandGuitar.Children.Add(Place(new Ellipse { Width = 22, Height = 24, Fill = wood }, 40, 0));
            _bandGuitar.Children.Add(Place(new Ellipse { Width = 18, Height = 19, Fill = wood }, 28, 2.5));
            _bandGuitar.Children.Add(Place(new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(Color.Parse("#2A1A0E")) }, 40, 8.5));

            _bandTrumpet.RenderTransform = new TransformGroup { Children = { _bandTrumpetFlip, _bandTrumpetTilt } };
            var brass = new SolidColorBrush(Color.Parse("#E8B829"));
            _bandTrumpet.Children.Add(Place(new Rectangle { Width = 40, Height = 5, RadiusX = 2, RadiusY = 2, Fill = brass }, 0, 7.5));
            _bandTrumpet.Children.Add(new Polygon { Points = [new Point(36, 7), new Point(52, 0), new Point(52, 20), new Point(36, 13)], Fill = brass });
            foreach (double x in new[] { 14.0, 20.0, 26.0 })
                _bandTrumpet.Children.Add(Place(new Rectangle { Width = 3, Height = 8, Fill = brass }, x, 0));

            for (int i = 0; i < BandNotes; i++)
            {
                var note = new TextBlock
                {
                    Text = MascotNoteGlyphs[i % MascotNoteGlyphs.Length], FontSize = 22 + i % 3 * 4, IsVisible = false, IsHitTestVisible = false,
                    Foreground = i % 2 == 0 ? Palette.AccentText : Brushes.White
                };
                _bandNotes.Add(note);
            }
            return [_bandDrum, _bandStickLeft, _bandStickRight, _bandGuitar, _bandTrumpet, .. _bandNotes];
        }

        private void StartMascotBand()
        {
            _mascotFromRight = false;
            _mascotRunFrom = MascotEnterStart;
            Canvas.SetLeft(_mascot, MascotEnterStart);
            SetMascotState(MascotState.Act);
            UpdateMascotTimer();
        }

        private static Point MiniHand(double centre, double footY, double facing, bool right, double angle, double reach = 46)
        {
            var hand = Hand(right, angle, reach);
            double x = (hand.X - MascotWidth / 2) * MiniScale * facing;
            double y = (hand.Y - MascotHeight * 0.94) * MiniScale;
            return new Point(centre + x, footY + y);
        }

        private double StepMascotBand(double s)
        {
            StepBand(s);
            double arrive = (MascotDanceSpot - MascotEnterStart) / MascotWalkSpeed;
            _mascotFacing.ScaleX = 1;
            if (s < arrive)
            {
                Canvas.SetLeft(_mascot, MascotEnterStart + s * MascotWalkSpeed);
                WalkPose(s, 1);
                return 0;
            }
            Canvas.SetLeft(_mascot, MascotDanceSpot);
            if (s < BandPlayAt)
            {
                double tap = s >= BandReadyAt ? Math.Abs(Math.Sin((s - BandReadyAt) * Math.PI * 6)) : 0;
                double wave = -110 - tap * 25;
                Pose(lean: 0, bounce: 0, arms: (30, wave), legs: (0, 0));
                ShowBaton(wave);
                (_mascotGaze.X, _mascotGaze.Y) = (6, 0);
                return 0;
            }
            if (s < BandFinaleAt)
            {
                double amp = 14 + Phase(s, BandPlayAt, BandFinaleAt - BandPlayAt) * 34;
                double wave = -120 + Math.Sin(s * 6) * amp;
                Pose(lean: Math.Sin(s * 3) * 4, bounce: -Math.Abs(Math.Sin(s * 6)) * 4, arms: (120 - Math.Sin(s * 3) * amp * 0.6, wave), legs: (0, 0));
                ShowBaton(wave);
                _mascotEyes.ScaleY = 0.7;
                return 0;
            }
            if (s < BandBowAt)
            {
                double jump = Phase(s, BandFinaleAt, 0.5);
                Pose(lean: 0, bounce: -Math.Sin(jump * Math.PI) * 50, arms: (165, -165), legs: (-18, 18));
                ShowBaton(-165);
                return 0;
            }
            double bow = Math.Sin(Phase(s, BandBowAt, 0.9) * Math.PI);
            Pose(lean: 30 * bow, bounce: 0, arms: (40, -40), legs: (0, 0));
            return 0;
        }

        private void ShowBaton(double wave)
        {
            _propBaton.StartPoint = Hand(true, wave, 44);
            _propBaton.EndPoint = Hand(true, wave, 90);
            _propBaton.IsVisible = true;
        }

        private void StepBand(double s)
        {
            bool playing = s >= BandPlayAt && s < BandFinaleAt;
            for (int i = 0; i < BandSpots.Length; i++)
            {
                var (box, rig, phase) = _carriers[i];
                double spot = BandSpots[i];
                double start = i * 0.15;
                double inSeconds = (BandEntry - spot) / BandWalkSpeed;
                double x = s < BandLeaveAt
                    ? BandEntry + (spot - BandEntry) * Ease(Phase(s, start, inSeconds))
                    : spot + (s - BandLeaveAt - i * 0.1) * 640 * (s - BandLeaveAt > i * 0.1 ? 1 : 0);
                bool walking = s < start + inSeconds || s >= BandLeaveAt + i * 0.1;
                double facing = s >= BandLeaveAt + i * 0.1 ? 1 : -1;
                double footY = StageCover;
                double t = s + phase;
                rig.Facing.ScaleX = facing;
                rig.Brows.IsVisible = false;
                rig.Eyes.ScaleX = rig.Eyes.ScaleY = 1.1;
                rig.Gaze.X = 6;
                rig.Gaze.Y = 0;
                rig.Cone.ScaleX = rig.Cone.ScaleY = 1;
                double beat = Math.Sin((s - BandPlayAt) * Math.PI * 4 + i);
                if (walking)
                {
                    double step = Math.Sin(t * 12);
                    rig.Pose(lean: 6 * facing, bounce: -Math.Abs(step) * 6, arms: InstrumentArms(i, 0), legs: Run(t, 12, 30));
                    footY -= Math.Abs(step) * 4;
                }
                else if (playing)
                {
                    rig.Pose(lean: beat * 5, bounce: -Math.Abs(beat) * 6, arms: InstrumentArms(i, beat), legs: (beat * 8, -beat * 8));
                    rig.Eyes.ScaleY = 0.45;
                    if (i == 2) rig.Cone.ScaleX = rig.Cone.ScaleY = 1 + Math.Abs(beat) * 0.12;
                    footY -= Math.Abs(beat) * 3;
                }
                else if (s >= BandFinaleAt && s < BandBowAt)
                {
                    double jump = Phase(s, BandFinaleAt + i * 0.05, 0.45);
                    rig.Pose(lean: 0, bounce: -Math.Sin(jump * Math.PI) * 40, arms: InstrumentArms(i, 1), legs: (-14, 14));
                }
                else if (s >= BandBowAt)
                {
                    double bow = Math.Sin(Phase(s, BandBowAt, 0.7) * Math.PI);
                    rig.Pose(lean: -30 * bow, bounce: 0, arms: InstrumentArms(i, 0), legs: (0, 0));
                }
                else rig.Pose(lean: 0, bounce: 0, arms: InstrumentArms(i, 0), legs: (0, 0));
                Canvas.SetLeft(box, x - MascotWidth / 2);
                Canvas.SetTop(box, footY - MascotHeight * 0.94);
                box.IsVisible = x < MascotStageWidth + 120;
                if (box.IsVisible) PlaceInstrument(i, x, footY, facing, rig, playing ? beat : 0);
            }
            StepBandNotes(s, playing);
        }

        private static (double, double) InstrumentArms(int player, double beat) => player switch
        {
            0 => (-40 + beat * 30, -40 - beat * 30),
            1 => (-60, -30 + beat * 25),
            _ => (-100, -95)
        };

        private void PlaceInstrument(int player, double x, double footY, double facing, MascotRig rig, double beat)
        {
            double bounce = rig.Bounce.Y * MiniScale;
            if (player == 0)
            {
                Canvas.SetLeft(_bandDrum, x + 20 * facing - _bandDrum.Width / 2);
                Canvas.SetTop(_bandDrum, StageCover - _bandDrum.Height + 6);
                _bandDrum.IsVisible = true;
                var left = MiniHand(x, footY + bounce, facing, false, rig.LeftArm.Angle);
                var right = MiniHand(x, footY + bounce, facing, true, rig.RightArm.Angle);
                var head = new Point(x + 20 * facing, StageCover - _bandDrum.Height + 2);
                _bandStickLeft.StartPoint = left;
                _bandStickLeft.EndPoint = new Point(head.X - 8 * facing, head.Y - 6 - Math.Max(0, beat) * 12);
                _bandStickRight.StartPoint = right;
                _bandStickRight.EndPoint = new Point(head.X + 8 * facing, head.Y - 6 - Math.Max(0, -beat) * 12);
                _bandStickLeft.IsVisible = _bandStickRight.IsVisible = true;
                return;
            }
            if (player == 1)
            {
                Canvas.SetLeft(_bandGuitar, x - _bandGuitar.Width / 2);
                Canvas.SetTop(_bandGuitar, footY + bounce - 52);
                ((RotateTransform)_bandGuitar.RenderTransform!).Angle = facing < 0 ? 24 : -24;
                _bandGuitar.RenderTransformOrigin = RelativePoint.Center;
                _bandGuitar.IsVisible = true;
                return;
            }
            var mouth = new Point(x + 12 * facing, footY + bounce - 50);
            Canvas.SetLeft(_bandTrumpet, mouth.X);
            Canvas.SetTop(_bandTrumpet, mouth.Y - _bandTrumpet.Height / 2);
            _bandTrumpetFlip.ScaleX = facing < 0 ? -1 : 1;
            _bandTrumpetTilt.Angle = facing < 0 ? 20 : -20;
            _bandTrumpet.IsVisible = true;
        }

        private void StepBandNotes(double s, bool playing)
        {
            for (int i = 0; i < _bandNotes.Count; i++)
            {
                var note = _bandNotes[i];
                if (!playing) continue;
                double age = ((s - BandPlayAt) * 0.7 + i / (double)_bandNotes.Count) % 1;
                double drift = Math.Sin(age * 6 + i) * 14;
                double from = BandSpots[i % BandSpots.Length];
                Canvas.SetLeft(note, from - 10 + drift + (i % 2 == 0 ? -8 : 8));
                Canvas.SetTop(note, StageCover - 130 - age * 170);
                note.Opacity = (age < 0.15 ? age / 0.15 : 1 - (age - 0.15) / 0.85) * Phase(s, BandPlayAt, 0.4) * (1 - Phase(s, BandFinaleAt - 0.4, 0.4));
                note.IsVisible = true;
            }
        }
    }
}
