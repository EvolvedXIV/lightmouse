using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lightmouse.Configuration;
using static Lightmouse.Cursor.NativeMethods;
using GameCursor = FFXIVClientStructs.FFXIV.Client.System.Input.Cursor;

namespace Lightmouse.Cursor;

public enum CursorStatus
{
    Off,
    HookFailed,
    BuildFailed,

    /// <summary>Ready, but the game hasn't asked for a cursor Lightmouse changes since.</summary>
    Waiting,
    Active,

    /// <summary>Something threw; <see cref="CursorReplacer.LastError"/> says what.</summary>
    Error,
}

/// <summary>
/// Changes the hardware cursor the game shows. The game sets its cursor with Windows' SetCursor (Dalamud hooks the same
/// import; the hooks chain), so this hooks it too and passes another handle:
/// <list type="bullet">
/// <item>With the circle as part of the cursor (whenever it fits): images of the game's cursor (or Lightmouse's arrow)
/// with the circle around its hotspot, stepped through with SetCursor about 30 times a second, so the circle moves with
/// the pointer exactly. A worker thread makes them from a <see cref="CircleSprite"/>, which draws each frame of the
/// circle's loop once and keeps it (recolourable when the colour cycles). When the animation repeats soon enough
/// (<see cref="FrameLoop"/>) the cursor frames of a loop are also made once for each of the game's cursors and kept;
/// otherwise (colour cycling on a moving circle, a slow speed) and while fading, each is made from the kept circle as it
/// shows: pasting the cursor on it, no drawing.</item>
/// <item>Otherwise, for the game's arrow only: Lightmouse's arrow, drawn from the settings.</item>
/// </list>
/// Null (hidden cursor) always passes through. The game's arrow is Windows' own arrow with "Hardware Cursor: OS
/// Standard", or its own handle: the one <see cref="ArrowLearner"/> sees used with the arrow cursor type (or one picked
/// in the debug window). The game's cursor list (<c>Cursor.CursorHandles</c>/<c>CursorNames</c>) is not used: its names
/// are not valid pointers in game. The game never gets one of Lightmouse's cursors to keep: SetCursor returns it its own
/// cursor that ours stood in for. One of ours handed back (the game may have read it with GetCursor before hiding its
/// cursor to turn the camera) means that cursor too. Only one cursor shows at a time, so the only one to remember is the
/// last frame Windows was given. Call <see cref="Update"/> from the framework thread (the game window's thread:
/// SetCursor works per thread).
/// </summary>
internal sealed unsafe class CursorReplacer : IDisposable
{
    private const int FrameMilliseconds = 33;
    private const int MaxCachedImages = 32;

    // A loop is at most 180 frames (6 seconds at 30 a second) and about 16 MB; a longer or bigger loop gets fewer frames
    // a second. Loops of cursor frames are kept for the game's cursors (arrow, hand, text...) up to these limits, the
    // least recently shown dropped first; one comes back by pasting its cursor on the kept circle again.
    private const int MaxFramesPerLoop = 180;
    private const int MinFramesPerLoop = 24;
    private const long LoopBudgetBytes = 16L << 20;
    private const int MaxLoops = 8;
    private const int MaxCursorFrames = 720;       // Windows cursors (each holds two GDI bitmaps)
    private const long CursorBudgetBytes = 64L << 20;

    private delegate nint SetCursorDelegate(nint cursor);

    private readonly Hook<SetCursorDelegate>? hook;
    private readonly ArrowLearner learner = new();
    private readonly object learnerLock = new();
    private readonly nint osArrow = LoadCursor(0, IdcArrow);
    private readonly Stopwatch clock;

    // Lightmouse's arrow without the circle, and the game's arrow it last stood in for.
    private volatile bool replacing;
    private nint ours;
    private nint oursStandsFor;
    private CursorImage? ourImage;
    private CursorKey builtFor;
    private nint measuredHandle;

