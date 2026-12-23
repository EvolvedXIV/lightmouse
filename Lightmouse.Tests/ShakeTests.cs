using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Lightmouse.Configuration;
using Lightmouse.Shake;
using Xunit;
using Xunit.Abstractions;

namespace Lightmouse.Tests;

public class ShakeDetectorTests
{
    private const int Fps = 60;

    private static int Run(Func<double, Vector2> path, double seconds, ShakeSettings? settings = null, int fps = Fps)
    {
        settings ??= new ShakeSettings();
        var detector = new ShakeDetector();
        var fired = 0;
        for (var i = 0; i < (int)Math.Round(seconds * fps); i++) {
            var t = i / (double)fps;
            if (detector.Update(path(t), t, 1080f, settings)) {
                fired++;
            }
        }

        return fired;
    }

    private static Vector2 At(double x, double y) => new((float)x, (float)y);

    // A path from a point through others: a quick move to each (minimum jerk) taking its time, then a pause there.
    private static Func<double, Vector2> Path(Vector2 from, params (float X, float Y, double Move, double Pause)[] legs) => t =>
    {
        var at = from;
        foreach (var (x, y, move, pause) in legs) {
            var to = new Vector2(x, y);
            if (t < move) {
                var u = t / move;
                return at + (to - at) * (float)(u * u * u * (10 - 15 * u + 6 * u * u));
            }

            (t, at) = (t - move, to);
            if (t < pause) {
                return at;
            }

            t -= pause;
        }

        return at;
    };

    // Back and forth along x from 600 at y 540: each swing goes by the next step (pixels, + right), in its time.
    private static Func<double, Vector2> Swings(double move, double pause, params float[] steps)
    {
        var x = 600f;
        return Path(new Vector2(x, 540), [.. steps.Select(step => (x += step, 540f, move, pause))]);
    }

    [Fact]
    public void AShakeFiresOnce() => Assert.Equal(1, Run(t => At(960 + 150 * Math.Sin(t * Math.Tau * 4), 540), 1.0));

    [Fact]
    public void AWiggleDoesNot() => Assert.Equal(0, Run(t => At(960 + 25 * Math.Sin(t * Math.Tau * 5), 540), 1.0));

    [Fact]
    public void OneFlickAndBackDoesNot() =>
        Assert.Equal(0, Run(t => At(960 + (t < 0.15 ? t / 0.15 * 600 : t > 0.4 ? 600 - Math.Min(1, (t - 0.4) / 0.15) * 600 : 600), 540), 1.0));

    [Fact]
    public void SlowSweepsDoNot() =>
        Assert.Equal(0, Run(t => At(960 + 300 * Math.Sin(t * Math.Tau * 0.8), 540 + 100 * Math.Cos(t * 2.1)), 3.0));

    [Fact]
    public void ShakingOnWaitsForTheCooldown() =>
        Assert.Equal(2, Run(t => At(960 + 150 * Math.Sin(t * Math.Tau * 4), 540), 3.0));

    [Fact]
    public void ResetForgetsTheSwings()
    {
        var settings = new ShakeSettings();
        var detector = new ShakeDetector();
        var fired = false;
        for (var i = 0; i < 60; i++) {
            if (i == 15) {
                detector.Reset(); // two turns so far (at 1/16 and 3/16 s)
            }

            var t = i / (double)Fps;
            fired |= detector.Update(At(960 + 150 * Math.Sin(t * Math.Tau * 4), 540), t, 1080f, settings);
            if (i == 22) {
                Assert.False(fired, "the swings before the reset counted");
            }
        }

        Assert.True(fired, "shaking on after the reset fires");
    }

    [Fact]
    public void FlicksWithSmallCorrectionsDoNot() =>
        // Quick moves round a square, each overshooting its target by 15 px and coming back to it, without a pause: 1.1.0.0
        // counted each correction as a back-and-forth after a long swing, and fired.
        Assert.Equal(0, Run(Path(new Vector2(960, 540),
                                 (960, 225, 0.12, 0), (960, 240, 0.05, 0), (1275, 240, 0.12, 0), (1260, 240, 0.05, 0),
                                 (1260, 555, 0.12, 0), (1260, 540, 0.05, 0), (945, 540, 0.12, 0), (960, 540, 0.05, 0)), 1.5));

