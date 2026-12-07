using Avalonia.Controls;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private MascotSwap? _mascotTestSwap;

        private Button BuildHingeTestButton()
        {
            var button = Pill("Test hinge");
            button.Click += (_, _) =>
            {
                if (NpStyle != NowPlayingStyle.Mascot || !_npOverlay.IsVisible || MascotBusy) return;
                _npCoverOld.Source = _npCover.Source;
                foreach (var (art, old) in _npArtShapes) old.Fill = art.Fill;
                _mascotTestSwap = MascotSwap.Hinge;
                StartMascotSwap();
                BlendBackdrops(0);
            };
            return button;
        }
    }
}
