using Lightmouse.Cursor;
using Xunit;

namespace Lightmouse.Tests;

public class StandInsTests
{
    private const nint GameArrow = 0x1001;
    private const nint GameHand = 0x1002;

    [Fact]
    public void TheGameGetsItsOwnCursorBack()
    {
        var standIns = new StandIns();
        standIns.Set(0x5001, GameArrow, circle: true);
        standIns.Set(0x5002, GameHand, circle: true);

        Assert.Equal(GameArrow, standIns.GameCursor(0x5001));
        Assert.Equal(GameHand, standIns.GameCursor(0x5002));
        Assert.Equal(GameArrow, standIns.GameCursor(GameArrow)); // the game's own, as it is
        Assert.Equal(0x7777, standIns.GameCursor(0x7777));
        Assert.Equal(0, standIns.GameCursor(0));
        Assert.Equal(2, standIns.Count);
    }

    [Fact]
    public void OurArrowIsOursWithoutTheCircle()
    {
        var standIns = new StandIns();
        standIns.Set(0x5001, GameArrow, circle: false);

        Assert.True(standIns.IsOurs(0x5001));
        Assert.False(standIns.HasCircle(0x5001));
        Assert.False(standIns.IsOurs(GameArrow));
        Assert.False(standIns.IsOurs(0));

        // It stands in for whichever arrow it last replaced.
        standIns.Set(0x5001, GameHand, circle: false);
        Assert.Equal(GameHand, standIns.GameCursor(0x5001));
        Assert.Equal(1, standIns.Count);
    }

    [Fact]
    public void ADestroyedCursorIsStillRecognised()
    {
        // The game may hold a frame that was made while fading and destroyed since: handed back, it is the game's arrow.
        var standIns = new StandIns();
        standIns.Set(0x5001, GameArrow, circle: true);
        standIns.Destroyed(0x5001);

        Assert.Equal(0, standIns.Count);
        Assert.True(standIns.IsOurs(0x5001));
        Assert.True(standIns.HasCircle(0x5001));
        Assert.Equal(GameArrow, standIns.GameCursor(0x5001));

        // Destroying what isn't ours (or twice) changes nothing.
        standIns.Destroyed(GameArrow);
        standIns.Destroyed(0x5001);
        standIns.Destroyed(0);
        Assert.False(standIns.IsOurs(GameArrow));
        Assert.Equal(GameArrow, standIns.GameCursor(0x5001));
    }

    [Fact]
    public void OnlyRecentlyDestroyedCursorsAreRemembered()
    {
        var standIns = new StandIns();
        const int extra = 10;
        for (nint i = 1; i <= StandIns.Remembered + extra; i++) {
            standIns.Set(0x10000 + i, GameArrow, circle: true);
            standIns.Destroyed(0x10000 + i);
        }

        for (nint i = 1; i <= extra; i++) {
            Assert.False(standIns.IsOurs(0x10000 + i));
            Assert.Equal(0x10000 + i, standIns.GameCursor(0x10000 + i));
        }

        for (nint i = extra + 1; i <= StandIns.Remembered + extra; i++) {
            Assert.Equal(GameArrow, standIns.GameCursor(0x10000 + i));
        }
    }

    [Fact]
    public void AHandleWindowsReusesIsOursAgain()
    {
        var standIns = new StandIns();
        standIns.Set(0x5001, GameArrow, circle: true);
        standIns.Destroyed(0x5001);
        standIns.Set(0x5001, GameHand, circle: false);

        Assert.Equal(1, standIns.Count);
        Assert.Equal(GameHand, standIns.GameCursor(0x5001));
        Assert.False(standIns.HasCircle(0x5001));
    }

    [Fact]
    public void HidingAndPuttingBackGivesTheGameItsCursor()
    {
        // The pattern that showed the circle twice in 1.0.0.0: the game hides its cursor to turn the camera, keeps what
        // SetCursor returned, and sets it again afterwards. Returned through StandIns, what it keeps is its own arrow.
        var standIns = new StandIns();
        nint frame = 0x5001;
        standIns.Set(frame, GameArrow, circle: true);
        var kept = standIns.GameCursor(frame); // what SetCursor(null) returns to the game while our frame shows
        standIns.Destroyed(frame);             // the circle is hidden while the camera turns
        Assert.Equal(GameArrow, kept);

        // And a frame it got before (e.g. from GetCursor) still means the arrow.
        Assert.Equal(GameArrow, standIns.GameCursor(frame));
    }
}
