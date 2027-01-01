using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HolyParser;

namespace HolyLogger.Tests
{
    // THE LOG FIXER BESIDE THE OTHER WINDOWS (4X1ZQ, 2027-01-01): a QSO changed or deleted in another window while the
    // internet is asked for an hour is never written over, and the check can be stopped and says how long it still takes.
    public static class LogFixerBesideTests
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly Type W = typeof(LogVerifierWindow);
        static T Get<T>(object w, string n) { return (T)W.GetField(n, Any).GetValue(w); }
        static void Set(object w, string n, object v) { W.GetField(n, Any).SetValue(w, v); }

        static QSO Q(string call) => new QSO { DXCall = call, Name = "Bob", Country = "Germany", DxccCode = 230, Date = "20261203", Time = "120000", Band = "20M",
                                               Freq = "14.2", Mode = "SSB", MyCall = "4X0TEST" };

        [Test] public static void What_was_changed_or_deleted_meanwhile_is_taken_from_the_log()
        {
            DataAccess dal = TestDb.New();
            long log = dal.CreateLog("Test", "", "4X0TEST", null);
            dal.ActiveLogId = log;
            foreach (string c in new[] { "DL1AA", "DL2BB", "DL3CC" }) dal.Insert(Q(c));
            List<QSO> mine = dal.GetQSOsForLog(log).OrderBy(q => q.DXCall).ToList();

            var w = (LogVerifierWindow)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(W);
            Set(w, "_qsos", mine);
            Set(w, "_outdated", new HashSet<QSO>());
            Set(w, "_seenVersion", DataAccess.ContentVersion);
            Set(w, "_stamps", mine.ToDictionary(q => q, LogVerifierWindow.Stamp));

            var old = LogVerifierWindow.ReadAgain;
            LogVerifierWindow.ReadAgain = dal.ReadAgain;
            try
            {
                QSO other = dal.GetQSOsForLog(log).First(q => q.DXCall == "DL1AA");      // the object of another window
                other.Name = "Hans";
                other.Comment = "new";
                dal.Update(other);
                dal.Delete(mine[1].id);

                Check.True(((Task<bool>)W.GetMethod("CatchUp", Any).Invoke(w, null)).Result, "read");
                Check.Equal("DL1AA Hans new, DL3CC Bob ", string.Join(", ", Get<List<QSO>>(w, "_qsos").Select(q => q.DXCall + " " + q.Name + " " + q.Comment)));
                Check.Equal("DL1AA,DL2BB", string.Join(",", Get<HashSet<QSO>>(w, "_outdated").Select(q => q.DXCall).OrderBy(c => c)));

                // What Fix writes now keeps what he typed in the other window.
                QSO fixedOne = Get<List<QSO>>(w, "_qsos")[0];
                fixedOne.Country = "Fed. Rep. of Germany";
                dal.Update(fixedOne);
                Check.Equal("Hans", dal.GetQSOsForLog(log).First(q => q.DXCall == "DL1AA").Name);
            }
            finally { LogVerifierWindow.ReadAgain = old; }
        }

        [Test] public static void A_log_that_cannot_be_read_says_no()
        {
            var w = (LogVerifierWindow)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(W);
            QSO q = Q("DL1AA");
            q.id = 7;
            Set(w, "_qsos", new List<QSO> { q });
            Set(w, "_outdated", new HashSet<QSO>());
            Set(w, "_seenVersion", -2L);
            var old = LogVerifierWindow.ReadAgain;
            LogVerifierWindow.ReadAgain = ids => { throw new InvalidOperationException("test"); };
            try { Check.False(((Task<bool>)W.GetMethod("CatchUp", Any).Invoke(w, null)).Result, "not read"); }
            finally { LogVerifierWindow.ReadAgain = old; }
        }

