using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // THE DATABASE, ON A THROWAWAY FILE. Every test here makes its own new database with TestDb.New().
    public static class DatabaseTests
    {
        static QSO Q(string call, string time, string date = "20261203", string band = "20M", string mode = "CW")
        {
            return new QSO
            {
                MyCall = "4X0TEST", DXCall = call, Date = date, Time = time, Band = band, Mode = mode,
                Freq = "14.025", RST_RCVD = "599", RST_SENT = "599",
                // The entry form hands over its text boxes, and an empty box is "" and never null.
                Comment = "", SRX = "", STX = "", Name = ""
            };
        }

        // Many contacts, saved the way the program saves one (DataAccess.Insert), as one job.
        static void InsertAll(DataAccess dal, IEnumerable<QSO> qsos)
        {
            dal.RunInTransaction(() => { foreach (QSO q in qsos) dal.Insert(q); });
        }

        static DataAccess NewLog(out long logId)
        {
            DataAccess dal = TestDb.New();
            logId = dal.CreateLog("Test log", "");
            dal.ActiveLogId = logId;
            return dal;
        }

        // QSO/Hour on the status bar: the last 60 minutes, over midnight, by the QSO's own time.
        [Test] public static void Qso_per_hour_counts_the_last_60_minutes_only()
        {
            long logId;
            DataAccess dal = NewLog(out logId);
            var now = new DateTime(2026, 12, 4, 0, 20, 0, DateTimeKind.Utc);
            Func<int> rate = () => dal.GetQsoCountBetween(logId, now.AddMinutes(-60), now);
            Check.Equal(0, rate(), "an empty log");

            InsertAll(dal, new[]
            {
                Q("K1OLD", "232000", "20261203"),    // exactly 60 minutes ago: out
                Q("K1IN", "232001", "20261203"),     // just inside, before midnight
                Q("K1SHORT", "0010", "20261204"),    // a time without seconds
                Q("K1NOW", "002000", "20261204"),    // this second
                Q("K1AHEAD", "002100", "20261204"),  // not made yet
                Q("K1YEAR", "001000", "20251204"),   // same hour, a year ago
            });
            Check.Equal(3, rate(), "the last 60 minutes");

            // The graph: read from the log, and its right end is that same number.
            var times = dal.GetQsoTimesBetween(logId, now.AddHours(-25), now);
            Check.Equal(4, times.Count, "the four of today and yesterday, not the one ahead");
            int[] rates = QsoRateGraph.Rates(times, now);
            Check.Equal(QsoRateGraph.Minutes + 1, rates.Length, "a point for every minute");
            Check.Equal(3, rates[QsoRateGraph.Minutes], "the graph ends at the number on the status bar");
            Check.Equal(3, rates[QsoRateGraph.Minutes - 1], "a minute ago: K1OLD still in, K1NOW not yet");
            Check.Equal(0, rates[0], "nothing 24 hours ago");
            Check.Equal(100, QsoRateGraph.TopOfScale(rates), "the scale stands at 100");
            Check.Equal(130, QsoRateGraph.TopOfScale(QsoRateGraph.Rates(Enumerable.Repeat(now, 130), now)), "and follows a better hour");

            dal.Delete(dal.GetQSOsForLog(logId).First(q => q.DXCall == "K1NOW").id);
            Check.Equal(2, rate(), "after a QSO is deleted");

            now = now.AddMinutes(60);
            Check.Equal(1, rate(), "an hour later only the one that was ahead is left");
        }

        // The same loop Tools > Remove Duplicates runs (MainWindow.xaml.cs): blocks of 500, each block
        // one transaction. Kept the same shape on purpose, so this checks what the button does.
        static int DeleteInBlocks(DataAccess dal, List<QSO> toDelete, int block = 500)
        {
            int removed = 0;
            for (int from = 0; from < toDelete.Count; from += block)
            {
                int first = from, last = Math.Min(from + block, toDelete.Count);
                int removedHere = 0;
                dal.RunInTransaction(() =>
                {
                    for (int i = first; i < last; i++) { dal.Delete(toDelete[i].id); removedHere++; }
                });
                removed += removedHere;
            }
            return removed;
        }

        [Test] public static void The_test_database_is_a_temporary_file_and_not_the_operators_log()
        {
            DataAccess dal = TestDb.New();
            string file = TestDb.FileOf(dal);
            Check.True(file.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase), "in the temp folder: " + file);
            Check.False(file.EndsWith("logDB.db", StringComparison.OrdinalIgnoreCase), "is named logDB.db");
            Check.False(HolyLogger.Log.FilePath.IndexOf("4Z1KD", StringComparison.OrdinalIgnoreCase) >= 0,
                "the program's log file is the operator's own: " + HolyLogger.Log.FilePath);
        }

        [Test] public static void A_new_database_has_no_logs_and_no_contacts()
        {
            DataAccess dal = TestDb.New();
            Check.Equal(0, dal.GetLogCount(), "logs");
            Check.Equal(0L, dal.CountAllQsos(), "contacts");
        }

        [Test] public static void A_contact_that_is_saved_can_be_read_back()
        {
            long log;
            DataAccess dal = NewLog(out log);
            QSO saved = dal.Insert(Q("W1AW", "123456"));

            Check.True(saved != null && saved.id > 0, "the saved contact has an id");
            Check.Equal(1, dal.GetQsoCountForLog(log), "contacts in the log");

            QSO read = dal.GetQSOsForLog(log).Single();
            Check.Equal("W1AW", read.DXCall);
            Check.Equal("20M", read.Band);
            Check.Equal("CW", read.Mode);
            Check.Equal(QSO.MatchKey(Q("W1AW", "123456")), QSO.MatchKey(read), "same contact after the round trip");
        }

        // A CONTACT SENT BY ANOTHER PROGRAM (WSJT-X and the like, over UDP). It carries only what that
        // program knows - no name, no comment, no exchange - and it is read by the same parser and
        // saved by the same Insert the program uses for it.
        [Test] public static void A_contact_sent_by_another_program_is_saved_and_read_back()
        {
            long log;
            DataAccess dal = NewLog(out log);

            string record = "<call:4>W1AW<gridsquare:4>FN31<mode:3>FT8<rst_sent:3>-10<rst_rcvd:3>-12"
                          + "<qso_date:8>20261203<time_on:6>123400<band:3>20m<freq:9>14.074000"
                          + "<station_callsign:7>4X0TEST";
            QSO qso = new HolyLogParser().ParseRawQSO(record);
            Check.True(qso != null, "the record was read");

            // What MainWindow.Udp.cs fills in from the form before saving; the boxes are empty here.
            if (string.IsNullOrWhiteSpace(qso.MyCall)) qso.MyCall = "4X0TEST";
            if (string.IsNullOrWhiteSpace(qso.Operator)) qso.Operator = "";
            if (string.IsNullOrWhiteSpace(qso.Comment)) qso.Comment = "";
            if (string.IsNullOrWhiteSpace(qso.STX)) qso.STX = "";
            qso.Band = HolyLogParser.convertFreqToBand(qso.Freq);

            QSO saved = dal.Insert(qso);
            Check.True(saved != null && saved.id > 0, "the saved contact has an id");
            Check.Equal("W1AW", saved.DXCall);
            Check.Equal("20M", saved.Band);
            Check.Equal(1, dal.GetQsoCountForLog(log), "contacts in the log");
        }

        [Test] public static void Contacts_go_to_the_open_log_only()
        {
            long a;
            DataAccess dal = NewLog(out a);
            long b = dal.CreateLog("Second log", "");

            dal.Insert(Q("W1AW", "1200"));
            dal.ActiveLogId = b;
            dal.Insert(Q("K1ABC", "1201"));
            dal.Insert(Q("K1ABD", "1202"));

            Check.Equal(1, dal.GetQsoCountForLog(a), "first log");
            Check.Equal(2, dal.GetQsoCountForLog(b), "second log");
        }

        [Test] public static void Deleting_a_contact_removes_it_and_its_fix_history()
        {
            long log;
            DataAccess dal = NewLog(out log);
            QSO keep = dal.Insert(Q("W1AW", "1200"));
            QSO gone = dal.Insert(Q("K1ABC", "1201"));

            dal.SaveFixHistory(new[]
            {
                new FixNote { QsoId = gone.id, When = "20261203 1200", Field = "Country", Was = "USA", Now = "United States" },
                new FixNote { QsoId = keep.id, When = "20261203 1200", Field = "Country", Was = "USA", Now = "United States" }
            });
            Check.Equal(2L, TestDb.Scalar(dal, "SELECT count(*) FROM qso_fix"), "fix notes before");

            dal.Delete(gone.id);

            Check.Equal(1, dal.GetQsoCountForLog(log), "contacts left");
            Check.Equal("W1AW", dal.GetQSOsForLog(log).Single().DXCall, "the one that stayed");
            Check.Equal(0L, TestDb.Scalar(dal, "SELECT count(*) FROM qso_fix WHERE qso_id = " + gone.id), "notes of the deleted contact");
            Check.Equal(1L, TestDb.Scalar(dal, "SELECT count(*) FROM qso_fix WHERE qso_id = " + keep.id), "notes of the other contact");
        }

        [Test] public static void A_job_that_fails_half_way_changes_nothing()
        {
            long log;
            DataAccess dal = NewLog(out log);
            var ids = new List<int>();
            for (int i = 0; i < 10; i++) ids.Add(dal.Insert(Q("W1A" + (char)('A' + i), "12" + i.ToString("00"))).id);

            bool threw = false;
            try
            {
                dal.RunInTransaction(() =>
                {
                    dal.Delete(ids[0]);
                    dal.Delete(ids[1]);
                    dal.Delete(ids[2]);
                    throw new InvalidOperationException("stopped on purpose");
                });
            }
            catch (InvalidOperationException) { threw = true; }

            Check.True(threw, "the error reached the caller");
            Check.Equal(10, dal.GetQsoCountForLog(log), "contacts still in the log");

            // And the database still works afterwards - the failed job did not leave it stuck.
            dal.Delete(ids[0]);
            Check.Equal(9, dal.GetQsoCountForLog(log), "contacts after a normal delete");
        }

        [Test] public static void Remove_Duplicates_in_blocks_removes_exactly_the_extra_copies()
        {
            long log;
            DataAccess dal = NewLog(out log);

            // 3,000 different contacts. 1,000 of them are in the log twice and 300 of those three times:
            // 1,300 extra copies, which is three blocks (500 + 500 + 300).
            var all = new List<QSO>();
            for (int i = 0; i < 3000; i++)
            {
                string call = "K" + (i % 10) + "T" + i.ToString("0000");
                string time = (10 + i / 600).ToString("00") + ((i / 10) % 60).ToString("00") + "00";
                all.Add(Q(call, time));
                if (i < 1000) all.Add(Q(call, time.Substring(0, 4) + "30"));
                if (i < 300)  all.Add(Q(call, time.Substring(0, 4) + "45"));
            }
            InsertAll(dal, all);
            Check.Equal(4300, dal.GetQsoCountForLog(log), "contacts before");

            var loaded = dal.GetQSOsForLog(log).ToList();
            var groups = DuplicateScan.Find(loaded);
            Check.Equal(1000, groups.Count, "duplicate groups found");

            var toDelete = groups.SelectMany(g => g.Extras).ToList();
            var toKeep = new HashSet<int>(loaded.Select(q => q.id));
            foreach (QSO q in toDelete) toKeep.Remove(q.id);
            Check.Equal(1300, toDelete.Count, "extra copies");

            var clock = System.Diagnostics.Stopwatch.StartNew();
            int removed = DeleteInBlocks(dal, toDelete);
            clock.Stop();

            Check.Equal(1300, removed, "removed");
            Check.Equal(3000, dal.GetQsoCountForLog(log), "contacts after");

            var after = dal.GetQSOsForLog(log).ToList();
            Check.Equal(0, DuplicateScan.Find(after).Count, "duplicate groups left");
            Check.True(new HashSet<int>(after.Select(q => q.id)).SetEquals(toKeep), "exactly the contacts that should stay are the ones that stayed");
            Check.Equal(3000, after.Select(q => QSO.MatchKey(q)).Where(k => k != null).Distinct().Count(), "every contact is still there once");

            Console.WriteLine("      1,300 copies removed in " + clock.ElapsedMilliseconds + " ms");
            Check.True(clock.ElapsedMilliseconds < 5000, "removing 1,300 copies took " + clock.ElapsedMilliseconds + " ms - the blocks are not working");
        }

        // The same loop "Delete" on ticked rows runs (MainWindow.DeleteSelectedQsos): blocks of 500,
        // a block is all or nothing, and the work stops at the first block that fails.
        // failAt = the row at which a delete is made to fail, or -1 for none.
        static string DeleteTicked(DataAccess dal, List<QSO> toDelete, List<QSO> deleted, List<long> logIds, int failAt = -1)
        {
            const int Block = 500;
            for (int from = 0; from < toDelete.Count; from += Block)
            {
                int first = from, last = Math.Min(from + Block, toDelete.Count);
                var goneHere = new List<QSO>();
                var logIdsHere = new List<long>();
                try
                {
                    dal.RunInTransaction(() =>
                    {
                        for (int i = first; i < last; i++)
                        {
                            long logId = dal.GetQsoLogId(toDelete[i].id);
                            if (i == failAt) throw new InvalidOperationException("stopped on purpose");
                            dal.Delete(toDelete[i].id);
                            goneHere.Add(toDelete[i]);
                            logIdsHere.Add(logId);
                        }
                    });
                }
                catch (Exception ex) { return ex.Message; }

                deleted.AddRange(goneHere);
                logIds.AddRange(logIdsHere);
            }
            return null;
        }

        static List<QSO> ManyContacts(int count)
        {
            var all = new List<QSO>();
            for (int i = 0; i < count; i++)
                all.Add(Q("K" + (i % 10) + "D" + i.ToString("0000"), (10 + i / 600).ToString("00") + ((i / 10) % 60).ToString("00") + "00"));
            return all;
        }

        [Test] public static void Deleting_ticked_rows_in_blocks_removes_only_those_rows_and_Undo_puts_them_back()
        {
            long log;
            DataAccess dal = NewLog(out log);
            InsertAll(dal, ManyContacts(1300));

            var loaded = dal.GetQSOsForLog(log).ToList();
            var before = new HashSet<string>(loaded.Select(q => QSO.MatchKey(q)));
            Check.Equal(1300, before.Count, "contacts before");

            var ticked = loaded.Where((q, i) => i % 13 != 0).ToList();       // 1,200 rows: three blocks
            var stay = new HashSet<int>(loaded.Select(q => q.id).Except(ticked.Select(q => q.id)));

            var deleted = new List<QSO>();
            var logIds = new List<long>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            string failure = DeleteTicked(dal, ticked, deleted, logIds);
            clock.Stop();

            Check.Equal(null, failure, "failure");
            Check.Equal(ticked.Count, deleted.Count, "rows reported deleted");
            Check.True(logIds.All(id => id == log), "every deleted row remembers the log it was in");

            var after = dal.GetQSOsForLog(log).ToList();
            Check.True(new HashSet<int>(after.Select(q => q.id)).SetEquals(stay), "exactly the rows that were not ticked are left");
            Console.WriteLine("      " + ticked.Count.ToString("N0") + " ticked rows deleted in " + clock.ElapsedMilliseconds + " ms");
            Check.True(clock.ElapsedMilliseconds < 5000, "deleting took " + clock.ElapsedMilliseconds + " ms - the blocks are not working");

            // UNDO, the way MainWindow does it: every deleted contact back into the log it came from.
            for (int i = 0; i < deleted.Count; i++)
            {
                int newId = dal.RestoreQso(deleted[i], logIds[i]);
                Check.True(newId > 0, "the contact came back with an id");
            }
            var restored = dal.GetQSOsForLog(log).ToList();
            Check.Equal(1300, restored.Count, "contacts after Undo");
            Check.True(new HashSet<string>(restored.Select(q => QSO.MatchKey(q))).SetEquals(before), "the same contacts as before the delete");
        }

        [Test] public static void A_block_that_fails_stays_in_the_log_whole_and_earlier_blocks_stay_deleted()
        {
            long log;
            DataAccess dal = NewLog(out log);
            InsertAll(dal, ManyContacts(1300));
            var ticked = dal.GetQSOsForLog(log).ToList();

            var deleted = new List<QSO>();
            var logIds = new List<long>();
            string failure = DeleteTicked(dal, ticked, deleted, logIds, failAt: 730);   // inside the second block

            Check.True(failure != null, "the failure is reported");
            Check.Equal(500, deleted.Count, "rows reported deleted - the first block only");
            Check.Equal(500, logIds.Count, "log ids kept for Undo");

            // What the program says must be what the database holds: every row not reported as
            // deleted is still there, including the 230 of the failed block that were already done.
            var left = new HashSet<int>(dal.GetQSOsForLog(log).Select(q => q.id));
            Check.Equal(800, left.Count, "contacts still in the log");
            Check.False(deleted.Any(q => left.Contains(q.id)), "a row reported deleted is still in the log");
            Check.True(ticked.Skip(500).All(q => left.Contains(q.id)), "every row not reported deleted is still in the log");
        }

        [Test] public static void Remove_Duplicates_does_not_touch_another_log()
        {
            long a;
            DataAccess dal = NewLog(out a);
            long b = dal.CreateLog("Other log", "");

            InsertAll(dal, new List<QSO> { Q("W1AW", "120000"), Q("W1AW", "120030"), Q("K1ABC", "1300") });
            dal.ActiveLogId = b;
            InsertAll(dal, new List<QSO> { Q("W1AW", "120000"), Q("W1AW", "120030") });

            var toDelete = DuplicateScan.Find(dal.GetQSOsForLog(a)).SelectMany(g => g.Extras).ToList();
            Check.Equal(1, toDelete.Count, "extra copies in the first log");
            DeleteInBlocks(dal, toDelete);

            Check.Equal(2, dal.GetQsoCountForLog(a), "first log after");
            Check.Equal(2, dal.GetQsoCountForLog(b), "other log untouched");
        }
    }
}
