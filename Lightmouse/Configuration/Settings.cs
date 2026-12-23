using System;
using System.Numerics;
using Lightmouse.Rendering;

namespace Lightmouse.Configuration;

// Only the BCL here: the tests compile this file without Dalamud. Saved settings store enums by number, so new values
// go at the end.

/// <summary>Outline of the cursor arrow.</summary>
public enum ArrowShape
{
    Classic,
    Slim,
    Dart,
}

/// <summary>How the circle around the cursor looks and moves.</summary>
public enum CircleStyle
{
    Ring,
    Pulse,
    Dashes,
    Ripple,
    Comet,
    Orbit,
    TwinArcs,
    Prism,
}

/// <summary>Whether the circle shows while the camera is being turned with a mouse button.</summary>
public enum RotationFilter
{
    Either,
    NotWhileRotating,
    OnlyWhileRotating,
}

/// <summary>What plays when the mouse is shaken.</summary>
public enum ShakeEffectType
{
    /// <summary>Rays arc in from the screen's edges and break into sparks around the pointer.</summary>
    Teraflare,

    /// <summary>The screen dims, except a spotlight that closes in on the pointer.</summary>
    Dim,

    /// <summary>A ring starts outside the screen and shrinks onto the pointer.</summary>
    ShrinkingCircle,
}

/// <summary>How camera rotation is recognised. Testing aid: the game's behaviour is not confirmed yet.</summary>
public enum RotationSignal
{
    /// <summary>A button is held and the game has hidden its cursor (<see cref="CursorHidden"/>).</summary>
    Auto,
    CursorHidden,
    AtkCursorHidden,
    DragButtons,
    ButtonHeld,
}

internal static class Colors
{
    public static readonly Vector4 White = new(1f, 1f, 1f, 1f);
    public static readonly Vector4 Ink = new(0.08f, 0.086f, 0.106f, 1f);
    public static readonly Vector4 Chartreuse = new(0.784f, 0.961f, 0.235f, 1f);
}

/// <summary>The recoloured hardware cursor (the game's normal arrow).</summary>
[Serializable]
public sealed class CursorSettings
{
    public const float MinSize = 12f;
    public const float MaxSize = 96f;
    public const float MaxOutline = 4f;
    public const float DefaultSize = 22f;

    public bool Enabled = true;
    public ArrowShape Shape = ArrowShape.Classic;

    /// <summary>Use the height of the game's own arrow (measured from its cursor image) instead of <see cref="Size"/>.</summary>
    public bool MatchGameSize = true;

    /// <summary>Height of the arrow in pixels, outline not included.</summary>
    public float Size = DefaultSize;

    public float OutlineWidth = 1.5f;
    public Vector4 Fill = Colors.White;
    public Vector4 Outline = Colors.Ink;
    public bool Shadow = true;

    public void Sanitize()
    {
        if (!Enum.IsDefined(Shape)) {
            Shape = ArrowShape.Classic;
        }

        Size = Clamp(Size, MinSize, MaxSize, DefaultSize);
        OutlineWidth = Clamp(OutlineWidth, 0f, MaxOutline, 1.5f);
        Fill = ColorMath.Saturate(Fill);
        Outline = ColorMath.Saturate(Outline);
    }

    internal static float Clamp(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}

/// <summary>The dot drawn where the cursor was while the camera is turned.</summary>
[Serializable]
public sealed class DotSettings
{
    public const float MinSize = 2f;
    public const float MaxSize = 32f;
    public const float MaxOutline = 4f;

    public bool Enabled = true;

    /// <summary>Diameter in pixels, outline not included.</summary>
    public float Size = 7f;

    public float OutlineWidth = 1.5f;
    public Vector4 Fill = Colors.White;
    public Vector4 Outline = Colors.Ink;

    public void Sanitize()
    {
        Size = CursorSettings.Clamp(Size, MinSize, MaxSize, 7f);
        OutlineWidth = CursorSettings.Clamp(OutlineWidth, 0f, MaxOutline, 1.5f);
        Fill = ColorMath.Saturate(Fill);
        Outline = ColorMath.Saturate(Outline);
    }
}

/// <summary>The animated circle around the cursor.</summary>
[Serializable]
public sealed class CircleSettings
{
    public const float MinRadius = 6f;
    public const float MaxRadius = 120f;
    public const float MinThickness = 0.5f;
    public const float MaxThickness = 12f;
    public const float MinSpeed = 0f;
    public const float MaxSpeed = 4f;
    public const float MinColorSpeed = 0.1f;
    public const float MaxColorSpeed = 4f;
    public const int MinCount = 2;
    public const int MaxCount = 16;
    public const float MaxOutline = 4f;
    public const float MaxGlow = 24f;

    public bool Enabled = true;
    public CircleStyle Style = CircleStyle.Comet;
    public float Radius = 26f;
    public float Thickness = 3f;

