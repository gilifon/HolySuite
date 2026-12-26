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
    // WHAT WAS SAID WHILE A SPOT WAS SENT, for holylogger.log: every line both ways, with the seconds since the
    // start. A user's log had nothing about a spot the cluster took and never showed back (4X1ZQ, 2026-12-26).
    internal sealed class SpotRecord
    {
        const int MaxLines = 150, MaxLength = 200;
        readonly Stopwatch _clock = Stopwatch.StartNew();
        readonly List<string> _lines = new List<string>();

        public void Add(string line)
        {
            line = new string((line ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
            if (line.Length == 0 || _lines.Count >= MaxLines) return;
            if (line.Length > MaxLength) line = line.Substring(0, MaxLength) + "...";
            _lines.Add("+" + _clock.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s " + line);
        }

        public string Text(string result, string spotter, string command)
        {
            return "SPOT " + result + " | by " + spotter + " | " + (command ?? "(nothing sent)") + " | " + string.Join(" | ", _lines);
        }
    }

    // The cluster's lines, one at a time. A read that ran out of time goes on, and the next one takes it over:
    // the stream does not allow a second read beside it.
    internal sealed class ClusterLines
    {
        readonly StreamReader _reader;
        readonly SpotRecord _record;
        Task<string> _read;

        public ClusterLines(StreamReader reader, SpotRecord record) { _reader = reader; _record = record; }

        public async Task<string> ReadAsync(int timeoutMs)
        {
            if (_read == null) _read = _reader.ReadLineAsync();
            if (await Task.WhenAny(_read, Task.Delay(timeoutMs)) != _read) throw new TimeoutException();
            var read = _read;
            _read = null;
            string line = await read;
            _record.Add(line == null ? "(the cluster closed the connection)" : "< " + line);
            return line;
        }

        /// <summary>A question whose answer only goes into the record. Never throws; at most 3 seconds.</summary>
        public async Task AskAsync(StreamWriter writer, string question)
        {
            try
            {
                _record.Add("> " + question);
                await writer.WriteLineAsync(question);
                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 3000 && await ReadAsync(1500) != null) { }
            }
            catch (TimeoutException) { }   // it has said all it had to say
            catch (Exception ex) { _record.Add("no answer: " + ex.Message); }
        }
    }

    // The text side of sending a spot: recognising the cluster's line that confirms our spot, and the
    // details shown when a spot did not go through.
    internal static class SpotText
    {
        internal static string BuildSpotDevelopmentDetails(string spotCommand, IList<string> clusterLines)
        {
            StringBuilder builder = new StringBuilder();
            builder.AppendLine();
            builder.AppendLine();
            builder.AppendLine("Development details:");
            builder.Append("Sent command: ");
            builder.AppendLine(string.IsNullOrWhiteSpace(spotCommand) ? "(not sent)" : spotCommand);
            builder.AppendLine("Cluster reply:");

            if (clusterLines == null || clusterLines.Count == 0)
            {
                builder.AppendLine("(no lines received)");
            }
            else
            {
                foreach (string line in clusterLines.Skip(Math.Max(0, clusterLines.Count - 12)))
                {
                    builder.AppendLine(line);
                }
            }

            return builder.ToString();
        }

        internal static bool IsSpotConfirmationLine(string line, string spotterCallsign, string dxCallsign, double expectedFrequencyKhz)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return false;
            }

            Match match = Regex.Match(
                line,
                @"DX de\s*(?<spotter>[A-Z0-9/\-]+):\s*(?<freq>[0-9]+(?:\.[0-9]+)?)\s*(?<dx>[A-Z0-9/\-]+)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            if (!match.Success)
            {
                return false;
            }

            if (!string.Equals(match.Groups["spotter"].Value, spotterCallsign, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.Equals(match.Groups["dx"].Value, dxCallsign, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            double confirmedFrequencyKhz;
            if (!double.TryParse(match.Groups["freq"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out confirmedFrequencyKhz))
            {
                return true;
            }

            return Math.Abs(confirmedFrequencyKhz - expectedFrequencyKhz) <= 1.0;
        }
    }
}
