using System.Collections.Generic;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // Two copies of one QSO become one, and nothing they say is lost (4Z1TL, 2026-12-31).
    public static class DuplicateJoinTests
    {
        static QSO Q(string time = "042514")
        {
            return new QSO { MyCall = "4X0TEST", DXCall = "RA4HL", Date = "20120216", Time = time, Band = "20M", Mode = "PSK", Freq = "14.070", Country = "European Russia" };
        }

        static string One(string field, string a, string b)
        {
            return DuplicateJoin.One(DuplicateJoin.Fields.First(f => f.Name == field), a, b);
        }

        [Test] public static void The_one_that_says_more_wins_and_only_a_real_difference_is_asked()
        {
            Check.Equal("14.07015", One("Frequency", "14.07", "14.07015"), "rounded");
            Check.Equal("14.070", One("Frequency", "14.070", "14.07"), "the same number");
            Check.Equal(null, One("Frequency", "14.070", "14.080"), "another frequency");
            Check.Equal("LO43ab", One("DX locator", "LO43", "lo43ab").Replace("lo", "LO"), "a longer locator");
            Check.Equal(null, One("DX locator", "LO43", "LO44"), "another locator");
            Check.Equal("599", One("RST sent", "", "599"), "empty");
            Check.Equal(null, One("RST sent", "59", "599"), "RST is never the same said shorter");
        }

        [Test] public static void The_fuller_one_stays_and_different_details_are_asked_about()
        {
            QSO first = Q("042500"), full = Q("042514");
            first.id = 1; full.id = 2; full.RST_SENT = "599"; full.Name = "Igor";
            DupGroup g = DuplicateScan.Find(new List<QSO> { first, full }).Single();
            Check.Equal(2, g.Keep.id, "the one with more details");
            Check.False(g.NeedsChoice, "nothing to choose");

            first.SUBMode = "PSK31"; full.SUBMode = "QPSK31";
            g = DuplicateScan.Find(new List<QSO> { first, full }).Single();
            Check.Equal("Submode", string.Join(",", g.Differ.Select(f => f.Name)), "asked");
            Check.True(g.NeedsChoice, "a choice");
            g.KeepThis(first);
            Check.Equal("1|2", g.Keep.id + "|" + g.Extras.Single().id, "his choice");
        }

        [Test] public static void Everything_only_the_copy_has_is_in_the_log_after_it()
        {
            DataAccess dal = TestDb.New();
            long log = dal.CreateLog("dup", "", "4X0TEST", null); dal.ActiveLogId = log;
            QSO a = Q("042500"), b = Q("042514");
            a.RST_SENT = "599"; a.RST_RCVD = "579"; a.Name = "Igor"; a.DXLocator = "LO43";
            b.Comment = "from mixw"; b.DXLocator = "LO43ab"; b.State = "SA";
            dal.Insert(a); dal.Insert(b);
            List<QSO> all = dal.GetQSOsForLog(log).ToList();
            QSO copy = all.Single(q => q.Time == "042514");
            dal.SetPaperQslConfirmed(copy.id, true); copy.PaperQslRcvd = 1;
            using (var cmd = new System.Data.SQLite.SQLiteCommand("UPDATE qso SET lotw_qsl_rcvd = 1, lotw_qsl_rdate = '20130101', lotw_status = 1, extra_adif = '<rig:4>K3 S', qsl_via = 'R4A' WHERE Id = " + copy.id
                + "; UPDATE qso SET credit_granted = CASE WHEN Id = " + copy.id + " THEN 'WAZ' ELSE 'DXCC' END", SyncSimulationTests.Con(dal)))
                cmd.ExecuteNonQuery();

            DupGroup g = DuplicateScan.Find(dal.GetQSOsForLog(log)).Single();
            g.KeepThis(g.Members.Single(q => q.Time == "042500"));
            Check.False(g.NeedsChoice, "only additions");
            dal.JoinDuplicates(g, g.Extras);
            foreach (QSO q in g.Extras) dal.Delete(q.id);

            QSO now = dal.GetQSOsForLog(log).Single();
            dal.FillCarriedAdif(new List<QSO> { now });
            foreach (QSO q in new[] { now, g.Keep })
            {
                string who = q == now ? "log: " : "memory: ";
                Check.Equal("599 579 Igor LO43ab R4A SA", string.Join(" ", q.RST_SENT, q.RST_RCVD, q.Name, q.DXLocator, q.QslVia, q.State), who + "details");
                Check.Equal("from mixw", q.Comment, who + "comment");
                Check.Equal("DXCC,WAZ", q.CreditGranted, who + "credits");
                Check.Equal("1 1 20130101 1", string.Join(" ", q.PaperQslRcvd, q.LotwQslRcvd, q.LotwQslRDate, q.LotwStatus), who + "confirmations");
            }
            Check.True((now.ExtraAdif ?? "").Contains("K3 S"), "the carried ADIF");
        }

        // The logged QSO still waits for its upload (0), the fuller imported copy is "not sent" (2). The copy stays, and
        // the contact must still be uploaded. Every pair, for every service, in the log and in memory alike.
        [Test] public static void A_waiting_upload_is_not_lost_with_the_copy()
        {
            foreach (string s in new[] { "0 0 0", "0 1 1", "0 2 0", "1 0 1", "1 1 1", "1 2 1", "2 0 0", "2 1 1", "2 2 2", "2 2 0 0", "2 0 1 1", "2 1 0 1" })
            {
                int[] n = s.Split(' ').Select(int.Parse).ToArray();      // the one that stays, its copies, what it must become
                DataAccess dal = TestDb.New();
                long log = dal.CreateLog("dup", "", "4X0TEST", null); dal.ActiveLogId = log;
                for (int i = 0; i < n.Length - 1; i++) dal.Insert(Q("04251" + i));
                for (int i = 0; i < n.Length - 1; i++)
                    using (var cmd = new System.Data.SQLite.SQLiteCommand("UPDATE qso SET lotw_status = @s, eqsl_status = @s, qrz_status = @s, clublog_status = @s WHERE time = '04251" + i + "'", SyncSimulationTests.Con(dal)))
                    {
                        cmd.Parameters.AddWithValue("@s", n[i]);
                        cmd.ExecuteNonQuery();
                    }

                DupGroup g = DuplicateScan.Find(dal.GetQSOsForLog(log)).Single();
                g.KeepThis(g.Members.Single(q => q.Time == "042510"));
                dal.JoinDuplicates(g, g.Extras.OrderBy(q => q.Time).ToList());
                foreach (QSO q in g.Extras) dal.Delete(q.id);

                int want = n[n.Length - 1];
                foreach (QSO q in new[] { dal.GetQSOsForLog(log).Single(), g.Keep })
                    Check.Equal(string.Join(" ", want, want, want, want), string.Join(" ", q.LotwStatus, q.EqslStatus, q.QrzStatus, q.ClublogStatus), s + (q == g.Keep ? ", memory" : ", log"));
            }
        }
    }
}