    // The game's last request, and the circle frames.
    private nint lastRequested;
    private volatile Frame? current;          // shown in place of the game's cursor
    private volatile Frame? lastGiven;        // the last frame Windows was given: the game may still hold it
    private Frame? published;                 // a live frame from the worker, not picked up yet
    private volatile FrameRequest? request;   // live frames wanted (while the circle fades in or out)
    private volatile FrameLoopSet? fill;      // a loop whose missing frames the worker should draw
    private readonly List<FrameLoopSet> loops = []; // framework thread only
    private readonly ConcurrentQueue<DrawnFrame> drawn = new();
    private readonly Thread worker;
    private readonly AutoResetEvent wake = new(false);
    private volatile bool stopping;
    private volatile bool forgetSprite;       // the circle is off: the worker drops what it keeps for drawing it
    private volatile CircleSprite? sprite;    // the worker's, for the current look; the overlay reads its kept frames
    private volatile OverlayWish? overlayWish; // a frame the overlay wants that isn't kept yet
    private bool loggedWorkerError;
    private long circlesDrawn;
    private long framesMade;

    private double lastReplaced = double.NegativeInfinity;
    private readonly HashSet<string> reported = [];

    public CursorReplacer(Stopwatch clock)
    {
        this.clock = clock;
        try {
            hook = Service.GameInteropProvider.HookFromImport<SetCursorDelegate>(
                Process.GetCurrentProcess().MainModule!, "user32.dll", "SetCursor", 0, SetCursorDetour);
            hook.Enable();
        }
        catch (Exception e) {
            HookError = e.Message;
            Service.Log.Error(e, "Could not hook SetCursor; the cursor can't be changed");
        }

        worker = new Thread(WorkerLoop) { IsBackground = true, Name = "Lightmouse cursor frames", Priority = ThreadPriority.BelowNormal };
        worker.Start();
    }

    public CursorStatus Status { get; private set; } = CursorStatus.Off;
    public string? HookError { get; }
    public bool HookInstalled => hook is not null;

    /// <summary>Chosen in the debug window for this session; 0 = work it out.</summary>
    public nint ManualArrow { get; set; }

    public nint OurHandle => ours;
    public nint OsArrow => osArrow;
    public nint LearnedArrow => learner.Arrow;
    public nint LastRequested => lastRequested;
    public nint FrameHandle => current?.Handle ?? 0;

    /// <summary>The game's own arrow handle, if known (besides Windows' arrow).</summary>
    public nint GameArrow => ManualArrow != 0 ? ManualArrow : learner.Arrow;

    public long Calls { get; private set; }
    public long Replaced { get; private set; }
    public long FramesShown { get; private set; }

    /// <summary>Calls in which the game handed one of Lightmouse's cursors back (taken as the game's cursor it stood for).</summary>
    public long HandedBack { get; private set; }

    /// <summary>The last frame Windows was given, for the debug window.</summary>
    public nint LastGivenHandle => lastGiven?.Handle ?? 0;

    /// <summary>Testing builds: what happened to the cursor in each of the last frames.</summary>
    public CursorTrace Trace { get; } = new();

    /// <summary>A cursor handle with what it is, for the debug window.</summary>
    public string Label(nint handle) =>
        handle == 0 ? "0"
        : ShowsCircle(handle) ? $"{handle:X} (circle)"
        : handle == ours ? $"{handle:X} (our arrow)"
        : handle == osArrow ? $"{handle:X} (Windows arrow)"
        : $"{handle:X}";

    /// <summary>Frames of the circle drawn so far (the costly part): each frame of a look's loop once, then no more.</summary>
    public long CirclesDrawn => Interlocked.Read(ref circlesDrawn);

    /// <summary>The circle frames kept for the current look; null when none.</summary>
    public CircleFrameStats? CircleFrames { get; private set; }

    /// <summary>
    /// The kept circle frames for the current look, or null: the overlay draws them too, so the circle looks the same
    /// and costs nothing to draw while the camera turns. Only read the kept frames from other threads.
    /// </summary>
    public CircleSprite? Sprite => sprite;

    /// <summary>Asks the worker for the circle frame at a time on the animation clock (for the overlay); any thread.</summary>
    public void WantCircleAt(CircleSettings circle, double seconds)
    {
        if (overlayWish is null) {
            overlayWish = new OverlayWish(circle.Clone(), seconds);
            wake.Set();
        }
    }

