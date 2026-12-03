using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using Lightmouse.Configuration;
using Lightmouse.Cursor;
using Lightmouse.Rendering;
using Xunit;
using Xunit.Abstractions;

namespace Lightmouse.Tests;

public class CursorComposerTests
{
    private static readonly Vector4 Red = new(1f, 0f, 0f, 1f);
    private static readonly Vector4 Blue = new(0f, 0f, 1f, 1f);
    private readonly ITestOutputHelper output;

    public CursorComposerTests(ITestOutputHelper output) => this.output = output;

    private static CircleSettings Ring(float radius = 20f, float thickness = 4f) => new()
    {
        Style = CircleStyle.Ring, Radius = radius, Thickness = thickness, Color = Red, OutlineWidth = 0f, Glow = 0f,
    };

    private static CursorImage Arrow() =>
        CursorRaster.Render(ArrowShapes.Get(ArrowShape.Classic), 22f, 1.5f, Colors.White, Colors.Ink, shadow: false);

    [Fact]
    public void RingIsDrawnAroundTheHotspot()
    {
        var image = CursorComposer.Compose(null, Ring(), 0, 1f);
        Assert.Equal(image.Width, image.Height);
        Assert.Equal(0, image.Width % CursorRaster.SizeStep);

        // On the ring: red. At the centre and well outside: empty.
        var onRing = image.PixelRgba(image.HotspotX + 20, image.HotspotY);
        Assert.Equal(1f, onRing.W, 2);
        Assert.Equal(1f, onRing.X, 2);
        Assert.Equal(0f, image.PixelRgba(image.HotspotX, image.HotspotY).W);
        Assert.Equal(0f, image.PixelRgba(image.HotspotX + 10, image.HotspotY).W);

        // Symmetric: the same at the four sides.
        foreach (var (dx, dy) in new[] { (-20, 0), (0, 20), (0, -20) }) {
            Assert.Equal(1f, image.PixelRgba(image.HotspotX + dx, image.HotspotY + dy).W, 1);
        }
    }

    [Fact]
    public void CursorSitsOnTopWithItsHotspotAtTheCentre()
    {
        var arrow = Arrow();
        var image = CursorComposer.Compose(arrow, Ring(radius: 12f), 0, 1f);

        // The arrow's pixels land at the same place relative to the hotspot, over the ring.
        for (var y = 0; y < arrow.Height; y++) {
            for (var x = 0; x < arrow.Width; x++) {
                var src = arrow.PixelRgba(x, y);
                if (src.W < 1f) {
                    continue;
                }

                var dst = image.PixelRgba(image.HotspotX - arrow.HotspotX + x, image.HotspotY - arrow.HotspotY + y);
                Assert.Equal(src.X, dst.X, 2);
                Assert.Equal(src.Y, dst.Y, 2);
                Assert.Equal(src.Z, dst.Z, 2);
                Assert.Equal(1f, dst.W, 2);
            }
        }
    }

    [Fact]
    public void WithoutACircleItIsJustTheCursor()
    {
        var arrow = Arrow();
        var image = CursorComposer.Compose(arrow, null, 0, 1f);
        Assert.Equal(arrow.HotspotX, image.HotspotX);
        Assert.Equal(arrow.HotspotY, image.HotspotY);
        var noAlpha = CursorComposer.Compose(arrow, Ring(), 0, 0f);
        Assert.Equal(image.Width, noAlpha.Width);
    }

    [Fact]
    public void AlphaFadesTheCircleNotTheCursor()
    {
        var arrow = Arrow();
        var image = CursorComposer.Compose(arrow, Ring(radius: 30f), 0, 0.5f);
        var onRing = image.PixelRgba(image.HotspotX - 30, image.HotspotY);
        Assert.Equal(0.5f, onRing.W, 1);
        Assert.Equal(1f, onRing.X, 2); // straight alpha: still full red
    }

