using System;
using System.Collections.Generic;
using System.Numerics;
using Lightmouse.Rendering;

namespace Lightmouse.Shake;

/// <summary>
/// Triangles with a colour at each corner (packed like ImGui's, 0xAABBGGRR), in blocks of fewer than 65536 vertices so
/// a drawer with 16-bit indices can place each block on its own; indices count from their block's first vertex. Shapes
/// fade to clear over one pixel at their edges, as ImGui's anti-aliased lines do. BCL only, tested.
/// </summary>
public sealed class Mesh
{
    public const int MaxBlockVertices = 60000;

    // Longest strip in one piece; longer ones are split into pieces that share their end points.
    private const int MaxStripPoints = 4000;

    public List<Vector2> Positions { get; } = new(8192);

    public List<uint> Colors { get; } = new(8192);

    public List<int> Indices { get; } = new(16384);

    /// <summary>Where each block starts in <see cref="Positions"/> and <see cref="Indices"/>.</summary>
    public List<(int FirstVertex, int FirstIndex)> Blocks { get; } = [];

    public void Clear()
    {
        Positions.Clear();
        Colors.Clear();
        Indices.Clear();
        Blocks.Clear();
    }

    /// <summary>
    /// A band along <paramref name="points"/>, <paramref name="halves"/>[i] each side of the line, coloured
    /// <paramref name="colors"/>[i]; <paramref name="closed"/> joins the last point back to the first.
    /// </summary>
    public void Strip(ReadOnlySpan<Vector2> points, ReadOnlySpan<float> halves, ReadOnlySpan<uint> colors, bool closed = false)
    {
        var n = points.Length;
        if (n < 2) {
            return;
        }

        if (closed) {
            StripPart(points, halves, colors, 0, n, true);
            return;
        }

        for (var from = 0; from < n - 1; from += MaxStripPoints - 1) {
            StripPart(points, halves, colors, from, Math.Min(n, from + MaxStripPoints), false);
        }
    }

    /// <summary>A soft round glow: <paramref name="inner"/> at the centre, <paramref name="mid"/> at <paramref name="midAt"/> × the radius, clear at the radius.</summary>
    public void Glow(Vector2 center, float radius, uint inner, uint mid, float midAt, int segments = 24)
    {
        var start = Begin(1 + 2 * segments);
        Vertex(center, inner);
        var clear = mid & 0x00FFFFFFu;
        for (var k = 0; k < segments; k++) {
            var d = Direction(k, segments);
            Vertex(center + d * (radius * midAt), mid);
            Vertex(center + d * radius, clear);
        }

        for (var k = 0; k < segments; k++) {
            var m0 = start + 1 + 2 * k;
            var m1 = start + 1 + 2 * ((k + 1) % segments);
            Triangle(start, m0, m1);
            Quad(m0, m0 + 1, m1 + 1, m1);
        }
    }

    /// <summary>Rings around <paramref name="center"/>, each coloured; the bands between them blend from one to the next.</summary>
    public void Rings(Vector2 center, ReadOnlySpan<float> radii, ReadOnlySpan<uint> colors, int segments)
    {
        var start = Begin(radii.Length * segments);
        for (var ring = 0; ring < radii.Length; ring++) {
            for (var k = 0; k < segments; k++) {
                Vertex(center + Direction(k, segments) * radii[ring], colors[ring]);
            }
        }

        for (var ring = 0; ring < radii.Length - 1; ring++) {
            for (var k = 0; k < segments; k++) {
                var a0 = start + ring * segments + k;
                var a1 = start + ring * segments + (k + 1) % segments;
                Quad(a0, a1, a1 + segments, a0 + segments);
            }
        }
    }

    private void StripPart(ReadOnlySpan<Vector2> points, ReadOnlySpan<float> halves, ReadOnlySpan<uint> colors, int from, int to,
                           bool closed)
    {
        var n = points.Length;
        var count = to - from;
        var start = Begin(4 * count);
        var normal = new Vector2(0f, 1f);
        for (var i = from; i < to; i++) {
            var next = closed ? points[(i + 1) % n] : points[Math.Min(i + 1, n - 1)];
            var previous = closed ? points[(i + n - 1) % n] : points[Math.Max(i - 1, 0)];
            var d = next - previous;
            var length = d.Length();
            if (length > 1e-3f) {
                normal = new Vector2(-d.Y, d.X) / length;
            }

            var p = points[i];
            var h = halves[i];
            var color = colors[i];
            var clear = color & 0x00FFFFFFu;
            Vertex(p - normal * (h + 1f), clear);
            Vertex(p - normal * h, color);
            Vertex(p + normal * h, color);
            Vertex(p + normal * (h + 1f), clear);
        }

        var segments = closed ? count : count - 1;
        for (var s = 0; s < segments; s++) {
            var a = start + 4 * s;
            var b = start + 4 * ((s + 1) % count);
            for (var k = 0; k < 3; k++) {
                Quad(a + k, a + k + 1, b + k + 1, b + k);
            }
        }
    }

