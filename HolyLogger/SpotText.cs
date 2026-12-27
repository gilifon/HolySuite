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

    /// <summary>The cluster took the spot and said no error, but the spot is nowhere to be seen.</summary>
    internal sealed class SpotNotConfirmedException : InvalidOperationException
    {
        public SpotNotConfirmedException(string message) : base(message) { }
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

        /// <summary>Asks, and says if a line of the answer is the one looked for. All of it goes into the record.
        /// Never throws; at most 3 seconds.</summary>
        public async Task<bool> AskAsync(StreamWriter writer, string question, Func<string, bool> wanted = null)
        {
            try
            {
                _record.Add("> " + question);
                await writer.WriteLineAsync(question);
                var clock = Stopwatch.StartNew();
                string line;
                while (clock.ElapsedMilliseconds < 3000 && (line = await ReadAsync(1500)) != null)
                    if (wanted != null && wanted(line)) return true;
            }
            catch (TimeoutException) { }   // it has said all it had to say
            catch (Exception ex) { _record.Add("no answer: " + ex.Message); }
            return false;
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

        // How old our line in the cluster's list may be. More than a moment: a spot sent again is dropped by the
        // cluster as a double, and the list goes on showing the first one.
        private const int ListMinutes = 10;

        /// <summary>Our own fresh spot in the answer to SH/DX, for example
        /// "10136.0  EX7DY       27-Dec-2026 1933Z  FT8                       &lt;4X1ZQ&gt;".</summary>
        internal static bool IsOurSpotInList(string line, string spotterCallsign, string dxCallsign, double frequencyKhz, DateTime nowUtc)
        {
            Match match = Regex.Match(line ?? string.Empty,
                @"^\s*(?<freq>[0-9]+(?:\.[0-9]+)?)\s+(?<dx>[A-Z0-9/\-]+)\s+(?<time>[0-9]{1,2}-[A-Z]{3}-[0-9]{4}\s+[0-9]{4})Z.*<(?<spotter>[A-Z0-9/\-]+)>\s*$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            DateTime? time = match.Success ? ParseClusterTime(match.Groups["time"].Value) : null;
            return time != null
                && string.Equals(match.Groups["spotter"].Value, spotterCallsign, StringComparison.OrdinalIgnoreCase)
                && string.Equals(match.Groups["dx"].Value, dxCallsign, StringComparison.OrdinalIgnoreCase)
                && Math.Abs(double.Parse(match.Groups["freq"].Value, CultureInfo.InvariantCulture) - frequencyKhz) <= 1.0
                && Math.Abs((nowUtc - time.Value).TotalMinutes) <= ListMinutes;
        }

        /// <summary>The cluster's clock, from its prompt "4X1ZQ de AI9T 27-Dec-2026 1933Z   CCC >"; null on any other line.</summary>
        internal static DateTime? ClusterTime(string line)
        {
            Match match = Regex.Match(line ?? string.Empty,
                @"^\s*\S+ de \S+\s+(?<time>[0-9]{1,2}-[A-Z]{3}-[0-9]{4}\s+[0-9]{4})Z.*>\s*$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return match.Success ? ParseClusterTime(match.Groups["time"].Value) : null;
        }

        private static DateTime? ParseClusterTime(string text)
        {
            DateTime time;
            return DateTime.TryParseExact(Regex.Replace(text, @"\s+", " "), "d-MMM-yyyy HHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time)
                ? time : (DateTime?)null;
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
