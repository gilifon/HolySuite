using System;
using System.IO;
using System.Linq;

namespace HolyLogger.Tests
{
    // BACKUP NOW, on a throwaway database: the file, the copies in two folders, and what is kept.
    public static class BackupNowTests
    {
        [Test] public static void Backup_now_saves_here_and_in_both_folders()
        {
            DataAccess dal = TestDb.New();
            dal.CreateLog("Backup test log", "");
            string root = Path.Combine(Path.GetDirectoryName(TestDb.FileOf(dal)), Guid.NewGuid().ToString("N"));
            string one = Path.Combine(root, "one"), two = Path.Combine(root, "two");

            // Five older ones and a daily backup: the daily one is never touched.
            Directory.CreateDirectory(one);
            for (int i = 1; i <= 5; i++) File.WriteAllText(Path.Combine(one, "logDB-2020-01-0" + i + "-120000.db"), "old");
            File.WriteAllText(Path.Combine(one, "logDB-2020-01-01.db"), "daily");

            // A folder that cannot be made (a file is in its place) must not stop the others.
            string bad = Path.Combine(root, "bad");
            File.WriteAllText(bad, "a file");

            var r = dal.BackupNow(new[] { one, bad, two });
            Check.True(r.File != null && File.Exists(r.File), "no backup: " + r.Error);
            Check.Equal(2, r.CopiedTo.Count);
            Check.Equal(bad, r.NotCopiedTo.Single());

            string name = Path.GetFileName(r.File);
            Check.True(File.Exists(Path.Combine(one, name)), "not in the first folder");
            Check.True(File.Exists(Path.Combine(two, name)), "not in the second folder");
            Check.Equal(DataAccess.BackupsNowToKeep, Directory.GetFiles(one, DataAccess.BackupNowPattern).Length);
            Check.True(File.Exists(Path.Combine(one, "logDB-2020-01-01.db")), "the daily backup was deleted");
            Check.Equal(0, Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories).Length);

            // The copy is a real database with the log in it.
            DataAccess copy = TestDb.OpenCopy(Path.Combine(two, name));
            Check.Equal(1L, TestDb.Scalar(copy, "SELECT count(*) FROM logs WHERE name = 'Backup test log'"));
        }
    }
}
