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

        [Test] public static void Bad_or_empty_text_gives_no_layout()
        {
            Check.Equal(0, MainWindow.ParseMyLayout("").Count, "nothing saved");
            Check.Equal(0, MainWindow.ParseMyLayout("Main=1,2,three,4;Panel=NaN,1,2,3").Count, "nothing usable");
            Check.Equal(0, MainWindow.FormatMyLayout(new Dictionary<string, Rect> { ["Main"] = Rect.Empty }).Length, "an empty place is not saved");
        }
    }
}
