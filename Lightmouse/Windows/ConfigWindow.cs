using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Lightmouse.Configuration;
using Lightmouse.Cursor;
using Lightmouse.Rendering;

namespace Lightmouse.Windows;

/// <summary>The settings window: one tab each for the cursor, the camera dot, the circle and shaking the mouse.</summary>
internal sealed class ConfigWindow : Window, IDisposable
{
    private static readonly (ArrowShape Value, string Name)[] Shapes =
    [
        (ArrowShape.Classic, "Classic"),
        (ArrowShape.Slim, "Slim"),
        (ArrowShape.Dart, "Dart (no tail)"),
    ];

    private static readonly (CircleStyle Value, string Name)[] Styles =
    [
        (CircleStyle.Ring, "Still ring"),
        (CircleStyle.Pulse, "Pulse"),
        (CircleStyle.Dashes, "Spinning dashes"),
        (CircleStyle.Ripple, "Ripple"),
        (CircleStyle.Comet, "Comet"),
        (CircleStyle.Orbit, "Orbiting dots"),
        (CircleStyle.TwinArcs, "Twin arcs"),
        (CircleStyle.Prism, "Prism"),
    ];

    private static readonly (RotationFilter Value, string Name)[] RotationFilters =
    [
        (RotationFilter.Either, "Show either way"),
        (RotationFilter.NotWhileRotating, "Hide while turning the camera"),
        (RotationFilter.OnlyWhileRotating, "Show only while turning the camera"),
    ];

    private static readonly (ShakeEffectType Value, string Name)[] ShakeEffects =
    [
        (ShakeEffectType.Dim, "Dim the screen"),
        (ShakeEffectType.ShrinkingCircle, "Shrinking circle"),
        (ShakeEffectType.Teraflare, "Teraflare"),
    ];

    private static readonly Vector4 DarkBackground = new(0.11f, 0.1f, 0.19f, 1f);
    private static readonly Vector4 LightBackground = new(0.86f, 0.91f, 0.96f, 1f);

    private readonly Plugin plugin;
    private readonly PluginConfiguration config;
    private bool unsaved;

    // Preview of the arrow, rebuilt when its settings change.
    private IDalamudTextureWrap? arrowTexture;
    private CursorImage? arrowImage;
    private (ArrowShape, float, float, Vector4, Vector4, bool)? arrowKey;