    /// <summary>Animation speed, 1 = normal, 0 = still.</summary>
    public float Speed = 1f;

    /// <summary>Dashes, orbiting dots or ripple rings.</summary>
    public int Count = 3;

    public Vector4 Color = Colors.Chartreuse;

    /// <summary>Turns the colour's hue over time.</summary>
    public bool ColorCycle;

    /// <summary>How fast the hue turns, on its own (not tied to <see cref="Speed"/>): 1 = once every 6 seconds.</summary>
    public float ColorCycleSpeed = 1f;

    public Vector4 OutlineColor = Colors.Ink;
    public float OutlineWidth = 1f;

    /// <summary>See-through disc inside the ring; alpha 0 draws nothing.</summary>
    public Vector4 FillColor = new(1f, 1f, 1f, 0f);

    /// <summary>Width of the soft glow around the shapes, in pixels; 0 = none.</summary>
    public float Glow = 8f;

    public VisibilityRules Rules = new();

    /// <summary>A copy to draw from on another thread while the settings window changes this one.</summary>
    public CircleSettings Clone() => (CircleSettings)MemberwiseClone();

    /// <summary>Whether <see cref="Count"/> matters for <see cref="Style"/>.</summary>
    public static bool UsesCount(CircleStyle style) => style is CircleStyle.Dashes or CircleStyle.Orbit or CircleStyle.Ripple;

    /// <summary>Furthest any part of the circle reaches from its centre, glow and outline included.</summary>
    public float Extent => Radius * 1.25f + Thickness + OutlineWidth + Glow + 2f;

    public void Sanitize()
    {
        if (!Enum.IsDefined(Style)) {
            Style = CircleStyle.Comet;
        }

        Radius = CursorSettings.Clamp(Radius, MinRadius, MaxRadius, 26f);
        Thickness = CursorSettings.Clamp(Thickness, MinThickness, MaxThickness, 3f);
        Speed = CursorSettings.Clamp(Speed, MinSpeed, MaxSpeed, 1f);
        ColorCycleSpeed = CursorSettings.Clamp(ColorCycleSpeed, MinColorSpeed, MaxColorSpeed, 1f);
        Count = Math.Clamp(Count, MinCount, MaxCount);
        OutlineWidth = CursorSettings.Clamp(OutlineWidth, 0f, MaxOutline, 1f);
        Glow = CursorSettings.Clamp(Glow, 0f, MaxGlow, 8f);
        Color = ColorMath.Saturate(Color);
        OutlineColor = ColorMath.Saturate(OutlineColor);
        FillColor = ColorMath.Saturate(FillColor);
        Rules ??= new VisibilityRules();
        Rules.Sanitize();
    }

    /// <summary>Everything that changes how the circle looks, to tell when frames drawn earlier are still right.</summary>
    public CircleLook Look => new(Style, Radius, Thickness, Speed, Count, Color, ColorCycle, ColorCycleSpeed, OutlineColor,
                                  OutlineWidth, FillColor, Glow);

    public void CopyLookFrom(CircleSettings other)
    {
        Style = other.Style;
        Radius = other.Radius;
        Thickness = other.Thickness;
        Speed = other.Speed;
        Count = other.Count;
        Color = other.Color;
        ColorCycle = other.ColorCycle;
        ColorCycleSpeed = other.ColorCycleSpeed;
        OutlineColor = other.OutlineColor;
        OutlineWidth = other.OutlineWidth;
        FillColor = other.FillColor;
        Glow = other.Glow;
    }
}

/// <summary>Shaking the mouse plays an effect that shows where the pointer is.</summary>
[Serializable]
public sealed class ShakeSettings
{
    public const int MinBackAndForths = 2;
    public const int MaxBackAndForths = 6;
    public const float MinWithin = 0.3f;
    public const float MaxWithin = 1.2f;
    public const float MinSwingSize = 0.02f;
    public const float MaxSwingSize = 0.2f;
    public const float MinCooldown = 0.5f;
    public const float MaxCooldown = 5f;
    public const int MinRays = 3;
    public const int MaxRays = 16;
    public const float MinFlightTime = 0.25f;
    public const float MaxFlightTime = 1.5f;
    public const float MaxSpread = 0.6f;
    public const float MinDimCloseTime = 0.1f;
    public const float MaxDimCloseTime = 1.5f;
    public const float MinDimCircleSize = 0.05f;
    public const float MaxDimCircleSize = 0.5f;
    public const float MinDimStrength = 0.1f;
    public const float MaxDimStrength = 1f;

    public bool Enabled = true;
    public ShakeEffectType Effect = ShakeEffectType.Teraflare;

    /// <summary>Swings back and forth that make a shake, each ending where the pointer turns back.</summary>
    public int BackAndForths = 3;

    /// <summary>Seconds the swings' turns must fall within.</summary>
    public float Within = 0.6f;