        // A field added to the QSO later and forgotten here would be written back old.
        [Test] public static void Every_field_of_a_QSO_is_looked_at()
        {
            var known = new HashSet<string>(Get<PropertyInfo[]>(null, "Contents").Concat(Get<PropertyInfo[]>(null, "Known2")).Select(p => p.Name));
            // Not read from the log (an import's own notes, the carried fields), or worked out from another field.
            var left = new HashSet<string>("id,IsIsraeli,IsValid,DXCC,HASH,ERROR,IsAllowWARC,QrzLogId,FileLotwSent,FileEqslSent,FileQrzSent,FileClublogSent,MyCallGuessed,PaperQslConfirmed,PaperQslSent,ExtraAdif,LogName,IsPicked".Split(','));
            Check.Equal("", string.Join(",", typeof(QSO).GetProperties().Where(p => p.CanWrite && p.GetSetMethod() != null && !known.Contains(p.Name) && !left.Contains(p.Name)).Select(p => p.Name)));

            foreach (PropertyInfo p in Get<PropertyInfo[]>(null, "Contents"))
            {
                QSO a = Q("DL1AA"), b = Q("DL1AA");
                long was = LogVerifierWindow.Stamp(a);
                p.SetValue(b, p.PropertyType == typeof(string) ? "77" : (object)77);
                Check.False(LogVerifierWindow.Stamp(b) == was, p.Name);
                LogVerifierWindow.TakeValues(b, a);
                Check.Equal(LogVerifierWindow.Stamp(b), LogVerifierWindow.Stamp(a), p.Name);
            }
            QSO none = Q("DL1AA"), empty = Q("DL1AA");
            none.Comment = null;
            empty.Comment = "";
            Check.Equal(LogVerifierWindow.Stamp(none), LogVerifierWindow.Stamp(empty), "nothing is nothing");
        }

        [Test] public static void The_time_left_follows_the_speed_of_now()
        {
            var p = new LogVerifierWindow.Pace();
            p.Add(1, 4);
            Check.Equal(null, p.SecondsLeft(17145), "too early to say");
            for (int s = 2; s <= 300; s++) p.Add(s, 4 * s);                     // 4 a second
            Check.Equal("About 67 minutes left", LogVerifierWindow.TimeLeft(p.SecondsLeft(17145).Value));
            for (int s = 301; s <= 600; s++) p.Add(s, 1200 + 2 * (s - 300));    // then half of it
            Check.Equal(Math.Round((17145 - 1800) / 2.0), Math.Round(p.SecondsLeft(17145).Value));
            Check.Equal("About 2 hours and 8 minutes left", LogVerifierWindow.TimeLeft(p.SecondsLeft(17145).Value));
            Check.Equal("2 h 8 min left, 52 min left", LogVerifierWindow.ShortTime(7672) + ", " + LogVerifierWindow.ShortTime(3100));
            Check.Equal("Less than a minute left", LogVerifierWindow.TimeLeft(20));
        }

        [Test] public static void Stop_and_a_dead_connection_end_the_asking()
        {
            var w = new LogVerifierWindow.LocatorWatch();
            w.StopNow();
            Check.Equal(LogVerifierWindow.LocatorStop.ByHim, w.Stop);

            w = new LogVerifierWindow.LocatorWatch { Names = true };
            var failed = new MainWindow.QrzAnswer { Failed = true };
            for (int i = 1; i < LogVerifierWindow.LocatorWatch.FailedInARow; i++) w.Add(failed);
            Check.Equal(LogVerifierWindow.LocatorStop.None, w.Stop);
            w.Add(new MainWindow.QrzAnswer { Found = true });
            for (int i = 1; i < LogVerifierWindow.LocatorWatch.FailedInARow; i++) w.Add(failed);
            Check.Equal(LogVerifierWindow.LocatorStop.None, w.Stop, "an answer between them");
            w.Add(failed);
            Check.Equal(LogVerifierWindow.LocatorStop.NoInternet, w.Stop);
        }
    }
}
