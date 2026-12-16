using System;
using System.Collections.Generic;

namespace Lightmouse.Shake;

/// <summary>A point on a path and the heading there (radians, screen coordinates: y down).</summary>
public readonly record struct Pose(double X, double Y, double Th);

/// <summary>
/// One circular arc of a ray's path: from (X, Y) heading <see cref="Th"/>, turning <see cref="S"/> (+1 towards larger
/// angles, -1 towards smaller) with radius <see cref="R"/>, for <see cref="Len"/> pixels. A ray's path is one or two arcs,
/// never a straight piece.
/// </summary>
public readonly record struct Arc(double X, double Y, double Th, int S, double R, double Len);

/// <summary>The screen edge a ray comes in from.</summary>
public enum Edge
{
    Top,
    Left,
    Right,
    Bottom,
}

/// <summary>Where a ray enters (just off its edge) and its path to the pointer.</summary>
public sealed record RayPlan(Edge Edge, double X, double Y, Arc[] Path);

/// <summary>Arcs, and planning the rays' paths. BCL only, tested.</summary>
public static class RayPaths
{
    /// <summary>Half the turn of a single arc, at least: about 29 degrees in all, so a ray visibly curves.</summary>
    public const double MinBend = 0.25;

    /// <summary>The most any planned arc turns, about 110 degrees: an arch, not a hook.</summary>
    public const double MaxBend = 1.9;

    /// <summary>How far outside the screen a ray starts, in pixels, so its start is never seen.</summary>
    public const double Outside = 24;

    public static double AngleDiff(double a, double b) => Math.Atan2(Math.Sin(a - b), Math.Cos(a - b));

    /// <summary>The point <paramref name="l"/> pixels along an arc.</summary>
    public static Pose PointOn(in Arc a, double l)
    {
        var th = a.Th + a.S * l / a.R;
        var cx = a.X - a.S * a.R * Math.Sin(a.Th);
        var cy = a.Y + a.S * a.R * Math.Cos(a.Th);
        return new Pose(cx + a.S * a.R * Math.Sin(th), cy - a.S * a.R * Math.Cos(th), th);
    }

    public static double Length(IReadOnlyList<Arc> path)
    {
        var sum = 0.0;
        foreach (var a in path) {
            sum += a.Len;
        }

        return sum;
    }

    /// <summary>The point <paramref name="s"/> pixels along a path (its end beyond that).</summary>
    public static Pose PointAt(IReadOnlyList<Arc> path, double s)
    {
        foreach (var a in path) {
            if (s <= a.Len) {
                return PointOn(a, Math.Max(0, s));
            }

            s -= a.Len;
        }

        var last = path[^1];
        return PointOn(last, last.Len);
    }

    /// <summary>
    /// The one arc that leaves <paramref name="p"/> and passes through (qx, qy): the target sits at angle phi off the
    /// heading, the arc turns 2 phi with radius distance / (2 sin phi). Straight ahead would be a line, so it is kept a
    /// hair off it.
    /// </summary>
    public static Arc ArcTo(Pose p, double qx, double qy)
    {
        var dx = qx - p.X;
        var dy = qy - p.Y;
        var phi = AngleDiff(Math.Atan2(dy, dx), p.Th);
        if (Math.Abs(phi) < 1e-4) {
            phi = phi < 0 ? -1e-4 : 1e-4;
        }

        var r = Math.Max(1e-6, Math.Sqrt(dx * dx + dy * dy) / (2 * Math.Abs(Math.Sin(phi))));
        return new Arc(p.X, p.Y, p.Th, Math.Sign(phi), r, r * 2 * Math.Abs(phi));
    }

    /// <summary>
    /// A path from <paramref name="p"/> that hits (qx, qy) whatever it takes: one arc, or, when the target is behind, a
    /// hard turn towards it first. Turns can be as tight as needed: a ray never misses.
    /// </summary>
    public static Arc[] HitPath(Pose p, double qx, double qy)
    {
        var phi = AngleDiff(Math.Atan2(qy - p.Y, qx - p.X), p.Th);
        if (Math.Abs(phi) <= 1.75) {
            return [ArcTo(p, qx, qy)];
        }

        var r = Math.Max(6, Math.Sqrt((qx - p.X) * (qx - p.X) + (qy - p.Y) * (qy - p.Y)) * 0.3);
        var turn = new Arc(p.X, p.Y, p.Th, Math.Sign(phi), r, r * (Math.Abs(phi) - 1));
        return [turn, ArcTo(PointOn(turn, turn.Len), qx, qy)];
    }