    [Fact]
    public void TinySwingsBackDoNot() =>
        // 120 px one way and only 3 px back, four times: only the swings one way reach the swing size. 1.1.0.0 counted a
        // turn after each long swing, however little came back, and fired.
        Assert.Equal(0, Run(Path(new Vector2(300, 540), (420, 540, 0.1, 0), (417, 540, 0.04, 0), (537, 540, 0.1, 0),
                                 (534, 540, 0.04, 0), (654, 540, 0.1, 0), (651, 540, 0.04, 0), (771, 540, 0.1, 0),
                                 (768, 540, 0.04, 0)), 1.0));

    [Fact]
    public void OneLongSwingCantMakeUpForShortOnes() =>
        // 300 px right and 60 back, again and again: the swings average well over the swing size (86 px here), but the
        // short ones are under half the average. 1.1.0.0 measured only the swings before the turns it counted, and fired.
        Assert.Equal(0, Run(Swings(0.1, 0, 300, -60, 300, -60, 300, -60, 300), 1.5));

    [Fact]
    public void SwingsAverageTheSwingSize() =>
        // 120 px one way and 60 px the other: the 60s are under the swing size, the average (100 px) isn't.
        Assert.Equal(1, Run(Swings(0.1, 0, 120, -60, 120, -60, 120), 1.5));

    [Fact]
    public void ShortSwingsOnAverageDoNot() =>
        // 90 px one way and 60 px the other: three swings in a row average 70 or 80 px, under the swing size (86 px).
        // 1.1.0.0 fired: only the 90s had to reach it.
        Assert.Equal(0, Run(Swings(0.1, 0, 90, -60, 90, -60, 90, -60, 90), 1.5));

    [Fact]
    public void PausesAtTheTurnsDontMatter() =>
        // Quick 200 px swings with a stop of 0.12 s at each end.
        Assert.Equal(1, Run(Swings(0.12, 0.12, 200, -200, 200, -200), 1.5));

    [Fact]
    public void AShakeFromTheMiddleFiresAfterThreeSwings() =>
        // Half a swing out first, as when shaking about where the pointer was: it may be shorter than the swings after it.
        // 1.1.0.0 needed another swing.
        Assert.Equal(1, Run(Swings(0.1, 0, 60, -120, 120, -60), 1.0));

    [Fact]
    public void SwingsTheSameWayMustBeAlike() =>
        // Back and forth, but the swings each way go 220 px and 100 px by turns. 1.1.0.0 fired.
        Assert.Equal(0, Run(Swings(0.1, 0, 220, -100, 100, -220, 220, -100, 100, -220), 1.5));

    [Fact]
    public void AZigzagThatTurnsDoesNot()
    {
        // Each 200 px swing heads 160 degrees from the one before (back, roughly), so the swings each way turn by 40
        // degrees from one to the next: not back and forth along one line. 1.1.0.0 fired.
        var at = new Vector2(960, 540);
        var legs = new List<(float, float, double, double)>();
        for (var k = 0; k < 8; k++) {
            var heading = k * 160 * Math.PI / 180;
            at += 200 * new Vector2((float)Math.Cos(heading), (float)Math.Sin(heading));
            legs.Add((at.X, at.Y, 0.1, 0));
        }

        Assert.Equal(0, Run(Path(new Vector2(960, 540), [.. legs]), 1.5));
    }

    [Fact]
    public void WobblesDontBreakAShake()
    {
        // Up to 3 px of jitter every frame at 144 frames a second: steps back at the turns, which aren't turns.
        var noise = new Random(1);
        Assert.Equal(1, Run(t => At(960 + 60 * Math.Sin(t * Math.Tau * 3) + 3 * (2 * noise.NextDouble() - 1),
                                    540 + 3 * (2 * noise.NextDouble() - 1)), 1.0, fps: 144));
    }
}

public class TeraflareTests(ITestOutputHelper output)
{
    private const int Fps = 60;
    private static readonly Vector2[] Screens = [new(1920, 1080), new(2560, 1440), new(1280, 720), new(800, 900)];

    private static TeraflareEffect Simulate(Vector2 screen, int seed, Func<double, Vector2> move, double seconds = 4)
    {
        var fx = new TeraflareEffect(new ShakeSettings(), screen, move(0), new Random(seed));
        for (var f = 1; f <= seconds * Fps && !fx.Finished; f++) {
            fx.Update(1.0 / Fps, move(f / (double)Fps));
        }

        return fx;
    }