    // Starts a shape of `vertices` vertices; returns its first vertex's index within its block.
    private int Begin(int vertices)
    {
        if (Blocks.Count == 0 || Positions.Count - Blocks[^1].FirstVertex + vertices > MaxBlockVertices) {
            Blocks.Add((Positions.Count, Indices.Count));
        }

        return Positions.Count - Blocks[^1].FirstVertex;
    }

    private void Vertex(Vector2 position, uint color)
    {
        Positions.Add(position);
        Colors.Add(color);
    }

    private void Triangle(int a, int b, int c)
    {
        Indices.Add(a);
        Indices.Add(b);
        Indices.Add(c);
    }

    private void Quad(int a, int b, int c, int d)
    {
        Triangle(a, b, c);
        Triangle(a, c, d);
    }

    private static Vector2 Direction(int k, int segments)
    {
        var angle = k * MathF.Tau / segments;
        return new Vector2(MathF.Cos(angle), MathF.Sin(angle));
    }
}

/// <summary>
/// One frame of a shake effect as triangles: the dim (drawn over the game normally) and the light (added to what is
/// behind it), as the browser mock-up drew them. Rays and the ring are three strokes each: a wide faint glow, the body,
/// and a near-white core; a ray is brightest and widest at its head. BCL only, tested.
/// </summary>
public sealed class ShakePicture
{
    private const int DimSegments = 72;

    // A ray's points, and each point's place along the ray, half-width and colour for one stroke; reused.
    private Vector2[] points = new Vector2[512];
    private float[] along = new float[512];
    private float[] taper = new float[512];
    private float[] halves = new float[512];
    private uint[] colors = new uint[512];

    public Mesh Dim { get; } = new();

    public Mesh Light { get; } = new();

    /// <summary>Builds the frame; <paramref name="origin"/> is where the screen's top-left corner is drawn.</summary>
    public void Build(ShakeEffect effect, Vector2 origin)
    {
        Dim.Clear();
        Light.Clear();
        AddDim(effect.Dim, origin + effect.Pointer, origin, origin + effect.Screen);
        switch (effect) {
            case TeraflareEffect teraflare:
                AddTeraflare(teraflare, origin);
                break;
            case CircleEffect circle:
                AddRing(circle, origin);
                break;
        }
    }

    /// <summary>The three strokes of a ray or the ring: full width, colour, opacity.</summary>
    private static (float Width, Vector4 Color, float Alpha) Stroke(int stroke, float scale) => stroke switch
    {
        0 => ((ShakeEffect.Width + ShakeEffect.Glow) * scale, ShakeEffect.Color, 0.16f),
        1 => (ShakeEffect.Width * 2f * scale, ShakeEffect.Color, 0.45f),
        _ => (MathF.Max(1f, ShakeEffect.Width * 0.7f * scale), Whiter(ShakeEffect.Color, 0.7f), 0.95f),
    };

    // Black around the pointer: clear inside dim.Clear, then rings out to past the screen's farthest corner.
    private void AddDim(DimLook dim, Vector2 center, Vector2 min, Vector2 max)
    {
        if (dim.Alpha <= 0.002f) {
            return;
        }

        var dx = MathF.Max(center.X - min.X, max.X - center.X);
        var dy = MathF.Max(center.Y - min.Y, max.Y - center.Y);
        var far = MathF.Sqrt(dx * dx + dy * dy) * 1.02f + 2f;
        if (dim.Clear >= far) {
            return;
        }

        Span<float> radii = stackalloc float[4];
        radii[0] = dim.Clear;
        radii[1] = MathF.Max(dim.Half, radii[0] + 0.5f);
        radii[2] = MathF.Max(dim.Full, radii[1] + 0.5f);
        radii[3] = MathF.Max(far, radii[2] + 0.5f);
        Span<uint> shades = stackalloc uint[4];
        shades[0] = ColorMath.Pack(new Vector4(0f, 0f, 0f, 0f));
        shades[1] = ColorMath.Pack(new Vector4(0f, 0f, 0f, 0.6f * dim.Alpha));
        shades[2] = ColorMath.Pack(new Vector4(0f, 0f, 0f, dim.Alpha));
        shades[3] = shades[2];
        Dim.Rings(center, radii, shades, DimSegments);
    }