    /// <summary>Cursor frames made so far: once per frame of each cursor's kept loop, or one per frame shown when live.</summary>
    public long FramesMade => Interlocked.Read(ref framesMade);

    /// <summary>Frames are being made as they show (fading, colour cycling on a moving circle, a slow speed).</summary>
    public bool LiveFrames { get; private set; }

    /// <summary>Chosen in the debug window for this session: draw the circle over the game, never in the cursor.</summary>
    public bool OverlayOnly { get; set; }

    /// <summary>The loops of frames kept, for the debug window.</summary>
    public FrameCacheStats CacheStats { get; private set; } = new(0, 0, 0, 0);

    /// <summary>The game's arrow, measured for "same size as the game's arrow"; null until known.</summary>
    public CursorMeasure? GameArrowSize { get; private set; }

    /// <summary>Arrow height used for Lightmouse's arrow, outline not included.</summary>
    public float BuiltSize => builtFor.Size;

    /// <summary>Whether a cursor is one of Lightmouse's with the circle drawn in: the current frame or the last one given.</summary>
    public bool ShowsCircle(nint shown) => shown != 0 && (current?.Handle == shown || lastGiven?.Handle == shown);

    /// <summary>
    /// Whether the overlay should draw the circle around the pointer: a cursor shows and the circle isn't in it.
    /// Both the game window's cursor (GetCursor) and the one Windows shows (GetCursorInfo) are asked. Not while the
    /// cursor is hidden: the circle goes with the cursor. In 1.0.1.0, after an interrupted camera turn, the cursor was
    /// seen hidden when the overlay drew in alternate frames; drawing the circle then showed it twice, the overlay's
    /// copy trailing.
    /// </summary>
    public bool CircleNeedsOverlay()
    {
        if (ShowsCircle(GetCursor())) {
            return false;
        }

        var (shown, showing) = WindowsCursor();
        return showing && shown != 0 && !ShowsCircle(shown);
    }

    /// <summary>The cursor Windows is showing, and whether it shows; this thread's cursor if Windows won't say.</summary>
    public static (nint Handle, bool Showing) WindowsCursor()
    {
        var info = new CursorInfo { Size = (uint)sizeof(CursorInfo) };
        if (!GetCursorInfo(ref info)) {
            var own = GetCursor();
            return (own, own != 0);
        }

        return (info.Cursor, (info.Flags & CursorShowing) != 0 && (info.Flags & CursorSuppressed) == 0);
    }

    /// <summary>A copy of the handles seen so far, safe to read from any thread.</summary>
    public List<KeyValuePair<nint, ArrowLearner.Counts>> SeenHandles()
    {
        lock (learnerLock) {
            return [.. learner.Seen];
        }
    }

    public void ForgetLearned()
    {
        lock (learnerLock) {
            learner.Reset();
        }
    }

    /// <summary>The last error from <see cref="Update"/>, shown in the settings; null when fine.</summary>
    public string? LastError { get; private set; }

    /// <param name="circleAlpha">How much of the circle to draw into the cursor: 0 for none.</param>
    public void Update(CursorSettings settings, CircleSettings circle, float circleAlpha)
    {
        if (hook is null) {
            Status = CursorStatus.HookFailed;
            return;
        }

        // Each part on its own: a failure in one must not silently stop the other (it did in 0.1.0 and 0.1.1).
        string? error = null;
        var failed = false;
        try {
            failed = !UpdateArrow(settings);
        }
        catch (Exception e) {
            error = Report("arrow", e);
        }

        try {
            UpdateFrames(circle, circleAlpha);
        }
        catch (Exception e) {
            error ??= Report("circle frames", e);
        }

        // Active while one of ours shows, whether the game's call put it there or Lightmouse's.
        if (IsOurs(GetCursor())) {
            lastReplaced = clock.Elapsed.TotalSeconds;
        }

        LastError = error;
        Status = failed ? CursorStatus.BuildFailed
            : error is not null ? CursorStatus.Error
            : !replacing && current is null && request is null ? CursorStatus.Off
            : clock.Elapsed.TotalSeconds - lastReplaced < 5.0 ? CursorStatus.Active
            : CursorStatus.Waiting;
    }

