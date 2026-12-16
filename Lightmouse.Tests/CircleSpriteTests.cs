using System;
using System.Diagnostics;
using System.Numerics;
using Lightmouse.Configuration;
using Lightmouse.Cursor;
using Lightmouse.Rendering;
using Xunit;
using Xunit.Abstractions;

namespace Lightmouse.Tests;

[Collection("Timing")]
public class CircleSpriteTests
{
    private readonly ITestOutputHelper output;

    public CircleSpriteTests(ITestOutputHelper output) => this.output = output;

    /// <summary>Largest and mean difference, premultiplied, in 0-255 levels.</summary>
    internal static (int Max, double Mean) Difference(CursorImage a, CursorImage b)
    {
        Assert.Equal(a.Width, b.Width);
        Assert.Equal(a.HotspotX, b.HotspotX);
        var max = 0;
        var sum = 0.0;
        var count = 0;
        for (var y = 0; y < a.Height; y++) {
            for (var x = 0; x < a.Width; x++) {
                var p = a.PixelRgba(x, y);
                var q = b.PixelRgba(x, y);
                if (p.W == 0f && q.W == 0f) {
                    continue;
                }

                var d = MathF.Max(MathF.Abs(p.W - q.W),
                                  MathF.Max(MathF.Abs(p.X * p.W - q.X * q.W),
                                            MathF.Max(MathF.Abs(p.Y * p.W - q.Y * q.W), MathF.Abs(p.Z * p.W - q.Z * q.W))));
                var levels = (int)MathF.Round(d * 255f);
                max = Math.Max(max, levels);
                sum += levels;
                count++;
            }
        }

        return (max, count == 0 ? 0 : sum / count);
    }

