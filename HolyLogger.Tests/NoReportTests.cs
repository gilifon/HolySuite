using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // A contact from another program without a signal report was saved, and he was told that it was NOT (2026-12-27).
    public static class NoReportTests
    {
        [Test] public static void A_contact_without_a_report_is_saved_and_no_error_is_said()
        {
            DataAccess dal = TestDb.New();
            long id = dal.ActiveLogId = dal.CreateLog("Test log", "");
            QSO q = new HolyLogParser().ParseRawQSO("<call:5>K1ABC <qso_date:8>20261204 <time_on:6>123456 <band:3>20M <mode:2>CW <freq:6>14.025 <station_callsign:5>4X1AA <eor>");
            string error = null;
            QSO saved = null;
            try { saved = dal.Insert(q); } catch (System.Exception ex) { error = ex.Message; }
            System.Console.WriteLine("      in the log: " + dal.GetQSOsForLog(id).Count + ", error: " + (error ?? "none"));
            Check.Equal(1, dal.GetQSOsForLog(id).Count, "it is in the log");
            Check.Equal(null, error, "and no error is said");
            Check.Equal("K1ABC", saved.DXCall, "and it is given back");
        }

        [Test] public static void Only_what_must_be_there_is_enough()
        {
            DataAccess dal = TestDb.New();
            long id = dal.ActiveLogId = dal.CreateLog("Test log", "");
            QSO saved = dal.Insert(new QSO { MyCall = "4X1AA", DXCall = "K1ABC", Band = "20M", Mode = "CW", Freq = "14.025", Date = "20261204", Time = "100000" });
            Check.Equal("K1ABC", saved.DXCall, "given back");
            Check.Equal(1, dal.GetQSOsForLog(id).Count, "in the log");
        }
    }
}
