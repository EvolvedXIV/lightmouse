using System;
using System.Collections.Generic;
using System.Numerics;
using Lightmouse.Configuration;

namespace Lightmouse.Rendering;

/// <summary>
/// Draws the circle per pixel, for hardware cursor images: the same shapes, glow, outline and colours as
/// <c>OverlayRenderer</c> draws with ImGui, anti-aliased. Overlapping pieces (the comet's tail) join without seams: each
/// layer takes the strongest piece under a pixel, then the layers are stacked. This is the costly part, so
/// <c>CircleSprite</c> draws each frame of a loop once and keeps it. BCL only, tested.
/// </summary>
public static class CircleRaster
{
    // Same look as the ImGui overlay: three wide faint glow strokes, then outline, then colour.
    private static readonly float[] GlowSteps = [1f, 0.66f, 0.33f];
    private const float GlowAlpha = 0.13f;

    /// <summary>Distance between the samples of a ring's profile (<see cref="RenderRings"/>), in pixels.</summary>
    private const float RingStep = 0.125f;

    [ThreadStatic] private static List<CircleArc>? arcs;
    [ThreadStatic] private static List<CircleDot>? dots;

    /// <summary>The strokes stacked for every piece, bottom to top: glow (three), outline, colour.</summary>
    public sealed class Layers
    {
        private Layers(List<(float Extra, float Alpha, bool Outline)> list)
        {
            Count = list.Count;
            Extra = new float[Count];
            Alpha = new float[Count];
            Outline = new bool[Count];
            for (var l = 0; l < Count; l++) {
                (Extra[l], Alpha[l], Outline[l]) = list[l];
                MaxExtra = MathF.Max(MaxExtra, Extra[l]);
            }
        }

        public int Count { get; }

        /// <summary>Added to a piece's width for this layer.</summary>
        public float[] Extra { get; }

        public float[] Alpha { get; }

        /// <summary>Drawn in the outline colour (otherwise the piece's colour).</summary>
        public bool[] Outline { get; }

        public float MaxExtra { get; }

        public static Layers For(CircleSettings s)
        {
            var list = new List<(float, float, bool)>();
            if (s.Glow > 0f) {
                foreach (var step in GlowSteps) {
                    list.Add((s.Glow * 2f * step, GlowAlpha, false));
                }
            }

            if (s.OutlineWidth > 0f) {
                list.Add((s.OutlineWidth * 2f, 1f, true));
            }

            list.Add((0f, 1f, false));
            return new Layers(list);
        }
    }

    /// <summary>
    /// Draws the circle over <paramref name="pixels"/> (premultiplied RGBA, <paramref name="size"/> pixels square,
    /// rows top to bottom), centred on <paramref name="center"/> in pixel coordinates.
    /// </summary>
    public static void Draw(Vector4[] pixels, int size, Vector2 center, CircleSettings s, double seconds, float alpha)
    {
        if (alpha <= 0f) {
            return;
        }

        var a = arcs ??= [];
        var d = dots ??= [];
        CircleGeometry.Build(s, seconds, a, d);
        var baseColor = CircleGeometry.BaseColor(s, seconds);
        var layers = Layers.For(s);
        var best = new float[layers.Count];
        var hues = new float[layers.Count];
        var (x0, x1, y0, y1) = Bounds(Reach(s, a, d, layers), center, size);

        for (var y = y0; y <= y1; y++) {
            for (var x = x0; x <= x1; x++) {
                var p = new Vector2(x + 0.5f, y + 0.5f) - center;
                var r = p.Length();
                CoverageAt(p, r, MathF.Atan2(p.Y, p.X), a, d, layers, best, hues);
                Stack(s, layers, best, hues, FillCover(s, r), out var main, out var rgb, out var alphaOut);
                if (alphaOut > 0f) {
                    var i = y * size + x;
                    var result = new Vector4(rgb + main * new Vector3(baseColor.X, baseColor.Y, baseColor.Z), alphaOut);
                    pixels[i] = Over(pixels[i], result * alpha);
                }
            }
        }
    }

