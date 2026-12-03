using System;
using System.Numerics;

namespace Lightmouse.Rendering;

/// <summary>Colour helpers (RGBA in 0..1). BCL only, tested.</summary>
public static class ColorMath
{
    /// <summary>Packs a colour the way ImGui wants it: 0xAABBGGRR (red in the low byte).</summary>
    public static uint Pack(Vector4 c)
    {
        static uint Byte(float v) => (uint)MathF.Round(Math.Clamp(float.IsFinite(v) ? v : 0f, 0f, 1f) * 255f);
        return Byte(c.X) | (Byte(c.Y) << 8) | (Byte(c.Z) << 16) | (Byte(c.W) << 24);
    }

    public static Vector4 WithAlpha(Vector4 c, float alpha) => c with { W = c.W * alpha };

    public static Vector4 Saturate(Vector4 c)
    {
        static float S(float v) => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f;
        return new Vector4(S(c.X), S(c.Y), S(c.Z), S(c.W));
    }

    /// <summary>Hue in degrees [0, 360), saturation and value in 0..1.</summary>
    public static (float H, float S, float V) ToHsv(Vector4 c)
    {
        var max = MathF.Max(c.X, MathF.Max(c.Y, c.Z));
        var min = MathF.Min(c.X, MathF.Min(c.Y, c.Z));
        var d = max - min;
        var s = max <= 0f ? 0f : d / max;
        if (d <= 1e-6f) {
            return (0f, s, max);
        }

        float h;
        if (max == c.X) {
            h = (c.Y - c.Z) / d;
        }
        else if (max == c.Y) {
            h = (c.Z - c.X) / d + 2f;
        }
        else {
            h = (c.X - c.Y) / d + 4f;
        }

        h *= 60f;
        if (h < 0f) {
            h += 360f;
        }

        return (h, s, max);
    }

    public static Vector4 FromHsv(float h, float s, float v, float alpha = 1f)
    {
        h %= 360f;
        if (h < 0f) {
            h += 360f;
        }

        var c = v * s;
        var x = c * (1f - MathF.Abs(h / 60f % 2f - 1f));
        var m = v - c;
        var (r, g, b) = (int)(h / 60f) switch
        {
            0 => (c, x, 0f),
            1 => (x, c, 0f),
            2 => (0f, c, x),
            3 => (0f, x, c),
            4 => (x, 0f, c),
            _ => (c, 0f, x),
        };
        return new Vector4(r + m, g + m, b + m, alpha);
    }

    /// <summary>
    /// The colour with its hue turned by <paramref name="degrees"/>. Greys and very dark colours have no hue to turn, so
    /// they get enough saturation and brightness to show the cycle.
    /// </summary>
    public static Vector4 HueShift(Vector4 c, float degrees)
    {
        var (h, s, v) = ToHsv(c);
        return FromHsv(h + degrees, MathF.Max(s, 0.6f), MathF.Max(v, 0.75f), c.W);
    }
}
