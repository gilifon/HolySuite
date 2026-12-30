using System;
using System.IO;
using System.Linq;
using System.Reflection;
using HolyParser;

namespace HolyLogger.Tests
{
    // The daily backup is read before it counts, and a damaged log never pushes out a good copy (2026-12-27).
    public static class DailyBackupTests
    {
        static readonly string Today = "logDB-" + DateTime.Now.ToString("yyyy-MM-dd") + ".db";

        // A log of its own in a folder of its own, with this many QSOs.
        static DataAccess NewLog(int qsos, out string dir)
        {
            string home = Path.Combine(Path.GetTempPath(), "HolyLoggerDaily", "daily-" + Guid.NewGuid().ToString("N"));
            dir = Path.Combine(home, "Backups");
            Directory.CreateDirectory(dir);
            DataAccess dal = TestDb.OpenCopy(Path.Combine(home, "logDB.db"));
            dal.ActiveLogId = dal.CreateLog("Test log", "");
            for (int i = 0; i < qsos; i++)
                dal.Insert(new QSO
                {
                    MyCall = "4X0TEST", DXCall = "K1" + (char)('A' + i % 26) + (char)('A' + i / 26 % 26), Date = "20261203", Time = "100000", Band = "20M", Mode = "CW",
                    Freq = "14.025", RST_RCVD = "599", RST_SENT = "599", Comment = new string('x', 200), SRX = "", STX = "", Name = ""
                });
            return dal;
        }