    [Fact]
    public void CombiningPastesTheCursorOnTheKeptCircle()
    {
        var s = Ring(radius: 12f);
        var circle = CursorComposer.DrawCircle(s, 0);
        foreach (var cursor in new[] { Arrow(), CursorRaster.Render(ArrowShapes.Get(ArrowShape.Dart), 40f, 2f, Blue, Colors.Ink, shadow: true) }) {
            foreach (var alpha in new[] { 1f, 0.5f, 0.2f }) {
                var image = CursorComposer.Combine(circle, cursor, alpha);
                Assert.Equal(CursorComposer.Compose(cursor, s, 0, alpha).Bgra, image.Bgra);
                for (var y = 0; y < image.Height; y++) {
                    for (var x = 0; x < image.Width; x++) {
                        var (cx, cy) = (x - image.HotspotX + cursor.HotspotX, y - image.HotspotY + cursor.HotspotY);
                        var top = cx >= 0 && cy >= 0 && cx < cursor.Width && cy < cursor.Height ? cursor.PixelRgba(cx, cy).W : 0f;
                        var (rx, ry) = (x - image.HotspotX + circle.HotspotX, y - image.HotspotY + circle.HotspotY);
                        var under = rx >= 0 && ry >= 0 && rx < circle.Width && ry < circle.Height ? circle.PixelRgba(rx, ry) : default;
                        var got = image.PixelRgba(x, y);
                        if (top >= 1f) {
                            Assert.Equal(cursor.PixelRgba(cx, cy), got); // the cursor is never faded
                        }
                        else if (top <= 0f) {
                            Assert.InRange(got.W - under.W * alpha, -1.01f / 255f, 1.01f / 255f); // the circle, faded
                            if (got.W > 0f) {
                                Assert.Equal(under.X, got.X);
                            }
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void HugeCirclesAreCutAtTheMaximumSize()
    {
        var image = CursorComposer.Compose(Arrow(), Ring(radius: CircleSettings.MaxRadius, thickness: 12f), 0, 1f);
        Assert.Equal(CursorComposer.MaxSize, image.Width);
        Assert.InRange(image.HotspotX, 0, image.Width - 1);
    }

    [Fact]
    public void OutlineSurroundsTheRingAndGlowIsFaint()
    {
        var s = Ring(radius: 24f, thickness: 4f);
        s.OutlineWidth = 2f;
        s.OutlineColor = Blue;
        s.Glow = 8f;
        var image = CursorComposer.Compose(null, s, 0, 1f);
        var hx = image.HotspotX;
        var hy = image.HotspotY;
        Assert.Equal(1f, image.PixelRgba(hx + 24, hy).X, 2);          // ring
        var outline = image.PixelRgba(hx + 27, hy);                    // just outside: outline
        Assert.Equal(1f, outline.Z, 1);
        Assert.True(outline.W > 0.9f);
        var glow = image.PixelRgba(hx + 33, hy);                       // further out: faint glow
        Assert.InRange(glow.W, 0.02f, 0.45f);
        Assert.Equal(0f, image.PixelRgba(hx + 45, hy).W);
    }

    [Fact]
    public void CometTailHasNoSeams()
    {
        var s = new CircleSettings { Style = CircleStyle.Comet, Radius = 30f, Thickness = 4f, OutlineWidth = 0f, Glow = 0f, Color = Red };
        var image = CursorComposer.Compose(null, s, 0, 1f);

        // Walk the ring along the tail: alpha should never dip and then recover sharply (a seam between pieces).
        var previous = -1f;
        var dips = 0;
        for (var i = 0; i < 360; i++) {
            var angle = -i * MathF.PI / 180f; // from the head backwards
            var x = (int)MathF.Round(image.HotspotX + 0.5f + MathF.Cos(angle) * 30f - 0.5f);
            var y = (int)MathF.Round(image.HotspotY + 0.5f + MathF.Sin(angle) * 30f - 0.5f);
            var a = image.PixelRgba(x, y).W;
            if (previous >= 0f && a > previous + 0.15f && i > 3 && i < 280) {
                dips++;
            }

            previous = a;
        }

        Assert.Equal(0, dips);
    }

    [Fact]
    public void AngularEdgeDistanceIsSignedAndWraps()
    {
        Assert.True(CircleRaster.AngularEdgeDistance(0.5f, 0f, 1f) < 0f);
        Assert.Equal(0.5f, CircleRaster.AngularEdgeDistance(1.5f, 0f, 1f), 4);
        Assert.Equal(0.5f, CircleRaster.AngularEdgeDistance(-0.5f, 0f, 1f), 4);
        Assert.True(CircleRaster.AngularEdgeDistance(0.2f, 6f, 6.6f) < 0f); // the arc wraps past 2π
    }

    [Fact]
    public void FramesAreQuickEnoughForThirtyASecond()
    {
        var arrow = Arrow();
        foreach (var style in Enum.GetValues<CircleStyle>()) {
            var s = new CircleSettings { Style = style };
            CursorComposer.Compose(arrow, s, 0, 1f); // warm up
            var watch = Stopwatch.StartNew();
            const int frames = 30;
            for (var i = 0; i < frames; i++) {
                CursorComposer.Compose(arrow, s, i / 30.0, 1f);
            }

            var ms = watch.Elapsed.TotalMilliseconds / frames;
            var circle = CursorComposer.DrawCircle(s, 0.3);
            watch.Restart();
            for (var i = 0; i < frames; i++) {
                CursorComposer.Combine(circle, arrow, i / (float)frames);
            }

            var combineMs = watch.Elapsed.TotalMilliseconds / frames;
            output.WriteLine($"{style}: pasting a cursor on a kept circle (a new cursor's frame, a fade) {combineMs:0.000} ms");
            Assert.True(combineMs < ms, $"{style}: combining ({combineMs:0.00} ms) should be cheaper than drawing ({ms:0.00} ms)");
            var loop = FrameLoop.For(s, 180);
            s.ColorCycle = true;
            var cycling = FrameLoop.For(s, 180);
            output.WriteLine($"{style}: {ms:0.00} ms per frame; a loop is {loop.Count} frames ({loop.Count * ms:0} ms once), " +
                             $"{cycling.Count} with colour cycling ({cycling.Count * ms:0} ms once)");
            Assert.True(ms < 15, $"{style} takes {ms:0.0} ms per frame");
        }
    }

    [Fact]
    public void WritePreviews()
    {
        var dir = Environment.GetEnvironmentVariable("LIGHTMOUSE_PREVIEW_DIR");
        if (string.IsNullOrEmpty(dir)) {
            return;
        }

        Directory.CreateDirectory(dir);
        var arrow = CursorRaster.Render(ArrowShapes.Get(ArrowShape.Classic), 22f, 1.5f, Colors.White, Colors.Ink, shadow: true);
        foreach (var preset in CirclePresets.All) {
            var s = new CircleSettings();
            preset.Apply(s);
            for (var f = 0; f < 3; f++) {
                var image = CursorComposer.Compose(arrow, s, f * 0.25, 1f);
                File.WriteAllBytes(Path.Combine(dir, $"frame-{preset.Name.Replace(' ', '-').ToLowerInvariant()}-{f}.png"), Png.Encode(image));
            }
        }
    }
}

public class CircleVisibilityTests
{
    private static readonly GameSituation Calm = new(false, false, false, false, false, 0);

    [Fact]
    public void FadesInAndOut()
    {
        var v = new CircleVisibility();
        var s = new CircleSettings();
        v.Update(s, Calm, CircleVisibility.FadeSeconds / 2f);
        Assert.Equal(0.5f, v.Alpha, 3);
        v.Update(s, Calm, 1f);
        Assert.Equal(1f, v.Alpha);
        s.Enabled = false;
        v.Update(s, Calm, CircleVisibility.FadeSeconds / 4f);
        Assert.Equal(0.75f, v.Alpha, 3);
        Assert.False(v.Wanted);
    }

    [Fact]
    public void RulesApplyUnlessIgnored()
    {
        var v = new CircleVisibility();
        var s = new CircleSettings();
        s.Rules.OnlyInSituations = true;
        s.Rules.InCombat = true;
        v.Update(s, Calm, 1f);
        Assert.False(v.Wanted);
        v.IgnoreRules = true;
        v.Update(s, Calm, 1f);
        Assert.True(v.Wanted);
        Assert.Equal(1f, v.Alpha);
    }
}
