using System;
using Lightmouse.Configuration;
using Lightmouse.Rendering;

namespace Lightmouse.Cursor;

/// <summary>
/// How the circle's cursor frames are kept: one loop of frames, made once and shown over and over, when the animation
/// repeats soon enough (<see cref="CircleGeometry.LoopLength"/>, or the colour's own cycle when the shapes are still);
/// otherwise <see cref="Live"/>, made as they are shown. Which frame shows when, about 30 a second. BCL only, tested.
/// </summary>
public readonly record struct FrameLoop(int Count, double Seconds)
{
    public const int FramesPerSecond = 30;

    /// <summary>Frames made as they are shown: the animation doesn't repeat within the frames that may be kept.</summary>
    public static readonly FrameLoop LiveFrames = new(0, 0);

    /// <summary>
    /// Frames are made as they show: colour cycling on moving shapes (two clocks, no common loop), or a loop longer than
    /// <c>maxFrames</c> (a slow speed).
    /// </summary>
    public bool Live => Count <= 0;

    /// <param name="maxFrames">At most this many kept; a longer loop is <see cref="Live"/>.</param>
    public static FrameLoop For(CircleSettings circle, int maxFrames)
    {
        var shapes = circle.Speed > 0f ? CircleGeometry.LoopLength(circle) / circle.Speed : 0;
        var hue = CircleGeometry.HueLoopSeconds(circle);
        if (shapes > 0 && hue > 0) {
            return LiveFrames;
        }

        var seconds = Math.Max(shapes, hue);
        if (seconds <= 0) {
            return new FrameLoop(1, 0);
        }

        var count = (int)Math.Ceiling(seconds * FramesPerSecond - 1e-6);
        return count <= maxFrames ? new FrameLoop(Math.Max(1, count), seconds) : LiveFrames;
    }

    /// <summary>The frame to show at a time on the animation clock (a kept loop).</summary>
    public int IndexAt(double seconds)
    {
        if (Count <= 1 || Seconds <= 0) {
            return 0;
        }

        var into = seconds % Seconds;
        if (into < 0) {
            into += Seconds;
        }

        // A hair past exact: TimeOf(i) must give frame i back despite rounding.
        return Math.Clamp((int)(into / Seconds * Count + 1e-7), 0, Count - 1);
    }

    /// <summary>The animation clock time a frame is made for (its first moment in the loop).</summary>
    public double TimeOf(int index) => Count <= 1 ? 0 : Seconds * index / Count;
}

/// <summary>The loops of cursor frames kept: how many, the frames made out of all of them, and their size.</summary>
public sealed record FrameCacheStats(int Loops, int Drawn, int Frames, long Bytes)
{
    public override string ToString() => $"{Loops} loop(s), {Drawn}/{Frames} frames, {Bytes / 1048576.0:0.0} MB";
}

/// <summary>The circle frames kept for a look: drawn so far out of the loop's, its length, and their size.</summary>
public sealed record CircleFrameStats(int Drawn, int Count, double Seconds, long Bytes)
{
    public override string ToString() =>
        $"{Drawn}/{Count} circle frames{(Seconds > 0 ? $" ({Seconds:0.0} s loop)" : " (still)")}, {Bytes / 1048576.0:0.0} MB";
}
