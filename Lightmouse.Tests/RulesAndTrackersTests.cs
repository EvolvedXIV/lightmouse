using System.Numerics;
using Lightmouse.Configuration;
using Lightmouse.Input;
using Lightmouse.Rendering;
using Xunit;

namespace Lightmouse.Tests;

public class RulesTests
{
    private static GameSituation Situation(bool combat = false, bool duty = false, bool pvp = false, bool weapon = false,
                                           bool rotating = false, double still = 0) =>
        new(combat, duty, pvp, weapon, rotating, still);

    [Fact]
    public void DefaultsShowAlwaysExceptWhileRotating()
    {
        var rules = new VisibilityRules();
        Assert.True(rules.Allows(Situation()));
        Assert.True(rules.Allows(Situation(combat: true, still: 100)));
        Assert.False(rules.Allows(Situation(rotating: true)));
    }

    [Fact]
    public void SituationsCombineWithOr()
    {
        var rules = new VisibilityRules { OnlyInSituations = true, InCombat = true, InDuty = true, Rotation = RotationFilter.Either };
        Assert.False(rules.Allows(Situation()));
        Assert.True(rules.Allows(Situation(combat: true)));
        Assert.True(rules.Allows(Situation(duty: true)));
        Assert.True(rules.Allows(Situation(combat: true, duty: true)));
        Assert.False(rules.Allows(Situation(pvp: true, weapon: true)));
    }

    [Fact]
    public void NoSituationTickedNeverShows()
    {
        var rules = new VisibilityRules { OnlyInSituations = true };
        Assert.False(rules.AnySituationTicked);
        Assert.False(rules.Allows(Situation(combat: true, duty: true, pvp: true, weapon: true)));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void OutOfCombat(bool inCombat, bool expected)
    {
        var rules = new VisibilityRules { OnlyInSituations = true, OutOfCombat = true };
        Assert.Equal(expected, rules.Allows(Situation(combat: inCombat)));
    }

    [Fact]
    public void PvPAndWeapon()
    {
        var rules = new VisibilityRules { OnlyInSituations = true, InPvP = true, WeaponDrawn = true };
        Assert.True(rules.Allows(Situation(pvp: true)));
        Assert.True(rules.Allows(Situation(weapon: true)));
        Assert.False(rules.Allows(Situation(combat: true)));
    }

    [Theory]
    [InlineData(RotationFilter.Either, false, true)]
    [InlineData(RotationFilter.Either, true, true)]
    [InlineData(RotationFilter.NotWhileRotating, false, true)]
    [InlineData(RotationFilter.NotWhileRotating, true, false)]
    [InlineData(RotationFilter.OnlyWhileRotating, false, false)]
    [InlineData(RotationFilter.OnlyWhileRotating, true, true)]
    public void RotationFilterApplies(RotationFilter filter, bool rotating, bool expected) =>
        Assert.Equal(expected, new VisibilityRules { Rotation = filter }.Allows(Situation(rotating: rotating)));

    [Fact]
    public void FiltersCombineWithAndWithSituations()
    {
        var rules = new VisibilityRules
        {
            OnlyInSituations = true, InCombat = true, OnlyAfterMoving = true, SecondsAfterMoving = 2f,
        };
        Assert.True(rules.Allows(Situation(combat: true, still: 1)));
        Assert.False(rules.Allows(Situation(combat: true, still: 3)));
        Assert.False(rules.Allows(Situation(combat: false, still: 1)));
        Assert.False(rules.Allows(Situation(combat: true, rotating: true, still: 1)));
    }

    [Fact]
    public void TurningTheCameraNeverCountsAsStill()
    {
        // The dot shows, the circle stays with it: the idle timer must not hide it.
        var rules = new VisibilityRules { Rotation = RotationFilter.Either, OnlyAfterMoving = true, SecondsAfterMoving = 2f };
        Assert.True(rules.Allows(Situation(rotating: true, still: 60)));
        Assert.False(rules.Allows(Situation(rotating: false, still: 60)));

        rules.Rotation = RotationFilter.NotWhileRotating;
        Assert.False(rules.Allows(Situation(rotating: true, still: 0)));
    }

    [Fact]
    public void SanitizeClampsAndRepairs()
    {
        var c = new CircleSettings
        {
            Radius = 1e6f, Thickness = float.NaN, Speed = -3f, Count = 99, Glow = -1f, Style = (CircleStyle)77,
            Color = new Vector4(2f, -1f, float.NaN, 0.5f), Rules = null!,
        };
        c.Sanitize();
        Assert.Equal(CircleSettings.MaxRadius, c.Radius);
        Assert.Equal(3f, c.Thickness);
        Assert.Equal(CircleSettings.MinSpeed, c.Speed);
        Assert.Equal(CircleSettings.MaxCount, c.Count);
        Assert.Equal(0f, c.Glow);
        Assert.Equal(CircleStyle.Comet, c.Style);
        Assert.Equal(new Vector4(1f, 0f, 0f, 0.5f), c.Color);
        Assert.NotNull(c.Rules);

        var cursor = new CursorSettings { Size = 1f, OutlineWidth = 99f, Shape = (ArrowShape)5 };
        cursor.Sanitize();
        Assert.Equal(CursorSettings.MinSize, cursor.Size);
        Assert.Equal(CursorSettings.MaxOutline, cursor.OutlineWidth);
        Assert.Equal(ArrowShape.Classic, cursor.Shape);

        var debug = new DebugSettings { RotationSignal = (RotationSignal)9 };
        debug.Sanitize();
        Assert.Equal(RotationSignal.Auto, debug.RotationSignal);
    }
}

public class TrackerTests
{
    [Fact]
    public void PressOverTheWorldThenHiddenCursorIsRotationAtThePressPoint()
    {
        var t = new RotationTracker();
        t.Update(false, false, new Vector2(100, 100));
        t.Update(true, false, new Vector2(120, 130)); // pressed; the game hides the cursor a frame later
        Assert.False(t.Rotating);
        t.Update(true, true, new Vector2(400, 300));  // the game moved the hidden cursor around
        Assert.True(t.Rotating);
        Assert.Equal(new Vector2(120, 130), t.Anchor);
        t.Update(false, false, new Vector2(120, 130));
        Assert.False(t.Rotating);
    }

