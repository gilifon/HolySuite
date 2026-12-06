using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace HolyLogger
{
    // ONE QRZ LOGBOOK PER CALLSIGN. A QRZ Logbook API key opens exactly one logbook, and a logbook
    // belongs to one callsign - so an operator whose log holds his whole history (4X1ZQ now, 4X6ZQ
    // before) needs the key of each logbook to download all his confirmations. The main key in
    // Options → QRZ stays the one for uploads and for the log's own callsign; these are the others,
    // used to download confirmations.
    //
    // Kept in the QrzMoreKeys setting as "CALL=KEY" pairs joined by ';'. Neither a callsign nor a QRZ
    // key ever holds '=' or ';'.
    public sealed class QrzKeyRow
    {
        public string Callsign { get; set; }
        public string ApiKey { get; set; }
    }

    public static class QrzKeys
    {
        public static List<QrzKeyRow> Parse(string stored)
        {
            var rows = new List<QrzKeyRow>();
            if (string.IsNullOrWhiteSpace(stored)) return rows;
            foreach (string part in stored.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string call = part.Substring(0, eq).Trim().ToUpperInvariant();
                string key = part.Substring(eq + 1).Trim();
                if (call.Length == 0 || key.Length == 0) continue;
                rows.Add(new QrzKeyRow { Callsign = call, ApiKey = key });
            }
            return rows;
        }

        // Rows with no callsign or no key are dropped - a half-typed row is not a logbook.
        public static string Format(IEnumerable<QrzKeyRow> rows)
        {
            var sb = new StringBuilder();
            foreach (var r in rows ?? Enumerable.Empty<QrzKeyRow>())
            {
                string call = Clean(r?.Callsign).ToUpperInvariant();
                string key = Clean(r?.ApiKey);
                if (call.Length == 0 || key.Length == 0) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(call).Append('=').Append(key);
            }
            return sb.ToString();
        }

        public static List<QrzKeyRow> Load() => Parse(Properties.Settings.Default.QrzMoreKeys);

        public static void Save(IEnumerable<QrzKeyRow> rows)
        {
            Properties.Settings.Default.QrzMoreKeys = Format(rows);
            Properties.Settings.Default.Save();
        }

        // The extra keys whose callsign is one of this log's station callsigns (by identity, so a key
        // for 4X6ZQ serves QSOs logged as 4X6ZQ/P). A key the main key already is, is left out.
        public static List<QrzKeyRow> ForStations(IEnumerable<QrzKeyRow> rows, HashSet<string> stationsOfLog, string mainKey)
        {
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(mainKey)) seenKeys.Add(mainKey.Trim());
            var picked = new List<QrzKeyRow>();
            foreach (var r in rows ?? Enumerable.Empty<QrzKeyRow>())
            {
                if (r == null || string.IsNullOrWhiteSpace(r.ApiKey)) continue;
                if (!CallsignIdentity.IsStationOfLog(r.Callsign, stationsOfLog)) continue;
                if (seenKeys.Add(r.ApiKey.Trim())) picked.Add(r);
            }
            return picked;
        }

        // Keys are pasted from a web page, often with a space or a line break on either side.
        private static string Clean(string s)
            => (s ?? string.Empty).Replace(";", "").Replace("=", "").Trim();
    }
}
