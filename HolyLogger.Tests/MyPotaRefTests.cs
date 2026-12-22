using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // MY POTA PARK (ADIF MY_POTA_REF), from the box beside Activity = POTA. Saved in its own column,
    // read back, kept through an edit, an ADIF export and import, and a copy to another log.
    public static class MyPotaRefTests
    {
        static QSO Q(string call, string time)
        {
            return new QSO
            {
                MyCall = "4X0TEST", DXCall = call, Date = "20261222", Time = time, Band = "20M", Mode = "SSB",
                Freq = "14.250", RST_RCVD = "59", RST_SENT = "59",
                Comment = "", SRX = "", STX = "", Name = ""
            };
        }

        static DataAccess NewLog(out long logId)
        {
            DataAccess dal = TestDb.New();
            logId = dal.CreateLog("Test log", "");
            dal.ActiveLogId = logId;
            return dal;
        }

        [Test] public static void My_pota_park_is_saved_and_read_back()
        {
            long log;
            DataAccess dal = NewLog(out log);
            QSO q = Q("W1AW", "120000");
            q.MyPotaRef = "US-0001";
            q.PotaRef = "US-0002";
            QSO saved = dal.Insert(q);
            Check.Equal("US-0001", saved.MyPotaRef, "my park");
            Check.Equal("US-0002", saved.PotaRef, "his park stays apart");

            // An edit keeps it, and can change it.
            saved.MyPotaRef = "US-0001,US-0003";
            dal.Update(saved);
            QSO again = dal.GetQSOsForLog(log).Single();
            Check.Equal("US-0001,US-0003", again.MyPotaRef, "after an edit");
        }

        [Test] public static void My_pota_park_goes_out_in_adif_and_comes_back()
        {
            QSO q = Q("W1AW", "120000");
            q.MyPotaRef = "US-0001";
            string adif = Services.GenerateAdif(new[] { q });
            Check.True(adif.Contains("<my_pota_ref:7>US-0001"), "written to the file");

            string record = "<call:4>W1AW<qso_date:8>20261222<time_on:6>120000<band:3>20m<mode:3>SSB"
                          + "<station_callsign:7>4X0TEST<my_pota_ref:7>US-0001";
            QSO back = new HolyLogParser().ParseRawQSO(record);
            Check.Equal("US-0001", back.MyPotaRef, "read from the file");
            string extra = HolyLogParser.ExtraAdifFields(record) ?? "";
            Check.False(extra.ToLowerInvariant().Contains("my_pota_ref"), "not kept twice in the carried fields");
        }

        [Test] public static void My_gma_summit_goes_out_as_my_sig_and_comes_back()
        {
            QSO q = Q("W1AW", "120000");
            q.Sig = "GMA";
            q.SigInfo = "DA/BW-001";
            q.STX = "K07YZ";
            string adif = Services.GenerateAdif(new[] { q });
            Check.True(adif.Contains("<my_sig:3>GMA<my_sig_info:9>DA/BW-001"), "my own activation, MY_SIG");
            Check.False(adif.Contains("<sig_info:"), "not as the other station's SIG_INFO");
            Check.False(adif.Contains("<my_sig:5>K07YZ"), "written once, the program wins");

            string record = "<call:4>W1AW<qso_date:8>20261222<time_on:6>120000<band:3>20m<mode:3>SSB"
                          + "<station_callsign:7>4X0TEST<my_sig:3>GMA<my_sig_info:9>DA/BW-001";
            QSO back = new HolyLogParser().ParseRawQSO(record);
            Check.Equal("GMA", back.Sig, "program read back");
            Check.Equal("DA/BW-001", back.SigInfo, "reference read back");
            string extra = HolyLogParser.ExtraAdifFields(record) ?? "";
            Check.False(extra.ToLowerInvariant().Contains("my_sig"), "not kept twice in the carried fields");

            QSO contest = Q("W1AW", "120100");
            contest.STX = "K07YZ";
            Check.True(Services.GenerateAdif(new[] { contest }).Contains("<my_sig:5>K07YZ"), "a contest QSO comes out as before");
        }

        [Test] public static void My_pota_park_survives_import_and_copy()
        {
            long log;
            DataAccess dal = NewLog(out log);
            QSO q = Q("W1AW", "120000");
            q.MyPotaRef = "US-0001";
            dal.InsertBatch(new[] { q });
            QSO imported = dal.GetQSOsForLog(log).Single();
            Check.Equal("US-0001", imported.MyPotaRef, "after an import");

            long other = dal.CreateLog("Other log", "");
            int skipped;
            dal.CopyQsosToLog(new[] { imported }, other, out skipped);
            Check.Equal("US-0001", dal.GetQSOsForLog(other).Single().MyPotaRef, "after a copy");
        }
    }
}