    [Fact]
    public void DraggingAWindowIsNotRotation()
    {
        var t = new RotationTracker();
        t.Update(true, false, new Vector2(10, 10));
        t.Update(true, false, new Vector2(50, 10));
        Assert.False(t.Rotating);
    }

    [Fact]
    public void EachPressHasItsOwnAnchor()
    {
        var t = new RotationTracker();
        t.Update(true, true, new Vector2(1, 1));
        t.Update(false, false, new Vector2(5, 5));
        t.Update(true, true, new Vector2(9, 9));
        Assert.Equal(new Vector2(9, 9), t.Anchor);
    }

    [Fact]
    public void TouchCountsAsAMove()
    {
        var m = new MovementTracker();
        m.Update(new Vector2(0, 0), 0);
        m.Touch(new Vector2(0, 0), 10);
        Assert.Equal(1, m.SecondsSinceMoved(11), 6);
        m.Update(new Vector2(0.5f, 0), 12); // after the camera stops: jitter still doesn't count
        Assert.Equal(3, m.SecondsSinceMoved(13), 6);
    }

    [Fact]
    public void MovementCountsOnlyRealMoves()
    {
        var m = new MovementTracker();
        m.Update(new Vector2(0, 0), 0);
        Assert.True(double.IsPositiveInfinity(m.SecondsSinceMoved(1)));
        m.Update(new Vector2(0.5f, 0), 1);
        Assert.True(double.IsPositiveInfinity(m.SecondsSinceMoved(2)));
        m.Update(new Vector2(5, 0), 2);
        Assert.Equal(1, m.SecondsSinceMoved(3), 6);
        m.Update(new Vector2(5.4f, 0.4f), 4);
        Assert.Equal(3, m.SecondsSinceMoved(5), 6);
    }
}

public class ColorMathTests
{
    [Fact]
    public void PackPutsRedInTheLowByte()
    {
        Assert.Equal(0xFF0000FFu, ColorMath.Pack(new Vector4(1, 0, 0, 1)));
        Assert.Equal(0x80FF0000u, ColorMath.Pack(new Vector4(0, 0, 1, 128 / 255f)));
        Assert.Equal(0u, ColorMath.Pack(new Vector4(float.NaN, -1, 0, 0)));
    }

    [Theory]
    [InlineData(1f, 0f, 0f)]
    [InlineData(0.2f, 0.6f, 0.9f)]
    [InlineData(0.784f, 0.961f, 0.235f)]
    [InlineData(0.5f, 0.5f, 0.5f)]
    public void HsvRoundTrips(float r, float g, float b)
    {
        var c = new Vector4(r, g, b, 0.7f);
        var (h, s, v) = ColorMath.ToHsv(c);
        var back = ColorMath.FromHsv(h, s, v, c.W);
        Assert.Equal(c.X, back.X, 3);
        Assert.Equal(c.Y, back.Y, 3);
        Assert.Equal(c.Z, back.Z, 3);
        Assert.Equal(c.W, back.W, 3);
    }

    [Fact]
    public void HueShiftTurnsRedToGreenAndColoursGreys()
    {
        var green = ColorMath.HueShift(new Vector4(1, 0, 0, 1), 120f);
        Assert.Equal(0f, green.X, 3);
        Assert.Equal(1f, green.Y, 3);

        var fromWhite = ColorMath.HueShift(new Vector4(1, 1, 1, 1), 0f);
        Assert.True(ColorMath.ToHsv(fromWhite).S >= 0.6f - 1e-4f);
    }
}