    /// <summary>
    /// One ray's path to the pointer at (tx, ty) on a <paramref name="width"/> by <paramref name="height"/> screen. It
    /// enters from just off its edge heading inwards (within about 80 degrees of straight in), as a single arc or, for
    /// some rays, an S of two arcs turning opposite ways. Arcs are never tighter than <paramref name="minRadius"/> times
    /// the height; a single arc turns between about 29 and 110 degrees, an S's second arc at least about 17. After 20
    /// tries without such a path from its own edge, it may enter from another.
    /// </summary>
    public static RayPlan Plan(Edge edge, double width, double height, double tx, double ty, double minRadius, double randomness,
                               Random rand)
    {
        var minR = minRadius * height;
        RayPlan? best = null;
        var bestScore = double.MaxValue;
        var bestOk = false;
        for (var tries = 0; tries < 40 && !bestOk; tries++) {
            var e = tries < 20 ? edge : (Edge)rand.Next(4);
            var along = 0.04 + 0.92 * rand.NextDouble();
            var (ex, ey) = e switch
            {
                Edge.Top => (width * along, -Outside),
                Edge.Bottom => (width * along, height + Outside),
                Edge.Left => (-Outside, height * along),
                _ => (width + Outside, height * along),
            };
            var inward = e switch
            {
                Edge.Top => Math.PI / 2,
                Edge.Bottom => -Math.PI / 2,
                Edge.Left => 0,
                _ => Math.PI,
            };
            var d = Math.Sqrt((tx - ex) * (tx - ex) + (ty - ey) * (ty - ey));
            var chord = Math.Atan2(ty - ey, tx - ex);
            Arc[] path;
            if (rand.NextDouble() < 0.35 * randomness) {
                // An S: aims off to one side, swings across the line to the pointer, and turns back onto it.
                var s = rand.NextDouble() < 0.5 ? -1 : 1;
                var r = minR * (1 + rand.NextDouble() * randomness);
                var first = new Arc(ex, ey, chord - s * (0.1 + 0.3 * rand.NextDouble()), s, r, r * (0.25 + 0.45 * rand.NextDouble()));
                var second = ArcTo(PointOn(first, first.Len), tx, ty);
                if (second.S == s || second.R < minR || second.R > 3 * height || second.Len / second.R < 0.3) {
                    continue;
                }

                path = [first, second];
            }
            else {
                // One arc, bending by 2 phi; a wider bend would need a tighter radius than allowed on a short chord.
                var most = Math.Min(Math.Asin(Math.Min(1, d / (2 * minR))), MinBend + 0.85 * randomness);
                if (most < MinBend) {
                    continue;
                }

                var phi = (MinBend + rand.NextDouble() * (most - MinBend)) * (rand.NextDouble() < 0.5 ? -1 : 1);
                path = [ArcTo(new Pose(ex, ey, chord - phi), tx, ty)];
            }

            var enters = Math.Cos(AngleDiff(path[0].Th, inward)) >= 0.17;
            var bend = 0.0;
            foreach (var a in path) {
                bend = Math.Max(bend, a.Len / a.R);
            }

            var ok = enters && bend <= MaxBend;
            var score = (ok ? 0 : 10) + bend;
            if (best is null || score < bestScore) {
                best = new RayPlan(e, ex, ey, path);
                bestScore = score;
                bestOk = ok;
            }
        }

        if (best is not null) {
            return best;
        }

        // Nothing fitted (the pointer hugs an edge): a gentle arc from above.
        var fx = tx - height * 0.3;
        var fy = -Outside;
        return new RayPlan(Edge.Top, fx, fy, [ArcTo(new Pose(fx, fy, Math.Atan2(ty - fy, tx - fx) - MinBend), tx, ty)]);
    }
}
