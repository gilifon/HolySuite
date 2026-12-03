using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace HolyLogger.Tests
{
    // READING ADIF TEXT, and the small helpers that lay a report out.
    public static class AdifTextTests
    {
        [Test] public static void The_end_of_the_last_whole_record_is_found()
        {
            byte[] b = Encoding.ASCII.GetBytes("<call:5>K1ABC<eor><call:5>W2XYZ<EOR><call:3>K1");
            Check.Equal("<call:5>K1ABC<eor><call:5>W2XYZ<EOR>".Length, AdifText.LastEorEnd(b, b.Length), "after the second record");
            Check.Equal("<call:5>K1ABC<eor>".Length, AdifText.LastEorEnd(b, 30), "only the first 30 bytes are looked at");
            Check.Equal(-1, AdifText.LastEorEnd(b, 10), "no whole record in the first 10 bytes");
            Check.Equal(-1, AdifText.LastEorEnd(new byte[0], 0), "nothing");
            Check.Equal(-1, AdifText.LastEorEnd(Encoding.ASCII.GetBytes("<eo>"), 4), "too short for the mark");
        }

        [Test] public static void A_text_is_cut_into_its_whole_records()
        {
            var records = AdifText.SplitOnEor("<call:5>K1ABC<eor>\r\n<call:5>W2XYZ<EOR><call:3>K1").ToList();
            Check.Equal(2, records.Count, "the cut-off third record is left out");
            Check.Equal("<call:5>K1ABC", records[0]);
            Check.Equal("\r\n<call:5>W2XYZ", records[1]);
            Check.Equal(0, AdifText.SplitOnEor("").Count());
            Check.Equal(0, AdifText.SplitOnEor("<call:5>K1ABC").Count());
        }

        [Test] public static void The_values_of_one_field_are_counted_and_the_commonest_comes_first()
        {
            const string text = "<station_callsign:5>4X1AA<call:5>K1ABC<eor>\r\n"
                              + "<STATION_CALLSIGN:5>4X1AA <call:5>W2XYZ<eor>\r\n"
                              + "<station_callsign:5:S>4Z5SL<call:5>K3DEF<eor>\r\n"
                              + "<station_callsign:0><call:5>K4GHI<eor>\r\n";
            var counts = new Dictionary<string, int>();
            AdifText.CollectAdifFieldValues(AdifText.AdifFieldRegex("station_callsign"), text, counts);
            Check.Equal(2, counts.Count, "two different callsigns; the empty one is not counted");
            Check.Equal(2, counts["4X1AA"]);
            Check.Equal(1, counts["4Z5SL"]);
            Check.Equal("4X1AA,4Z5SL", string.Join(",", AdifText.MostFrequentFirst(counts)));

            var calls = new Dictionary<string, int>();
            AdifText.CollectAdifFieldValues(AdifText.AdifFieldRegex("call"), text, calls);
            Check.Equal(4, calls.Count, "the field name must match whole: station_callsign is not call");
        }

        [Test] public static void An_ADIF_date_is_shown_as_day_month_year()
        {
            Check.Equal("04-12-2026", AdifText.FormatAdifDate("20261204"));
            Check.Equal("04-12-2026", AdifText.FormatAdifDate(" 20261204 123456"), "a time after the date is dropped");
            Check.Equal("20261304", AdifText.FormatAdifDate("20261304"), "not a real date: shown as it is");
            Check.Equal("2026", AdifText.FormatAdifDate("2026"), "too short: shown as it is");
            Check.Equal("—", AdifText.FormatAdifDate(null), "nothing: a dash");
            Check.Equal("—", AdifText.FormatAdifDate("  "), "blank: a dash");
        }

        [Test] public static void Report_text_is_centred_and_padded_to_a_width()
        {
            Check.Equal("  7  ", ReportText.Centred("7", 5));
            Check.Equal("  12  ", ReportText.Centred("12", 6));
            Check.Equal(" 12  ", ReportText.Centred("12", 5), "an odd space goes to the right");
            Check.Equal("toolong", ReportText.Centred("toolong", 3), "a long text is not cut");
            Check.Equal("    ", ReportText.Centred(null, 4));

            Check.Equal("K1ABC     ", ReportText.Pad(" K1ABC ", 10));
            Check.Equal("          ", ReportText.Pad(null, 10));
            Check.Equal("ABCDEFGH… ", ReportText.Pad("ABCDEFGHIJKL", 10), "cut with three dots in one sign, and a space");
            Check.Equal("ABCDEFGH… ", ReportText.Pad("ABCDEFGHIJ", 10), "exactly the width is cut too, to keep the gap");
        }

        [Test] public static void A_summary_row_of_a_report()
        {
            string n = 1234.ToString("N0");
            Check.Equal("  " + "QSOs imported".PadRight(27) + n.PadLeft(9), ReportText.SummaryRow("QSOs imported", 1234, null));
            Check.Equal("  " + "Duplicates".PadRight(27) + "7".PadLeft(9) + "   see below", ReportText.SummaryRow("Duplicates", 7, "see below"));
        }

        [Test] public static void The_size_of_a_file_in_words()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HolyLoggerTests-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string small = System.IO.Path.Combine(dir, "small.txt");
                System.IO.File.WriteAllBytes(small, new byte[500]);
                Check.Equal(500.ToString("N0") + " bytes", ReportText.FileSizeText(small));

                string kb = System.IO.Path.Combine(dir, "kb.txt");
                System.IO.File.WriteAllBytes(kb, new byte[2048]);
                Check.Equal(2.ToString("N0") + " KB", ReportText.FileSizeText(kb));

                string mb = System.IO.Path.Combine(dir, "mb.txt");
                System.IO.File.WriteAllBytes(mb, new byte[3 * 1024 * 1024 / 2]);
                Check.Equal(1.5.ToString("N1") + " MB", ReportText.FileSizeText(mb));
            }
            finally { try { System.IO.Directory.Delete(dir, true); } catch { } }
        }
    }
}
