using System.Collections.Concurrent;

namespace Lightmouse.Cursor;

/// <summary>
/// Lightmouse's cursors (its arrow, and the frames with the circle) and which of the game's cursors each stands in for.
/// Windows hands cursor handles back to the game (SetCursor returns the one it replaces, GetCursor the one showing), and
/// the game keeps them, for example to put its cursor back after hiding it to turn the camera. It must not be given one
/// of ours to keep, and one of ours handed back means the game's cursor it stood for: taken for one of the game's own, it
/// left the circle drawn twice (in the cursor and over the game) until a click made the game set its cursor again.
/// Destroyed cursors are still recognised for a while, since the game may still hold one. Any thread. BCL only, tested.
/// </summary>
public sealed class StandIns
{
    /// <summary>How many destroyed cursors are still recognised, the oldest forgotten first.</summary>
    public const int Remembered = 1024;

    private readonly ConcurrentDictionary<nint, StandIn> live = new();
    private readonly ConcurrentDictionary<nint, StandIn> gone = new();
    private readonly ConcurrentQueue<nint> goneOrder = new();

    /// <summary>Lightmouse's cursors that exist.</summary>
    public int Count => live.Count;

    /// <summary>Our cursor <paramref name="ours"/> shows in place of the game's <paramref name="game"/>.</summary>
    /// <param name="circle">The circle is drawn in it.</param>
    public void Set(nint ours, nint game, bool circle)
    {
        if (ours == 0) {
            return;
        }

        live[ours] = new StandIn(game, circle);
        gone.TryRemove(ours, out _);
    }

    /// <summary>Our cursor was destroyed: no longer counted, but still recognised (the game may hold it).</summary>
    public void Destroyed(nint ours)
    {
        if (ours == 0 || !live.TryRemove(ours, out var standIn)) {
            return;
        }

        gone[ours] = standIn;
        goneOrder.Enqueue(ours);
        while (goneOrder.Count > Remembered && goneOrder.TryDequeue(out var oldest)) {
            gone.TryRemove(oldest, out _);
        }
    }

    /// <summary>Whether a handle is one of Lightmouse's cursors, existing or recently destroyed.</summary>
    public bool IsOurs(nint handle) => Find(handle) is not null;

    /// <summary>Whether a handle is one of Lightmouse's cursors with the circle drawn in.</summary>
    public bool HasCircle(nint handle) => Find(handle) is { Circle: true };

    /// <summary>The game's cursor that one of ours stands for; any other handle as it is.</summary>
    public nint GameCursor(nint handle) => Find(handle) is { } standIn ? standIn.Game : handle;

    private StandIn? Find(nint handle)
    {
        if (handle == 0) {
            return null;
        }

        return live.TryGetValue(handle, out var standIn) || gone.TryGetValue(handle, out standIn) ? standIn : null;
    }

    private readonly record struct StandIn(nint Game, bool Circle);
}