    private string Report(string what, Exception e)
    {
        var message = $"{what}: {e.GetType().Name}: {e.Message}";
        if (reported.Add(message)) {
            Service.Log.Error(e, $"Lightmouse cursor {what} failed");
        }

        return message;
    }

    /// <summary>The arrow height that matches the game's arrow, whose visible box includes its own outline.</summary>
    public static float MatchedSize(CursorMeasure arrow, CursorSettings settings) =>
        Math.Clamp(arrow.VisibleHeight - 2f * settings.OutlineWidth - 1f, CursorSettings.MinSize, CursorSettings.MaxSize);

    /// <summary>
    /// The raw values in the game's cursor list, for the debug window. Only the numbers: the names next to them are not
    /// valid string pointers (reading them threw in game), so this layout is not to be trusted.
    /// </summary>
    public static List<ulong> ReadSlots()
    {
        var result = new List<ulong>();
        var cursor = GameCursor.Instance();
        if (cursor == null) {
            return result;
        }

        foreach (var handle in cursor->CursorHandles) {
            result.Add(handle);
        }

        return result;
    }

    public void Dispose()
    {
        replacing = false;
        request = null;
        fill = null;
        stopping = true;
        wake.Set();
        hook?.Dispose();
        worker.Join(TimeSpan.FromSeconds(1));
        StopShowing();
        ClearLoops();
        CollectDrawn(); // anything the worker finished at the end belongs to a discarded loop: destroyed
        RestoreArrow();
        wake.Dispose();
    }

    // Lightmouse's arrow: built when the settings change, shown in place of the game's arrow. False if it failed.
    private bool UpdateArrow(CursorSettings settings)
    {
        if (!settings.Enabled) {
            RestoreArrow();
            return true;
        }

        // Measure whichever arrow the game shows: its own, or Windows' with "OS Standard".
        var arrow = GameArrow != 0 ? GameArrow : osArrow;
        if (arrow != measuredHandle) {
            measuredHandle = arrow;
            GameArrowSize = HardwareCursor.Measure(arrow);
        }

        var size = settings.MatchGameSize && GameArrowSize is { VisibleHeight: > 0 } measured
            ? MatchedSize(measured, settings)
            : settings.Size;
        var key = new CursorKey(settings.Shape, size, settings.OutlineWidth, settings.Fill, settings.Outline, settings.Shadow);
        if (ours != 0 && key == builtFor) {
            replacing = true;
            return true;
        }

        var image = CursorRaster.Render(ArrowShapes.Get(settings.Shape), size, settings.OutlineWidth, settings.Fill,
                                        settings.Outline, settings.Shadow);
        var created = HardwareCursor.Create(image);
        if (created == 0) {
            return false;
        }

        var previous = ours;
        ours = created;
        ourImage = image;
        builtFor = key;
        replacing = true;

        // Show it now if Windows shows the game's own arrow (or our previous one), not on the next mouse move.
        // Not when it shows Windows' arrow: over plugin windows Dalamud sets that every frame, and it would flicker.
        var shown = GetCursor();
        if (shown != 0 && shown != osArrow && (shown == previous || IsGameArrow(shown))) {
            SetCursor(ours);
            Trace.Add($"arrow {ours:X}");
        }

        HardwareCursor.Destroy(previous);
        return true;
    }

    // The game's arrow that our arrow stands in for: the last one it replaced, else the one the game uses.
    private nint ArrowStandsFor() => oursStandsFor != 0 ? oursStandsFor : GameArrow != 0 ? GameArrow : osArrow;

    // The game's cursor that one of ours stands in for; any other cursor as it is. Ours are our arrow, the current frame
    // and the last frame Windows was given (it may be destroyed since: the game can still hand it back).
    private nint GameCursorOf(nint handle)
    {
        if (handle == 0) {
            return 0;
        }

        if (handle == ours) {
            return ArrowStandsFor();
        }

        if (current is { } frame && frame.Handle == handle) {
            return frame.Base;
        }

        return lastGiven is { } given && given.Handle == handle ? given.Base : handle;
    }

