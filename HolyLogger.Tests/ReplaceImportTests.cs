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
            dal.InsertBatch(Some("NEW", 2), undo: undo);
            return dal;
        }

        // Zak 4Z1TL, 2026-12-31: an import must not mark a QSO as sent, or as waiting, when the file does
        // not say so. It is "Not sent", and can be put in the queue on a later day.
        [Test] public static void An_import_does_not_guess_what_was_sent()
        {
            const string head = "<call:5>G4ABC <qso_date:8>20261203 <time_on:6>100000 <band:3>20M <mode:2>CW <station_callsign:7>4X0TEST ";
            var qsos = new List<QSO>
            {
                new HolyLogParser().ParseRawQSO(head),
                new HolyLogParser().ParseRawQSO(head.Replace("G4ABC", "G4DEF")
                    + "<lotw_qsl_sent:1>Y <eqsl_qsl_sent:1>N <qrzcom_qso_upload_status:1>N <clublog_qso_upload_status:1>Y ")
            };
            MainWindow.ApplyImportUploadStates(qsos);

            DataAccess dal = TestDb.New();
            long id = dal.CreateLog("Import", "");
            dal.ActiveLogId = id;
            dal.InsertBatch(qsos, statusesFromQso: true);
            QSO silent = dal.GetQSOsForLog(id).Single(q => q.DXCall == "G4ABC"), told = dal.GetQSOsForLog(id).Single(q => q.DXCall == "G4DEF");
            Check.Equal("2 2 2 2", silent.LotwStatus + " " + silent.EqslStatus + " " + silent.QrzStatus + " " + silent.ClublogStatus, "upload marks");
            Check.Equal("1 2 2 1", told.LotwStatus + " " + told.EqslStatus + " " + told.QrzStatus + " " + told.ClublogStatus, "upload marks");
            Check.Equal(0, dal.GetPendingQrzCount(), "upload marks");
            Check.Equal(2, dal.RequeueAllQrzDismissed(), "upload marks");
            Check.Equal(2, dal.GetPendingQrzCount(), "upload marks");
        }

        [Test] public static void A_failed_import_leaves_the_old_qsos_and_takes_the_new_ones_out()
        {
            DataAccess dal = Halfway(out long id, out long other, out var undo);
            Check.Equal(0, dal.SettleReplace(undo, true), "nothing removed");
            Check.Equal("OLD0 OLD1 OLD2", Calls(dal, id), "the log as it was");
            Check.Equal(2, dal.GetQsoCountForLog(other), "the other log untouched");
        }

        // Found before the release (2026-12-27): "everything newer than the start" was taken out, his own QSOs too.
        [Test] public static void Stopping_an_import_keeps_what_was_logged_meanwhile()
        {
            DataAccess dal = Halfway(out long id, out long other, out var undo);
            dal.Insert(Some("MINE", 1)[0]);
            dal.InsertBatch(Some("MORE", 2), undo: undo);
            Check.Equal(4, undo.AddedQsoCount, "noted");
            Check.Equal(4, dal.UndoImport(undo, out _), "only the file's own");
            Check.Equal("MINE0 OLD0 OLD1 OLD2", Calls(dal, id), "his own stays");
            Check.Equal(2, dal.GetQsoCountForLog(other), "the other log untouched");
        }

        [Test] public static void A_replace_keeps_what_was_logged_meanwhile()
        {
            foreach (bool failed in new[] { false, true })
            {
                DataAccess dal = Halfway(out long id, out long other, out var undo);
                dal.Insert(Some("MINE", 1)[0]);
                dal.SettleReplace(undo, failed);
                Check.Equal(failed ? "MINE0 OLD0 OLD1 OLD2" : "MINE0 NEW0 NEW1", Calls(dal, id), "failed: " + failed);
            }
        }

        [Test] public static void An_import_goes_into_the_log_it_began_in()
        {
            DataAccess dal = Halfway(out long id, out long other, out var undo);
            dal.ActiveLogId = other;
            dal.InsertBatch(Some("MORE", 2), undo: undo);
            Check.Equal(2, dal.GetQsoCountForLog(other), "not into the log opened meanwhile");
            Check.Equal(7, dal.GetQsoCountForLog(id), "but here");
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
