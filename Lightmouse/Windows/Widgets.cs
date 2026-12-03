using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;

namespace Lightmouse.Windows;

/// <summary>Small ImGui helpers shared by the windows.</summary>
internal static class Widgets
{
    private const ImGuiColorEditFlags ColorFlags =
        ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.AlphaPreviewHalf;

    public static float ItemWidth => 220 * ImGui.GetIO().FontGlobalScale;

    public static void SectionHeader(string title)
    {
        ImGui.Spacing();
        ImGui.TextColored(ImGuiColors.DalamudViolet, title);
        ImGui.Separator();
    }

    public static void HelpMarker(string text)
    {
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered()) {
            using var tooltip = ImRaii.Tooltip();
            ImGui.PushTextWrapPos(ImGui.GetFontSize() * 30f);
            ImGui.TextUnformatted(text);
            ImGui.PopTextWrapPos();
        }
    }

    /// <summary>A colour swatch with transparency, then its label.</summary>
    public static bool Color(string label, ref Vector4 color, string? help = null)
    {
        var changed = ImGui.ColorEdit4($"{label}##color", ref color, ColorFlags);
        if (help is not null) {
            HelpMarker(help);
        }

        return changed;
    }

    public static bool Slider(string label, ref float value, float min, float max, string format = "%.1f px")
    {
        ImGui.SetNextItemWidth(ItemWidth);
        return ImGui.SliderFloat(label, ref value, min, max, format, ImGuiSliderFlags.AlwaysClamp);
    }

    public static bool SliderInt(string label, ref int value, int min, int max)
    {
        ImGui.SetNextItemWidth(ItemWidth);
        return ImGui.SliderInt(label, ref value, min, max, "%d", ImGuiSliderFlags.AlwaysClamp);
    }

    public static bool EnumCombo<T>(string label, ref T value, IReadOnlyList<(T Value, string Name)> options) where T : struct, Enum
    {
        var preview = string.Empty;
        foreach (var (optionValue, name) in options) {
            if (EqualityComparer<T>.Default.Equals(optionValue, value)) {
                preview = name;
                break;
            }
        }

        var changed = false;
        ImGui.SetNextItemWidth(ItemWidth);
        using var combo = ImRaii.Combo(label, preview);
        if (combo) {
            foreach (var (optionValue, name) in options) {
                var selected = EqualityComparer<T>.Default.Equals(optionValue, value);
                if (ImGui.Selectable(name, selected)) {
                    value = optionValue;
                    changed = true;
                }
            }
        }

        return changed;
    }

    /// <summary>A dark or light box to preview something on; returns its rectangle.</summary>
    public static (Vector2 Min, Vector2 Max) PreviewBox(string id, Vector2 size, Vector4 background)
    {
        var min = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton(id, size, ImGuiButtonFlags.None);
        var max = min + size;
        ImGui.GetWindowDrawList().AddRectFilled(min, max, ImGui.GetColorU32(background), 6f * ImGui.GetIO().FontGlobalScale);
        return (min, max);
    }
}
