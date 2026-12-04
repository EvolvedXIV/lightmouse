using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace Lightmouse.Cursor;

/// <summary>
/// Testing builds: what happened to the cursor in each of the last frames (the game's SetCursor calls, Lightmouse's
/// own, and what showed when the overlay drew), for the debug window. A state that changes every frame can't be read
/// off a live line; this keeps the frames to read and copy. The calls compile away in releases.
/// </summary>
internal sealed class CursorTrace
{
    public const int Frames = 90;

    private readonly string?[] lines = new string?[Frames];
    private readonly StringBuilder frame = new();
    private int next;
    private long count;

    /// <summary>Keeps the frames recorded so far as they are (set in the debug window).</summary>
    public bool Frozen { get; set; }

    [Conditional("TESTING")]
    public void Add(string text)
    {
        if (frame.Length < 300) {
            frame.Append(text).Append(", ");
        }
    }

    /// <summary>Ends the frame with what showed when the overlay drew.</summary>
    [Conditional("TESTING")]
    public void EndFrame(string atDraw)
    {
        if (!Frozen) {
            lines[next] = $"{count % 1000,3}  {frame}draw: {atDraw}";
            next = (next + 1) % Frames;
            count++;
        }

        frame.Clear();
    }

    /// <summary>The frames recorded, oldest first.</summary>
    public List<string> Lines()
    {
        var result = new List<string>(Frames);
        for (var i = 0; i < Frames; i++) {
            if (lines[(next + i) % Frames] is { } line) {
                result.Add(line);
            }
        }

        return result;
    }
}
