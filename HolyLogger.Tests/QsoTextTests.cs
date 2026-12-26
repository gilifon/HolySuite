using System;
using System.Globalization;
using HolyParser;

namespace HolyLogger.Tests
{
    // A QSO AS TEXT AND AS A MOMENT IN TIME: the text copied from the log table's menu, the date
    // and time as they are shown, and how old a QSO is when it is offered for a spot.
    public static class QsoTextTests
    {
        [Test] public static void The_log_table_shows_three_digits_after_the_point()
        {
            var c = new QsoFrequencyDisplayConverter();
            foreach (var p in new[] { "14.2>14.200", "14.25>14.250", "7.074>7.074", "14.200000>14.200000", "144>144.000", "2400.2>2400.200", ">", "7,1>7,1", "abc>abc" })
            {
                var x = p.Split('>');
                Check.Equal(x[1], (string)c.Convert(x[0], typeof(string), null, System.Globalization.CultureInfo.InvariantCulture), x[0]);
            }
        }

        [Test] public static void Date_and_time_are_shown_with_dashes_and_a_colon()
        {
            Check.Equal("2026-12-04", QsoText.FormatQsoDate("20261204"));
            Check.Equal("2026-12-04", QsoText.FormatQsoDate(" 20261204 "));
            Check.Equal("2026-12-04", QsoText.FormatQsoDate("2026-12-04"), "already shown that way");
            Check.Equal("2026120", QsoText.FormatQsoDate("2026120"), "too short is left alone");
            Check.Equal("", QsoText.FormatQsoDate(null));

            Check.Equal("12:34", QsoText.FormatQsoTime("123456"));
            Check.Equal("12:34", QsoText.FormatQsoTime("1234"));
            Check.Equal("12:34", QsoText.FormatQsoTime("12:34"), "already shown that way");
            Check.Equal("123", QsoText.FormatQsoTime("123"), "too short is left alone");
            Check.Equal("", QsoText.FormatQsoTime(null));
        }

        [Test] public static void A_QSOs_moment_is_read_from_its_date_and_time_text()
        {
            DateTime m;
            Check.True(QsoText.TryQsoMoment("20261204", "123456", out m), "full time");
            Check.Equal(new DateTime(2026, 12, 4, 12, 34, 56), m);
            Check.True(QsoText.TryQsoMoment(" 20261204 ", "1234", out m), "time without seconds");
            Check.Equal(new DateTime(2026, 12, 4, 12, 34, 0), m);

            Check.False(QsoText.TryQsoMoment("2026124", "123456", out m), "short date");
            Check.False(QsoText.TryQsoMoment("20261204", "12345", out m), "five-digit time");
            Check.False(QsoText.TryQsoMoment("20261304", "123456", out m), "month 13");
            Check.False(QsoText.TryQsoMoment("20261204", "256000", out m), "hour 25");
            Check.False(QsoText.TryQsoMoment(null, null, out m), "nothing");
        }

        [Test] public static void A_QSOs_moment_is_built_from_a_date_and_a_clock_time()
        {
            DateTime m;
            Check.True(QsoText.TryQsoMoment(new DateTime(2026, 12, 4, 23, 59, 59), new DateTime(2000, 1, 1, 7, 8, 9), out m), "both given");
            Check.Equal(new DateTime(2026, 12, 4, 7, 8, 9), m);
            Check.False(QsoText.TryQsoMoment(DateTime.MinValue, new DateTime(2000, 1, 1, 7, 8, 9), out m), "no date");
            Check.False(QsoText.TryQsoMoment(new DateTime(2026, 12, 4), DateTime.MinValue, out m), "no time");
        }

        [Test] public static void A_QSO_without_a_readable_time_gets_the_fallback_moment()
        {
            var fallback = new DateTime(2001, 2, 3, 4, 5, 6);
            Check.Equal(fallback, QsoText.QsoMomentOrDefault(null, fallback));
            Check.Equal(fallback, QsoText.QsoMomentOrDefault(new QSO { Date = "bad", Time = "1234" }, fallback));
            Check.Equal(new DateTime(2026, 12, 4, 12, 34, 0),
                        QsoText.QsoMomentOrDefault(new QSO { Date = "20261204", Time = "1234" }, fallback));
        }

