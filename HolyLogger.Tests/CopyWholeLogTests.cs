using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // COPY WHOLE LOG INTO ANOTHER LOG (Log Manager right-click, DataAccess.CopyWholeLog). Every QSO of
    // one log goes into another; a QSO the target already has is skipped. Each test makes its own new
    // database with TestDb.New().
    public static class CopyWholeLogTests
    {
        static QSO Q(string call, string time, string band = "20M")
        {
            return new QSO
            {
                MyCall = "4X0TEST", DXCall = call, Date = "20261208", Time = time, Band = band, Mode = "CW",
                Freq = "14.025", RST_RCVD = "599", RST_SENT = "599", Comment = "", SRX = "", STX = "", Name = ""
            };
        }

        static void Fill(DataAccess dal, long log, params QSO[] qsos)
        {
            dal.ActiveLogId = log;
            dal.RunInTransaction(() => { foreach (QSO q in qsos) dal.Insert(q); });
        }

        [Test] public static void Every_QSO_is_copied_and_the_source_is_left_alone()
        {
            DataAccess dal = TestDb.New();
            long a = dal.CreateLog("Source", "");
            long b = dal.CreateLog("Target", "");
            Fill(dal, a, Q("K1AA", "100000"), Q("K1BB", "100100"), Q("K1CC", "100200"));

            int skipped;
            int copied = dal.CopyWholeLog(a, b, out skipped);

            Check.Equal(3, copied, "copied");
            Check.Equal(0, skipped, "skipped");
            Check.Equal(3, dal.GetQsoCountForLog(a), "source still has its QSOs");
            Check.Equal(3, dal.GetQsoCountForLog(b), "target got them");
            var calls = dal.GetQSOsForLog(b).Select(q => q.DXCall).OrderBy(c => c).ToList();
            Check.Equal("K1AA,K1BB,K1CC", string.Join(",", calls), "the same contacts");
        }

        [Test] public static void A_QSO_the_target_already_has_is_not_copied_again()
        {
            DataAccess dal = TestDb.New();
            long a = dal.CreateLog("Source", "");
            long b = dal.CreateLog("Target", "");
            Fill(dal, a, Q("K1AA", "100000"), Q("K1BB", "100100"));
            Fill(dal, b, Q("K1AA", "100000"));

            int skipped;
            int copied = dal.CopyWholeLog(a, b, out skipped);
            Check.Equal(1, copied, "copied");
            Check.Equal(1, skipped, "already there");
            Check.Equal(2, dal.GetQsoCountForLog(b), "target");

            // Run again: nothing new.
            copied = dal.CopyWholeLog(a, b, out skipped);
            Check.Equal(0, copied, "copied the second time");
            Check.Equal(2, skipped, "already there the second time");
            Check.Equal(2, dal.GetQsoCountForLog(b), "target after the second run");
        }

        [Test] public static void A_contest_log_can_be_the_target()
        {
            DataAccess dal = TestDb.New();
            long a = dal.CreateLog("General", "");
            long c = dal.CreateLog("Contest", "CQ-WW-CW");
            Fill(dal, a, Q("K1AA", "100000"));

            int skipped;
            Check.Equal(1, dal.CopyWholeLog(a, c, out skipped), "copied into the contest log");
            Check.Equal(1, dal.GetQsoCountForLog(c), "contest log");
        }

        [Test] public static void The_copies_are_independent_of_the_originals()
        {
            DataAccess dal = TestDb.New();
            long a = dal.CreateLog("Source", "");
            long b = dal.CreateLog("Target", "");
            Fill(dal, a, Q("K1AA", "100000"), Q("K1BB", "100100"));

            int skipped;
            dal.CopyWholeLog(a, b, out skipped);

            // Deleting an original leaves its copy, and deleting a copy leaves its original.
            var src = dal.GetQSOsForLog(a).First(q => q.DXCall == "K1AA");
            dal.Delete(src.id);
            var dst = dal.GetQSOsForLog(b).First(q => q.DXCall == "K1BB");
            dal.Delete(dst.id);

            Check.Equal("K1BB", string.Join(",", dal.GetQSOsForLog(a).Select(q => q.DXCall)), "source after the deletes");
            Check.Equal("K1AA", string.Join(",", dal.GetQSOsForLog(b).Select(q => q.DXCall)), "target after the deletes");
        }

        [Test] public static void Only_the_selected_QSOs_are_copied()
        {
            DataAccess dal = TestDb.New();
            long a = dal.CreateLog("Source", "");
            long b = dal.CreateLog("Target", "");
            Fill(dal, a, Q("K1AA", "100000"), Q("K1BB", "100100"), Q("K1CC", "100200"));

            var picked = dal.GetQSOsForLog(a).Where(q => q.DXCall != "K1BB").ToList();
            Check.Equal(a, dal.GetLogIdsOfQsos(picked).Single(), "the log they come from");

            int skipped;
            Check.Equal(2, dal.CopyQsosToLog(picked, b, out skipped), "copied");
            var calls = dal.GetQSOsForLog(b).Select(q => q.DXCall).OrderBy(c => c).ToList();
            Check.Equal("K1AA,K1CC", string.Join(",", calls), "target");
            Check.Equal(3, dal.GetQsoCountForLog(a), "source untouched");
        }

        [Test] public static void A_log_is_never_copied_into_itself()
        {
            DataAccess dal = TestDb.New();
            long a = dal.CreateLog("Source", "");
            Fill(dal, a, Q("K1AA", "100000"));

            int skipped;
            Check.Equal(0, dal.CopyWholeLog(a, a, out skipped), "copied");
            Check.Equal(1, dal.GetQsoCountForLog(a), "log unchanged");
        }
    }
}
