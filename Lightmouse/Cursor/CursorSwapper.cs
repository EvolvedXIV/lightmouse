using System;
using System.Collections.Generic;
using System.Numerics;
using Lightmouse.Configuration;
using static Lightmouse.Cursor.NativeMethods;
using GameCursor = FFXIVClientStructs.FFXIV.Client.System.Input.Cursor;

namespace Lightmouse.Cursor;

public enum SwapStatus
{
    Off,
    WaitingForGame,
    SoftwareCursor,
    Active,
    Failed,
}

/// <summary>
/// Puts Lightmouse's arrow into the game's list of Windows cursors (<c>Cursor.CursorHandles</c>), in the slot of the
/// normal arrow, so the game shows it like its own: a real hardware cursor, no lag. The game's handle goes back when
/// the cursor is turned off or the plugin unloads. Only call from the framework thread (the game window's thread).
/// </summary>
internal sealed unsafe class CursorSwapper : IDisposable
{
    private nint ours;
    private nint original;
    private int slot = -1;
    private CursorKey builtFor;

    public SwapStatus Status { get; private set; } = SwapStatus.WaitingForGame;

    /// <summary>The slot replaced (or about to be), or -1.</summary>
    public int Slot => slot;

    public nint OurHandle => ours;
    public nint OriginalHandle => original;

    /// <summary>The game's own arrow, measured when first seen; null if it couldn't be read.</summary>
    public CursorMeasure? GameArrow { get; private set; }

    /// <summary>Arrow height used for the current cursor, outline not included.</summary>
    public float BuiltSize => builtFor.Size;

    public void Update(CursorSettings settings, DebugSettings debug)
    {
        var cursor = GameCursor.Instance();
        if (cursor == null) {
            Status = SwapStatus.WaitingForGame;
            return;
        }

        if (!settings.Enabled) {
            Restore(cursor);
            Status = SwapStatus.Off;
            return;
        }

        if (cursor->UseSoftwareCursor) {
            Restore(cursor);
            Status = SwapStatus.SoftwareCursor;
            return;
        }

        var handles = cursor->CursorHandles;
        var target = debug.ArrowSlot >= 0 ? debug.ArrowSlot : FindArrowSlot(cursor);
        if (target >= handles.Length) {
            Status = SwapStatus.WaitingForGame;
            return;
        }

        if (slot >= 0 && target != slot) {
            Restore(cursor);
        }

        var current = (nint)handles[target];
        if (current == 0) {
            Status = SwapStatus.WaitingForGame;
            return;
        }

        if (current != ours) {
            // The game's own cursor: seen for the first time, or the game rebuilt its cursors (e.g. a size change).
            original = current;
            slot = target;
            GameArrow = HardwareCursor.Measure(original);
        }

        var size = settings.MatchGameSize && GameArrow is { VisibleHeight: > 0 } arrow
            ? MatchedSize(arrow, settings)
            : settings.Size;
        var key = new CursorKey(settings.Shape, size, settings.OutlineWidth, settings.Fill, settings.Outline, settings.Shadow);

        if (ours == 0 || key != builtFor) {
            var image = CursorRaster.Render(ArrowShapes.Get(settings.Shape), size, settings.OutlineWidth, settings.Fill,
                                            settings.Outline, settings.Shadow);
            var created = HardwareCursor.Create(image);
            if (created == 0) {
                Status = SwapStatus.Failed;
                return;
            }

            var previous = ours;
            ours = created;
            builtFor = key;
            handles[target] = (ulong)ours;
            ShowIfShowing(previous);
            HardwareCursor.Destroy(previous);
        }
        else if (current != ours) {
            handles[target] = (ulong)ours;
            ShowIfShowing(0);
        }

        Status = SwapStatus.Active;
    }

    /// <summary>The arrow height that matches the game's arrow, whose visible box includes its own outline.</summary>
    public static float MatchedSize(CursorMeasure arrow, CursorSettings settings) =>
        Math.Clamp(arrow.VisibleHeight - 2f * settings.OutlineWidth - 1f, CursorSettings.MinSize, CursorSettings.MaxSize);

    /// <summary>Slots of the game's cursor list, for the debug window.</summary>
    public static List<(int Index, string Name, nint Handle)> ReadSlots()
    {
        var result = new List<(int, string, nint)>();
        var cursor = GameCursor.Instance();
        if (cursor == null) {
            return result;
        }

        var handles = cursor->CursorHandles;
        var names = cursor->CursorNames;
        for (var i = 0; i < handles.Length; i++) {
            var name = i < names.Length && names[i].HasValue ? names[i].ToString() : string.Empty;
            result.Add((i, name, (nint)handles[i]));
        }

        return result;
    }

    public void Dispose() => Restore(GameCursor.Instance());

    // Whatever Windows shows now: if it is the arrow being replaced, show the new one at once instead of on the next
    // mouse move.
    private void ShowIfShowing(nint previous)
    {
        var shown = GetCursor();
        if (shown != 0 && (shown == original || (previous != 0 && shown == previous))) {
            SetCursor(ours);
        }
    }

    private void Restore(GameCursor* cursor)
    {
        if (ours == 0) {
            return;
        }

        if (cursor != null && slot >= 0 && slot < cursor->CursorHandles.Length && (nint)cursor->CursorHandles[slot] == ours) {
            cursor->CursorHandles[slot] = (ulong)original;
        }

        if (GetCursor() == ours) {
            SetCursor(original);
        }

        HardwareCursor.Destroy(ours);
        ours = 0;
        builtFor = default;
        slot = -1;
    }

    private static int FindArrowSlot(GameCursor* cursor)
    {
        var names = cursor->CursorNames;
        for (var i = 0; i < names.Length; i++) {
            if (names[i].HasValue && names[i].ToString().Contains("arrow", StringComparison.OrdinalIgnoreCase)) {
                return i;
            }
        }

        return 0; // AtkCursor.CursorType.Arrow
    }

    private readonly record struct CursorKey(ArrowShape Shape, float Size, float Outline, Vector4 Fill, Vector4 OutlineColor, bool Shadow);
}