        static void AtStart(DataAccess dal) { typeof(DataAccess).GetMethod("BackupDatabaseDaily", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(dal, null); }

        static void Spoil(string file)
        {
            using (var f = new FileStream(file, FileMode.Open, FileAccess.ReadWrite))
            {
                var junk = Enumerable.Repeat((byte)0xA5, 4096).ToArray();
                for (long at = 4096; at + 4096 <= f.Length; at += 4096) { f.Position = at; f.Write(junk, 0, junk.Length); }
            }
        }

        static string[] Daily(string dir) { return Directory.GetFiles(dir, "logDB-*").Select(Path.GetFileName).OrderBy(n => n).ToArray(); }

        // Twelve older daily backups. Good ones, or ones that nobody can read.
        static void Older(DataAccess dal, string dir, bool good)
        {
            for (int i = 1; i <= 12; i++)
            {
                string f = Path.Combine(dir, "logDB-2020-01-" + i.ToString("00") + ".db");
                if (i == 1 || !good) dal.CopyDatabaseTo(f); else File.Copy(Path.Combine(dir, "logDB-2020-01-01.db"), f);
                if (!good) Spoil(f);
            }
        }

        static long Count(DataAccess dal) { return TestDb.Scalar(dal, "SELECT count(*) FROM qso"); }
        static void DeleteAll(DataAccess dal) { foreach (var l in dal.GetLogs()) dal.DeleteLog(l.Id); }

        // 4Z1TL, 2026-12-30: he deleted every log, and at the next start 139,890 QSOs were back.
        [Test] public static void An_empty_log_is_offered_its_backup_and_a_No_is_remembered()
        {
            DataAccess dal = NewLog(5, out string dir);
            string good = Path.Combine(dir, "logDB-2026-12-29.db");
            dal.CopyDatabaseTo(good);
            Check.True(dal.BackupToOffer() == null, "a log with QSOs is asked nothing");

            DeleteAll(dal);
            dal.CopyDatabaseTo(Path.Combine(dir, "logDB-2026-12-30.db"));
            Check.Equal(0L, Count(dal), "nothing comes back by itself");
            Check.Equal(good, dal.BackupToOffer(), "the newest that holds QSOs is offered");
            string q = MainWindow.PutBackQuestion(good);
            Check.True(q.Contains("29-12-2026") && q.Contains("5 QSOs"), q);

            Check.Equal(good, dal.BackupToOffer(), "no answer: asked again");
            dal.DoNotOfferAgain(good);
            Check.True(dal.BackupToOffer() == null, "after a No");
            Check.True(TestDb.OpenCopy(TestDb.FileOf(dal)).BackupToOffer() == null, "and at the next start");
            Check.True(File.Exists(good), "the backup is kept");

            // a database lost later is a new file, without the No in it
            DataAccess lost = TestDb.OpenCopy(Path.Combine(Path.GetDirectoryName(dir), "lost.db"));
            Check.Equal(good, lost.BackupToOffer(), "a lost log is asked about");
        }

        [Test] public static void A_Yes_brings_the_backup_back_and_logging_goes_on()
        {
            DataAccess dal = NewLog(5, out string dir);
            string good = Path.Combine(dir, "logDB-2026-12-29.db");
            dal.CopyDatabaseTo(good);
            DeleteAll(dal);
            Check.True(dal.PutTheLogBack(good) == null, "no fault");
            Check.Equal(5L, Count(dal), "the QSOs are back");
            Check.True(dal.BackupToOffer() == null, "and nothing more to ask");
            dal.ActiveLogId = dal.GetLogs().First().Id;
            dal.Insert(new QSO { MyCall = "4X0TEST", DXCall = "W1AW", Date = "20261230", Time = "100000", Band = "20M", Mode = "CW", Freq = "14.025",
                                 RST_RCVD = "599", RST_SENT = "599", Comment = "", SRX = "", STX = "", Name = "" });
            Check.Equal(6L, Count(dal), "logging goes on");
            Check.True(dal.PutTheLogBack(good + ".none") != null, "a backup that is not there is told");
            Check.Equal(6L, Count(dal), "and the log stays");
        }

        [Test] public static void A_new_user_is_asked_nothing()
        {
            DataAccess dal = NewLog(0, out string dir);
            Check.True(dal.BackupToOffer() == null, "no backups");
            dal.CopyDatabaseTo(Path.Combine(dir, "logDB-2026-12-29.db"));
            Check.True(dal.BackupToOffer() == null, "only empty ones");
        }

        [Test] public static void Empty_backups_do_not_push_out_the_last_one_with_QSOs()
        {
            DataAccess dal = NewLog(5, out string dir);
            string older = Path.Combine(dir, "logDB-2020-01-01.db"), good = Path.Combine(dir, "logDB-2020-01-02.db");
            dal.CopyDatabaseTo(older); File.Copy(older, good);
            DeleteAll(dal);
            string empty = Path.Combine(dir, "logDB-2020-02-01.db");
            dal.CopyDatabaseTo(empty);
            for (int i = 2; i <= 14; i++) File.Copy(empty, Path.Combine(dir, "logDB-2020-02-" + i.ToString("00") + ".db"));
            typeof(DataAccess).GetMethod("PruneDailyBackups", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { dir });
            Check.Equal(13, Daily(dir).Length, "twelve, and the one that is spared");
            Check.True(File.Exists(good) && !File.Exists(older), "the newest that holds QSOs is spared");

            // the same in an extra folder
            string own = Path.Combine(dir, "extra");
            Directory.CreateDirectory(own);
            File.Copy(good, Path.Combine(own, "logDB-2020-01-02.db"));
            foreach (string f in Directory.GetFiles(dir, "logDB-2020-02-*.db").OrderBy(f => f))
                DataAccess.CopyBackupToFolder(f, own, DataAccess.DailyBackupPattern, 3);
            Check.Equal(4, Daily(own).Length, "three, and the one that is spared");
            Check.True(File.Exists(Path.Combine(own, "logDB-2020-01-02.db")), "in the extra folder too");
        }

        [Test] public static void A_good_copy_becomes_the_backup_and_the_oldest_goes()
        {
            string dir;
            DataAccess dal = NewLog(30, out dir);
            Older(dal, dir, true);
            AtStart(dal);
            Check.True(File.Exists(Path.Combine(dir, Today + ".new")), "copied");
            Check.False(File.Exists(Path.Combine(dir, Today)), "not a backup before it was read");
            Check.Equal(13, Daily(dir).Length, "nothing deleted yet");
            AtStart(dal);
            Check.Equal(13, Daily(dir).Length, "a second start makes no second copy");

            var r = dal.CheckDailyBackup();
            Check.True(r.Made && DailyBackupCheck.Message(r) == null, "good, and nothing is said");
            Check.True(File.Exists(Path.Combine(dir, Today)), "it is a backup now");
            Check.Equal(12, Daily(dir).Length, "twelve are kept");
            Check.False(File.Exists(Path.Combine(dir, "logDB-2020-01-01.db")), "the oldest went");
            Check.Equal(null, DailyBackupCheck.FaultIn(Path.Combine(dir, Today), 30), "all QSOs are in it");
            Check.False(dal.CheckDailyBackup().Made, "and it is done once");
        }

        // Found before the release (2026-12-27): one leftover that is no log stopped every backup after it.
        [Test] public static void A_leftover_that_is_no_log_stops_nothing()
        {
            string dir;
            DataAccess dal = NewLog(30, out dir);
            string empty = Path.Combine(dir, "logDB-2020-02-01.db.new"), held = Path.Combine(dir, "logDB-2020-02-02.db.new");
            File.WriteAllBytes(empty, new byte[0]);
            dal.CopyDatabaseTo(held);
            AtStart(dal);
            using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))    // nobody can read this one now
            {
                var r = dal.CheckDailyBackup();
                Check.True(r.Made && DailyBackupCheck.Message(r) == null, "today's is made");
            }
            Check.True(File.Exists(Path.Combine(dir, Today)), "it is there");
            Check.False(File.Exists(empty) || File.Exists(Path.Combine(dir, "logDB-2020-02-01.db")), "the empty one is gone and is no backup");
            dal.CheckDailyBackup();
            Check.True(File.Exists(Path.Combine(dir, "logDB-2020-02-02.db")), "the other is taken the next time");
        }

