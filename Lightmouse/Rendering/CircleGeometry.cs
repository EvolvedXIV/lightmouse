using System;
using System.Collections.Generic;
using System.Numerics;
using Lightmouse.Configuration;

namespace Lightmouse.Rendering;

/// <summary>An arc of the circle: angles in radians (clockwise on screen), alpha 0..1, hue in degrees or negative for none.</summary>
public readonly record struct CircleArc(float Radius, float A0, float A1, float Width, float Alpha, float Hue = -1f)
{
    public bool IsFull => A1 - A0 >= MathF.Tau - 1e-3f;
}

/// <summary>A filled dot, offset from the circle's centre.</summary>
public readonly record struct CircleDot(Vector2 Offset, float Radius, float Alpha);

/// <summary>
/// The shapes of each circle style at a moment in time, relative to the cursor. The renderer strokes them with glow,
/// outline and colour. BCL only, tested.
/// </summary>
public static class CircleGeometry
{
    private const int CometSegments = 40;
    private const int PrismSegments = 48;

    /// <summary>Animation time (seconds × speed) for one turn: the shapes turn 0.6 times a second at speed 1.</summary>
    private const double TurnTime = 5.0 / 3.0;

    /// <summary>Seconds for the hue to go round once with colour cycling at <see cref="CircleSettings.ColorCycleSpeed"/> 1.</summary>
    public const double HueCycle = 6.0;

    /// <summary>
    /// Animation time (seconds × speed) after which the shapes look exactly the same again, so one loop of frames can be
    /// drawn once and shown over and over; 0 if they never change. Colour cycling has its own clock
    /// (<see cref="HueLoopSeconds"/>).
    /// </summary>
    public static double LoopLength(CircleSettings s) => s.Speed > 0f ? ShapeLoop(s.Style, Math.Max(1, s.Count)) : 0;

    // Each style repeats once it has turned onto itself: the dashes, dots and ripples are alike, so a fraction of a turn.
    private static double ShapeLoop(CircleStyle style, int count) => style switch
    {
        CircleStyle.Ring => 0,
        CircleStyle.Pulse => 1.25,
        CircleStyle.Dashes or CircleStyle.Orbit => TurnTime / count,
        CircleStyle.Ripple => 1.0 / (0.7 * count),
        CircleStyle.Prism => 2 * TurnTime,
        _ => TurnTime,
    };

    /// <summary>Where in its loop the animation is at a time: 0 up to <see cref="LoopLength"/>, precise however long the game runs.</summary>
    public static double LoopTime(CircleSettings s, double seconds)
    {
        var loop = LoopLength(s);
        if (loop <= 0) {
            return 0;
        }

        var t = seconds * s.Speed % loop;
        return t < 0 ? t + loop : t;
    }

    /// <summary>Whether the colour turns: the prism has its own hues, so cycling doesn't change it.</summary>
    public static bool CyclesColor(CircleSettings s) => s.ColorCycle && s.Style != CircleStyle.Prism;

    /// <summary>Seconds for the hue to go round once; 0 if it doesn't turn.</summary>
    public static double HueLoopSeconds(CircleSettings s) => CyclesColor(s) ? HueCycle / s.ColorCycleSpeed : 0;

    /// <summary>Whether the style is whole rings (ring, pulse, ripple): the same all the way round, so cheap to draw.</summary>
    public static bool IsRings(CircleStyle style) => style is CircleStyle.Ring or CircleStyle.Pulse or CircleStyle.Ripple;