    // How a trail turns: the tightest radius; the least that any stretch of half the screen's height turns (a straight
    // piece turns nothing); the number of turns of at least 10 degrees; the longest single turn.
    private static (double Tightest, double LeastTurn, int Turns, double Longest) Shape(List<TrailPoint> trail, double height)
    {
        var tightest = double.PositiveInfinity;
        var turns = 0;
        var sign = 0;
        var run = 0.0;
        var longest = 0.0;
        var steps = new List<(double Length, double Turn)>();

        void Close()
        {
            if (run >= 0.17) {
                turns++;
            }

            longest = Math.Max(longest, run);
            run = 0;
        }

        for (var i = 2; i < trail.Count - 1; i++) {
            var (a, b, c) = (trail[i - 2], trail[i - 1], trail[i]);
            var l1 = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            var l2 = Math.Sqrt((c.X - b.X) * (c.X - b.X) + (c.Y - b.Y) * (c.Y - b.Y));
            if (l1 < 2 || l2 < 2) {
                continue;
            }

            var turn = RayPaths.AngleDiff(Math.Atan2(c.Y - b.Y, c.X - b.X), Math.Atan2(b.Y - a.Y, b.X - a.X));
            var k = Math.Abs(turn) / ((l1 + l2) / 2);
            tightest = Math.Min(tightest, 1 / k);
            steps.Add((l2, Math.Abs(turn)));
            var s = k > 1e-6 ? Math.Sign(turn) : 0;
            if (s != 0 && s != sign) {
                Close();
                sign = s;
            }

            if (s != 0) {
                run += Math.Abs(turn);
            }
        }

        Close();
        var leastTurn = double.PositiveInfinity;
        var (lo, length, turned) = (0, 0.0, 0.0);
        for (var hi = 0; hi < steps.Count; hi++) {
            length += steps[hi].Length;
            turned += steps[hi].Turn;
            while (length - steps[lo].Length >= 0.5 * height) {
                length -= steps[lo].Length;
                turned -= steps[lo].Turn;
                lo++;
            }

            if (length >= 0.5 * height) {
                leastTurn = Math.Min(leastTurn, turned);
            }
        }

        return (tightest, leastTurn, turns, longest);
    }

    private static double Bounce(double v, double max)
    {
        var m = ((v % (2 * max)) + 2 * max) % (2 * max);
        return m > max ? 2 * max - m : m;
    }

    public static TheoryData<string> Cases => ["still", "shake goes on", "barely miss", "moving"];

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryRayHits(string name)
    {
        var (rays, last, tightest, leastTurn, maxTurns, overTwo) = (0, 0.0, double.PositiveInfinity, double.PositiveInfinity, 0, 0);
        foreach (var screen in Screens) {
            for (var seed = 1; seed <= 100; seed++) {
                var r0 = new Random(seed * 7919);
                var (x0, y0) = (screen.X * (0.04 + 0.92 * r0.NextDouble()), screen.Y * (0.04 + 0.92 * r0.NextDouble()));
                var angle = r0.NextDouble() * Math.Tau;
                Func<double, Vector2> move = name switch
                {
                    "shake goes on" => t => new((float)(x0 + 150 * Math.Sin(Math.Min(t, 0.25) * Math.Tau * 4)), (float)y0),
                    "barely miss" => t => new((float)(x0 + (t > 0.55 ? 60 : 0)), (float)y0),
                    "moving" => t => new((float)Bounce(x0 + Math.Cos(angle) * 300 * t, screen.X), (float)Bounce(y0 + Math.Sin(angle) * 300 * t, screen.Y)),
                    _ => _ => new((float)x0, (float)y0),
                };
                var fx = Simulate(screen, seed, move);
                foreach (var ray in fx.Rays) {
                    rays++;
                    Assert.True(ray.Arrived >= 0, $"{name}: a ray missed ({screen}, seed {seed})");
                    last = Math.Max(last, ray.Arrived);
                    var start = ray.Trail[0];
                    Assert.True(start.X < 0 || start.Y < 0 || start.X > screen.X || start.Y > screen.Y, "a ray starts on the screen");
                    var shape = Shape(ray.Trail, screen.Y);
                    tightest = Math.Min(tightest, shape.Tightest / screen.Y);
                    leastTurn = Math.Min(leastTurn, shape.LeastTurn);
                    maxTurns = Math.Max(maxTurns, shape.Turns);
                    overTwo += shape.Turns > 2 ? 1 : 0;
                }
            }
        }

        output.WriteLine($"{name}: {rays} rays all hit, the last at {last:0.00} s; tightest turn {tightest:0.000} H, least turn over " +
                         $"half a height {leastTurn * 180 / Math.PI:0.0} deg, most turns {maxTurns} ({overTwo} rays over 2)");
        if (name == "still") {
            Assert.True(tightest >= TeraflareEffect.MinRadius - 0.003, $"tighter than the minimum radius: {tightest:0.000} H");
            Assert.True(maxTurns <= 2, $"{maxTurns} turns");
            Assert.True(leastTurn >= 4 * Math.PI / 180, "a stretch is close to straight");
        }
    }

