using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace WiimControl;

sealed class GStreamerLocalPlayer : ILocalPlayer
{
    private const string Gst = "libgstreamer-1.0.so.0";
    private const string GObject = "libgobject-2.0.so.0";
    private const string GLib = "libglib-2.0.so.0";
    private const int StateNull = 1, StatePaused = 3, StatePlaying = 4;
    private const int StateReached = 1;
    private const int FormatTime = 3;
    private const int SeekFlush = 1, SeekKeyUnit = 4;
    private const int MessageEos = 1, MessageError = 2, MessageStreamStart = 1 << 28;
    private const int MessageTypeOffset = 64;
    private const nuint TypeBoolean = 5 << 2, TypeDouble = 15 << 2, TypeString = 16 << 2;
    private const long NanosPerTick = 100;

    [StructLayout(LayoutKind.Sequential)]
    private struct GValue
    {
        public nuint Type;
        public long Data0, Data1;
    }

    [DllImport(Gst)] private static extern int gst_init_check(nint argc, nint argv, out nint error);
    [DllImport(Gst)] private static extern nint gst_element_factory_make([MarshalAs(UnmanagedType.LPUTF8Str)] string factory, nint name);
    [DllImport(Gst)] private static extern nint gst_element_factory_find([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Gst)] private static extern int gst_element_set_state(nint element, int state);
    [DllImport(Gst)] private static extern int gst_element_get_state(nint element, nint state, nint pending, ulong timeout);
    [DllImport(Gst)] private static extern int gst_element_query_position(nint element, int format, out long position);
    [DllImport(Gst)] private static extern int gst_element_query_duration(nint element, int format, out long duration);
    [DllImport(Gst)] private static extern int gst_element_seek_simple(nint element, int format, int flags, long position);
    [DllImport(Gst)] private static extern nint gst_element_get_bus(nint element);
    [DllImport(Gst)] private static extern nint gst_bus_pop_filtered(nint bus, int types);
    [DllImport(Gst)] private static extern void gst_message_parse_error(nint message, out nint error, out nint debug);
    [DllImport(Gst)] private static extern void gst_mini_object_unref(nint message);
    [DllImport(Gst)] private static extern void gst_object_unref(nint element);
    [DllImport(GObject)] private static extern nint g_value_init(ref GValue value, nuint type);
    [DllImport(GObject)] private static extern void g_value_set_string(ref GValue value, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(GObject)] private static extern void g_value_set_double(ref GValue value, double number);
    [DllImport(GObject)] private static extern void g_value_set_boolean(ref GValue value, int flag);
    [DllImport(GObject)] private static extern void g_value_unset(ref GValue value);
    [DllImport(GObject)] private static extern void g_object_set_property(nint target, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, ref GValue value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SignalHandler(nint sender, nint data);
    [DllImport(GObject)] private static extern nuint g_signal_connect_data(nint instance, [MarshalAs(UnmanagedType.LPUTF8Str)] string signal, SignalHandler handler,
        nint data, nint destroy, int flags);
    [DllImport(GLib)] private static extern void g_error_free(nint error);
    [DllImport(GLib)] private static extern void g_free(nint memory);

    private static bool _initialized;
    private readonly nint _playbin;
    private readonly nint _bus;
    private readonly DispatcherTimer _poll = new(DispatcherPriority.Background, Dispatcher.UIThread) { Interval = TimeSpan.FromMilliseconds(250) };
    private bool _open;
    private bool _playing;
    private string? _tempFile;
    private readonly object _gate = new();
    private readonly SignalHandler _nearlyFinished;
    private (LocalNextTrack Track, string Uri, string? File)? _next;
    private (LocalNextTrack Track, string Uri, string? File)? _handedOver;
    private bool _handedOverUnwanted;
    private int _ownStarts;
    private string _uri = string.Empty;
    private TimeSpan? _waitingSeek;
    private double _volume = 1;
    private bool _muted;

    public event Action? Ended;
    public event Action<string>? Failed;
    public event Action? StateChanged;
    public event Action<LocalNextTrack>? Advanced;

    internal static bool Available()
    {
        try
        {
            if (!Initialize()) return false;
            nint factory = gst_element_factory_find("playbin");
            if (factory == 0) return false;
            gst_object_unref(factory);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    private static bool Initialize()
    {
        if (_initialized) return true;
        if (gst_init_check(0, 0, out nint error) == 0)
        {
            if (error != 0) g_error_free(error);
            return false;
        }
        _initialized = true;
        return true;
    }

    public GStreamerLocalPlayer()
    {
        if (!Initialize()) throw new InvalidOperationException("GStreamer couldn't start.");
        _playbin = gst_element_factory_make("playbin", 0);
        if (_playbin == 0) throw new InvalidOperationException("GStreamer's playbin isn't installed.");
        _bus = gst_element_get_bus(_playbin);
        _nearlyFinished = (_, _) => HandOver();
        g_signal_connect_data(_playbin, "about-to-finish", _nearlyFinished, 0, 0, 0);
        _poll.Tick += (_, _) => Poll();
    }

    public bool Playing => _open && _playing;

    public TimeSpan Position => _waitingSeek ??
        (_open && gst_element_query_position(_playbin, FormatTime, out long position) != 0 && position >= 0 ? TimeSpan.FromTicks(position / NanosPerTick) : TimeSpan.Zero);

    public TimeSpan Duration =>
        _open && gst_element_query_duration(_playbin, FormatTime, out long duration) != 0 && duration > 0 ? TimeSpan.FromTicks(duration / NanosPerTick) : TimeSpan.Zero;

    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 1);
            var gvalue = new GValue();
            g_value_init(ref gvalue, TypeDouble);
            g_value_set_double(ref gvalue, _volume);
            g_object_set_property(_playbin, "volume", ref gvalue);
            g_value_unset(ref gvalue);
        }
    }

