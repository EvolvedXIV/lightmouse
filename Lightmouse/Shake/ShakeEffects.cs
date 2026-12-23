using System;
using System.Collections.Generic;
using System.Numerics;
using Lightmouse.Configuration;

namespace Lightmouse.Shake;

/// <summary>
/// The darkening around the pointer: none inside <see cref="Clear"/>, 0.6 × <see cref="Alpha"/> at <see cref="Half"/>,
/// <see cref="Alpha"/> from <see cref="Full"/> outwards (radii in pixels).
/// </summary>
public readonly record struct DimLook(float Alpha, float Clear, float Half, float Full);

/// <summary>
/// An effect that shows where the pointer is, played once after a shake. The simulation only: <c>ShakeRenderer</c>
/// draws it. Sizes are for a 1080-pixel-tall screen and scale with it. BCL only, tested.
/// </summary>
public abstract class ShakeEffect
{
    /// <summary>The rays' and the ring's colour, RGB 255, 221, 0.</summary>
    public static readonly Vector4 Color = new(1f, 221f / 255f, 0f, 1f);

    /// <summary>Line width and glow of the rays and the ring, in pixels (the user's picks in the browser mock-up).</summary>
    public const float Width = 4f;

    public const float Glow = 6f;

    /// <summary>How far from the pointer the rays end and the ring stops, in pixels.</summary>
    public const float ImpactRadius = 46f;

    /// <summary>The dim behind the rays and the ring, and how long it takes to go once they have arrived.</summary>
    public const float BackgroundDim = 0.2f;

    public const float DimFade = 0.4f;

    /// <summary>Longer than any effect lasts: one still running then is stopped.</summary>
    public const double MaxAge = 10;

    protected ShakeEffect(Vector2 screen, Vector2 pointer)
    {
        Screen = screen;
        Scale = screen.Y / 1080f;
        Pointer = pointer;
        Aim = pointer;
    }

    public Vector2 Screen { get; }

    /// <summary>Screen height / 1080: what pixel sizes are multiplied by.</summary>
    public float Scale { get; }

    /// <summary>Seconds since the effect started.</summary>
    public double Age { get; private set; }

    /// <summary>The pointer, as last given.</summary>
    public Vector2 Pointer { get; private set; }

    /// <summary>Where the effect aims: the pointer, smoothed over about 0.1 s so the end of a shake doesn't jolt it.</summary>
    public Vector2 Aim { get; private set; }

    public DimLook Dim { get; protected set; }

    public bool Finished { get; protected set; }

    public static ShakeEffect Create(ShakeSettings settings, Vector2 screen, Vector2 pointer, Random rand) => settings.Effect switch
    {
        ShakeEffectType.Dim => new DimEffect(settings, screen, pointer),
        ShakeEffectType.ShrinkingCircle => new CircleEffect(screen, pointer),
        _ => new TeraflareEffect(settings, screen, pointer, rand),
    };

    /// <summary>Moves the effect on by <paramref name="dt"/> seconds (at most 0.1 at a time).</summary>
    public void Update(double dt, Vector2 pointer)
    {
        dt = Math.Clamp(dt, 0, 0.1);
        Age += dt;
        Pointer = pointer;
        Aim += (pointer - Aim) * (float)(1 - Math.Exp(-dt / 0.08));
        Step(dt);
        if (Age > MaxAge) {
            Finished = true;
        }
    }

    protected abstract void Step(double dt);

    protected static float Clamp01(double v) => (float)Math.Clamp(v, 0, 1);

    /// <summary>Distance from <paramref name="p"/> to the screen's farthest corner.</summary>
    protected float FarthestCorner(Vector2 p) =>
        MathF.Sqrt(MathF.Max(p.X * p.X, (Screen.X - p.X) * (Screen.X - p.X)) + MathF.Max(p.Y * p.Y, (Screen.Y - p.Y) * (Screen.Y - p.Y)));

    /// <summary>The dim behind the rays and the ring: clear near the pointer, darkest towards the screen's edges.</summary>
    protected DimLook Background(float alpha)
    {
        var clear = ImpactRadius * 1.8f * Scale;
        var full = 0.8f * Screen.Length();
        return new DimLook(alpha, clear, clear + 0.25f * (full - clear), full);
    }
}

/// <summary>A point of a ray's trail, and how far along the ray it is.</summary>
public readonly record struct TrailPoint(float X, float Y, float D);

/// <summary>One ray: its path, where its head is, and the trail behind it.</summary>
public sealed class Ray
{
    /// <summary>The trail gets a point at least this often, in pixels on a 1080-pixel-tall screen.</summary>
    public const double StepLength = 6;

    /// <summary>The slope of the rays' easing at its end: they speed up as they close in.</summary>
    public const double EaseEnd = 1.6;

