using HolyParser;

namespace HolyLogger.Tests
{
    // Modes and submodes by the official ADIF names (his log, 2026-12-31: 387 QSOs of an old import were not).
    public static class LogFixerModeTests
    {
        static LogVerifierWindow.Finding Look(string mode, string submode)
            => LogVerifierWindow.CheckMode(new QSO { DXCall = "K1ABC", Mode = mode, SUBMode = submode });

        [Test] public static void Official_names_are_left_alone()
        {
            foreach (string s in new[] { "PSK/PSK31", "PSK/", "SSB/USB", "SSB/", "CW/", "FT8/", "MFSK/FT4", "JT9/JT9-1", "JT65/JT65A", "psk/psk63",
                                         "PKT/", "CONTESTI/", "SSTV/", "OLIVIA/OLIVIA 8/250", "DIGITALVOICE/DMR", "/" })
            {
                int i = s.IndexOf('/');
                Check.True(Look(s.Substring(0, i), s.Substring(i + 1)) == null, s);
            }
        }

        [Test] public static void A_submode_in_the_mode_field_is_put_in_its_place()
        {
            foreach (string s in new[] { "PSK31||PSK|PSK31", "PSK63|PSK63|PSK|PSK63", "psk31|PSK|PSK|PSK31", "FT4||MFSK|FT4", "USB||SSB|USB", "USB|SSB|SSB|USB", "DMR||DIGITALVOICE|DMR",
                                         "DATA|FT2|MFSK|FT2", "digi|psk31|PSK|PSK31", "DATA|FT8|FT8|", "DIGITAL|RTTY|RTTY|" })
            {
                string[] p = s.Split('|');
                var f = Look(p[0], p[1]);
                Check.Equal(LogVerifierWindow.ModeNotOfficial, f.Problem, s);
                Check.True(f.Fixable && f.NewValue == p[2] && f.NewSubmode == p[3], s + " -> " + f.NewValue + "/" + f.NewSubmode);
            }
        }

        [Test] public static void A_submode_that_repeats_the_mode_is_taken_out()
        {
            foreach (string m in new[] { "SSB", "PSK", "RTTY", "JT65" })
            {
                var f = Look(m, m);
                Check.True(f.Problem == LogVerifierWindow.SubmodeRepeats && f.Fixable && f.Field == "Submode" && f.NewValue == "", m);
                Check.True(LogVerifierWindow.WhyText(f).Contains("Fix by deleting only the submode"), m);
            }
        }

        // Nothing is guessed: what is not in the rules is asked.
        // 4Z1TL, 2027-01-01: no row when there is nothing to fix it by.
        [Test] public static void Only_DATA_is_not_listed()
        {
            foreach (string m in new[] { "DATA", "digi", " Digital " }) foreach (string s in new[] { null, "", " " })
                Check.True(LogVerifierWindow.CheckMode(new QSO { Mode = m, SUBMode = s }) == null, m);
            Check.True(LogVerifierWindow.CheckMode(new QSO { Mode = "DATA", SUBMode = "FT2" }).Fixable, "FT2 says which one it was");
            Check.True(LogVerifierWindow.CheckMode(new QSO { Mode = "PHONE" }) != null, "another odd name is still listed");
        }

        [Test] public static void What_nobody_can_know_is_asked()
        {
            foreach (string s in new[] { "PHONE|", "PSK31|PSK63", "XYZ|USB", "DATA|XYZ", "DATA|USB", "DATA|CW", "PHONE|FT2" })
            {
                var f = Look(s.Split('|')[0], s.Split('|')[1]);
                Check.True(f.Problem == LogVerifierWindow.ModeNotOfficial && !f.Fixable, s);
            }
            foreach (string s in new[] { "PSK|BPSK", "CW|USB", "SSB|J3E" })
            {
                var f = Look(s.Split('|')[0], s.Split('|')[1]);
                Check.True(f.Problem == LogVerifierWindow.SubmodeNotOfficial && !f.Fixable, s);
            }
        }

        [Test] public static void Before_an_export_only_open_problems_are_counted()
        {
            var log = new[]
            {
                new QSO { Mode = "CW" }, new QSO { Mode = "MFSK", SUBMode = "FT4" }, new QSO { Mode = "PSK31" }, new QSO { Mode = "SSB", SUBMode = "SSB" },
                new QSO { Mode = "PSK", SUBMode = "BPSK", ReviewState = 2, FixerMarks = FixerMarks.With(null, LogVerifierWindow.SubmodeNotOfficial, 2, false) },
            };
            Check.Equal(2, AdifNotice.NotOfficial(log).Count, "the approved one is not counted");
            Check.Equal(0, AdifNotice.NotOfficial(null).Count, "no log");
        }

        // The check is new, so a QSO that was marked clean before is shown; one he approved for this problem is not.
        [Test] public static void Clean_marks_of_the_past_do_not_hide_it()
        {
            foreach (string p in new[] { LogVerifierWindow.ModeNotOfficial, LogVerifierWindow.SubmodeRepeats, LogVerifierWindow.SubmodeNotOfficial })
            {
                Check.True(!LogVerifierWindow.IsSettled(new QSO { ReviewState = 3 }, p), p);
                Check.True(!LogVerifierWindow.IsSettled(new QSO { ReviewState = 1 }, p), p + ", fixed before");
                Check.True(!LogVerifierWindow.IsSettled(new QSO { ReviewState = 2 }, p), p + ", approved before the check was there");
                Check.True(LogVerifierWindow.IsSettled(new QSO { ReviewState = 2, FixerMarks = FixerMarks.With(null, p, 2, false) }, p), p);
            }
        }
    }
}
