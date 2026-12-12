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
    // Contest rules that need no window: the modes of a contest, whether the mode now fits it, what may be
    // typed into each exchange field, and the label and width of each field.
    internal static class ContestFields
    {
        // The modes the contest is worked in ("All" - POTA, SOTA - means the usual four).
        internal static List<string> ContestModeList(Contests.Contest c)
        {
            var modes = (c?.Modes ?? new List<string>()).Select(m => (m ?? string.Empty).Trim().ToUpperInvariant())
                                                       .Where(m => m.Length > 0 && m != "MIXED").Distinct().ToList();
            if (modes.Contains("ALL")) modes = new List<string> { "SSB", "CW", "FM", "RTTY" };
            return modes;
        }

        // Radio Setup's Mode list: the contest's modes, SSB first when it has it, then "Leave as is".
        internal static List<KeyValuePair<string, string>> ContestModeChoices(Contests.Contest c)
        {
            var modes = ContestModeList(c).OrderBy(m => m == "SSB" ? 0 : 1).ToList();
            var list = modes.Select(m => new KeyValuePair<string, string>(m, m)).ToList();
            list.Add(new KeyValuePair<string, string>(Contests.ContestSettingsCatalog.ModeLeave, "Leave as is"));
            return list;
        }

        internal static bool ContestModeMatches(string contestMode, string now)
        {
            now = (now ?? string.Empty).Trim().ToUpperInvariant();
            if (now.Length == 0) return false;
            if (contestMode == "DIGITAL")
                return now != "SSB" && now != "CW" && now != "FM" && now != "AM";
            if (contestMode == "SSB") return now == "SSB" || now == "USB" || now == "LSB";
            return contestMode == now;
        }

        internal static bool ContestHasScore(Contests.Contest c)
            => c != null && string.Equals(c.Score, "DISTANCE_SUM", StringComparison.OrdinalIgnoreCase);

        // A RECEIVED UTC IS A TIME, HHMM. He typed "SDFG" into it and it was taken. Now only digits go
        // in, at most four, and only ones that can still make a real time: hour 00-23, minute 00-59.
        // Each keystroke (and a paste) is checked against what the box WOULD hold, so a half-typed
        // time like "1" or "23" is fine but "24" or "236" is refused on the spot.
        internal static bool IsPartialUtcTime(string t)
        {
            if (t.Length > 4) return false;
            foreach (char c in t) if (c < '0' || c > '9') return false;
            if (t.Length >= 1 && t[0] > '2') return false;
            if (t.Length >= 2 && (t[0] - '0') * 10 + (t[1] - '0') > 23) return false;
            if (t.Length >= 3 && t[2] > '5') return false;
            return true;
        }

        // AN RST REPORT IS A NUMBER (his rule, 2026-12-12): digits, and a + for an over-S9 report such as
        // 59+20. Off voice a - is taken as well, for FT8 reports such as -12. N is the CW
        // short form of 9, so it is taken and turned into the 9 it stands for; every
        // other character is refused. Gives back what the box should hold, or null when it must not
        // change. "+20" alone is how the box shows 59+20 (see MainWindow.Rst.cs). The contest RST cells
        // take digits and N only - their rule is in ContestFieldRule.
        internal static string RstAfterTyping(string next, bool voice)
        {
            string t = RstNineForN(next);
            string form = voice ? @"^([0-9]{0,2}|(59)?\+[0-9]{0,2})\z" : @"^([0-9]{0,3}|[+-][0-9]{0,2})\z";
            return System.Text.RegularExpressions.Regex.IsMatch(t, form) ? t : null;
        }

        internal static string RstNineForN(string text)
        {
            return (text ?? string.Empty).Replace('N', '9').Replace('n', '9');
        }

        // What goes into the log for what the box holds. On voice "+20" is 59+20, and a + with nothing
        // after it is a plain 59. On the data modes a leading + is the report itself (FT8 +05).
        internal static string RstForLog(string text, bool voice)
        {
            string t = (text ?? string.Empty).Trim();
            if (voice && t.StartsWith("+")) t = "59" + t;
            return t.TrimEnd('+', '-');
        }

        // EVERY CONTEST BOX REFUSES RUBBISH (his request, 2026-12-02: "SDFG" in the UTC box, "SDAF" in
        // CQ Zone). Each field gets the characters its value is made of, and where the value has a fixed
        // form, only text that can still become that form. Each keystroke and each paste is checked
        // against what the box WOULD hold, so a half-typed value is fine but a wrong one never gets in.
        // Only rules that are certain from the contests' own definitions; GRID and HOLYLAND_AREA keep
        // their own checks, SERIAL keeps AllowDigitsOnly.
        internal static readonly string[] Continents = { "AF", "AN", "AS", "EU", "NA", "OC", "SA" };

        internal static Func<string, bool> ContestFieldRule(string field, Contests.Contest contest)
        {
            string f = (field ?? string.Empty).Trim().ToUpperInvariant();
            Func<string, bool> digits = t => t.All(c => c >= '0' && c <= '9');
            Func<string, bool> lettersDigits = t => t.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z'));
            Func<int, int, Func<string, bool>> number = (maxLen, max) => t =>
                t.Length <= maxLen && digits(t)
                && (t.Length == 0 || int.Parse(t, System.Globalization.CultureInfo.InvariantCulture) <= max);
            // IARU HF: HQ stations send their society (ARRL, DARC...) where the others send a zone, and
            // the box cannot tell which is coming - so there a zone box takes letters too.
            bool hqContest = contest?.Exchange != null
                && contest.Exchange.Keys.Any(k => k.EndsWith("_HQ", StringComparison.OrdinalIgnoreCase));

            switch (f)
            {
                case "UTC_TIME":  return IsPartialUtcTime;                       // HHMM, 0000-2359
                case "CQ_ZONE":   return number(2, 40);
                case "ITU_ZONE":  return hqContest ? lettersDigits : number(2, 90);
                case "AGE":       return number(2, 99);                          // "00" = not told
                case "CHECK":     return number(2, 99);                          // last 2 digits of a year
                case "RST": case "RS": return t => t.Length <= 3 && digits(t);
                case "PRECEDENCE": return t => t.Length <= 1 && t.All(c => "ABMQSU".IndexOf(c) >= 0);
                case "CONTINENT": return t => t.Length <= 2 && Continents.Any(x => x.StartsWith(t, StringComparison.Ordinal));
                case "NAME":      return t => t.All(c => (c >= 'A' && c <= 'Z') || c == '-');
                case "AGE_GROUP": return t => t.All(c => (c >= 'A' && c <= 'Z') || c == ' ');   // OM / YL / YOUTH / YOUTH YL
                case "CALLSIGN":  return t => t.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || c == '/');
                case "IOTA_REF":
                case "POTA_REF":  return t => t.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || c == '-');
                case "SOTA_REF":  return t => t.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || c == '-' || c == '/');
                case "GRID":
                case "HOLYLAND_AREA":
                case "SERIAL":    return null;                                   // checked elsewhere
                default:          return lettersDigits;   // states, provinces, districts, sections, classes, power, member numbers
            }
        }

        internal static bool IsSerialField(string field)
            => string.Equals((field ?? string.Empty).Trim(), "SERIAL", StringComparison.OrdinalIgnoreCase);

        // Friendly label + box width for a contest exchange field name.
        internal static void ContestFieldUi(string field, out string label, out double width)
        {
            switch ((field ?? string.Empty).ToUpperInvariant())
            {
                case "SERIAL": label = "Serial"; width = 60; break;
                case "CQ_ZONE": label = "CQ Zone"; width = 52; break;
                case "ITU_ZONE": label = "ITU"; width = 48; break;
                case "CONTINENT": label = "Cont"; width = 52; break;
                case "HOLYLAND_AREA": label = "Holyland Square"; width = 100; break;
                case "STATE": case "STATE_PROVINCE": case "PROVINCE": label = "State/Prov"; width = 72; break;
                case "NAME": label = "Name"; width = 90; break;
                case "AGE": label = "Age"; width = 44; break;
                case "POWER": label = "Power"; width = 52; break;
                case "ARRL_SECTION": case "FIELD_DAY_SECTION": label = "Section"; width = 60; break;
                case "IOTA_REF": label = "IOTA"; width = 64; break;
                case "PRECEDENCE": label = "Prec"; width = 44; break;
                case "CHECK": label = "Check"; width = 48; break;
                case "MEMBER_NR": label = "Member#"; width = 64; break;
                case "CALLSIGN": label = "Call"; width = 90; break;
                case "FIELD_DAY_CLASS": label = "Class"; width = 56; break;
                case "GRID": label = "Grid Locator"; width = 100; break;   // as wide as its label
                case "DXCC": label = "DXCC"; width = 56; break;
                case "STATE_PROVINCE_DXCC": label = "St/Pr/DX"; width = 72; break;
                case "STATE_OR_SERIAL": label = "St/Ser"; width = 64; break;
                case "UTC_TIME": label = "UTC"; width = 56; break;
                case "IARU_HQ_ABBREVIATION": label = "Zone/HQ"; width = 64; break;
                case "AGE_GROUP": label = "Age"; width = 48; break;
                case "DX": label = "Power"; width = 56; break;
                default: label = field; width = 70; break;
            }
        }
    }
}
