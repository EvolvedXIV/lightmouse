using System;
using System.Diagnostics;
using Dalamud.Bindings.ImGui;
using Lightmouse.Configuration;
using Lightmouse.Input;

namespace Lightmouse.Rendering;

/// <summary>
/// Draws the circle around the cursor and the rotation dot on ImGui's foreground draw list, above the game and every
/// plugin window. Dalamud doesn't call it in cutscenes, in GPose or while the game's UI is hidden.
/// </summary>
internal sealed class Overlay
{
    private const float FadeSeconds = 0.2f;

    private readonly PluginConfiguration config;
    private readonly GameReader reader;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private float circleAlpha;
    private bool loggedError;

    public Overlay(PluginConfiguration config, GameReader reader)
    {
        this.config = config;
        this.reader = reader;
    }

    /// <summary>Set by the settings window: show the circle whatever its rules say.</summary>
    public bool IgnoreRules { get; set; }

    /// <summary>Seconds since the plugin started, shared by the previews so they move in step.</summary>
    public double Seconds => clock.Elapsed.TotalSeconds;

    public void Draw()
    {
        try {
            DrawInner();
        }
        catch (Exception e) {
            if (!loggedError) {
                Service.Log.Error(e, "Overlay drawing failed");
                loggedError = true;
            }
        }
    }

    private void DrawInner()
    {
        var snapshot = reader.Current;
        if (!snapshot.Valid) {
            circleAlpha = 0f;
            return;
        }

        var viewport = ImGui.GetMainViewport();
        var drawList = ImGui.GetForegroundDrawList();

        // Read the mouse again right before drawing: closer to where the hardware cursor is than the framework's read.
        var position = GameReader.ClientCursorPosition() ?? snapshot.Position;
        var inside = position.X >= 0f && position.Y >= 0f && position.X < viewport.Size.X && position.Y < viewport.Size.Y;
        var rotating = snapshot.Rotating;
        var center = viewport.Pos + (rotating ? snapshot.Anchor : position);

        var circle = config.Circle;
        var wanted = circle.Enabled && (inside || rotating) && (IgnoreRules || circle.Rules.Allows(snapshot.Situation));
        var step = ImGui.GetIO().DeltaTime / FadeSeconds;
        circleAlpha = Math.Clamp(circleAlpha + (wanted ? step : -step), 0f, 1f);
        OverlayRenderer.DrawCircle(drawList, center, circle, Seconds, circleAlpha);

        if (config.Dot.Enabled && rotating) {
            OverlayRenderer.DrawDot(drawList, viewport.Pos + snapshot.Anchor, config.Dot);
        }
    }
}