    public static void Build(CircleSettings s, double seconds, List<CircleArc> arcs, List<CircleDot> dots)
    {
        arcs.Clear();
        dots.Clear();

        var r = s.Radius;
        var w = s.Thickness;
        var t = (float)LoopTime(s, seconds);
        var rot = t * MathF.PI * 1.2f; // 0.6 turns per second at speed 1

        switch (s.Style) {
            case CircleStyle.Ring:
                arcs.Add(new CircleArc(r, 0f, MathF.Tau, w, 1f));
                break;

            case CircleStyle.Pulse: {
                var k = 0.5f + 0.5f * MathF.Sin(t * MathF.Tau * 0.8f);
                arcs.Add(new CircleArc(r * (1f + 0.12f * k), 0f, MathF.Tau, w, 0.5f + 0.5f * k));
                break;
            }

            case CircleStyle.Dashes: {
                var step = MathF.Tau / s.Count;
                for (var i = 0; i < s.Count; i++) {
                    var a0 = rot + i * step;
                    arcs.Add(new CircleArc(r, a0, a0 + step * 0.58f, w, 1f));
                }

                break;
            }

            case CircleStyle.Ripple:
                for (var i = 0; i < s.Count; i++) {
                    var p = (t * 0.7f + (float)i / s.Count) % 1f;
                    arcs.Add(new CircleArc(r * (0.3f + 0.9f * p), 0f, MathF.Tau, w, MathF.Pow(1f - p, 1.4f)));
                }

                break;

            case CircleStyle.Comet: {
                const float span = MathF.Tau * 0.8f;
                const float step = span / CometSegments;
                for (var i = 0; i < CometSegments; i++) {
                    var a1 = rot - i * step;
                    var f = (float)i / CometSegments;
                    arcs.Add(new CircleArc(r, a1 - step - 0.02f, a1, w * (1f - f * 0.5f), MathF.Pow(1f - f, 1.6f)));
                }

                dots.Add(new CircleDot(new Vector2(MathF.Cos(rot), MathF.Sin(rot)) * r, w * 0.9f, 1f));
                break;
            }

            case CircleStyle.Orbit:
                arcs.Add(new CircleArc(r, 0f, MathF.Tau, 1f, 0.35f));
                for (var i = 0; i < s.Count; i++) {
                    var a = rot + i * MathF.Tau / s.Count;
                    dots.Add(new CircleDot(new Vector2(MathF.Cos(a), MathF.Sin(a)) * r, w * 0.8f + 1f, 1f));
                }

                break;

            case CircleStyle.TwinArcs: {
                var inner = MathF.Max(2f, r - w - 4f);
                foreach (var offset in new[] { 0f, MathF.PI }) {
                    var a0 = rot + offset;
                    arcs.Add(new CircleArc(r, a0, a0 + MathF.Tau * 0.3f, w, 1f));
                    var b0 = -rot * 1.5f + offset; // 1.5: back in place after the outer arcs' turn
                    arcs.Add(new CircleArc(inner, b0, b0 + MathF.Tau * 0.17f, MathF.Max(1f, w * 0.6f), 0.8f));
                }

                break;
            }

            case CircleStyle.Prism: {
                const float step = MathF.Tau / PrismSegments;
                for (var i = 0; i < PrismSegments; i++) {
                    var a0 = i * step + rot * 0.5f;
                    arcs.Add(new CircleArc(r, a0, a0 + step + 0.02f, w, 1f, 360f * i / PrismSegments));
                }

                break;
            }
        }
    }

    /// <summary>The ring's colour at a moment: its own, or turning through the hues when colour cycling is on.</summary>
    public static Vector4 BaseColor(CircleSettings s, double seconds) =>
        CyclesColor(s) ? ColorMath.HueShift(s.Color, (float)(seconds * s.ColorCycleSpeed * (360.0 / HueCycle) % 360.0)) : s.Color;

    /// <summary>Line segments to use for an arc, so that each is about 2.5 pixels long.</summary>
    public static int Segments(CircleArc arc) =>
        Math.Clamp((int)(arc.Radius * MathF.Abs(arc.A1 - arc.A0) / 2.5f), 3, 128);
}

/// <summary>Ready-made looks for the circle, the same as on the preview page.</summary>
public static class CirclePresets
{
    public sealed record Preset(string Name, string Note, Action<CircleSettings> Apply);

    private static readonly Vector4 Ink = new(0.08f, 0.086f, 0.106f, 1f);

    public static readonly IReadOnlyList<Preset> All =
    [
        new("Spotlight", "Still ring, see-through disc inside", s => Set(s, CircleStyle.Ring, 30f, 2f, 1f, 3, Hex(0xffffff), 1f, 0f, fill: new Vector4(1f, 1f, 1f, 0.16f))),
        new("Heartbeat", "Breathes in size and brightness", s => Set(s, CircleStyle.Pulse, 24f, 3f, 1f, 3, Hex(0xff4d5e), 0f, 8f)),
        new("Spinner", "Dashes turning around the cursor", s => Set(s, CircleStyle.Dashes, 24f, 3f, 1f, 8, Hex(0xffd23f), 1f, 0f)),
        new("Sonar", "Rings grow outward and fade", s => Set(s, CircleStyle.Ripple, 30f, 2f, 0.8f, 3, Hex(0x3de0ff), 0f, 4f)),
        new("Comet", "A bright head with a fading tail", s => Set(s, CircleStyle.Comet, 26f, 3f, 1f, 3, Hex(0xc8f53c), 1f, 8f)),
        new("Satellites", "Dots orbiting on a faint track", s => Set(s, CircleStyle.Orbit, 26f, 3f, 0.8f, 3, Hex(0xff8a3d), 1f, 4f)),
        new("Twin arcs", "Two arcs, inner pair turns back", s => Set(s, CircleStyle.TwinArcs, 26f, 3f, 1f, 3, Hex(0xb48cff), 1f, 0f)),
        new("Prism", "Rainbow ring, slowly turning", s => Set(s, CircleStyle.Prism, 26f, 4f, 0.6f, 3, Hex(0xffffff), 0f, 6f)),
    ];

    private static void Set(CircleSettings s, CircleStyle style, float radius, float thickness, float speed, int count,
                            Vector4 color, float outline, float glow, Vector4? fill = null)
    {
        s.Style = style;
        s.Radius = radius;
        s.Thickness = thickness;
        s.Speed = speed;
        s.Count = count;
        s.Color = color;
        s.ColorCycle = false;
        s.OutlineColor = Ink;
        s.OutlineWidth = outline;
        s.FillColor = fill ?? new Vector4(1f, 1f, 1f, 0f);
        s.Glow = glow;
    }

    private static Vector4 Hex(int rgb) =>
        new(((rgb >> 16) & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, (rgb & 0xff) / 255f, 1f);
}
