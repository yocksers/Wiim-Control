using Avalonia;
using Avalonia.Controls;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private Dictionary<string, HomeTheaterState> _barTheaters = new();
        private HashSet<string> _theaterSpeakers = [];
        private Control? _homeTheaterPage;
        private BarHomeTheaterPage? _barHomeTheater;

        private bool IsActiveBarTheater(string ip) => _barTheaters.TryGetValue(ip, out var theater) && theater.Active && theater.Members.Count > 0;

        private bool IsTheaterSpeaker(string ip) => _theaterSpeakers.Contains(ip);

        private async Task RefreshBarTheatersAsync()
        {
            var bars = _owner._knownDevices.Where(d => _owner.IsKnownWiimBar(d.Ip)).Select(d => d.Ip).ToList();
            var states = await Task.WhenAll(bars.Select(async ip => (Ip: ip, State: await _owner.GetHomeTheaterAsync(ip, []))));
            _barTheaters = states.Where(s => s.State.Supported).ToDictionary(s => s.Ip, s => s.State);
            _theaterSpeakers = _barTheaters.Values.Where(t => t.Active)
                .SelectMany(t => t.Members)
                .SelectMany(m => _owner._knownDevices.Where(d => SameDeviceId(d.Uuid, m.Uuid)).Select(d => d.Ip))
                .ToHashSet();
        }

        internal static string TheaterRole(int channel) => channel switch
        {
            CenterChannel => "Center",
            SurroundLeftChannel => "Surround left",
            SurroundRightChannel => "Surround right",
            SurroundBothChannel => "Surround left and right",
            HeightLeftChannel => "Height left",
            HeightRightChannel => "Height right",
            HeightBothChannel => "Height left and right",
            _ => "Speaker"
        };

        private Border BarTheaterCard(MultiroomSnapshot snapshot, string barIp, HomeTheaterState theater)
        {
            var rows = new List<Control>
            {
                new About("Managed on the Home Theater page. Changing these devices here would break the home theater."),
                LabeledRow(DeviceName(barIp), Info("WiiM Bar"))
            };
            foreach (var member in theater.Members.OrderBy(m => m.Channel))
            {
                string name = _owner._knownDevices.FirstOrDefault(d => SameDeviceId(d.Uuid, member.Uuid)).Name ?? member.Name;
                rows.Add(LabeledRow(name, Info(TheaterRole(member.Channel))));
            }
            var others = snapshot.LeaderOf.Where(p => p.Value == barIp && !IsTheaterSpeaker(p.Key)).Select(p => DeviceName(p.Key)).ToList();
            if (others.Count > 0) rows.Add(Muted($"Also linked: {string.Join(", ", others)}"));
            var open = Pill("Open Home Theater");
            open.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
            open.Click += (_, _) => OpenHomeTheater(barIp);
            rows.Add(open);
            var card = Card("Home theater", [.. rows]);
            card.Classes.Add("active");
            return card;
        }

        private void OpenHomeTheater(string barIp)
        {
            if (_homeTheaterPage == null || _barHomeTheater == null) return;
            _barHomeTheater.Select(barIp);
            ShowPage(_homeTheaterPage);
        }
    }
}
