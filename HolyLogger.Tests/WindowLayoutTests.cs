using System.Windows;

namespace HolyLogger.Tests
{
    // VIEW > RESET WINDOW LAYOUT: Radio Control Panel, log, Cluster - one top line, small gaps, on the
    // bottom of the screen, not its full height. His own arrangement on a 1920 x 1080 screen is the model.
    public static class WindowLayoutTests
    {
        [Test] public static void His_screen_gets_his_layout()
        {
            // His second monitor: 1920 wide, starting at 1920, work area 1040 high (taskbar below).
            var p = MainWindow.PlanWindowLayout(new Rect(1920, 0, 1920, 1040), 248, 1031, 455, 391, 560);

            Check.Equal(1040 - 10 - 842.0, p.Top, "on the bottom, with a 10-pixel gap under it");
            Check.Equal(842.0, p.Height, "81% of the height, his 839 give or take");
            Check.Equal(455.0, p.ClusterWidth, "the cluster keeps its width");
            Check.Equal(p.PanelLeft + 248 + 3, p.MainLeft, "a 3-pixel gap after the panel");
            Check.Equal(p.MainLeft + 1031 + 3, p.ClusterLeft, "and after the log");
            Check.True(p.PanelLeft >= 1920 && p.ClusterLeft + 455 <= 3840, "all on that screen");
            Check.Equal(1920 + 90.0, p.PanelLeft, "centred: (1920 - 1740) / 2");
        }

        [Test] public static void A_narrow_screen_narrows_the_cluster_and_keeps_it_grabbable()
        {
            // 1600 x 900 at 125% is 1280 x 690 or so.
            var p = MainWindow.PlanWindowLayout(new Rect(0, 0, 1280, 690), 248, 800, 455, 391, 560);

            Check.Equal(391.0, p.ClusterWidth, "no narrower than its minimum");
            Check.Equal(0.0, p.PanelLeft, "from the left edge: no room to centre");
            Check.Equal(1280 - 391.0, p.ClusterLeft, "at the right edge, over the end of the log");
            Check.Equal(560.0, p.Height, "81% would be below the log's minimum height");
            Check.Equal(690 - 10 - 560.0, p.Top, "on the bottom, gap under it");
        }

        [Test] public static void The_panel_in_the_corner_of_a_small_screen_is_a_saved_place()
        {
            // A friend's notebook: 1366 x 728, the log at 718 high.
            var p = MainWindow.PlanWindowLayout(new Rect(0, 0, 1366, 728), 248, 1031, 391, 391, 560, 802.64);
            Check.Equal(0.0, p.PanelLeft, "the left edge");
            Check.Equal(0.0, p.Top, "the top edge");
            Check.False(RadioControlPanelWindow.NeverPlaced(p.PanelLeft, p.Top), "0,0 is a place: opened there again");
            Check.False(RadioControlPanelWindow.NeverPlaced(-1920, 0), "a screen to the left of the main one");
            Check.True(RadioControlPanelWindow.NeverPlaced(-1, -1), "the setting's default: never placed");
        }

        [Test] public static void The_rows_height_is_used_but_never_past_the_top_of_the_screen()
        {
            var p = MainWindow.PlanWindowLayout(new Rect(1920, 0, 1920, 1040), 248, 1031, 455, 391, 560, 700.4);
            Check.Equal(701.0, p.Height, "the height the rows need");
            Check.Equal(1040 - 10 - 701.0, p.Top, "on the bottom");

            p = MainWindow.PlanWindowLayout(new Rect(1920, 0, 1920, 1040), 248, 1031, 455, 391, 560, 5000);
            Check.Equal(1030.0, p.Height, "30 rows on a small screen: as tall as the screen, no taller");
            Check.Equal(0.0, p.Top, "its title bar still on the screen");

            p = MainWindow.PlanWindowLayout(new Rect(1920, 0, 1920, 1040), 248, 1031, 455, 391, 560, 300);
            Check.Equal(560.0, p.Height, "few rows: never below the log's minimum height");
        }

        [Test] public static void The_cw_decoder_sits_above_the_log()
        {
            // Log at 2010+251, top 330, 1031 wide.
            var r = MainWindow.PlanCwDecodeRect(new Rect(1920, 0, 1920, 1040), 2261, 330, 1031, 150);
            Check.Equal(2261.0, r.Left, "the log's left");
            Check.Equal(1031.0, r.Width, "the log's width");
            Check.Equal(10.0, r.Top, "10 below the top of the screen");
            Check.Equal(330 - 3.0, r.Bottom, "down to the log, less the gap");

            r = MainWindow.PlanCwDecodeRect(new Rect(0, 0, 1280, 690), 251, 120, 800, 150);
            Check.Equal(0.0, r.Top, "little room: up to the top of the screen");
            Check.Equal(150.0, r.Height, "and never shorter than its minimum");
        }

        [Test] public static void A_hand_edited_row_count_is_held_to_5_30()
        {
            Check.Equal(12, MainWindow.NormalizeLogTableRows(0), "unset: 12");
            Check.Equal(5, MainWindow.NormalizeLogTableRows(1), "at least 5");
            Check.Equal(30, MainWindow.NormalizeLogTableRows(500), "at most 30");
            Check.Equal(12, MainWindow.NormalizeLogTableRows(12), "his 12");
        }

        // EVERY WINDOW OPENS WHOLLY INSIDE THE SCREEN (WindowFit, 2026-12-14). 1366 x 728 is a small
        // notebook's screen less the taskbar.
        [Test] public static void A_window_that_fits_is_not_touched()
        {
            var screen = new Rect(0, 0, 1366, 728);
            var r = new Rect(100, 50, 800, 600);
            Check.Equal(r, WindowFit.PlaceInside(r, screen), "inside: as it is");
            r = new Rect(-7, 0, 800, 735);
            Check.Equal(r, WindowFit.PlaceInside(r, screen), "Windows' invisible edge may stand outside");
        }

        [Test] public static void A_window_too_big_is_cut_to_the_screen()
        {
            var screen = new Rect(0, 0, 1366, 728);
            Check.Equal(screen, WindowFit.PlaceInside(new Rect(-50, -117, 1466, 962), screen), "Statistics: the whole screen");
            Check.Equal(new Rect(300, 0, 600, 728), WindowFit.PlaceInside(new Rect(300, -20, 600, 900), screen), "too high only: its width and left stay");
        }

        [Test] public static void A_window_hanging_off_its_own_screen_comes_back_onto_that_screen()
        {
            var second = new Rect(1920, 0, 1920, 1040);
            Check.Equal(new Rect(3240, 440, 600, 600), WindowFit.PlaceInside(new Rect(3500, 700, 600, 600), second), "off the corner: size kept");
            Check.Equal(new Rect(1920, 0, 600, 600), WindowFit.PlaceInside(new Rect(1800, -30, 600, 600), second), "title bar above the top");
        }

        [Test] public static void Tab_scrolls_to_the_box_it_goes_to()
        {
            Check.Equal(0.0, WindowFitHost.Step(100, 130, 32, 500), "seen already");
            Check.Equal(100.0, WindowFitHost.Step(570, 600, 32, 500), "below: up to the bottom edge");
            Check.Equal(-42.0, WindowFitHost.Step(-10, 20, 32, 500), "above, under the title bar");
            Check.Equal(0.0, WindowFitHost.Step(-200, 900, 32, 500), "bigger than the view and showing: no jump");
        }
    }
}
