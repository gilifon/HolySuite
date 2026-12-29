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

        // Letters 0.3 s apart from second 1, as the network gives them: [from, to) of the text.
        static System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, double>> Heard(string text, double from, double to)
        {
            var heard = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, double>>();
            for (int i = 0; i < text.Length; i++)
            {
                double t = 1 + i * 0.3;
                if (text[i] != '_' && t >= from && t < to) heard.Add(new System.Collections.Generic.KeyValuePair<string, double>(text[i].ToString(), t));
            }
            return heard;
        }

        static string Shown(CwMixText mix)
        {
            var box = (RichTextBox)mix.Box;
            return new System.Windows.Documents.TextRange(box.Document.ContentStart, box.Document.ContentEnd).Text.Trim();
        }

        // Shown at 3 seconds, corrected at 6 (CwMixText.Reread, 2026-12-29).
        [Test] public static void The_network_corrects_what_it_showed_itself()
        {
            AsMe(() =>
            {
                var mix = new CwMixText { HideUnconfirmed = true };
                string plain = "4Z5SL 549 TU NAME DAN ", first = "4Z5SL 548 TV N_ME DAN ", second = "4Z5SL 579 TU NAME DAN ";
                for (int i = 0; i < plain.Length; i++) mix.AddPlain(plain[i].ToString(), 1 + i * 0.3, 600, 20);

                mix.Reread(Heard(first, 0, 4), 0, 1, 4, 0);
                Check.Equal("4Z5SL 548 TU NAME DAN", Shown(mix), "its first word, at once");
                mix.Reread(Heard(second, 1, 7), 1, 4, 7, 0);
                Check.Equal("4Z5SL 579 TU NAME DAN", Shown(mix), "corrected, nothing twice");
                Check.Equal("579", Purple((RichTextBox)mix.Box), "and the report with it");
                mix.Reread(Heard(second, 4, 9), 4, 9, 9, 0);
                Check.Equal("4Z5SL 579 TU NAME DAN", Shown(mix), "and it stays");
            });
        }

        [Test] public static void A_new_line_stays_when_the_network_reads_it_again()
        {
            AsMe(() =>
            {
                var mix = new CwMixText { HideUnconfirmed = true };
                string text = "DE DL1AB K OK 4Z5SL ";
                for (int i = 0; i < text.Length; i++) mix.AddPlain(text[i].ToString(), 1 + i * 0.3, i < 11 ? 600 : 750, i < 11 ? 20 : 30);
                string whole = "DE DL1AB K\r\nOK 4Z5SL";
                Check.Equal(whole, Shown(mix), "as Plain breaks it");
                mix.Reread(Heard(text, 0, 5.2), 0, 1, 5.2, 0);
                Check.Equal(whole, Shown(mix), "the network's first reading");
                mix.Reread(Heard(text, 1, 7.1), 1, 4, 7.1, 0);
                Check.Equal(whole, Shown(mix), "its second");
                mix.Reread(Heard(text, 4, 7.1), 4, 7.1, 7.1, 0.02);
                Check.Equal(whole, Shown(mix), "its last, the speed heard a little different");
            });
        }

        [Test] public static void A_letter_the_network_takes_back_is_Plains_again()
        {
            AsMe(() =>
            {
                var mix = new CwMixText { HideUnconfirmed = true };
                string plain = "TEST ", second = "TE_T ";
                for (int i = 0; i < plain.Length; i++) mix.AddPlain(plain[i].ToString(), 1 + i * 0.3, 600, 20);
                mix.Reread(Heard(plain, 0, 3), 0, 0, 3, 0);
                Check.Equal("TEST", Shown(mix), "agreed");
                mix.Reread(Heard(second, 0, 3), 0, 3, 3, 0);
                Check.Equal("TET", Shown(mix), "taken back: hidden");
                mix.HideUnconfirmed = false;
                Check.Equal("TEST", Shown(mix), "and grey if he shows those");
            });
        }
    }
}