    public ConfigWindow(Plugin plugin) : base((Plugin.IsTestingBuild ? "Lightmouse (testing build)" : "Lightmouse") + "###LightmouseConfig")
    {
        this.plugin = plugin;
        config = plugin.Configuration;

        Size = new Vector2(540, 700);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(440, 400),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override void OnClose()
    {
        plugin.Visibility.IgnoreRules = false;
        SaveIfNeeded(force: true);
    }

    public void Dispose()
    {
        arrowTexture?.Dispose();
        arrowTexture = null;
    }

    public void SaveIfNeeded(bool force)
    {
        // Not on every frame of a slider drag: once the mouse lets go.
        if (unsaved && (force || !ImGui.IsAnyItemActive())) {
            config.Save();
            unsaved = false;
        }
    }

    public override void Draw()
    {
        var changed = false;
        using (var bar = ImRaii.TabBar("##tabs")) {
            if (bar) {
                using (var tab = ImRaii.TabItem("Cursor")) {
                    if (tab) {
                        changed |= DrawCursorTab();
                    }
                }

                using (var tab = ImRaii.TabItem("Camera dot")) {
                    if (tab) {
                        changed |= DrawDotTab();
                    }
                }

                using (var tab = ImRaii.TabItem("Circle")) {
                    if (tab) {
                        changed |= DrawCircleTab();
                    }
                }

                using (var tab = ImRaii.TabItem("Shake")) {
                    if (tab) {
                        changed |= DrawShakeTab();
                    }
                }
            }
        }

        if (changed) {
            config.Sanitize();
            unsaved = true;
        }

        SaveIfNeeded(force: false);
    }

    private bool DrawCursorTab()
    {
        var c = config.Cursor;
        var changed = ImGui.Checkbox("Recolour the mouse cursor", ref c.Enabled);
        DrawCursorStatus();

        using (ImRaii.Disabled(!c.Enabled)) {
            changed |= Widgets.EnumCombo("Shape", ref c.Shape, Shapes);

            changed |= ImGui.Checkbox("Same size as the game's arrow", ref c.MatchGameSize);
            var arrow = plugin.Cursor.GameArrowSize;
            Widgets.HelpMarker(arrow is { VisibleHeight: > 0 } a
                ? $"The game's arrow is {a.VisibleHeight} pixels tall (in a {a.Width}x{a.Height} image). Change its size in the game's System Configuration."
                : "Measured from the game's own arrow once Lightmouse has seen it.");
            using (ImRaii.Disabled(c.MatchGameSize)) {
                changed |= Widgets.Slider("Size", ref c.Size, CursorSettings.MinSize, CursorSettings.MaxSize, "%.0f px");
            }

            changed |= Widgets.Slider("Outline width", ref c.OutlineWidth, 0f, CursorSettings.MaxOutline);
            changed |= Widgets.Color("Fill colour", ref c.Fill);
            ImGui.SameLine();
            changed |= Widgets.Color("Outline colour", ref c.Outline);
            changed |= ImGui.Checkbox("Shadow", ref c.Shadow);
        }

        Widgets.SectionHeader("Preview");
        DrawArrowPreview();
        ImGui.TextWrapped("Only the game's normal arrow changes. The other cursors (attack, talk, hand and so on) stay the game's own. " +
                          "Over plugin windows Windows' own cursor shows.");
        return changed;
    }

    private void DrawCursorStatus()
    {
        var cursor = plugin.Cursor;
        var (color, text) = cursor.Status switch
        {
            CursorStatus.Active => (ImGuiColors.HealerGreen, "Active: the game's arrow is replaced."),
            CursorStatus.Off => (ImGuiColors.DalamudGrey, "Off: the game's own cursor shows."),
            CursorStatus.HookFailed => (ImGuiColors.DalamudRed, $"Could not watch the game's cursor ({cursor.HookError}); see /xllog."),
            CursorStatus.BuildFailed => (ImGuiColors.DalamudRed, "Windows refused to create the cursor; see /xllog."),
            CursorStatus.Error => (ImGuiColors.DalamudRed, $"Error ({cursor.LastError}); see /xllog."),
            _ => (ImGuiColors.DalamudGrey, "Ready. Move the mouse over the game: the arrow changes once the game shows it."),
        };

        using (ImRaii.PushColor(ImGuiCol.Text, color)) {
            ImGui.TextWrapped(text);
        }

        if (plugin.Reader.Current.UseSoftwareCursor) {
            using var warning = ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudYellow);
            ImGui.TextWrapped("The game seems to be using its software cursor. Lightmouse can only recolour a hardware cursor " +
                              "(System Configuration: Hardware Cursor).");
        }
    }

    private void DrawArrowPreview()
    {
        EnsureArrowTexture();
        var scale = ImGui.GetIO().FontGlobalScale;
        var box = new Vector2(MathF.Max(110f * scale, arrowImage!.Width + 40f), MathF.Max(90f * scale, arrowImage.Height + 30f));
        foreach (var (id, background) in new[] { ("##dark", DarkBackground), ("##light", LightBackground) }) {
            var (min, max) = Widgets.PreviewBox(id, box, background);
            var topLeft = (min + max) / 2f - new Vector2(arrowImage.Width, arrowImage.Height) / 3f;
            ImGui.GetWindowDrawList().AddImage(arrowTexture!.Handle, topLeft, topLeft + new Vector2(arrowImage.Width, arrowImage.Height));
            ImGui.SameLine();
        }

        ImGui.NewLine();
    }

    /// <summary>The arrow as the cursor settings draw it, as a texture for the previews.</summary>
    private void EnsureArrowTexture()
    {
        var c = config.Cursor;
        var size = c.MatchGameSize && plugin.Cursor.GameArrowSize is { VisibleHeight: > 0 } arrow
            ? CursorReplacer.MatchedSize(arrow, c)
            : c.Size;
        var key = (c.Shape, size, c.OutlineWidth, c.Fill, c.Outline, c.Shadow);
        if (arrowKey != key || arrowTexture is null) {
            arrowImage = CursorRaster.Render(ArrowShapes.Get(c.Shape), size, c.OutlineWidth, c.Fill, c.Outline, c.Shadow);
            arrowTexture?.Dispose();
            arrowTexture = Service.TextureProvider.CreateFromRaw(RawImageSpecification.Bgra32(arrowImage.Width, arrowImage.Height),
                                                                 arrowImage.Bgra, "Lightmouse arrow preview");
            arrowKey = key;
        }
    }

