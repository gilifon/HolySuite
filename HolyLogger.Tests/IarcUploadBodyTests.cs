using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;

namespace HolyLogger.Tests
{
    // SENDING THE LOG TO IARC. The QSOs go as one form field holding JSON, 50 QSOs at a time. The
    // .NET class that used to pack the field refuses a value over 65,520 characters ("Invalid URI:
    // The Uri string is too long"), and a group of 50 QSOs is longer than that - so no log reached
    // IARC. MainWindow.FormBody packs the same field with no limit.
    public static class IarcUploadBodyTests
    {
        // What the server does with the body: split the pairs, '+' is a space, %XX are UTF-8 bytes.
        static Dictionary<string, string> Decode(HttpContent content)
        {
            string body = Encoding.ASCII.GetString(content.ReadAsByteArrayAsync().Result);
            var back = new Dictionary<string, string>();
            foreach (string pair in body.Split('&'))
            {
                int eq = pair.IndexOf('=');
                back[Uri.UnescapeDataString(pair.Substring(0, eq).Replace("+", " "))] =
                    Uri.UnescapeDataString(pair.Substring(eq + 1).Replace("+", " "));
            }
            return back;
        }

        const string Awkward = "[{\"name\":\"דן כצמן\",\"comment\":\"a+b & c=d 100% ~ok/\\\\ é\"}]";

        [Test] public static void The_server_reads_the_same_text_as_before()
        {
            var values = new Dictionary<string, string> { { "data", Awkward }, { "second field", "x y" } };

            var before = Decode(new FormUrlEncodedContent(values));
            var now = Decode(MainWindow.FormBody(values));

            Check.Equal(Awkward, now["data"], "the text arrives whole");
            Check.Equal(before["data"], now["data"], "same as the old packing");
            Check.Equal(before["second field"], now["second field"], "a second field too");
            Check.Equal("application/x-www-form-urlencoded",
                MainWindow.FormBody(values).Headers.ContentType.ToString(), "same content type as before");
        }

        // Only the 21 fields IARC's server reads are sent, under the server's own names.
        [Test] public static void Only_the_fields_the_IARC_server_reads_are_sent()
        {
            var qso = new HolyParser.QSO
            {
                MyCall = "4Z8NER", Operator = "4X6FB", STX = "H-10-TA", MyLocator = "KM72", DXLocator = "JO31",
                Freq = "21.028", Band = "15M", DXCall = "DL/UY5AB", RST_RCVD = "599", RST_SENT = "579",
                Date = "20261209", Time = "110221", Mode = "CW", SRX = "14", Comment = "it's a test",
                Name = "Slava Kovalev", Country = "Fed. Rep. of Germany", Continent = "EU",
                PROP_MODE = "SAT", SAT_NAME = "QO-100", SOAPBOX = "hello",
                // Not for IARC:
                Notes = "private note", Qth = "Berlin", CQZone = "14", QslVia = "bureau",
            };

            string json = MainWindow.IarcQsoJson(new[] { qso });

            Check.Equal("[{\"my_callsign\":\"4Z8NER\",\"operator\":\"4X6FB\",\"my_square\":\"H-10-TA\","
                + "\"my_locator\":\"KM72\",\"dx_locator\":\"JO31\",\"frequency\":\"21.028\",\"band\":\"15M\","
                + "\"dx_callsign\":\"DL/UY5AB\",\"rst_rcvd\":\"599\",\"rst_sent\":\"579\",\"date\":\"20261209\","
                + "\"time\":\"110221\",\"mode\":\"CW\",\"exchange\":\"14\",\"comment\":\"its a test\","
                + "\"name\":\"Slava Kovalev\",\"country\":\"Fed. Rep. of Germany\",\"continent\":\"EU\","
                + "\"prop_mode\":\"SAT\",\"sat_name\":\"QO-100\",\"soapbox\":\"hello\"}]", json);
            Check.Equal(21, MainWindow.IarcQsoFields.Length, "21 fields");

            string empty = MainWindow.IarcQsoJson(new[] { new HolyParser.QSO() });
            foreach (string field in MainWindow.IarcQsoFields)
                Check.True(empty.Contains("\"" + field + "\":"), "an empty QSO still carries " + field);
        }

        [Test] public static void A_group_of_50_QSOs_is_packed_whatever_its_length()
        {
            // One QSO as the program sends it is well over 1,300 characters; 50 of them here.
            var sb = new StringBuilder("[");
            for (int i = 0; i < 50; i++)
                sb.Append(i > 0 ? "," : "").Append("{\"my_callsign\":\"4Z8NER\",\"dx_callsign\":\"DL/UY5AB\",\"name\":\"Slava Kovalev\",\"comment\":\"")
                  .Append('x', 2000).Append("\"}");
            string json = sb.Append("]").ToString();
            Check.True(json.Length > 65520, "longer than the old limit");

            var back = Decode(MainWindow.FormBody(new Dictionary<string, string> { { "data", json } }));

            Check.Equal(json, back["data"], "the whole group arrives");
        }
    }
}