    public static TheoryData<CircleStyle, bool> Looks()
    {
        var data = new TheoryData<CircleStyle, bool>();
        foreach (var style in Enum.GetValues<CircleStyle>()) {
            data.Add(style, false);
            data.Add(style, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public void KeptFramesMatchTheDrawing(CircleStyle style, bool colorCycle)
    {
        var s = new CircleSettings { Style = style, ColorCycle = colorCycle, FillColor = new(1f, 1f, 1f, 0.2f), OutlineWidth = 1.5f };
        var sprite = new CircleSprite(s);
        foreach (var index in new[] { 0, sprite.Count / 3, sprite.Count - 1 }) {
            var t = sprite.TimeOf(index) + 1e-7; // just inside the frame, so the shapes are the frame's
            Assert.Equal(index, sprite.IndexAt(t));
            Assert.Equal(index, sprite.IndexAt(t + 3 * sprite.Seconds));
            var at = colorCycle ? t : t + 3 * sprite.Seconds; // the colour has its own clock: later it has moved on
            var (max, mean) = Difference(sprite.At(at), CursorComposer.DrawCircle(s, t));
            // Rings are worked out along a line every eighth of a pixel; recolourable frames are kept in bytes.
            var allowed = CircleGeometry.IsRings(style) ? 10 : colorCycle ? 3 : 1;
            Assert.True(max <= allowed, $"{style}: {max} levels off at frame {index}");
            Assert.True(mean < (CircleGeometry.IsRings(style) ? 1.0 : 0.5), $"{style}: {mean:0.00} levels off on average");
        }
    }

    [Fact]
    public void EveryFrameOfAKeptLoopIsItsOwn()
    {
        foreach (var style in Enum.GetValues<CircleStyle>()) {
            foreach (var speed in new[] { 1f, 0.7f, 2.3f, 0.1f }) {
                var s = new CircleSettings { Style = style, Speed = speed, Count = 5 };
                var sprite = new CircleSprite(s);
                var loop = FrameLoop.For(s, 180); // as kept by the cursor; longer loops are made as they show
                if (loop.Live || loop.Count <= 1) {
                    continue;
                }

                Assert.True(loop.Count == sprite.Count, $"{style} at {speed}x: loop {loop.Count} frames, sprite {sprite.Count}");
                for (var i = 0; i < loop.Count; i++) {
                    Assert.True(i == sprite.IndexAt(loop.TimeOf(i)), $"{style} at {speed}x: frame {i} gives {sprite.IndexAt(loop.TimeOf(i))}");
                    Assert.True(i == loop.IndexAt(loop.TimeOf(i)), $"{style} at {speed}x: loop frame {i} gives {loop.IndexAt(loop.TimeOf(i))}");
                    var later = loop.TimeOf(i) + 7 * loop.Seconds + loop.Seconds / loop.Count / 4; // inside the frame, 7 loops on
                    Assert.True(i == sprite.IndexAt(later), $"{style} at {speed}x: frame {i} seven loops later gives {sprite.IndexAt(later)}");
                }
            }
        }
    }

    [Fact]
    public void EachFrameIsDrawnOnce()
    {
        var s = new CircleSettings { Style = CircleStyle.Comet };
        var sprite = new CircleSprite(s);
        Assert.Equal(50, sprite.Count);
        for (var t = 0.0; t < 3 * sprite.Seconds; t += 1.0 / 60) {
            sprite.At(t);
        }

        Assert.Equal(sprite.Count, sprite.Drawn);
        Assert.Same(sprite.At(0.21), sprite.At(0.21 + sprite.Seconds)); // kept, not drawn again
    }

    [Fact]
    public void ColourCycleRecoloursTheKeptFrame()
    {
        var s = new CircleSettings { Style = CircleStyle.Ring, ColorCycle = true, Color = new Vector4(1f, 0f, 0f, 1f) };
        var sprite = new CircleSprite(s);
        Assert.Equal(1, sprite.Count);
        var a = sprite.At(0);
        var b = sprite.At(CircleGeometry.HueCycle / 3); // a third of the way round: red to green
        Assert.Equal(1, sprite.Drawn);
        var onRing = (sprite.Hot, sprite.Hot + (int)s.Radius);
        Assert.True(a.PixelRgba(onRing.Item1, onRing.Item2).X > 0.9f);
        Assert.True(b.PixelRgba(onRing.Item1, onRing.Item2).Y > 0.9f);
        Assert.True(b.PixelRgba(onRing.Item1, onRing.Item2).X < 0.1f);
    }

    [Fact]
    public void TintingTwoLayersRecoloursExactly()
    {
        // What a graphics card does with RecolorableFrame.Layers: Others, then Main tinted with the colour, straight
        // alpha "over". It must give the same pixels as recolouring on the CPU.
        foreach (var style in new[] { CircleStyle.Ring, CircleStyle.Comet, CircleStyle.Orbit }) {
            var s = new CircleSettings
            {
                Style = style, ColorCycle = true, OutlineWidth = 2f, FillColor = new Vector4(0.2f, 0.4f, 1f, 0.3f), Glow = 8f,
            };
            var sprite = new CircleSprite(s);
            sprite.At(0.3);
            var frame = sprite.KeptRecolorable(sprite.IndexAt(0.3))!;
            Assert.NotNull(frame);
            var (others, main) = frame.Layers();
            foreach (var color in new[] { new Vector4(1f, 0f, 0f, 1f), new Vector4(0.1f, 0.8f, 0.5f, 1f) }) {
                var expected = frame.ToImage(color);
                var worst = 0f;
                for (var y = 0; y < expected.Height; y++) {
                    for (var x = 0; x < expected.Width; x++) {
                        var under = others.PixelRgba(x, y);
                        var top = main.PixelRgba(x, y) * new Vector4(color.X, color.Y, color.Z, 1f);
                        var a = top.W + under.W * (1f - top.W);
                        var rgb = new Vector3(top.X, top.Y, top.Z) * top.W + new Vector3(under.X, under.Y, under.Z) * under.W * (1f - top.W);
                        var want = expected.PixelRgba(x, y);
                        worst = MathF.Max(worst, MathF.Abs(a - want.W));
                        worst = MathF.Max(worst, (rgb - new Vector3(want.X, want.Y, want.Z) * want.W).Length() / 1.732f);
                    }
                }

                Assert.True(worst * 255f <= 2.5f, $"{style}: {worst * 255f:0.0} levels off");
            }
        }
    }

    [Fact]
    public void KeptFramesCanBeReadOnceDrawn()
    {
        var sprite = new CircleSprite(new CircleSettings { Style = CircleStyle.Comet });
        Assert.Null(sprite.KeptImage(3));
        var image = sprite.At(sprite.TimeOf(3) + 1e-7);
        Assert.Same(image, sprite.KeptImage(3));
        Assert.Null(sprite.KeptRecolorable(3));
        Assert.Null(sprite.KeptImage(-1));
        Assert.Null(sprite.KeptImage(sprite.Count));
    }

    [Fact]
    public void SlowSpeedsKeepThirtyFramesASecond()
    {
        var comet = new CircleSprite(new CircleSettings { Style = CircleStyle.Comet, Speed = 0.1f });
        Assert.Equal(50.0 / 3.0, comet.Seconds, 4);
        Assert.Equal(500, comet.Count);

        // Out of memory budget: fewer frames a second, never more memory.
        var tight = new CircleSprite(new CircleSettings { Style = CircleStyle.Comet, Speed = 0.1f }, 100 * 96 * 96 * 4);
        Assert.Equal(100, tight.Count);
        Assert.Equal(99, tight.IndexAt(tight.Seconds - 1e-6));
    }

    [Fact]
    public void SpeedZeroIsOneFrame()
    {
        foreach (var style in Enum.GetValues<CircleStyle>()) {
            var sprite = new CircleSprite(new CircleSettings { Style = style, Speed = 0f });
            Assert.Equal(1, sprite.Count);
            Assert.Same(sprite.At(0.3), sprite.At(7.9));
        }
    }

    [Fact]
    public void Costs()
    {
        var arrow = CursorRaster.Render(ArrowShapes.Get(ArrowShape.Classic), 22f, 1.5f, Colors.White, Colors.Ink, shadow: false);
        foreach (var style in Enum.GetValues<CircleStyle>()) {
            var s = new CircleSettings { Style = style };
            var sprite = new CircleSprite(s);
            sprite.At(0); // warm up
            var watch = Stopwatch.StartNew();
            for (var i = 1; i < Math.Min(sprite.Count, 31); i++) {
                sprite.At(sprite.TimeOf(i));
            }

            var draw = watch.Elapsed.TotalMilliseconds / Math.Max(1, Math.Min(sprite.Count, 31) - 1);
            var kept = sprite.At(0);
            watch.Restart();
            for (var i = 0; i < 30; i++) {
                CursorComposer.Combine(kept, arrow, 1f);
            }

            var paste = watch.Elapsed.TotalMilliseconds / 30;
            var cycling = new CircleSprite(new CircleSettings { Style = style, ColorCycle = true, Speed = 0f });
            cycling.At(0);
            watch.Restart();
            for (var i = 0; i < 30; i++) {
                cycling.At(i / 30.0);
            }

            var recolour = watch.Elapsed.TotalMilliseconds / 30;
            var slow = new CircleSprite(new CircleSettings { Style = style, Speed = 0.1f });
            output.WriteLine($"{style}: drawing a frame {draw:0.00} ms (once), pasting the cursor {paste:0.000} ms, recolouring {recolour:0.000} ms; " +
                             $"loop {sprite.Count} frames at 1x, {slow.Count} at 0.1x ({slow.Count * 96 * 96 * 4 / 1048576.0:0.0} MB)");
        }
    }
}
