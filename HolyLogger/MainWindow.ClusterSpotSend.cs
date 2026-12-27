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
    // Sending a spot to the DX cluster: the connection, the lines sent and the answers waited for.
    public partial class MainWindow
    {
        private async Task SubmitSpotToClusterAsync(string spotterCallsign, string dxCallsign, string frequencyText, string comment)
        {
            List<string> clusterLines = new List<string>();
            string spotCommand = null;
            string howConfirmed;
            var record = new SpotRecord();

            spotterCallsign = (spotterCallsign ?? string.Empty).Trim().ToUpperInvariant();
            dxCallsign = (dxCallsign ?? string.Empty).Trim().ToUpperInvariant();
            comment = ((comment ?? string.Empty).Trim()).Replace("\r", " ").Replace("\n", " ");

            if (string.IsNullOrWhiteSpace(spotterCallsign))
            {
                throw new InvalidOperationException("My Callsign is missing.");
            }

            if (string.IsNullOrWhiteSpace(dxCallsign))
            {
                throw new InvalidOperationException("Spotted Callsign is missing.");
            }

            double frequency;
            if (!double.TryParse(frequencyText, NumberStyles.Float, CultureInfo.InvariantCulture, out frequency)
                && !double.TryParse(frequencyText, NumberStyles.Float, CultureInfo.CurrentCulture, out frequency))
            {
                throw new InvalidOperationException("Frequency is invalid.");
            }

            if (frequency < 1000)
            {
                frequency *= 1000;
            }

            string normalizedFrequency = frequency.ToString("0.0###############", CultureInfo.InvariantCulture);

            try
            {
                using (TcpClient client = await ConnectToSpotClusterAsync(record))
                using (NetworkStream networkStream = client.GetStream())
                using (StreamReader reader = new StreamReader(networkStream, Encoding.UTF8, false, 1024, true))
                using (StreamWriter writer = new StreamWriter(networkStream, new UTF8Encoding(false), 1024, true))
                {
                    var lines = new ClusterLines(reader, record);
                    writer.NewLine = "\n";
                    writer.AutoFlush = true;

                    await ExpectClusterLineAsync(
                        lines,
                        line => line.IndexOf("Please enter your call:", StringComparison.OrdinalIgnoreCase) >= 0,
                        null,
                        "Initial connection to the cluster failed.",
                        clusterLines);

                    record.Add("> " + spotterCallsign);
                    await writer.WriteLineAsync(spotterCallsign);

                    await ExpectClusterLineAsync(
                        lines,
                        line => line.IndexOf("Hello", StringComparison.OrdinalIgnoreCase) >= 0,
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            { "is not a valid callsign", "Login failed: invalid spotter callsign." }
                        },
                        "Login to the cluster failed.",
                        clusterLines);

                    spotCommand = string.Format(
                        CultureInfo.InvariantCulture,
                        "DX {0} {1}{2}",
                        normalizedFrequency,
                        dxCallsign,
                        string.IsNullOrWhiteSpace(comment) ? string.Empty : " " + comment);

                    record.Add("> " + spotCommand);
                    await writer.WriteLineAsync(spotCommand);

                    try
                    {
                        howConfirmed = await ConfirmSpotAsync(lines, writer, spotterCallsign, dxCallsign, frequency, clusterLines, SpotEchoWaitMs);
                    }
                    catch (InvalidOperationException)
                    {
                        // Only for the log: what does the cluster keep back from this callsign?
                        await lines.AskAsync(writer, "SH/SETTINGS");
                        throw;
                    }
                }

                Log.Warn(record.Text(howConfirmed, spotterCallsign, spotCommand));
            }
            catch (Exception ex)
            {
                Log.Warn(record.Text("FAILED: " + ex.Message + (ex.InnerException != null ? " (" + ex.InnerException.Message + ")" : ""), spotterCallsign, spotCommand));
                throw new InvalidOperationException(ex.Message + SpotText.BuildSpotDevelopmentDetails(spotCommand, clusterLines), ex);
            }
        }

        private const int SpotEchoWaitMs = 3000;

        // IS THE SPOT PUBLISHED? The cluster shows a new spot to everybody, us too, and that line is the usual proof.
        // But a cluster can be set not to show some modes to a callsign: 4X1ZQ never saw his own FT8 spots, and was told
        // they were not sent while they stood in the cluster's list (his log, 2026-12-27: "Req FT8 Spots: No"). So when
        // the spot does not come back, the cluster is asked for its list of that station, twice, a few seconds apart.
        internal static async Task<string> ConfirmSpotAsync(ClusterLines lines, StreamWriter writer, string spotter, string dx, double frequencyKhz, IList<string> clusterLines, int echoWaitMs)
        {
            for (int ask = 0; ask < 2; ask++)
            {
                try
                {
                    await ExpectClusterLineAsync(
                        lines,
                        line => SpotText.IsSpotConfirmationLine(line, spotter, dx, frequencyKhz),
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            { "command error", "The cluster rejected the spot command." },
                            { "Error - DX", "The cluster rejected the spot." },
                            { "Error - invalid frequency", "The cluster rejected the frequency." },
                            { "Error - Invalid Dx Call", "The cluster rejected the DX callsign." }
                        },
                        "",
                        clusterLines,
                        echoWaitMs);
                    return "confirmed";
                }
                catch (InvalidOperationException ex) when (ex.InnerException is TimeoutException) { }

                // The list has the cluster's own time, so it is measured by the cluster's clock and not by this computer's.
                DateTime now = clusterLines.Select(SpotText.ClusterTime).LastOrDefault(t => t != null) ?? DateTime.UtcNow;
                if (await lines.AskAsync(writer, "SH/DX " + dx, line =>
                        SpotText.IsOurSpotInList(line, spotter, dx, frequencyKhz, now)
                        || SpotText.IsSpotConfirmationLine(line, spotter, dx, frequencyKhz)))
                    return "confirmed, it is in the cluster's list";
            }
            throw new SpotNotConfirmedException("The spot is not in the cluster's list.");
        }

        private async Task<TcpClient> ConnectToSpotClusterAsync(SpotRecord record)
        {
            Exception lastError = null;

            for (int attempt = 0; attempt < SpotClusterConnectAttempts; attempt++)
            {
                TcpClient client = new TcpClient();

                try
                {
                    await ConnectWithTimeoutAsync(client, SpotClusterHost, SpotClusterPort, SpotClusterConnectTimeoutMs);
                    record.Add("connected to " + SpotClusterHost + ":" + SpotClusterPort);
                    return client;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    record.Add("connection " + (attempt + 1) + " failed: " + ex.Message);
                    client.Dispose();
                }
            }

            throw new InvalidOperationException(
                string.Format(CultureInfo.InvariantCulture, "Failed to connect to cluster {0}:{1}.", SpotClusterHost, SpotClusterPort),
                lastError);
        }

        private static async Task<string> ExpectClusterLineAsync(ClusterLines reader, Func<string, bool> validLine, IDictionary<string, string> invalidLines, string timeoutMessage, IList<string> clusterLines, int timeoutMs = SpotClusterReadTimeoutMs)
        {
            DateTime deadlineUtc = DateTime.UtcNow.AddMilliseconds(timeoutMs);

            while (true)
            {
                int remainingTimeoutMs = (int)Math.Max(1, (deadlineUtc - DateTime.UtcNow).TotalMilliseconds);
                string line;

                try
                {
                    line = await reader.ReadAsync(remainingTimeoutMs);
                }
                catch (TimeoutException ex)
                {
                    throw new InvalidOperationException(timeoutMessage, ex);
                }

                if (line == null)
                {
                    throw new InvalidOperationException("The cluster connection closed unexpectedly.");
                }

                if (clusterLines != null)
                {
                    clusterLines.Add(line.TrimEnd());
                }

                if (validLine(line))
                {
                    return line.Trim();
                }

                if (invalidLines == null)
                {
                    continue;
                }

                foreach (KeyValuePair<string, string> invalidLine in invalidLines)
                {
                    if (line.IndexOf(invalidLine.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        throw new InvalidOperationException(invalidLine.Value);
                    }
                }
            }
        }
    }
}
