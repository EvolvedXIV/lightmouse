using System.Collections.Generic;

namespace Lightmouse.Cursor;

/// <summary>
/// Works out which Windows cursor handle is the game's normal arrow from the handles the game passes to SetCursor:
/// the one passed most often lately while the game's UI cursor type is Arrow, and almost never otherwise. BCL only, tested.
/// </summary>
public sealed class ArrowLearner
{
    /// <summary>Calls with the arrow type before a handle can be taken for the arrow.</summary>
    public const int MinCalls = 5;

    /// <summary>Share of a handle's calls that must come with the arrow type.</summary>
    public const double MinShare = 0.8;

    /// <summary>A new handle replaces the learned one only with this many times its calls (no flapping).</summary>
    public const double Hysteresis = 2.0;

    /// <summary>Every this many calls all counts halve, so the recent past counts most (e.g. after a settings change).</summary>
    public const int HalfLife = 1000;

    private const int MaxHandles = 64;

    private readonly Dictionary<nint, Counts> counts = [];
    private long observations;

    public nint Arrow { get; private set; }

    public IReadOnlyDictionary<nint, Counts> Seen => counts;

    public void Observe(nint handle, bool uiSaysArrow)
    {
        if (handle == 0) {
            return;
        }

        if (!counts.TryGetValue(handle, out var c)) {
            if (counts.Count >= MaxHandles) {
                // The game keeps making new handles; start over rather than grow without end.
                counts.Clear();
            }

            c = default;
        }

        c = uiSaysArrow ? c with { WithArrow = c.WithArrow + 1 } : c with { Other = c.Other + 1 };
        counts[handle] = c;
        if (++observations % HalfLife == 0) {
            foreach (var key in new List<nint>(counts.Keys)) {
                var k = counts[key];
                counts[key] = new Counts(k.WithArrow / 2, k.Other / 2);
            }

            c = counts[handle];
        }

        if (handle == Arrow) {
            if (!Qualifies(c)) {
                Arrow = 0;
            }

            return;
        }

        if (Qualifies(c)) {
            var current = Arrow != 0 && counts.TryGetValue(Arrow, out var a) ? a.WithArrow : 0;
            if (current == 0 || c.WithArrow >= current * Hysteresis) {
                Arrow = handle;
            }
        }
    }

    public void Reset()
    {
        counts.Clear();
        Arrow = 0;
    }

    private static bool Qualifies(Counts c) =>
        c.WithArrow >= MinCalls && c.WithArrow >= MinShare * (c.WithArrow + c.Other);

    public readonly record struct Counts(long WithArrow, long Other);
}
