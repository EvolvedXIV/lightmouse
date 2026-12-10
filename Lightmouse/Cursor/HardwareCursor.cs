using System;
using System.Runtime.InteropServices;
using static Lightmouse.Cursor.NativeMethods;

namespace Lightmouse.Cursor;

/// <summary>What a cursor image holds: its bitmap size, the box of its visible pixels and its hotspot.</summary>
public readonly record struct CursorMeasure(int Width, int Height, int VisibleWidth, int VisibleHeight, int HotspotX,
                                            int HotspotY, bool HasAlpha);

/// <summary>Windows cursors from <see cref="CursorImage"/>s, and measuring existing ones.</summary>
internal static unsafe class HardwareCursor
{
    /// <summary>A Windows cursor (HCURSOR) showing the image, or 0. Free it with <see cref="Destroy"/>.</summary>
    public static nint Create(CursorImage image)
    {
        var header = new BitmapInfoHeader
        {
            Size = (uint)sizeof(BitmapInfoHeader),
            Width = image.Width,
            Height = -image.Height,
            Planes = 1,
            BitCount = 32,
        };

        var color = CreateDIBSection(0, in header, DibRgbColors, out var bits, 0, 0);
        if (color == 0 || bits == 0) {
            Service.Log.Error($"CreateDIBSection failed ({Marshal.GetLastPInvokeError()})");
            return 0;
        }

        // The AND mask is all zeros: with a 32-bit colour bitmap Windows takes transparency from its alpha channel.
        var maskStride = (image.Width + 15) / 16 * 2;
        var maskBytes = new byte[maskStride * image.Height];
        nint mask;
        fixed (byte* m = maskBytes) {
            mask = CreateBitmap(image.Width, image.Height, 1, 1, m);
        }

        try {
            Marshal.Copy(image.Bgra, 0, bits, image.Bgra.Length);
            var info = new IconInfo
            {
                IsIcon = 0,
                HotspotX = image.HotspotX,
                HotspotY = image.HotspotY,
                MaskBitmap = mask,
                ColorBitmap = color,
            };
            var cursor = CursorHandle.Of(CreateIconIndirect(in info));
            if (cursor == 0) {
                Service.Log.Error($"CreateIconIndirect failed ({Marshal.GetLastPInvokeError()})");
            }

            return cursor;
        }
        finally {
            // CreateIconIndirect copied the bitmaps.
            DeleteObject(color);
            if (mask != 0) {
                DeleteObject(mask);
            }
        }
    }

    public static void Destroy(nint cursor)
    {
        if (cursor != 0) {
            DestroyIcon(cursor);
        }
    }

    /// <summary>The size of a cursor's bitmap and of its visible part, or null if it can't be read.</summary>
    public static CursorMeasure? Measure(nint cursor)
    {
        if (cursor == 0 || !GetIconInfo(cursor, out var info)) {
            return null;
        }

        var dc = GetDC(0);
        try {
            // A monochrome cursor has no colour bitmap; its mask is twice as tall: AND mask on top, XOR mask below.
            var monochrome = info.ColorBitmap == 0;
            var mask = Read(dc, info.MaskBitmap);
            if (mask is null) {
                return null;
            }

            var width = mask.Value.Width;
            var height = monochrome ? mask.Value.Height / 2 : mask.Value.Height;
            var color = monochrome ? null : Read(dc, info.ColorBitmap);
            var hasAlpha = false;
            if (color is { } c) {
                for (var i = 3; i < c.Pixels.Length; i += 4) {
                    if (c.Pixels[i] != 0) {
                        hasAlpha = true;
                        break;
                    }
                }
            }

            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
            for (var y = 0; y < height; y++) {
                for (var x = 0; x < width; x++) {
                    bool visible;
                    var m = (y * width + x) * 4;
                    if (hasAlpha) {
                        visible = color!.Value.Pixels[(y * width + x) * 4 + 3] != 0;
                    }
                    else if (monochrome) {
                        var xor = ((height + y) * width + x) * 4;
                        visible = mask.Value.Pixels[m] == 0 || mask.Value.Pixels[xor] != 0;
                    }
                    else {
                        visible = mask.Value.Pixels[m] == 0;
                    }

                    if (visible) {
                        minX = Math.Min(minX, x);
                        minY = Math.Min(minY, y);
                        maxX = Math.Max(maxX, x);
                        maxY = Math.Max(maxY, y);
                    }
                }
            }

            return maxX < 0
                ? new CursorMeasure(width, height, 0, 0, info.HotspotX, info.HotspotY, hasAlpha)
                : new CursorMeasure(width, height, maxX - minX + 1, maxY - minY + 1, info.HotspotX, info.HotspotY, hasAlpha);
        }
        finally {
            ReleaseDC(0, dc);
            if (info.ColorBitmap != 0) {
                DeleteObject(info.ColorBitmap);
            }

            if (info.MaskBitmap != 0) {
                DeleteObject(info.MaskBitmap);
            }
        }
    }

