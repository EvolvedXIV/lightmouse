using System;
using Lightmouse.Configuration;
using Lightmouse.Rendering;

namespace Lightmouse.Cursor;

/// <summary>
/// One loop of the circle's animation as cursor frames: how many, which one shows at a time, and the moment each one
/// shows. The loop repeats exactly (<see cref="CircleGeometry.LoopLength"/>), so each frame is drawn once and reused.
/// BCL only, tested.
/// </summary>
public readonly record struct FrameLoop(int Count, double Seconds)
{
    public const int FramesPerSecond = 30;

    /// <param name="maxFrames">At most this many: a longer loop gets fewer frames a second (it moves slowly then).</param>
    public static FrameLoop For(CircleSettings circle, int maxFrames)
    {
        var length = CircleGeometry.LoopLength(circle);
        if (length <= 0 || circle.Speed <= 0) {
            return new FrameLoop(1, 0);
        }

        var seconds = length / circle.Speed;
        var count = (int)Math.Clamp(Math.Ceiling(seconds * FramesPerSecond - 1e-6), 1, Math.Max(1, maxFrames));
        return new FrameLoop(count, seconds);
    }

    /// <summary>The frame to show at a time on the animation clock.</summary>
    public int IndexAt(double seconds)
    {
        if (Count <= 1 || Seconds <= 0) {
            return 0;
        }

        var into = seconds % Seconds;
        if (into < 0) {
            into += Seconds;
        }

        return Math.Clamp((int)(into / Seconds * Count), 0, Count - 1);
    }

    /// <summary>The animation clock time a frame is drawn for (its first moment in the loop).</summary>
    public double TimeOf(int index) => Count <= 1 ? 0 : Seconds * index / Count;
}

/// <summary>The loops of cursor frames kept: how many, the frames drawn out of all of them, and their size.</summary>
public sealed record FrameCacheStats(int Loops, int Drawn, int Frames, long Bytes)
{
    public override string ToString() => $"{Loops} loop(s), {Drawn}/{Frames} frames, {Bytes / 1048576.0:0.0} MB";
}
