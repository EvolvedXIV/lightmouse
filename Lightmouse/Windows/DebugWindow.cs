#if TESTING
// Testing builds only (dotnet build -p:TestingBuild=true): releases leave the debug window and command out.
using System;
using System.Linq;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Lightmouse.Configuration;
using Lightmouse.Cursor;

namespace Lightmouse.Windows;

/// <summary>
/// What the game reports about the mouse and its cursors, live, to confirm in game what can't be tested elsewhere:
/// which cursor handle is the arrow, and how camera rotation shows. "Copy" puts it all on the clipboard.
/// </summary>
internal sealed class DebugWindow : Window
{
    private static readonly (RotationSignal Value, string Name)[] Signals =
    [
        (RotationSignal.Auto, "Auto (game cursor hidden)"),
        (RotationSignal.CursorHidden, "Cursor.IsCursorVisible is false"),
        (RotationSignal.AtkCursorHidden, "AtkCursor hidden"),
        (RotationSignal.DragButtons, "UIInputData drag buttons"),
        (RotationSignal.ButtonHeld, "Any held button"),
    ];

    private readonly Plugin plugin;

    public DebugWindow(Plugin plugin) : base("Lightmouse debug###LightmouseDebug")
    {
        this.plugin = plugin;
        Size = new Vector2(560, 680);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        string text;
        try {
            text = Describe();
        }
        catch (Exception e) {
            // Show what broke instead of failing to draw (0.1.0 and 0.1.1 did).
            text = $"Could not read everything: {e}";
        }

        if (ImGui.Button("Copy to clipboard")) {
            ImGui.SetClipboardText(text);
        }

        ImGui.SameLine();
        var frozen = plugin.Cursor.Trace.Frozen;
        if (ImGui.Checkbox("Freeze the last frames", ref frozen)) {
            plugin.Cursor.Trace.Frozen = frozen;
        }

        ImGui.SameLine();
        ImGui.TextDisabled("Paste it to whoever is fixing Lightmouse.");

        var signal = plugin.RotationSignal;
        if (Widgets.EnumCombo("Rotation signal (until the game restarts)", ref signal, Signals)) {
            plugin.RotationSignal = signal;
        }

        var overlayOnly = plugin.Cursor.OverlayOnly;
        if (ImGui.Checkbox("Draw the circle over the game, not in the cursor (until the game restarts)", ref overlayOnly)) {
            plugin.Cursor.OverlayOnly = overlayOnly;
        }

        DrawHandles();

        ImGui.Separator();
        using var child = ImRaii.Child("##state");
        if (child) {
            ImGui.TextUnformatted(text);
        }
    }

