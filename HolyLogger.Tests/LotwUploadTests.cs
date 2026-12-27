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
            return new LotwUploadResult { ExitCode = exit, Refused = LotwUploader.ReadRefused(text, "Home"), Uploaded = LotwUploader.ReadUploaded(text) };
        }

        [Test] public static void A_refused_QSO_is_not_marked_as_sent()
        {
            string once = Block(Date, "W1AAA") + Block(Grid, "W2BBB");
            // Read twice by TQSL because of the duplicate W3CCC, which is sent.
            LotwUploadResult r = R(9, Head + once + Block(Dupe, "W3CCC") + once + "Attempting to upload 3 QSOs\r\nFinal Status: Some QSOs suppressed(9)\r\n");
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

        const string End = "C:\\TrustedQSL\\holylogger_lotw.tq8: Log uploaded successfully with result:\r\nFile queued for processing\r\nFinal Status: Success(0)\r\n";

        // TQSL ends with 0 also when it refused some and the rest went (its own source; found before the release, 2026-12-27).
        [Test] public static void Refused_QSOs_are_seen_when_TQSL_says_success()
        {
            var three = new[] { Q("W1AAA"), Q("W2BBB"), Q("W3CCC") };
            List<QSO> sent;
            foreach (string reason in new[] { Date, Grid })
            {
                var r = R(0, Head + Block(reason, "W2BBB") + "Attempting to upload 2 QSOs\r\n" + End);
                Check.True(LotwUploader.SortOut(three, r, out sent), "known");
                Check.Equal("W1AAA,W3CCC", string.Join(",", sent.Select(q => q.DXCall)), "sent");
                Check.Equal(1, r.Refused.Count, "and he is told of the other");
            }
            Check.True(LotwUploader.SortOut(three, R(0, Head + Block(Date, "W1AAA") + Block(Grid, "W2BBB") + "Attempting to upload one QSO\r\n" + End), out sent), "one left");
            Check.Equal("W3CCC", string.Join(",", sent.Select(q => q.DXCall)), "sent");
            Check.False(LotwUploader.SortOut(three, R(0, Head + "Attempting to upload 2 QSOs\r\n" + End), out sent), "one is missing and not named");
            Check.Equal(0, sent.Count, "so none is marked");
        }

        // Duplicates are sent again. In another language their words are not known, the number is.
        [Test] public static void Duplicates_are_not_refused_in_any_language()
        {
            var two = new[] { Q("W1AAA"), Q("W2BBB") };
            string foreign = Head + Block("QSO bereits signiert", "W1AAA").Replace("on line", "in Zeile");
            LotwUploadResult r = R(0, foreign + "Versuche 2 QSOs hochzuladen\r\n" + End);
            List<QSO> sent;
            Check.True(LotwUploader.SortOut(two, r, out sent), "known");
            Check.Equal(2, sent.Count, "both went");
            Check.Equal(0, r.Refused.Count, "none is called refused");
            Check.True(LotwUploader.SortOut(new[] { Q("W1AAA") }, R(0, foreign + "Versuche ein QSO hochzuladen\r\n" + End), out sent), "one alone");
            Check.Equal(1, sent.Count, "it went");
            Check.True(LotwUploader.SortOut(new[] { Q("W1AAA"), Q("W\u00D81A") }, R(0, Head + Block(Date, "W?1A") + "Attempting to upload one QSO\r\n" + End), out sent), "an odd letter");
            Check.Equal("W1AAA", string.Join(",", sent.Select(q => q.DXCall)), "only the other went");
            Check.Equal(-1, LotwUploader.ReadUploaded(foreign + "Versuche ein QSO hochzuladen\r\n" + End), "no number to read");
            Check.Equal(-1, LotwUploader.ReadUploaded(""), "nothing to read");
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
                Check.Equal(1, run(0).Refused.Count, "0 = the upload went well, and one was still refused");
                string said = null;
                try { run(4); } catch (Exception ex) { said = ex.Message; }
                Check.True(said != null && said.Contains("KM72SU"), "an error is told: " + said);
            }
            finally { foreach (string f in Directory.GetFiles(dir)) File.Delete(f); Directory.Delete(dir); }
        }
    }
}
