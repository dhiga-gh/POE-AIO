using System.Runtime.InteropServices;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App.Game;

/// <summary>
/// Parts of the screen as brightness, taken with BitBlt (the Waystone page's read, PageHands, and the overlay's looks, WaystoneTabWatcher). It keeps its
/// memory between looks, so looking several times a second makes no garbage: the picture given is overwritten by the next one taken.
/// One thread at a time. The places are real screen dots, so the thread that calls must count those (PerMonitorThread).
/// </summary>
sealed class ScreenGrab : IDisposable
{
    readonly IntPtr _memory = CreateCompatibleDC(IntPtr.Zero);
    IntPtr _bitmap, _bits, _old;
    int _width, _height;
    byte[] _raw = [];

    /// <summary>Makes the calling thread count real screen dots (per monitor), whatever the app's own setting.</summary>
    public static void PerMonitorThread() => SetThreadDpiAwarenessContext(new IntPtr(-4));

    /// <summary>A part of the screen; a picture of no size when Windows does not give it.</summary>
    public GrayImage Take(int left, int top, int width, int height)
    {
        var none = new GrayImage([], 0, 0);
        if (width <= 0 || height <= 0 || _memory == IntPtr.Zero) return none;
        if (_bitmap == IntPtr.Zero || _width != width || _height != height)
        {
            Drop();
            var info = new BITMAPINFO { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 }; // top row first
            _bitmap = CreateDIBSection(_memory, ref info, 0, out _bits, IntPtr.Zero, 0);
            if (_bitmap == IntPtr.Zero) return none;
            _old = SelectObject(_memory, _bitmap);
            (_width, _height) = (width, height);
        }
        var screen = GetDC(IntPtr.Zero);
        try
        {
            if (!BitBlt(_memory, 0, 0, width, height, screen, left, top, SrcCopy)) return none;
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }
        GdiFlush();
        if (_raw.Length != width * height * 4) _raw = new byte[width * height * 4];
        Marshal.Copy(_bits, _raw, 0, _raw.Length);
        if (_gray.Length != width * height) _gray = new byte[width * height];
        var (raw, gray) = (_raw, _gray);
        for (int i = 0, o = 0; i < gray.Length; i++, o += 4) gray[i] = (byte)((raw[o] * 29 + raw[o + 1] * 150 + raw[o + 2] * 77) >> 8);
        return new GrayImage(gray, width, height);
    }

    byte[] _gray = [];

    void Drop()
    {
        if (_bitmap == IntPtr.Zero) return;
        SelectObject(_memory, _old);
        DeleteObject(_bitmap);
        _bitmap = IntPtr.Zero;
    }

    public void Dispose()
    {
        Drop();
        DeleteDC(_memory);
    }

    const uint SrcCopy = 0x00CC0020;

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFO
    {
        public uint Size; public int Width, Height; public ushort Planes, BitCount;
        public uint Compression, SizeImage; public int XPelsPerMeter, YPelsPerMeter; public uint ClrUsed, ClrImportant, Colors;
    }

    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fromX, int fromY, uint rop);
}
