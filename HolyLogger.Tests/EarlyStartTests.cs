using System;
using System.Collections.ObjectModel;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // THE LOG READ EARLY, BESIDE THE WINDOW BEING BUILT (EarlyStart.cs).
    // It may be shown only when it is exactly what an ordinary read would give at that moment.
    // In every other case the answer must be "nothing" - and then the window reads the log itself.
    public static class EarlyStartTests
    {
        static QSO Q(string call, string time, string band = "20M")
        {
            return new QSO
            {
                MyCall = "4X0TEST", DXCall = call, Date = "20261203", Time = time, Band = band, Mode = "CW",
                Freq = "14.025", RST_RCVD = "599", RST_SENT = "599", Comment = "", SRX = "", STX = "", Name = ""
            };
        }

        static DataAccess LogWith(int count, out long logId)
        {
            DataAccess dal = TestDb.New();
            logId = dal.CreateLog("Early test log", "");
            dal.ActiveLogId = logId;
            dal.RunInTransaction(() =>
            {
                for (int i = 0; i < count; i++)
                    dal.Insert(Q("K1E" + (char)('A' + i % 26) + (char)('A' + (i / 26) % 26), (10 + i / 60).ToString("00") + (i % 60).ToString("00") + "00"));
            });
            return dal;
        }

        static string Line(QSO q)
        {
            return q.id + "|" + q.DXCall + "|" + q.Date + "|" + q.Time + "|" + q.Band + "|" + q.Mode + "|" + q.Freq
                 + "|" + q.RST_RCVD + "|" + q.RST_SENT + "|" + q.MyCall + "|" + q.Comment + "|" + q.Name;
        }

        [Test] public static void The_early_read_is_the_same_log_an_ordinary_read_gives()
        {
            long log;
            DataAccess dal = LogWith(120, out log);
            EarlyStart.Forget();
            EarlyStart.Begin(() => dal, log);
            ObservableCollection<QSO> early = EarlyStart.TakeLog(dal);
            ObservableCollection<QSO> ordinary = dal.GetQSOsForLog(log);

            Check.True(early != null, "the early read was accepted");
            Check.Equal(ordinary.Count, early.Count, "number of contacts");
            Check.Equal(string.Join("\n", ordinary.Select(Line)), string.Join("\n", early.Select(Line)), "the contacts, in order");
        }

        [Test] public static void The_early_read_is_handed_over_once_only()
        {
            long log;
            DataAccess dal = LogWith(5, out log);
            EarlyStart.Forget();
            EarlyStart.Begin(() => dal, log);
            Check.True(EarlyStart.TakeLog(dal) != null, "first time");
            Check.True(EarlyStart.TakeLog(dal) == null, "second time gives nothing");
        }

        [Test] public static void The_early_read_is_not_used_when_another_log_is_the_active_one()
        {
            long logA;
            DataAccess dal = LogWith(8, out logA);
            long logB = dal.CreateLog("Second log", "");
            EarlyStart.Forget();
            EarlyStart.Begin(() => dal, logA);
            dal.ActiveLogId = logB;                       // the window chose the other log
            Check.True(EarlyStart.TakeLog(dal) == null, "a read of log A must not be shown as log B");
        }

        [Test] public static void The_early_read_is_not_used_when_a_contact_was_saved_after_it()
        {
            long log;
            DataAccess dal = LogWith(8, out log);
            EarlyStart.Forget();
            EarlyStart.Begin(() => dal, log);
            EarlyStart.WaitUntilRead();
            dal.Insert(Q("W9NEW", "235900"));             // written after the early read finished
            Check.True(EarlyStart.TakeLog(dal) == null, "the early read is one contact short");
        }

        [Test] public static void The_early_read_is_not_used_when_a_contact_was_deleted_after_it()
        {
            long log;
            DataAccess dal = LogWith(8, out log);
            var victim = dal.GetQSOsForLog(log)[0].id;
            EarlyStart.Forget();
            EarlyStart.Begin(() => dal, log);
            EarlyStart.WaitUntilRead();
            dal.Delete(victim);
            Check.True(EarlyStart.TakeLog(dal) == null, "the early read holds a contact that is gone");
        }

        [Test] public static void No_log_open_means_no_early_read()
        {
            long log;
            DataAccess dal = LogWith(3, out log);
            EarlyStart.Forget();
            EarlyStart.Begin(() => dal, DataAccess.NoLogId);
            dal.ActiveLogId = DataAccess.NoLogId;
            Check.True(EarlyStart.TakeLog(dal) == null, "nothing to hand over");
        }

        [Test] public static void A_database_that_cannot_be_opened_early_gives_nothing_and_does_not_throw()
        {
            long log;
            DataAccess dal = LogWith(3, out log);
            EarlyStart.Forget();
            EarlyStart.Begin(() => { throw new Exception("Failed to connect to DB: test"); }, log);
            Check.True(EarlyStart.TakeLog(dal) == null, "the window must open the database itself");
        }

        [Test] public static void Asking_with_no_early_read_started_gives_nothing()
        {
            long log;
            DataAccess dal = LogWith(3, out log);
            EarlyStart.Forget();
            Check.True(EarlyStart.TakeLog(dal) == null, "nothing was started");
        }
    }
}
