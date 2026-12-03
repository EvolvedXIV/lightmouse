using System.Linq;
using System.Numerics;
using Lightmouse.Configuration;
using Lightmouse.Cursor;
using Xunit;

namespace Lightmouse.Tests;

public class CursorRasterTests
{
    private static readonly Vector4 Red = new(1f, 0f, 0f, 1f);
    private static readonly Vector4 Blue = new(0f, 0f, 1f, 1f);

    [Theory]
    [InlineData(ArrowShape.Classic)]
    [InlineData(ArrowShape.Slim)]
    [InlineData(ArrowShape.Dart)]
    public void ShapesAreNormalisedWithTheTipAtTheOrigin(ArrowShape shape)
    {
        var points = ArrowShapes.Get(shape);
        Assert.Equal(Vector2.Zero, points[0]);
        Assert.Equal(1f, points.Max(p => p.Y), 4);
        Assert.All(points, p => Assert.True(p.X >= 0f && p.Y >= 0f));
    }

    [Fact]
    public void UnknownShapeFallsBackToClassic() =>
        Assert.Same(ArrowShapes.Get(ArrowShape.Classic), ArrowShapes.Get((ArrowShape)99));

    [Fact]
    public void SignedDistanceIsNegativeInsideAndPositiveOutside()
    {
        Vector2[] square = [new(0, 0), new(10, 0), new(10, 10), new(0, 10)];
        Assert.Equal(-5f, CursorRaster.SignedDistance(square, new Vector2(5, 5)), 4);
        Assert.Equal(3f, CursorRaster.SignedDistance(square, new Vector2(13, 5)), 4);
        Assert.Equal(-1f, CursorRaster.SignedDistance(square, new Vector2(1, 5)), 4);
    }

    [Theory]
    [InlineData(12f, 0f, false)]
    [InlineData(22f, 1.5f, true)]
    [InlineData(96f, 4f, true)]
    public void ImageIsSquareAndAMultipleOf16ThatHoldsTheArrow(float height, float outline, bool shadow)
    {
        var image = CursorRaster.Render(ArrowShapes.Get(ArrowShape.Classic), height, outline, Red, Blue, shadow);
        Assert.Equal(image.Width, image.Height);
        Assert.Equal(0, image.Width % CursorRaster.SizeStep);
        Assert.Equal(image.Width * image.Height * 4, image.Bgra.Length);

        // Nothing visible touches the right or bottom edge: the arrow and its shadow fit.
        for (var i = 0; i < image.Width; i++) {
            Assert.Equal(0f, image.PixelRgba(image.Width - 1, i).W);
            Assert.Equal(0f, image.PixelRgba(i, image.Height - 1).W);
        }
    }

    [Fact]
    public void FillInsideOutlineAroundTransparentFarAway()
    {
        var image = CursorRaster.Render(ArrowShapes.Get(ArrowShape.Classic), 40f, 2f, Red, Blue, shadow: false);
        var hx = image.HotspotX;
        var hy = image.HotspotY;

        // Well inside the arrow's body (left edge at x = 0, tip at the top).
        var inside = image.PixelRgba(hx + 4, hy + 20);
        Assert.Equal(1f, inside.W, 2);
        Assert.Equal(Red.X, inside.X, 2);
        Assert.Equal(0f, inside.Z, 2);

        // Just left of the left edge: the outline.
        var edge = image.PixelRgba(hx - 2, hy + 20);
        Assert.True(edge.W > 0.9f);
        Assert.Equal(1f, edge.Z, 2);
        Assert.Equal(0f, edge.X, 2);

        // Bottom-right corner, away from the arrow.
        Assert.Equal(0f, image.PixelRgba(image.Width - 2, image.Height - 2).W);
    }

    [Fact]
    public void TransparentFillShowsNoOutlineThroughIt()
    {
        var clear = Red with { W = 0f };
        var image = CursorRaster.Render(ArrowShapes.Get(ArrowShape.Classic), 40f, 2f, clear, Blue, shadow: false);
        Assert.Equal(0f, image.PixelRgba(image.HotspotX + 4, image.HotspotY + 20).W);
        Assert.True(image.PixelRgba(image.HotspotX - 2, image.HotspotY + 20).W > 0.9f);
    }

    [Fact]
    public void NoOutlineMeansFillUpToTheEdge()
    {
        var image = CursorRaster.Render(ArrowShapes.Get(ArrowShape.Classic), 40f, 0f, Red, Blue, shadow: false);
        Assert.Equal(0f, image.PixelRgba(image.HotspotX - 2, image.HotspotY + 20).W);
        Assert.Equal(1f, image.PixelRgba(image.HotspotX + 1, image.HotspotY + 20).W, 2);
    }

    [Fact]
    public void ShadowFallsBelowAndRightAndIsBlack()
    {
        var plain = CursorRaster.Render(ArrowShapes.Get(ArrowShape.Classic), 40f, 1f, Red, Blue, shadow: false);
        var shaded = CursorRaster.Render(ArrowShapes.Get(ArrowShape.Classic), 40f, 1f, Red, Blue, shadow: true);
        Assert.Equal(plain.HotspotX, shaded.HotspotX);

        // Pixels only the shadow covers: black, partly see-through, and on the whole below and right of the arrow.
        var found = 0;
        Vector2 arrowSum = default, shadowSum = default;
        float arrowWeight = 0f, shadowWeight = 0f;
        for (var y = 0; y < plain.Height; y++) {
            for (var x = 0; x < plain.Width; x++) {
                var own = plain.PixelRgba(x, y).W;
                arrowSum += new Vector2(x, y) * own;
                arrowWeight += own;
                if (own > 0f) {
                    continue;
                }

                var shadow = shaded.PixelRgba(x, y);
                if (shadow.W <= 0.02f) {
                    continue;
                }

                found++;
                shadowSum += new Vector2(x, y) * shadow.W;
                shadowWeight += shadow.W;
                Assert.InRange(shadow.W, 0.02f, 0.36f);
                Assert.Equal(0f, shadow.X + shadow.Y + shadow.Z, 2);
            }
        }

        Assert.True(found > 20);
        var arrowCentre = arrowSum / arrowWeight;
        var shadowCentre = shadowSum / shadowWeight;
        Assert.True(shadowCentre.X > arrowCentre.X && shadowCentre.Y > arrowCentre.Y);
    }

    [Fact]
    public void HotspotIsTheTip()
    {
        var image = CursorRaster.Render(ArrowShapes.Get(ArrowShape.Classic), 30f, 1.5f, Red, Blue, shadow: true);
        Assert.Equal(image.HotspotX, image.HotspotY);
        Assert.True(image.PixelRgba(image.HotspotX, image.HotspotY).W > 0.3f);
        Assert.Equal(0f, image.PixelRgba(0, image.HotspotY + 5).W);
    }

    [Fact]
    public void ColoursAreStraightAlpha()
    {
        // A half see-through fill keeps its full colour; only alpha drops.
        var image = CursorRaster.Render(ArrowShapes.Get(ArrowShape.Classic), 40f, 0f, Red with { W = 0.5f }, Blue, shadow: false);
        var p = image.PixelRgba(image.HotspotX + 4, image.HotspotY + 20);
        Assert.Equal(0.5f, p.W, 2);
        Assert.Equal(1f, p.X, 2);
    }
}
