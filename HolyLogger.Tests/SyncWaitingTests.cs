using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using static HolyLogger.Tests.SyncSimulationTests;

namespace HolyLogger.Tests
{
    // QSOs WHOSE LOG IS NOT ON THIS COMPUTER (2026-12-26). A friend's second computer kept 104,289 of them
    // and tried every one again at every read, every minute, for a month. They must wait at no cost, never
    // be lost, never be there twice, and go into their log when it arrives.
    public static class SyncWaitingTests
    {
        // One minute of reading in which nothing new came: how many lines were tried.
        static int TriedIn(Pc me, Pc other)
        {
            int tried = 0;
            SyncDiary.TakeReadyWaiting(me.Dal, other.File, me.File, (lines, who, win) =>
            {
                tried += lines.Count;
                return me.Dal.ApplySyncLines(lines, who, win);
            });
            return tried;
        }

        static int Qsos(Pc pc) { return (int)TestDb.Scalar(pc.Dal, "SELECT count(*) FROM qso"); }

        // A has a log with n QSOs. Its diary without the log's own line; that line is given back.
        static string DiaryWithoutTheLog(Pc a, string name, int n)
        {
            long log = a.Dal.CreateLog(name, "");
            Add(a, log, Enumerable.Range(0, n).Select(i => Q("W" + i + "TT")));
            Write(a);
            var lines = File.ReadAllLines(a.Diary).Where(l => l.Length > 0).ToList();
            string its = lines.Single(l => l.Contains("\"what\":\"log\"") && l.Contains("\"" + name + "\""));
            File.WriteAllText(a.Diary, string.Join("\n", lines.Where(l => l != its)) + "\n");
            return its;
        }

        static void AsAnOlderVersionKeptThem(Pc pc)
        {
            Exec(pc, "UPDATE sync_waiting SET log_sync = NULL, row_sync = NULL, at_utc = NULL");
        }

        [Test] public static void Waiting_QSOs_are_not_tried_again_until_their_log_is_here()
        {
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            string log = DiaryWithoutTheLog(a, "Big", 3000);
            Read(b, a);
            Check.Equal(3000, Waiting(b), "all wait");
            for (int i = 0; i < 5; i++) Check.Equal(0, TriedIn(b, a), "none is tried while its log is not here");

            Add(a, a.Main, new[] { Q("4Z1NEW") });
            Check.True(Read(b, a) >= 1, "a new QSO still comes in");
            Check.Equal(3000, Waiting(b), "and the others still wait");

            File.AppendAllText(a.Diary, log + "\n");
            Read(b, a);   // the log
            Read(b, a);   // its QSOs
            Check.Equal(0, Waiting(b), "nothing waits any more");
            Check.Equal(0, Differences(a, b), "B holds all that A holds");
        }

        [Test] public static void Waiting_QSOs_go_into_a_log_of_the_same_name_here()
        {
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            string log = DiaryWithoutTheLog(a, "Shared", 60);
            Read(b, a);
            b.Dal.CreateLog("Shared", "");
            Check.Equal(0, TriedIn(b, a), "the name alone is not known to be that log yet");
            File.AppendAllText(a.Diary, log + "\n");
            Read(b, a); Read(b, a);
            Check.Equal(0, Waiting(b), "joined by the name, all came in");
            Check.Equal(0, Differences(a, b), "the same on both");
        }

        [Test] public static void Waiting_QSOs_kept_by_an_older_version_are_all_taken_over()
        {
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            string log = DiaryWithoutTheLog(a, "Big", 1200);
            Read(b, a);
            AsAnOlderVersionKeptThem(b);
            // an older version could keep the same line twice
            Exec(b, "INSERT INTO sync_waiting (diary, line) SELECT diary, line FROM sync_waiting LIMIT 300");
            Check.Equal(1500, Waiting(b), "as the older version left them");
            Check.Equal(0, TriedIn(b, a), "none is tried");
            Check.Equal(1200, Waiting(b), "each is kept once");
            Check.Equal(0, (int)TestDb.Scalar(b.Dal, "SELECT count(*) FROM sync_waiting WHERE log_sync IS NULL"), "all say their log");
            File.AppendAllText(a.Diary, log + "\n");
            Read(b, a); Read(b, a);
            Check.Equal(0, Differences(a, b), "nothing was lost");
        }