    /// <summary>A cursor's image as BGRA with straight alpha, and its hotspot; null if it can't be read.</summary>
    public static CursorImage? ReadImage(nint cursor)
    {
        if (cursor == 0 || !GetIconInfo(cursor, out var info)) {
            return null;
        }

        var dc = GetDC(0);
        try {
            var monochrome = info.ColorBitmap == 0;
            var mask = Read(dc, info.MaskBitmap);
            if (mask is null) {
                return null;
            }

            var width = mask.Value.Width;
            var height = monochrome ? mask.Value.Height / 2 : mask.Value.Height;
            var color = monochrome ? null : Read(dc, info.ColorBitmap);
            if (!monochrome && (color is null || color.Value.Width != width || color.Value.Height != height)) {
                return null;
            }

            var hasAlpha = false;
            if (color is { } c) {
                for (var i = 3; i < c.Pixels.Length; i += 4) {
                    if (c.Pixels[i] != 0) {
                        hasAlpha = true;
                        break;
                    }
                }
            }

            var bgra = new byte[width * height * 4];
            for (var y = 0; y < height; y++) {
                for (var x = 0; x < width; x++) {
                    var i = (y * width + x) * 4;
                    var opaque = mask.Value.Pixels[i] == 0; // AND mask: black keeps the image
                    if (hasAlpha) {
                        Array.Copy(color!.Value.Pixels, i, bgra, i, 4);
                    }
                    else if (color is { } colored) {
                        if (opaque) {
                            Array.Copy(colored.Pixels, i, bgra, i, 3);
                            bgra[i + 3] = 255;
                        }
                    }
                    else {
                        // Monochrome: AND 0 + XOR 0 black, AND 0 + XOR 1 white, AND 1 + XOR 1 inverts the screen (drawn black).
                        var xor = mask.Value.Pixels[((height + y) * width + x) * 4] != 0;
                        if (opaque || xor) {
                            var v = (byte)(opaque && xor ? 255 : 0);
                            bgra[i] = v;
                            bgra[i + 1] = v;
                            bgra[i + 2] = v;
                            bgra[i + 3] = 255;
                        }
                    }
                }
            }

            return new CursorImage(width, height, bgra, info.HotspotX, info.HotspotY);
        }
        finally {
            ReleaseDC(0, dc);
            if (info.ColorBitmap != 0) {
                DeleteObject(info.ColorBitmap);
            }

            if (info.MaskBitmap != 0) {
                DeleteObject(info.MaskBitmap);
            }
        }
    }

    private readonly record struct BitmapPixels(int Width, int Height, byte[] Pixels);

    /// <summary>A bitmap's pixels as 32-bit BGRA, rows top to bottom.</summary>
    private static BitmapPixels? Read(nint dc, nint bitmap)
    {
        if (bitmap == 0 || GetObject(bitmap, sizeof(Bitmap), out var bm) == 0 || bm.Width <= 0 || bm.Height <= 0
            || bm.Width > 1024 || bm.Height > 2048) {
            return null;
        }

        var header = new BitmapInfoHeader
        {
            Size = (uint)sizeof(BitmapInfoHeader),
            Width = bm.Width,
            Height = -bm.Height,
            Planes = 1,
            BitCount = 32,
        };

        var pixels = new byte[bm.Width * bm.Height * 4];
        // Room for the colour table GetDIBits may write after the header for low bit depths.
        var buffer = stackalloc byte[sizeof(BitmapInfoHeader) + 256 * 4];
        *(BitmapInfoHeader*)buffer = header;
        fixed (byte* p = pixels) {
            if (GetDIBits(dc, bitmap, 0, (uint)bm.Height, p, ref *(BitmapInfoHeader*)buffer, DibRgbColors) == 0) {
                return null;
            }
        }

        return new BitmapPixels(bm.Width, bm.Height, pixels);
    }
}
