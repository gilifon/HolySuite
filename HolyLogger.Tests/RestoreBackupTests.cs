using System;
using System.IO;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // BACKUPS & RESTORE, on throwaway files (2026-12-26).
    public static class RestoreBackupTests
    {
        static QSO Q(string call)
        {
            return new QSO
            {
                MyCall = "4X0TEST", DXCall = call, Date = "20261203", Time = "100000", Band = "20M", Mode = "CW",
                Freq = "14.025", RST_RCVD = "599", RST_SENT = "599", Comment = "", SRX = "", STX = "", Name = ""
            };
        }

        static string Calls(DataAccess dal, long id) { return string.Join(" ", dal.GetQSOsForLog(id).Select(q => q.DXCall).OrderBy(c => c)); }

        // A log with K1A in its backup, and K1B logged and edited after it - as an evening at the radio is.
        static DataAccess Evening(out long id, out string backup)
        {
            DataAccess dal = TestDb.New();
            id = dal.CreateLog("Test log", "");
            dal.ActiveLogId = id;
            dal.Insert(Q("K1A"));
            backup = TestDb.FileOf(dal) + ".backup.db";
            dal.CopyDatabaseTo(backup);
            QSO q = dal.Insert(Q("K1B"));
            q.Name = "Edited";
            dal.Update(q);
            return dal;
        }

        [Test] public static void A_backup_goes_in_right_after_logging_and_the_old_log_is_kept()
        {
            DataAccess dal = Evening(out long id, out string backup);
            var r = dal.RestoreFromBackup(backup, Path.GetFileName(TestDb.FileOf(dal)) + ".safety");
            Check.True(r.Ok, "restored: " + r.Error);
            Check.True(File.Exists(backup), "the backup is still there");
            Check.False(File.Exists(TestDb.FileOf(dal) + ".restoring"), "nothing left lying about");
            Check.Equal("K1A", Calls(TestDb.OpenCopy(TestDb.FileOf(dal)), id), "the log is the backup's");
            Check.Equal("K1A K1B", Calls(TestDb.OpenCopy(r.SafetyCopyPath), id), "the old log is whole");
        }

        [Test] public static void A_restore_that_fails_leaves_the_log_open_and_whole()
        {
            DataAccess dal = Evening(out long id, out string backup);
            string file = TestDb.FileOf(dal);

            // the backup cannot be read
            using (new FileStream(backup, FileMode.Open, FileAccess.Read, FileShare.None))
                Check.False(dal.RestoreFromBackup(backup, "never.bak").Ok, "a locked backup");
            // the safety copy cannot be made: a file of that name is there
            File.WriteAllText(file + ".taken", "x");
            Check.False(dal.RestoreFromBackup(backup, file + ".taken").Ok, "no safety copy");
            // the log itself is held by another program
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                Check.False(dal.RestoreFromBackup(backup, file + ".safety2").Ok, "the log is held");
            Check.False(dal.RestoreFromBackup(file + ".none", "never.bak").Ok, "no such backup");

            Check.False(File.Exists(file + ".restoring"), "nothing left lying about");
            Check.Equal("K1A K1B", Calls(dal, id), "every QSO is there");
            QSO q = dal.Insert(Q("K1C"));
            q.Name = "After";
            dal.Update(q);
            Check.Equal("After", dal.GetQSOsForLog(id).First(x => x.DXCall == "K1C").Name, "and logging and editing go on");
        }
    }
}
