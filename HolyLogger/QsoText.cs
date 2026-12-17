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
    // A QSO as text and as a moment in time: the copy-to-clipboard line, the date and time as shown, and
    // how long ago it was.
    internal static class QsoText
    {
        // Builds an aligned, label-friendly text block of the full QSO record for the clipboard.
        internal static string BuildQsoClipboardText(QSO qso)
        {
            if (qso == null) return string.Empty;

            var sb = new StringBuilder();
            void Add(string label, string value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    sb.AppendLine(label.PadRight(11) + ": " + value.Trim());
            }

            string freq = (qso.Freq ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(freq)) freq += " MHz";

            Add("Callsign", qso.DXCall);
            Add("Name", qso.Name);
            Add("Country", qso.Country);
            Add("CQ Zone", qso.CQZone);
            Add("ITU Zone", qso.ITUZone);
            Add("Date", FormatQsoDate(qso.Date));
            Add("Time", string.IsNullOrWhiteSpace(qso.Time) ? null : FormatQsoTime(qso.Time) + " UTC");
            Add("Band", qso.Band);
            Add("Frequency", freq);
            Add("Mode", qso.Mode);
            Add("RST Sent", qso.RST_SENT);
            Add("RST Rcvd", qso.RST_RCVD);
            Add("DX Locator", qso.DXLocator);
            Add("Exchange", qso.SRX);
            Add("My Call", qso.MyCall);
            Add("Operator", qso.Operator);
            Add("My Locator", qso.MyLocator);
            Add("Comment", qso.Comment);

            return sb.ToString().TrimEnd();
        }

        internal static string FormatQsoDate(string raw)
        {
            string d = (raw ?? string.Empty).Trim();
            if (d.Length == 8 && d.All(char.IsDigit))
                return d.Substring(0, 4) + "-" + d.Substring(4, 2) + "-" + d.Substring(6, 2);
            return d;
        }

        internal static string FormatQsoTime(string raw)
        {
            string t = (raw ?? string.Empty).Trim();
            if ((t.Length == 6 || t.Length == 4) && t.All(char.IsDigit))
                return t.Substring(0, 2) + ":" + t.Substring(2, 2);
            return t;
        }

        // A QSO's date and time as one moment. Both come from the database as plain digits - the date
        // as yyyyMMdd, the time as HHmmss or HHmm - and either can be missing or malformed in an old
        // or imported record, which is what the false is for.
        internal static bool TryQsoMoment(string date, string time, out DateTime moment)
        {
            moment = DateTime.MinValue;
            string d = (date ?? string.Empty).Trim();
            string t = (time ?? string.Empty).Trim();
            if (d.Length != 8) return false;
            if (t.Length == 4) t += "00";
            if (t.Length != 6) return false;
            return DateTime.TryParseExact(d + t, "yyyyMMddHHmmss",
                                          CultureInfo.InvariantCulture,
                                          DateTimeStyles.None, out moment);
        }

        // The same, from the two pickers on the entry form.
        internal static bool TryQsoMoment(DateTime date, DateTime time, out DateTime moment)
        {
            moment = DateTime.MinValue;
            if (date == DateTime.MinValue || time == DateTime.MinValue) return false;
            moment = new DateTime(date.Year, date.Month, date.Day, time.Hour, time.Minute, time.Second);
            return true;
        }

        internal static DateTime QsoMomentOrDefault(QSO q, DateTime fallback)
        {
            DateTime m;
            return TryQsoMoment(q != null ? q.Date : null, q != null ? q.Time : null, out m) ? m : fallback;
        }

        // HOW RECENT A CONTACT HAS TO BE BEFORE IT CAN BE SPOTTED. A spot is a claim about the present
        // tense - "this station is on this frequency" - so a contact from an hour ago is not evidence of
        // anything. Used by the log row's Spot menu.
        internal const int SpotFreshnessMinutes = 5;

        // The Spot button (F3) with an empty DX Callsign box offers the last contact only when it is
        // this fresh. His rule, 2026-12-17.
        internal const int SpotButtonLastQsoMinutes = 2;

        // Minutes since the contact was logged, or null when the stored date/time cannot be read.
        // The log keeps them as yyyyMMdd and HHmmss in UTC, which is what the clock at the top shows.
        internal static double? MinutesSinceQso(QSO qso)
        {
            if (qso == null) return null;

            string d = (qso.Date ?? string.Empty).Trim();
            string t = (qso.Time ?? string.Empty).Trim();
            if (d.Length != 8) return null;
            if (t.Length == 4) t += "00";        // some records carry only HHmm
            if (t.Length != 6) return null;

            DateTime when;
            if (!DateTime.TryParseExact(d + t, "yyyyMMddHHmmss",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal |
                    System.Globalization.DateTimeStyles.AdjustToUniversal, out when))
                return null;

            double minutes = (DateTime.UtcNow - when).TotalMinutes;
            return minutes < 0 ? 0 : minutes;    // a contact logged this second may round into the future
        }

        internal static bool IsFreshEnoughToSpot(QSO qso)
        {
            double? age = MinutesSinceQso(qso);
            return age.HasValue && age.Value <= SpotFreshnessMinutes;
        }
    }
}