    private void AddTeraflare(TeraflareEffect fx, Vector2 origin)
    {
        var scale = fx.Scale;
        var width = ShakeEffect.Width * scale;
        var glow = ShakeEffect.Glow * scale;
        var color = ShakeEffect.Color;
        var core = Whiter(color, 0.7f);
        var taperLength = 48f * scale; // a trail's very start, off the screen, narrows to nothing
        foreach (var ray in fx.Rays) {
            var fade = fx.TrailAlpha(ray);
            var trail = ray.Trail;
            var n = trail.Count;
            if (fade <= 0f || n < 2 || ray.Total <= 0) {
                continue;
            }

            Reserve(n);
            var head = (float)ray.Travelled;
            var total = (float)ray.Total;
            for (var i = 0; i < n; i++) {
                var p = trail[i];
                points[i] = origin + new Vector2(p.X, p.Y);
                along[i] = Math.Clamp(1f - (head - p.D) / total, 0f, 1f);
                taper[i] = Math.Clamp(p.D / taperLength, 0f, 1f);
            }

            for (var stroke = 0; stroke < 3; stroke++) {
                var (w, c, a) = Stroke(stroke, scale);
                for (var i = 0; i < n; i++) {
                    var f = along[i];
                    halves[i] = w / 2f * (0.5f + 0.5f * f) * (0.3f + 0.7f * taper[i]);
                    var alpha = a * (TeraflareEffect.TailFade + (1f - TeraflareEffect.TailFade) * f * f) * taper[i] * fade;
                    colors[i] = Pack(c, alpha);
                }

                Light.Strip(points.AsSpan(0, n), halves.AsSpan(0, n), colors.AsSpan(0, n));
            }

            if (ray.Arrived < 0) {
                Light.Glow(points[n - 1], width * 3f + glow * 0.8f, Pack(core, 0.9f), Pack(color, 0.45f), 0.35f);
            }
        }

        var hot = Whiter(color, 0.6f);
        var radius = (width + glow) * 2.2f + 6f * scale;
        foreach (var impact in fx.Impacts) {
            if (impact.Glow > 0.01f) {
                Light.Glow(origin + new Vector2(impact.X, impact.Y), radius, Pack(hot, 0.9f * impact.Glow),
                           Pack(color, 0.35f * impact.Glow), 0.3f);
            }
        }

        // Sparks: short streaks behind their heads, white-hot at first.
        Span<Vector2> ends = stackalloc Vector2[2];
        Span<float> half = stackalloc float[2];
        Span<uint> shade = stackalloc uint[2];
        foreach (var spark in fx.Sparks) {
            var u = Math.Clamp(spark.Age / spark.Life, 0f, 1f);
            var k = MathF.Pow(1f - u, 1.2f);
            var c = Whiter(color, 0.65f * (1f - u));
            ends[1] = origin + new Vector2(spark.X, spark.Y);
            ends[0] = ends[1] - new Vector2(spark.Vx, spark.Vy) * 0.04f;
            half[0] = half[1] = (width * 0.5f + glow * 0.6f) / 2f;
            shade[0] = shade[1] = Pack(c, 0.25f * k);
            Light.Strip(ends, half, shade);
            half[0] = half[1] = MathF.Max(1.2f * scale, width * 0.45f) / 2f;
            shade[0] = shade[1] = Pack(c, k);
            Light.Strip(ends, half, shade);
        }
    }

    private void AddRing(CircleEffect fx, Vector2 origin)
    {
        if (fx.Alpha <= 0f) {
            return;
        }

        // As many points as keep the ring within a third of a pixel of a true circle.
        var r = fx.Radius;
        var count = Math.Clamp((int)MathF.Ceiling(MathF.PI / MathF.Acos(1f - MathF.Min(1f, 0.3f / r))), 24, 512);
        Reserve(count);
        var center = origin + fx.Aim;
        for (var k = 0; k < count; k++) {
            var angle = k * MathF.Tau / count;
            points[k] = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * r;
        }

        for (var stroke = 0; stroke < 3; stroke++) {
            var (w, c, a) = Stroke(stroke, fx.Scale);
            Array.Fill(halves, w / 2f, 0, count);
            Array.Fill(colors, Pack(c, a * fx.Alpha), 0, count);
            Light.Strip(points.AsSpan(0, count), halves.AsSpan(0, count), colors.AsSpan(0, count), closed: true);
        }
    }

    private void Reserve(int n)
    {
        if (points.Length >= n) {
            return;
        }

        var size = Math.Max(n, points.Length * 2);
        points = new Vector2[size];
        along = new float[size];
        taper = new float[size];
        halves = new float[size];
        colors = new uint[size];
    }

    private static Vector4 Whiter(Vector4 c, float k) => new(c.X + (1f - c.X) * k, c.Y + (1f - c.Y) * k, c.Z + (1f - c.Z) * k, c.W);

    private static uint Pack(Vector4 c, float alpha) => ColorMath.Pack(ColorMath.WithAlpha(c, alpha));
}