    public bool Muted
    {
        get => _muted;
        set
        {
            _muted = value;
            var gvalue = new GValue();
            g_value_init(ref gvalue, TypeBoolean);
            g_value_set_boolean(ref gvalue, value ? 1 : 0);
            g_object_set_property(_playbin, "mute", ref gvalue);
            g_value_unset(ref gvalue);
        }
    }

    public void Open(Uri url) => OpenUri(url.AbsoluteUri, null);

    public void Open(Stream stream, string contentType)
    {
        string path = LocalTempFile.Write(stream, contentType);
        OpenUri(new Uri(path).AbsoluteUri, path);
    }

    private void OpenUri(string uri, string? tempFile)
    {
        gst_element_set_state(_playbin, StateNull);
        DrainBus();
        ForgetNext();
        LocalTempFile.Delete(_tempFile);
        _tempFile = tempFile;
        _uri = uri;
        _waitingSeek = null;
        _open = true;
        _playing = false;
        LoadUri();
        _poll.Start();
    }

    private void LoadUri()
    {
        _ownStarts = 1;
        SetUri(_uri);
        (Volume, Muted) = (_volume, _muted);
        gst_element_set_state(_playbin, StatePaused);
    }

    private void SetUri(string uri)
    {
        var gvalue = new GValue();
        g_value_init(ref gvalue, TypeString);
        g_value_set_string(ref gvalue, uri);
        g_object_set_property(_playbin, "uri", ref gvalue);
        g_value_unset(ref gvalue);
    }

    public void SetNext(LocalNextTrack? next)
    {
        string? file = next is { Url: null } ? LocalTempFile.Write(new MemoryStream(next.Data ?? [], writable: false), next.ContentType) : null;
        lock (_gate)
        {
            LocalTempFile.Delete(_next?.File);
            _next = null;
            _handedOverUnwanted = _handedOver != null;
            if (next != null) _next = (next, next.Url?.AbsoluteUri ?? new Uri(file!).AbsoluteUri, file);
        }
    }

    private void HandOver()
    {
        lock (_gate)
        {
            if (_next is not { } next) return;
            _handedOver = next;
            _next = null;
            SetUri(next.Uri);
        }
    }

    private void ForgetNext()
    {
        lock (_gate)
        {
            LocalTempFile.Delete(_next?.File);
            LocalTempFile.Delete(_handedOver?.File);
            _next = _handedOver = null;
            _handedOverUnwanted = false;
        }
    }

