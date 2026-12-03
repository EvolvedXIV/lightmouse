using System;
using System.Numerics;
using Lightmouse.Configuration;
using Lightmouse.Rendering;

namespace Lightmouse.Cursor;

/// <summary>
/// Builds one hardware cursor image from a cursor (Lightmouse's arrow or one of the game's) and the circle around its
/// hotspot, so the circle moves with the mouse exactly like the cursor does. BCL only, tested.
/// </summary>
public static class CursorComposer
{
    /// <summary>Largest cursor Windows handles well; anything further out is cut off.</summary>
    public const int MaxSize = 256;

    /// <summary>Whether the whole circle fits in a cursor; if not, it is drawn over the game instead.</summary>
    public static bool Fits(CircleSettings circle) => 2f * circle.Extent <= MaxSize;

    /// <summary>The size of the circle's own image and where its centre is (the middle of pixel Hot, both ways).</summary>
    public static (int Size, int Hot) CircleLayout(CircleSettings circle)
    {
        var reach = (int)MathF.Ceiling(circle.Extent);
        var size = Fit(2 * reach);
        return (size, Math.Min(reach, size - 1));
    }

    /// <summary>About how many pixels wide a frame with this circle is, for memory budgets: the cursor usually fits.</summary>
    public static int EstimatedSize(CircleSettings circle)
    {
        var size = Math.Max(64, 2 * (int)MathF.Ceiling(circle.Extent));
        return Math.Min(MaxSize, (size + CursorRaster.SizeStep - 1) / CursorRaster.SizeStep * CursorRaster.SizeStep);
    }

    /// <summary>
    /// A cursor image with the circle: <see cref="Combine"/> of <see cref="DrawCircle"/>. Drawing the circle is the
    /// costly part; keep its layers to combine again.
    /// </summary>
    /// <param name="cursor">The cursor drawn on top, its hotspot at the circle's centre; null for the circle alone.</param>
    /// <param name="circle">The circle; null or <paramref name="alpha"/> 0 for none.</param>
    public static CursorImage Compose(CursorImage? cursor, CircleSettings? circle, double seconds, float alpha) =>
        Combine(circle is not null && alpha > 0f ? DrawCircle(circle, seconds) : null, cursor, alpha);

    /// <summary>
    /// The circle alone at a moment, fully opaque, its centre at the hotspot (straight alpha), drawn pixel by pixel:
    /// 0.6-3 ms for 96x96. Cursor frames come from <see cref="CircleSprite"/>, which draws once per look; this is the
    /// reference it is tested against.
    /// </summary>
    public static CursorImage DrawCircle(CircleSettings circle, double seconds)
    {
        var (size, hot) = CircleLayout(circle);

        var pixels = new Vector4[size * size];
        CircleRaster.Draw(pixels, size, new Vector2(hot + 0.5f, hot + 0.5f), circle, seconds, 1f);

        var bgra = new byte[size * size * 4];
        for (var i = 0; i < pixels.Length; i++) {
            var p = pixels[i];
            if (p.W <= 0f) {
                continue;
            }

            var a = MathF.Min(1f, p.W);
            bgra[i * 4] = ToByte(p.Z / a);
            bgra[i * 4 + 1] = ToByte(p.Y / a);
            bgra[i * 4 + 2] = ToByte(p.X / a);
            bgra[i * 4 + 3] = ToByte(a);
        }

        return new CursorImage(size, size, bgra, hot, hot);
    }

    /// <summary>
    /// A drawn circle (<see cref="DrawCircle"/>) at <paramref name="alpha"/> with a cursor on top, hotspots together:
    /// copying pixels, no drawing (microseconds). Either may be null.
    /// </summary>
    public static CursorImage Combine(CursorImage? circle, CursorImage? cursor, float alpha)
    {
        if (alpha <= 0f) {
            circle = null;
        }

        int Left(CursorImage? i) => i?.HotspotX ?? 0;
        int Top(CursorImage? i) => i?.HotspotY ?? 0;
        int Right(CursorImage? i) => i is null ? 1 : i.Width - i.HotspotX;
        int Bottom(CursorImage? i) => i is null ? 1 : i.Height - i.HotspotY;

        var left = Math.Max(Left(circle), Left(cursor));
        var top = Math.Max(Top(circle), Top(cursor));
        var size = Fit(Math.Max(left + Math.Max(Right(circle), Right(cursor)), top + Math.Max(Bottom(circle), Bottom(cursor))));
        var hotX = Math.Min(left, size - 1);
        var hotY = Math.Min(top, size - 1);
        var bgra = new byte[size * size * 4];

        if (circle is not null) {
            CopyCircle(circle, hotX - circle.HotspotX, hotY - circle.HotspotY, size, Math.Clamp(alpha, 0f, 1f), bgra);
        }

        if (cursor is not null) {
            PasteCursor(cursor, hotX - cursor.HotspotX, hotY - cursor.HotspotY, size, bgra);
        }

        return new CursorImage(size, size, bgra, hotX, hotY);
    }

    // The visible part of an image placed at (ox, oy) in a square of this size: its columns and rows.
    private static (int X0, int X1, int Y0, int Y1) Overlap(CursorImage image, int ox, int oy, int size) =>
        (Math.Max(0, -ox), Math.Min(image.Width, size - ox), Math.Max(0, -oy), Math.Min(image.Height, size - oy));

    private static void CopyCircle(CursorImage circle, int ox, int oy, int size, float alpha, byte[] dst)
    {
        var (x0, x1, y0, y1) = Overlap(circle, ox, oy, size);
        if (x1 <= x0) {
            return;
        }

        var src = circle.Bgra;
        for (var y = y0; y < y1; y++) {
            var s = (y * circle.Width + x0) * 4;
            var d = ((y + oy) * size + x0 + ox) * 4;
            var length = (x1 - x0) * 4;
            Buffer.BlockCopy(src, s, dst, d, length);
            if (alpha < 1f) {
                for (var i = d + 3; i < d + length; i += 4) {
                    dst[i] = (byte)MathF.Round(dst[i] * alpha);
                }
            }
        }
    }

    private static void PasteCursor(CursorImage cursor, int ox, int oy, int size, byte[] dst)
    {
        var (x0, x1, y0, y1) = Overlap(cursor, ox, oy, size);
        var src = cursor.Bgra;
        for (var y = y0; y < y1; y++) {
            for (var x = x0; x < x1; x++) {
                var s = (y * cursor.Width + x) * 4;
                var sa = src[s + 3];
                if (sa == 0) {
                    continue;
                }

                var d = ((y + oy) * size + x + ox) * 4;
                if (sa == 255 || dst[d + 3] == 0) {
                    dst[d] = src[s];
                    dst[d + 1] = src[s + 1];
                    dst[d + 2] = src[s + 2];
                    dst[d + 3] = sa;
                    continue;
                }

                // The cursor's soft edge over the circle: "over" with straight alpha.
                var fa = sa / 255f;
                var ba = dst[d + 3] / 255f * (1f - fa);
                var oa = fa + ba;
                for (var c = 0; c < 3; c++) {
                    dst[d + c] = ToByte((src[s + c] / 255f * fa + dst[d + c] / 255f * ba) / oa);
                }

                dst[d + 3] = ToByte(oa);
            }
        }
    }

    // Rounded up to the size step, at most the largest cursor.
    private static int Fit(int size) =>
        Math.Min(MaxSize, Math.Max(CursorRaster.SizeStep, (size + CursorRaster.SizeStep - 1) / CursorRaster.SizeStep * CursorRaster.SizeStep));

    private static byte ToByte(float v) => (byte)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);
}
