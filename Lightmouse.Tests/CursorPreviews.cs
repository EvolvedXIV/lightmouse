using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using Lightmouse.Configuration;
using Lightmouse.Cursor;
using Xunit;

namespace Lightmouse.Tests;

/// <summary>
/// Writes the cursor images the plugin would create to PNG files, to look at them without the game:
/// <c>LIGHTMOUSE_PREVIEW_DIR=/some/dir dotnet test Lightmouse.Tests -c Release --filter CursorPreviews</c>.
/// Without the variable it only checks that the PNG encoder works.
/// </summary>
public class CursorPreviews
{
    [Fact]
    public void WritePreviews()
    {
        var dir = Environment.GetEnvironmentVariable("LIGHTMOUSE_PREVIEW_DIR");
        var defaults = new CursorSettings();
        var png = Png.Encode(CursorRaster.Render(ArrowShapes.Get(defaults.Shape), defaults.Size, defaults.OutlineWidth,
                                                 defaults.Fill, defaults.Outline, defaults.Shadow));
        Assert.Equal(0x89, png[0]);
        if (string.IsNullOrEmpty(dir)) {
            return;
        }

        Directory.CreateDirectory(dir);
        var looks = new (string Name, ArrowShape Shape, float Size, float Outline, Vector4 Fill, Vector4 OutlineColor, bool Shadow)[]
        {
            ("default", defaults.Shape, defaults.Size, defaults.OutlineWidth, defaults.Fill, defaults.Outline, defaults.Shadow),
            ("slim-yellow", ArrowShape.Slim, 28f, 2f, new(1f, 0.82f, 0.25f, 1f), new(0.08f, 0.08f, 0.1f, 1f), true),
            ("dart-cyan", ArrowShape.Dart, 32f, 2f, new(0.24f, 0.88f, 1f, 1f), new(1f, 1f, 1f, 1f), false),
            ("classic-large-magenta", ArrowShape.Classic, 48f, 3f, new(1f, 0.3f, 0.75f, 1f), new(0.1f, 0f, 0.1f, 1f), true),
        };
        foreach (var look in looks) {
            var image = CursorRaster.Render(ArrowShapes.Get(look.Shape), look.Size, look.Outline, look.Fill, look.OutlineColor, look.Shadow);
            File.WriteAllBytes(Path.Combine(dir, $"cursor-{look.Name}.png"), Png.Encode(image));
        }
    }
}

/// <summary>Minimal RGBA PNG encoder.</summary>
internal static class Png
{
    public static byte[] Encode(CursorImage image)
    {
        var raw = new byte[image.Height * (image.Width * 4 + 1)];
        for (var y = 0; y < image.Height; y++) {
            var row = y * (image.Width * 4 + 1);
            for (var x = 0; x < image.Width; x++) {
                var src = (y * image.Width + x) * 4;
                var dst = row + 1 + x * 4;
                raw[dst] = image.Bgra[src + 2];
                raw[dst + 1] = image.Bgra[src + 1];
                raw[dst + 2] = image.Bgra[src];
                raw[dst + 3] = image.Bgra[src + 3];
            }
        }

        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) {
            z.Write(raw);
        }

        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        WriteBigEndian(header, 0, (uint)image.Width);
        WriteBigEndian(header, 4, (uint)image.Height);
        header[8] = 8; // bit depth
        header[9] = 6; // RGBA
        Chunk(output, "IHDR", header);
        Chunk(output, "IDAT", compressed.ToArray());
        Chunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var length = new byte[4];
        WriteBigEndian(length, 0, (uint)data.Length);
        s.Write(length);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        var crc = new byte[4];
        WriteBigEndian(crc, 0, Crc(typeBytes, data));
        s.Write(crc);
    }

    private static uint Crc(byte[] type, byte[] data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in type) {
            c = Step(c, b);
        }

        foreach (var b in data) {
            c = Step(c, b);
        }

        return c ^ 0xFFFFFFFFu;

        static uint Step(uint c, byte b)
        {
            c ^= b;
            for (var k = 0; k < 8; k++) {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            return c;
        }
    }

    private static void WriteBigEndian(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }
}