    private readonly double stepLength;
    private Arc[] path;
    private double planS;
    private double planX;
    private double planY;
    private double? firstTotal;
    private double? lastT;
    private double x;
    private double y;
    private double th;

    /// <param name="scale">Screen height / 1080: the trail's points are that much further apart.</param>
    public Ray(RayPlan plan, double delay, double duration, double tx, double ty, double scale = 1)
    {
        stepLength = StepLength * scale;
        Edge = plan.Edge;
        Delay = delay;
        Duration = duration;
        path = plan.Path;
        planX = tx;
        planY = ty;
        x = plan.X;
        y = plan.Y;
        th = plan.Path[0].Th;
        Trail.Add(new TrailPoint((float)x, (float)y, 0f));
    }

    public Edge Edge { get; }

    /// <summary>Seconds after the effect starts that the ray sets off.</summary>
    public double Delay { get; }

    /// <summary>Seconds it takes to arrive, with the pointer still.</summary>
    public double Duration { get; }

    public List<TrailPoint> Trail { get; } = new(256);

    /// <summary>Pixels the head has come.</summary>
    public double Travelled { get; private set; }

    /// <summary>Travelled plus what is left, as last planned.</summary>
    public double Total { get; private set; }

    /// <summary>Seconds after the start that it arrived, or -1.</summary>
    public double Arrived { get; private set; } = -1;

    public double Heading => th;

    public Vector2 Head => new((float)x, (float)y);

    /// <summary>
    /// Moves the head to time <paramref name="t"/> (seconds since the effect started), until it is
    /// <paramref name="stop"/> pixels from the target. While the target stays put the head follows its plan. When the
    /// target moves, the head keeps the arc it is on (unless that is its last), and its last arc is re-aimed at the
    /// target, as tight as it takes. Its speed is capped, so it never jumps. Returns true on the frame it arrives; it
    /// always arrives.
    /// </summary>
    public bool Step(double t, double tx, double ty, double stop)
    {
        if (Arrived >= 0 || t < Delay) {
            return false;
        }

        var dt = t - (lastT ?? Delay);
        lastT = t;
        if (Distance(tx - planX, ty - planY) > 1) {
            var s = planS;
            var i = 0;
            while (i < path.Length - 1 && s > path[i].Len) {
                s -= path[i++].Len;
            }

            if (i < path.Length - 1) {
                var a = path[i];
                var p = RayPaths.PointOn(a, s);
                var rest = new Arc(p.X, p.Y, p.Th, a.S, a.R, a.Len - s);
                path = [rest, .. RayPaths.HitPath(RayPaths.PointOn(rest, rest.Len), tx, ty)];
            }
            else {
                path = RayPaths.HitPath(new Pose(x, y, th), tx, ty);
            }

            planS = 0;
            planX = tx;
            planY = ty;
        }

        var rem = Math.Max(0, RayPaths.Length(path) - planS - stop);
        Total = Travelled + rem;
        firstTotal ??= Total; // the first plan's length sets the top speed
        var u = (t - Delay) / Duration;
        var want = (u >= 1 ? Total : Math.Pow(u, EaseEnd) * Total) - Travelled;
        var cap = EaseEnd * Math.Min(Total, firstTotal.Value) / Duration * dt * 1.5 * Math.Max(1, u - 1) + 1;
        var ds = Math.Max(0, Math.Min(rem, Math.Min(cap, want)));
        var steps = (int)Math.Ceiling(ds / stepLength);
        var h = steps > 0 ? ds / steps : 0;
        for (var k = 1; k <= steps; k++) {
            planS += h;
            var q = RayPaths.PointAt(path, planS);
            x = q.X;
            y = q.Y;
            th = q.Th;
            Travelled += h;
            Trail.Add(new TrailPoint((float)x, (float)y, (float)Travelled));
            if (Distance(tx - x, ty - y) <= stop + 0.5) {
                Arrived = t;
                return true;
            }
        }

        if (rem - ds <= 1e-6) {
            Arrived = t;
            return true;
        }

        return false;
    }

    private static double Distance(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);
}

/// <summary>Where a ray hit the invisible shield around the pointer.</summary>
public sealed class Impact
{
    public float X;
    public float Y;

    /// <summary>Angle from the pointer to the impact (the shield's outward normal there).</summary>
    public float A;

    /// <summary>The ray's heading when it hit.</summary>
    public float Th;

    /// <summary>Seconds after the effect started.</summary>
    public double T;

    /// <summary>0 at the hit to 1 when the ray's trail has faded.</summary>
    public float Fade;

    /// <summary>Strength of the glow at the impact, 0 to 1.</summary>
    public float Glow;

    public int Thrown;
}

