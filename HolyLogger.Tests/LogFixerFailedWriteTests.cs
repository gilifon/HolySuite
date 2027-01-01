using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HolyParser;

namespace HolyLogger.Tests
{
    // A FIX THAT FAILS (2027-01-01): the database is taken back, and the QSOs in memory - the ones on the screen - must be as they
    // were too. The database is made to refuse one QSO, in the middle of the work.
    public static class LogFixerFailedWriteTests
    {
        static QSO Q(string call, string time) => new QSO { MyCall = "4X0TEST", DXCall = call, Date = "20261203", Time = time, Band = "20M", Mode = "CW", Freq = "14.025", Country = "Old", Name = "Bob" };

        static string All(QSO q) => string.Join("|", typeof(QSO).GetProperties().Where(p => p.CanRead && p.GetIndexParameters().Length == 0).Select(p => p.Name + "=" + p.GetValue(q)));

        static DataAccess Log(out List<QSO> qsos, params QSO[] put)
        {
            DataAccess dal = TestDb.New();
            long log = dal.CreateLog("A", "", "4X0TEST", null); dal.ActiveLogId = log;
            foreach (QSO q in put) dal.Insert(q);
            qsos = dal.GetQSOsForLog(log).OrderBy(q => q.Time).ToList();
            return dal;
        }

        static void Sql(DataAccess dal, string sql)
        {
            using (var cmd = new System.Data.SQLite.SQLiteCommand(sql, SyncSimulationTests.Con(dal))) cmd.ExecuteNonQuery();
        }

        static void Change(DataAccess dal, List<QSO> qsos)
        {
            foreach (QSO q in qsos) { q.Country = "New"; q.DxccCode = 291; q.DXLocator = "FN42"; q.Name = ""; dal.Update(q); }
        }

        [Test] public static void The_QSOs_on_screen_go_back_with_the_log()
        {
            List<QSO> qsos;
            DataAccess dal = Log(out qsos, Q("K1AAA", "120000"), Q("K1BBB", "120100"), Q("K1CCC", "120200"));
            var before = qsos.Select(All).ToList();
            var heard = 0; qsos[0].PropertyChanged += (s, e) => heard++;
            Sql(dal, "CREATE TEMP TRIGGER no BEFORE UPDATE ON qso WHEN OLD.Id = " + qsos[2].id + " BEGIN SELECT RAISE(ABORT, 'disk is full'); END");

            string said = null;
            try { LogVerifierWindow.WriteAllOrNone(dal, qsos, () => Change(dal, qsos)); } catch (Exception ex) { said = ex.Message; }
            Check.True(said != null && said.Contains("disk is full"), "he is told why: " + said);
            for (int i = 0; i < 3; i++) Check.Equal(before[i], All(qsos[i]), "memory " + i);
            Check.Equal("Old Old Old", string.Join(" ", dal.GetQSOsForLog(dal.ActiveLogId).Select(q => q.Country)), "the log");

            Sql(dal, "DROP TRIGGER no");
            LogVerifierWindow.WriteAllOrNone(dal, qsos, () => Change(dal, qsos));
            Check.Equal("New New New", string.Join(" ", qsos.Select(q => q.Country)), "and when it works, the new values stay");
            Check.Equal("New New New", string.Join(" ", dal.GetQSOsForLog(dal.ActiveLogId).Select(q => q.Country)));
        }

        [Test] public static void A_duplicate_that_cannot_be_deleted_is_told_and_left_alone()
        {
            List<QSO> qsos;
            QSO a = Q("K1AAA", "120000"), b = Q("K1AAA", "120010"), c = Q("K2BBB", "130000"), d = Q("K2BBB", "130010");
            b.State = "MA"; d.State = "NY";
            DataAccess dal = Log(out qsos, a, b, c, d);
            List<DupGroup> groups = DuplicateScan.Find(qsos).OrderBy(g => g.Keep.Time).ToList();
            Check.Equal(2, groups.Count);
            foreach (DupGroup g in groups) g.KeepThis(g.Members.Single(q => q.Time.EndsWith("00")));
            string before = All(groups[0].Keep);
            Sql(dal, "CREATE TEMP TRIGGER no BEFORE DELETE ON qso WHEN OLD.Id = " + groups[0].Extras.Single().id + " BEGIN SELECT RAISE(ABORT, 'no'); END");

            var args = new object[] { groups, dal, 0 };
            var gone = (List<QSO>)typeof(LogVerifierWindow).GetMethod("DeleteExtras", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);
            Check.Equal("1 gone, 1 failed", gone.Count + " gone, " + args[2] + " failed");
            Check.Equal(before, All(groups[0].Keep), "the one that failed: as it was");
            Check.Equal("NY", groups[1].Keep.State, "the other one is joined");
            Check.Equal(3, dal.GetQSOsForLog(dal.ActiveLogId).Count);

            Check.Equal("1 duplicate contact deleted from the log.\n1 duplicate contact could not be deleted, and is still in the log.", LogVerifierWindow.DeletedText(1, 1));
            Check.Equal("2 duplicate contacts deleted from the log.", LogVerifierWindow.DeletedText(2, 0));
            Check.Equal("", LogVerifierWindow.DeletedText(0, 0));
        }

        // Every write of the Log Fixer goes that way.
        [Test] public static void No_other_way_of_writing_in_the_Log_Fixer()
        {
            string src = Environment.GetEnvironmentVariable("HOLY_SRC");
            if (string.IsNullOrEmpty(src)) return;
            string text = File.ReadAllText(Directory.GetFiles(src, "LogVerifierWindow.xaml.cs", SearchOption.AllDirectories).First());
            Check.Equal(2, text.Split(new[] { "RunInTransaction(" }, StringSplitOptions.None).Length, "once, inside WriteAllOrNone");
        }
    }
}
