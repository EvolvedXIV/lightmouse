using System;
using Lightmouse.Configuration;
using Lightmouse.Cursor;
using Lightmouse.Rendering;
using Xunit;

namespace Lightmouse.Tests;

public class FrameLoopTests
{
    private static CursorImage Arrow() =>
        CursorRaster.Render(ArrowShapes.Get(ArrowShape.Classic), 22f, 1.5f, Colors.White, Colors.Ink, shadow: false);

    private static int MaxDifference(CursorImage a, CursorImage b)
    {
        Assert.Equal(a.Width, b.Width);
        var max = 0;
        for (var i = 0; i < a.Bgra.Length; i++) {
            max = Math.Max(max, Math.Abs(a.Bgra[i] - b.Bgra[i]));
        }

        return max;
    }

    public static TheoryData<CircleStyle, bool, int, float> Looks()
    {
        var data = new TheoryData<CircleStyle, bool, int, float>();
        foreach (var style in Enum.GetValues<CircleStyle>()) {
            foreach (var cycle in new[] { false, true }) {
                foreach (var count in CircleSettings.UsesCount(style) ? new[] { 2, 3, 5 } : new[] { 3 }) {
                    foreach (var speed in new[] { 1f, 1.7f }) {
                        data.Add(style, cycle, count, speed);
                    }
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public void OneLoopLaterTheCursorLooksTheSame(CircleStyle style, bool colorCycle, int count, float speed)
    {
        var s = new CircleSettings { Style = style, ColorCycle = colorCycle, Count = count, Speed = speed };
        var loop = FrameLoop.For(s, 10_000);
        var arrow = Arrow();
        foreach (var at in new[] { 0.37, 12.9 }) {
            var a = CursorComposer.Compose(arrow, s, at, 1f);
            var b = CursorComposer.Compose(arrow, s, at + loop.Seconds, 1f);
            var c = CursorComposer.Compose(arrow, s, at + loop.Seconds / 2, 1f);
            Assert.True(MaxDifference(a, b) <= 2, $"{style} differs one loop later");
            if (style != CircleStyle.Ring || colorCycle) {
                Assert.True(MaxDifference(a, c) > 2, $"{style} doesn't move: the loop could be shorter");
            }
        }
    }

    [Fact]
    public void ARingWithoutColourCycleIsOneFrame()
    {
        var s = new CircleSettings { Style = CircleStyle.Ring };
        Assert.Equal(0, CircleGeometry.LoopLength(s));
        Assert.Equal(new FrameLoop(1, 0), FrameLoop.For(s, 180));
        Assert.Equal(0, FrameLoop.For(s, 180).IndexAt(1234.5));
    }

    [Fact]
    public void ThirtyFramesASecondUpToTheCap()
    {
        var comet = new CircleSettings { Style = CircleStyle.Comet, Speed = 1f };
        var loop = FrameLoop.For(comet, 180);
        Assert.Equal(5.0 / 3.0, loop.Seconds, 9);
        Assert.Equal(50, loop.Count);

        comet.Speed = 0.1f; // 16.7 s: capped, so fewer frames a second
        loop = FrameLoop.For(comet, 180);
        Assert.Equal(180, loop.Count);
        Assert.Equal(50.0 / 3.0, loop.Seconds, 4);
    }

    [Fact]
    public void ColourCycleLoopsAWholeNumberOfShapeLoopsNearSixSeconds()
    {
        var prism = new CircleSettings { Style = CircleStyle.Prism };
        Assert.Equal(CircleGeometry.LoopLength(prism), CircleGeometry.LoopLength(new CircleSettings { Style = CircleStyle.Prism, ColorCycle = true }));

        foreach (var style in Enum.GetValues<CircleStyle>()) {
            if (style == CircleStyle.Prism) {
                continue; // its own hues: colour cycling changes nothing
            }

            var plain = CircleGeometry.LoopLength(new CircleSettings { Style = style });
            var cycling = CircleGeometry.LoopLength(new CircleSettings { Style = style, ColorCycle = true });
            Assert.InRange(cycling, 4.5, 7.5);
            if (plain > 0) {
                var turns = cycling / plain;
                Assert.Equal(Math.Round(turns), turns, 9);
            }
        }
    }

    [Fact]
    public void IndexFollowsTheClockAndWraps()
    {
        var loop = new FrameLoop(50, 5.0 / 3.0);
        Assert.Equal(0, loop.IndexAt(0));
        Assert.Equal(25, loop.IndexAt(5.0 / 6.0 + 1e-9));
        Assert.Equal(49, loop.IndexAt(5.0 / 3.0 - 1e-9));
        Assert.Equal(0, loop.IndexAt(5.0 / 3.0 * 1000 + 1e-6));
        Assert.Equal(loop.IndexAt(0.5), loop.IndexAt(0.5 + 5.0 / 3.0 * 7));
        for (var i = 0; i < loop.Count; i++) {
            Assert.Equal(i, loop.IndexAt(loop.TimeOf(i) + 1e-9));
        }
    }

    [Fact]
    public void LoopTimeStaysPreciseAfterDaysOfPlay()
    {
        var s = new CircleSettings { Style = CircleStyle.Comet };
        var days = 3 * 24 * 3600.0;
        var t = CircleGeometry.LoopTime(s, days + 0.25);
        Assert.InRange(t, 0, CircleGeometry.LoopLength(s));
        Assert.Equal(CircleGeometry.LoopTime(s, 0.25 + 5.0 / 3.0 * 155_520), t, 6); // 155520 loops = 3 days
    }

    [Fact]
    public void EstimatedSizeCoversTheCircle()
    {
        var s = new CircleSettings();
        var image = CursorComposer.Compose(Arrow(), s, 0, 1f);
        Assert.Equal(image.Width, CursorComposer.EstimatedSize(s));
        s.Radius = CircleSettings.MaxRadius;
        Assert.Equal(CursorComposer.MaxSize, CursorComposer.EstimatedSize(s));
    }

    [Fact]
    public void LookChangesWithEveryVisibleSetting()
    {
        var a = new CircleSettings();
        var b = a.Clone();
        Assert.Equal(a.Look, b.Look);
        b.Rules.InCombat = !b.Rules.InCombat; // rules don't change how it looks
        b.PartOfCursor = !b.PartOfCursor;
        Assert.Equal(a.Look, b.Look);
        b.Glow += 1f;
        Assert.NotEqual(a.Look, b.Look);
    }
}
