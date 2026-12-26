using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // A QSO that TQSL refuses must never be marked as sent to LoTW (2026-12-26). The texts are as TQSL prints them.
    public static class LotwUploadTests
    {
        static QSO Q(string call, string time = "120000")
        {
            return new QSO { MyCall = "4X0TEST", DXCall = call, Date = "20261203", Time = time, Band = "20M", Mode = "CW", Freq = "14.025" };
        }

        static string Block(string message, string call, string time = "120000")
        {
            return message + " on line 5\r\nCALL: " + call + "\r\nQSO_DATE: 20261203\r\nTIME_ON: " + time
                + "\r\nBAND: 20M\r\nFREQ: 14.025\r\nMODE: CW\r\nSTATION_CALLSIGN: 4X0TEST\r\n";
        }

        const string Head = "TQSL Version 2.8.6 [v2.8.6]\r\nSigning using Callsign 4X0TEST, DXCC Entity ISRAEL\r\n\r\n";
        const string Date = "QSO date is not within the date range specified on your Callsign Certificate";
        const string Grid = "Station Location does not match QSO details\r\nThe Station Location 'Gridsquare' has value 'km72or' while QSO has 'KM72SU'";
        const string Dupe = "Duplicate QSO detected";

        static LotwUploadResult R(int exit, string text)
        {
            return new LotwUploadResult { ExitCode = exit, Refused = exit == 0 ? new List<LotwRefusal>() : LotwUploader.ReadRefused(text, "Home") };
        }

        [Test] public static void A_refused_QSO_is_not_marked_as_sent()
        {
            string once = Block(Date, "W1AAA") + Block(Grid, "W2BBB");
            // Read twice by TQSL because of the duplicate W3CCC, which is sent.
            LotwUploadResult r = R(9, Head + once + Block(Dupe, "W3CCC") + once + "Attempting to upload 2 QSOs\r\nFinal Status: Some QSOs suppressed(9)\r\n");
            Check.Equal(2, r.Refused.Count, "refused");
            Check.Equal(Date, r.Refused[0].Reason, "the reason");
            Check.True(r.Refused[1].Reason.Contains("KM72SU") && r.Refused[1].Reason.Contains("locator"), r.Refused[1].Reason);
            List<QSO> sent;
            Check.True(LotwUploader.SortOut(new[] { Q("W1AAA"), Q("W2BBB"), Q("W3CCC"), Q("W4DDD"), Q("W1AAA", "130000") }, r, out sent), "known");
            Check.Equal("W3CCC,W4DDD,W1AAA", string.Join(",", sent.Select(q => q.DXCall)), "sent");
        }

        [Test] public static void All_sent_none_sent_and_not_known()
        {
            var two = new[] { Q("W1AAA"), Q("W2BBB") };
            List<QSO> sent;
            Check.True(LotwUploader.SortOut(two, R(0, Head + Block(Dupe, "W1AAA")), out sent), "0");
            Check.Equal(2, sent.Count, "all went");
            Check.True(LotwUploader.SortOut(two, R(8, Head + Block(Date, "W1AAA") + Block(Date, "W2BBB")), out sent), "8");
            Check.Equal(0, sent.Count, "none went");
            Check.False(LotwUploader.SortOut(two, R(9, Head), out sent), "TQSL named none");
            Check.Equal(0, sent.Count, "so none is marked");
            Check.False(LotwUploader.SortOut(two, R(9, Head + Block(Date, "K9ZZZ")), out sent), "TQSL named one that is not there");
            Check.Equal(0, sent.Count, "so none is marked");
        }

        // The whole way with a program in TQSL's place: its text and its exit code come back as they should.
        [Test] public static void The_answer_of_the_program_is_read()
        {
            string dir = Path.Combine(Path.GetTempPath(), "HolyLotw-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string say = Path.Combine(dir, "say.txt"), tqsl = Path.Combine(dir, "tqsl.cmd");
            try
            {
                File.WriteAllText(say, Head + Block(Grid, "W2BBB"));
                Func<int, LotwUploadResult> run = exit =>
                {
                    File.WriteAllText(tqsl, "@type \"" + say + "\" 1>&2\r\n@exit " + exit + "\r\n");
                    return LotwUploader.SignAndUploadAsync(tqsl, "Home", "", Path.Combine(dir, "x.adi")).GetAwaiter().GetResult();
                };
                Check.Equal(1, run(9).Refused.Count, "some went");
                Check.Equal(1, run(8).Refused.Count, "none went");
                Check.Equal(0, run(0).Refused.Count, "all went");
                string said = null;
                try { run(4); } catch (Exception ex) { said = ex.Message; }
                Check.True(said != null && said.Contains("KM72SU"), "an error is told: " + said);
            }
            finally { foreach (string f in Directory.GetFiles(dir)) File.Delete(f); Directory.Delete(dir); }
        }
    }
}