    private bool IsOurs(nint handle) => handle != 0 && (handle == ours || ShowsCircle(handle));

    // The circle as part of the cursor: show the frame for whatever cursor the game wants. A loop that repeats soon enough
    // is made once (on the worker thread) and kept; otherwise, and while fading, frames are made as they show.
    private void UpdateFrames(CircleSettings circle, float alpha)
    {
        CollectDrawn();
        // Off or too big for a cursor: nothing kept. Too big, or the overlay chosen in the debug window: the overlay draws
        // it (whole), from the kept circle frames when they fit.
        forgetSprite = !circle.Enabled || !CursorComposer.Fits(circle);
        if (forgetSprite || OverlayOnly) {
            StopShowing();
            ClearLoops();
            LiveFrames = false;
            return;
        }

        if (alpha <= 0f) {
            StopShowing(); // the loops made so far stay: the circle comes back
            LiveFrames = false;
            return;
        }

        // The game hid its cursor. The frame showing stays ready, so the circle is in the cursor the moment the game
        // shows it again (it may at once: after an interrupted camera turn the cursor was seen hidden in alternate
        // frames); no new frames are made meanwhile.
        var requested = lastRequested;
        if (requested == 0) {
            request = null;
            fill = null;
            return;
        }

        var arrow = replacing && ourImage is not null && IsGameArrow(requested) ? ourImage : null;
        LiveFrames = alpha < 1f || LoopOf(circle).Live;
        if (LiveFrames) {
            fill = null;
            if (request is not { } wanted || wanted.Base != requested || !ReferenceEquals(wanted.OurArrow, arrow)
                || wanted.Alpha != alpha || wanted.Look != circle.Look) {
                var wasIdle = request is null;
                request = new FrameRequest(requested, arrow, circle.Clone(), alpha);
                if (wasIdle) {
                    wake.Set();
                }
            }

            var live = Interlocked.Exchange(ref published, null);
            if (live is not null) {
                if (live.Base == requested) {
                    Show(live.Handle, live.Base, owned: true);
                }
                else {
                    HardwareCursor.Destroy(live.Handle); // made for a cursor the game no longer wants
                }
            }

            return;
        }

        request = null;
        var loop = LoopFor(requested, arrow, circle);
        var now = clock.Elapsed.TotalSeconds;
        loop.LastUsed = now;
        var index = loop.Frames.IndexAt(now);
        loop.Wanted = index;
        if (loop.Missing > 0 && fill != loop) {
            fill = loop;
            wake.Set();
        }

        var handle = DrawnAtOrBefore(loop, index);
        if (handle != 0) {
            Show(handle, requested, owned: false);
        }
    }

    // Puts a frame in place of the game's cursor. Checked every update, not only when the frame changes: a still circle is
    // one frame, and Windows may be showing the game's cursor again.
    private void Show(nint handle, nint @base, bool owned)
    {
        var old = current;
        var changed = old is null || old.Handle != handle;
        if (changed) {
            current = new Frame(handle, @base, owned);
        }

        // Windows shows the game's cursor, our arrow or the last frame it was given (even when that isn't the previous
        // one): this one goes up instead. Not over Windows' arrow (Dalamud sets it over plugin windows every frame, and
        // they would flicker) or a hidden cursor.
        var shown = GetCursor();
        if (shown != handle && shown != 0 && shown != osArrow && (shown == @base || shown == old?.Handle || IsOurs(shown))) {
            SetCursor(handle);
            lastGiven = current;
            FramesShown++;
            Trace.Add($"show {handle:X}");
        }
        else if (changed) {
            Trace.Add($"frame {handle:X} waits ({Label(shown)} shows)");
        }

        if (changed && old is { Owned: true }) {
            HardwareCursor.Destroy(old.Handle);
        }
    }

    private void StopShowing()
    {
        request = null;
        fill = null;
        var pending = Interlocked.Exchange(ref published, null);
        if (pending is not null) {
            HardwareCursor.Destroy(pending.Handle); // never shown
        }

        PutBackGameCursor();
        var frame = current;
        if (frame is not null) {
            Trace.Add("stop");
        }

        current = null;
        if (frame is { Owned: true }) {
            HardwareCursor.Destroy(frame.Handle);
        }
    }

