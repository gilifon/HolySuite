using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using HolyParser;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Win32;
using System.Collections.Specialized;
using System.Net;
using System.Xml.Linq;
using System.Net.Http;
using DXCCManager;
using System.Diagnostics;
using System.Net.Cache;
using System.Globalization;
using Blue.Windows;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Documents;
using System.Net.NetworkInformation;
using System.Windows.Media;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Windows.Controls.Primitives;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using System.Data.SQLite;

namespace HolyLogger
{
    // Reading ADIF text: where the last whole record ends, cutting a text into records, the values of one
    // field, and a date as people read it.
    internal static class AdifText
    {
        // A FILE THAT IS NOT UTF-8 (2026-12-27): older programs write in the Windows letters of their
        // computer, and every Hebrew or accented letter came in as an unreadable mark, for good. A line that
        // is not good UTF-8 is read in this computer's Windows letters; the good lines stay as they are.
        internal static string ReadFile(string path)
        {
            try { return File.ReadAllText(path, new UTF8Encoding(false, true)); }
            catch (DecoderFallbackException) { }
            byte[] all = File.ReadAllBytes(path);
            return Decode(all, all.Length);
        }

        internal static string Decode(byte[] bytes, int count, Encoding windows = null)
        {
            var strict = new UTF8Encoding(false, true);
            try { return strict.GetString(bytes, 0, count); }
            catch (DecoderFallbackException) { }
            var sb = new StringBuilder(count);
            for (int from = 0; from < count; )
            {
                int nl = Array.IndexOf(bytes, (byte)'\n', from, count - from);
                int to = nl < 0 ? count : nl + 1;
                try { sb.Append(strict.GetString(bytes, from, to - from)); }
                catch (DecoderFallbackException) { sb.Append((windows ?? Encoding.Default).GetString(bytes, from, to - from)); }
                from = to;
            }
            return sb.ToString();
        }

        // The byte just after the last "<eor>" (any case) in the buffer, or -1 when there is none.
        internal static int LastEorEnd(byte[] buffer, int count)
        {
            for (int i = count - 5; i >= 0; i--)
            {
                if (buffer[i] == (byte)'<'
                    && (buffer[i + 1] | 0x20) == (byte)'e'
                    && (buffer[i + 2] | 0x20) == (byte)'o'
                    && (buffer[i + 3] | 0x20) == (byte)'r'
                    && buffer[i + 4] == (byte)'>')
                    return i + 5;
            }
            return -1;
        }

        internal static IEnumerable<string> SplitOnEor(string text)
        {
            int start = 0;
            while (start < text.Length)
            {
                int eor = text.IndexOf("<eor>", start, StringComparison.OrdinalIgnoreCase);
                if (eor < 0) yield break;
                yield return text.Substring(start, eor - start);
                start = eor + 5;
            }
        }

        internal static System.Text.RegularExpressions.Regex AdifFieldRegex(string field) =>
            new System.Text.RegularExpressions.Regex("<" + field + ":\\d+(?::[^>]*)?>([^<\\r\\n]*)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        internal static void CollectAdifFieldValues(System.Text.RegularExpressions.Regex rx, string text,
                                                   System.Collections.Generic.Dictionary<string, int> counts)
        {
            foreach (System.Text.RegularExpressions.Match m in rx.Matches(text))
            {
                string v = m.Groups[1].Value.Trim();
                if (v.Length == 0) continue;
                counts.TryGetValue(v, out int c);
                counts[v] = c + 1;
            }
        }

        internal static System.Collections.Generic.List<string> MostFrequentFirst(
            System.Collections.Generic.Dictionary<string, int> counts) =>
            counts.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList();

        // The two files this import leaves on the Desktop:
        //
        //   holylogger_import_report_<when>.txt   - what happened, in words: every record that did not
        //                                           make it, named, with the reason.
        //   holylogger_rejected_qsos_<when>.adi   - those same records, verbatim, as an ADIF file the
        //                                           operator can correct in any editor and import again.
        //
        // The pair is the point: the first says what is wrong, the second is the thing to fix. Import
        // matches a re-imported record against what is already in the log, so bringing the corrected
        // file back adds the missing contacts without duplicating anything.
        // An ADIF date (yyyyMMdd) as the day the operator reads everywhere else in this program.
        // Anything that is not a date is passed through rather than guessed at.
        internal static string FormatAdifDate(string adif)
        {
            string s = (adif ?? string.Empty).Trim();
            if (s.Length < 8) return s.Length == 0 ? "—" : s;
            DateTime d;
            return DateTime.TryParseExact(s.Substring(0, 8), "yyyyMMdd",
                       System.Globalization.CultureInfo.InvariantCulture,
                       System.Globalization.DateTimeStyles.None, out d)
                   ? d.ToString("dd-MM-yyyy")
                   : s;
        }
    }
}