    private void NextStarted()
    {
        (LocalNextTrack Track, string Uri, string? File) arrived;
        bool unwanted;
        lock (_gate)
        {
            if (_handedOver is not { } next) return;
            (arrived, unwanted) = (next, _handedOverUnwanted);
            _handedOver = null;
            _handedOverUnwanted = false;
        }
        LocalTempFile.Delete(_tempFile);
        _tempFile = arrived.File;
        _uri = arrived.Uri;
        if (unwanted) Ended?.Invoke();
        else Advanced?.Invoke(arrived.Track);
    }

    public void Play()
    {
        if (!_open) return;
        if (_waitingSeek == null) gst_element_set_state(_playbin, StatePlaying);
        _playing = true;
        StateChanged?.Invoke();
    }

    public void Pause()
    {
        if (!_open) return;
        gst_element_set_state(_playbin, StatePaused);
        _playing = false;
        StateChanged?.Invoke();
    }

    public void Stop()
    {
        gst_element_set_state(_playbin, StateNull);
        DrainBus();
        ForgetNext();
        _waitingSeek = null;
        _open = _playing = false;
        _poll.Stop();
        LocalTempFile.Delete(_tempFile);
        _tempFile = null;
        StateChanged?.Invoke();
    }

    public void Seek(TimeSpan position)
    {
        if (!_open) return;
        Poll();
        if (!_open) return;
        if (_waitingSeek != null || TakeBackNext()) _waitingSeek = position;
        else SeekNow(position);
    }

    private void SeekNow(TimeSpan position) =>
        gst_element_seek_simple(_playbin, FormatTime, SeekFlush | SeekKeyUnit, position.Ticks * NanosPerTick);

    private bool TakeBackNext()
    {
        lock (_gate) if (_handedOver == null) return false;
        gst_element_set_state(_playbin, StateNull);
        DrainBus();
        lock (_gate)
        {
            if (_handedOverUnwanted) LocalTempFile.Delete(_handedOver?.File);
            else _next = _handedOver;
            _handedOver = null;
            _handedOverUnwanted = false;
        }
        LoadUri();
        return true;
    }

    private void FinishSeek()
    {
        if (_waitingSeek is not { } position || gst_element_get_state(_playbin, 0, 0, 0) != StateReached) return;
        _waitingSeek = null;
        SeekNow(position);
        if (_playing) gst_element_set_state(_playbin, StatePlaying);
    }

    private void DrainBus()
    {
        nint message;
        while ((message = gst_bus_pop_filtered(_bus, MessageEos | MessageError | MessageStreamStart)) != 0) gst_mini_object_unref(message);
    }

    private void Poll()
    {
        nint message;
        while (_open && (message = gst_bus_pop_filtered(_bus, MessageEos | MessageError | MessageStreamStart)) != 0)
        {
            int type = Marshal.ReadInt32(message, MessageTypeOffset);
            string? problem = type == MessageError ? ReadProblem(message) : null;
            gst_mini_object_unref(message);
            if (problem != null) PlaybackFailed(problem);
            else if (type == MessageEos)
            {
                _playing = false;
                Ended?.Invoke();
            }
            else if (_ownStarts > 0) _ownStarts--;
            else NextStarted();
        }
        if (_open) FinishSeek();
    }

    private static string ReadProblem(nint message)
    {
        string text = "GStreamer couldn't play it";
        gst_message_parse_error(message, out nint error, out nint debug);
        if (error != 0)
        {
            if (Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(error, 8)) is { Length: > 0 } details) text = details;
            g_error_free(error);
        }
        if (debug != 0) g_free(debug);
        return text;
    }

    private void PlaybackFailed(string text)
    {
        gst_element_set_state(_playbin, StateNull);
        _open = _playing = false;
        _poll.Stop();
        bool nextFailed;
        lock (_gate) nextFailed = _handedOver != null;
        ForgetNext();
        if (nextFailed) Ended?.Invoke();
        else Failed?.Invoke(text);
    }

    public void Dispose()
    {
        _poll.Stop();
        gst_element_set_state(_playbin, StateNull);
        if (_bus != 0) gst_object_unref(_bus);
        gst_object_unref(_playbin);
        ForgetNext();
        LocalTempFile.Delete(_tempFile);
    }
}