    // If Windows shows a frame with the circle (the current one or the last one given), the game's cursor it stands in
    // for goes back up: our arrow for the game's arrow.
    private void PutBackGameCursor()
    {
        var shown = GetCursor();
        if (!ShowsCircle(shown)) {
            return;
        }

        var game = GameCursorOf(shown);
        var back = replacing && ours != 0 && IsGameArrow(game) ? ours : game;
        SetCursor(back);
        Trace.Add($"put back {Label(back)}");
    }

    // The loop for this cursor and look, started if new. Loops for an old look or an old arrow are thrown away.
    private FrameLoopSet LoopFor(nint @base, CursorImage? arrow, CircleSettings circle)
    {
        var look = circle.Look;
        foreach (var existing in loops) {
            if (existing.Base == @base && ReferenceEquals(existing.OurArrow, arrow) && existing.Look == look) {
                return existing;
            }
        }

        for (var i = loops.Count - 1; i >= 0; i--) {
            var old = loops[i];
            if (old.Look != look || (old.OurArrow is not null && !ReferenceEquals(old.OurArrow, ourImage))) {
                Discard(old);
            }
        }

        var copy = circle.Clone();
        var frames = LoopOf(copy);
        var bytes = EstimatedBytes(copy, frames);
        while (loops.Count > 0 && (loops.Count >= MaxLoops
                                   || loops.Sum(l => l.Handles.Length) + frames.Count > MaxCursorFrames
                                   || loops.Sum(l => EstimatedBytes(l.Circle, l.Frames)) + bytes > CursorBudgetBytes)) {
            Discard(loops.MinBy(l => l.LastUsed)!);
        }

        var loop = new FrameLoopSet(@base, arrow, copy, frames);
        loops.Add(loop);
        UpdateStats();
        return loop;
    }

    // The same for every cursor with this circle, so they share the circle's frames.
    private static FrameLoop LoopOf(CircleSettings circle)
    {
        var size = CursorComposer.EstimatedSize(circle);
        return FrameLoop.For(circle, (int)Math.Clamp(LoopBudgetBytes / (4L * size * size), MinFramesPerLoop, MaxFramesPerLoop));
    }

    private static long EstimatedBytes(CircleSettings circle, FrameLoop frames)
    {
        var size = CursorComposer.EstimatedSize(circle);
        return 4L * size * size * frames.Count;
    }

    private static nint DrawnAtOrBefore(FrameLoopSet loop, int index)
    {
        var count = loop.Handles.Length;
        for (var k = 0; k < count; k++) {
            var handle = loop.Handles[(index - k + count) % count];
            if (handle != 0) {
                return handle;
            }
        }

        return 0;
    }

    private void Discard(FrameLoopSet loop)
    {
        loop.Discarded = true;
        if (fill == loop) {
            fill = null;
        }

        if (current is { Owned: false } frame && Array.IndexOf(loop.Handles, frame.Handle) >= 0) {
            StopShowing();
        }
        else if (GetCursor() is var shown && shown != 0 && Array.IndexOf(loop.Handles, shown) >= 0) {
            PutBackGameCursor(); // an older frame of this loop still showing
        }

        foreach (var handle in loop.Handles) {
            HardwareCursor.Destroy(handle);
        }

        Array.Clear(loop.Handles);
        loops.Remove(loop);
        UpdateStats();
    }

    private void ClearLoops()
    {
        while (loops.Count > 0) {
            Discard(loops[^1]);
        }
    }

    // Frames the worker finished: into their loop, or destroyed if the loop is gone.
    private void CollectDrawn()
    {
        var any = false;
        while (drawn.TryDequeue(out var d)) {
            if (d.Loop.Discarded || d.Handle == 0 || d.Loop.Handles[d.Index] != 0) {
                HardwareCursor.Destroy(d.Handle);
                continue;
            }

            d.Loop.Handles[d.Index] = d.Handle;
            d.Loop.Missing--;
            d.Loop.Bytes += d.Bytes;
            any = true;
        }

        if (any) {
            UpdateStats();
        }
    }

