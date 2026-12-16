using System.Collections.Generic;
using System.Numerics;
using Lightmouse.Configuration;

namespace Lightmouse.Shake;

/// <summary>
/// Recognises a shake of the mouse: sharp reversals of the pointer's direction (more than 120 degrees), each after a
/// swing at least <see cref="ShakeSettings.SwingSize"/> of the screen's height long, enough of them within
/// <see cref="ShakeSettings.Within"/>. Fed the pointer once a frame. BCL only, tested.
/// </summary>
public sealed class ShakeDetector
{
    private readonly Queue<double> reversals = new();
    private Vector2 last;
    private bool started;
    private Vector2 leg;
    private double lastShake = double.NegativeInfinity;

    /// <summary>Reversals counted within the window so far.</summary>
    public int Reversals => reversals.Count;

    /// <summary>Forgets the movement so far (the pointer left the game, or the camera turned), not the cooldown.</summary>
    public void Reset()
    {
        reversals.Clear();
        started = false;
        leg = Vector2.Zero;
    }

    /// <param name="position">The pointer, in pixels.</param>
    /// <param name="now">Seconds, on any steady clock.</param>
    /// <param name="height">The screen's height in pixels, which swings are measured against.</param>
    /// <param name="s">The trigger settings.</param>
    /// <returns>True on the frame a shake is recognised (not again until the cooldown has passed).</returns>
    public bool Update(Vector2 position, double now, float height, ShakeSettings s)
    {
        if (started) {
            var step = position - last;
            var length = step.Length();
            if (length >= 0.5f) {
                var legLength = leg.Length();
                if (legLength > 0f && Vector2.Dot(step, leg) / (length * legLength) < -0.5f) {
                    if (legLength >= s.SwingSize * height) {
                        reversals.Enqueue(now);
                    }

                    leg = step;
                }
                else {
                    leg += step;
                }
            }
        }

        last = position;
        started = true;
        while (reversals.Count > 0 && reversals.Peek() < now - s.Within) {
            reversals.Dequeue();
        }

        if (reversals.Count < s.BackAndForths || now - lastShake < s.Cooldown) {
            return false;
        }

        reversals.Clear();
        lastShake = now;
        return true;
    }
}
