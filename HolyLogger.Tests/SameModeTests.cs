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

        static string Pairs(params QSO[] log)
        {
            for (int i = 0; i < log.Length; i++) log[i].id = i + 1;
            return string.Join("/", DuplicateScan.Find(log).Select(g => string.Join(",", g.Members.Select(q => q.id).OrderBy(i => i))));
        }

        // PSK31 and PSK63 in the same minute are two contacts (4Z1TL, 2027-01-01). No submode is not another submode.
        [Test] public static void Another_submode_is_another_contact()
        {
            Check.Equal("", Pairs(Q("K1ABC", "PSK", "PSK31"), Q("K1ABC", "PSK", "PSK63")), "PSK31 and PSK63");
            Check.Equal("", Pairs(Q("K1ABC", "PSK31", ""), Q("K1ABC", "PSK", "QPSK125")), "written the old way");
            Check.Equal("1,2", Pairs(Q("K1ABC", "PSK31", ""), Q("K1ABC", "PSK", "psk31")), "the same submode");
            Check.Equal("1,2", Pairs(Q("K1ABC", "PSK", ""), Q("K1ABC", "PSK", "PSK63")), "one does not say it");
            Check.Equal("1,2", Pairs(Q("K1ABC", "PSK", "PSK"), Q("K1ABC", "PSK", "PSK63")), "one only repeats the mode");
            Check.Equal("1,4", Pairs(Q("K1ABC", "PSK", "PSK31"), Q("K1ABC", "PSK", "PSK63"), Q("K1ABC", "PSK", ""), Q("K1ABC", "PSK", "PSK31")), "only the real pair");
        }

        static string Rec(string submode)
        {
            return "<CALL:5>K1ABC<QSO_DATE:8>20261203<TIME_ON:6>120000<BAND:3>20M<MODE:3>PSK<STATION_CALLSIGN:5>4X1ZQ"
                 + (submode == "" ? "" : "<SUBMODE:" + submode.Length + ">" + submode) + "<COMMENT:1>" + (submode == "" ? "x" : submode.Substring(3, 1)) + "<EOR>\n";
        }

        static List<QSO> Read(params string[] submodes)
        {
            var p = new HolyLogParser("<EOH>\n" + string.Concat(submodes.Select(Rec)), HolyLogParser.Operator.Israeli, false, true);
            p.Parse();
            return p.GetRawQSO();
        }

        static string Subs(IEnumerable<QSO> qsos) { return string.Join(",", qsos.Select(q => q.SUBMode).OrderBy(s => s)); }

        [Test] public static void Import_and_copy_keep_the_contact_of_each_submode()
        {
            Check.Equal("PSK31,PSK63", Subs(Read("PSK31", "PSK63", "PSK31", "")), "one for each submode in the file");

            DataAccess dal = TestDb.New();
            long log = dal.CreateLog("A", ""), other = dal.CreateLog("B", "");
            dal.ActiveLogId = log;
            dal.InsertBatch(Read("PSK31"));
            int done, unclear, skipped;
            Check.Equal("PSK63", Subs(dal.CompleteExistingQsos(Read("PSK31", "PSK63"), log, out done, out unclear)), "only the other submode is new");
            Check.Equal("", Subs(dal.CompleteExistingQsos(Read(""), log, out done, out unclear)), "a file without submodes doubles nothing");

            dal.ActiveLogId = other;
            dal.InsertBatch(Read("PSK63"));
            Check.Equal(1, dal.CopyWholeLog(log, other, out skipped), "PSK31 is copied beside PSK63");
            Check.Equal(0, dal.CopyWholeLog(log, other, out skipped), "and not twice");
        }

        [Test] public static void Two_computers_keep_the_contact_of_each_submode()
        {
            var a = SyncSimulationTests.NewPc("A", 1);
            var b = SyncSimulationTests.NewPc("B", 2);
            a.Dal.Insert(Q("K1ABC", "PSK", "PSK31"));
            b.Dal.Insert(Q("K1ABC", "PSK", "PSK63"));
            b.Dal.Insert(Q("K1ABC", "PSK", "PSK31"));
            SyncSimulationTests.SettleAll(a, b);
            foreach (var pc in new[] { a, b })
                Check.Equal(101L, TestDb.Scalar(pc.Dal, "SELECT sum(submode = 'PSK31') + 100 * sum(submode = 'PSK63') FROM qso"), pc.Name);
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