    [Fact]
    public void TrailsStayAndFadeAfterTheHit()
    {
        var pointer = new Vector2(700, 400);
        var fx = new TeraflareEffect(new ShakeSettings(), new Vector2(1920, 1080), pointer, new Random(3));
        var counts = new int[fx.Rays.Count];
        var alphas = Enumerable.Repeat(1f, fx.Rays.Count).ToArray();
        var thrown = 0;
        var seen = new HashSet<Impact>();
        for (var f = 1; f <= 5 * Fps && !fx.Finished; f++) {
            fx.Update(1.0 / Fps, pointer);
            foreach (var imp in fx.Impacts) {
                seen.Add(imp);
            }

            for (var i = 0; i < fx.Rays.Count; i++) {
                var ray = fx.Rays[i];
                Assert.True(ray.Trail.Count >= counts[i], "a trail lost points");
                counts[i] = ray.Trail.Count;
                var alpha = fx.TrailAlpha(ray);
                Assert.True(alpha <= alphas[i] + 1e-6f, "a trail brightened again");
                alphas[i] = alpha;
                if (ray.Arrived >= 0 && fx.Age - ray.Arrived < 0.01) {
                    Assert.Equal(1f, alpha, 0.05f); // still fully lit as it hits
                }
            }

            Assert.InRange(fx.Dim.Alpha, 0f, ShakeEffect.BackgroundDim);
        }

        foreach (var imp in seen) {
            thrown += imp.Thrown;
        }

        Assert.True(fx.Finished, "the effect never ended");
        Assert.InRange(fx.Age, 0.8, 2.5);
        Assert.All(alphas, a => Assert.Equal(0f, a));
        Assert.Empty(fx.Sparks);
        Assert.Empty(fx.Impacts);
        Assert.Equal(fx.Rays.Count, seen.Count);
        Assert.Equal(fx.Rays.Count * TeraflareEffect.SparksPerRay, thrown);
        output.WriteLine($"ended after {fx.Age:0.00} s");
    }

    [Fact]
    public void RaysComeFromEveryEdge()
    {
        var edges = new HashSet<Edge>();
        foreach (var ray in TeraflareEffect.MakeRays(9, 0.6, 0.2, new Vector2(1920, 1080), new Vector2(960, 540), new Random(1))) {
            edges.Add(ray.Edge);
        }

        Assert.Equal(4, edges.Count);
    }

    [Fact]
    public void ArrivalsSpreadOverTheSetting()
    {
        var rays = TeraflareEffect.MakeRays(6, 0.6, 0.5, new Vector2(1920, 1080), new Vector2(960, 540), new Random(2));
        var delays = rays.Select(r => r.Delay).Order().ToArray();
        Assert.InRange(delays[^1] - delays[0], 0.45, 0.55);
        Assert.All(rays, r => Assert.InRange(r.Duration, 0.6 * 0.85, 0.6 * 1.15));
    }
}

public class ShakeEffectTests
{
    private static readonly Vector2 Screen = new(1920, 1080);

    [Fact]
    public void TheRingStartsOutsideTheScreenAndEndsAroundThePointer()
    {
        var pointer = new Vector2(300, 800);
        var fx = new CircleEffect(Screen, pointer);
        var corner = Vector2.Distance(pointer, new Vector2(1920, 0));
        Assert.True(fx.Radius > corner, "the ring starts on the screen");
        var last = fx.Radius;
        while (!fx.Finished) {
            fx.Update(1 / 60.0, pointer);
            Assert.True(fx.Radius <= last, "the ring grew");
            last = fx.Radius;
            Assert.InRange(fx.Dim.Alpha, 0f, ShakeEffect.BackgroundDim);
        }

        Assert.Equal(ShakeEffect.ImpactRadius, fx.Radius, 0.01f);
        Assert.Equal(0f, fx.Alpha);
        Assert.InRange(fx.Age, 0.9, 1.1);
    }

