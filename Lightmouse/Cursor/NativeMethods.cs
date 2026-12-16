using System.Runtime.InteropServices;

namespace Lightmouse.Cursor;

/// <summary>The few Win32 calls Lightmouse needs: making a cursor from pixels, and reading and setting the cursor.</summary>
internal static unsafe partial class NativeMethods
{
    public const uint DibRgbColors = 0;

    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct IconInfo
    {
        public int IsIcon; // BOOL: 0 = cursor
        public int HotspotX;
        public int HotspotY;
        public nint MaskBitmap;
        public nint ColorBitmap;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height; // negative: rows top to bottom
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
    public struct Bitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public nint Bits;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial nint CreateIconIndirect(in IconInfo info);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyIcon(nint icon);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetIconInfo(nint icon, out IconInfo info);

    [StructLayout(LayoutKind.Sequential)]
    public struct CursorInfo
    {
        public uint Size;
        public uint Flags; // CursorShowing, CursorSuppressed
        public nint Cursor;
        public Point ScreenPosition;
    }

    public const uint CursorShowing = 0x1;
    public const uint CursorSuppressed = 0x2;

    [LibraryImport("user32.dll")]
    public static partial nint SetCursor(nint cursor);

    [LibraryImport("user32.dll", EntryPoint = "GetCursor")]
    private static partial nint GetCursorRaw();

    /// <summary>
    /// The cursor this thread set (the game window's, whether or not the mouse is over it), as its low 32 bits
    /// (<see cref="CursorHandle.Of"/>): Windows returns it sign-extended.
    /// </summary>
    public static nint GetCursor() => CursorHandle.Of(GetCursorRaw());

    /// <summary>The cursor Windows is showing, whichever window it belongs to, and whether it shows at all.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorInfo(ref CursorInfo info);

    /// <summary>IDC_ARROW: Windows' own arrow, which the game shows with "Hardware Cursor: OS Standard".</summary>
    public const int IdcArrow = 32512;

    public const int GclpHCursor = -12;

    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")]
    public static partial nint LoadCursor(nint instance, nint name);

    [LibraryImport("user32.dll", EntryPoint = "GetClassLongPtrW")]
    public static partial nint GetClassLongPtr(nint window, int index);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out Point point);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ScreenToClient(nint window, ref Point point);

    /// <summary>The window the user is working in (keyboard focus), or 0.</summary>
    [LibraryImport("user32.dll")]
    public static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    public static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    public static partial int ReleaseDC(nint window, nint dc);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    public static partial nint CreateDIBSection(nint dc, in BitmapInfoHeader info, uint usage, out nint bits, nint section, uint offset);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    public static partial nint CreateBitmap(int width, int height, uint planes, uint bitCount, byte* bits);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteObject(nint obj);

    [LibraryImport("gdi32.dll", EntryPoint = "GetObjectW")]
    public static partial int GetObject(nint obj, int size, out Bitmap bitmap);

    [LibraryImport("gdi32.dll")]
    public static partial int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte* bits, ref BitmapInfoHeader info, uint usage);
}
