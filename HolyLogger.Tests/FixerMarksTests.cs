using System.Collections.Generic;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // Every kind of problem has its own mark (his design, 2026-12-31).
    public static class FixerMarksTests
    {
        const string A = "Wrong continent", B = "Frequency is outside the ham bands";

        [Test] public static void Each_kind_has_its_own_mark()
        {
            string m = FixerMarks.With(null, A, 1, true);
            m = FixerMarks.With(m, B, 2, false);
            Check.Equal(1, FixerMarks.Of(m, A), "fixed");
            Check.Equal(2, FixerMarks.Of(m, B), "approved");
            Check.Equal(0, FixerMarks.Of(m, "No mode"), "not answered");
            Check.True(!FixerMarks.HasOpen(m), "nothing open");
            Check.Equal(0, FixerMarks.Of(null, A), "empty");
            Check.True(!FixerMarks.Any(FixerMarks.With(null, A, 2, true), 1), "an open problem is not a fixed one");
        }

        [Test] public static void Fixing_one_problem_leaves_the_other_on_the_list()
        {
            var q = new QSO { ReviewState = 0 };
            q.FixerMarks = LogVerifierWindow.MarksAfter(q, A, 1, true); q.ReviewState = 1;
            Check.True(!LogVerifierWindow.IsSettled(q, B), "the other problem is still shown");
            Check.True(!LogVerifierWindow.IsSettled(q, A), "wrong again: he decides");
            Check.True(LogFixerScopeWindow.Matches(q, FixerScope.NeverChecked), "a problem is still open");
            Check.True(LogFixerScopeWindow.Matches(q, FixerScope.Fixed), "and it was fixed");

            q.FixerMarks = LogVerifierWindow.MarksAfter(q, B, 2, false); q.ReviewState = 2;
            Check.True(LogVerifierWindow.IsSettled(q, B), "approved");
            Check.True(!LogVerifierWindow.IsSettled(q, A), "the approval was not about this one");
            Check.True(!LogFixerScopeWindow.Matches(q, FixerScope.NeverChecked), "all answered");
            Check.True(LogFixerScopeWindow.Matches(q, FixerScope.Fixed) && LogFixerScopeWindow.Matches(q, FixerScope.Approved), "in both lists");
        }

        // An approval of an older version does not say what it was about, so it goes on hiding the whole QSO.
        [Test] public static void An_old_approval_is_kept_after_a_new_answer()
        {
            var q = new QSO { ReviewState = 2 };
            q.FixerMarks = LogVerifierWindow.MarksAfter(q, LogVerifierWindow.SubmodeRepeats, 1, false); q.ReviewState = 1;
            Check.True(LogVerifierWindow.IsSettled(q, A), "still approved");
        }

        [Test] public static void The_marks_are_kept_in_the_database()
        {
            var dal = TestDb.New();
            long log = dal.CreateLog("Marks", "", "4X0TEST", null);
            dal.ActiveLogId = log;
            foreach (string c in new[] { "K1AA", "K1AB" })
                dal.Insert(new QSO { DXCall = c, MyCall = "4X0TEST", Date = "20260101", Time = "120000", Band = "20M", Mode = "CW", Freq = "14.010" });
            QSO one = dal.GetQSOsForLog(log).First(q => q.DXCall == "K1AA");
            string m = FixerMarks.With(null, A, 1, true);
            dal.SetFixerMarks(new[] { new KeyValuePair<int, string>(one.id, m) });
            Check.Equal(m, dal.GetQSOsForLog(log).First(q => q.DXCall == "K1AA").FixerMarks, "saved");
            Check.True(string.IsNullOrEmpty(dal.GetQSOsForLog(log).First(q => q.DXCall == "K1AB").FixerMarks), "only that one");
            dal.SetFixerMarks(new[] { new KeyValuePair<int, string>(one.id, null) });
            Check.True(string.IsNullOrEmpty(dal.GetQSOsForLog(log).First(q => q.DXCall == "K1AA").FixerMarks), "cleared");
        }
    }
}
