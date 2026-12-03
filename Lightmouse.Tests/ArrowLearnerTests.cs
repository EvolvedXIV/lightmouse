using Lightmouse.Cursor;
using Xunit;

namespace Lightmouse.Tests;

public class ArrowLearnerTests
{
    private static void Feed(ArrowLearner learner, nint handle, bool arrow, int times)
    {
        for (var i = 0; i < times; i++) {
            learner.Observe(handle, arrow);
        }
    }

    [Fact]
    public void LearnsTheHandleUsedWithTheArrowType()
    {
        var l = new ArrowLearner();
        Feed(l, 0x100, true, ArrowLearner.MinCalls - 1);
        Assert.Equal(0, l.Arrow);
        l.Observe(0x100, true);
        Assert.Equal(0x100, l.Arrow);
    }

    [Fact]
    public void HandlesUsedWithOtherTypesAreNotTheArrow()
    {
        var l = new ArrowLearner();
        Feed(l, 0x200, false, 50);   // e.g. the text cursor over a chat box
        Feed(l, 0x300, true, 10);
        Feed(l, 0x300, false, 10);   // half the time: not the arrow
        Assert.Equal(0, l.Arrow);
    }

    [Fact]
    public void ABriefOtherHandleDoesNotTakeOver()
    {
        var l = new ArrowLearner();
        Feed(l, 0x100, true, 100);
        Feed(l, 0x500, true, 30);    // e.g. a sword cursor while the UI type still says Arrow
        Assert.Equal(0x100, l.Arrow);
        Feed(l, 0x500, true, 200);   // the game rebuilt its cursors: the new handle wins clearly
        Assert.Equal(0x500, l.Arrow);
    }

    [Fact]
    public void ArrowIsDroppedWhenItStopsQualifying()
    {
        var l = new ArrowLearner();
        Feed(l, 0x100, true, 10);
        Assert.Equal(0x100, l.Arrow);
        Feed(l, 0x100, false, 10);
        Assert.Equal(0, l.Arrow);
    }

    [Fact]
    public void NullIsIgnoredAndResetForgets()
    {
        var l = new ArrowLearner();
        Feed(l, 0, true, 50);
        Assert.Empty(l.Seen);
        Feed(l, 0x100, true, 10);
        l.Reset();
        Assert.Equal(0, l.Arrow);
        Assert.Empty(l.Seen);
    }

    [Fact]
    public void ANewArrowTakesOverAfterALongSession()
    {
        // e.g. switching the game from "OS Standard" to "FFXIV Custom" after hours of play.
        var l = new ArrowLearner();
        Feed(l, 0x100, true, 200_000);
        Assert.Equal(0x100, l.Arrow);
        Feed(l, 0x200, true, 5 * ArrowLearner.HalfLife);
        Assert.Equal(0x200, l.Arrow);
    }

    [Fact]
    public void EndlessNewHandlesDoNotGrowWithoutBound()
    {
        var l = new ArrowLearner();
        for (nint h = 1; h < 1000; h++) {
            l.Observe(h, true);
        }

        Assert.True(l.Seen.Count <= 64);
    }
}
