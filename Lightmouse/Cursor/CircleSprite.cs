using System;
using System.Collections.Generic;
using Lightmouse.Configuration;
using Lightmouse.Rendering;

namespace Lightmouse.Cursor;

/// <summary>
/// The circle's image at any moment, for cursor frames. Each frame of the shapes' loop
/// (<see cref="CircleGeometry.LoopLength"/>, 30 a second) is drawn once, exactly, the first time it is needed, and kept
/// for the look: as a finished image, or, when the colour cycles, recolourable (<see cref="RecolorableFrame"/>: a few
/// operations a pixel), since the colour has its own clock. Rings (ring, pulse, ripple) are drawn along one line and
/// spread round (<see cref="CircleRaster.RenderRings"/>), about ten times cheaper. Turning one drawing instead was tried:
/// 0.4-0.8 ms a frame at the same sharpness, hardly cheaper than drawing a frame, while a kept frame costs nothing to
/// show. Use one instance from one thread. BCL only, tested.
/// </summary>
public sealed class CircleSprite
{
    public const int FramesPerSecond = 30;

    /// <summary>Memory for one look's frames; a loop that needs more gets fewer frames a second.</summary>
    public const long DefaultBudgetBytes = 32L << 20;

    private readonly CircleSettings s;
    private readonly bool cycles;
    private readonly bool rings;
    private readonly CursorImage?[] images;             // without colour cycling
    private readonly RecolorableFrame?[] recolorable;   // with colour cycling
    private readonly CirclePlanes planes;
    private readonly List<CircleArc> arcs = [];
    private readonly List<CircleDot> dots = [];

    public CircleSprite(CircleSettings settings, long budgetBytes = DefaultBudgetBytes)
    {
        s = settings.Clone();
        Look = s.Look;
        cycles = CircleGeometry.CyclesColor(s);
        rings = CircleGeometry.IsRings(s.Style);
        (Size, Hot) = CursorComposer.CircleLayout(s);
        planes = new CirclePlanes(Size, Hot);

        var loop = CircleGeometry.LoopLength(s);
        Seconds = loop > 0 && s.Speed > 0f ? loop / s.Speed : 0;
        var wanted = Seconds > 0 ? (int)Math.Ceiling(Seconds * FramesPerSecond - 1e-6) : 1;
        var frameBytes = (long)Size * Size * (cycles ? 5 : 4);
        Count = Math.Clamp(wanted, 1, (int)Math.Clamp(budgetBytes / frameBytes, 1, int.MaxValue));
        images = cycles ? [] : new CursorImage?[Count];
        recolorable = cycles ? new RecolorableFrame?[Count] : [];
    }

    /// <summary>The look this was made for.</summary>
    public CircleLook Look { get; }

    public int Size { get; }
    public int Hot { get; }

    /// <summary>Frames in the shapes' loop: 1 if they never change.</summary>
    public int Count { get; }

    /// <summary>The loop's length in seconds; 0 if the shapes never change.</summary>
    public double Seconds { get; }

    /// <summary>Frames drawn so far, each once.</summary>
    public int Drawn { get; private set; }

    /// <summary>Memory the kept frames take.</summary>
    public long Bytes { get; private set; }

    /// <summary>The frame of the loop at a time on the animation clock.</summary>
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

    /// <summary>The time a frame of the loop shows the shapes at.</summary>
    public double TimeOf(int index) => Count <= 1 ? 0 : Seconds * index / Count;

    /// <summary>
    /// The circle at a time on the animation clock, fully opaque: straight BGRA, its centre at the hotspot. Without
    /// colour cycling it is the kept image itself: don't change it.
    /// </summary>
    public CursorImage At(double seconds)
    {
        var index = IndexAt(seconds);
        if (!cycles) {
            if (images[index] is not { } image) {
                Draw(index);
                image = images[index] = planes.ToImage(s.Color);
                Bytes += image.Bgra.Length;
            }

            return image;
        }

        if (recolorable[index] is not { } frame) {
            Draw(index);
            frame = recolorable[index] = new RecolorableFrame(planes);
            Bytes += frame.Bytes;
        }

        return frame.ToImage(CircleGeometry.BaseColor(s, seconds));
    }

    private void Draw(int index)
    {
        CircleGeometry.Build(s, TimeOf(index), arcs, dots);
        if (rings) {
            CircleRaster.RenderRings(planes, s, arcs);
        }
        else {
            CircleRaster.Render(planes, s, arcs, dots);
        }

        Drawn++;
    }
}