    [Fact]
    public void TheSpotlightClosesInHoldsAndFades()
    {
        var pointer = new Vector2(1500, 200);
        var settings = new ShakeSettings();
        var fx = new DimEffect(settings, Screen, pointer);
        var corner = Vector2.Distance(pointer, new Vector2(0, 1080));
        Assert.True(fx.Dim.Clear > corner, "the spotlight starts on the screen");
        var strongest = 0f;
        while (!fx.Finished) {
            fx.Update(1 / 60.0, pointer);
            strongest = MathF.Max(strongest, fx.Dim.Alpha);
            Assert.InRange(fx.Dim.Alpha, 0f, 0.4f);
        }

        // The defaults keep 1.1.0.0's look: 40% dim, a clear circle 180 px across on a 1080-pixel-tall screen, 0.45 s.
        Assert.Equal(0.4f, strongest, 0.001f);
        Assert.Equal(90f, fx.Dim.Clear, 0.01f);
        Assert.Equal(0f, fx.Dim.Alpha);
        Assert.InRange(fx.Age, 1.4, 1.5);
    }

    [Fact]
    public void TheSpotlightFollowsItsSettings()
    {
        var screen = new Vector2(2560, 1440);
        var pointer = new Vector2(600, 900);
        var settings = new ShakeSettings { DimCloseTime = 1.0f, DimCircleSize = 0.3f, DimStrength = 0.8f };
        var fx = new DimEffect(settings, screen, pointer);
        var radius = 0.3f * 1440 / 2;
        var strongest = 0f;
        while (!fx.Finished) {
            fx.Update(1 / 60.0, pointer);
            strongest = MathF.Max(strongest, fx.Dim.Alpha);
            if (fx.Age < 0.95) {
                Assert.True(fx.Dim.Clear > radius + 0.01f, $"closed in early, at {fx.Age:0.00} s");
            }
            else if (fx.Age > 1.0 + 1e-9) {
                Assert.Equal(radius, fx.Dim.Clear, 0.01f);
            }
        }

        Assert.Equal(0.8f, strongest, 0.001f);
        Assert.InRange(fx.Age, 1.95, 2.05); // closing, then 0.6 s held and 0.4 s fading
    }

    [Fact]
    public void SizesScaleWithTheScreen()
    {
        var fx = new CircleEffect(new Vector2(3840, 2160), new Vector2(1920, 1080));
        while (!fx.Finished) {
            fx.Update(1 / 60.0, new Vector2(1920, 1080));
        }

        Assert.Equal(2f, fx.Scale);
        Assert.Equal(ShakeEffect.ImpactRadius * 2f, fx.Radius, 0.01f);
    }

    [Theory]
    [InlineData(ShakeEffectType.Teraflare, typeof(TeraflareEffect))]
    [InlineData(ShakeEffectType.Dim, typeof(DimEffect))]
    [InlineData(ShakeEffectType.ShrinkingCircle, typeof(CircleEffect))]
    public void TheSettingPicksTheEffect(ShakeEffectType type, Type expected)
    {
        var fx = ShakeEffect.Create(new ShakeSettings { Effect = type }, Screen, new Vector2(960, 540), new Random(1));
        Assert.IsType(expected, fx);
    }

    [Fact]
    public void SettingsAreClamped()
    {
        var s = new ShakeSettings
        {
            BackAndForths = 99, Within = float.NaN, SwingSize = -1, Rays = 1, FlightTime = 9, Effect = (ShakeEffectType)42,
            DimCloseTime = 0, DimCircleSize = 5, DimStrength = float.NaN,
        };
        s.Sanitize();
        Assert.Equal(ShakeSettings.MinDimCloseTime, s.DimCloseTime);
        Assert.Equal(ShakeSettings.MaxDimCircleSize, s.DimCircleSize);
        Assert.Equal(0.4f, s.DimStrength);
        Assert.Equal(ShakeSettings.MaxBackAndForths, s.BackAndForths);
        Assert.Equal(0.6f, s.Within);
        Assert.Equal(ShakeSettings.MinSwingSize, s.SwingSize);
        Assert.Equal(ShakeSettings.MinRays, s.Rays);
        Assert.Equal(ShakeSettings.MaxFlightTime, s.FlightTime);
        Assert.Equal(ShakeEffectType.Teraflare, s.Effect);
    }
}
