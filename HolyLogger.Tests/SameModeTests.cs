using System.Collections.Generic;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // FT4 AND MFSK/FT4 ARE ONE MODE. The Log Fixer writes the official form (2026-12-31); an old file, another program
    // and the confirmation services still say FT4. Taken for two modes, an import added every such contact again and a
    // full check took its confirmation away.
    public static class SameModeTests
    {
        static QSO Q(string call, string mode, string submode, int confirmed = 0)
        {
            return new QSO
            {
                MyCall = "4X1ZQ", DXCall = call, Date = "20261203", Time = "120000", Band = "20M", Mode = mode, SUBMode = submode,
                Freq = "14.080", RST_RCVD = "-10", RST_SENT = "-12", Comment = "", SRX = "", STX = "", Name = "", LotwQslRcvd = confirmed,
            };
        }

        static DataAccess.LotwConfirmation Conf(string call, string mode, string submode = null)
        {
            return new DataAccess.LotwConfirmation
            {
                Call = call, Band = "20M", Mode = mode, SubMode = submode, QsoDate = "20261203", StationCallsign = "4X1ZQ", QslRDate = "20261204",
            };
        }

        // Every change the Log Fixer can make to a mode leaves the contact the same contact.
        [Test] public static void A_fixed_mode_is_still_the_same_contact()
        {
            foreach (string m in new[] { "FT4", "JS8", "C4FM", "DSTAR", "DMR", "PSK31", "USB", "JT65A", "FT8", "RTTY", "ft4" })
            {
                var f = LogVerifierWindow.CheckMode(Q("K1ABC", m, ""));
                string mode = f == null ? m : f.NewValue, sub = f == null ? "" : f.NewSubmode;
                Check.Equal(QSO.MatchKey(Q("K1ABC", m, "")), QSO.MatchKey(Q("K1ABC", mode, sub)), m + " -> " + mode + "/" + sub);
                Check.True(AdifModes.SameMode(m, "", mode, sub) && AdifModes.SameMode(mode, sub, m, null), m + ", both ways");
            }
        }

        [Test] public static void Other_modes_stay_other_modes()
        {
            foreach (string s in new[] { "FT4|FT8", "CW|SSB", "FT4|DMR", "PSK31|RTTY", "DIGI|FT8" })
            {
                string[] p = s.Split('|');
                Check.True(QSO.MatchKey(Q("K1ABC", p[0], "")) != QSO.MatchKey(Q("K1ABC", p[1], "")), s);
                Check.False(AdifModes.SameMode(p[0], "", p[1], ""), s);
            }
            Check.False(AdifModes.SameMode("MFSK", "JS8", "FT4", ""), "JS8 is not FT4");
            Check.False(AdifModes.SameMode("MFSK", "", "FT4", ""), "MFSK alone does not say FT4");
        }

        [Test] public static void An_old_file_finds_its_fixed_contacts()
        {
            DataAccess dal = TestDb.New();
            long log = dal.CreateLog("Fixed", "");
            dal.ActiveLogId = log;
            dal.InsertBatch(new[] { Q("K1ABC", "MFSK", "FT4"), Q("K2ABC", "DIGITALVOICE", "C4FM"), Q("K3ABC", "FT4", "") });

            int completed, ambiguous;
            List<QSO> added = dal.CompleteExistingQsos(new List<QSO>
            {
                Q("K1ABC", "FT4", ""), Q("K2ABC", "C4FM", ""), Q("K3ABC", "MFSK", "FT4"), Q("K4ABC", "FT4", ""),
            }, log, out completed, out ambiguous);
            Check.Equal("K4ABC", string.Join(",", added.Select(q => q.DXCall)), "only the new contact is new");
        }

        [Test] public static void A_full_check_keeps_the_confirmation_of_a_fixed_contact()
        {
            DataAccess dal = TestDb.New();
            long log = dal.CreateLog("Fixed", "");
            dal.ActiveLogId = log;
            dal.InsertBatch(new[]
            {
                Q("K1ABC", "MFSK", "FT4", 1), Q("K2ABC", "FT4", "", 1), Q("K3ABC", "MFSK", "JS8", 1), Q("K4ABC", "DIGITALVOICE", "C4FM", 1),
                Q("K5ABC", "PSK", "PSK31", 1), Q("K5ABC", "PSK", "", 1), Q("K6ABC", "FT4", "", 0),
            });

            List<DataAccess.LotwConfirmation> unmatched;
            dal.MarkLotwConfirmed(new List<DataAccess.LotwConfirmation>
            {
                Conf("K1ABC", "FT4"), Conf("K2ABC", "FT4"), Conf("K3ABC", "FT4"), Conf("K4ABC", "C4FM"), Conf("K5ABC", "PSK31"), Conf("K6ABC", "MFSK", "FT4"),
            }, true, out unmatched);

            List<QSO> after = dal.GetQSOsForLog(log).ToList();
            foreach (string call in new[] { "K1ABC", "K2ABC", "K4ABC", "K5ABC", "K6ABC" })
                Check.True(after.Where(q => q.DXCall == call).All(q => q.LotwQslRcvd == 1), call + " is confirmed");
            Check.Equal(0, after.Single(q => q.DXCall == "K3ABC").LotwQslRcvd, "an FT4 confirmation is not for a JS8 contact");
            Check.Equal("K3ABC", string.Join(",", unmatched.Select(c => c.Call)), "only that one found no contact");
        }

        [Test] public static void Copying_to_another_log_does_not_add_it_twice()
        {
            DataAccess dal = TestDb.New();
            long from = dal.CreateLog("From", ""), to = dal.CreateLog("To", "");
            dal.ActiveLogId = to;
            dal.InsertBatch(new[] { Q("K1ABC", "MFSK", "FT4"), Q("K2ABC", "FT4", "") });
            dal.ActiveLogId = from;
            dal.InsertBatch(new[] { Q("K1ABC", "FT4", ""), Q("K2ABC", "MFSK", "FT4"), Q("K3ABC", "MFSK", "FT4"), Q("K1ABC", "FT8", "") });

            int skipped;
            Check.Equal(2, dal.CopyWholeLog(from, to, out skipped), "the two the other log does not have");
            Check.Equal(2, skipped, "the two it has");
        }
    }
}
