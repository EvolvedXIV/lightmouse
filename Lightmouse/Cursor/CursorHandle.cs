namespace Lightmouse.Cursor;

/// <summary>Cursor handles compared the way Windows means them. BCL only, tested.</summary>
public static class CursorHandle
{
    /// <summary>
    /// A cursor handle as its low 32 bits, the only ones Windows uses (64-bit Windows keeps USER handles 32-bit). The
    /// same handle comes back sign-extended from some calls and zero-extended from others: seen in game (1.0.1.1),
    /// GetCursor gave 0xFFFFFFFFD3220198 for the cursor CreateIconIndirect had made as 0xD3220198. Compared as they
    /// came, Lightmouse didn't know its own cursor whenever bit 31 was set, and drew the circle a second time.
    /// </summary>
    public static nint Of(nint handle) => (nint)unchecked((uint)handle);
}
