using System;
using Lightmouse.Configuration;
using Lightmouse.Cursor;
using Lightmouse.Rendering;
using Xunit;

namespace Lightmouse.Tests;

public class FrameLoopTests
{
    public static TheoryData<CircleStyle, int, float> Shapes()
    {
        var data = new TheoryData<CircleStyle, int, float>();
        foreach (var style in Enum.GetValues<CircleStyle>()) {
            foreach (var count in CircleSettings.UsesCount(style) ? new[] { 2, 3, 5 } : new[] { 3 }) {
                foreach (var speed in new[] { 1f, 1.7f, 0.4f }) {
                    data.Add(style, count, speed);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void OneLoopLaterTheShapesAreTheSame(CircleStyle style, int count, float speed)
    {
        var s = new CircleSettings { Style = style, Count = count, Speed = speed };
        var loop = FrameLoop.For(s, 10_000);
        Assert.False(loop.Live);
        if (style == CircleStyle.Ring) {
            Assert.Equal(new FrameLoop(1, 0), loop);
            return;
        }

        foreach (var at in new[] { 0.37, 12.9 }) {
            var a = CursorComposer.DrawCircle(s, at);
            Assert.True(CircleSpriteTests.Difference(a, CursorComposer.DrawCircle(s, at + loop.Seconds)).Max <= 2,
                        $"{style} differs one loop later");
            Assert.True(CircleSpriteTests.Difference(a, CursorComposer.DrawCircle(s, at + loop.Seconds / 2)).Max > 2,
                        $"{style} doesn't move half a loop later: the loop could be shorter");
        }
    }

    [Fact]
    public void SpeedZeroIsOneStillFrame()
    {
        foreach (var style in Enum.GetValues<CircleStyle>()) {
            var s = new CircleSettings { Style = style, Speed = 0f };
            Assert.Equal(new FrameLoop(1, 0), FrameLoop.For(s, 180));
            Assert.Equal(0, CircleSpriteTests.Difference(CursorComposer.DrawCircle(s, 0.3), CursorComposer.DrawCircle(s, 7.9)).Max);
        }
    }

    [Fact]
    public void ColourCycleHasItsOwnClock()
    {
        // A still ring that cycles: the loop is the hue's, at its own speed.
        var ring = new CircleSettings { Style = CircleStyle.Ring, ColorCycle = true, ColorCycleSpeed = 2f, Speed = 0.1f };
        var loop = FrameLoop.For(ring, 180);
        Assert.Equal(3.0, loop.Seconds, 9);
        Assert.Equal(90, loop.Count);
        var sprite = new CircleSprite(ring);
        Assert.True(CircleSpriteTests.Difference(sprite.At(0.4), sprite.At(3.4)).Max <= 1);
        Assert.True(CircleSpriteTests.Difference(sprite.At(0.4), sprite.At(1.9)).Max > 20);

        // The circle's speed doesn't change the colour's.
        var slow = new CircleSettings { ColorCycle = true, Speed = 0.1f };
        var fast = new CircleSettings { ColorCycle = true, Speed = 4f };
        Assert.Equal(CircleGeometry.BaseColor(slow, 2.5), CircleGeometry.BaseColor(fast, 2.5));

        // Moving shapes and a turning colour never meet in a short loop: frames are made as they show.
        Assert.True(FrameLoop.For(new CircleSettings { Style = CircleStyle.Comet, ColorCycle = true }, 180).Live);

        // The prism has its own hues: cycling changes nothing.
        var prism = new CircleSettings { Style = CircleStyle.Prism };
        Assert.Equal(FrameLoop.For(prism, 180), FrameLoop.For(new CircleSettings { Style = CircleStyle.Prism, ColorCycle = true }, 180));
    }

    [Fact]
    public void ThirtyFramesASecondUpToTheCapThenLive()
    {
        var comet = new CircleSettings { Style = CircleStyle.Comet, Speed = 1f };
        var loop = FrameLoop.For(comet, 180);
        Assert.Equal(5.0 / 3.0, loop.Seconds, 9);
        Assert.Equal(50, loop.Count);

        comet.Speed = 0.1f; // 16.7 s: too long to keep, so made as shown (still 30 a second)
        Assert.True(FrameLoop.For(comet, 180).Live);

        var dashes = new CircleSettings { Style = CircleStyle.Dashes, Count = 3, Speed = 0.1f }; // a third of a turn: 5.6 s
        Assert.Equal(167, FrameLoop.For(dashes, 180).Count);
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
        Assert.Equal(CursorComposer.CircleLayout(s).Size, CursorComposer.EstimatedSize(s));
        Assert.True(CursorComposer.Fits(s));
        s.Radius = CircleSettings.MaxRadius;
        Assert.Equal(CursorComposer.MaxSize, CursorComposer.EstimatedSize(s));
        Assert.False(CursorComposer.Fits(s)); // drawn over the game instead
    }

    [Fact]
    public void LookChangesWithEveryVisibleSetting()
    {
        var a = new CircleSettings();
        var b = a.Clone();
        Assert.Equal(a.Look, b.Look);
        b.Rules.InCombat = !b.Rules.InCombat; // rules don't change how it looks
        Assert.Equal(a.Look, b.Look);
        b.ColorCycleSpeed = 2f;
        Assert.NotEqual(a.Look, b.Look);
        b = a.Clone();
        b.Glow += 1f;
        Assert.NotEqual(a.Look, b.Look);
    }
}
