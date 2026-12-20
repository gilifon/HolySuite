using System;

namespace HolyLogger.Tests
{
    // Day and night behind the Qso/Hour graph: the sun at a place and a time.
    public static class SunlightTests
    {
        // The minute of the day the sun comes up or goes down, or -1.
        static int Crossing(DateTime day, double lat, double lon, bool up)
        {
            for (int m = 1; m < 1440; m++)
            {
                bool before = QsoRateGraph.SunHeight(day.AddMinutes(m - 1), lat, lon) > QsoRateGraph.SunUp;
                bool after = QsoRateGraph.SunHeight(day.AddMinutes(m), lat, lon) > QsoRateGraph.SunUp;
                if (before != after && after == up) return m;
            }
            return -1;
        }

        [Test] public static void Sunrise_and_sunset_are_where_the_almanac_has_them()
        {
            // Greenwich, 21 June 2024: 03:43 and 20:21 UTC. Equator at 0 east, 20 March 2024: 06:04 and 18:11.
            Check.Near(3 * 60 + 43, Crossing(new DateTime(2024, 6, 21), 51.48, 0, true), 3, "London sunrise");
            Check.Near(20 * 60 + 21, Crossing(new DateTime(2024, 6, 21), 51.48, 0, false), 3, "London sunset");
            Check.Near(6 * 60 + 4, Crossing(new DateTime(2024, 3, 20), 0, 0, true), 3, "equator sunrise");
            Check.Near(18 * 60 + 11, Crossing(new DateTime(2024, 3, 20), 0, 0, false), 3, "equator sunset");
        }

        [Test] public static void East_is_light_first_and_the_far_north_has_no_day_in_December()
        {
            var noon = new DateTime(2026, 12, 20, 12, 0, 0);
            Check.True(QsoRateGraph.SunHeight(noon.AddHours(-12), 0, 180) > 60, "noon at 180 east is midnight UTC");
            Check.True(QsoRateGraph.SunHeight(noon.AddHours(-12), 0, 0) < -60, "and midnight at Greenwich");
            Check.Equal(-1, Crossing(noon.Date, 78, 15, true), "no sunrise on Svalbard");
        }

        [Test] public static void The_number_rides_on_the_line_and_never_covers_it()
        {
            var area = new System.Windows.Rect(40, 24, 800, 300);
            var size = new System.Windows.Size(60, 50);
            var lines = new Func<double, double>[]
            {
                at => 324, at => 200, at => 24,                                   // flat: at the bottom, the middle, the top
                at => 174 + 150 * Math.Sin(at / 60),                              // up and down
                at => at < 400 ? 324 : at > 420 ? 24 : 324 - (at - 400) * 15,     // a cliff from bottom to top
                at => at < 400 ? 24 : at > 420 ? 324 : 24 + (at - 400) * 15       // and back down
            };
            for (int n = 0; n < lines.Length; n++)
                for (double px = 40; px <= 840; px += 5)
                {
                    var box = new System.Windows.Rect(
                        QsoRateGraph.BesideTheLine(new System.Windows.Point(px, lines[n](px)), size, area, lines[n]), size);
                    Check.True(area.Contains(box), "line " + n + ": inside the graph at " + px);
                    for (double at = box.Left; at <= box.Right; at++)
                        Check.False(box.Contains(new System.Windows.Point(at, lines[n](at))), "line " + n + ": not covered at " + px);
                }
        }

        [Test] public static void The_colour_turns_softly()
        {
            Check.Near(1, QsoRateGraph.Daylight(40), 0.001, "day");
            Check.Near(1, QsoRateGraph.Daylight(QsoRateGraph.SunUp), 0.001, "sunrise");
            Check.Near(0, QsoRateGraph.Daylight(-6), 0.001, "dark");
            Check.Near(0, QsoRateGraph.Daylight(-50), 0.001, "night");
            Check.True(QsoRateGraph.Daylight(-3) > 0.4 && QsoRateGraph.Daylight(-3) < 0.7, "twilight");
        }
    }
}
