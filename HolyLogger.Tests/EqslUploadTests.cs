using System;
using System.Text.RegularExpressions;
using HolyParser;

namespace HolyLogger.Tests
{
    // WHAT IS SENT TO eQSL AND HOW ITS ANSWER IS READ. Nothing here goes on the internet: only the
    // text that would be sent is built and looked at. The name and password are made up.
    public static class EqslUploadTests
    {
        static QSO SampleQso()
        {
            return new QSO
            {
                MyCall = "4X1AA", DXCall = "K1ABC", Date = "20261204", Time = "123456",
                Band = "20M", Mode = "CW", RST_SENT = "599", RST_RCVD = "579"
            };
        }

        [Test] public static void The_answer_of_eQSL_is_read_as_added_refused_or_unknown()
        {
            // 1 = in eQSL (added now, or was there already), 2 = refused, 0 = cannot tell.
            Check.Equal(0, EqslUpload.ClassifyEqslResponse(null));
            Check.Equal(0, EqslUpload.ClassifyEqslResponse("   "));
            Check.Equal(0, EqslUpload.ClassifyEqslResponse("<html>hello</html>"));

            Check.Equal(1, EqslUpload.ClassifyEqslResponse("Result: 1 out of 1 records added"));
            Check.Equal(1, EqslUpload.ClassifyEqslResponse("RESULT: 3 OUT OF 5 RECORDS ADDED"));
            Check.Equal(1, EqslUpload.ClassifyEqslResponse("Warning: Duplicate. Result: 0 out of 1 records added"));
            Check.Equal(1, EqslUpload.ClassifyEqslResponse("Result: 0 out of 1 records added - already in the log"));

            Check.Equal(2, EqslUpload.ClassifyEqslResponse("Warning: Bad record: no band. Result: 0 out of 1 records added"));
            Check.Equal(2, EqslUpload.ClassifyEqslResponse("Error: no match on user. Result: 0 out of 1 records added"));
            Check.Equal(2, EqslUpload.ClassifyEqslResponse("The file was rejected"));
            Check.Equal(2, EqslUpload.ClassifyEqslResponse("Bad record"));

            Check.Equal(0, EqslUpload.ClassifyEqslResponse("Result: 0 out of 1 records added"), "nothing added and no reason given");
            Check.Equal(0, EqslUpload.ClassifyEqslResponse("Error: no such user"), "an error with no count");
        }

        [Test] public static void The_QTH_nickname_goes_in_just_before_the_end_of_the_record()
        {
            string plain = EqslUpload.BuildEqslAdif(SampleQso(), null);
            Check.True(plain.Contains("<call:5>K1ABC"), "the QSO is in the text");
            Check.False(plain.ToLowerInvariant().Contains("app_eqsl_qth_nickname"), "no nickname, no nickname field");
            Check.Equal(plain, EqslUpload.BuildEqslAdif(SampleQso(), "  "), "a blank nickname is no nickname");

            string with = EqslUpload.BuildEqslAdif(SampleQso(), "Home QTH");
            const string tag = "<app_eqsl_qth_nickname:8>Home QTH";
            int at = with.IndexOf(tag, StringComparison.Ordinal);
            Check.True(at > 0, "the nickname field is there");
            Check.True(with.Substring(at + tag.Length).StartsWith("<eor>", StringComparison.OrdinalIgnoreCase), "and the end of the record follows it");
            Check.Equal(plain, with.Remove(at, tag.Length), "nothing else is changed");
        }

        [Test] public static void The_address_for_one_QSO_carries_name_password_and_the_QSO_safely()
        {
            string url = EqslUpload.BuildEqslUrl(SampleQso(), "4X1AA/P", "p&w 1", "Home");
            const string head = "https://www.eQSL.cc/qslcard/ImportADIF.cfm?EQSL_USER=4X1AA%2FP&EQSL_PSWD=p%26w%201&ADIFData=";
            Check.True(url.StartsWith(head, StringComparison.Ordinal), "the start of the address: " + url.Substring(0, Math.Min(url.Length, 120)));
            string data = url.Substring(head.Length);
            Check.False(data.Contains("<") || data.Contains(" ") || data.Contains("&"), "the QSO text is escaped");
            Check.Equal(EqslUpload.BuildEqslAdif(SampleQso(), "Home"), Uri.UnescapeDataString(data), "and it is the same QSO text");
        }

        [Test] public static void The_upload_form_has_name_password_and_the_file()
        {
            using (var form = EqslUpload.BuildEqslUploadForm("4X1AA", "made-up-word", "<call:5>K1ABC<eor>"))
            {
                string type = form.Headers.ContentType.ToString();
                Match m = Regex.Match(type, "^multipart/form-data; boundary=(----HolyLogger[0-9a-f]{32})$");
                Check.True(m.Success, "the form type, with its dividing line not in quotes: " + type);

                string body = form.ReadAsStringAsync().Result;
                string line = "--" + m.Groups[1].Value;
                string nl = "\r\n";
                Check.Equal(
                    line + nl + "Content-Disposition: form-data; name=\"EQSL_USER\"" + nl + nl + "4X1AA" + nl +
                    line + nl + "Content-Disposition: form-data; name=\"EQSL_PSWD\"" + nl + nl + "made-up-word" + nl +
                    line + nl + "Content-Type: application/octet-stream" + nl +
                    "Content-Disposition: form-data; name=\"Filename\"; filename=\"holylogger.adi\"" + nl + nl +
                    "<call:5>K1ABC<eor>" + nl +
                    line + "--" + nl,
                    body, "the whole form");
            }
        }
    }
}
