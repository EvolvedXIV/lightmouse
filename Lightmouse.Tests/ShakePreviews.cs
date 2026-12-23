using System;
using System.IO;
using System.Numerics;
using Lightmouse.Configuration;
using Lightmouse.Cursor;
using Lightmouse.Shake;
using Xunit;

namespace Lightmouse.Tests;

/// <summary>
/// The shake effects' triangles, checked, and drawn without the game the way the plugin's ImGui draw list would (dim
/// blended normally, light added): <c>LIGHTMOUSE_PREVIEW_DIR=/some/dir dotnet test Lightmouse.Tests -c Release --filter ShakePreviews</c>.
/// </summary>
public class ShakePreviews
{
    private static readonly Vector2 Screen = new(1920, 1080);
    private static readonly Vector2 Pointer = new(760, 470);

    private static ShakeEffect Run(ShakeEffectType type, double seconds, Func<double, Vector2>? move = null, ShakeSettings? settings = null)
    {
        move ??= _ => Pointer;
        settings ??= new ShakeSettings();
        settings.Effect = type;
        var fx = ShakeEffect.Create(settings, Screen, move(0), new Random(5));
        for (var t = 1 / 60.0; t <= seconds + 1e-9; t += 1 / 60.0) {
            fx.Update(1 / 60.0, move(t));
        }

        return fx;
    }

    [Theory]
    [InlineData(ShakeEffectType.Teraflare)]
    [InlineData(ShakeEffectType.Dim)]
    [InlineData(ShakeEffectType.ShrinkingCircle)]
    public void EveryFrameIsSoundTriangles(ShakeEffectType type)
    {
        var picture = new ShakePicture();
        var fx = ShakeEffect.Create(new ShakeSettings { Effect = type, Rays = ShakeSettings.MaxRays }, new Vector2(3840, 2160),
                                    new Vector2(3000, 300), new Random(9));
        var drew = 0;
        while (!fx.Finished) {
            fx.Update(1 / 60.0, new Vector2(3000, 300));
            picture.Build(fx, new Vector2(10, 20));
            foreach (var mesh in new[] { picture.Dim, picture.Light }) {
                Assert.Equal(mesh.Positions.Count, mesh.Colors.Count);
                Assert.Equal(0, mesh.Indices.Count % 3);
                for (var b = 0; b < mesh.Blocks.Count; b++) {
                    var (firstVertex, firstIndex) = mesh.Blocks[b];
                    var endVertex = b + 1 < mesh.Blocks.Count ? mesh.Blocks[b + 1].FirstVertex : mesh.Positions.Count;
                    var endIndex = b + 1 < mesh.Blocks.Count ? mesh.Blocks[b + 1].FirstIndex : mesh.Indices.Count;
                    Assert.InRange(endVertex - firstVertex, 1, Mesh.MaxBlockVertices);
                    for (var i = firstIndex; i < endIndex; i++) {
                        Assert.InRange(mesh.Indices[i], 0, endVertex - firstVertex - 1);
                    }
                }

                foreach (var p in mesh.Positions) {
                    Assert.True(float.IsFinite(p.X) && float.IsFinite(p.Y));
                }

                drew += mesh.Indices.Count;
            }
        }

        Assert.True(drew > 0);
    }

    [Fact]
    public void WritePreviews()
    {
        var dir = Environment.GetEnvironmentVariable("LIGHTMOUSE_PREVIEW_DIR");
        if (string.IsNullOrEmpty(dir)) {
            return;
        }

        Directory.CreateDirectory(dir);
        var frames = new (string Name, ShakeEffectType Type, double Seconds, ShakeSettings? Settings)[]
        {
            ("teraflare-1-flight", ShakeEffectType.Teraflare, 0.4, null),
            ("teraflare-2-hits", ShakeEffectType.Teraflare, 0.7, null),
            ("teraflare-3-fading", ShakeEffectType.Teraflare, 0.95, null),
            ("teraflare-4-sparks", ShakeEffectType.Teraflare, 1.15, null),
            ("circle-1", ShakeEffectType.ShrinkingCircle, 0.12, null),
            ("circle-2", ShakeEffectType.ShrinkingCircle, 0.35, null),
            ("circle-3", ShakeEffectType.ShrinkingCircle, 0.6, null),
            ("dim-1", ShakeEffectType.Dim, 0.15, null),
            ("dim-2", ShakeEffectType.Dim, 0.7, null),
            ("dim-3-dark-wide", ShakeEffectType.Dim, 0.7, new ShakeSettings { DimStrength = 0.8f, DimCircleSize = 0.3f }),
            ("dim-4-light-small-slow", ShakeEffectType.Dim, 0.6, new ShakeSettings { DimStrength = 0.2f, DimCircleSize = 0.08f, DimCloseTime = 1.2f }),
        };
        var picture = new ShakePicture();
        foreach (var (name, type, seconds, settings) in frames) {
            var fx = Run(type, seconds, settings: settings);
            picture.Build(fx, Vector2.Zero);
            var canvas = new Canvas((int)Screen.X, (int)Screen.Y);
            canvas.Draw(picture.Dim, additive: false);
            canvas.Draw(picture.Light, additive: true);
            canvas.Marker(Pointer);
            File.WriteAllBytes(Path.Combine(dir, $"shake-{name}.png"), Png.Encode(canvas.ToImage()));
        }
    }

