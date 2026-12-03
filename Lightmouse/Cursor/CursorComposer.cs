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

    /// <summary>About how many pixels wide a frame with this circle is, for memory budgets: the cursor usually fits.</summary>
    public static int EstimatedSize(CircleSettings circle)
    {
        var size = Math.Max(64, 2 * (int)MathF.Ceiling(circle.Extent));
        return Math.Min(MaxSize, (size + CursorRaster.SizeStep - 1) / CursorRaster.SizeStep * CursorRaster.SizeStep);
    }

    /// <param name="cursor">The cursor drawn on top, its hotspot at the circle's centre; null for the circle alone.</param>
    /// <param name="circle">The circle; null or <paramref name="alpha"/> 0 for none.</param>
    public static CursorImage Compose(CursorImage? cursor, CircleSettings? circle, double seconds, float alpha)
    {
        var reach = circle is not null && alpha > 0f ? (int)MathF.Ceiling(circle.Extent) : 0;
        var left = Math.Max(reach, cursor?.HotspotX ?? 0);
        var top = Math.Max(reach, cursor?.HotspotY ?? 0);
        var right = Math.Max(reach, cursor is null ? 1 : cursor.Width - cursor.HotspotX);
        var bottom = Math.Max(reach, cursor is null ? 1 : cursor.Height - cursor.HotspotY);

        var size = Math.Max(left + right, top + bottom);
        size = Math.Min(MaxSize, Math.Max(CursorRaster.SizeStep, (size + CursorRaster.SizeStep - 1) / CursorRaster.SizeStep * CursorRaster.SizeStep));
        var hotX = Math.Min(left, size - 1);
        var hotY = Math.Min(top, size - 1);

        var pixels = new Vector4[size * size];
        if (circle is not null && alpha > 0f) {
            CircleRaster.Draw(pixels, size, new Vector2(hotX + 0.5f, hotY + 0.5f), circle, seconds, alpha);
        }

        if (cursor is not null) {
            var ox = hotX - cursor.HotspotX;
            var oy = hotY - cursor.HotspotY;
            for (var y = 0; y < cursor.Height; y++) {
                var ty = y + oy;
                if (ty < 0 || ty >= size) {
                    continue;
                }

                for (var x = 0; x < cursor.Width; x++) {
                    var tx = x + ox;
                    if (tx < 0 || tx >= size) {
                        continue;
                    }

                    var src = cursor.PixelRgba(x, y);
                    if (src.W > 0f) {
                        var i = ty * size + tx;
                        pixels[i] = CircleRaster.Over(pixels[i], CircleRaster.Premultiply(src, 1f));
                    }
                }
            }
        }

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

        return new CursorImage(size, size, bgra, hotX, hotY);
    }

    private static byte ToByte(float v) => (byte)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);
}