    /// <summary>The circle with these pieces into recolourable planes, exactly, pixel by pixel.</summary>
    public static void Render(CirclePlanes dst, CircleSettings s, List<CircleArc> pieces, List<CircleDot> spots)
    {
        dst.Clear();
        var layers = Layers.For(s);
        var best = new float[layers.Count];
        var hues = new float[layers.Count];
        var center = new Vector2(dst.Center, dst.Center);
        var (x0, x1, y0, y1) = Bounds(Reach(s, pieces, spots, layers), center, dst.Size);

        for (var y = y0; y <= y1; y++) {
            for (var x = x0; x <= x1; x++) {
                var p = new Vector2(x + 0.5f, y + 0.5f) - center;
                var r = p.Length();
                CoverageAt(p, r, MathF.Atan2(p.Y, p.X), pieces, spots, layers, best, hues);
                Stack(s, layers, best, hues, FillCover(s, r), out var main, out var rgb, out var alpha);
                dst.Set(y * dst.Size + x, main, rgb, alpha);
            }
        }
    }

    /// <summary>
    /// Whole rings (ring, pulse, ripple) into recolourable planes: they are the same all the way round, so the circle is
    /// worked out along one line, every eighth of a pixel, and spread round. Exact but for that spacing.
    /// </summary>
    public static void RenderRings(CirclePlanes dst, CircleSettings s, List<CircleArc> rings)
    {
        dst.Clear();
        var layers = Layers.For(s);
        var best = new float[layers.Count];
        var hues = new float[layers.Count];
        var none = dots ??= [];
        none.Clear();
        var reach = MathF.Min(Reach(s, rings, none, layers), dst.Size * 1.5f);

        var count = (int)MathF.Ceiling(reach / RingStep) + 2;
        var main = new float[count];
        var rgb = new Vector3[count];
        var alpha = new float[count];
        for (var k = 0; k < count; k++) {
            var r = k * RingStep;
            CoverageAt(new Vector2(r, 0f), r, 0f, rings, none, layers, best, hues);
            Stack(s, layers, best, hues, FillCover(s, r), out main[k], out rgb[k], out alpha[k]);
        }

        var c = dst.Center;
        var (x0, x1, y0, y1) = Bounds(reach, new Vector2(c, c), dst.Size);
        for (var y = y0; y <= y1; y++) {
            var dy = y + 0.5f - c;
            for (var x = x0; x <= x1; x++) {
                var dx = x + 0.5f - c;
                var at = MathF.Sqrt(dx * dx + dy * dy) / RingStep;
                var k = (int)at;
                if (k >= count - 1) {
                    continue;
                }

                var f = at - k;
                dst.Set(y * dst.Size + x, main[k] + (main[k + 1] - main[k]) * f, Vector3.Lerp(rgb[k], rgb[k + 1], f),
                        alpha[k] + (alpha[k + 1] - alpha[k]) * f);
            }
        }
    }

    /// <summary>How far from the centre anything of these pieces reaches.</summary>
    public static float Reach(CircleSettings s, List<CircleArc> pieces, List<CircleDot> spots, Layers layers)
    {
        var reach = MathF.Max(2f, MathF.Max(1f, s.Radius - s.Thickness / 2f) + 1f); // the fill
        foreach (var arc in pieces) {
            reach = MathF.Max(reach, arc.Radius + (arc.Width + layers.MaxExtra) / 2f + 2f);
        }

        foreach (var dot in spots) {
            reach = MathF.Max(reach, dot.Offset.Length() + dot.Radius + layers.MaxExtra / 2f + 2f);
        }

        return reach;
    }

    /// <summary>
    /// Each layer's coverage at a point (offset <paramref name="p"/> from the centre, at distance <paramref name="r"/>
    /// and angle <paramref name="theta"/>): the strongest piece's, and that piece's hue (negative: the main colour).
    /// </summary>
    public static void CoverageAt(Vector2 p, float r, float theta, List<CircleArc> pieces, List<CircleDot> spots,
                                  Layers layers, float[] best, float[] hues)
    {
        var layerCount = layers.Count;
        for (var l = 0; l < layerCount; l++) {
            best[l] = 0f;
            hues[l] = -1f;
        }

        foreach (var arc in pieces) {
            var radial = MathF.Abs(r - arc.Radius);
            if (radial > (arc.Width + layers.MaxExtra) / 2f + 1f) {
                continue;
            }

            var ends = 1f;
            if (!arc.IsFull) {
                // Edge half a pixel further out than exact, so pieces that meet (comet, prism) leave no seam.
                ends = Math.Clamp(1f - AngularEdgeDistance(theta, arc.A0, arc.A1) * MathF.Max(r, arc.Radius), 0f, 1f);
                if (ends <= 0f) {
                    continue;
                }
            }

            for (var l = 0; l < layerCount; l++) {
                var value = Math.Clamp((arc.Width + layers.Extra[l]) / 2f + 0.5f - radial, 0f, 1f) * ends * arc.Alpha;
                if (value > best[l]) {
                    best[l] = value;
                    hues[l] = arc.Hue;
                }
            }
        }

        foreach (var dot in spots) {
            var distance = Vector2.Distance(p, dot.Offset) - dot.Radius;
            if (distance > layers.MaxExtra / 2f + 1f) {
                continue;
            }

            for (var l = 0; l < layerCount; l++) {
                var value = Math.Clamp(0.5f - (distance - layers.Extra[l] / 2f), 0f, 1f) * dot.Alpha;
                if (value > best[l]) {
                    best[l] = value;
                    hues[l] = -1f;
                }
            }
        }
    }

