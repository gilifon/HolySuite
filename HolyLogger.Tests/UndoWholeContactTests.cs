using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // UNDO OF A DELETE BRINGS BACK THE WHOLE CONTACT (2027-01-01): every column, its linked copy in another log and its
    // Log Fixer history. It used to come back without the details carried from an import.
    public static class UndoWholeContactTests
    {
        static QSO Q(string call, string time = "120000")
        {
            return new QSO { MyCall = "4X0TEST", DXCall = call, Date = "20261203", Time = time, Band = "20M", Mode = "CW", Freq = "14.025", RST_RCVD = "599", RST_SENT = "599" };
        }

        static void Sql(DataAccess dal, string sql) { using (var cmd = new SQLiteCommand(sql, SyncSimulationTests.Con(dal))) cmd.ExecuteNonQuery(); }

        // A row as the file holds it: each value with its kind, so that packed text that came back as plain text is seen.
        static Dictionary<string, string> Row(DataAccess dal, long id)
        {
            var names = new List<string>();
            using (var cmd = new SQLiteCommand("SELECT name FROM pragma_table_info('qso')", SyncSimulationTests.Con(dal)))
            using (var r = cmd.ExecuteReader()) while (r.Read()) names.Add(r.GetString(0));
            var row = new Dictionary<string, string>();
            foreach (string n in names)
                using (var cmd = new SQLiteCommand("SELECT typeof([" + n + "]) || ' ' || quote([" + n + "]) FROM qso WHERE Id = " + id, SyncSimulationTests.Con(dal)))
                    row[n] = Convert.ToString(cmd.ExecuteScalar());
            return row;
        }

        static DataAccess Log(out long log, string name = "A")
        {
            DataAccess dal = TestDb.New();
            log = dal.CreateLog(name, "", "4X0TEST", null); dal.ActiveLogId = log;
            return dal;
        }

        [Test] public static void Every_column_comes_back()
        {
            long log; DataAccess dal = Log(out log);
            QSO put = Q("K1ABC"); put.ExtraAdif = "<rig:4>K3 S<my_antenna:6>dipole" + new string('x', 3000);
            dal.InsertBatch(new[] { put });
            long id = TestDb.Scalar(dal, "SELECT Id FROM qso");
            // a value of its own in every column that is still empty or 0
            int n = 1;
            foreach (var c in Row(dal, id))
                if (!new[] { "Id", "sync_id", "log_id", "source_qso_id", "extra_adif" }.Contains(c.Key) && (c.Value == "null NULL" || c.Value == "integer 0" || c.Value == "text ''"))
                    Sql(dal, "UPDATE qso SET [" + c.Key + "] = " + (c.Value == "integer 0" ? (++n).ToString() : "'" + (++n) + "'") + " WHERE Id = " + id);
            Sql(dal, "UPDATE qso SET fixer_marks = '|Wrong continent=2|', qrz_logid = '123456' WHERE Id = " + id);
            var before = Row(dal, id);
            Check.True(before.Count > 60 && before["extra_adif"].Length > 20, "a full row: " + before.Count + " columns");

            QSO shown = dal.GetQSOsForLog(log).Single();          // what the table holds: without the carried text
            dal.Delete(shown.id, forUndo: true);
            Check.Equal(0, dal.GetQsoCountForLog(log), "deleted");
            int now = dal.RestoreQsos(new[] { shown }, new[] { log })[0];

            var after = Row(dal, now);
            foreach (string c in before.Keys.Where(k => k != "Id" && k != "sync_id")) Check.Equal(before[c], after[c], c);
            Check.True(after["sync_id"] != before["sync_id"] && after["sync_id"].StartsWith("text"), "a new contact for the other computers, which were told of the delete");
            Check.Equal(0L, TestDb.Scalar(dal, "SELECT count(*) FROM temp.undo_qso"), "nothing left behind");
        }

        [Test] public static void The_linked_copy_and_the_fix_history_come_back_too()
        {
            long a; DataAccess dal = Log(out a);
            long b = dal.CreateLog("B", "", "4X0TEST", null);
            dal.Insert(Q("K1ABC")); dal.Insert(Q("K2ABC"));
            long id = TestDb.Scalar(dal, "SELECT Id FROM qso WHERE dx_callsign = 'K1ABC'");
            dal.ActiveLogId = b; dal.Insert(Q("K1ABC")); dal.ActiveLogId = a;
            Sql(dal, "UPDATE qso SET source_qso_id = " + id + ", comment = 'the copy' WHERE log_id = " + b);
            Sql(dal, "INSERT INTO qso_fix (qso_id, field, was, now) VALUES (" + id + ", 'Mode', 'FT4', 'MFSK')");

            QSO q = dal.GetQSOsForLog(a).Single(x => x.DXCall == "K1ABC");
            dal.Delete(q.id, forUndo: true);
            Check.Equal(0, dal.GetQsoCountForLog(b), "the delete takes the copy");
            int now = dal.RestoreQsos(new[] { q }, new[] { a })[0];
            Check.Equal(2, dal.GetQsoCountForLog(a), "back in its log");
            Check.Equal(1L, TestDb.Scalar(dal, "SELECT count(*) FROM qso WHERE log_id = " + b + " AND comment = 'the copy' AND source_qso_id = " + now), "the copy is back, linked to it");
            Check.Equal(1L, TestDb.Scalar(dal, "SELECT count(*) FROM qso_fix WHERE was = 'FT4' AND qso_id = " + now), "its history");

            // the copy's log is deleted meanwhile: the contact comes back without it
            q = dal.GetQSOsForLog(a).Single(x => x.DXCall == "K1ABC");
            dal.Delete(q.id, forUndo: true);
            Sql(dal, "DELETE FROM logs WHERE Id = " + b);
            dal.RestoreQsos(new[] { q }, new[] { a });
            Check.Equal("2|0", dal.GetQsoCountForLog(a) + "|" + dal.GetQsoCountForLog(b), "no row in a log that is gone");
        }

        // All the logs in the Log Workshop: the contact and its own copy are both selected. Two come back, not four.
        [Test] public static void A_contact_and_its_copy_deleted_together_come_back_once()
        {
            foreach (bool copyFirst in new[] { false, true })
            {
                long a; DataAccess dal = Log(out a);
                long b = dal.CreateLog("B", "", "4X0TEST", null);
                dal.Insert(Q("K1ABC")); dal.ActiveLogId = b; dal.Insert(Q("K1ABC"));
                Sql(dal, "UPDATE qso SET source_qso_id = (SELECT Id FROM qso WHERE log_id = " + a + ") WHERE log_id = " + b);
                var both = dal.GetQSOsForLog(a).Concat(dal.GetQSOsForLog(b)).ToList();
                if (copyFirst) both.Reverse();

                var logs = new List<long>();
                foreach (QSO q in both) { logs.Add(dal.GetQsoLogId(q.id)); dal.Delete(q.id, forUndo: true); }
                int[] ids = dal.RestoreQsos(both, logs);
                Check.Equal("1|1", dal.GetQsoCountForLog(a) + "|" + dal.GetQsoCountForLog(b), "one in each log");
                Check.Equal(copyFirst ? b : a, dal.GetQsoLogId(ids[0]), "the first is itself");
                Check.Equal(copyFirst ? a : b, dal.GetQsoLogId(ids[1]), "and so is the second");
                Check.Equal(1L, TestDb.Scalar(dal, "SELECT count(*) FROM qso c JOIN qso o ON c.source_qso_id = o.Id WHERE c.log_id = " + b + " AND o.log_id = " + a), "still linked");
            }
        }

        // The Log Workshop's delete of a selection: one that cannot be deleted in the middle, and nothing is.
        [Test] public static void A_selection_is_deleted_whole_or_not_at_all()
        {
            long a; DataAccess dal = Log(out a);
            long b = dal.CreateLog("B", "", "4X0TEST", null);
            dal.InsertBatch(Enumerable.Range(0, 40).Select(i => Q("K" + i + "X")).ToList());
            Sql(dal, "UPDATE qso SET extra_adif = 'extra ' || Id");
            dal.ActiveLogId = b; dal.Insert(Q("K5X")); dal.ActiveLogId = a;
            Sql(dal, "UPDATE qso SET source_qso_id = (SELECT Id FROM qso WHERE log_id = " + a + " AND dx_callsign = 'K5X') WHERE log_id = " + b);
            var all = dal.GetQSOsForLog(a).Concat(dal.GetQSOsForLog(b)).ToList();

            Sql(dal, "CREATE TRIGGER stop_it BEFORE DELETE ON qso WHEN OLD.dx_callsign = 'K20X' BEGIN SELECT RAISE(ABORT, 'the disk is full'); END");
            string error = "";
            try { dal.DeleteQsos(all); } catch (Exception ex) { error = ex.Message; }
            Check.True(error.Contains("the disk is full"), "the reason is told: " + error);
            Check.Equal("40|1", dal.GetQsoCountForLog(a) + "|" + dal.GetQsoCountForLog(b), "all still in the log, as the message says");

            Sql(dal, "DROP TRIGGER stop_it");
            List<long> logs = dal.DeleteQsos(all);
            Check.Equal("0|0", dal.GetQsoCountForLog(a) + "|" + dal.GetQsoCountForLog(b), "now all are gone");
            Check.Equal("40|1", logs.Count(l => l == a) + "|" + logs.Count(l => l == b), "the log of each one, the copy too");
            dal.RestoreQsos(all, logs);
            Check.Equal("40|1", dal.GetQsoCountForLog(a) + "|" + dal.GetQsoCountForLog(b), "and Undo brings all back");
            Check.Equal(41L, TestDb.Scalar(dal, "SELECT count(*) FROM qso WHERE log_id = " + b + " OR extra_adif LIKE 'extra %'"), "whole");
        }

        [Test] public static void Many_deletes_in_blocks_and_several_undo_steps()
        {
            long log; DataAccess dal = Log(out log);
            dal.InsertBatch(Enumerable.Range(0, 3000).Select(i => Q("K" + i + "X")).ToList());
            Sql(dal, "UPDATE qso SET extra_adif = 'extra ' || Id, notes = dx_callsign");
            var all = dal.GetQSOsForLog(log).ToList();
            List<QSO> first = all.Take(2000).ToList(), second = all.Skip(2000).ToList();

            // a block that fails goes back as a whole, and is deleted again afterwards
            try { dal.RunInTransaction(() => { dal.Delete(first[0].id, forUndo: true); throw new InvalidOperationException("stop"); }); } catch (InvalidOperationException) { }
            Check.Equal(3000, dal.GetQsoCountForLog(log), "nothing was deleted");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var step in new[] { first, second }) dal.RunInTransaction(() => { foreach (QSO q in step) dal.Delete(q.id, forUndo: true); });
            long deleting = clock.ElapsedMilliseconds;
            Check.Equal(0, dal.GetQsoCountForLog(log), "all gone");
            foreach (var step in new[] { second, first })          // the last step first, as Undo does
            {
                int[] ids = dal.RestoreQsos(step, step.Select(q => log).ToList());
                Check.Equal(step.Count, ids.Distinct().Count(), "each its own row");
            }
            Check.Equal(3000L, TestDb.Scalar(dal, "SELECT count(*) FROM qso WHERE extra_adif LIKE 'extra %' AND notes = dx_callsign"), "all back, whole");
            Check.True(clock.ElapsedMilliseconds < 60000, "deleting " + deleting + " ms, with Undo " + clock.ElapsedMilliseconds + " ms");
            Console.WriteLine("      3,000 deleted in " + deleting + " ms, deleted and undone in " + clock.ElapsedMilliseconds + " ms");
        }
    }
}
