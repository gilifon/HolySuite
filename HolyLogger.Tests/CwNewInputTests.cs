using System;
using System.Collections.Generic;
using System.Windows.Controls;
using System.Windows.Documents;

namespace HolyLogger.Tests
{
    // ANOTHER SOUND INPUT WHILE THE DECODER IS OPEN (2027-01-01): the readers' clock starts at zero again, and the text
    // that was there must stay. The real text box of the decoder window, fed as the two readers feed it.
    public static class CwNewInputTests
    {
        static string Shown(CwMixText mix)
        {
            var box = (RichTextBox)mix.Box;
            return new TextRange(box.Document.ContentStart, box.Document.ContentEnd).Text.Trim();
        }

        // `text` as Plain hears it and, from the same second on, as the network reads it: twice, the second time for good.
        static void Hear(CwMixText mix, string plain, string net, double start, double early = 0)
        {
            for (int i = 0; i < plain.Length; i++) mix.AddPlain(plain[i].ToString(), start + i * 0.3, 600, 20);
            if (net == null) return;
            double end = start + net.Length * 0.3 + 1;
            for (double to = 3; ; to += 3)
            {
                double from = Math.Max(-1 / 3200.0, to - 6), final = Math.Max(-1 / 3200.0, to - 3);
                var heard = new List<KeyValuePair<string, double>>();
                for (int i = 0; i < net.Length; i++)
                {
                    double t = start + i * 0.3 + early;
                    if (t >= from && t < to) heard.Add(new KeyValuePair<string, double>(net[i].ToString(), t));
                }
                mix.Reread(heard, from, final, to, early);
                if (to > end + 6) return;
            }
        }

        const string Old = "CQ CQ DE DL1ABC DL1ABC PSE K ", New = "TEST DE OH2XYZ OH2XYZ K ";

        [Test] public static void The_text_stays_and_the_new_sound_is_read_under_it()
        {
            foreach (bool hide in new[] { true, false })
                foreach (double start in new[] { 1.0, 200.0 })                 // listened for a little, or for minutes
                    foreach (string read in new[] { Old, null })               // read by the network, or not yet
                    {
                        string what = hide + " " + start + " " + (read != null);
                        var mix = new CwMixText { HideUnconfirmed = hide };
                        Hear(mix, Old, read, start, 0.05);
                        Check.Equal(Old.Trim(), Shown(mix), "before, " + what);
                        mix.NewListening();
                        Check.Equal(Old.Trim(), Shown(mix), "the input changed, " + what);
                        Hear(mix, New, New, 1, 0.05);
                        Check.Equal(Old.Trim() + "\r\n" + New.Trim(), Shown(mix), "after, " + what);
                        mix.NewListening(); mix.NewListening();                // twice more, with nothing heard between
                        Hear(mix, "73 ", "73 ", 0.2);
                        Check.Equal(Old.Trim() + "\r\n" + New.Trim() + "\r\n73", Shown(mix), "a third one, " + what);
                    }
        }

        [Test] public static void The_network_still_corrects_the_new_text()
        {
            var mix = new CwMixText { HideUnconfirmed = true };
            Hear(mix, Old, Old, 1);
            mix.NewListening();
            Hear(mix, "TEST DE OH2XIZ K ", "TEST DE OH2XYZ K ", 1);
            Check.Equal(Old.Trim() + "\r\nTEST DE OH2XYZ K", Shown(mix));
        }

        [Test] public static void A_word_cut_by_the_change_is_not_glued_to_the_new_text()
        {
            var mix = new CwMixText();
            Hear(mix, "NAME DA", "NAME DA", 1);
            mix.NewListening();
            Hear(mix, "UR 5NN ", "UR 5NN ", 0.1);
            Check.Equal("NAME DA\r\nUR 5NN", Shown(mix));
        }

        [Test] public static void What_we_send_next_has_no_empty_line_over_it()
        {
            var mix = new CwMixText();
            Hear(mix, Old, Old, 1);
            mix.NewListening();
            foreach (char c in "TU") mix.AddSent(c.ToString(), 2);
            Check.Equal(Old.Trim() + "\r\nTU", Shown(mix));
        }

        [Test] public static void Every_row_goes_to_the_file_once()
        {
            var rows = new List<string>();
            var times = new List<DateTime>();
            var mix = new CwMixText();
            mix.RowFinished += (at, row) => { times.Add(at); rows.Add(row); };
            Hear(mix, Old, Old, 1);
            mix.NewListening();
            Hear(mix, New, New, 1);
            mix.Clear();
            Check.Equal(Old.Trim() + "|" + New.Trim(), string.Join("|", rows));
            foreach (DateTime at in times) Check.True(Math.Abs((DateTime.UtcNow - at).TotalSeconds) < 30, "at the time it was heard: " + at);
        }

        [Test] public static void With_nothing_on_the_screen_it_does_nothing()
        {
            var mix = new CwMixText();
            mix.NewListening();
            Check.Equal("", Shown(mix));
            Hear(mix, New, New, 1);
            Check.Equal(New.Trim(), Shown(mix));
            mix.AddBand("20M", null);
            mix.NewListening();                                                // a band bar is the last thing there
            Hear(mix, "73 ", "73 ", 1);
            Check.True(Shown(mix).StartsWith(New.Trim()) && Shown(mix).EndsWith("73"), "the text over the bar stays: " + Shown(mix));
        }
    }
}
