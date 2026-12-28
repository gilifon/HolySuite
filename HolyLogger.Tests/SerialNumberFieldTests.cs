using HolyParser;

namespace HolyLogger.Tests
{
    // N1MM writes the serial number as <stx>; ours went out only as <stx_string>. Files now carry both (2026-12-28).
    public static class SerialNumberFieldTests
    {
        private static string Export(string sent, string received, string contest, bool file = true)
        {
            var q = new QSO { MyCall = "4X1AA", DXCall = "K1ABC", Band = "20M", Mode = "SSB", Freq = "14.250",
                              Date = "20261225", Time = "094140", STX = sent, SRX = received };
            return Services.GenerateAdif(new[] { q }, contest, file);
        }

        [Test] public static void A_file_has_the_serial_in_both_places()
        {
            string adif = Export("001", "123", "CQ-WPX-SSB");
            Check.True(adif.Contains("<stx_string:3>001") && adif.Contains("<srx_string:3>123"), "the text, as before");
            Check.True(adif.Contains("<stx:1>1") && adif.Contains("<srx:3>123"), "and the number");
            Check.True(Export("007 EU-005", "010", "RSGB-IOTA").Contains("<stx:1>7"), "the serial comes first in a longer exchange");
            Check.True(Export("5", "6", null).Contains("<stx:1>5"), "no contest known");
        }

        [Test] public static void An_upload_is_unchanged()
        {
            string adif = Export("001", "123", "CQ-WPX-SSB", false);
            Check.True(!adif.Contains("<stx:") && !adif.Contains("<srx:"), "no number field");
        }

        [Test] public static void What_is_not_a_serial_is_not_written_as_one()
        {
            foreach (string contest in new[] { "CQ-WW-SSB", "CQWWCW", "IARU-HF", "AADX-CW", "ARRL-DX-CW", "JIDX-SSB" })
                Check.True(!Export("20", "14", contest).Contains("<stx:"), contest);
            Check.True(!Export("K07YZ", "H03TA", "HOLYLAND").Contains("<stx:"), "a Holyland square");
        }

        [Test] public static void The_file_reads_back_the_same()
        {
            string adif = Export("001", "012", "CQ-WPX-SSB");
            QSO back = new HolyLogParser().ParseRawQSO(adif.Substring(adif.IndexOf("<eoh>") + 5));
            Check.Equal("001", back.STX, "sent");
            Check.Equal("012", back.SRX, "received");
        }
    }
}
