using System;
using System.Collections.Generic;
using System.Linq;
using Lightmouse.Configuration;
using Lightmouse.Rendering;
using Xunit;

namespace Lightmouse.Tests;

public class CircleGeometryTests
{
    private readonly List<CircleArc> arcs = [];
    private readonly List<CircleDot> dots = [];

    private void Build(CircleStyle style, double t = 1.234, int count = 3)
    {
        var s = new CircleSettings { Style = style, Count = count };
        CircleGeometry.Build(s, t, arcs, dots);
    }

    public static TheoryData<CircleStyle> AllStyles()
    {
        var data = new TheoryData<CircleStyle>();
        foreach (var style in Enum.GetValues<CircleStyle>()) {
            data.Add(style);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllStyles))]
    public void EveryStyleDrawsSomethingSane(CircleStyle style)
    {
        var s = new CircleSettings { Style = style };
        foreach (var t in new[] { 0.0, 0.37, 5.5, 1e6 }) {
            CircleGeometry.Build(s, t, arcs, dots);
            Assert.NotEmpty(arcs);
            Assert.All(arcs, a => {
                Assert.InRange(a.Alpha, 0f, 1f);
                Assert.True(a.A1 > a.A0);
                Assert.True(a.Radius > 0f && a.Radius <= s.Extent);
                Assert.True(a.Width > 0f);
                Assert.True(float.IsFinite(a.A0) && float.IsFinite(a.A1));
            });
            Assert.All(dots, d => Assert.True(d.Offset.Length() <= s.Extent));
        }
    }

    [Fact]
    public void RingIsOneFullCircle()
    {
        Build(CircleStyle.Ring);
        var arc = Assert.Single(arcs);
        Assert.True(arc.IsFull);
        Assert.Empty(dots);
    }

    [Theory]
    [InlineData(CircleStyle.Dashes, 8, 8, 0)]
    [InlineData(CircleStyle.Ripple, 4, 4, 0)]
    [InlineData(CircleStyle.Orbit, 5, 1, 5)]
    public void CountedStylesUseTheCount(CircleStyle style, int count, int expectedArcs, int expectedDots)
    {
        Build(style, count: count);
        Assert.Equal(expectedArcs, arcs.Count);
        Assert.Equal(expectedDots, dots.Count);
        Assert.True(CircleSettings.UsesCount(style));
    }

    [Fact]
    public void DashesTurnOverTime()
    {
        Build(CircleStyle.Dashes, t: 0);
        var before = arcs[0].A0;
        Build(CircleStyle.Dashes, t: 0.5);
        Assert.NotEqual(before, arcs[0].A0);
    }

    [Fact]
    public void CometTailFadesBehindItsHead()
    {
        Build(CircleStyle.Comet);
        Assert.Single(dots);
        for (var i = 1; i < arcs.Count; i++) {
            Assert.True(arcs[i].Alpha <= arcs[i - 1].Alpha);
            Assert.True(arcs[i].A1 < arcs[i - 1].A1);
        }
    }

    [Fact]
    public void PrismArcsCarryTheirHues()
    {
        Build(CircleStyle.Prism);
        Assert.All(arcs, a => Assert.InRange(a.Hue, 0f, 360f));
        Assert.Equal(arcs.Count, arcs.Select(a => a.Hue).Distinct().Count());
    }

    [Fact]
    public void OtherStylesHaveNoHue()
    {
        Build(CircleStyle.Comet);
        Assert.All(arcs, a => Assert.True(a.Hue < 0f));
    }

    [Fact]
    public void ColourCycleTurnsTheHueAndKeepsAlpha()
    {
        var s = new CircleSettings { ColorCycle = true, Color = new(1f, 0f, 0f, 0.5f) };
        var a = CircleGeometry.BaseColor(s, 0);
        var b = CircleGeometry.BaseColor(s, 1);
        Assert.NotEqual(a, b);
        Assert.Equal(0.5f, b.W);
        s.ColorCycle = false;
        Assert.Equal(s.Color, CircleGeometry.BaseColor(s, 1));
    }

    [Fact]
    public void SegmentsAreBounded()
    {
        Assert.Equal(3, CircleGeometry.Segments(new CircleArc(1f, 0f, 0.01f, 1f, 1f)));
        Assert.Equal(128, CircleGeometry.Segments(new CircleArc(1000f, 0f, MathF.Tau, 1f, 1f)));
    }

    [Fact]
    public void PresetsSetTheLookAndKeepTheRules()
    {
        Assert.Equal(8, CirclePresets.All.Count);
        foreach (var preset in CirclePresets.All) {
            var s = new CircleSettings();
            var rules = s.Rules;
            rules.OnlyInSituations = true;
            preset.Apply(s);
            Assert.Same(rules, s.Rules);
            Assert.True(rules.OnlyInSituations);

            var copy = new CircleSettings { Style = s.Style, Radius = s.Radius };
            s.Sanitize();
            Assert.Equal(copy.Style, s.Style);
            Assert.Equal(copy.Radius, s.Radius);
        }
    }
}
