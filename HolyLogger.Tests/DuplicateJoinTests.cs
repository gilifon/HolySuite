using System.Collections.Generic;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // Two copies of one QSO become one, and nothing they say is lost (4Z1TL, 2026-12-31).
    public static class DuplicateJoinTests
    {
        // THE ANSWERS ARE READ FROM THE SCREEN ONCE, NOT ONCE FOR EVERY GROUP: 10,000 groups, 20,000 rows. And every
        // kind of answer still lands on its own group.
        [Test] public static void The_answers_for_many_groups_are_read_quickly_and_land_on_their_group()
        {
            const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var type = typeof(DuplicatesWindow);
            var rowType = type.GetNestedType("CommentRow", Any);
            var rows = (System.Collections.IList)System.Activator.CreateInstance(typeof(List<>).MakeGenericType(rowType));
            var groups = new List<DupGroup>();
            for (int i = 0; i < 10000; i++)
            {
                int kind = i % 4;                          // 0: the first, 1: both, 2: none ticked, 3: no comment; the second stays
                var a = new QSO { DXCall = "A" + i, Comment = kind == 3 ? "" : "a" + i };
                var b = new QSO { DXCall = "B" + i, Comment = kind == 3 ? "" : "b" + i };
                DupGroup g = DupGroup.Of(new[] { a, b });
                groups.Add(g);
                foreach (QSO q in new[] { a, b })
                {
                    object row = System.Activator.CreateInstance(rowType, true);
                    System.Action<string, object> put = (name, value) =>
                    {
                        var p = rowType.GetProperty(name, Any);
                        if (p != null) p.SetValue(row, value); else rowType.GetField(name, Any).SetValue(row, value);
                    };
                    put("Group", g); put("Qso", q); put("Comment", q.Comment);
                    put("Keep", kind == 1 || kind == 0 && q == a);
                    put("Stays", q == (kind == 3 ? b : a));
                    rows.Add(row);
                }
            }
            object window = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
            type.GetField("_commentGroups", Any).SetValue(window, groups);
            type.GetField("_commentRows", Any).SetValue(window, rows);

            var clock = System.Diagnostics.Stopwatch.StartNew();
            Check.True((bool)type.GetMethod("HarvestComments", Any).Invoke(window, null), "there is something to remove");
            long ms = clock.ElapsedMilliseconds;

            for (int i = 0; i < groups.Count; i++)
            {
                DupGroup g = groups[i];
                int kind = i % 4;
                Check.Equal(kind == 0 ? "a" + i : kind == 1 ? "a" + i + " / b" + i : null, g.ChosenComment, "comment of " + i);
                Check.Equal(kind == 2, g.Skipped, "skipped " + i);
                Check.Equal((kind == 3 ? "B" : "A") + i, g.Members[0].DXCall, "stays in " + i);
            }
            System.Console.WriteLine("  10,000 groups: " + ms + " ms");
            Check.True(ms < 500, "10,000 groups took " + ms + " ms");
        }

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

            first.DXLocator = "LO43"; full.DXLocator = "KM72";
            g = DuplicateScan.Find(new List<QSO> { first, full }).Single();
            Check.Equal("DX locator", string.Join(",", g.Differ.Select(f => f.Name)), "asked");
            Check.True(g.NeedsChoice, "a choice");
            g.KeepThis(first);
            Check.Equal("1|2", g.Keep.id + "|" + g.Extras.Single().id, "his choice");
        }

        // The colours in the window (4Z1TL, 2027-01-01): "first value | second value" and the mark of each.
        [Test] public static void A_detail_only_one_of_them_has_is_green_and_a_real_difference_is_yellow()
        {
            DuplicateJoin.Field f = DuplicateJoin.Fields.First(x => x.Name == "DX locator");
            foreach (string s in new[] { "LO43||green|", "|LO43||green", "LO43|LO44|yellow|yellow", "LO43|LO43ab||green", "LO43|lo43||", "||| " })
            {
                string[] p = s.Split('|');
                var both = new List<QSO> { Q(), Q() };
                both[0].DXLocator = p[0]; both[1].DXLocator = p[1];
                string joined = DuplicateJoin.Joined(f, both);
                for (int i = 0; i < 2; i++)
                    Check.Equal(p[2 + i].Trim(), DuplicatesWindow.MarkOf(p[i], new[] { p[0], p[1] }, joined), s + " no. " + i);
            }
        }

        // Edit on a duplicate shows both QSOs; on a row of another problem it opens the one QSO.
        [Test] public static void Edit_shows_both_only_when_the_row_is_about_the_duplicate()
        {
            var g = new DupGroup();
            var dup = new LogVerifierWindow.Finding { Problem = LogVerifierWindow.DuplicateKind, Group = g };
            var other = new LogVerifierWindow.Finding { Problem = "Wrong band" };
            Check.True(LogVerifierWindow.DuplicateToShow(new[] { dup }, null) == g, "all kinds on show, only a duplicate");
            Check.True(LogVerifierWindow.DuplicateToShow(new[] { dup, other }, LogVerifierWindow.DuplicateKind) == g, "the duplicates on show");
            Check.True(LogVerifierWindow.DuplicateToShow(new[] { dup, other }, null) == null, "two problems: the QSO itself");
            Check.True(LogVerifierWindow.DuplicateToShow(new[] { dup, other }, "Wrong band") == null, "another kind on show");
            Check.True(LogVerifierWindow.DuplicateToShow(new[] { other }, null) == null, "not a duplicate");
        }

        // "the one that stays / its copy / what it becomes": country, number, continent, CQ zone. In memory and in the log.
        [Test] public static void The_country_name_and_number_come_from_one_copy()
        {
            var real = DuplicateJoin.NumberOfName;
            var known = new Dictionary<string, int> { { "Israel", 336 }, { "Jordan", 342 }, { "USA", 291 }, { "United States", 291 } };
            try
            {
                int n;
                DuplicateJoin.NumberOfName = (name, day) => known.TryGetValue(name, out n) ? n : 0;
                OneCountry();
            }
            finally { DuplicateJoin.NumberOfName = real; }
        }

        static void OneCountry()
        {
            foreach (string s in new[]
            {
                "Jordan,0,,/Israel,336,AS,20/Jordan,0,,",                          // the mix: the name of one, the number of the other
                ",342,,/Israel,0,AS,20/,342,,",
                "Jordan,342,,/Israel,336,AS,20/Jordan,342,,",
                "Nowhere,0,,/Israel,336,AS,20/Nowhere,0,,",                        // a name nobody knows: nothing is guessed
                "Israel,0,,/Israel,336,AS,20/Israel,336,AS,20",
                "israel,0,,/Israel,0,AS,20/israel,0,AS,20",
                "United States,0,,/USA,291,NA,5/United States,291,NA,5",           // two names of one country
                ",336,,/Israel,0,AS,20/Israel,336,AS,20",
                ",0,,/Israel,336,AS,20/Israel,336,AS,20",
                "Israel,336,AS,20/,0,,/Israel,336,AS,20",
                "Israel,336,,/,0,AS,20/Israel,336,AS,20",
            })
            {
                string[][] p = s.Split('/').Select(x => x.Split(',')).ToArray();
                DataAccess dal = TestDb.New();
                long log = dal.CreateLog("dup", "", "4X0TEST", null); dal.ActiveLogId = log;
                for (int i = 0; i < 2; i++)
                {
                    QSO q = Q("04251" + i);
                    q.Country = p[i][0]; q.DxccCode = int.Parse(p[i][1]); q.Continent = p[i][2]; q.CQZone = p[i][3];
                    dal.Insert(q);
                }
                var qsos = dal.GetQSOsForLog(log).OrderBy(q => q.Time).ToList();
                for (int i = 0; i < 2; i++)     // as they stand, whatever Insert filled in by itself
                {
                    qsos[i].Country = p[i][0]; qsos[i].DxccCode = int.Parse(p[i][1]); qsos[i].Continent = p[i][2]; qsos[i].CQZone = p[i][3];
                    dal.Update(qsos[i]);
                }
                DupGroup g = DuplicateScan.Find(qsos).Single();
                g.KeepThis(qsos[0]);
                dal.JoinDuplicates(g, g.Extras);
                dal.Delete(qsos[1].id);
                foreach (QSO q in new[] { g.Keep, dal.GetQSOsForLog(log).Single() })
                    Check.Equal(string.Join(",", p[2]), string.Join(",", q.Country, q.DxccCode, q.Continent, q.CQZone), s + (q == g.Keep ? " memory" : " log"));
            }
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
