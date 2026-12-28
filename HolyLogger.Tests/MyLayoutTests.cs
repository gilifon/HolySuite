using System.Collections.Generic;
using System.Windows;

namespace HolyLogger.Tests
{
    // View > Window Layout > Save My Layout / My Layout: the saved text round-trips.
    public static class MyLayoutTests
    {
        [Test] public static void My_layout_round_trips()
        {
            var places = new Dictionary<string, Rect>
            {
                ["Main"] = new Rect(2270, 121, 1031, 706),
                ["Panel"] = new Rect(2019, 121, 248, 513),
                ["Cluster"] = new Rect(3304, -243, 437, 706),   // a monitor above: negative is fine
                ["CwDecode"] = new Rect(2270, -233, 1031, 351),
            };
            string text = MainWindow.FormatMyLayout(places);
            var back = MainWindow.ParseMyLayout(text);

            Check.Equal(4, back.Count, "all four windows");
            foreach (var kv in places) Check.Equal(kv.Value, back[kv.Key], kv.Key);
        }

        [Test] public static void The_open_windows_are_remembered_beside_the_places()
        {
            string places = MainWindow.FormatMyLayout(new Dictionary<string, Rect> { ["Main"] = new Rect(1, 2, 3, 4), ["Cluster"] = new Rect(5, 6, 7, 8) });

            string text = places + ";" + MainWindow.FormatMyLayoutOpen(new[] { "Panel", "CwDecode" });
            Check.Equal(2, MainWindow.ParseMyLayout(text).Count, "the places are read as before");
            var open = MainWindow.ParseMyLayoutOpen(text);
            Check.True(open.Contains("Panel") && open.Contains("CwDecode") && !open.Contains("Cluster"), "the two that were open");

            text = places + ";" + MainWindow.FormatMyLayoutOpen(new string[0]);
            Check.Equal(0, MainWindow.ParseMyLayoutOpen(text).Count, "all closed is an answer");
            Check.True(MainWindow.ParseMyLayoutOpen(places) == null, "a layout from before does not say");
            Check.True(MainWindow.ParseMyLayoutOpen("") == null && MainWindow.ParseMyLayoutOpen(null) == null, "no layout");
        }

        [Test] public static void Every_open_window_is_in_the_layout()
        {
            string text = MainWindow.FormatMyLayout(new Dictionary<string, Rect> { ["Main"] = new Rect(1, 2, 3, 4), ["Channels"] = new Rect(5, 6, 7, 8) })
                          + ";" + MainWindow.FormatMyLayoutOpen(new[] { "Channels", "Map" });
            Check.Equal(new Rect(5, 6, 7, 8), MainWindow.ParseMyLayout(text)["Channels"], "its place and size");
            Check.False(MainWindow.HasAllWindows(text), "a layout from before says nothing about the other windows");
            Check.True(MainWindow.HasAllWindows(text + ";All=1"), "a new one does");
            Check.Equal(2, MainWindow.ParseMyLayout(text + ";All=1").Count, "the mark is not a window");
            Check.Equal(2, MainWindow.ParseMyLayoutOpen(text + ";All=1").Count, "nor an open window");
        }

        [Test] public static void A_full_screen_window_is_remembered()
        {
            string text = MainWindow.FormatMyLayout(new Dictionary<string, Rect> { ["Main"] = new Rect(1, 2, 3, 4) })
                          + ";" + MainWindow.FormatMyLayoutOpen(new[] { "Cluster" }) + ";All=1";
            Check.Equal(0, MainWindow.ParseMyLayoutMax(text).Count, "a layout from before has none");
            text += ";" + MainWindow.FormatMyLayoutMax(new[] { "Main", "Cluster", "Channels", "Workshop" });
            Check.True(MainWindow.ParseMyLayoutMax(text).Contains("Main"), "the log was full screen");
            Check.Equal(1, MainWindow.ParseMyLayout(text).Count, "the list is not a place");
            Check.Equal(1, MainWindow.ParseMyLayoutOpen(text).Count, "nor an open window");
            Check.True(MainWindow.HasAllWindows(text), "the mark is still seen");
        }

        [Test] public static void Bad_or_empty_text_gives_no_layout()
        {
            Check.Equal(0, MainWindow.ParseMyLayout("").Count, "nothing saved");
            Check.Equal(0, MainWindow.ParseMyLayout("Main=1,2,three,4;Panel=NaN,1,2,3").Count, "nothing usable");
            Check.Equal(0, MainWindow.FormatMyLayout(new Dictionary<string, Rect> { ["Main"] = Rect.Empty }).Length, "an empty place is not saved");
        }
    }
}
