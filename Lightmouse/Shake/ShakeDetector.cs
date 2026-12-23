using System;
using System.Collections.Generic;
using System.Numerics;
using Lightmouse.Configuration;

namespace Lightmouse.Shake;

/// <summary>
/// Recognises a shake of the mouse: swings back and forth along one line. A swing ends where the pointer turns back,
/// once it has come back <see cref="TurnShare"/> of the swing size from the farthest point the swing reached, so a
/// wobble at the end of a swing is not a turn. The last <see cref="ShakeSettings.BackAndForths"/> swings are a shake
/// when they turned within <see cref="ShakeSettings.Within"/> seconds, each went back the way the one before came, the
/// swings each way are alike, and they average at least <see cref="ShakeSettings.SwingSize"/> × the screen's height
/// with none under half that average: one long swing can't make up for short ones. Pauses don't matter; a swing that
/// heads off another way starts the count again, and so does <see cref="Reset"/> (the overlay calls it on a click).
/// Fed the pointer once a frame. BCL only, tested.
/// </summary>
public sealed class ShakeDetector
{
    /// <summary>How far, as a share of the swing size, the pointer has to come back for a turn to count.</summary>
    public const float TurnShare = 0.25f;

    /// <summary>No swing of a shake may be shorter than this share of the shake's average swing.</summary>
    public const float MinSwingShare = 0.5f;

    /// <summary>Swings the same way must be at least this share of each other's length.</summary>
    public const float SameWayLength = 0.6f;

    // Each swing goes back at least 150 degrees from the one before; swings the same way head within 20 degrees.
    private const float Opposite = -0.866f;
    private const float SameWayHeading = 0.94f;

    // The run of swings so far, oldest first.
    private readonly List<Swing> swings = [];
    private bool started;

    // The swing under way: where it started, and the farthest point from there it has reached (and when).
    private Vector2 start;
    private Vector2 far;
    private double farTime;
    private double lastShake = double.NegativeInfinity;

    /// <summary>Swings in the current run, back and forth.</summary>
    public int Swings => swings.Count;

    /// <summary>Forgets the movement so far (a click, the camera turned, the pointer left the game), not the cooldown.</summary>
    public void Reset()
    {
        swings.Clear();
        started = false;
    }

    /// <param name="position">The pointer, in pixels.</param>
    /// <param name="now">Seconds, on any steady clock.</param>
    /// <param name="height">The screen's height in pixels, which swings are measured against.</param>
    /// <param name="s">The trigger settings.</param>
    /// <returns>True on the frame a shake is recognised (not again until the cooldown has passed).</returns>
    public bool Update(Vector2 position, double now, float height, ShakeSettings s)
    {
        if (!started) {
            (started, start, far, farTime) = (true, position, position, now);
            return false;
        }

        if (Vector2.DistanceSquared(position, start) > Vector2.DistanceSquared(far, start)) {
            (far, farTime) = (position, now); // still heading out
            return false;
        }

        var size = s.SwingSize * height;
        if (Vector2.Distance(position, far) < TurnShare * size) {
            return false; // a wobble, or a pause, not a turn (yet)
        }

        // The pointer has turned back: the swing ended at its farthest point, and the next one starts there. It joins the
        // swings that turned within the time before it, unless it heads off another way instead of going back.
        var (direction, length, turned) = (Vector2.Normalize(far - start), Vector2.Distance(start, far), farTime);
        (start, far, farTime) = (far, position, now);
        swings.RemoveAll(w => w.Turned < turned - s.Within);
        if (swings.Count > 0 && Vector2.Dot(swings[^1].Direction, direction) > Opposite) {
            swings.Clear();
        }

        swings.Add(new Swing(direction, length, turned, Opens: swings.Count == 0));
        if (swings.Count < s.BackAndForths || now - lastShake < s.Cooldown || !IsShake(swings.Count - s.BackAndForths, size)) {
            return false;
        }

        swings.Clear();
        lastShake = now;
        return true;
    }

    // Whether the swings from first on are a shake: long enough on average, none short, and the swings each way alike.
    private bool IsShake(int first, float size)
    {
        var (total, shortest) = (0f, float.MaxValue);
        for (var i = first; i < swings.Count; i++) {
            total += swings[i].Length;
            shortest = MathF.Min(shortest, swings[i].Length);
        }

        var average = total / (swings.Count - first);
        if (average < size || shortest < MinSwingShare * average) {
            return false;
        }

        for (var i = first; i < swings.Count; i++) {
            for (var j = i + 2; j < swings.Count; j += 2) {
                var (a, b) = (swings[i], swings[j]);
                if (Vector2.Dot(a.Direction, b.Direction) < SameWayHeading) {
                    return false;
                }

                // The swing a run opens with may be shorter: a shake often starts mid-way.
                var openingShorter = a.Opens && a.Length < b.Length;
                if (!openingShorter && MathF.Min(a.Length, b.Length) < SameWayLength * MathF.Max(a.Length, b.Length)) {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>One swing: which way it went (unit vector), how far (pixels), when it turned, and whether it opened a run.</summary>
    private readonly record struct Swing(Vector2 Direction, float Length, double Turned, bool Opens);
}
