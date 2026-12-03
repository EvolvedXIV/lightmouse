using System;
using System.Collections.Generic;
using System.Numerics;

namespace Lightmouse.Cursor;

/// <summary>A cursor image: 32-bit BGRA, rows top to bottom, straight (not premultiplied) alpha.</summary>
public sealed class CursorImage
{
    public CursorImage(int width, int height, byte[] bgra, int hotspotX, int hotspotY)
    {
        Width = width;
        Height = height;
        Bgra = bgra;
        HotspotX = hotspotX;
        HotspotY = hotspotY;
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Bgra { get; }

    /// <summary>The pixel that clicks: the arrow's tip.</summary>
    public int HotspotX { get; }

    public int HotspotY { get; }

    public Vector4 PixelRgba(int x, int y)
    {
        var i = (y * Width + x) * 4;
        return new Vector4(Bgra[i + 2], Bgra[i + 1], Bgra[i], Bgra[i + 3]) / 255f;
    }
}

/// <summary>
/// Draws a filled polygon with an outline and an optional soft shadow into a cursor image, anti-aliased from the
/// signed distance to the polygon. BCL only, tested.
/// </summary>
public static class CursorRaster
{
    private const float ShadowAlpha = 0.35f;

    /// <summary>Cursor bitmaps are square, a multiple of this many pixels.</summary>
    public const int SizeStep = 16;

    /// <param name="unitPolygon">Outline with its tip at (0, 0) and a height of 1 (<see cref="ArrowShapes"/>).</param>
    /// <param name="height">Height of the filled shape in pixels.</param>
    /// <param name="outline">Outline width in pixels, outside the shape; 0 for none.</param>
    public static CursorImage Render(IReadOnlyList<Vector2> unitPolygon, float height, float outline, Vector4 fill,
                                     Vector4 outlineColor, bool shadow)
    {
        height = MathF.Max(1f, height);
        outline = MathF.Max(0f, outline);

        var points = new Vector2[unitPolygon.Count];
        var max = Vector2.Zero;
        for (var i = 0; i < points.Length; i++) {
            points[i] = unitPolygon[i] * height;
            max = Vector2.Max(max, points[i]);
        }

        // The tip sits this far from the top-left corner; the shadow falls down and to the right.
        var shadowOffset = shadow ? MathF.Max(1f, height / 14f) : 0f;
        var shadowBlur = shadow ? MathF.Max(1f, height / 18f) : 0f;
        var pad = MathF.Ceiling(outline) + 1f;
        var reach = MathF.Max(max.X, max.Y) + pad + outline + shadowOffset + shadowBlur + 1f;
        var size = Math.Max(SizeStep, (int)MathF.Ceiling(reach / SizeStep) * SizeStep);

        var origin = new Vector2(pad, pad);
        var bgra = new byte[size * size * 4];
        for (var y = 0; y < size; y++) {
            for (var x = 0; x < size; x++) {
                var p = new Vector2(x + 0.5f, y + 0.5f) - origin;
                var d = SignedDistance(points, p);

                // Coverage of the fill, and of fill plus outline (a ring outside the fill, anti-aliased on both sides).
                var coverFill = Coverage(d);
                var coverAll = outline > 0f ? Coverage(d - outline) : coverFill;
                var aFill = coverFill * fill.W;
                var aOutline = (coverAll - coverFill) * outlineColor.W;

                var alpha = aFill + aOutline;
                var rgb = new Vector3(fill.X, fill.Y, fill.Z) * aFill
                          + new Vector3(outlineColor.X, outlineColor.Y, outlineColor.Z) * aOutline;

                if (shadow) {
                    var ds = SignedDistance(points, p - new Vector2(shadowOffset, shadowOffset)) - outline;
                    var aShadow = Math.Clamp(0.5f - ds / (2f * shadowBlur), 0f, 1f) * ShadowAlpha;
                    alpha += aShadow * (1f - alpha); // black, under everything: adds coverage, no colour
                }

                var i = (y * size + x) * 4;
                if (alpha <= 0f) {
                    continue;
                }

                rgb /= alpha; // straight alpha
                bgra[i] = ToByte(rgb.Z);
                bgra[i + 1] = ToByte(rgb.Y);
                bgra[i + 2] = ToByte(rgb.X);
                bgra[i + 3] = ToByte(alpha);
            }
        }

        return new CursorImage(size, size, bgra, (int)pad, (int)pad);
    }

    /// <summary>Distance from <paramref name="p"/> to the polygon's edge: negative inside, positive outside.</summary>
    public static float SignedDistance(IReadOnlyList<Vector2> polygon, Vector2 p)
    {
        var best = float.MaxValue;
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++) {
            var a = polygon[j];
            var b = polygon[i];
            best = MathF.Min(best, SegmentDistance(p, a, b));
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) {
                inside = !inside;
            }
        }

        return inside ? -best : best;
    }

    private static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var lengthSquared = ab.LengthSquared();
        var t = lengthSquared <= 0f ? 0f : Math.Clamp(Vector2.Dot(p - a, ab) / lengthSquared, 0f, 1f);
        return Vector2.Distance(p, a + ab * t);
    }

    private static float Coverage(float signedDistance) => Math.Clamp(0.5f - signedDistance, 0f, 1f);

    private static byte ToByte(float v) => (byte)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);
}
