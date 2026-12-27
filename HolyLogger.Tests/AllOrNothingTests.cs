using System;
using System.Linq;
using HolyParser;
using static HolyLogger.Tests.SyncSimulationTests;

namespace HolyLogger.Tests
{
    // A fault in the middle leaves the database as it was (2026-12-27).
    public static class AllOrNothingTests
    {
        static long N(Pc pc, string sql) { return TestDb.Scalar(pc.Dal, sql); }
        static bool Fails(Action a) { try { a(); return false; } catch (Exception) { return true; } }

        [Test] public static void A_log_is_deleted_whole_or_not_at_all()
        {
            Pc a = NewPc("A", 1);
            long log = a.Dal.CreateLog("Trip", ""), other = a.Dal.CreateLog("Other", "");
            Add(a, log, Enumerable.Range(0, 50).Select(i => Q("T" + i + "RP")));
            Exec(a, "UPDATE logs SET copy_target_log_id = @0 WHERE Id = @1", log, other);
            long notes = N(a, "SELECT count(*) FROM sync_journal");
            Exec(a, "CREATE TRIGGER t_stop BEFORE DELETE ON logs BEGIN SELECT RAISE(ABORT, 'stopped'); END");
            Check.True(Fails(() => a.Dal.DeleteLog(log)), "it says so");
            Check.Equal(50L, N(a, "SELECT count(*) FROM qso"), "every QSO is still there");
            Check.Equal(1L, N(a, "SELECT count(*) FROM logs WHERE copy_target_log_id IS NOT NULL"), "the copy link too");
            Check.Equal(notes, N(a, "SELECT count(*) FROM sync_journal"), "nothing is told to the other computers");

            Exec(a, "DROP TRIGGER t_stop");
            a.Dal.DeleteLog(log);
            Check.Equal(0L, N(a, "SELECT count(*) FROM qso"), "the QSOs are gone");
            Check.Equal(0L, N(a, "SELECT count(*) FROM logs WHERE name = 'Trip'"), "and the log");
            Check.Equal(0L, N(a, "SELECT count(*) FROM sync_journal WHERE kind = 'qso' AND op = 'del'"), "one note for all");
        }

        [Test] public static void A_QSO_and_its_copy_are_changed_and_deleted_together()
        {
            Pc a = NewPc("A", 1);
            long log = a.Dal.CreateLog("Copy", "");
            Add(a, a.Main, new[] { Q("K1ABC", "old") });
            Add(a, log, new[] { Q("K1ABC", "old") });
            var ids = Ids(a, "SELECT Id FROM qso ORDER BY Id");
            Exec(a, "UPDATE qso SET source_qso_id = @0 WHERE Id = @1", ids[0], ids[1]);
            QSO q = a.Dal.GetQSOsForLog(a.Main).Single();
            q.Comment = "new";
            Exec(a, "CREATE TRIGGER t_stop BEFORE UPDATE ON qso WHEN OLD.Id = " + ids[1] + " BEGIN SELECT RAISE(ABORT, 'stopped'); END");
            Check.True(Fails(() => a.Dal.Update(q)), "it says so");
            Check.Equal(2L, N(a, "SELECT count(*) FROM qso WHERE comment = 'old'"), "neither changed");
            Exec(a, "DROP TRIGGER t_stop");
            a.Dal.Update(q);
            Check.Equal(2L, N(a, "SELECT count(*) FROM qso WHERE comment = 'new'"), "both changed");
            a.Dal.UpdateMany(new[] { q });   // inside a save that is open already

            Exec(a, "CREATE TRIGGER t_stop BEFORE DELETE ON qso WHEN OLD.Id = " + ids[1] + " BEGIN SELECT RAISE(ABORT, 'stopped'); END");
            Check.True(Fails(() => a.Dal.Delete((int)ids[0])), "it says so");
            Check.Equal(2L, N(a, "SELECT count(*) FROM qso"), "neither deleted");
            Exec(a, "DROP TRIGGER t_stop");
            a.Dal.Delete((int)ids[0]);
            Check.Equal(0L, N(a, "SELECT count(*) FROM qso"), "both deleted");
        }
    }
}
