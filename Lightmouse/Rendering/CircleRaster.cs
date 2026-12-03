using System;
using System.Collections.Generic;
using System.Numerics;
using Lightmouse.Configuration;

namespace Lightmouse.Rendering;

/// <summary>
/// Draws the circle into a pixel buffer, for a hardware cursor image: the same shapes, glow, outline and colours as
/// <c>OverlayRenderer</c> draws with ImGui, anti-aliased per pixel. Overlapping pieces (the comet's tail) join without
/// seams: each layer takes the strongest piece under a pixel. BCL only, tested.
/// </summary>
public static class CircleRaster
{
    // Same look as the ImGui overlay: three wide faint glow strokes, then outline, then colour.
    private static readonly float[] GlowSteps = [1f, 0.66f, 0.33f];
    private const float GlowAlpha = 0.13f;

    [ThreadStatic] private static List<CircleArc>? arcs;
    [ThreadStatic] private static List<CircleDot>? dots;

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

        // Layers bottom to top: (extra width, alpha factor, outline colour or not).
        var layers = new List<(float Extra, float Alpha, bool Outline)>();
        if (s.Glow > 0f) {
            foreach (var step in GlowSteps) {
                layers.Add((s.Glow * 2f * step, GlowAlpha, false));
            }
        }

        if (s.OutlineWidth > 0f) {
            layers.Add((s.OutlineWidth * 2f, 1f, true));
        }

        layers.Add((0f, 1f, false));

        var layerCount = layers.Count;
        var best = new float[layerCount];
        var colors = new Vector4[layerCount];
        var maxExtra = 0f;
        foreach (var layer in layers) {
            maxExtra = MathF.Max(maxExtra, layer.Extra);
        }

        var reach = 2f;
        foreach (var arc in a) {
            reach = MathF.Max(reach, arc.Radius + (arc.Width + maxExtra) / 2f + 2f);
        }

        foreach (var dot in d) {
            reach = MathF.Max(reach, dot.Offset.Length() + dot.Radius + maxExtra / 2f + 2f);
        }

        var fillRadius = MathF.Max(1f, s.Radius - s.Thickness / 2f);
        var fill = s.FillColor.W > 0f ? s.FillColor : (Vector4?)null;

        var x0 = Math.Max(0, (int)MathF.Floor(center.X - reach));
        var x1 = Math.Min(size - 1, (int)MathF.Ceiling(center.X + reach));
        var y0 = Math.Max(0, (int)MathF.Floor(center.Y - reach));
        var y1 = Math.Min(size - 1, (int)MathF.Ceiling(center.Y + reach));

        for (var y = y0; y <= y1; y++) {
            for (var x = x0; x <= x1; x++) {
                var p = new Vector2(x + 0.5f, y + 0.5f) - center;
                var r = p.Length();
                var theta = MathF.Atan2(p.Y, p.X);
                var result = Vector4.Zero;

                if (fill is { } f) {
                    var cover = Math.Clamp(fillRadius - r + 0.5f, 0f, 1f);
                    result = Over(result, Premultiply(f, cover));
                }

                // Each piece's distance and end test once, then its coverage in every layer; each layer keeps the
                // strongest piece under the pixel.
                for (var l = 0; l < layerCount; l++) {
                    best[l] = 0f;
                    colors[l] = baseColor;
                }

                foreach (var arc in a) {
                    var radial = MathF.Abs(r - arc.Radius);
                    if (radial > (arc.Width + maxExtra) / 2f + 1f) {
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
                        var value = Math.Clamp((arc.Width + layers[l].Extra) / 2f + 0.5f - radial, 0f, 1f) * ends * arc.Alpha;
                        if (value > best[l]) {
                            best[l] = value;
                            colors[l] = arc.Hue >= 0f ? ColorMath.FromHsv(arc.Hue, 0.8f, 1f, baseColor.W) : baseColor;
                        }
                    }
                }

                foreach (var dot in d) {
                    var distance = Vector2.Distance(p, dot.Offset) - dot.Radius;
                    if (distance > maxExtra / 2f + 1f) {
                        continue;
                    }

                    for (var l = 0; l < layerCount; l++) {
                        var value = Math.Clamp(0.5f - (distance - layers[l].Extra / 2f), 0f, 1f) * dot.Alpha;
                        if (value > best[l]) {
                            best[l] = value;
                            colors[l] = baseColor;
                        }
                    }
                }

                for (var l = 0; l < layerCount; l++) {
                    if (best[l] > 0f) {
                        result = Over(result, Premultiply(layers[l].Outline ? s.OutlineColor : colors[l], best[l] * layers[l].Alpha));
                    }
                }

                if (result.W > 0f) {
                    var i = y * size + x;
                    pixels[i] = Over(pixels[i], result * alpha);
                }
            }
        }
    }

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
