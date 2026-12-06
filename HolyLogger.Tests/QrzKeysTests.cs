using System.Linq;

namespace HolyLogger.Tests
{
    // OTHER CALLSIGNS' QRZ LOGBOOKS. One QRZ key opens one logbook of one callsign, so a log that holds
    // an older callsign's QSOs needs that logbook's key to download its confirmations.
    public static class QrzKeysTests
    {
        [Test] public static void Keys_are_kept_and_read_back_and_half_typed_rows_are_dropped()
        {
            string stored = QrzKeys.Format(new[]
            {
                new QrzKeyRow { Callsign = " 4x6zq ", ApiKey = " AAAA-BBBB-CCCC-DDDD\r\n" },
                new QrzKeyRow { Callsign = "4Z5SL", ApiKey = "" },
                new QrzKeyRow { Callsign = "", ApiKey = "1111-2222-3333-4444" },
                null,
            });
            Check.Equal("4X6ZQ=AAAA-BBBB-CCCC-DDDD", stored, "one whole row, cleaned");

            var back = QrzKeys.Parse(stored + ";;rubbish;=X;4X1ZQ=EEEE-FFFF-0000-1111");
            Check.Equal(2, back.Count, "two rows read back");
            Check.Equal("4X6ZQ", back[0].Callsign);
            Check.Equal("AAAA-BBBB-CCCC-DDDD", back[0].ApiKey);
            Check.Equal("4X1ZQ", back[1].Callsign);
        }

        [Test] public static void Only_the_keys_of_callsigns_in_the_log_are_asked()
        {
            var rows = QrzKeys.Parse("4X6ZQ=K1;4Z5SL=K2;4X1ZQ=MAIN;4X6ZQ/P=K1");
            var stations = CallsignIdentity.StationsOfLog("4X1ZQ", new[] { "4X1ZQ", "4X6ZQ/P" });

            var picked = QrzKeys.ForStations(rows, stations, "MAIN");

            Check.Equal(1, picked.Count, "4X6ZQ only: 4Z5SL is not in the log, MAIN is the main key, K1 once");
            Check.Equal("K1", picked.Single().ApiKey);
        }
    }
}
