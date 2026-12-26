using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // The "Paper QSL sent" tick (ADIF QSL_SENT): saved by an edit, taken off again, written to ADIF.
    public static class PaperSentTests
    {
        static QSO Q()
        {
            return new QSO
            {
                MyCall = "4X0TEST", DXCall = "W1AW", Date = "20261222", Time = "120000", Band = "20M", Mode = "SSB",
                Freq = "14.250", RST_RCVD = "59", RST_SENT = "59",
                Comment = "", SRX = "", STX = "", Name = ""
            };
        }

        [Test] public static void Paper_sent_is_saved_by_an_edit_and_can_be_taken_off()
        {
            DataAccess dal = TestDb.New();
            long log = dal.CreateLog("Test log", "");
            dal.ActiveLogId = log;
            QSO q = dal.Insert(Q());
            Check.False(q.PaperQslSent, "a new QSO has no tick");

            q.PaperQslSent = true;
            dal.Update(q);
            QSO saved = dal.GetQSOsForLog(log).Single();
            Check.True(saved.PaperQslSent, "ticked, saved and read back");
            Check.Equal(0, saved.PaperQslRcvd, "sent is not received");
            Check.True(Services.GenerateAdif(new[] { saved }).Contains("<qsl_sent:1>Y"), "in the ADIF file");

            saved.PaperQslSent = false;
            dal.Update(saved);
            Check.False(dal.GetQSOsForLog(log).Single().PaperQslSent, "taken off");
        }

        [Test] public static void An_untouched_tick_keeps_what_the_file_said()
        {
            QSO q = Q();
            q.QslSent = "R";
            q.PaperQslSent = false;
            Check.Equal("R", q.QslSent, "requested stays requested");
            q.QslSent = null;
            q.PaperQslSent = false;
            Check.True(q.QslSent == null, "blank stays blank");
        }
    }
}
