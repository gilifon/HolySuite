using System;
using System.IO;
using HolyParser;

namespace HolyLogger.Tests
{
    // A CONTACT FROM WSJT-X OR JTDX KEEPS THE LOCATOR THE STATION SENT (2027-01-01). It has no name, so QRZ is asked, and
    // the home locator QRZ gave used to take the place of the one that was sent.
    public static class UdpLocatorTests
    {
        static string After(string grid, string name, string qrzName, string qrzGrid)
        {
            Func<string, string, string> field = (tag, v) => v == null ? "" : "<" + tag + ":" + v.Length + ">" + v + " ";
            QSO q = new HolyLogParser().ParseRawQSO("<call:5>K1ABC " + field("gridsquare", grid) + field("name", name)
                + "<mode:3>FT8 <rst_sent:3>-10 <rst_rcvd:3>-12 <qso_date:8>20261203 <time_on:6>120000 <band:3>20m <freq:9>14.074500 <station_callsign:7>4X0TEST <eor>");
            Check.Equal("K1ABC", q.DXCall, "the record was read");
            MainWindow.FillSentQso(q, qrzName, qrzGrid);
            return q.Name + "|" + q.DXLocator;
        }

        [Test] public static void The_locator_that_was_sent_stays()
        {
            Check.Equal("Bob|KM72", After("KM72", null, "Bob", "FN42aa"), "the name from QRZ, the locator from the air");
            Check.Equal("Bob|FN42aa", After(null, null, "Bob", "FN42aa"), "none was sent: QRZ's is used");
            Check.Equal("Bob|FN42aa", After("AA00JJ", null, "Bob", "FN42aa"), "AA00JJ is none");
            Check.Equal("|KM72", After("KM72", null, "", ""), "no answer, no change");
            Check.Equal("Robert|KM72", After("KM72", "Robert", "Bob", "FN42aa"), "what the program sent is never replaced");
        }

        [Test] public static void The_reader_of_such_contacts_uses_this()
        {
            string dir = Environment.GetEnvironmentVariable("HOLY_SRC");
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
            string all = File.ReadAllText(Path.Combine(dir, "MainWindow.Udp.cs"));
            int start = all.IndexOf("Task LogQsoFromUdp(", StringComparison.Ordinal), end = all.IndexOf("internal static void FillSentQso", StringComparison.Ordinal);
            string body = all.Substring(start, end - start);
            Check.True(body.Contains("FillSentQso(qso, qrzName, qrzGrid)") && !body.Contains("qso.DXLocator ="), "LogQsoFromUdp writes no locator by itself");
        }
    }
}
