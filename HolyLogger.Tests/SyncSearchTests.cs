using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Reflection;
using static HolyLogger.Tests.SyncSimulationTests;

namespace HolyLogger.Tests
{
    // THE FAST SEARCH FOR "IS THIS QSO HERE ALREADY?" (2026-12-24) must answer exactly as the slow one did.
    // The slow one is kept here and the two are compared. INDEXED BY holds it to the way it went then,
    // through the whole log: left free, SQLite takes the new index for it too, and the comparison would
    // only be of the new way with itself.
    public static class SyncSearchTests
    {
        const string OldSql =
            "SELECT Id, dx_callsign, date, time, band, mode, my_callsign, submode FROM qso INDEXED BY idx_qso_log_id WHERE log_id = @l AND trim(dx_callsign) = @c COLLATE NOCASE " +
            "AND Id NOT IN (SELECT row_id FROM sync_alias WHERE kind = 'qso') ORDER BY Id";

        static string Ask(DataAccess dal, string sql, long log, string call)
        {
            var ids = new List<string>();
            using (var cmd = new SQLiteCommand(sql, Con(dal)))
            {
                cmd.Parameters.AddWithValue("@l", log);
                cmd.Parameters.AddWithValue("@c", call);
                using (var r = cmd.ExecuteReader())
                    while (r.Read()) ids.Add(string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i => Convert.ToString(r.GetValue(i)))));
            }
            return string.Join("\n", ids);
        }

        static T WithOldSearch<T>(Func<T> f)
        {
            string now = DataAccess.SameQsoSql;
            DataAccess.SameQsoSql = OldSql;
            try { return f(); } finally { DataAccess.SameQsoSql = now; }
        }

        static string Plan(DataAccess dal, string sql)
        {
            var s = new List<string>();
            using (var cmd = new SQLiteCommand("EXPLAIN QUERY PLAN " + sql, Con(dal)))
            {
                cmd.Parameters.AddWithValue("@l", 1); cmd.Parameters.AddWithValue("@c", "X");
                using (var r = cmd.ExecuteReader()) while (r.Read()) s.Add(Convert.ToString(r["detail"]));
            }
            return string.Join(" / ", s);
        }

        // Everything a sync leaves: the rows with their numbers and ids, the joins and the times.
        static List<string> Everything(Pc pc)
        {
            var all = new List<string>();
            foreach (string sql in new[] { "SELECT * FROM logs ORDER BY Id", "SELECT * FROM qso ORDER BY Id",
                                           "SELECT * FROM sync_alias ORDER BY sync_id", "SELECT * FROM sync_row_at ORDER BY sync_id" })
                using (var cmd = new SQLiteCommand(sql, Con(pc.Dal)))
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                        all.Add(sql.Substring(14, 8) + string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i => Convert.ToString(r.GetValue(i)))));
            return all;
        }

        [Test] public static void Fast_search_uses_its_indexes_also_in_a_database_from_before()
        {
            DataAccess dal = TestDb.New();
            Action check = () =>
            {
                string p = Plan(dal, DataAccess.SameQsoSql);
                Check.True(p.Contains("idx_qso_dx_trim") && p.Contains("idx_sync_alias_row") && !p.Contains("SCAN"), p);
            };
            check();
            Check.True(Plan(dal, OldSql).Contains("idx_qso_log_id"), "the old search really goes the old way");
            using (var cmd = new SQLiteCommand("DROP INDEX idx_qso_dx_trim; DROP INDEX idx_sync_alias_row", Con(dal))) cmd.ExecuteNonQuery();
            typeof(DataAccess).GetMethod("UpdateSchema", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(dal, null);   // the next start
            check();
        }

        [Test] public static void Fast_search_answers_as_the_slow_one_whatever_the_callsign_looks_like()
        {
            Pc pc = NewPc("S", 1);
            long second = pc.Dal.CreateLog("Second", "");
            var rnd = new Random(24);
            string[] shapes = { "{0}", " {0}", "{0} ", "  {0}  ", "\t{0}", "{0}/P", "é{0}", "É{0}", "ש{0}", "{0}%", "{0}_", "'{0}", "{0}\0" };
            Func<string> call = () =>
            {
                int k = rnd.Next(40);
                if (k == 0) return ""; if (k == 1) return "   "; if (k == 2) return "12345"; if (k == 3) return "1E5";
                string c = "4X" + rnd.Next(30);
                if (rnd.Next(2) == 0) c = c.ToLowerInvariant();
                return string.Format(shapes[rnd.Next(3) == 0 ? rnd.Next(shapes.Length) : 0], c);
            };
            using (var tx = Con(pc.Dal).BeginTransaction())
            {
                for (int i = 0; i < 6000; i++)
                    Exec(pc, "INSERT INTO qso (my_callsign, band, dx_callsign, date, time, mode, log_id) VALUES ('4X1ZQ', '20M', @0, '20261224', @1, 'CW', @2)",
                         call(), (i % 2400).ToString("0000"), rnd.Next(3) == 0 ? second : pc.Main);
                Exec(pc, "INSERT INTO sync_alias (sync_id, kind, row_id) SELECT 'q' || Id, 'qso', Id FROM qso WHERE Id % 3 = 0");
                Exec(pc, "INSERT INTO sync_alias (sync_id, kind, row_id) SELECT 'r' || Id, 'qso', Id FROM qso WHERE Id % 9 = 0");    // two names for one row
                Exec(pc, "INSERT INTO sync_alias (sync_id, kind, row_id) SELECT 'l' || Id, 'logs', Id FROM qso WHERE Id % 5 = 0");   // another table's row
                tx.Commit();
            }
            int asked = 0, found = 0;
            for (int i = 0; i < 4000; i++)
            {
                string c = call(); if (rnd.Next(4) > 0) c = c.Trim();
                foreach (long log in new[] { pc.Main, second, 999 })
                {
                    string was = Ask(pc.Dal, OldSql, log, c), now = Ask(pc.Dal, DataAccess.SameQsoSql, log, c);
                    if (was != now) Check.Equal(was, now, "callsign [" + c + "] log " + log);
                    asked++; if (was.Length > 0) found++;
                }
            }
            Console.WriteLine("      " + asked + " questions, " + found + " with QSOs in the answer: all the same");
            Check.True(found > 1000, "the questions really found something");
        }

        // The same diary read with the old search and with the new one, into two copies of one computer
        // that already holds part of the QSOs: the two must end the same, down to the row numbers.
        [Test] public static void A_whole_sync_ends_the_same_with_the_old_and_the_new_search()
        {
            for (int seed = 1; seed <= 6; seed++)
            {
                var rnd = new Random(seed);
                Pc a = NewPc("A", 1), old = NewPc("Old", 2), now = NewPc("New", 2);
                var qsos = Enumerable.Range(0, 1200).Select(i => Q("W" + rnd.Next(150))).ToList();
                var here = qsos.Where(q => rnd.Next(2) == 0).ToList();
                here.AddRange(Enumerable.Range(0, 200).Select(i => Q("W" + rnd.Next(150))));
                Add(a, a.Main, qsos);
                Add(a, a.Dal.CreateLog("Trip", ""), qsos.Take(300));
                Add(old, old.Main, here);
                Write(old);
                CopyInto(old, now);
                for (int round = 0; round < 3; round++)
                {
                    WithOldSearch(() => Read(old, a));
                    Read(now, a);
                    var x = Everything(old); var y = Everything(now);
                    Check.Equal(0, x.Except(y).Count() + y.Except(x).Count(), "seed " + seed + " round " + round);
                    Check.Equal(x.Count, y.Count);
                    // the other computer goes on working: some deleted, some changed, some new
                    foreach (long id in Ids(a, "SELECT Id FROM qso ORDER BY Id").Where(i => rnd.Next(12) == 0))
                        Exec(a, rnd.Next(2) == 0 ? "DELETE FROM qso WHERE Id = @0" : "UPDATE qso SET comment = 'again', dx_callsign = dx_callsign || 'A' WHERE Id = @0", id);
                    Add(a, a.Main, Enumerable.Range(0, 100).Select(i => Q("W" + rnd.Next(150))));
                }
                Check.True(TestDb.Scalar(now.Dal, "SELECT count(*) FROM sync_alias WHERE kind = 'qso'") > 300, "QSOs were really joined");
            }
        }

        // All the rows of one computer put into another, with their numbers and ids.
        static void CopyInto(Pc from, Pc to)
        {
            Exec(to, "ATTACH DATABASE @0 AS src", TestDb.FileOf(from.Dal));
            foreach (string t in new[] { "sync_alias", "sync_row_at", "qso", "logs" })
            {
                Exec(to, "DELETE FROM main." + t);
                Exec(to, "INSERT INTO main." + t + " SELECT * FROM src." + t);
            }
            Exec(to, "DELETE FROM sync_journal");
            Exec(to, "DETACH DATABASE src");
        }

        // On a copy of a real log, by hand: HOLY_REALDB = the copy, HOLY_PART = "2/6" (this part of six).
        [Test] public static void Real_log_every_QSO_old_search_against_new()
        {
            string path = Environment.GetEnvironmentVariable("HOLY_REALDB");
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) { Console.WriteLine("      (no HOLY_REALDB given - skipped)"); return; }
            string[] part = (Environment.GetEnvironmentVariable("HOLY_PART") ?? "0/1").Split('/');
            int me = int.Parse(part[0]), of = int.Parse(part[1]);

            Pc a = NewPc("Real", 1);
            Exec(a, "ATTACH DATABASE @0 AS src", path);
            string cols = string.Join(", ", Columns(a, "src").Intersect(Columns(a, "main")).Where(c => c != "sync_id").Select(c => "[" + c + "]"));
            Exec(a, "DELETE FROM main.logs");
            Exec(a, "INSERT INTO main.logs (Id, name) SELECT Id, name FROM src.logs");
            Exec(a, "INSERT INTO main.qso (" + cols + ") SELECT " + cols + " FROM src.qso");
            Exec(a, "DETACH DATABASE src");

            if (me == of - 1)
            {
                // the whole log synced into an empty computer, and again into one that has the same QSOs
                Pc b = NewPc("Same", 2);
                Exec(b, "DELETE FROM logs");
                Exec(b, "ATTACH DATABASE @0 AS src", TestDb.FileOf(a.Dal));
                Exec(b, "INSERT INTO main.logs (Id, name) SELECT Id, name FROM src.logs");
                Exec(b, "INSERT INTO main.qso (" + cols + ") SELECT " + cols + " FROM src.qso WHERE Id % 2 = 0");
                Exec(b, "DETACH DATABASE src");
                Pc old = NewPc("Old", 2);
                Write(b); CopyInto(b, old);
                Pc empty = NewPc("Empty", 3);
                var w = System.Diagnostics.Stopwatch.StartNew();
                Read(empty, a); long tEmpty = w.ElapsedMilliseconds; w.Restart();
                Read(b, a); long tNew = w.ElapsedMilliseconds; w.Restart();
                WithOldSearch(() => Read(old, a)); long tOld = w.ElapsedMilliseconds;
                var x = Everything(old); var y = Everything(b);
                Console.WriteLine("      whole log: into an empty computer " + tEmpty / 1000.0 + " s; into one with half of it: new " + tNew / 1000.0 + " s, old " + tOld / 1000.0
                                  + " s; rows compared " + x.Count + ", joined " + TestDb.Scalar(b.Dal, "SELECT count(*) FROM sync_alias"));
                Check.Equal(0, x.Except(y).Count() + y.Except(x).Count(), "old and new end the same");
                Check.Equal(TestDb.Scalar(a.Dal, "SELECT count(*) FROM qso"), TestDb.Scalar(empty.Dal, "SELECT count(*) FROM qso"), "every QSO arrived");
                return;
            }
            Exec(a, "INSERT INTO sync_alias (sync_id, kind, row_id) SELECT 'q' || Id, 'qso', Id FROM qso WHERE Id % 4 = 0");
            int n = 0;
            foreach (long id in Ids(a, "SELECT Id FROM qso ORDER BY Id").Where((id, i) => i % (of - 1) == me))
            {
                string call; long log;
                using (var cmd = new SQLiteCommand("SELECT dx_callsign, log_id FROM qso WHERE Id = " + id, Con(a.Dal)))
                using (var r = cmd.ExecuteReader()) { r.Read(); call = r.GetString(0).Trim(); log = r.GetInt64(1); }
                string was = Ask(a.Dal, OldSql, log, call), now = Ask(a.Dal, DataAccess.SameQsoSql, log, call);
                if (was != now) Check.Equal(was, now, "QSO " + id);
                n++;
            }
            Console.WriteLine("      part " + me + ": " + n + " real QSOs asked, all the same");
        }

        // How long a big log takes to arrive in a full-size database, by hand: HOLY_SPEEDDB = a copy that may
        // be written to; HOLY_OLD = 1 for the old search. The time of each 1,000 QSOs is told.
        [Test] public static void Real_database_speed_of_a_big_log_arriving()
        {
            string path = Environment.GetEnvironmentVariable("HOLY_SPEEDDB");
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) { Console.WriteLine("      (no HOLY_SPEEDDB given - skipped)"); return; }
            DataAccess dal = TestDb.OpenCopy(path);
            bool old = Environment.GetEnvironmentVariable("HOLY_OLD") == "1";
            Pc a = NewPc("Sender", 1);
            long big = a.Dal.CreateLog("Arriving", "");
            var rnd = new Random(5);
            Add(a, big, Enumerable.Range(0, 8000).Select(i => Q("W" + rnd.Next(4000), "a comment of an ordinary length, name and place")));
            Write(a);
            string machine = null;
            var lines = File.ReadAllLines(a.Diary).Select(l => SyncDiary.ParseLine(l, a.File, ref machine, dal)).Where(l => l != null).ToList();
            Func<int> run = () =>
            {
                var times = new List<string>();
                var w = System.Diagnostics.Stopwatch.StartNew();
                long worst = 0;
                for (int i = 0; i < lines.Count; i += 25)
                {
                    var b = System.Diagnostics.Stopwatch.StartNew();
                    dal.ApplySyncLines(lines.Skip(i).Take(25).ToList(), "A", false);
                    worst = Math.Max(worst, b.ElapsedMilliseconds);
                    if ((i + 25) % 1000 == 0) { times.Add((w.ElapsedMilliseconds / 1000.0).ToString("0.0")); w.Restart(); }
                }
                Console.WriteLine("      " + (old ? "OLD" : "NEW") + " seconds per 1,000: " + string.Join("  ", times) + "; longest step of 25: " + worst + " ms");
                return 0;
            };
            if (old) WithOldSearch(run); else run();
        }

        static List<string> Columns(Pc pc, string db)
        {
            var l = new List<string>();
            using (var cmd = new SQLiteCommand("PRAGMA " + db + ".table_info(qso)", Con(pc.Dal)))
            using (var r = cmd.ExecuteReader()) while (r.Read()) l.Add(r.GetString(1));
            return l;
        }

        // The window's thread must not read the database for the profile check (it waited there every minute).
        [Test] public static void The_profile_check_reads_the_database_before_going_to_the_window()
        {
            string src = Environment.GetEnvironmentVariable("HOLY_SRC");
            if (string.IsNullOrEmpty(src)) { Console.WriteLine("      (no HOLY_SRC - skipped)"); return; }
            string s = File.ReadAllText(Path.Combine(src, "ProfileManager.cs"));
            int i = s.IndexOf("internal static string SyncKitMark("), j = s.IndexOf("\n        }", i);
            Check.True(i > 0 && !s.Substring(i, j - i).Contains("DataAccess"), "SyncKitMark is handed the accounts");
            Check.False(File.ReadAllText(Path.Combine(src, "ProfileSync.cs")).Contains("OnUi(() => DataAccess"), "nor through OnUi");
        }
    }
}