    private void UpdateStats() =>
        CacheStats = new FrameCacheStats(loops.Count, loops.Sum(l => l.Handles.Length - l.Missing),
                                         loops.Sum(l => l.Handles.Length), loops.Sum(l => l.Bytes));

    private void WorkerLoop()
    {
        // The circle for the current look: each frame of its loop drawn once and kept (recoloured when the colour cycles),
        // whichever cursor it goes with and however faded.
        var counted = 0;
        CursorImage CircleAt(CircleSettings circle, double seconds)
        {
            var kept = sprite;
            if (kept is null || kept.Look != circle.Look) {
                kept = sprite = new CircleSprite(circle);
                counted = 0;
            }

            var image = kept.At(seconds);
            if (kept.Drawn != counted) {
                Interlocked.Add(ref circlesDrawn, kept.Drawn - counted);
                counted = kept.Drawn;
                CircleFrames = new CircleFrameStats(kept.Drawn, kept.Count, kept.Seconds, kept.Bytes);
            }

            return image;
        }

        var images = new Dictionary<nint, CursorImage?>();
        CursorImage? ImageOf(nint @base, CursorImage? arrow)
        {
            if (arrow is not null) {
                return arrow;
            }

            if (!images.TryGetValue(@base, out var image)) {
                if (images.Count >= MaxCachedImages) {
                    images.Clear();
                }

                image = images[@base] = HardwareCursor.ReadImage(@base);
            }

            return image;
        }

        while (!stopping) {
            // The overlay's wish first: it is drawing the circle the slow way until the frame is kept.
            if (Interlocked.Exchange(ref overlayWish, null) is { } wish) {
                try {
                    CircleAt(wish.Circle, wish.Seconds);
                }
                catch (Exception e) {
                    if (!loggedWorkerError) {
                        loggedWorkerError = true;
                        Service.Log.Error(e, "Drawing a circle frame failed");
                    }
                }

                continue;
            }

            var live = request;
            var loop = fill;
            var index = live is null && loop is { Discarded: false } ? loop.TakeNext() : -1;
            if (live is null && index < 0) {
                if (forgetSprite && sprite is not null) {
                    sprite = null;
                    counted = 0;
                    CircleFrames = null;
                }

                wake.WaitOne(250);
                continue;
            }

            try {
                if (live is not null) {
                    var circle = CircleAt(live.Circle, clock.Elapsed.TotalSeconds);
                    var image = CursorComposer.Combine(circle, ImageOf(live.Base, live.OurArrow), live.Alpha);
                    var handle = HardwareCursor.Create(image);
                    Interlocked.Increment(ref framesMade);
                    if (handle != 0) {
                        var unshown = Interlocked.Exchange(ref published, new Frame(handle, live.Base, Owned: true));
                        if (unshown is not null) {
                            HardwareCursor.Destroy(unshown.Handle); // never picked up, so never shown
                        }
                    }

                    wake.WaitOne(FrameMilliseconds);
                }
                else {
                    var circle = CircleAt(loop!.Circle, loop.Frames.TimeOf(index));
                    var image = CursorComposer.Combine(circle, ImageOf(loop.Base, loop.OurArrow), 1f);
                    var handle = HardwareCursor.Create(image);
                    Interlocked.Increment(ref framesMade);
                    drawn.Enqueue(new DrawnFrame(loop, index, handle, 4L * image.Width * image.Height));
                }
            }
            catch (Exception e) {
                if (!loggedWorkerError) {
                    loggedWorkerError = true;
                    Service.Log.Error(e, "Drawing a cursor frame failed");
                }

                wake.WaitOne(250);
            }
        }

        var left = Interlocked.Exchange(ref published, null);
        if (left is not null) {
            HardwareCursor.Destroy(left.Handle);
        }
    }

    private bool IsGameArrow(nint handle) =>
        handle != 0 && handle != ours && (handle == osArrow || handle == GameArrow);

