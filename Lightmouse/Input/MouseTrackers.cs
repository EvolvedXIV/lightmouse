using System.Numerics;

namespace Lightmouse.Input;

/// <summary>
/// Recognises camera rotation: a mouse button held while the game hides its cursor. Pressing over a game window keeps
/// the cursor visible (dragging a window), so that is not rotation. The dot goes where the button went down.
/// BCL only, tested.
/// </summary>
public sealed class RotationTracker
{
    private bool wasHeld;
    private Vector2 pressPosition;

    public bool Rotating { get; private set; }

    /// <summary>Where the button went down; valid while <see cref="Rotating"/>.</summary>
    public Vector2 Anchor { get; private set; }

    /// <param name="buttonHeld">Left or right button held.</param>
    /// <param name="rotationSignal">The game shows it is turning the camera (e.g. it hid the cursor).</param>
    /// <param name="cursor">Cursor position in the game window.</param>
    public void Update(bool buttonHeld, bool rotationSignal, Vector2 cursor)
    {
        if (buttonHeld && !wasHeld) {
            pressPosition = cursor;
        }

        wasHeld = buttonHeld;
        Rotating = buttonHeld && rotationSignal;
        if (Rotating) {
            Anchor = pressPosition;
        }
    }
}

/// <summary>Time since the cursor last moved. BCL only, tested.</summary>
public sealed class MovementTracker
{
    /// <summary>Smaller moves (jitter, rounding) don't count.</summary>
    public const float Threshold = 1.5f;

    private Vector2 last;
    private double lastMoved = double.NegativeInfinity;
    private bool started;

    public void Update(Vector2 cursor, double now)
    {
        if (!started || Vector2.Distance(cursor, last) >= Threshold) {
            if (started) {
                lastMoved = now;
            }

            last = cursor;
            started = true;
        }
    }

    /// <summary>Counts as a move now, wherever the cursor is (e.g. while the camera turns).</summary>
    public void Touch(Vector2 cursor, double now)
    {
        last = cursor;
        lastMoved = now;
        started = true;
    }

    public double SecondsSinceMoved(double now) => now - lastMoved;
}