/// <summary>A spark thrown off an impact.</summary>
public sealed class Spark
{
    public float X;
    public float Y;
    public float Vx;
    public float Vy;
    public float Age;
    public float Life;
}

/// <summary>
/// Teraflare: rays arc in from the top, the sides and the bottom of the screen and hit an invisible shield around the
/// pointer, where their energy breaks into sparks. A ray's whole path stays lit, brightest at its head; after it hits,
/// its trail fades where it is.
/// </summary>
public sealed class TeraflareEffect : ShakeEffect
{
    public const double Randomness = 0.65;

    /// <summary>The tightest planned curve's radius, times the screen's height (only a ray chasing a moved pointer turns tighter).</summary>
    public const double MinRadius = 0.34;

    /// <summary>Brightness at a trail's start, relative to its head.</summary>
    public const float TailFade = 0.3f;

    /// <summary>A trail fades over this long after its ray hits, in seconds.</summary>
    public const float TrailFade = 0.4f;

    public const int SparksPerRay = 10;

    /// <summary>The longest a spark lasts, in seconds.</summary>
    public const float SparkLife = 0.5f;

    private readonly Ray[] rays;
    private readonly Random rand;
    private double allIn = -1;

    public TeraflareEffect(ShakeSettings settings, Vector2 screen, Vector2 pointer, Random rand) : base(screen, pointer)
    {
        this.rand = rand;
        rays = MakeRays(settings.Rays, settings.FlightTime, settings.Spread, screen, pointer, rand);
        Dim = Background(0f);
    }

    public IReadOnlyList<Ray> Rays => rays;

    public List<Impact> Impacts { get; } = [];

    public List<Spark> Sparks { get; } = [];

    /// <summary>
    /// The rays of one effect, planned towards the pointer, with their timing: about half enter from the top, the rest
    /// from the sides and the bottom; their planned arrivals spread over <paramref name="spread"/> seconds.
    /// </summary>
    public static Ray[] MakeRays(int count, double flightTime, double spread, Vector2 screen, Vector2 target, Random rand)
    {
        var top = (int)Math.Round(count * 4 / 9.0, MidpointRounding.AwayFromZero);
        var side = (int)Math.Round(count * 2 / 9.0, MidpointRounding.AwayFromZero);
        var slots = new int[count];
        for (var i = 0; i < count; i++) {
            slots[i] = i;
        }

        rand.Shuffle(slots);
        var result = new Ray[count];
        for (var i = 0; i < count; i++) {
            var edge = i < top ? Edge.Top : i < top + side ? Edge.Left : i < top + 2 * side ? Edge.Right : Edge.Bottom;
            var plan = RayPaths.Plan(edge, screen.X, screen.Y, target.X, target.Y, MinRadius, Randomness, rand);
            var delay = (count > 1 ? spread * slots[i] / (count - 1) : 0) + rand.NextDouble() * 0.04;
            result[i] = new Ray(plan, delay, flightTime * (0.85 + rand.NextDouble() * 0.3), target.X, target.Y, screen.Y / 1080.0);
        }

        return result;
    }

    /// <summary>How bright a ray's trail is overall: 1 until it hits, then fading to 0 over <see cref="TrailFade"/>.</summary>
    public float TrailAlpha(Ray ray) => ray.Arrived < 0 ? 1f : MathF.Pow(1f - Clamp01((Age - ray.Arrived) / TrailFade), 1.5f);

    protected override void Step(double dt)
    {
        var t = Age;
        var stop = ImpactRadius * Scale;
        foreach (var ray in rays) {
            if (ray.Step(t, Aim.X, Aim.Y, stop)) {
                var head = ray.Head;
                Impacts.Add(new Impact
                {
                    X = head.X,
                    Y = head.Y,
                    A = MathF.Atan2(head.Y - Aim.Y, head.X - Aim.X),
                    Th = (float)ray.Heading,
                    T = t,
                });
            }
        }

        if (allIn < 0 && Array.TrueForAll(rays, r => r.Arrived >= 0)) {
            allIn = t;
        }

        // The sparks fly and fade, slowed by drag so they stay near the pointer.
        var drag = (float)Math.Exp(-4 * dt);
        foreach (var s in Sparks) {
            s.Vx *= drag;
            s.Vy *= drag;
            s.X += s.Vx * (float)dt;
            s.Y += s.Vy * (float)dt;
            s.Age += (float)dt;
        }

        Sparks.RemoveAll(s => s.Age >= s.Life);

        // Each impact throws about half its sparks at once and the rest while its ray's trail fades, and glows meanwhile.
        foreach (var imp in Impacts) {
            var age = t - imp.T;
            imp.Fade = Clamp01(age / TrailFade);
            var due = (int)Math.Floor(SparksPerRay * (0.45 + 0.55 * imp.Fade) + 1e-9);
            for (; imp.Thrown < due; imp.Thrown++) {
                Sparks.Add(Throw(imp));
            }

            imp.Glow = Clamp01(age / 0.03) * MathF.Max((float)Math.Exp(-age / (0.24 * SparkLife)), 0.5f * (1 - imp.Fade));
        }

        Impacts.RemoveAll(imp => imp.Thrown >= SparksPerRay && imp.Glow <= 0.01f);

        var dim = allIn < 0 ? 1f : 1f - Clamp01((t - allIn) / DimFade);
        Dim = Background(BackgroundDim * Clamp01(t / 0.15) * dim);
        Finished = dim <= 0f && Sparks.Count == 0 && Impacts.Count == 0 && Array.TrueForAll(rays, r => TrailAlpha(r) <= 0f);
    }

