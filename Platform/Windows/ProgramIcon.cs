using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace WiimControl;

[SupportedOSPlatform("windows")]
static class ProgramIcon
{
    private const int Size = 64;
    private const int PixelBytes = 4;
    private const double Dpi = 96;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIconsW(string file, int index, int width, int height, out IntPtr icon, IntPtr id, uint count, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr item);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BitmapHeader header, uint usage);

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public int HotspotX;
        public int HotspotY;
        public IntPtr Mask;
        public IntPtr Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short Bits;
        public int Compression;
        public int ImageBytes;
        public int PixelsPerMeterX;
        public int PixelsPerMeterY;
        public int Colors;
        public int ImportantColors;
        public int FirstColor;
    }

    internal static Bitmap? Read(string file)
    {
        if (PrivateExtractIconsW(file, 0, Size, Size, out IntPtr icon, IntPtr.Zero, 1, 0) is 0 or uint.MaxValue || icon == IntPtr.Zero) return null;
        try
        {
            if (!GetIconInfo(icon, out var info)) return null;
            try { return info.Color == IntPtr.Zero ? null : Copy(info.Color); }
            finally
            {
                if (info.Color != IntPtr.Zero) DeleteObject(info.Color);
                if (info.Mask != IntPtr.Zero) DeleteObject(info.Mask);
            }
        }
        finally { DestroyIcon(icon); }
    }

    private static Bitmap? Copy(IntPtr color)
    {
        var pixels = new byte[Size * Size * PixelBytes];
        var header = new BitmapHeader { Size = Marshal.OffsetOf<BitmapHeader>(nameof(BitmapHeader.FirstColor)).ToInt32(), Width = Size, Height = -Size, Planes = 1, Bits = PixelBytes * 8 };
        IntPtr dc = GetDC(IntPtr.Zero);
        try { if (GetDIBits(dc, color, 0, Size, pixels, ref header, 0) == 0) return null; }
        finally { ReleaseDC(IntPtr.Zero, dc); }
        if (!HasAlpha(pixels))
            for (int i = PixelBytes - 1; i < pixels.Length; i += PixelBytes) pixels[i] = byte.MaxValue;
        var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Unpremul, pinned.AddrOfPinnedObject(), new PixelSize(Size, Size), new Vector(Dpi, Dpi), Size * PixelBytes);
        }
        finally { pinned.Free(); }
    }

    private static bool HasAlpha(byte[] pixels)
    {
        for (int i = PixelBytes - 1; i < pixels.Length; i += PixelBytes)
            if (pixels[i] != 0) return true;
        return false;
    }
}