        static QSO QsoMinutesAgo(double minutes, string timeFormat = "HHmmss")
        {
            DateTime when = DateTime.UtcNow.AddMinutes(-minutes);
            return new QSO
            {
                Date = when.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                Time = when.ToString(timeFormat, CultureInfo.InvariantCulture)
            };
        }

        [Test] public static void Only_a_QSO_of_the_last_five_minutes_is_fresh_enough_to_spot()
        {
            Check.Equal(5, QsoText.SpotFreshnessMinutes);

            double? age = QsoText.MinutesSinceQso(QsoMinutesAgo(3));
            Check.True(age.HasValue, "a QSO three minutes old has an age");
            Check.Near(3.0, age.Value, 0.2, "age of a QSO three minutes old");
            Check.True(QsoText.IsFreshEnoughToSpot(QsoMinutesAgo(3)), "three minutes old");
            Check.True(QsoText.IsFreshEnoughToSpot(QsoMinutesAgo(0)), "this second");
            Check.False(QsoText.IsFreshEnoughToSpot(QsoMinutesAgo(10)), "ten minutes old");
            Check.False(QsoText.IsFreshEnoughToSpot(QsoMinutesAgo(60 * 24)), "a day old");

            Check.Equal(0.0, QsoText.MinutesSinceQso(QsoMinutesAgo(-30)).Value, "a QSO in the future counts as now");

            Check.False(QsoText.MinutesSinceQso(null).HasValue, "no QSO");
            Check.False(QsoText.MinutesSinceQso(new QSO()).HasValue, "empty QSO");
            Check.False(QsoText.MinutesSinceQso(new QSO { Date = "20261204", Time = "12" }).HasValue, "short time");
            Check.False(QsoText.MinutesSinceQso(new QSO { Date = "20261304", Time = "1234" }).HasValue, "month 13");
            Check.False(QsoText.IsFreshEnoughToSpot(null), "no QSO is not fresh");
        }

        [Test] public static void The_copied_text_lists_the_filled_fields_in_a_fixed_order()
        {
            Check.Equal("", QsoText.BuildQsoClipboardText(null));
            Check.Equal("", QsoText.BuildQsoClipboardText(new QSO()));

            var qso = new QSO
            {
                DXCall = "K1ABC", Name = " John ", Country = "United States", CQZone = "5", ITUZone = "8",
                Date = "20261204", Time = "123456", Band = "20M", Freq = "14.074", Mode = "FT8",
                RST_SENT = "-10", RST_RCVD = "-12", DXLocator = "FN42", SRX = "001",
                MyCall = "4X1AA", Operator = "4X1AA", MyLocator = "KM72", Comment = "first one"
            };
            string nl = Environment.NewLine;
            string expected =
                "Callsign   : K1ABC" + nl +
                "Name       : John" + nl +
                "Country    : United States" + nl +
                "CQ Zone    : 5" + nl +
                "ITU Zone   : 8" + nl +
                "Date       : 2026-12-04" + nl +
                "Time       : 12:34 UTC" + nl +
                "Band       : 20M" + nl +
                "Frequency  : 14.074 MHz" + nl +
                "Mode       : FT8" + nl +
                "RST Sent   : -10" + nl +
                "RST Rcvd   : -12" + nl +
                "DX Locator : FN42" + nl +
                "Exchange   : 001" + nl +
                "My Call    : 4X1AA" + nl +
                "Operator   : 4X1AA" + nl +
                "My Locator : KM72" + nl +
                "Comment    : first one";
            Check.Equal(expected, QsoText.BuildQsoClipboardText(qso));

            // Empty fields leave no line at all.
            Check.Equal("Callsign   : K1ABC" + nl + "Band       : 40M",
                        QsoText.BuildQsoClipboardText(new QSO { DXCall = "K1ABC", Band = "40M", Name = "  ", Freq = " " }));
        }
    }
}
