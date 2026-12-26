using System;
using System.Collections.Generic;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // IMPORT > REPLACE WHEN THE IMPORT FAILS (2026-12-26): the old QSOs must stay.
    public static class ReplaceImportTests
    {
        static List<QSO> Some(string call, int count)
        {
            return Enumerable.Range(0, count).Select(i => new QSO
            {
                MyCall = "4X0TEST", DXCall = call + i, Date = "20261203", Time = "10" + i.ToString("00") + "00", Band = "20M",
                Mode = "CW", Freq = "14.025", RST_RCVD = "599", RST_SENT = "599", Comment = "", SRX = "", STX = "", Name = ""
            }).ToList();
        }

        static string Calls(DataAccess dal, long id)
        {
            return string.Join(" ", dal.GetQSOsForLog(id).Select(q => q.DXCall).OrderBy(c => c));
        }

        static DataAccess Halfway(out long id, out long other, out DataAccess.ImportUndo undo)
        {
            DataAccess dal = TestDb.New();
            other = dal.CreateLog("Another log", "");
            dal.ActiveLogId = other;
            dal.InsertBatch(Some("G4X", 2));
            id = dal.CreateLog("Test log", "");
            dal.ActiveLogId = id;
            dal.InsertBatch(Some("OLD", 3));
            undo = new DataAccess.ImportUndo { LogId = id, HighWaterQsoId = dal.MaxQsoId(id) };
            dal.InsertBatch(Some("NEW", 2));
            return dal;
        }

        [Test] public static void A_failed_import_leaves_the_old_qsos_and_takes_the_new_ones_out()
        {
            DataAccess dal = Halfway(out long id, out long other, out var undo);
            Check.Equal(0, dal.SettleReplace(undo, true), "nothing removed");
            Check.Equal("OLD0 OLD1 OLD2", Calls(dal, id), "the log as it was");
            Check.Equal(2, dal.GetQsoCountForLog(other), "the other log untouched");
        }

        [Test] public static void A_good_import_replaces_the_log()
        {
            DataAccess dal = Halfway(out long id, out long other, out var undo);
            Check.Equal(3, dal.SettleReplace(undo, false), "the old ones removed");
            Check.Equal("NEW0 NEW1", Calls(dal, id), "only the file's QSOs");
            Check.Equal(2, dal.GetQsoCountForLog(other), "the other log untouched");
        }

        [Test] public static void Not_knowing_where_the_log_stood_removes_nothing()
        {
            DataAccess dal = Halfway(out long id, out long other, out var undo);
            bool said = false;
            try { dal.SettleReplace(null, false); } catch (InvalidOperationException) { said = true; }
            Check.True(said, "it is told, not passed over");
            Check.Equal(5, dal.GetQsoCountForLog(id), "all still there");
        }
    }
}