    // The handles the game passed to SetCursor, with a button to treat one as the arrow for this session.
    private void DrawHandles()
    {
        var cursor = plugin.Cursor;
        ImGui.TextUnformatted("Cursors the game has set (calls while its UI cursor type was Arrow / otherwise):");
        ImGui.SameLine();
        if (ImGui.SmallButton("Forget")) {
            cursor.ForgetLearned();
        }

        using var table = ImRaii.Table("##handles", 3, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingFixedFit);
        if (!table) {
            return;
        }

        foreach (var (handle, counts) in cursor.SeenHandles().OrderByDescending(e => e.Value.WithArrow + e.Value.Other).Take(12)) {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"0x{handle:X}{Label(handle)}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{counts.WithArrow} / {counts.Other}");
            ImGui.TableNextColumn();
            using var id = ImRaii.PushId(handle.ToString());
            if (cursor.ManualArrow == handle) {
                if (ImGui.SmallButton("Stop using as arrow")) {
                    cursor.ManualArrow = 0;
                }
            }
            else if (ImGui.SmallButton("Use as arrow")) {
                cursor.ManualArrow = handle;
            }
        }
    }

    private string Label(nint handle)
    {
        var c = plugin.Cursor;
        var labels = new[]
        {
            handle == c.OsArrow ? "Windows arrow" : null,
            handle == c.LearnedArrow ? "learned arrow" : null,
            handle == c.ManualArrow ? "chosen" : null,
        }.Where(l => l is not null).ToArray();
        return labels.Length == 0 ? string.Empty : $" ({string.Join(", ", labels)})";
    }

    // Where the circle is drawn at this moment, and why: the cursor's frames, or the overlay.
    private string CircleNow()
    {
        var circle = plugin.Configuration.Circle;
        var c = plugin.Cursor;
        if (!circle.Enabled) {
            return "off";
        }

        if (plugin.Visibility.Alpha <= 0f) {
            return "hidden by its rules";
        }

        var shown = NativeMethods.GetCursor();
        if (c.ShowsCircle(shown)) {
            return "part of the cursor (kept frames, 30 a second)";
        }

        var why = plugin.Reader.Current.Rotating ? "the camera is turning, so the game hides its cursor"
            : !Cursor.CursorComposer.Fits(circle) ? "too big for a cursor"
            : c.OverlayOnly ? "that is chosen in this window"
            : shown == c.OsArrow ? "Windows shows its own arrow (over a plugin window?)"
            : shown == 0 ? "no cursor is showing"
            : "no cursor frame is showing yet";
        var o = plugin.Overlay;
        return $"over the game, because {why}: game frames from kept frames {o.KeptDraws} ({o.TexturesMade} textures), " +
               $"as ImGui shapes {o.ShapeDraws} (until a frame is kept, or too big)";
    }

    private string Describe()
    {
        var s = plugin.Reader.Current;
        var c = plugin.Cursor;
        var sb = new StringBuilder();
        sb.AppendLine($"Lightmouse {typeof(Plugin).Assembly.GetName().Version}{(Plugin.IsTestingBuild ? " (testing)" : string.Empty)}");
        sb.AppendLine();
        sb.AppendLine("Cursor");
        sb.AppendLine($"  status {c.Status}{(c.HookError is null ? string.Empty : $" ({c.HookError})")}, SetCursor calls {c.Calls}, replaced {c.Replaced}");
        sb.AppendLine($"  ours 0x{c.OurHandle:X}, Windows arrow 0x{c.OsArrow:X}, learned 0x{c.LearnedArrow:X}, chosen 0x{c.ManualArrow:X}");
        if (c.LastError is not null) {
            sb.AppendLine($"  error: {c.LastError}");
        }
        var own = NativeMethods.GetCursor();
        var (shown, showing) = CursorReplacer.WindowsCursor();
        sb.AppendLine($"  game asked for 0x{c.LastRequested:X}, game window's cursor 0x{own:X}{Kind(own)}, Windows shows 0x{shown:X}{Kind(shown)}{(showing ? string.Empty : " (hidden)")}");
        sb.AppendLine($"  window class cursor 0x{NativeMethods.GetClassLongPtr(Service.PluginInterface.UiBuilder.WindowHandlePtr, NativeMethods.GclpHCursor):X}");
        sb.AppendLine($"  circle frame 0x{c.FrameHandle:X}, frames shown {c.FramesShown}, circle alpha {plugin.Visibility.Alpha:0.00}");
        sb.AppendLine($"  circle now: {CircleNow()}");
        sb.AppendLine($"  circle frames drawn {c.CirclesDrawn} (for the cursor only: each frame of a look's loop once), kept {c.CircleFrames?.ToString() ?? "none"}");
        sb.AppendLine($"  cursor frames made {c.FramesMade}, kept {c.CacheStats}");
        sb.AppendLine($"  frames made as they show: {(c.LiveFrames ? "yes (fading, colour cycling on a moving circle, or a slow speed)" : "no")}, overlay only {c.OverlayOnly}");
        if (c.GameArrowSize is { } m) {
            sb.AppendLine($"  game's arrow: image {m.Width}x{m.Height}, visible {m.VisibleWidth}x{m.VisibleHeight}, hotspot {m.HotspotX},{m.HotspotY}, alpha {m.HasAlpha}");
        }

        sb.AppendLine($"  arrow height built {c.BuiltSize:0.#} px");
        foreach (var (handle, counts) in c.SeenHandles().OrderByDescending(e => e.Value.WithArrow + e.Value.Other).Take(12)) {
            sb.AppendLine($"  seen 0x{handle:X}{Label(handle)}: {counts.WithArrow} with Arrow, {counts.Other} otherwise");
        }

        sb.AppendLine($"  game's cursor list (layout unconfirmed): {string.Join(" ", CursorReplacer.ReadSlots().Select(v => $"{v:X}"))}");

        sb.AppendLine();
        sb.AppendLine("Game cursor");
        sb.AppendLine($"  software {s.UseSoftwareCursor}, visible {s.CursorVisible}, not captured {s.MouseNotCaptured}, outside {s.CursorOutsideViewport}");
        sb.AppendLine($"  active type {s.ActiveCursorType}, hardware size {s.HardwareCursorSize}");
        sb.AppendLine($"  AtkCursor type {s.AtkType}, visible {s.AtkVisible}");
        sb.AppendLine();
        sb.AppendLine("Mouse");
        sb.AppendLine($"  held {s.ButtonsHeld}, drag buttons {s.DragButtons}, focused {s.GameWindowFocused}");
        sb.AppendLine($"  Windows {Fmt(s.Position)}, game {Fmt(s.GamePosition)}, ImGui {Fmt(ImGui.GetIO().MousePos)}, viewport at {Fmt(ImGui.GetMainViewport().Pos)}");
        sb.AppendLine($"  button held {s.ButtonHeld}, rotation signal {s.RotationSignal}, rotating {s.Rotating}, anchor {Fmt(s.Anchor)}");
        sb.AppendLine();
        var g = s.Situation;
        sb.AppendLine("Situation");
        sb.AppendLine($"  combat {g.InCombat}, duty {g.InDuty}, PvP {g.InPvP}, weapon {g.WeaponDrawn}, still for {g.SecondsSinceMoved:0.0} s");
        sb.AppendLine($"  circle rules allow it: {plugin.Configuration.Circle.Rules.Allows(g)}");
        sb.AppendLine();
        var shake = plugin.Shake;
        var shakeSettings = plugin.Configuration.Shake;
        sb.AppendLine("Shake");
        sb.AppendLine($"  {(shakeSettings.Enabled ? "on" : "off")}, effect {shakeSettings.Effect}, reversals in the window " +
                      $"{shake.Reversals} of {shakeSettings.BackAndForths}, played {shake.Played}, now " +
                      $"{(shake.Playing is { } playing ? $"{playing.GetType().Name} at {playing.Age:0.00} s" : "nothing")}");
        sb.AppendLine($"  game window in front {NativeMethods.GetForegroundWindow() == Service.PluginInterface.UiBuilder.WindowHandlePtr}, " +
                      $"additive blending {(Rendering.AdditiveBlend.Available ? "on" : "unavailable (drawn normally)")}");
        sb.AppendLine();
        var frozen = c.Trace.Frozen ? " (frozen)" : string.Empty;
        sb.AppendLine($"Last {CursorTrace.Frames} frames, oldest first{frozen}: SetCursor calls by the game (\"as\": what " +
                      "Windows was given instead) and by Lightmouse, then the cursor showing when the overlay drew");
        foreach (var line in c.Trace.Lines()) {
            sb.Append("  ").AppendLine(line);
        }

        return sb.ToString();
    }

    private string Kind(nint handle)
    {
        var c = plugin.Cursor;
        return c.ShowsCircle(handle) ? " (cursor with circle)" : handle == c.OurHandle && handle != 0 ? " (our arrow)" : string.Empty;
    }

    private static string Fmt(Vector2 v) => $"({v.X:0},{v.Y:0})";
}
#endif
