using System;
using System.Collections.Generic;
using System.Linq;

namespace HolyLogger.Tests
{
    // WHICH CONFIRMATIONS BELONG TO A LOG. A download (LoTW, QRZ, eQSL, Club Log) answers for a whole
    // account; only the confirmations of the stations this log holds may be kept. A log imported from
    // another program holds every callsign the operator ever had, and a full download clears the
    // log's marks first - so a callsign wrongly left out loses all its confirmations.
    public static class ConfirmationScopeTests
    {
        [Test] public static void A_log_answers_to_every_callsign_its_QSOs_were_made_under()
        {
            var stations = CallsignIdentity.StationsOfLog("4X1ZQ", new[] { "4X1ZQ", "4X6ZQ", "4X6ZQ/P", "", null });

            Check.True(CallsignIdentity.IsStationOfLog("4X1ZQ", stations), "the log's own callsign");
            Check.True(CallsignIdentity.IsStationOfLog("4X6ZQ", stations), "the older callsign in its QSOs");
            Check.True(CallsignIdentity.IsStationOfLog("4x6zq/p", stations), "a stroke and small letters");
            Check.True(CallsignIdentity.IsStationOfLog("4X6ZQ/M", stations), "another stroke of the same station");
        }

        [Test] public static void A_station_the_log_does_not_hold_is_left_out()
        {
            var stations = CallsignIdentity.StationsOfLog("4X1ZQ", new[] { "4X1ZQ", "4X6ZQ" });

            Check.True(!CallsignIdentity.IsStationOfLog("4Z5SL", stations), "another operator");
            Check.True(!CallsignIdentity.IsStationOfLog("OK/4X1ZQ", stations), "a visit abroad is its own station");
            Check.True(!CallsignIdentity.IsStationOfLog("", stations), "no callsign");
        }

        [Test] public static void A_log_with_no_QSOs_still_answers_to_its_own_callsign()
        {
            var stations = CallsignIdentity.StationsOfLog("4Z5SL/6", null);

            Check.True(CallsignIdentity.IsStationOfLog("4Z5SL", stations), "the base callsign");
            Check.Equal(1, stations.Count);
        }
    }
}
