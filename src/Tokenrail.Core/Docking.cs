namespace Tokenrail.Core;

/// <summary>A rectangle in screen pixels, as Windows reports it (right and bottom are just outside).</summary>
public readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
}

/// <summary>A display: its whole area, and the part the taskbar leaves free.</summary>
public readonly record struct DisplayArea(string Device, ScreenRect Bounds, ScreenRect Work, bool IsPrimary);

/// <summary>
/// Where the sidebar belongs, and how to tell that it isn't there. Displays wake one at a time, so
/// for a moment another one can be the main display; and when the rest come back Windows may move
/// windows on its own. Both mean the last place chosen can't be trusted: look at the window itself.
/// </summary>
public static class Docking
{
    /// <summary>The display picked in Settings while it is connected, else the main one.</summary>
    public static DisplayArea? Pick(IReadOnlyList<DisplayArea> displays, string? wanted)
    {
        DisplayArea? primary = null;
        foreach (var d in displays)
        {
            if (string.Equals(d.Device, wanted, StringComparison.OrdinalIgnoreCase)) return d;
            if (d.IsPrimary) primary = d;
        }
        return primary ?? (displays.Count > 0 ? displays[0] : null);
    }

    /// <summary>The window's top left corner: flush with the edge, the pill's middle at the saved spot.</summary>
    /// <param name="offset">How far down the edge, 0 to 1. Anything else means the middle.</param>
    /// <param name="scale">Pixels per DIP on that display.</param>
    /// <param name="widthPx">The window's width in pixels.</param>
    /// <param name="pillHeight">The pill's height in DIPs.</param>
    /// <param name="pillCenterY">The pill's middle inside the window, in DIPs.</param>
    public static (int Left, int Top) Spot(ScreenRect work, bool rightEdge, double offset, double scale, int widthPx,
        double pillHeight, double pillCenterY)
    {
        var half = pillHeight / 2 * scale;
        var min = work.Top + half + 8 * scale;
        var max = work.Bottom - half - 8 * scale;
        var along = offset is >= 0 and <= 1 ? offset : 0.5;
        var center = max > min ? min + along * (max - min) : (work.Top + work.Bottom) / 2.0;
        return (rightEdge ? work.Right - widthPx : work.Left, (int)Math.Round(center - pillCenterY * scale));
    }

    /// <summary>
    /// True when the sidebar has to be put back: its display changed since it was placed, or the
    /// window is no longer where it was put. Never in the middle of a drag, when it moves on purpose.
    /// </summary>
    public static bool NeedsPlacing(ScreenRect work, ScreenRect placedWork, (int Left, int Top) window,
        (int Left, int Top) placedAt, bool dragging) =>
        !dragging && (work != placedWork || window != placedAt);

    /// <summary>
    /// The mouse was over the sidebar and isn't any more, but no "mouse left" came: that happens
    /// when the window moves away from under it. A held button keeps the mouse, wherever it is.
    /// </summary>
    public static bool PointerSlippedAway(bool pointerInside, bool pressed, ScreenRect window, int x, int y) =>
        pointerInside && !pressed && !window.Contains(x, y);
}

/// <summary>
/// Which card stays open once the mouse has left. Only the pin on a card sets that. Clicking a ring
/// never pins; clicking the ring of the pinned card lets it go.
/// </summary>
public static class Pinning
{
    public static T? AfterRingClick<T>(T? pinned, T clicked) where T : class => pinned == clicked ? null : pinned;

    public static T? AfterPinClick<T>(T? pinned, T clicked) where T : class => pinned == clicked ? null : clicked;
}