    private bool DrawDotTab()
    {
        var d = config.Dot;
        var changed = ImGui.Checkbox("Show a dot while turning the camera", ref d.Enabled);
        Widgets.HelpMarker("While you hold the left or right button on the game world to turn the camera, the game hides the cursor. " +
                           "Lightmouse draws a dot where you pressed.");

        using (ImRaii.Disabled(!d.Enabled)) {
            changed |= Widgets.Slider("Size", ref d.Size, DotSettings.MinSize, DotSettings.MaxSize, "%.0f px");
            changed |= Widgets.Slider("Outline width", ref d.OutlineWidth, 0f, DotSettings.MaxOutline);
            changed |= Widgets.Color("Fill colour", ref d.Fill);
            ImGui.SameLine();
            changed |= Widgets.Color("Outline colour", ref d.Outline);
        }

        Widgets.SectionHeader("Preview");
        var scale = ImGui.GetIO().FontGlobalScale;
        var box = new Vector2(110f * scale, 80f * scale);
        foreach (var (id, background) in new[] { ("##dark", DarkBackground), ("##light", LightBackground) }) {
            var (min, max) = Widgets.PreviewBox(id, box, background);
            OverlayRenderer.DrawDot(ImGui.GetWindowDrawList(), (min + max) / 2f, d);
            ImGui.SameLine();
        }

        ImGui.NewLine();
        return changed;
    }

    private bool DrawCircleTab()
    {
        var s = config.Circle;
        var changed = ImGui.Checkbox("Draw an animated circle around the cursor", ref s.Enabled);

        using (ImRaii.Disabled(!s.Enabled)) {
            ImGui.SetNextItemWidth(Widgets.ItemWidth);
            using (var combo = ImRaii.Combo("Presets", "Load a preset...")) {
                if (combo) {
                    foreach (var preset in CirclePresets.All) {
                        if (ImGui.Selectable($"{preset.Name}: {preset.Note}", false)) {
                            preset.Apply(s);
                            changed = true;
                        }
                    }
                }
            }

            Widgets.HelpMarker("Sets the look below; the rules for when it shows stay as they are.");

            changed |= Widgets.EnumCombo("Style", ref s.Style, Styles);
            changed |= Widgets.Slider("Radius", ref s.Radius, CircleSettings.MinRadius, CircleSettings.MaxRadius, "%.0f px");
            changed |= Widgets.Slider("Thickness", ref s.Thickness, CircleSettings.MinThickness, CircleSettings.MaxThickness);
            changed |= Widgets.Slider("Speed", ref s.Speed, CircleSettings.MinSpeed, CircleSettings.MaxSpeed, "%.1fx");
            Widgets.HelpMarker("How fast it turns (or pulses, or ripples). 0 keeps it still.");
            if (CircleSettings.UsesCount(s.Style)) {
                var label = s.Style switch
                {
                    CircleStyle.Dashes => "Dashes",
                    CircleStyle.Orbit => "Dots",
                    _ => "Rings",
                };
                changed |= Widgets.SliderInt(label, ref s.Count, CircleSettings.MinCount, CircleSettings.MaxCount);
            }

            using (ImRaii.Disabled(s.Style == CircleStyle.Prism)) {
                changed |= Widgets.Color("Colour", ref s.Color);
                ImGui.SameLine();
                changed |= ImGui.Checkbox("Colour cycle", ref s.ColorCycle);
                Widgets.HelpMarker("Turns the colour through every hue over time, at its own speed.");
                if (s.ColorCycle) {
                    changed |= Widgets.Slider("Cycle speed", ref s.ColorCycleSpeed, CircleSettings.MinColorSpeed,
                                              CircleSettings.MaxColorSpeed, "%.1fx");
                    Widgets.HelpMarker("How fast the colour turns through the hues: at 1x, once every 6 seconds. Not tied to the speed above.");
                }
            }

            changed |= Widgets.Color("Outline colour", ref s.OutlineColor);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(Widgets.ItemWidth * 0.6f);
            changed |= ImGui.SliderFloat("Outline width", ref s.OutlineWidth, 0f, CircleSettings.MaxOutline, "%.1f px", ImGuiSliderFlags.AlwaysClamp);
            changed |= Widgets.Color("Fill inside", ref s.FillColor,
                                     "A see-through disc inside the ring. Raise its transparency slider (the bar on the right of the colour picker) to show it.");
            changed |= Widgets.Slider("Glow", ref s.Glow, 0f, CircleSettings.MaxGlow, "%.0f px");

            if (!Cursor.CursorComposer.Fits(s)) {
                ImGui.TextColored(ImGuiColors.DalamudYellow,
                                  $"Too big to be part of the mouse cursor ({Cursor.CursorComposer.MaxSize} px across): drawn over the game " +
                                  "instead, which trails a fast pointer a little. A smaller radius or glow fixes that.");
            }

            Widgets.SectionHeader("Preview");
            DrawCirclePreview(s);

            changed |= DrawRules(s.Rules);
        }

        return changed;
    }

