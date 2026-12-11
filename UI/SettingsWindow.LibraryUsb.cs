using Avalonia.Controls;
using Avalonia.Layout;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class LibraryPage
        {
            private static readonly TimeSpan UsbScanPoll = TimeSpan.FromSeconds(2);
            private static readonly TimeSpan UsbScanLongest = TimeSpan.FromMinutes(30);
            private const int UsbScanSteadyPolls = 3;
            private const int UsbServerFindTries = 4;
            private static readonly string[] UsbHiddenRoots = ["2", "3"];
            private readonly Button _btnUsbDrive = Pill("USB drive");
            private bool _usbScanning;

            private void BuildUsbDriveButton()
            {
                ToolTip.SetTip(_btnUsbDrive, "Rescan, rebuild or eject the USB drive in this WiiM");
                _btnUsbDrive.IsVisible = false;
                _btnUsbDrive.Click += (_, _) =>
                {
                    if (SelectedLibraryServer is not { UsbDevice.Length: > 0 } server) return;
                    string ip = server.UsbDevice;
                    window.ShowDropdown(_btnUsbDrive,
                    [
                        DropdownAction("Rescan for new music", () => ScanUsbDriveAsync(ip, rebuild: false)),
                        DropdownAction("Rebuild the music database", () => ScanUsbDriveAsync(ip, rebuild: true)),
                        DropdownAction("Eject", () => EjectUsbDriveAsync(ip))
                    ]);
                };
            }

            private void ShowUsbDriveButton() =>
                _btnUsbDrive.IsVisible = SelectedLibraryServer is { UsbDevice.Length: > 0, UsbPending: false } && !_usbScanning;

            private async Task<List<MediaServer>> WithUsbDrivesAsync(List<MediaServer> servers)
            {
                var named = servers.Select(s => window._owner.UsbServerDevice(s) is { } ip
                    ? s with { Name = window._owner.UsbDriveName(ip), UsbDevice = ip }
                    : s).ToList();
                var drives = await window._owner.GetUsbDrivesAsync();
                foreach (var drive in drives.Where(d => !d.HasDatabase && !named.Any(s => s.UsbDevice == d.Ip)))
                    named.Add(new MediaServer($"{window._owner.UsbDriveName(drive.Ip)} – not scanned yet", $"usb:{drive.Ip}", drive.Ip, string.Empty,
                        UsbDevice: drive.Ip, UsbPending: true));
                return named;
            }

            private static BrowsePage? HideUsbExtras(MediaServer server, string id, BrowsePage? page) =>
                page != null && server.UsbDevice.Length > 0 && id == "0"
                    ? page with { Entries = page.Entries.Where(e => !UsbHiddenRoots.Contains(e.Id)).ToList(), Total = page.Total - page.Entries.Count(e => UsbHiddenRoots.Contains(e.Id)) }
                    : page;

            private void ShowUsbNotScanned(MediaServer server)
            {
                _librarySearchCheck++;
                _librarySearchRow.IsVisible = false;
                HideLibraryViews();
                ClearLibraryRows();
                _libraryPath.Clear();
                UpdateLibraryCrumbs();
                _lblLibraryStatus.Text = string.Empty;
                var scan = Pill("Scan", accent: true);
                scan.HorizontalAlignment = HorizontalAlignment.Left;
                scan.IsEnabled = !_usbScanning;
                scan.Click += async (_, _) => await ScanUsbDriveAsync(server.UsbDevice, rebuild: false);
                _libraryRows.Children.Add(Card(window._owner.UsbDriveName(server.UsbDevice),
                    Muted($"{window._owner.DeviceNameOf(server.UsbDevice)} has a USB drive, but its music hasn't been scanned yet. Scanning reads the drive and " +
                          "builds a music database, so you can browse it by folders, albums, artists and genres. Keep the drive connected while it scans."),
                    scan));
            }

            private async Task ScanUsbDriveAsync(string ip, bool rebuild)
            {
                if (_usbScanning) return;
                _usbScanning = true;
                ShowUsbDriveButton();
                string name = window._owner.UsbDriveName(ip);
                try
                {
                    if (!await window._owner.StartUsbScanAsync(ip, rebuild))
                    {
                        await Dialogs.MessageAsync(window, $"{window._owner.DeviceNameOf(ip)} didn't start scanning its USB drive.", window._scale);
                        return;
                    }
                    _lblLibraryStatus.Text = $"Scanning {name}…";
                    int last = -1, steady = 0;
                    var until = DateTime.UtcNow + UsbScanLongest;
                    while (DateTime.UtcNow < until)
                    {
                        await Task.Delay(UsbScanPoll);
                        int? files = await window._owner.UsbScanFilesAsync(ip);
                        if (files is not int count) continue;
                        _lblLibraryStatus.Text = $"Scanning {name}… {count} music files found";
                        steady = count == last ? steady + 1 : 0;
                        last = count;
                        if (steady < UsbScanSteadyPolls) continue;
                        if ((await window._owner.GetUsbDrivesAsync()).FirstOrDefault(d => d.Ip == ip) is { HasDatabase: true }) break;
                    }
                    _lblLibraryStatus.Text = last >= 0 ? $"{name}: {last} music files" : string.Empty;
                }
                finally
                {
                    _usbScanning = false;
                }
                for (int attempt = 0; attempt < UsbServerFindTries; attempt++)
                {
                    await FindLibraryServersAsync(force: true);
                    int index = _cboLibraryServer.Items.OfType<ComboBoxItem>().ToList()
                        .FindIndex(i => i.Tag is MediaServer { UsbPending: false } s && s.UsbDevice == ip);
                    if (index < 0) continue;
                    if (_cboLibraryServer.SelectedIndex == index && SelectedLibraryServer is { } same) await OpenLibraryRootAsync(same);
                    else _cboLibraryServer.SelectedIndex = index;
                    break;
                }
                ShowUsbDriveButton();
            }

            private async Task EjectUsbDriveAsync(string ip)
            {
                if (!await Dialogs.ConfirmAsync(window, $"Eject the USB drive from {window._owner.DeviceNameOf(ip)}? Wait for it to finish before unplugging it.",
                        window._scale)) return;
                if (!await window._owner.EjectUsbAsync(ip))
                {
                    await Dialogs.MessageAsync(window, $"{window._owner.DeviceNameOf(ip)} didn't eject its USB drive.", window._scale);
                    return;
                }
                _lblLibraryStatus.Text = $"Ejected the USB drive from {window._owner.DeviceNameOf(ip)}. It's safe to unplug it.";
                window._owner._mediaServers = window._owner._mediaServers?.Where(s => window._owner.UsbServerDevice(s) != ip).ToList();
                await FindLibraryServersAsync(force: false);
            }
        }
    }
}
