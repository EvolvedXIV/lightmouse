using System.Linq;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Lightmouse.Configuration;
using Lightmouse.Cursor;
using Lightmouse.Input;

namespace Lightmouse.Windows;

/// <summary>
/// What the game reports about the mouse and its cursors, live, to confirm in game what can't be tested elsewhere:
/// which cursor slot is the arrow, and how camera rotation shows. "Copy" puts it all on the clipboard.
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
        Size = new Vector2(520, 620);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var text = Describe();
        if (ImGui.Button("Copy to clipboard")) {
            ImGui.SetClipboardText(text);
        }

        ImGui.SameLine();
        ImGui.TextDisabled("Paste it to whoever is fixing Lightmouse.");

        var debug = plugin.Configuration.Debug;
        var changed = false;
        ImGui.SetNextItemWidth(Widgets.ItemWidth);
        changed |= ImGui.SliderInt("Arrow slot (-1 = by name)", ref debug.ArrowSlot, -1, 15, "%d", ImGuiSliderFlags.AlwaysClamp);
        changed |= Widgets.EnumCombo("Rotation signal", ref debug.RotationSignal, Signals);
        if (changed) {
            plugin.Configuration.Sanitize();
            plugin.Configuration.Save();
        }

        ImGui.Separator();
        using var child = ImRaii.Child("##state");
        if (child) {
            ImGui.TextUnformatted(text);
        }
    }

    private string Describe()
    {
        var s = plugin.Reader.Current;
        var swapper = plugin.Swapper;
        var sb = new StringBuilder();
        sb.AppendLine($"Lightmouse {typeof(Plugin).Assembly.GetName().Version}{(Plugin.IsTestingBuild ? " (testing)" : string.Empty)}");
        sb.AppendLine();
        sb.AppendLine("Cursor swap");
        sb.AppendLine($"  status {swapper.Status}, slot {swapper.Slot}, ours 0x{swapper.OurHandle:X}, game's 0x{swapper.OriginalHandle:X}");
        if (swapper.GameArrow is { } m) {
            sb.AppendLine($"  game's arrow: image {m.Width}x{m.Height}, visible {m.VisibleWidth}x{m.VisibleHeight}, hotspot {m.HotspotX},{m.HotspotY}, alpha {m.HasAlpha}");
        }

        sb.AppendLine($"  arrow height built {swapper.BuiltSize:0.#} px");
        sb.AppendLine($"  Windows cursor now 0x{NativeMethods.GetCursor():X}");
        foreach (var (index, name, handle) in CursorSwapper.ReadSlots().Where(e => e.Handle != 0 || e.Name.Length > 0)) {
            sb.AppendLine($"  [{index,2}] 0x{handle:X} {name}");
        }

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
        return sb.ToString();
    }

    private static string Fmt(Vector2 v) => $"({v.X:0},{v.Y:0})";
}