        [Test] public static void Waiting_QSOs_are_not_doubled_when_the_diary_is_read_again_from_its_start()
        {
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            DiaryWithoutTheLog(a, "Big", 500);
            for (int i = 0; i < 4; i++) { b.Offset.Clear(); Read(b, a); }
            Check.Equal(500, Waiting(b), "each waits once");
        }

        [Test] public static void Waiting_QSOs_that_name_no_log_harm_nothing()
        {
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            Add(a, a.Main, Enumerable.Range(0, 20).Select(i => Q("N" + i + "LL")));
            Write(a);
            File.WriteAllText(a.Diary, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(a.Diary), "\"log\":\"[^\"]*\",?", ""));
            Read(b, a);
            Check.Equal(20, Waiting(b), "kept");
            Check.Equal(0, TriedIn(b, a), "never tried");
        }

        // The newest state wins when they come in at last: a QSO changed or deleted while it waited.
        [Test] public static void Waiting_QSOs_changed_or_deleted_meanwhile_come_in_as_they_are_now()
        {
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            string log = DiaryWithoutTheLog(a, "Big", 30);
            Read(b, a);
            List<long> ids = Ids(a, "SELECT Id FROM qso ORDER BY Id");
            System.Threading.Thread.Sleep(5);
            Exec(a, "UPDATE qso SET comment = 'newer' WHERE Id = @0", ids[0]);
            a.Dal.Delete((int)ids[1]);
            Read(b, a);
            File.AppendAllText(a.Diary, log + "\n");
            Read(b, a); Read(b, a);
            Check.Equal(29, Qsos(b), "the deleted one stays away");
            Check.Equal(0, Differences(a, b), "the changed one is the new one");
        }

        [Test] public static void Closing_while_waiting_QSOs_come_in_loses_none()
        {
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            string log = DiaryWithoutTheLog(a, "Big", 2500);
            Read(b, a);
            File.AppendAllText(a.Diary, log + "\n");
            Read(b, a);
            for (int stopAt = 1; stopAt <= 3; stopAt++)
            {
                int n = 0;
                try
                {
                    SyncDiary.TakeReadyWaiting(b.Dal, a.File, b.File, (lines, who, win) =>
                    {
                        bool last = ++n == stopAt;
                        return b.Dal.ApplySyncLines(lines, who, win, () => last);
                    });
                }
                catch (OperationCanceledException) { }
                Check.Equal(2500, Qsos(b) + Waiting(b), "every QSO is in the log or still waits");
            }
            Read(b, a);
            Check.Equal(0, Waiting(b), "all in");
            Check.Equal(0, Differences(a, b), "the same");
        }

        // As many as the friend has, kept by the version he runs.
        [Test] public static void A_hundred_thousand_waiting_QSOs_cost_nothing_each_minute()
        {
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            DiaryWithoutTheLog(a, "Big", 1);
            string one = File.ReadAllLines(a.Diary).Last(l => l.Contains("\"what\":\"qso\""));
            string id = (string)Newtonsoft.Json.Linq.JObject.Parse(one)["id"];
            Exec(b, "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 104289) " +
                    "INSERT INTO sync_waiting (diary, line) SELECT @0, replace(@1, @2, 'x' || i) FROM n", a.File, one, id);
            int rest = SyncDiary.BatchPace.RestMs;
            SyncDiary.BatchPace.RestMs = 0;
            try
            {
                var w = Stopwatch.StartNew();
                Check.Equal(0, TriedIn(b, a), "none tried");
                long first = w.ElapsedMilliseconds;
                w.Restart();
                for (int i = 0; i < 10; i++) Check.Equal(0, TriedIn(b, a), "none tried");
                long each = w.ElapsedMilliseconds / 10;
                Console.WriteLine("      once after the update: " + first + " ms; then each minute: " + each + " ms");
                Check.Equal(104289, Waiting(b), "none lost");
                Check.True(each < 200, "each minute costs nothing (" + each + " ms)");
            }
            finally { SyncDiary.BatchPace.RestMs = rest; }
        }
    }
}
