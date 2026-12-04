using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // UNDO OF A DELETE: the deleted contacts go back into the log as ONE step - all of them, or none
    // (DataAccess.RestoreQsos). Each test makes its own new database with TestDb.New().
    public static class UndoDeleteTests
    {
        static QSO Q(string call, string time)
        {
            return new QSO
            {
                MyCall = "4X0TEST", DXCall = call, Date = "20261204", Time = time, Band = "20M", Mode = "CW",
                Freq = "14.025", RST_RCVD = "599", RST_SENT = "599", Comment = "", SRX = "", STX = "", Name = ""
            };
        }

        // A log of `count` contacts; the first `delete` of them are deleted, the way the program deletes.
        static DataAccess LogWithSomeDeleted(int count, int delete, out long log, out List<QSO> deleted, out List<long> logIds)
        {
            DataAccess dal = TestDb.New();
            log = dal.CreateLog("Test log", "");
            dal.ActiveLogId = log;
            var all = new List<QSO>();
            for (int i = 0; i < count; i++) all.Add(Q("K1U" + i.ToString("0000"), (1000 + i % 1000).ToString("0000") + "00"));
            DataAccess d = dal;
            d.RunInTransaction(() => { foreach (QSO q in all) d.Insert(q); });

            var read = dal.GetQSOsForLog(log).OrderBy(q => q.DXCall).ToList();
            var gone = read.Take(delete).ToList();
            d.RunInTransaction(() => { foreach (QSO q in gone) d.Delete(q.id); });
            deleted = gone;
            logIds = gone.Select(q => d.ActiveLogId).ToList();
            return dal;
        }

        [Test] public static void Undo_of_a_delete_puts_every_contact_back()
        {
            long log; List<QSO> deleted; List<long> logIds;
            DataAccess dal = LogWithSomeDeleted(10, 4, out log, out deleted, out logIds);
            Check.Equal(6, dal.GetQsoCountForLog(log), "contacts left after the delete");

            int[] ids = dal.RestoreQsos(deleted, logIds);

            Check.Equal(4, ids.Length, "ids handed back");
            Check.True(ids.All(i => i > 0), "every id is a real row");
            Check.Equal(4, ids.Distinct().Count(), "every contact got a row of its own");
            Check.Equal(10, dal.GetQsoCountForLog(log), "contacts in the log after Undo");

            var back = dal.GetQSOsForLog(log);
            for (int i = 0; i < deleted.Count; i++)
            {
                QSO q = back.FirstOrDefault(x => x.id == ids[i]);
                Check.True(q != null, "row " + ids[i] + " is in the log");
                Check.Equal(deleted[i].DXCall, q.DXCall, "callsign, in the order they were given");
                Check.Equal(deleted[i].Time, q.Time, "time of " + deleted[i].DXCall);
            }
        }

        [Test] public static void Undo_that_fails_half_way_puts_nothing_back_and_can_be_tried_again()
        {
            long log; List<QSO> deleted; List<long> logIds;
            DataAccess dal = LogWithSomeDeleted(10, 5, out log, out deleted, out logIds);

            // The third of the five cannot be written.
            var broken = new List<QSO>(deleted);
            broken[2] = null;

            bool threw = false;
            try { dal.RestoreQsos(broken, logIds); }
            catch (InvalidOperationException) { threw = true; }

            Check.True(threw, "the caller is told");
            Check.Equal(5, dal.GetQsoCountForLog(log), "contacts in the log - the two that went in first came out again");

            // The step was kept, so Undo is pressed again - and now all five come back, once each.
            int[] ids = dal.RestoreQsos(deleted, logIds);
            Check.Equal(5, ids.Length, "ids on the second try");
            Check.Equal(10, dal.GetQsoCountForLog(log), "contacts in the log after the second try");
            Check.Equal(10L, TestDb.Scalar(dal, "SELECT count(DISTINCT dx_callsign) FROM qso WHERE log_id = " + log), "different callsigns - nobody is in twice");
        }

        [Test] public static void Lists_that_do_not_match_change_nothing()
        {
            long log; List<QSO> deleted; List<long> logIds;
            DataAccess dal = LogWithSomeDeleted(6, 3, out log, out deleted, out logIds);

            bool threw = false;
            try { dal.RestoreQsos(deleted, logIds.Take(2).ToList()); }
            catch (ArgumentException) { threw = true; }
            Check.True(threw, "three contacts and two logs is refused");

            threw = false;
            try { dal.RestoreQsos(null, logIds); }
            catch (ArgumentException) { threw = true; }
            Check.True(threw, "no list is refused");

            Check.Equal(3, dal.GetQsoCountForLog(log), "contacts in the log");
            Check.Equal(0, dal.RestoreQsos(new List<QSO>(), new List<long>()).Length, "an empty step is no work");
        }

        [Test] public static void Contacts_go_back_into_the_log_each_came_from()
        {
            DataAccess dal = TestDb.New();
            long a = dal.CreateLog("Log A", "");
            long b = dal.CreateLog("Log B", "");
            dal.ActiveLogId = a; QSO qa = dal.Insert(Q("W1AAA", "100000"));
            dal.ActiveLogId = b; QSO qb = dal.Insert(Q("W2BBB", "100100"));
            dal.Delete(qa.id); dal.Delete(qb.id);
            Check.Equal(0, dal.GetQsoCountForLog(a) + dal.GetQsoCountForLog(b), "both logs empty");

            dal.RestoreQsos(new List<QSO> { qa, qb }, new List<long> { a, b });

            Check.Equal(1L, TestDb.Scalar(dal, "SELECT count(*) FROM qso WHERE dx_callsign = 'W1AAA' AND log_id = " + a), "W1AAA back in log A");
            Check.Equal(1L, TestDb.Scalar(dal, "SELECT count(*) FROM qso WHERE dx_callsign = 'W2BBB' AND log_id = " + b), "W2BBB back in log B");
        }

        // The speed side of it: one commit for the whole step, not one for each contact.
        [Test] public static void One_step_is_not_slower_than_one_contact_at_a_time()
        {
            const int N = 400;
            long log; List<QSO> deleted; List<long> logIds;

            DataAccess dal = LogWithSomeDeleted(N, N, out log, out deleted, out logIds);
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < N; i++) dal.RestoreQso(deleted[i], logIds[i]);      // the way it was done
            long oneByOne = sw.ElapsedMilliseconds;
            Check.Equal(N, dal.GetQsoCountForLog(log), "contacts back, one at a time");

            dal = LogWithSomeDeleted(N, N, out log, out deleted, out logIds);
            sw.Restart();
            dal.RestoreQsos(deleted, logIds);
            long oneStep = sw.ElapsedMilliseconds;
            Check.Equal(N, dal.GetQsoCountForLog(log), "contacts back, as one step");

            Console.WriteLine("      " + N + " contacts put back: one at a time " + oneByOne + " ms, as one step " + oneStep + " ms");
            Check.True(oneStep <= oneByOne, "as one step (" + oneStep + " ms) is not slower than one at a time (" + oneByOne + " ms)");
        }
    }
}
