using System.Collections.Generic;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // A FULL CHECK NEVER WIPES WHAT IT CANNOT PUT BACK. A friend's log held his whole history - 4X1ZQ
    // now, 4X6ZQ before - with eQSL ticks for both from the import. "Get All eQSL Confirmations" read
    // only 4X1ZQ's In Box, but cleared the whole log first: 80 m fell from 103 confirmed QSOs to 15.
    // The clear now reaches only the station callsigns the download brought confirmations for.
    public static class ConfirmationClearTests
    {
        static QSO Q(string myCall, string call, int eqsl)
        {
            return new QSO
            {
                MyCall = myCall, DXCall = call, Date = "20261203", Time = "120000", Band = "80M", Mode = "CW",
                Freq = "3.525", RST_RCVD = "599", RST_SENT = "599", Comment = "", SRX = "", STX = "", Name = "",
                EqslQslRcvd = eqsl,
            };
        }

        static DataAccess.LotwConfirmation Conf(string station, string call)
        {
            return new DataAccess.LotwConfirmation
            {
                Call = call, Band = "80M", Mode = "CW", QsoDate = "20261203", StationCallsign = station,
                QslRDate = "20261204",
            };
        }

        [Test] public static void A_full_check_keeps_the_ticks_of_a_callsign_it_did_not_download()
        {
            DataAccess dal = TestDb.New();
            long log = dal.CreateLog("Whole history", "");
            dal.ActiveLogId = log;
            // Brought in the way an ADIF import brings them, ticks and all.
            dal.InsertBatch(new[]
            {
                Q("4X1ZQ", "DL1AAA", 1),     // confirmed, and eQSL still says so
                Q("4X1ZQ", "F1BBB", 1),      // ticked before, eQSL no longer sends it
                Q("4X6ZQ", "G3CCC", 1),      // the old callsign: no account, never downloaded
                Q("4X6ZQ/P", "I1DDD", 1),    // the old callsign portable: the same station
            });
            Check.Equal(4, dal.GetQSOsForLog(log).Count(q => q.EqslQslRcvd == 1), "all four ticked before the check");

            List<DataAccess.LotwConfirmation> unmatched;
            dal.MarkEqslConfirmed(new List<DataAccess.LotwConfirmation> { Conf("4X1ZQ", "DL1AAA") },
                                  true, out unmatched);

            Dictionary<string, QSO> byCall = dal.GetQSOsForLog(log).ToDictionary(q => q.DXCall);
            Check.Equal(1, byCall["DL1AAA"].EqslQslRcvd, "downloaded again: ticked");
            Check.Equal(0, byCall["F1BBB"].EqslQslRcvd, "the downloaded callsign is rebuilt from the download");
            Check.Equal(1, byCall["G3CCC"].EqslQslRcvd, "a callsign not downloaded keeps its tick");
            Check.Equal(1, byCall["I1DDD"].EqslQslRcvd, "and so does its portable form");
        }

        [Test] public static void A_download_speaks_for_each_station_once_by_identity()
        {
            var spoken = DataAccess.StationsSpokenFor(new[]
            {
                Conf("4X1ZQ", "A"), Conf("4x1zq/p", "B"), Conf("", "C"), Conf(null, "D"), Conf("4X6ZQ", "E"),
            });

            Check.Equal(2, spoken.Count, "two stations");
            Check.True(spoken.Contains("4X1ZQ"), "4X1ZQ, its portable form included");
            Check.True(spoken.Contains("4X6ZQ"), "4X6ZQ");
        }
    }
}
