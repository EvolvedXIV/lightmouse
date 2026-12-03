using System;
using Dalamud.Bindings.ImGui;
using Lightmouse.Cursor;
using Lightmouse.Input;

namespace Lightmouse.Rendering;

/// <summary>
/// Draws the rotation dot, and the circle whenever it isn't part of the hardware cursor (turned off in the settings,
/// while the camera turns and the game hides its cursor, over plugin windows, or if the game's cursor can't be
/// changed), on ImGui's foreground draw list above the game and every plugin window. Drawn like this the circle
/// trails a fast-moving pointer by a frame or more. Dalamud doesn't call it in cutscenes, in GPose or while the game's
/// UI is hidden.
/// </summary>
internal sealed class Overlay
{
    private readonly Plugin plugin;
    private bool loggedError;

    public Overlay(Plugin plugin) => this.plugin = plugin;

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
        var snapshot = plugin.Reader.Current;
        if (!snapshot.Valid) {
            return;
        }

        var config = plugin.Configuration;
        var viewport = ImGui.GetMainViewport();
        var drawList = ImGui.GetForegroundDrawList();
        var rotating = snapshot.Rotating;

        var alpha = plugin.Visibility.Alpha;
        if (alpha > 0f && !plugin.Cursor.ShowsCircle(NativeMethods.GetCursor())) {
            // Read the mouse again right before drawing: closer to where the pointer is than the framework's read.
            var position = GameReader.ClientCursorPosition() ?? snapshot.Position;
            var inside = position.X >= 0f && position.Y >= 0f && position.X < viewport.Size.X && position.Y < viewport.Size.Y;
            if (inside || rotating) {
                var center = viewport.Pos + (rotating ? snapshot.Anchor : position);
                OverlayRenderer.DrawCircle(drawList, center, config.Circle, plugin.Clock.Elapsed.TotalSeconds, alpha);
            }
        }

        if (config.Dot.Enabled && rotating) {
            OverlayRenderer.DrawDot(drawList, viewport.Pos + snapshot.Anchor, config.Dot);
        }
    }
}