    /// <summary>How far the swings must go on average before they turn back, as a share of the screen's height.</summary>
    public float SwingSize = 0.08f;

    /// <summary>Seconds after one shake before another plays the effect again.</summary>
    public float Cooldown = 1.5f;

    /// <summary>Teraflare: how many rays.</summary>
    public int Rays = 6;

    /// <summary>Teraflare: seconds a ray takes from the edge of the screen to the pointer.</summary>
    public float FlightTime = 0.6f;

    /// <summary>Teraflare: seconds between the first ray's arrival and the last's.</summary>
    public float Spread = 0.2f;

    /// <summary>Dim the screen: seconds the dim takes to close in from the screen's edges to the circle round the pointer.</summary>
    public float DimCloseTime = 0.45f;

    /// <summary>Dim the screen: the clear circle round the pointer, across, as a share of the screen's height.</summary>
    public float DimCircleSize = 1f / 6f;

    /// <summary>Dim the screen: how dark the screen gets outside the circle, 0 to 1.</summary>
    public float DimStrength = 0.4f;

    public void Sanitize()
    {
        if (!Enum.IsDefined(Effect)) {
            Effect = ShakeEffectType.Teraflare;
        }

        BackAndForths = Math.Clamp(BackAndForths, MinBackAndForths, MaxBackAndForths);
        Within = CursorSettings.Clamp(Within, MinWithin, MaxWithin, 0.6f);
        SwingSize = CursorSettings.Clamp(SwingSize, MinSwingSize, MaxSwingSize, 0.08f);
        Cooldown = CursorSettings.Clamp(Cooldown, MinCooldown, MaxCooldown, 1.5f);
        Rays = Math.Clamp(Rays, MinRays, MaxRays);
        FlightTime = CursorSettings.Clamp(FlightTime, MinFlightTime, MaxFlightTime, 0.6f);
        Spread = CursorSettings.Clamp(Spread, 0f, MaxSpread, 0.2f);
        DimCloseTime = CursorSettings.Clamp(DimCloseTime, MinDimCloseTime, MaxDimCloseTime, 0.45f);
        DimCircleSize = CursorSettings.Clamp(DimCircleSize, MinDimCircleSize, MaxDimCircleSize, 1f / 6f);
        DimStrength = CursorSettings.Clamp(DimStrength, MinDimStrength, MaxDimStrength, 0.4f);
    }
}

/// <summary>See <see cref="CircleSettings.Look"/>.</summary>
public readonly record struct CircleLook(
    CircleStyle Style, float Radius, float Thickness, float Speed, int Count, Vector4 Color, bool ColorCycle,
    float ColorCycleSpeed, Vector4 OutlineColor, float OutlineWidth, Vector4 FillColor, float Glow);

/// <summary>What the game is doing, as far as the visibility rules care.</summary>
public readonly record struct GameSituation(
    bool InCombat,
    bool InDuty,
    bool InPvP,
    bool WeaponDrawn,
    bool Rotating,
    double SecondsSinceMoved);

/// <summary>When the circle shows.</summary>
[Serializable]
public sealed class VisibilityRules
{
    public const float MinSecondsAfterMoving = 0.5f;
    public const float MaxSecondsAfterMoving = 30f;

    /// <summary>False: always (subject to the filters below). True: only when one of the ticked situations applies.</summary>
    public bool OnlyInSituations;

    public bool InCombat;
    public bool InDuty;
    public bool InPvP;
    public bool WeaponDrawn;
    public bool OutOfCombat;

    public RotationFilter Rotation = RotationFilter.NotWhileRotating;

    public bool OnlyAfterMoving;
    public float SecondsAfterMoving = 2f;

    public bool AnySituationTicked => InCombat || InDuty || InPvP || WeaponDrawn || OutOfCombat;

    public bool Allows(in GameSituation s)
    {
        if (OnlyInSituations) {
            var any = (InCombat && s.InCombat)
                      || (InDuty && s.InDuty)
                      || (InPvP && s.InPvP)
                      || (WeaponDrawn && s.WeaponDrawn)
                      || (OutOfCombat && !s.InCombat);
            if (!any) {
                return false;
            }
        }

        if (Rotation == RotationFilter.NotWhileRotating && s.Rotating) {
            return false;
        }

        if (Rotation == RotationFilter.OnlyWhileRotating && !s.Rotating) {
            return false;
        }

        // Turning the camera moves the mouse even though the pointer stays put: never "still" then.
        return !OnlyAfterMoving || s.Rotating || s.SecondsSinceMoved <= SecondsAfterMoving;
    }

    public void Sanitize()
    {
        if (!Enum.IsDefined(Rotation)) {
            Rotation = RotationFilter.NotWhileRotating;
        }

        SecondsAfterMoving = CursorSettings.Clamp(SecondsAfterMoving, MinSecondsAfterMoving, MaxSecondsAfterMoving, 2f);
    }
}
