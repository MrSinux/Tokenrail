using Tokenrail.Core;

namespace Tokenrail.Tests;

/// <summary>Displays that wake one at a time leave the sidebar where it belongs.</summary>
public class DockingTests
{
    // A 2560x1440 main display, and an upright 1440x2560 one to its left.
    private static readonly DisplayArea Main = new(@"\\.\DISPLAY3", new(0, 0, 2560, 1440), new(0, 0, 2560, 1392), true);
    private static readonly DisplayArea Side = new(@"\\.\DISPLAY1", new(-1440, -1301, 0, 1259), new(-1440, -1301, 0, 1211), false);
    private static readonly DisplayArea SideAlone = new(@"\\.\DISPLAY1", new(0, 0, 1440, 2560), new(0, 0, 1440, 2512), true);

    // Two rings: a 196 DIP pill in a 402 by 640 window.
    private static (int Left, int Top) Spot(DisplayArea d, bool right = true, double offset = -1, double scale = 1) =>
        Docking.Spot(d.Work, right, offset, scale, (int)(402 * scale), 196, 320);

    [Fact]
    public void Sits_in_the_middle_of_the_right_edge()
    {
        Assert.Equal((2560 - 402, 1392 / 2 - 320), Spot(Main));
        Assert.Equal((0, 1392 / 2 - 320), Spot(Main, right: false));
        Assert.Equal((2560 - 603, 1392 / 2 - 480), Spot(Main, scale: 1.5));
    }

    [Fact]
    public void Saved_spot_runs_from_just_inside_the_top_to_just_inside_the_bottom()
    {
        Assert.Equal(0 + 98 + 8 - 320, Spot(Main, offset: 0).Top);
        Assert.Equal(1392 - 98 - 8 - 320, Spot(Main, offset: 1).Top);
    }

    [Fact]
    public void Picked_display_wins_and_the_main_one_stands_in_while_it_is_away()
    {
        Assert.Equal(Main, Docking.Pick([Side, Main], @"\\.\display3"));
        Assert.Equal(Side, Docking.Pick([Side, Main], @"\\.\DISPLAY1"));
        Assert.Equal(SideAlone, Docking.Pick([SideAlone], @"\\.\DISPLAY3"));
        Assert.Equal(Main, Docking.Pick([Side, Main], null));
        Assert.Null(Docking.Pick([], null));
    }

    [Fact]
    public void Upright_display_waking_first_does_not_keep_the_sidebar()
    {
        // The upright display is alone for a moment, so the sidebar docks to it.
        var stray = Spot(Docking.Pick([SideAlone], Main.Device)!.Value);
        Assert.Equal((1440 - 402, 1256 - 320), stray);

        // The main display is back: its area is different, so the sidebar moves over.
        var back = Docking.Pick([Side, Main], Main.Device)!.Value;
        Assert.True(Docking.NeedsPlacing(back.Work, SideAlone.Work, stray, stray, dragging: false));
        var home = Spot(back);

        // Windows moves it again on its own. The display hasn't changed: only the window tells.
        Assert.True(Docking.NeedsPlacing(back.Work, back.Work, stray, home, dragging: false));
        Assert.False(Docking.NeedsPlacing(back.Work, back.Work, home, home, dragging: false));
    }

    [Fact]
    public void A_drag_is_left_alone()
    {
        Assert.False(Docking.NeedsPlacing(Main.Work, Main.Work, (2158, 500), (2158, 376), dragging: true));
    }

    [Fact]
    public void Notices_that_the_mouse_is_no_longer_over_the_window()
    {
        var window = new ScreenRect(2158, 376, 2560, 1016);
        Assert.False(Docking.PointerSlippedAway(true, false, window, 2540, 700));
        Assert.True(Docking.PointerSlippedAway(true, false, window, 1400, 1256));
        Assert.True(Docking.PointerSlippedAway(true, false, window, 2560, 700));   // the next display starts here
        Assert.False(Docking.PointerSlippedAway(true, true, window, 1400, 1256));  // held: a drag past the edge
        Assert.False(Docking.PointerSlippedAway(false, false, window, 1400, 1256));
    }
}

/// <summary>Only the pin keeps a card open.</summary>
public class PinningTests
{
    [Fact]
    public void A_ring_click_never_pins()
    {
        Assert.Null(Pinning.AfterRingClick(null, "claude"));
        Assert.Equal("claude", Pinning.AfterRingClick("claude", "chatgpt"));
    }

    [Fact]
    public void Clicking_the_pinned_cards_ring_lets_it_go() => Assert.Null(Pinning.AfterRingClick("claude", "claude"));

    [Fact]
    public void The_pin_turns_on_moves_and_turns_off()
    {
        Assert.Equal("claude", Pinning.AfterPinClick(null, "claude"));
        Assert.Equal("chatgpt", Pinning.AfterPinClick("claude", "chatgpt"));
        Assert.Null(Pinning.AfterPinClick("chatgpt", "chatgpt"));
    }
}
