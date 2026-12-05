using System.Collections.Generic;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // THE STATE COMES WITH THE LOTW CONFIRMATION. Worked All States counts by the worked station's
    // state, most logs never held it, and LoTW sends it - so marking a QSO confirmed also writes it.
    public static class LotwStateTests
    {
        static QSO Q(string call, string state = "")
        {
            return new QSO
            {
                MyCall = "4X0TEST", DXCall = call, Date = "20261203", Time = "120000", Band = "20M", Mode = "CW",
                Freq = "14.025", RST_RCVD = "599", RST_SENT = "599", Comment = "", SRX = "", STX = "", Name = "",
                State = state,
            };
        }

        static DataAccess.LotwConfirmation Conf(string call, string state)
        {
            return new DataAccess.LotwConfirmation
            {
                Call = call, Band = "20M", Mode = "CW", QsoDate = "20261203", StationCallsign = "4X0TEST",
                QslRDate = "20261204", DxccCode = 291, State = state,
            };
        }

        [Test] public static void A_LoTW_confirmation_writes_its_state_into_the_QSO()
        {
            DataAccess dal = TestDb.New();
            long log = dal.CreateLog("Test log", "");
            dal.ActiveLogId = log;
            dal.Insert(Q("W1AAA"));            // no state in the log
            dal.Insert(Q("W6BBB", "NV"));      // the log says Nevada, LoTW says California
            dal.Insert(Q("W9CCC", "IL"));      // LoTW sends no state
            dal.Insert(Q("W4DDD", "FL"));      // not confirmed at all

            int marked = dal.MarkLotwConfirmed(new List<DataAccess.LotwConfirmation>
            {
                Conf("W1AAA", "ct"), Conf("W6BBB", "CA"), Conf("W9CCC", ""),
            });
            Check.Equal(3, marked, "QSOs marked");

            Dictionary<string, QSO> byCall = dal.GetQSOsForLog(log).ToDictionary(q => q.DXCall);
            Check.Equal("CT", byCall["W1AAA"].State, "an empty state is filled in, in capitals");
            Check.Equal("CA", byCall["W6BBB"].State, "LoTW's state wins over the log's");
            Check.Equal("IL", byCall["W9CCC"].State, "no state from LoTW: the log's own stays");
            Check.Equal("FL", byCall["W4DDD"].State, "an unconfirmed QSO is not touched");
            Check.Equal(1, byCall["W1AAA"].LotwQslRcvd, "and it is confirmed");
            Check.Equal(0, byCall["W4DDD"].LotwQslRcvd, "the unconfirmed one is not");
        }
    }
}
