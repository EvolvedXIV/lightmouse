using System;
using System.Collections.Generic;
using System.Numerics;
using Lightmouse.Configuration;

namespace Lightmouse.Cursor;

/// <summary>Arrow outlines, tip at (0, 0), pointing up-left, scaled to a height of 1. BCL only, tested.</summary>
public static class ArrowShapes
{
    // Drawn on a grid where the arrow is about 19 units tall, then normalised.
    private static readonly Vector2[] Classic =
    [
        new(0f, 0f), new(0f, 16.5f), new(3.9f, 12.9f), new(6.6f, 19f), new(9f, 18f), new(6.4f, 11.9f), new(11.6f, 11.9f),
    ];

    private static readonly Vector2[] Slim =
    [
        new(0f, 0f), new(0f, 17.5f), new(3.4f, 14.2f), new(5.7f, 19.5f), new(7.6f, 18.7f), new(5.4f, 13.4f), new(10f, 13.4f),
    ];

    private static readonly Vector2[] Dart =
    [
        new(0f, 0f), new(0f, 17f), new(4.6f, 12.6f), new(11.8f, 12.2f),
    ];

    private static readonly Dictionary<ArrowShape, Vector2[]> Normalised = new()
    {
        [ArrowShape.Classic] = Normalise(Classic),
        [ArrowShape.Slim] = Normalise(Slim),
        [ArrowShape.Dart] = Normalise(Dart),
    };

    public static IReadOnlyList<Vector2> Get(ArrowShape shape) =>
        Normalised.TryGetValue(shape, out var points) ? points : Normalised[ArrowShape.Classic];

    private static Vector2[] Normalise(Vector2[] points)
    {
        var height = 0f;
        foreach (var p in points) {
            height = MathF.Max(height, p.Y);
        }

        var result = new Vector2[points.Length];
        for (var i = 0; i < points.Length; i++) {
            result[i] = points[i] / height;
        }

        return result;
    }
}
