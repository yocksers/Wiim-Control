using Avalonia.Controls;
using Avalonia.Layout;

namespace WiimControl;

sealed partial class WiimController
{
    private sealed partial class SettingsWindow
    {
        private sealed partial class LibraryPage
        {
            private const int LibrarySortLimit = 10000, LibrarySortChunk = 500, LibrarySortCached = 6;

            private readonly ComboBox _cboLibraryView = new() { Width = 120, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
            private readonly ComboBox _cboLibrarySort = new() { Width = 150, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
            private readonly Dictionary<string, Task<List<MediaEntry>?>> _librarySorted = new();
            private int _libraryViewsCheck;
            private bool _libraryViewFilling;

            private string CurrentLibraryFolderId =>
                SelectedLibraryServer is { IsRoon: false } ? SortedLibraryId(window._owner.LibrarySortOrder, _libraryPath[^1].Id) : _libraryPath[^1].Id;

            private void BuildLibraryViewControls()
            {
                ToolTip.SetTip(_cboLibraryView, "Show the library by folder, album, artist, genre or track");
                ToolTip.SetTip(_cboLibrarySort, "The order of the list");
                foreach (var (sort, name) in new[] { (LibrarySort.Server, "Server order"), (LibrarySort.AToZ, "A–Z"), (LibrarySort.ZToA, "Z–A") })
                    _cboLibrarySort.Items.Add(ComboItem(sort, name));
                _libraryViewFilling = true;
                _cboLibrarySort.SelectedIndex = (int)window._owner.LibrarySortOrder;
                _libraryViewFilling = false;
                _cboLibrarySort.SelectionChanged += async (_, _) =>
                {
                    if (_libraryViewFilling || (_cboLibrarySort.SelectedItem as ComboBoxItem)?.Tag is not LibrarySort sort) return;
                    if (sort == window._owner.LibrarySortOrder) return;
                    window._owner.LibrarySortOrder = sort;
                    if (SelectedLibraryServer is null || _libraryPath.Count == 0) return;
                    _libraryPlaces.Remove(_libraryPath.Count - 1);
                    await LoadLibraryFolderAsync();
                };
                _cboLibraryView.SelectionChanged += async (_, _) =>
                {
                    if (_libraryViewFilling || (_cboLibraryView.SelectedItem as ComboBoxItem)?.Tag is not LibraryView view) return;
                    if (SelectedLibraryServer is null || _libraryPath.Count == 0 || view == ShownLibraryView) return;
                    if (_libraryPath.Count == 1) SaveLibraryPlace(1, null);
                    _libraryPath.RemoveRange(1, _libraryPath.Count - 1);
                    if (view != LibraryView.Folders) _libraryPath.Add((LibraryViewId(view), LibraryViewName(view)));
                    await LoadLibraryFolderAsync();
                };
            }

            private LibraryView ShownLibraryView =>
                _libraryPath.Count > 1 && LibraryViewOf(_libraryPath[1].Id) is { } view ? view : LibraryView.Folders;

            private async Task ShowLibraryViewsAsync(MediaServer server)
            {
                int check = ++_libraryViewsCheck;
                _cboLibrarySort.IsVisible = !server.IsRoon;
                _cboLibraryView.IsVisible = false;
                var views = await window._owner.LibraryViewsAsync(server);
                if (check != _libraryViewsCheck) return;
                _libraryViewFilling = true;
                try
                {
                    _cboLibraryView.Items.Clear();
                    foreach (var view in views) _cboLibraryView.Items.Add(ComboItem(view, LibraryViewName(view)));
                }
                finally { _libraryViewFilling = false; }
                _cboLibraryView.IsVisible = views.Count > 1;
                SyncLibraryView();
            }

            private void HideLibraryViews()
            {
                _libraryViewsCheck++;
                _cboLibraryView.IsVisible = _cboLibrarySort.IsVisible = false;
            }

            private void SyncLibraryView()
            {
                var shown = ShownLibraryView;
                _libraryViewFilling = true;
                try
                {
                    _cboLibraryView.SelectedItem = _cboLibraryView.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is LibraryView v && v == shown);
                }
                finally { _libraryViewFilling = false; }
            }

            private async Task<BrowsePage?> SortedLibraryPageAsync(MediaServer server, LibrarySort sort, string id, int start, int count, bool fresh)
            {
                string key = $"{server.Udn}\n{sort}\n{id}";
                if (fresh || !_librarySorted.TryGetValue(key, out var task))
                {
                    if (_librarySorted.Count >= LibrarySortCached) _librarySorted.Clear();
                    _librarySorted[key] = task = LoadSortedLibraryAsync(server, sort, id, fresh);
                }
                var all = await task;
                if (all == null)
                {
                    if (_librarySorted.TryGetValue(key, out var current) && current == task) _librarySorted.Remove(key);
                    return null;
                }
                return new BrowsePage(all.Skip(start).Take(count).ToList(), all.Count);
            }

            private async Task<List<MediaEntry>?> LoadSortedLibraryAsync(MediaServer server, LibrarySort sort, string id, bool fresh)
            {
                var all = new List<MediaEntry>();
                while (all.Count < LibrarySortLimit)
                {
                    var page = await BrowseLibraryAsync(server, id, all.Count, Math.Min(LibrarySortChunk, LibrarySortLimit - all.Count), fresh && all.Count == 0);
                    if (page == null)
                    {
                        if (all.Count == 0) return null;
                        break;
                    }
                    all.AddRange(page.Entries);
                    if (page.Entries.Count == 0 || all.Count >= page.Total) break;
                    if (SelectedLibraryServer?.Udn == server.Udn && _libraryPath.Count > 0 && _libraryPath[^1].Id == id)
                        _lblLibraryStatus.Text = $"Loading… {all.Count:N0} of {Math.Min(page.Total, LibrarySortLimit):N0}";
                }
                return SortLibraryEntries(all.DistinctBy(e => e.Id), sort, IsLibrarySearch(id));
            }
        }
    }
}
