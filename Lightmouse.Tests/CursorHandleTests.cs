using Lightmouse.Cursor;
using Xunit;

namespace Lightmouse.Tests;

public class CursorHandleTests
{
    [Fact]
    public void SignExtendedAndZeroExtendedAreTheSameCursor()
    {
        // As seen in game: CreateIconIndirect gave 0xD3220198, GetCursor the same cursor as 0xFFFFFFFFD3220198.
        var made = unchecked((nint)0xD3220198L);
        var shown = unchecked((nint)0xFFFFFFFFD3220198UL);
        Assert.NotEqual(made, shown);
        Assert.Equal(CursorHandle.Of(made), CursorHandle.Of(shown));
        Assert.Equal(made, CursorHandle.Of(shown));
    }

    [Fact]
    public void HandlesBelowBit31AreUnchanged()
    {
        Assert.Equal((nint)0x1005E, CursorHandle.Of(0x1005E));
        Assert.Equal((nint)0x53DE018C, CursorHandle.Of(0x53DE018C));
        Assert.Equal(0, CursorHandle.Of(0));
    }
}
