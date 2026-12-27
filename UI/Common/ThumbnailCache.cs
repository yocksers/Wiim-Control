using Avalonia.Media.Imaging;

namespace WiimControl;

sealed class ThumbnailCache(long maxBytes)
{
    private sealed class Entry(string key, Bitmap bitmap, long bytes)
    {
        public string Key { get; } = key;
        public Bitmap Bitmap { get; } = bitmap;
        public long Bytes { get; } = bytes;
        public int Users { get; set; }
        public LinkedListNode<Entry>? Node { get; set; }
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<Entry> _order = new();
    private readonly object _lock = new();
    private long _bytes;
    private DateTime _lastUsed = DateTime.UtcNow;

    public long MaxBytes { get; } = maxBytes;

    public long Bytes
    {
        get { lock (_lock) return _bytes; }
    }

    public int Count
    {
        get { lock (_lock) return _entries.Count; }
    }

    public static string Key(string url, int width) => $"{width}|{url}";

    private static long SizeOf(Bitmap bitmap) => (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4;

    public Bitmap? Rent(string key)
    {
        lock (_lock)
        {
            _lastUsed = DateTime.UtcNow;
            if (!_entries.TryGetValue(key, out var entry)) return null;
            entry.Users++;
            Touch(entry);
            return entry.Bitmap;
        }
    }

    public Bitmap Store(string key, Bitmap bitmap)
    {
        Bitmap? duplicate = null;
        Bitmap kept;
        lock (_lock)
        {
            _lastUsed = DateTime.UtcNow;
            if (_entries.TryGetValue(key, out var existing))
            {
                existing.Users++;
                Touch(existing);
                duplicate = ReferenceEquals(existing.Bitmap, bitmap) ? null : bitmap;
                kept = existing.Bitmap;
            }
            else
            {
                var entry = new Entry(key, bitmap, SizeOf(bitmap)) { Users = 1 };
                entry.Node = _order.AddFirst(entry);
                _entries[key] = entry;
                _bytes += entry.Bytes;
                kept = bitmap;
            }
        }
        duplicate?.Dispose();
        Trim();
        return kept;
    }

    public void Release(string key)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out var entry) && entry.Users > 0) entry.Users--;
        }
        Trim();
    }

    private void Touch(Entry entry)
    {
        if (entry.Node == null) return;
        _order.Remove(entry.Node);
        _order.AddFirst(entry.Node);
    }

    private void Trim()
    {
        var dropped = new List<Bitmap>();
        lock (_lock)
        {
            var node = _order.Last;
            while (_bytes > MaxBytes && node != null)
            {
                var previous = node.Previous;
                if (node.Value.Users == 0) dropped.Add(Remove(node.Value));
                node = previous;
            }
        }
        foreach (var bitmap in dropped) bitmap.Dispose();
    }

    private Bitmap Remove(Entry entry)
    {
        if (entry.Node != null) _order.Remove(entry.Node);
        entry.Node = null;
        _entries.Remove(entry.Key);
        _bytes -= entry.Bytes;
        return entry.Bitmap;
    }

    public void DropUnusedIfIdle(TimeSpan idle)
    {
        var dropped = new List<Bitmap>();
        lock (_lock)
        {
            if (DateTime.UtcNow - _lastUsed < idle) return;
            foreach (var entry in _entries.Values.Where(e => e.Users == 0).ToList()) dropped.Add(Remove(entry));
        }
        foreach (var bitmap in dropped) bitmap.Dispose();
    }

    public void Clear()
    {
        List<Bitmap> dropped;
        lock (_lock)
        {
            dropped = [.. _entries.Values.Select(e => e.Bitmap)];
            _entries.Clear();
            _order.Clear();
            _bytes = 0;
        }
        foreach (var bitmap in dropped) bitmap.Dispose();
    }
}
