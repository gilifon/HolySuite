using HolyParser;

namespace HolyLogger.Tests
{
    // WWFF and POTA read the park from MY_SIG / MY_SIG_INFO; an exported file now has it there (2026-12-28).
    public static class ParkInSigTests
    {
        private static QSO Q()
        {
            return new QSO { MyCall = "4X1AA", DXCall = "K1ABC", Band = "20M", Mode = "SSB", Freq = "14.250",
                             Date = "20261225", Time = "094140" };
        }

        private static string File(QSO q) { return Services.GenerateAdif(new[] { q }, null, true); }

        private static QSO Back(string adif)
        {
            return new HolyLogParser().ParseRawQSO(adif.Substring(adif.IndexOf("<eoh>") + 5));
        }

        [Test] public static void My_park_is_where_wwff_and_pota_look()
        {
            QSO w = Q(); w.MyWwffRef = "4XFF-0001";
            Check.True(File(w).Contains("<my_sig:4>WWFF<my_sig_info:9>4XFF-0001"), "WWFF");
            Check.True(File(w).Contains("<my_wwff_ref:9>4XFF-0001"), "the old field stays");
            QSO p = Q(); p.MyPotaRef = "IL-0001"; p.STX = "K07YZ";
            string adif = File(p);
            Check.True(adif.Contains("<my_sig:4>POTA<my_sig_info:7>IL-0001"), "POTA");
            Check.False(adif.Contains("<my_sig:5>"), "my_sig is written once");
        }

        [Test] public static void His_park_is_in_sig()
        {
            QSO q = Q(); q.PotaRef = "US-0002"; q.SRX = "US-0002";
            string adif = File(q);
            Check.True(adif.Contains("<sig:4>POTA<sig_info:7>US-0002"), "his park");
            Check.False(adif.Contains("<sig:7>"), "sig is written once");
        }

        [Test] public static void Both_programs_read_back_the_same()
        {
            QSO q = Q();
            q.MyWwffRef = "4XFF-0001"; q.MyPotaRef = "IL-0001"; q.WwffRef = "DLFF-0002"; q.PotaRef = "DE-0002";
            string adif = File(q);
            Check.True(adif.Contains("<my_sig:4>WWFF"), "WWFF comes first");
            QSO b = Back(adif);
            Check.Equal("4XFF-0001", b.MyWwffRef, "my WWFF");
            Check.Equal("IL-0001", b.MyPotaRef, "my POTA");
            Check.Equal("DLFF-0002", b.WwffRef, "his WWFF");
            Check.Equal("DE-0002", b.PotaRef, "his POTA");
            Check.True(string.IsNullOrEmpty(b.Sig) && string.IsNullOrEmpty(b.SigInfo), "no other activity appears");
        }

        [Test] public static void A_file_with_only_sig_fills_the_parks()
        {
            QSO b = new HolyLogParser().ParseRawQSO("<call:5>K1ABC<qso_date:8>20261225<time_on:6>094140<band:3>20M<mode:3>SSB"
                + "<station_callsign:5>4X1AA<my_sig:4>WWFF<my_sig_info:9>4XFF-0001<sig:4>POTA<sig_info:7>US-0002");
            Check.Equal("4XFF-0001", b.MyWwffRef, "my park");
            Check.Equal("US-0002", b.PotaRef, "his park");
        }

        [Test] public static void Other_activities_and_uploads_are_unchanged()
        {
            QSO g = Q(); g.Sig = "GMA"; g.SigInfo = "DA/BW-001";
            Check.True(File(g).Contains("<my_sig:3>GMA<my_sig_info:9>DA/BW-001"), "GMA");
            QSO w = Q(); w.MyWwffRef = "4XFF-0001";
            Check.False(Services.GenerateAdif(new[] { w }).Contains("my_sig"), "an upload");
        }
    }
}
