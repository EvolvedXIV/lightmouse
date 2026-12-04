using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Lightmouse.Configuration;
using Lightmouse.Cursor;
using Lightmouse.Input;

namespace Lightmouse.Rendering;

/// <summary>
/// Draws the camera dot, and the circle whenever it isn't part of the hardware cursor (while the camera turns and the
/// game hides its cursor, over plugin windows, when it is too big for a cursor, or if the game's cursor can't be
/// changed), on ImGui's foreground draw list above the game and every plugin window; never around a hidden cursor.
/// The circle is the cursor's kept frames (<see cref="CursorReplacer.Sprite"/>) as textures, so it looks the same and
/// costs one image a frame; until a frame is kept (and for a circle too big for a cursor) ImGui draws its shapes
/// instead. Drawn like this the circle trails a fast-moving pointer by a frame or more. Dalamud doesn't call it in
/// cutscenes, in GPose or while the game's UI is hidden.
/// </summary>
internal sealed class Overlay : IDisposable
{
    private readonly Plugin plugin;
    private bool loggedError;

    // Textures of the kept frames for one look: one per frame, or two with colour cycling (see RecolorableFrame.Layers).
    private CircleSprite? texturesFor;
    private readonly Dictionary<int, IDalamudTextureWrap> textures = [];
    private readonly Dictionary<int, (IDalamudTextureWrap Others, IDalamudTextureWrap Main)> layers = [];

    public Overlay(Plugin plugin) => this.plugin = plugin;

    /// <summary>Game frames in which this drew the circle from a kept frame, for the debug window.</summary>
    public long KeptDraws { get; private set; }

    /// <summary>Game frames in which ImGui drew the circle's shapes (no kept frame yet, or too big), for the debug window.</summary>
    public long ShapeDraws { get; private set; }

    /// <summary>Textures made from kept frames so far.</summary>
    public long TexturesMade { get; private set; }

    public void Draw()
    {
        drewCircle = "no";
        try {
            DrawInner();
        }
        catch (Exception e) {
            if (!loggedError) {
                Service.Log.Error(e, "Overlay drawing failed");
                loggedError = true;
            }
        }

        TraceFrame();
    }

    // Testing builds: the frame's line in the debug window's trace, with the cursor showing as the overlay drew.
    private string drewCircle = "no";

    [Conditional("TESTING")]
    private void TraceFrame()
    {
        var cursor = plugin.Cursor;
        var (shown, showing) = CursorReplacer.WindowsCursor();
        var own = cursor.Label(NativeMethods.GetCursor());
        cursor.Trace.EndFrame($"game window's {own}, Windows {cursor.Label(shown)}{(showing ? string.Empty : " hidden")}, " +
                              $"overlay circle {drewCircle}");
    }

    public void Dispose() => ForgetTextures();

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

        // While the camera turns, where the turn began. Otherwise around the pointer when a cursor shows without the
        // circle (plugin windows, too big): not when the circle is in the cursor already (drawn twice, the overlay's copy
        // trails the pointer), and not while the cursor is hidden.
        var alpha = plugin.Visibility.Alpha;
        if (alpha > 0f && (rotating || plugin.Cursor.CircleNeedsOverlay())) {
            // Read the mouse again right before drawing: closer to where the pointer is than the framework's read.
            var position = GameReader.ClientCursorPosition() ?? snapshot.Position;
            var inside = position.X >= 0f && position.Y >= 0f && position.X < viewport.Size.X && position.Y < viewport.Size.Y;
            if (inside || rotating) {
                drewCircle = rotating ? "where the turn began" : "around the pointer";
                var center = viewport.Pos + (rotating ? snapshot.Anchor : position);
                var seconds = plugin.Clock.Elapsed.TotalSeconds;
                if (DrawKept(drawList, center, config.Circle, seconds, alpha)) {
                    KeptDraws++;
                }
                else {
                    OverlayRenderer.DrawCircle(drawList, center, config.Circle, seconds, alpha);
                    ShapeDraws++;
                }
            }
        }
        else if (alpha <= 0f && texturesFor is not null && plugin.Cursor.Sprite != texturesFor) {
            ForgetTextures(); // the look changed while hidden
        }

        if (config.Dot.Enabled && rotating) {
            OverlayRenderer.DrawDot(drawList, viewport.Pos + snapshot.Anchor, config.Dot);
        }
    }

    // The kept frame for this moment as a texture, placed like the cursor (its centre pixel's corner on the pointer).
    // False if there is none yet: the worker is asked for it, and ImGui draws the shapes meanwhile.
    private bool DrawKept(ImDrawListPtr drawList, Vector2 center, CircleSettings circle, double seconds, float alpha)
    {
        if (!CursorComposer.Fits(circle)) {
            return false;
        }

        var sprite = plugin.Cursor.Sprite;
        if (sprite is null || sprite.Look != circle.Look) {
            plugin.Cursor.WantCircleAt(circle, seconds);
            return false;
        }

        if (texturesFor != sprite) {
            ForgetTextures();
            texturesFor = sprite;
        }

        var index = sprite.IndexAt(seconds);
        var topLeft = new Vector2(MathF.Round(center.X) - sprite.Hot, MathF.Round(center.Y) - sprite.Hot);
        var bottomRight = topLeft + new Vector2(sprite.Size);
        if (!sprite.CyclesColor) {
            if (!textures.TryGetValue(index, out var texture)) {
                if (sprite.KeptImage(index) is not { } image) {
                    plugin.Cursor.WantCircleAt(circle, seconds);
                    return false;
                }

                texture = textures[index] = Upload(image);
            }

            drawList.AddImage(texture.Handle, topLeft, bottomRight, Vector2.Zero, Vector2.One,
                              ColorMath.Pack(new Vector4(1f, 1f, 1f, alpha)));
            return true;
        }

        if (!layers.TryGetValue(index, out var pair)) {
            if (sprite.KeptRecolorable(index) is not { } frame) {
                plugin.Cursor.WantCircleAt(circle, seconds);
                return false;
            }

            var (others, main) = frame.Layers();
            pair = layers[index] = (Upload(others), Upload(main));
        }

        // The other colours, then white where the main colour is, tinted with this moment's colour.
        var color = CircleGeometry.BaseColor(circle, seconds);
        drawList.AddImage(pair.Others.Handle, topLeft, bottomRight, Vector2.Zero, Vector2.One,
                          ColorMath.Pack(new Vector4(1f, 1f, 1f, alpha)));
        drawList.AddImage(pair.Main.Handle, topLeft, bottomRight, Vector2.Zero, Vector2.One,
                          ColorMath.Pack(new Vector4(color.X, color.Y, color.Z, alpha)));
        return true;
    }

    private IDalamudTextureWrap Upload(CursorImage image)
    {
        TexturesMade++;
        return Service.TextureProvider.CreateFromRaw(RawImageSpecification.Bgra32(image.Width, image.Height), image.Bgra,
                                                     "Lightmouse circle frame");
    }

    private void ForgetTextures()
    {
        foreach (var texture in textures.Values) {
            texture.Dispose();
        }

        foreach (var (others, main) in layers.Values) {
            others.Dispose();
            main.Dispose();
        }

        textures.Clear();
        layers.Clear();
        texturesFor = null;
    }
}
