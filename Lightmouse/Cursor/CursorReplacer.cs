using System;
using System.Collections.Generic;
using System.Diagnostics;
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
/// <item>With the circle as part of the cursor: an image of the game's cursor (or Lightmouse's arrow) with the circle
/// around its hotspot, redrawn about 30 times a second by a worker thread and stepped through with SetCursor, so the
/// circle moves with the pointer exactly.</item>
/// <item>Otherwise, for the game's arrow only: Lightmouse's arrow, drawn from the settings.</item>
/// </list>
/// Null (hidden cursor) always passes through. The game's arrow is Windows' own arrow with "Hardware Cursor: OS
/// Standard", or its own handle: the one <see cref="ArrowLearner"/> sees used with the arrow cursor type (or one picked
/// in the debug window). The game's cursor list (<c>Cursor.CursorHandles</c>/<c>CursorNames</c>) is not used: its names
/// are not valid pointers in game. Call <see cref="Update"/> from the framework thread (the game window's thread:
/// SetCursor works per thread).
/// </summary>
internal sealed unsafe class CursorReplacer : IDisposable
{
    private const int FrameMilliseconds = 33;
    private const int MaxCachedImages = 32;

    private delegate nint SetCursorDelegate(nint cursor);

    private readonly Hook<SetCursorDelegate>? hook;
    private readonly ArrowLearner learner = new();
    private readonly object learnerLock = new();
    private readonly nint osArrow = LoadCursor(0, IdcArrow);
    private readonly Stopwatch clock;

    // Lightmouse's arrow without the circle.
    private volatile bool replacing;
    private nint ours;
    private CursorImage? ourImage;
    private CursorKey builtFor;
    private nint measuredHandle;

    // The game's last request, and the circle frames.
    private nint lastRequested;
    private volatile Frame? current;
    private Frame? published;
    private volatile FrameRequest? request;
    private readonly Thread worker;
    private readonly AutoResetEvent wake = new(false);
    private volatile bool stopping;
    private bool loggedWorkerError;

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

        worker = new Thread(WorkerLoop) { IsBackground = true, Name = "Lightmouse cursor frames" };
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

    /// <summary>The game's arrow, measured for "same size as the game's arrow"; null until known.</summary>
    public CursorMeasure? GameArrowSize { get; private set; }

    /// <summary>Arrow height used for Lightmouse's arrow, outline not included.</summary>
    public float BuiltSize => builtFor.Size;

    /// <summary>Whether Windows is showing the cursor with the circle drawn in.</summary>
    public bool ShowsCircle(nint shown) => shown != 0 && current is { } frame && frame.Handle == shown;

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

        LastError = error;
        Status = failed ? CursorStatus.BuildFailed
            : error is not null ? CursorStatus.Error
            : !replacing && request is null ? CursorStatus.Off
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
        stopping = true;
        wake.Set();
        hook?.Dispose();
        worker.Join(TimeSpan.FromSeconds(1));
        DropFrames();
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
        }

        HardwareCursor.Destroy(previous);
        return true;
    }

    // The circle as part of the cursor: ask the worker for frames of whatever cursor the game wants, and show each.
    private void UpdateFrames(CircleSettings circle, float alpha)
    {
        var requested = lastRequested;
        if (!circle.PartOfCursor || alpha <= 0f || requested == 0) {
            DropFrames();
            return;
        }

        var useOurArrow = replacing && ourImage is not null && IsGameArrow(requested);
        request = new FrameRequest(requested, useOurArrow ? ourImage : null, circle.Clone(), alpha);

        var frame = Interlocked.Exchange(ref published, null);
        if (frame is null) {
            return;
        }

        if (frame.Base != requested) {
            HardwareCursor.Destroy(frame.Handle); // made for a cursor the game no longer wants
            return;
        }

        var old = current;
        current = frame;
        var shown = GetCursor();
        if (shown != 0 && shown != osArrow && (shown == old?.Handle || shown == frame.Base || (shown == ours && ours != 0))) {
            SetCursor(frame.Handle);
            FramesShown++;
        }

        if (old is not null) {
            HardwareCursor.Destroy(old.Handle);
        }
    }

    private void DropFrames()
    {
        request = null;
        var pending = Interlocked.Exchange(ref published, null);
        if (pending is not null) {
            HardwareCursor.Destroy(pending.Handle);
        }

        var frame = current;
        if (frame is null) {
            return;
        }

        current = null;
        if (GetCursor() == frame.Handle) {
            SetCursor(replacing && ours != 0 && IsGameArrow(frame.Base) ? ours : frame.Base);
        }

        HardwareCursor.Destroy(frame.Handle);
    }

    private void WorkerLoop()
    {
        var images = new Dictionary<nint, CursorImage?>();
        while (!stopping) {
            wake.WaitOne(request is null ? 250 : FrameMilliseconds);
            var job = request;
            if (stopping || job is null) {
                continue;
            }

            try {
                var cursor = job.OurArrow;
                if (cursor is null && !images.TryGetValue(job.Base, out cursor)) {
                    if (images.Count >= MaxCachedImages) {
                        images.Clear();
                    }

                    cursor = images[job.Base] = HardwareCursor.ReadImage(job.Base);
                }

                var image = CursorComposer.Compose(cursor, job.Circle, clock.Elapsed.TotalSeconds, job.Alpha);
                var handle = HardwareCursor.Create(image);
                if (handle == 0) {
                    continue;
                }

                var unshown = Interlocked.Exchange(ref published, new Frame(handle, job.Base));
                if (unshown is not null) {
                    HardwareCursor.Destroy(unshown.Handle); // never picked up, so never shown
                }
            }
            catch (Exception e) {
                if (!loggedWorkerError) {
                    loggedWorkerError = true;
                    Service.Log.Error(e, "Drawing a cursor frame failed");
                }
            }
        }

        var left = Interlocked.Exchange(ref published, null);
        if (left is not null) {
            HardwareCursor.Destroy(left.Handle);
        }
    }

    private bool IsGameArrow(nint handle) =>
        handle != 0 && handle != ours && (handle == osArrow || handle == GameArrow);

    private bool IsOurs(nint handle) => handle != 0 && (handle == ours || handle == current?.Handle);

    private nint SetCursorDetour(nint cursor)
    {
        try {
            if (!IsOurs(cursor)) {
                lastRequested = cursor;
                if (cursor != 0) {
                    Calls++;
                    var uiSaysArrow = UiSaysArrow();
                    lock (learnerLock) {
                        learner.Observe(cursor, uiSaysArrow);
                    }

                    if (current is { } frame && frame.Base == cursor) {
                        Replaced++;
                        lastReplaced = clock.Elapsed.TotalSeconds;
                        return hook!.Original(frame.Handle);
                    }

                    if (replacing && ours != 0 && IsGameArrow(cursor)) {
                        Replaced++;
                        lastReplaced = clock.Elapsed.TotalSeconds;
                        return hook!.Original(ours);
                    }
                }
            }
        }
        catch (Exception e) {
            Service.Log.Error(e, "SetCursor detour failed");
        }

        return hook!.Original(cursor);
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
            SetCursor(GameArrow != 0 ? GameArrow : osArrow);
        }

        HardwareCursor.Destroy(ours);
        ours = 0;
        ourImage = null;
        builtFor = default;
    }

    private sealed record Frame(nint Handle, nint Base);

    private sealed record FrameRequest(nint Base, CursorImage? OurArrow, CircleSettings Circle, float Alpha);

    private readonly record struct CursorKey(ArrowShape Shape, float Size, float Outline, Vector4 Fill, Vector4 OutlineColor, bool Shadow);
}