    private nint SetCursorDetour(nint cursor)
    {
        var set = cursor;
        try {
            // One of ours handed back (the game may keep what GetCursor said, to put its cursor back after hiding it): it
            // means the game's cursor it stood for.
            var wanted = GameCursorOf(cursor);
            if (wanted != cursor) {
                HandedBack++;
            }

            lastRequested = wanted;
            set = wanted;
            if (wanted != 0) {
                Calls++;
                var uiSaysArrow = UiSaysArrow();
                lock (learnerLock) {
                    learner.Observe(wanted, uiSaysArrow);
                }

                set = StandInFor(wanted);
            }
        }
        catch (Exception e) {
            Service.Log.Error(e, "SetCursor detour failed");
        }

        Trace.Add(set == cursor ? $"game {Label(cursor)}" : $"game {Label(cursor)} as {Label(set)}");

        // The game gets its own cursor back, never one of ours to keep.
        return GameCursorOf(hook!.Original(set));
    }

    // What Windows shows for one of the game's cursors: the frame with the circle made for it, our arrow, or itself.
    private nint StandInFor(nint game)
    {
        if (current is { } frame && frame.Base == game) {
            Replaced++;
            lastReplaced = clock.Elapsed.TotalSeconds;
            lastGiven = frame;
            return frame.Handle;
        }

        if (replacing && ours != 0 && IsGameArrow(game)) {
            Replaced++;
            lastReplaced = clock.Elapsed.TotalSeconds;
            oursStandsFor = game;
            return ours;
        }

        return game;
    }

    private static bool UiSaysArrow()
    {
        var stage = AtkStage.Instance();
        return stage != null && stage->AtkCursor.Type == AtkCursor.CursorType.Arrow;
    }

    private void RestoreArrow()
    {
        replacing = false;
        if (ours == 0) {
            return;
        }

        if (GetCursor() == ours) {
            SetCursor(ArrowStandsFor());
        }

        HardwareCursor.Destroy(ours);
        ours = 0;
        ourImage = null;
        builtFor = default;
    }

    /// <summary>A cursor shown in place of <paramref name="Base"/>; owned frames (drawn live) are destroyed once replaced.</summary>
    private sealed record Frame(nint Handle, nint Base, bool Owned);

    private readonly record struct DrawnFrame(FrameLoopSet Loop, int Index, nint Handle, long Bytes);

    /// <summary>The frames of one loop for one of the game's cursors and one look of the circle.</summary>
    private sealed class FrameLoopSet
    {
        private readonly bool[] taken; // worker thread only
        private int takenCount;        // worker thread only

        public FrameLoopSet(nint @base, CursorImage? ourArrow, CircleSettings circle, FrameLoop frames)
        {
            Base = @base;
            OurArrow = ourArrow;
            Circle = circle;
            Look = circle.Look;
            Frames = frames;
            Handles = new nint[frames.Count];
            taken = new bool[frames.Count];
            Missing = frames.Count;
        }

        public nint Base { get; }
        public CursorImage? OurArrow { get; }
        public CircleSettings Circle { get; }
        public CircleLook Look { get; }
        public FrameLoop Frames { get; }

        // Framework thread only.
        public nint[] Handles { get; }
        public int Missing { get; set; }
        public long Bytes { get; set; }
        public double LastUsed { get; set; }

        // Both threads.
        public volatile bool Discarded;
        public volatile int Wanted;

        /// <summary>Worker thread: the next frame to draw, from the one showing now on; -1 once all are taken.</summary>
        public int TakeNext()
        {
            var count = taken.Length;
            if (takenCount >= count) {
                return -1;
            }

            var start = Math.Clamp(Wanted, 0, count - 1);
            for (var k = 0; k < count; k++) {
                var i = (start + k) % count;
                if (!taken[i]) {
                    taken[i] = true;
                    takenCount++;
                    return i;
                }
            }

            return -1;
        }
    }

    private sealed record OverlayWish(CircleSettings Circle, double Seconds);

    private sealed record FrameRequest(nint Base, CursorImage? OurArrow, CircleSettings Circle, float Alpha)
    {
        public CircleLook Look { get; } = Circle.Look;
    }

    private readonly record struct CursorKey(ArrowShape Shape, float Size, float Outline, Vector4 Fill, Vector4 OutlineColor, bool Shadow);
}