        [Test] public static void A_bad_copy_of_a_good_log_is_made_again()
        {
            string dir;
            DataAccess dal = NewLog(200, out dir);
            AtStart(dal);
            Spoil(Path.Combine(dir, Today + ".new"));
            var r = dal.CheckDailyBackup();
            Check.True(r.Made && DailyBackupCheck.Message(r) == null, "made again quietly");
            Check.Equal(null, DailyBackupCheck.FaultIn(Path.Combine(dir, Today), 200), "and it is whole");
        }

        [Test] public static void A_damaged_log_deletes_no_backup_and_is_told()
        {
            foreach (bool good in new[] { true, false })
            {
                string dir;
                DataAccess dal = NewLog(200, out dir);
                Older(dal, dir, good);
                AtStart(dal);
                Spoil(Path.Combine(dir, Today + ".new"));
                bool pruned = false;
                var r = DailyBackupCheck.Run(dir, Today, 200, null, f => { dal.CopyDatabaseTo(f); Spoil(f); }, () => pruned = true);
                Check.False(r.Made || pruned, "no backup added, none deleted");
                Check.Equal(12, Daily(dir).Length, "the older ones are all there and the bad one is not");
                string said = DailyBackupCheck.Message(r);
                Check.True(said.Contains(good ? "12 January 2020" : "No good backup"), said);
            }
        }

        [Test] public static void Missing_QSOs_are_noticed()
        {
            string dir;
            DataAccess dal = NewLog(30, out dir);
            AtStart(dal);
            string copy = Path.Combine(dir, Today + ".new");
            Check.Equal(null, DailyBackupCheck.FaultIn(copy, 30), "all there");
            Check.True(DailyBackupCheck.FaultIn(copy, 31) != null, "one is missing");
        }

        [Test] public static void No_room_is_told_and_tried_again()
        {
            string dir;
            DataAccess dal = NewLog(3, out dir);
            var r = DailyBackupCheck.Run(dir, Today, -1, "disk full", f => { throw new IOException("There is not enough space on the disk."); }, () => { });
            Check.True(r.Damage == null && DailyBackupCheck.Message(r).Contains("not enough space"), "told why");
            Check.Equal(0, Daily(dir).Length, "nothing half made is left");
            r = DailyBackupCheck.Run(dir, Today, -1, "it was busy", dal.CopyDatabaseTo, () => { });
            Check.True(r.Made && File.Exists(Path.Combine(dir, Today)), "made when it can be");
            Check.False(DailyBackupCheck.Run(dir, "logDB-2031-01-01.db", -1, null, dal.CopyDatabaseTo, () => { }).Made, "a first start has nothing to copy");
        }

        [Test] public static void Yesterdays_unread_copy_is_read_today()
        {
            string dir;
            DataAccess dal = NewLog(200, out dir);
            dal.CopyDatabaseTo(Path.Combine(dir, "logDB-2020-02-01.db.new"));
            dal.CopyDatabaseTo(Path.Combine(dir, "logDB-2020-02-02.db.new"));
            Spoil(Path.Combine(dir, "logDB-2020-02-02.db.new"));
            DailyBackupCheck.Run(dir, Today, -1, null, dal.CopyDatabaseTo, () => { });
            Check.Equal("logDB-2020-02-01.db", string.Join(" ", Daily(dir)), "the good one is a backup, the bad one is gone");
        }

        [Test] public static void An_odd_value_is_not_damage()
        {
            foreach (string s in new[] { "NULL value in qso.band", "NUMERIC value in qso.date", "TEXT value in qso.x", "CHECK constraint failed in qso" })
                Check.True(DailyBackupCheck.OnlyAboutAValue(s), s);
            foreach (string s in new[] { "*** in database main ***\nPage 7: btreeInitPage() returns error code 11", "wrong # of entries in index a", "database disk image is malformed" })
                Check.False(DailyBackupCheck.OnlyAboutAValue(s), s);
        }
    }
}