    /// <summary>A small triangle rasteriser: colours blend across each triangle, as on the graphics card.</summary>
    private sealed class Canvas
    {
        private readonly int width;
        private readonly int height;
        private readonly Vector3[] pixels;

        public Canvas(int width, int height)
        {
            this.width = width;
            this.height = height;
            pixels = new Vector3[width * height];
            for (var y = 0; y < height; y++) {
                for (var x = 0; x < width; x++) {
                    // A dark arena with a lighter floor, like the mock-up's.
                    var floor = MathF.Max(0f, 1f - Vector2.Distance(new Vector2(x, y), new Vector2(960, 680)) / 700f);
                    pixels[y * width + x] = new Vector3(0.07f, 0.08f, 0.11f) + floor * new Vector3(0.12f, 0.13f, 0.17f);
                }
            }
        }

        public void Draw(Mesh mesh, bool additive)
        {
            for (var b = 0; b < mesh.Blocks.Count; b++) {
                var (firstVertex, firstIndex) = mesh.Blocks[b];
                var endIndex = b + 1 < mesh.Blocks.Count ? mesh.Blocks[b + 1].FirstIndex : mesh.Indices.Count;
                for (var i = firstIndex; i < endIndex; i += 3) {
                    var (ia, ib, ic) = (firstVertex + mesh.Indices[i], firstVertex + mesh.Indices[i + 1], firstVertex + mesh.Indices[i + 2]);
                    Triangle(mesh.Positions[ia], mesh.Positions[ib], mesh.Positions[ic],
                             Unpack(mesh.Colors[ia]), Unpack(mesh.Colors[ib]), Unpack(mesh.Colors[ic]), additive);
                }
            }
        }

        public void Marker(Vector2 p)
        {
            for (var y = -6; y <= 6; y++) {
                for (var x = -6; x <= 6; x++) {
                    if (Math.Abs(x) <= 1 || Math.Abs(y) <= 1) {
                        var (px, py) = ((int)p.X + x, (int)p.Y + y);
                        if (px >= 0 && py >= 0 && px < width && py < height) {
                            pixels[py * width + px] = Vector3.One;
                        }
                    }
                }
            }
        }

        public CursorImage ToImage()
        {
            var bgra = new byte[width * height * 4];
            for (var i = 0; i < pixels.Length; i++) {
                var c = Vector3.Clamp(pixels[i], Vector3.Zero, Vector3.One) * 255f;
                bgra[i * 4] = (byte)MathF.Round(c.Z);
                bgra[i * 4 + 1] = (byte)MathF.Round(c.Y);
                bgra[i * 4 + 2] = (byte)MathF.Round(c.X);
                bgra[i * 4 + 3] = 255;
            }

            return new CursorImage(width, height, bgra, 0, 0);
        }

        private static Vector4 Unpack(uint c) =>
            new((c & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, ((c >> 16) & 0xFF) / 255f, ((c >> 24) & 0xFF) / 255f);

        private void Triangle(Vector2 a, Vector2 b, Vector2 c, Vector4 ca, Vector4 cb, Vector4 cc, bool additive)
        {
            var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            if (MathF.Abs(area) < 1e-6f) {
                return;
            }

            var minX = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
            var maxX = Math.Min(width - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
            var minY = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
            var maxY = Math.Min(height - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
            for (var y = minY; y <= maxY; y++) {
                for (var x = minX; x <= maxX; x++) {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    var wa = ((b.X - p.X) * (c.Y - p.Y) - (b.Y - p.Y) * (c.X - p.X)) / area;
                    var wb = ((c.X - p.X) * (a.Y - p.Y) - (c.Y - p.Y) * (a.X - p.X)) / area;
                    var wc = 1f - wa - wb;
                    if (wa < 0f || wb < 0f || wc < 0f) {
                        continue;
                    }

                    var col = ca * wa + cb * wb + cc * wc;
                    var src = new Vector3(col.X, col.Y, col.Z);
                    ref var dst = ref pixels[y * width + x];
                    dst = additive ? dst + src * col.W : src * col.W + dst * (1f - col.W);
                }
            }
        }
    }
}
