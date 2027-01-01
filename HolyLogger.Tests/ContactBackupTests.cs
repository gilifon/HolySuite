using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // EVERY QSO SAVED AS IT IS LOGGED: the small file, the copies of it, a folder that is away, and a restore.
    public static class ContactBackupTests
    {
        static QSO Q(string call, string time)
        {
            return new QSO { MyCall = "4X0TEST", DXCall = call, Date = "20261226", Time = time, Band = "20M", Mode = "CW", Freq = "14.025",
                             RST_RCVD = "599", RST_SENT = "599", Comment = "Saved \u05e9\u05dc\u05d5\u05dd", SRX = "", STX = "", Name = "Jos\u00e9" };
        }

        static string NewFolder(DataAccess dal)
        {
            string f = Path.Combine(Path.GetDirectoryName(TestDb.FileOf(dal)), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(f);
            return f;
        }

        [Test] public static void A_folder_that_was_away_gets_everything_when_it_is_back()
        {
            DataAccess dal = TestDb.New();
            string local = NewFolder(dal), root = Path.Combine(NewFolder(dal), "drive"), own = Path.Combine(root, "PC");
            var day = new DateTime(2026, 12, 26, 20, 0, 0);
            File.WriteAllText(Path.Combine(local, "logDB-2026-12-26.db"), "daily");
            ContactBackup.AppendTo(local, day, "Main", Q("K1AAA", "180000"));

            File.WriteAllText(root, "in the way");   // the drive is away
            bool failed = false;
            try { ContactBackup.MirrorFolder(local, own); } catch (Exception) { failed = true; }
            Check.True(failed, "a folder that is away was not noticed");

            ContactBackup.AppendTo(local, day.AddMinutes(1), "Main", Q("K1BBB", "180100"));
            File.Delete(root);                       // and it is back
            ContactBackup.MirrorFolder(local, own);
            string file = Path.Combine(own, "QSOs-2026-12-26-Main.adi");
            Check.Equal(2, ContactBackup.Read(file, day).Count);
            Check.True(File.Exists(Path.Combine(own, "logDB-2026-12-26.db")), "the daily backup is not there");

            // cut off in the middle of a write: the rest is added, nothing twice
            byte[] all = File.ReadAllBytes(file);
            File.WriteAllBytes(file, all.Take(all.Length - 30).ToArray());
            ContactBackup.AppendTo(local, day.AddMinutes(2), "Main", Q("K1CCC", "180200"));
            ContactBackup.MirrorFolder(local, own);
            Check.Equal(3, ContactBackup.Read(file, day).Count);

            // the log folder was lost and begun again: what is in the extra folder is never written over
            File.Delete(Path.Combine(local, "QSOs-2026-12-26-Main.adi"));
            ContactBackup.AppendTo(local, day.AddMinutes(3), "Main", Q("K1DDD", "180300"));
            ContactBackup.MirrorFolder(local, own);
            Check.Equal(4, Directory.GetFiles(own, ContactBackup.Pattern).Sum(f => ContactBackup.Read(f, day).Count));
        }

        [Test] public static void Files_older_than_every_backup_are_forgotten()
        {
            string dir = NewFolder(TestDb.New());
            foreach (int d in new[] { 1, 2, 3 }) ContactBackup.AppendTo(dir, new DateTime(2026, 12, d), "Main", Q("K1AAA", "180000"));
            ContactBackup.ForgetOld(dir);
            Check.Equal(3, Directory.GetFiles(dir, ContactBackup.Pattern).Length);   // no backup there: all are kept
            File.WriteAllText(Path.Combine(dir, "logDB-2026-12-02.db"), "daily");
            ContactBackup.ForgetOld(dir);
            Check.Equal(2, Directory.GetFiles(dir, ContactBackup.Pattern).Length);
        }

        // Two computers in sync. One goes back to an older backup and adds the QSOs saved after it: both
        // end the same, with no QSO lost and none twice.
        [Test] public static void Restore_adds_the_later_qsos_and_the_sync_does_not_double_them()
        {
            var a = SyncSimulationTests.NewPc("A", 1);
            var b = SyncSimulationTests.NewPc("B", 2);
            string dir = NewFolder(a.Dal);

            a.Dal.Insert(Q("K1AAA", "180000"));
            SyncSimulationTests.SettleAll(a, b);

            string backup = Path.Combine(dir, "logDB-2026-12-26.db");
            a.Dal.CopyDatabaseTo(backup);
            var offsets = new Dictionary<string, long>(a.Offset);   // where A had read to: kept in the database
            var gens = new Dictionary<string, string>(a.Gen);

            var now = new DateTime(2026, 12, 26, 20, 0, 0);
            foreach (string call in new[] { "K1AAA", "K1BBB", "K1CCC" })
            {
                QSO q = Q(call, "180000");
                ContactBackup.AppendTo(dir, now, "Main", q);        // K1AAA is in the backup already
                if (call != "K1AAA") a.Dal.Insert(q);
            }
            b.Dal.Insert(Q("K1DDD", "181000"));
            SyncSimulationTests.SettleAll(a, b);
            Check.Equal(4L, TestDb.Scalar(b.Dal, "SELECT count(*) FROM qso"));

            var later = ContactBackup.NotIn(backup);
            Check.Equal("K1BBB,K1CCC", string.Join(",", later.Select(x => x.Qso.DXCall).OrderBy(x => x)));
            Check.Equal("Jos\u00e9", later[0].Qso.Name);
            Check.Equal("Saved \u05e9\u05dc\u05d5\u05dd", later[0].Qso.Comment);

            var r = a.Dal.RestoreFromBackup(backup, "before.bak");
            Check.True(r.Ok, r.Error);
            Check.Equal(2, a.Dal.AddSavedContacts(later));
            Check.Equal(3L, TestDb.Scalar(a.Dal, "SELECT count(*) FROM qso"));
            Check.Equal(1L, TestDb.Scalar(a.Dal, "SELECT count(*) FROM logs"));

            a.Offset.Clear(); foreach (var o in offsets) a.Offset[o.Key] = o.Value;
            a.Gen.Clear(); foreach (var g in gens) a.Gen[g.Key] = g.Value;
            SyncSimulationTests.SettleAll(a, b);
            Check.Equal(4L, TestDb.Scalar(a.Dal, "SELECT count(*) FROM qso"));
            Check.Equal(4L, TestDb.Scalar(b.Dal, "SELECT count(*) FROM qso"));
        }

        // Worked in the same minute once as 4Z4TL and once as 4X0L: two contacts, also when the two meet in a sync.
        [Test] public static void Two_computers_with_two_own_callsigns_keep_both_contacts()
        {
            var a = SyncSimulationTests.NewPc("A", 1);
            var b = SyncSimulationTests.NewPc("B", 2);
            QSO one = Q("K4GMH", "004400"), two = Q("K4GMH", "004400"), again = Q("K4GMH", "004400");
            one.MyCall = "4Z4TL"; two.MyCall = "4X0L"; again.MyCall = "4Z4TL";
            a.Dal.Insert(one);
            b.Dal.Insert(two);
            b.Dal.Insert(again);
            SyncSimulationTests.SettleAll(a, b);
            foreach (var pc in new[] { a, b })
                Check.Equal(101L, TestDb.Scalar(pc.Dal, "SELECT sum(my_callsign = '4Z4TL') + 100 * sum(my_callsign = '4X0L') FROM qso"), pc.Name);
        }
    }
}