    private void DrawCirclePreview(CircleSettings s)
    {
        var scale = ImGui.GetIO().FontGlobalScale;
        var side = Math.Clamp(s.Extent * 2f + 16f, 120f * scale, 320f);
        var width = MathF.Max(side, ImGui.GetContentRegionAvail().X);
        var (min, max) = Widgets.PreviewBox("##circle", new Vector2(width, side), DarkBackground);
        var drawList = ImGui.GetWindowDrawList();
        var center = (min + max) / 2f;
        drawList.PushClipRect(min, max, true);
        OverlayRenderer.DrawCircle(drawList, center, s, plugin.Clock.Elapsed.TotalSeconds, 1f);
        EnsureArrowTexture();
        if (arrowTexture is not null && arrowImage is not null) {
            var topLeft = center - new Vector2(arrowImage.HotspotX, arrowImage.HotspotY);
            drawList.AddImage(arrowTexture.Handle, topLeft, topLeft + new Vector2(arrowImage.Width, arrowImage.Height));
        }

        drawList.PopClipRect();
    }

    private bool DrawShakeTab()
    {
        var s = config.Shake;
        var changed = ImGui.Checkbox("Shake the mouse to find it", ref s.Enabled);
        Widgets.HelpMarker("Move the mouse quickly back and forth: an effect over the whole screen shows where the pointer is. " +
                           "Clicks go through it.");

        using (ImRaii.Disabled(!s.Enabled)) {
            changed |= Widgets.EnumCombo("Effect", ref s.Effect, ShakeEffects);
            Widgets.HelpMarker(s.Effect switch
            {
                ShakeEffectType.Dim => "The screen dims, except a spotlight that closes in on the pointer.",
                ShakeEffectType.ShrinkingCircle => "A ring starts outside the screen and shrinks onto the pointer.",
                _ => "Rays arc in from the edges of the screen and break into sparks around the pointer.",
            });

            Widgets.SectionHeader("Trigger");
            changed |= Widgets.SliderInt("Back-and-forths", ref s.BackAndForths, ShakeSettings.MinBackAndForths,
                                         ShakeSettings.MaxBackAndForths);
            Widgets.HelpMarker("How many times the mouse has to change direction, going back and forth. A click starts the count again.");
            changed |= Widgets.Slider("Within", ref s.Within, ShakeSettings.MinWithin, ShakeSettings.MaxWithin, "%.2f s");
            Widgets.HelpMarker("All the back-and-forths within this time.");
            var swing = s.SwingSize * 100f;
            if (Widgets.Slider("Swing size", ref swing, ShakeSettings.MinSwingSize * 100f, ShakeSettings.MaxSwingSize * 100f, "%.0f%%")) {
                s.SwingSize = swing / 100f;
                changed = true;
            }

            Widgets.HelpMarker("How far the swings have to go, on average, before they turn back: higher needs a wider shake. " +
                               "One long swing can't make up for short ones.");
            changed |= Widgets.Slider("Cooldown", ref s.Cooldown, ShakeSettings.MinCooldown, ShakeSettings.MaxCooldown, "%.1f s");
            Widgets.HelpMarker("The shortest time from one effect to the next.");

            if (s.Effect == ShakeEffectType.Dim) {
                Widgets.SectionHeader("Dim the screen");
                changed |= Widgets.Slider("Closing time", ref s.DimCloseTime, ShakeSettings.MinDimCloseTime, ShakeSettings.MaxDimCloseTime,
                                          "%.2f s");
                Widgets.HelpMarker("How long the dim takes to close in from the edges of the screen to the circle around the pointer.");
                var size = s.DimCircleSize * 100f;
                if (Widgets.Slider("Circle size", ref size, ShakeSettings.MinDimCircleSize * 100f, ShakeSettings.MaxDimCircleSize * 100f,
                                   "%.0f%%")) {
                    s.DimCircleSize = size / 100f;
                    changed = true;
                }

                Widgets.HelpMarker("How wide the clear circle around the pointer is, across.");
                var strength = s.DimStrength * 100f;
                if (Widgets.Slider("Dim", ref strength, ShakeSettings.MinDimStrength * 100f, ShakeSettings.MaxDimStrength * 100f, "%.0f%%")) {
                    s.DimStrength = strength / 100f;
                    changed = true;
                }

                Widgets.HelpMarker("How dark the rest of the screen gets: higher is darker.");
            }

            if (s.Effect == ShakeEffectType.Teraflare) {
                Widgets.SectionHeader("Teraflare");
                changed |= Widgets.SliderInt("Rays", ref s.Rays, ShakeSettings.MinRays, ShakeSettings.MaxRays);
                changed |= Widgets.Slider("Flight time", ref s.FlightTime, ShakeSettings.MinFlightTime, ShakeSettings.MaxFlightTime,
                                          "%.2f s");
                Widgets.HelpMarker("How long a ray takes from the edge of the screen to the pointer.");
                changed |= Widgets.Slider("Spread of arrivals", ref s.Spread, 0f, ShakeSettings.MaxSpread, "%.2f s");
                Widgets.HelpMarker("Time from the first ray's arrival to the last's.");
            }
        }

        ImGui.Spacing();
        if (ImGui.Button("Play it now")) {
            plugin.Shake.PlayNow();
        }

        ImGui.SameLine();
        ImGui.TextDisabled("Plays the effect around the pointer.");
        ImGui.TextDisabled("Dalamud hides it in cutscenes, in GPose and while the game's UI is hidden.");
        return changed;
    }

