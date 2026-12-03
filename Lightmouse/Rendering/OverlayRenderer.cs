using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lightmouse.Configuration;

namespace Lightmouse.Rendering;

/// <summary>Draws the circle and the dot with ImGui primitives, for the overlay and the settings previews.</summary>
internal static class OverlayRenderer
{
    // Glow: three wide, faint strokes under the shape.
    private static readonly float[] GlowSteps = [1f, 0.66f, 0.33f];
    private const float GlowAlpha = 0.13f;

    private static readonly List<CircleArc> Arcs = [];
    private static readonly List<CircleDot> Dots = [];

    private enum PassKind
    {
        Glow,
        Outline,
        Main,
    }

    public static void DrawCircle(ImDrawListPtr drawList, Vector2 center, CircleSettings s, double seconds, float alpha)
    {
        if (alpha <= 0f) {
            return;
        }

        CircleGeometry.Build(s, seconds, Arcs, Dots);
        var baseColor = CircleGeometry.BaseColor(s, seconds);

        if (s.FillColor.W > 0f) {
            drawList.AddCircleFilled(center, MathF.Max(1f, s.Radius - s.Thickness / 2f),
                                     ColorMath.Pack(ColorMath.WithAlpha(s.FillColor, alpha)), 0);
        }

        if (s.Glow > 0f) {
            foreach (var step in GlowSteps) {
                Pass(drawList, center, s, baseColor, alpha, PassKind.Glow, s.Glow * 2f * step);
            }
        }

        if (s.OutlineWidth > 0f) {
            Pass(drawList, center, s, baseColor, alpha, PassKind.Outline, s.OutlineWidth * 2f);
        }

        Pass(drawList, center, s, baseColor, alpha, PassKind.Main, 0f);
    }

    public static void DrawDot(ImDrawListPtr drawList, Vector2 center, DotSettings s, float alpha = 1f)
    {
        var radius = s.Size / 2f;
        drawList.AddCircleFilled(center, radius, ColorMath.Pack(ColorMath.WithAlpha(s.Fill, alpha)), 0);
        if (s.OutlineWidth > 0f) {
            drawList.AddCircle(center, radius + s.OutlineWidth / 2f, ColorMath.Pack(ColorMath.WithAlpha(s.Outline, alpha)), 0,
                               s.OutlineWidth);
        }
    }

    /// <summary>Strokes every arc and dot <paramref name="extra"/> pixels wider than its own width.</summary>
    private static void Pass(ImDrawListPtr drawList, Vector2 center, CircleSettings s, Vector4 baseColor, float alpha,
                             PassKind kind, float extra)
    {
        foreach (var arc in Arcs) {
            var col = ColorMath.Pack(Color(s, baseColor, kind, arc.Alpha * alpha, arc.Hue));
            var width = arc.Width + extra;
            if (arc.IsFull) {
                drawList.AddCircle(center, arc.Radius, col, CircleGeometry.Segments(arc), width);
            }
            else {
                drawList.PathClear();
                drawList.PathArcTo(center, arc.Radius, arc.A0, arc.A1, CircleGeometry.Segments(arc));
                drawList.PathStroke(col, ImDrawFlags.None, width);
            }
        }

        foreach (var dot in Dots) {
            drawList.AddCircleFilled(center + dot.Offset, dot.Radius + extra / 2f,
                                     ColorMath.Pack(Color(s, baseColor, kind, dot.Alpha * alpha, -1f)), 0);
        }
    }

    private static Vector4 Color(CircleSettings s, Vector4 baseColor, PassKind kind, float alpha, float hue)
    {
        if (kind == PassKind.Outline) {
            return ColorMath.WithAlpha(s.OutlineColor, alpha);
        }

        var color = hue >= 0f ? ColorMath.FromHsv(hue, 0.8f, 1f, baseColor.W) : baseColor;
        return ColorMath.WithAlpha(color, kind == PassKind.Glow ? alpha * GlowAlpha : alpha);
    }
}
