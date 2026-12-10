using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace WiimControl;

[ComImport, Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ITaskbarList3
{
    [PreserveSig] int HrInit();
    [PreserveSig] int AddTab(IntPtr hwnd);
    [PreserveSig] int DeleteTab(IntPtr hwnd);
    [PreserveSig] int ActivateTab(IntPtr hwnd);
    [PreserveSig] int SetActiveAlt(IntPtr hwnd);
    [PreserveSig] int MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
    [PreserveSig] int SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
    [PreserveSig] int SetProgressState(IntPtr hwnd, int flags);
    [PreserveSig] int RegisterTab(IntPtr hwndTab, IntPtr hwndMdi);
    [PreserveSig] int UnregisterTab(IntPtr hwndTab);
    [PreserveSig] int SetTabOrder(IntPtr hwndTab, IntPtr hwndInsertBefore);
    [PreserveSig] int SetTabActive(IntPtr hwndTab, IntPtr hwndMdi, uint flags);
    [PreserveSig] int ThumbBarAddButtons(IntPtr hwnd, uint count, [MarshalAs(UnmanagedType.LPArray)] ThumbButton[] buttons);
    [PreserveSig] int ThumbBarUpdateButtons(IntPtr hwnd, uint count, [MarshalAs(UnmanagedType.LPArray)] ThumbButton[] buttons);
    [PreserveSig] int ThumbBarSetImageList(IntPtr hwnd, IntPtr imageList);
    [PreserveSig] int SetOverlayIcon(IntPtr hwnd, IntPtr icon, [MarshalAs(UnmanagedType.LPWStr)] string description);
    [PreserveSig] int SetThumbnailTooltip(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string tip);
    [PreserveSig] int SetThumbnailClip(IntPtr hwnd, IntPtr clip);
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
struct ThumbButton
{
    public uint Mask;
    public uint Id;
    public uint Bitmap;
    public IntPtr Icon;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Tip;
    public uint Flags;
}

sealed record TaskbarState(bool Visible, bool Playing, bool Enabled, string Tip, Bitmap? Cover);

sealed class TaskbarPlayer
{
    private const uint ButtonPrevious = 1, ButtonPlay = 2, ButtonNext = 3;
    private const uint MaskIcon = 0x2, MaskTip = 0x4, MaskFlags = 0x8;
    private const uint FlagEnabled = 0x0, FlagDisabled = 0x1, FlagHidden = 0x8;
    private const uint WmCommand = 0x0111, ThumbClicked = 0x1800;
    private const uint WmSendIconicThumbnail = 0x0323, WmSendIconicLivePreview = 0x0326;
    private const int ForceIconicRepresentation = 7, HasIconicBitmap = 10;
    private const int IconSize = 32;
    private static readonly Guid TaskbarListClass = new("56FDF344-FD6D-11D0-958A-006097C9A090");
    private static readonly IBrush Backdrop = new SolidColorBrush(Color.FromRgb(24, 24, 24));

    private readonly Window _window;
    private readonly Action<string> _command;
    private readonly Func<TaskbarState> _state;
    private readonly uint _buttonCreated;
    private ITaskbarList3? _taskbar;
    private IntPtr _hwnd;
    private bool _added;
    private bool _iconic;
    private IntPtr _previousIcon, _playIcon, _pauseIcon, _nextIcon;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetIconicThumbnail(IntPtr hwnd, IntPtr bitmap, uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetIconicLivePreviewBitmap(IntPtr hwnd, IntPtr bitmap, IntPtr offset, uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmInvalidateIconicBitmaps(IntPtr hwnd);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateBitmap(int width, int height, uint planes, uint bitCount, IntPtr bits);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconIndirect(ref IconInfo info);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)] public bool IsIcon;
        public int HotspotX;
        public int HotspotY;
        public IntPtr Mask;
        public IntPtr Color;
    }

    public TaskbarPlayer(Window window, Action<string> command, Func<TaskbarState> state)
    {
        _window = window;
        _command = command;
        _state = state;
        _buttonCreated = RegisterWindowMessage("TaskbarButtonCreated");
        window.Opened += (_, _) =>
        {
            if (window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } handle) return;
            _hwnd = handle.Handle;
            Win32Properties.AddWndProcHookCallback(window, WndProc);
        };
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == _buttonCreated)
        {
            _added = false;
            Update();
        }
        else if (msg == WmCommand && ((long)wParam >> 16 & 0xFFFF) == ThumbClicked)
        {
            switch ((uint)((long)wParam & 0xFFFF))
            {
                case ButtonPrevious: _command("prev"); break;
                case ButtonPlay: _command("playpause"); break;
                case ButtonNext: _command("next"); break;
            }
        }
        else if (msg == WmSendIconicThumbnail)
        {
            SendThumbnail((int)((long)lParam >> 16 & 0xFFFF), (int)((long)lParam & 0xFFFF));
            handled = true;
        }
        else if (msg == WmSendIconicLivePreview)
        {
            SendLivePreview();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Update()
    {
        if (!OperatingSystem.IsWindows() || _hwnd == IntPtr.Zero) return;
        var state = _state();
        try
        {
            if (_taskbar == null)
            {
                _taskbar = (ITaskbarList3)Activator.CreateInstance(Type.GetTypeFromCLSID(TaskbarListClass)!)!;
                _taskbar.HrInit();
            }
            EnsureIcons();
            uint flags = !state.Visible ? FlagHidden : state.Enabled ? FlagEnabled : FlagDisabled;
            var buttons = new[]
            {
                Button(ButtonPrevious, _previousIcon, "Previous", flags),
                Button(ButtonPlay, state.Playing ? _pauseIcon : _playIcon, state.Playing ? "Pause" : "Play", flags),
                Button(ButtonNext, _nextIcon, "Next", flags)
            };
            if (!_added) _added = _taskbar.ThumbBarAddButtons(_hwnd, (uint)buttons.Length, buttons) >= 0;
            else _taskbar.ThumbBarUpdateButtons(_hwnd, (uint)buttons.Length, buttons);
            _taskbar.SetThumbnailTooltip(_hwnd, state.Visible ? state.Tip : string.Empty);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { _taskbar = null; }
        SetIconic(state.Visible && state.Cover != null);
        if (_iconic) DwmInvalidateIconicBitmaps(_hwnd);
    }

    private void SetIconic(bool on)
    {
        if (on == _iconic) return;
        _iconic = on;
        int value = on ? 1 : 0;
        DwmSetWindowAttribute(_hwnd, ForceIconicRepresentation, ref value, sizeof(int));
        DwmSetWindowAttribute(_hwnd, HasIconicBitmap, ref value, sizeof(int));
    }

    private static ThumbButton Button(uint id, IntPtr icon, string tip, uint flags) =>
        new() { Mask = MaskIcon | MaskTip | MaskFlags, Id = id, Icon = icon, Tip = tip, Flags = flags };

    private void EnsureIcons()
    {
        if (_playIcon != IntPtr.Zero) return;
        _previousIcon = MakeIcon(Icons.Previous);
        _playIcon = MakeIcon(Icons.Play);
        _pauseIcon = MakeIcon(Icons.Pause);
        _nextIcon = MakeIcon(Icons.Next);
    }

    private static IntPtr MakeIcon(Geometry geometry)
    {
        using var target = new RenderTargetBitmap(new PixelSize(IconSize, IconSize));
        using (var context = target.CreateDrawingContext())
        {
            var bounds = geometry.Bounds;
            double scale = IconSize * 0.8 / Math.Max(bounds.Width, bounds.Height);
            var offset = new Point((IconSize - bounds.Width * scale) / 2 - bounds.X * scale, (IconSize - bounds.Height * scale) / 2 - bounds.Y * scale);
            using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offset.X, offset.Y)))
                context.DrawGeometry(Brushes.White, null, geometry);
        }
        var color = Dib(target, IconSize, IconSize);
        if (color == IntPtr.Zero) return IntPtr.Zero;
        var mask = CreateBitmap(IconSize, IconSize, 1, 1, IntPtr.Zero);
        var info = new IconInfo { IsIcon = true, Mask = mask, Color = color };
        var icon = CreateIconIndirect(ref info);
        DeleteObject(color);
        DeleteObject(mask);
        return icon;
    }

    private static IntPtr Dib(RenderTargetBitmap source, int width, int height)
    {
        var header = new BitmapInfoHeader
        {
            Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(), Width = width, Height = -height, Planes = 1, BitCount = 32
        };
        var dib = CreateDIBSection(IntPtr.Zero, ref header, 0, out var bits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero) return IntPtr.Zero;
        source.CopyPixels(new PixelRect(0, 0, width, height), bits, width * height * 4, width * 4);
        return dib;
    }

    private void SendThumbnail(int maxWidth, int maxHeight)
    {
        if (_state().Cover is not { } cover || maxWidth <= 0 || maxHeight <= 0) return;
        int side = Math.Min(maxWidth, maxHeight);
        using var target = new RenderTargetBitmap(new PixelSize(side, side));
        using (var context = target.CreateDrawingContext())
        {
            context.FillRectangle(Backdrop, new Rect(0, 0, side, side));
            var size = cover.Size;
            double scale = Math.Min(side / size.Width, side / size.Height);
            double w = size.Width * scale, h = size.Height * scale;
            context.DrawImage(cover, new Rect(size), new Rect((side - w) / 2, (side - h) / 2, w, h));
        }
        var dib = Dib(target, side, side);
        if (dib == IntPtr.Zero) return;
        DwmSetIconicThumbnail(_hwnd, dib, 0);
        DeleteObject(dib);
    }

    private void SendLivePreview()
    {
        int width = (int)Math.Max(1, _window.Bounds.Width * _window.RenderScaling);
        int height = (int)Math.Max(1, _window.Bounds.Height * _window.RenderScaling);
        using var target = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96 * _window.RenderScaling, 96 * _window.RenderScaling));
        target.Render(_window);
        var dib = Dib(target, width, height);
        if (dib == IntPtr.Zero) return;
        DwmSetIconicLivePreviewBitmap(_hwnd, dib, IntPtr.Zero, 0);
        DeleteObject(dib);
    }

    public void Dispose()
    {
        foreach (var icon in new[] { _previousIcon, _playIcon, _pauseIcon, _nextIcon })
            if (icon != IntPtr.Zero) DestroyIcon(icon);
    }
}