    /// <summary>The see-through disc's coverage at a distance from the centre; 0 without one.</summary>
    public static float FillCover(CircleSettings s, float r) =>
        s.FillColor.W > 0f ? Math.Clamp(MathF.Max(1f, s.Radius - s.Thickness / 2f) - r + 0.5f, 0f, 1f) : 0f;

    /// <summary>
    /// Stacks the fill and the layers (premultiplied): <paramref name="main"/> is the amount of the main colour,
    /// <paramref name="rgb"/> every other colour (outline, fill, the prism's hues). The pixel is main × main colour + rgb,
    /// for any hue of the main colour, since the hue changes no alpha.
    /// </summary>
    public static void Stack(CircleSettings s, Layers layers, float[] best, float[] hues, float fillCover,
                             out float main, out Vector3 rgb, out float alpha)
    {
        main = 0f;
        rgb = Vector3.Zero;
        alpha = 0f;
        if (fillCover > 0f) {
            OverColor(ref main, ref rgb, ref alpha, s.FillColor, fillCover);
        }

        for (var l = 0; l < layers.Count; l++) {
            var value = best[l] * layers.Alpha[l];
            if (value <= 0f) {
                continue;
            }

            if (layers.Outline[l]) {
                OverColor(ref main, ref rgb, ref alpha, s.OutlineColor, value);
            }
            else if (hues[l] >= 0f) {
                OverColor(ref main, ref rgb, ref alpha, ColorMath.FromHsv(hues[l], 0.8f, 1f, s.Color.W), value);
            }
            else {
                var a = s.Color.W * value;
                var keep = 1f - a;
                main = a + main * keep;
                rgb *= keep;
                alpha = a + alpha * keep;
            }
        }
    }

    private static void OverColor(ref float main, ref Vector3 rgb, ref float alpha, Vector4 color, float coverage)
    {
        var a = color.W * coverage;
        var keep = 1f - a;
        main *= keep;
        rgb = new Vector3(color.X, color.Y, color.Z) * a + rgb * keep;
        alpha = a + alpha * keep;
    }

    private static (int X0, int X1, int Y0, int Y1) Bounds(float reach, Vector2 center, int size) =>
        (Math.Max(0, (int)MathF.Floor(center.X - reach)), Math.Min(size - 1, (int)MathF.Ceiling(center.X + reach)),
         Math.Max(0, (int)MathF.Floor(center.Y - reach)), Math.Min(size - 1, (int)MathF.Ceiling(center.Y + reach)));

    /// <summary>
    /// Signed distance in radians from <paramref name="theta"/> to the edges of the arc from <paramref name="a0"/> to
    /// <paramref name="a1"/>: negative inside, positive outside.
    /// </summary>
    public static float AngularEdgeDistance(float theta, float a0, float a1)
    {
        var span = a1 - a0;
        var delta = (theta - a0) % MathF.Tau;
        if (delta < 0f) {
            delta += MathF.Tau;
        }

        return delta <= span
            ? -MathF.Min(delta, span - delta)
            : MathF.Min(delta - span, MathF.Tau - delta);
    }

    /// <summary>Source over destination, both premultiplied.</summary>
    public static Vector4 Over(Vector4 dst, Vector4 src) => src + dst * (1f - src.W);

    public static Vector4 Premultiply(Vector4 straight, float coverage)
    {
        var a = straight.W * coverage;
        return new Vector4(straight.X * a, straight.Y * a, straight.Z * a, a);
    }
}