    private bool DrawRules(VisibilityRules rules)
    {
        Widgets.SectionHeader("When the circle shows");
        var changed = false;

        if (ImGui.RadioButton("Always", !rules.OnlyInSituations)) {
            rules.OnlyInSituations = false;
            changed = true;
        }

        ImGui.SameLine();
        if (ImGui.RadioButton("Only in these situations", rules.OnlyInSituations)) {
            rules.OnlyInSituations = true;
            changed = true;
        }

        if (rules.OnlyInSituations) {
            using var indent = ImRaii.PushIndent();
            ImGui.TextDisabled("Shows when any ticked one applies.");
            changed |= ImGui.Checkbox("In combat", ref rules.InCombat);
            ImGui.SameLine();
            changed |= ImGui.Checkbox("Out of combat", ref rules.OutOfCombat);
            changed |= ImGui.Checkbox("In a duty", ref rules.InDuty);
            ImGui.SameLine();
            changed |= ImGui.Checkbox("In PvP", ref rules.InPvP);
            ImGui.SameLine();
            changed |= ImGui.Checkbox("Weapon drawn", ref rules.WeaponDrawn);
            if (!rules.AnySituationTicked) {
                ImGui.TextColored(ImGuiColors.DalamudYellow, "Tick at least one, or the circle never shows.");
            }
        }

        changed |= Widgets.EnumCombo("Turning the camera", ref rules.Rotation, RotationFilters);

        changed |= ImGui.Checkbox("Only after the mouse moves, for", ref rules.OnlyAfterMoving);
        ImGui.SameLine();
        using (ImRaii.Disabled(!rules.OnlyAfterMoving)) {
            ImGui.SetNextItemWidth(Widgets.ItemWidth * 0.6f);
            changed |= ImGui.SliderFloat("##seconds", ref rules.SecondsAfterMoving, VisibilityRules.MinSecondsAfterMoving,
                                         VisibilityRules.MaxSecondsAfterMoving, "%.1f s", ImGuiSliderFlags.AlwaysClamp);
        }

        Widgets.HelpMarker("Helps find the cursor: the circle shows when the mouse moves and fades out once it stops. " +
                           "Turning the camera counts as moving.");

        var ignore = plugin.Visibility.IgnoreRules;
        if (ImGui.Checkbox("Show it now, ignoring these rules, while this window is open", ref ignore)) {
            plugin.Visibility.IgnoreRules = ignore;
        }

        ImGui.TextDisabled("Dalamud hides it in cutscenes, in GPose and while the game's UI is hidden.");
        return changed;
    }
}
