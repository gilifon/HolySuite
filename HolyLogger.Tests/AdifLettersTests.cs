using System;
using System.IO;
using System.Text;
using HolyParser;

namespace HolyLogger.Tests
{
    // Contact files from programs that count bytes, or that do not write UTF-8 (2026-12-27).
    public static class AdifLettersTests
    {
        const string Head = "<call:5>K1ABC<qso_date:8>20261204<time_on:6>123456<band:3>20M<mode:2>CW<station_callsign:5>4X1AA";
        static QSO Parse(string rest) { return new HolyLogParser().ParseRawQSO(Head + rest); }

        [Test] public static void A_length_in_bytes_is_read_right()
        {
            QSO q = Parse("<name:5>Jos\u00e9<comment:12>\u05e9\u05dc\u05d5\u05dd 73!<rst_sent:3>599");
            Check.Equal("Jos\u00e9", q.Name, "the name");
            Check.Equal("\u05e9\u05dc\u05d5\u05dd 73!", q.Comment, "the comment");
            Check.Equal("599", q.RST_SENT, "the next field");
        }

        [Test] public static void A_length_in_bytes_at_the_end_of_the_record_loses_nothing()
        {
            Check.Equal("Jos\u00e9", Parse("<name:5>Jos\u00e9").Name, "the name");
            Check.True(Parse("<country:8>T\u00fcrkiye") != null, "the QSO is not rejected");
        }

        [Test] public static void A_length_in_letters_is_read_as_before()
        {
            QSO q = Parse("<name:4>Jos\u00e9 <comment:8>\u05e9\u05dc\u05d5\u05dd 73!<rst_sent:3>599");
            Check.Equal("Jos\u00e9", q.Name, "the name");
            Check.Equal("\u05e9\u05dc\u05d5\u05dd 73!", q.Comment, "the comment");
            Check.Equal("599", q.RST_SENT, "the next field");
        }

        [Test] public static void Only_wrong_lengths_are_changed()
        {
            foreach (string s in new[] {
                "<name:4>Jose<comment:3>abc", "<name:4>Jos\u00e9 junk <band:3>20M", "<comment:9>\u05e9\u05dc a < b c<band:3>20M",
                "<name:50>Jos\u00e9", "<name:4>Jos\u00e9", "\u05e9", "<notes:0><name:4>Jos\u00e9" })
                Check.Equal(s, HolyLogParser.LengthsInLetters(s), "not touched: " + s);
            Check.Equal("<x_a:4>Jos\u00e9<band:3>20M", HolyLogParser.LengthsInLetters("<x_a:5>Jos\u00e9<band:3>20M"), "a field not known here");
            Check.Equal("<name:2>\ud83d\ude00<band:3>20M", HolyLogParser.LengthsInLetters("<name:4>\ud83d\ude00<band:3>20M"), "a letter of four bytes");
        }

        // What HolyLogger writes, it reads back.
        [Test] public static void Our_own_file_comes_back_the_same()
        {
            QSO q = Parse("<name:4>Jos\u00e9<comment:4>\u05e9\u05dc\u05d5\u05dd");
            string adif = Services.GenerateAdif(new[] { q });
            QSO back = new HolyLogParser().ParseRawQSO(adif.Substring(adif.IndexOf("<eoh>", StringComparison.OrdinalIgnoreCase) + 5));
            Check.Equal(q.Name, back.Name, "the name");
            Check.Equal(q.Comment, back.Comment, "the comment");
        }

        // A file for the operator names the newest ADIF version; what the services are sent keeps the old one.
        [Test] public static void The_file_names_the_newest_ADIF_version()
        {
            QSO q = Parse("<name:4>Dave");
            string file = Services.GenerateAdif(new[] { q }, null, true), upload = Services.GenerateAdif(new[] { q });
            Check.True(file.StartsWith("HolyLogger ADIF export\r\n<adif_ver:5>3.1.8\r\n<programid:10>HolyLogger"), "the file: " + file.Substring(0, 40));
            Check.True(upload.StartsWith("<adif_ver:5>3.1.4\r\n<programid:10>HolyLogger"), "the upload: " + upload.Substring(0, 40));
        }

        [Test] public static void A_file_in_Windows_letters_is_read()
        {
            Encoding hebrew = Encoding.GetEncoding(1255);
            string first = "<name:4>\u05e9\u05dc\u05d5\u05dd<eor>\r\n", second = "<name:5>David<eor>\r\n";
            byte[] all = hebrew.GetBytes(first + second);
            Check.Equal(first + second, AdifText.Decode(all, all.Length, hebrew), "Windows letters");
            // one bad line does not spoil the good ones
            byte[] good = Encoding.UTF8.GetBytes(first), bad = hebrew.GetBytes(first);
            var mixed = new byte[good.Length + bad.Length];
            good.CopyTo(mixed, 0); bad.CopyTo(mixed, good.Length);
            Check.Equal(first + first, AdifText.Decode(mixed, mixed.Length, hebrew), "both lines");
        }

        [Test] public static void A_UTF8_file_is_read_as_before()
        {
            string path = Path.Combine(Path.GetTempPath(), "letters-" + Guid.NewGuid().ToString("N") + ".adi"), text = "<name:4>\u05e9\u05dc\u05d5\u05dd<eor>\r\n";
            try
            {
                foreach (var e in new Encoding[] { new UTF8Encoding(false), new UTF8Encoding(true), Encoding.Unicode })
                {
                    File.WriteAllText(path, text, e);
                    Check.Equal(File.ReadAllText(path, Encoding.UTF8), AdifText.ReadFile(path), "the same as before");
                    Check.Equal(text, AdifText.ReadFile(path), "right");
                }
            }
            finally { File.Delete(path); }
        }
    }
}
