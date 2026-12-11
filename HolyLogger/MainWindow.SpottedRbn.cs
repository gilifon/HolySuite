using System;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace HolyLogger
{
    // RBN (Reverse Beacon Network): skimmers that decode CQ/TEST calls and report them. Two telnet
    // feeds at telnet.reversebeacon.net: 7000 = CW and RTTY, 7001 = FT8/FT4. Each asks "Please enter
    // your call:" and then sends every spot it has (tried 2026-12-11 with 4Z5SL: 5 spots a second on
    // 7000, 43 on 7001). Nothing is filtered at their end, so every line is read here and only the
    // ones with the operator's callsign are kept. Lines seen that day:
    //   DX de LB9KJ-1-#:  3536.98  YT2U     CW    20 dB  25 WPM  CQ      1659Z
    //   DX de GM0UDL-#: 21150.00  CS3B     CW    12 dB  19 WPM  NCDXF B 1659Z
    //   DX de KM3T-2-#: 14080.00  M0URL    FT4    8 dB  IO91    CQ      1659Z
    //   DX de KM3T-2-#: 14080.00  VE3LWY   FT4   -3 dB          CQ      1659Z
    public partial class MainWindow
    {
        private const string RbnHost = "telnet.reversebeacon.net";
        private static readonly int[] RbnPorts = { 7000, 7001 };
        private static readonly TimeSpan RbnRetryAfter = TimeSpan.FromSeconds(60);   // background threads: they end with the program

        private void StartRbnWatch()
        {
            foreach (int port in RbnPorts)
            {
                int p = port;
                var t = new Thread(() => RbnLoop(p)) { IsBackground = true, Name = "RBN " + p };
                t.Start();
            }
        }

        private void RbnLoop(int port)
        {
            while (true)
            {
                string me = _spottedMyCall;
                if (me.Length == 0) { Thread.Sleep(5000); continue; }
                try
                {
                    using (var client = new TcpClient())
                    {
                        client.Connect(RbnHost, port);
                        client.ReceiveTimeout = 120000;   // the feed never goes quiet for two minutes
                        var stream = client.GetStream();
                        var reader = new StreamReader(stream, Encoding.ASCII);
                        var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };

                        // The prompt ends in "call: " without a line end, so it is read a character at a time.
                        var prompt = new StringBuilder();
                        int ch;
                        while ((ch = reader.Read()) >= 0)
                        {
                            prompt.Append((char)ch);
                            if (prompt.ToString().EndsWith("call:", StringComparison.OrdinalIgnoreCase)) break;
                            if (prompt.Length > 2000) throw new IOException("no login prompt");
                        }
                        writer.WriteLine(me);
                        Log.Step("RBN " + port + ": logged in");

                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            // Logged in under another callsign: start again with the new one.
                            if (!string.Equals(me, _spottedMyCall, StringComparison.OrdinalIgnoreCase)) break;
                            // Cheap test first: tens of lines a second, almost none of them his.
                            if (line.IndexOf(me, StringComparison.OrdinalIgnoreCase) < 0) continue;
                            var report = ParseRbnLine(line);
                            if (report != null && IsSpottedMe(report.Key.Split('|')[2])) ReportSpotted(report);
                        }
                    }
                }
                catch (Exception ex) { Log.Warn("RBN " + port + ": " + ex.Message); }

                Thread.Sleep(RbnRetryAfter);
            }
        }

        // One "DX de" line as a report, or null. Key = R|skimmer|dx|kHz|time.
        internal static SpottedReport ParseRbnLine(string line)
        {
            if (line == null || !line.StartsWith("DX de ", StringComparison.Ordinal)) return null;
            string[] t = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            // DX de SKIMMER: kHz DX MODE SNR dB ... TIME
            if (t.Length < 9 || t[7] != "dB") return null;

            string skimmer = t[2].TrimEnd(':');
            if (skimmer.EndsWith("-#")) skimmer = skimmer.Substring(0, skimmer.Length - 2);
            double kHz;
            if (!double.TryParse(t[3], NumberStyles.Float, CultureInfo.InvariantCulture, out kHz)) return null;
            string dx = t[4];
            string mode = t[5];
            string snr = t[6];
            string time = t[t.Length - 1];   // "1659Z"
            string remark = string.Join(" ", t, 8, t.Length - 9);   // "25 WPM CQ", "IO91 CQ", "19 WPM NCDXF B"

            DateTime when = DateTime.UtcNow;
            if (time.Length == 5 && time.EndsWith("Z"))
            {
                int hh, mm;
                if (int.TryParse(time.Substring(0, 2), out hh) && int.TryParse(time.Substring(2, 2), out mm) && hh < 24 && mm < 60)
                {
                    when = DateTime.UtcNow.Date.AddHours(hh).AddMinutes(mm);
                    if (when > DateTime.UtcNow.AddMinutes(5)) when = when.AddDays(-1);   // just after midnight UTC
                }
            }

            return new SpottedReport
            {
                TimeUtc = when,
                Source = "RBN",
                HeardBy = skimmer,
                FreqKhz = kHz,
                Mode = mode,
                Signal = snr + " dB",
                Remark = remark,
                Key = "R|" + skimmer + "|" + dx + "|" + t[3] + "|" + time,
            };
        }
    }
}