    // A spark bounces off the shield: the ray's heading mirrored in its surface, scattered, or, for about a third of
    // them, sliding off along the surface the way the ray was going.
    private Spark Throw(Impact imp)
    {
        var nx = MathF.Cos(imp.A);
        var ny = MathF.Sin(imp.A);
        var dx = MathF.Cos(imp.Th);
        var dy = MathF.Sin(imp.Th);
        var along = -ny * dx + nx * dy;
        var dot = dx * nx + dy * ny;
        if (dot < 0) {
            dx -= 2 * dot * nx;
            dy -= 2 * dot * ny;
        }

        var angle = rand.NextDouble() < 0.35
            ? imp.A + (along < 0 ? -1 : 1) * (MathF.PI / 2 - 0.1f - 0.35f * (float)rand.NextDouble())
            : MathF.Atan2(dy, dx) + ((float)rand.NextDouble() - 0.5f) * 1.8f;
        var speed = (140f + 280f * (float)rand.NextDouble()) * Scale;
        return new Spark
        {
            X = imp.X,
            Y = imp.Y,
            Vx = MathF.Cos(angle) * speed,
            Vy = MathF.Sin(angle) * speed,
            Life = SparkLife * (0.5f + 0.5f * (float)rand.NextDouble()),
        };
    }
}

/// <summary>A ring starts just outside the screen and shrinks onto the pointer, slowing as it closes in, then fades.</summary>
public sealed class CircleEffect : ShakeEffect
{
    public const double ShrinkTime = 0.6;
    public const double FadeTime = 0.35;

    private readonly float start;
    private readonly float end;

    public CircleEffect(Vector2 screen, Vector2 pointer) : base(screen, pointer)
    {
        end = ImpactRadius * Scale;
        start = FarthestCorner(pointer) + (Width + Glow) * Scale + 8f;
        Radius = start;
        Alpha = 1f;
        Dim = Background(0f);
    }

    public float Radius { get; private set; }

    public float Alpha { get; private set; }

    protected override void Step(double dt)
    {
        var u = Clamp01(Age / ShrinkTime);
        Radius = end + (start - end) * MathF.Pow(1f - u, 3f);
        Alpha = 1f - Clamp01((Age - ShrinkTime) / FadeTime);
        Dim = Background(BackgroundDim * Clamp01(Age / 0.15) * (1f - Clamp01((Age - ShrinkTime) / DimFade)));
        Finished = Age >= ShrinkTime + Math.Max(FadeTime, DimFade);
    }
}

/// <summary>
/// The screen dims, except a spotlight on the pointer that closes in from outside the screen; it holds, then fades. The
/// player sets how long it takes to close in (<see cref="ShakeSettings.DimCloseTime"/>), the clear circle it closes to
/// (<see cref="ShakeSettings.DimCircleSize"/> × the screen's height across) and how dark the rest gets
/// (<see cref="ShakeSettings.DimStrength"/>).
/// </summary>
public sealed class DimEffect : ShakeEffect
{
    public const double HoldTime = 0.6;
    public const double FadeTime = 0.4;

    private readonly float strength;
    private readonly double closeTime;
    private readonly float start;
    private readonly float end;

    public DimEffect(ShakeSettings settings, Vector2 screen, Vector2 pointer) : base(screen, pointer)
    {
        (strength, closeTime) = (settings.DimStrength, settings.DimCloseTime);
        end = settings.DimCircleSize * screen.Y / 2f;
        start = MathF.Max(FarthestCorner(pointer) + 8f, end);
        Dim = new DimLook(0f, start, start * 1.25f, start * 1.8f);
    }

    protected override void Step(double dt)
    {
        var hole = end + (start - end) * MathF.Pow(1f - Clamp01(Age / closeTime), 3f);
        var fade = 1f - Clamp01((Age - closeTime - HoldTime) / FadeTime);
        Dim = new DimLook(strength * Clamp01(Age / 0.15) * fade, hole, hole * 1.25f, hole * 1.8f);
        Finished = fade <= 0f;
    }
}
