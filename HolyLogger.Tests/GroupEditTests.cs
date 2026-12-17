using System.Collections.Generic;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // GROUP EDIT (Log Workshop, DataAccess.UpdateMany). Many QSOs written back in one go; the log's
    // station callsign list follows, because it is read from the QSOs themselves.
    public static class GroupEditTests
    {
        static QSO Q(string my, string call, string time)
        {
            return new QSO
            {
                MyCall = my, DXCall = call, Date = "20261217", Time = time, Band = "20M", Mode = "CW",
                Freq = "14.025", RST_RCVD = "599", RST_SENT = "599", Comment = "", SRX = "", STX = "", Name = ""
            };
        }

        [Test] public static void A_typo_station_callsign_fixed_on_a_group_leaves_the_log_list()
        {
            DataAccess dal = TestDb.New();
            long log = dal.CreateLog("NER", "");
            dal.ActiveLogId = log;
            dal.SetCurrentLogCallsign(log, "4X1BQ");
            dal.RunInTransaction(() =>
            {
                dal.Insert(Q("4X1BQ", "K1AA", "100000"));
                dal.Insert(Q("4X1B", "K1BB", "100100"));
                dal.Insert(Q("4X1B", "K1CC", "100200"));
            });

            var calls = dal.GetCallsignsInLog(log).Select(u => u.Callsign).OrderBy(c => c).ToList();
            Check.Equal("4X1B,4X1BQ", string.Join(",", calls), "before: the typo is listed");

            var wrong = dal.GetQSOsForLog(log).Where(q => q.MyCall == "4X1B").ToList();
            Check.Equal(2, wrong.Count, "two typo QSOs");
            foreach (var q in wrong) q.MyCall = "4X1BQ";
            dal.UpdateMany(wrong);

            calls = dal.GetCallsignsInLog(log).Select(u => u.Callsign).ToList();
            Check.Equal("4X1BQ", string.Join(",", calls), "after: only the real callsign");
            Check.Equal(3, dal.GetQSOsForLog(log).Count(q => q.MyCall == "4X1BQ"), "all three saved");
        }

        [Test] public static void Other_fields_of_the_group_are_left_as_they_were()
        {
            DataAccess dal = TestDb.New();
            long log = dal.CreateLog("L", "");
            dal.ActiveLogId = log;
            dal.RunInTransaction(() =>
            {
                dal.Insert(Q("4X1BQ", "K1AA", "100000"));
                dal.Insert(Q("4X1BQ", "K1BB", "100100"));
            });

            var all = dal.GetQSOsForLog(log).ToList();
            foreach (var q in all) q.Operator = "4Z5SL";
            dal.UpdateMany(all);

            var back = dal.GetQSOsForLog(log).OrderBy(q => q.Time).ToList();
            Check.Equal("4Z5SL,4Z5SL", string.Join(",", back.Select(q => q.Operator)), "operator set");
            Check.Equal("K1AA,K1BB", string.Join(",", back.Select(q => q.DXCall)), "DX calls untouched");
            Check.Equal("100000,100100", string.Join(",", back.Select(q => q.Time)), "times untouched");
        }
    }
}
