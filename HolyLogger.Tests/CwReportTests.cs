using System;
using System.Windows.Controls;
using System.Windows.Documents;

namespace HolyLogger.Tests
{
    // THE REPORT IN THE DECODED TEXT (2026-12-12): shown in purple, and double-clicked
    // into RST-R. The Station Callsign is set in memory only and put back.
    public static class CwReportTests
    {
        static void AsMe(Action check)
        {
            string was = Properties.Settings.Default.my_callsign;
            Properties.Settings.Default.my_callsign = "4Z5SL";
            try { check(); }
            finally { Properties.Settings.Default.my_callsign = was; }
        }

        [Test] public static void Reports_are_told_from_other_words()
        {
            Check.Equal("599", CwReport.Of("5NN"), "5NN");
            Check.Equal("599", CwReport.Of("599"), "599");
            Check.Equal("599", CwReport.Of("5N9"), "5N9");
            Check.Equal("579", CwReport.Of("57N"), "57N");
            Check.Equal("339", CwReport.Of("339"), "339");
            Check.Equal("599", CwReport.Of("5NN5NN"), "sent twice, no gap");
            foreach (string no in new[] { null, "", "5N", "NNN", "123", "567", "73", "TNN", "5NN5", "NAN", "509" })
                Check.Equal(null, CwReport.Of(no), no ?? "nothing");
        }

        static string Purple(RichTextBox box)
        {
            string s = "";
            foreach (Inline i in ((Paragraph)box.Document.Blocks.FirstBlock).Inlines)
            {
                if (CwDecodedText.ReportOf(i as Run) == null) continue;
                Check.True(i.Tag == null, "a report is not a callsign");
                s += ((Run)i).Text;
            }
            return s;
        }

        [Test] public static void The_report_is_purple_and_the_serial_number_is_not()
        {
            AsMe(() =>
            {
                var plain = new RichTextBox();
                new CwDecodedText(plain).Append("UR5FI 5NN 459 TU ");
                Check.Equal("5NN", Purple(plain), "Plain");

                var mix = new CwMixText();
                double t = 1;
                foreach (char c in "UR5FI 5NN 459 TU ") { mix.AddPlain(c.ToString(), t, 600, 20); t += 0.3; }
                Check.Equal("5NN", Purple((RichTextBox)mix.Box), "Hybrid");
            });
        }

        [Test] public static void The_network_corrects_a_report()
        {
            AsMe(() =>
            {
                var mix = new CwMixText();
                string heard = "4Z5SL 549 TU ", right = "4Z5SL 579 TU ";
                for (int i = 0; i < heard.Length; i++) mix.AddPlain(heard[i].ToString(), 1 + i * 0.3, 600, 20);
                Check.Equal("549", Purple((RichTextBox)mix.Box), "as Plain hears it");
                for (int i = 0; i < right.Length; i++) mix.AddNet(right[i].ToString(), 1 + i * 0.3);
                mix.Covered(0, 1 + right.Length * 0.3);
                Check.Equal("579", Purple((RichTextBox)mix.Box), "once the network has read it");
            });
        }
    }
}
