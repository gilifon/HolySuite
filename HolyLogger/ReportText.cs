using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Win32;
using System.Collections.Specialized;
using System.Threading;
using System.Net;
using System.Xml.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using DXCCManager;
using HolyParser;
using System.Diagnostics;
using System.Net.Cache;
using System.Globalization;
using Blue.Windows;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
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
    // Laying out the text of a report: a text centred or padded to a width, one summary row, and the size
    // of a file in words.
    internal static class ReportText
    {
        // Centres a value in a fixed-width report column. The summary's two number columns sit under
        // headings much wider than the numbers ("NUMBER OF CASES" over a 7), and a right-justified
        // column of small numbers hugs the far edge of its heading instead of sitting beneath it.
        internal static string Centred(string s, int width)
        {
            if (s == null) s = "";
            if (s.Length >= width) return s;
            int left = (width - s.Length) / 2;
            return new string(' ', left) + s + new string(' ', width - s.Length - left);
        }

        // One cell of a report table: padded to its column, cut with an ellipsis when it will not fit.
        // Cutting matters more than showing every letter - one long value would otherwise push every
        // column after it out of line for that row alone, and a table that stops lining up is not one.
        // The Log Fixer's report has its own copy: these two files are read side by side and are meant
        // to look alike, but neither should have to reach into the other for a helper this small.
        internal static string Pad(string text, int width)
        {
            string s = string.IsNullOrWhiteSpace(text) ? string.Empty : text.Trim();
            if (s.Length >= width) return s.Substring(0, Math.Max(1, width - 2)) + "… ";
            return s.PadRight(width);
        }

        // A line of the summary: what it is, how many, and what to do about it.
        internal static string SummaryRow(string label, int count, string tail)
        {
            return "  " + label.PadRight(27) + count.ToString("N0").PadLeft(9)
                 + (string.IsNullOrEmpty(tail) ? string.Empty : "   " + tail);
        }

        // "12.4 MB" / "873 KB" - the size the operator sees in Explorer, for the file the report names.
        internal static string FileSizeText(string path)
        {
            try
            {
                long b = new System.IO.FileInfo(path).Length;
                if (b >= 1024L * 1024L) return (b / (1024.0 * 1024.0)).ToString("N1") + " MB";
                if (b >= 1024L) return (b / 1024.0).ToString("N0") + " KB";
                return b.ToString("N0") + " bytes";
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }
    }
}
