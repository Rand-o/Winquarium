using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace AquariumSaver;

internal static class Native
{
    [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", CallingConvention = CallingConvention.Winapi)] public static extern nint GetWindowLongPtr(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", CallingConvention = CallingConvention.Winapi)] public static extern nint SetWindowLongPtr(IntPtr hWnd, int nIndex, nint dwNewLong);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight, IntPtr hdcSrc, int nXSrc, int nYSrc, uint dwRop);

    [DllImport("dwmapi.dll")] public static extern int DwmFlush();
    [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint uPeriod);
    [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint uPeriod);

    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    public const uint WS_CHILD = 0x40000000U, WS_VISIBLE = 0x10000000U;
    public const uint WM_DISPLAYCHANGE = 0x007E;
    public const uint WM_APP_RENDER = 0x8001;
    public const uint SRCCOPY = 0x00CC0020U;
    public const uint DIB_RGB_COLORS = 0;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; public int Width => Right - Left; public int Height => Bottom - Top; }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }
}

/// <summary>
/// A Win32 top-down 32bpp DIB section wrapped with both a native GDI HDC (for
/// zero-overhead hardware-accelerated BitBlt) and a GDI+ Bitmap/Graphics pointing
/// directly at the same pixel memory (for alpha-blended sprite rendering).
/// </summary>
internal sealed class DibSurface : IDisposable
{
    public int Width { get; }
    public int Height { get; }
    public IntPtr Hdc { get; private set; }
    public Bitmap Bitmap { get; }
    public Graphics Graphics { get; }

    private IntPtr _hBitmap;
    private IntPtr _oldBitmap;
    private bool _disposed;

    public DibSurface(int width, int height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);

        Hdc = Native.CreateCompatibleDC(IntPtr.Zero);
        if (Hdc == IntPtr.Zero)
            throw new InvalidOperationException("CreateCompatibleDC failed.");

        var bmi = new Native.BITMAPINFO
        {
            bmiHeader = new Native.BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
                biWidth = Width,
                biHeight = -Height, // negative = top-down DIB matching GDI+ scanline order
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0, // BI_RGB
            }
        };

        _hBitmap = Native.CreateDIBSection(Hdc, ref bmi, Native.DIB_RGB_COLORS, out IntPtr bits, IntPtr.Zero, 0);
        if (_hBitmap == IntPtr.Zero || bits == IntPtr.Zero)
        {
            Native.DeleteDC(Hdc);
            Hdc = IntPtr.Zero;
            throw new InvalidOperationException("CreateDIBSection failed.");
        }

        _oldBitmap = Native.SelectObject(Hdc, _hBitmap);
        Bitmap = new Bitmap(Width, Height, Width * 4, PixelFormat.Format32bppPArgb, bits);
        Graphics = Graphics.FromImage(Bitmap);
        Graphics.CompositingMode = CompositingMode.SourceOver;
        Graphics.CompositingQuality = CompositingQuality.HighSpeed;
        Graphics.InterpolationMode = InterpolationMode.Bilinear;
        Graphics.PixelOffsetMode = PixelOffsetMode.Half;
        Graphics.SmoothingMode = SmoothingMode.None;
    }

    public void BlitFrom(DibSurface source, int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        Native.BitBlt(Hdc, x, y, width, height, source.Hdc, x, y, Native.SRCCOPY);
    }

    public void BlitTo(IntPtr targetHdc, int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        Native.BitBlt(targetHdc, x, y, width, height, Hdc, x, y, Native.SRCCOPY);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        Graphics.Dispose();
        Bitmap.Dispose();

        if (Hdc != IntPtr.Zero)
        {
            if (_oldBitmap != IntPtr.Zero)
            {
                Native.SelectObject(Hdc, _oldBitmap);
                _oldBitmap = IntPtr.Zero;
            }
            if (_hBitmap != IntPtr.Zero)
            {
                Native.DeleteObject(_hBitmap);
                _hBitmap = IntPtr.Zero;
            }
            Native.DeleteDC(Hdc);
            Hdc = IntPtr.Zero;
        }
    }
}
