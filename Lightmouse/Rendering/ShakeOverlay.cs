using System;
using Dalamud.Bindings.ImGui;
using Lightmouse.Cursor;
using Lightmouse.Input;
using Lightmouse.Shake;

namespace Lightmouse.Rendering;

/// <summary>
/// Watches for a shake of the mouse each frame and plays the chosen effect over the game, on ImGui's foreground draw
/// list: above the game and every plugin window, and clicks go through it. Only while the game window is in front, the
/// pointer is over it and the camera isn't turning. A mouse button held (a click) starts the count of swings again: a
/// click is never part of a shake. Dalamud doesn't call this in cutscenes, in GPose or while the game's UI is hidden.
/// </summary>
internal sealed class ShakeOverlay
{
    private readonly Plugin plugin;
    private readonly ShakeDetector detector = new();
    private readonly Random rand = new();
    private readonly ShakeRenderer renderer = new();
    private double lastFrame = -1;
    private bool playNow;
    private bool loggedError;

    public ShakeOverlay(Plugin plugin) => this.plugin = plugin;

    /// <summary>The effect playing now, if any.</summary>
    public ShakeEffect? Playing { get; private set; }

    /// <summary>Swings back and forth in the current run.</summary>
    public int Swings => detector.Swings;

    /// <summary>Effects played since the plugin started.</summary>
    public int Played { get; private set; }

    /// <summary>Plays the effect around the pointer on the next frame, shaken or not (the settings window's button).</summary>
    public void PlayNow() => playNow = true;

    public void Draw()
    {
        try {
            DrawInner();
        }
        catch (Exception e) {
            Playing = null;
            if (!loggedError) {
                Service.Log.Error(e, "The shake effect failed");
                loggedError = true;
            }
        }
    }

    private void DrawInner()
    {
        var now = plugin.Clock.Elapsed.TotalSeconds;
        var dt = lastFrame < 0 ? 1 / 60.0 : now - lastFrame;
        lastFrame = now;
        if (dt > 0.5) {
            // Nothing was drawn for a while (a cutscene, the UI hidden): don't carry on from before.
            Playing = null;
            detector.Reset();
        }

        var settings = plugin.Configuration.Shake;
        var snapshot = plugin.Reader.Current;
        var viewport = ImGui.GetMainViewport();
        var screen = viewport.Size;
        var pointer = GameReader.ClientCursorPosition() ?? snapshot.Position;
        var over = pointer.X >= 0f && pointer.Y >= 0f && pointer.X < screen.X && pointer.Y < screen.Y;
        var inFront = NativeMethods.GetForegroundWindow() == Service.PluginInterface.UiBuilder.WindowHandlePtr;
        var shaken = false;
        if (settings.Enabled && Playing is null && snapshot.Valid && inFront && over && !snapshot.Rotating && snapshot.ButtonsHeld == 0) {
            shaken = detector.Update(pointer, now, screen.Y, settings);
        }
        else {
            detector.Reset(); // a click is never part of a shake, and shaking while an effect plays doesn't count towards the next
        }

        if ((shaken || playNow) && Playing is null && screen.X > 0f && screen.Y > 0f) {
            Playing = ShakeEffect.Create(settings, screen, pointer, rand);
            Played++;
        }

        playNow = false;
        if (Playing is not { } effect) {
            return;
        }

        effect.Update(dt, pointer);
        if (effect.Finished) {
            Playing = null;
            return;
        }

        renderer.Draw(ImGui.GetForegroundDrawList(), effect, viewport.Pos);
    }
}
