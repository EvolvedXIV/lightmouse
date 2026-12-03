using System;
using System.Numerics;
using Lightmouse.Cursor;

namespace Lightmouse.Rendering;

/// <summary>
/// The circle's pixels in a form that recolours exactly, premultiplied: <see cref="Main"/> is how much of the main colour
/// a pixel has (colour cycling turns its hue, which changes no alpha), <see cref="R"/>/<see cref="G"/>/<see cref="B"/>
/// every other colour (outline, fill, the prism's hues), <see cref="A"/> the alpha. A pixel is Main × main colour + RGB.
/// Square, the circle's centre in the middle of pixel <see cref="Hot"/>. BCL only, tested.
/// </summary>
public sealed class CirclePlanes
{
    public CirclePlanes(int size, int hot)
    {
        Size = size;
        Hot = hot;
        var n = size * size;
        Main = new float[n];
        R = new float[n];
        G = new float[n];
        B = new float[n];
        A = new float[n];
    }

    public int Size { get; }
    public int Hot { get; }

    /// <summary>The circle's centre, in pixel coordinates.</summary>
    public float Center => Hot + 0.5f;

    public float[] Main { get; }
    public float[] R { get; }
    public float[] G { get; }
    public float[] B { get; }
    public float[] A { get; }

    public void Clear()
    {
        Array.Clear(Main);
        Array.Clear(R);
        Array.Clear(G);
        Array.Clear(B);
        Array.Clear(A);
    }

    public void Set(int i, float main, Vector3 rgb, float alpha)
    {
        Main[i] = main;
        R[i] = rgb.X;
        G[i] = rgb.Y;
        B[i] = rgb.Z;
        A[i] = alpha;
    }

    /// <summary>The pixels as a cursor image (straight alpha BGRA, hotspot at the centre) with this main colour.</summary>
    public CursorImage ToImage(Vector4 mainColor)
    {
        var bgra = new byte[Size * Size * 4];
        for (var i = 0; i < A.Length; i++) {
            var a = MathF.Min(1f, A[i]);
            if (a <= 0f) {
                continue;
            }

            var m = Main[i];
            Pixels.Write(bgra, i, (m * mainColor.X + R[i]) / a, (m * mainColor.Y + G[i]) / a, (m * mainColor.Z + B[i]) / a, a);
        }

        return new CursorImage(Size, Size, bgra, Hot, Hot);
    }
}

/// <summary>
/// A kept circle frame that recolours cheaply (for colour cycling): <see cref="CirclePlanes"/> packed into five bytes a
/// pixel (main, red, green, blue, alpha, premultiplied). BCL only, tested.
/// </summary>
public sealed class RecolorableFrame
{
    private readonly byte[] packed;

    public RecolorableFrame(CirclePlanes planes)
    {
        Size = planes.Size;
        Hot = planes.Hot;
        packed = new byte[Size * Size * 5];
        for (var i = 0; i < planes.A.Length; i++) {
            packed[i * 5] = Pixels.ToByte(planes.Main[i]);
            packed[i * 5 + 1] = Pixels.ToByte(planes.R[i]);
            packed[i * 5 + 2] = Pixels.ToByte(planes.G[i]);
            packed[i * 5 + 3] = Pixels.ToByte(planes.B[i]);
            packed[i * 5 + 4] = Pixels.ToByte(planes.A[i]);
        }
    }

    public int Size { get; }
    public int Hot { get; }
    public long Bytes => packed.Length;

    /// <summary>The frame as a cursor image (straight alpha BGRA) with this main colour: a few operations a pixel.</summary>
    public CursorImage ToImage(Vector4 mainColor)
    {
        var bgra = new byte[Size * Size * 4];
        var (r, g, b) = (mainColor.X, mainColor.Y, mainColor.Z);
        for (int i = 0, p = 0; p < packed.Length; i++, p += 5) {
            var a = packed[p + 4];
            if (a == 0) {
                continue;
            }

            var m = packed[p];
            var inverse = 1f / a;
            bgra[i * 4] = Pixels.ToByte((m * b + packed[p + 3]) * inverse);
            bgra[i * 4 + 1] = Pixels.ToByte((m * g + packed[p + 2]) * inverse);
            bgra[i * 4 + 2] = Pixels.ToByte((m * r + packed[p + 1]) * inverse);
            bgra[i * 4 + 3] = a;
        }

        return new CursorImage(Size, Size, bgra, Hot, Hot);
    }

    /// <summary>
    /// The frame as two images to draw one over the other, so that a graphics card can recolour it by tinting:
    /// <c>Others</c> (outline, fill and the like) underneath, then <c>Main</c>, white wherever the main colour is, tinted
    /// with it. Together they are exactly <see cref="ToImage"/> with that colour: over Others, Main adds m × colour and
    /// covers what is under it by m, so Others holds the other colours divided by (1 - m).
    /// </summary>
    public (CursorImage Others, CursorImage Main) Layers()
    {
        var rest = new byte[Size * Size * 4];
        var main = new byte[Size * Size * 4];
        for (int i = 0, p = 0; p < packed.Length; i++, p += 5) {
            int m = packed[p];
            int a = packed[p + 4];
            if (m > 0) {
                main[i * 4] = 255;
                main[i * 4 + 1] = 255;
                main[i * 4 + 2] = 255;
                main[i * 4 + 3] = (byte)m;
            }

            var restAlpha = a - m; // over the main layer's 1 - m: (a - m) / (1 - m) of what is left
            if (restAlpha <= 0 || m >= 255) {
                continue;
            }

            var inverse = 1f / restAlpha;
            rest[i * 4] = Pixels.ToByte(packed[p + 3] * inverse);
            rest[i * 4 + 1] = Pixels.ToByte(packed[p + 2] * inverse);
            rest[i * 4 + 2] = Pixels.ToByte(packed[p + 1] * inverse);
            rest[i * 4 + 3] = Pixels.ToByte(restAlpha / (255f - m));
        }

        return (new CursorImage(Size, Size, rest, Hot, Hot), new CursorImage(Size, Size, main, Hot, Hot));
    }
}

/// <summary>Writing straight-alpha pixels into BGRA bytes.</summary>
public static class Pixels
{
    public static void Write(byte[] bgra, int i, float r, float g, float b, float a)
    {
        bgra[i * 4] = ToByte(b);
        bgra[i * 4 + 1] = ToByte(g);
        bgra[i * 4 + 2] = ToByte(r);
        bgra[i * 4 + 3] = ToByte(a);
    }

    public static byte ToByte(float v) => (byte)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);
}
