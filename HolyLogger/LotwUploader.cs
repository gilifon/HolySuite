using HolyParser;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace HolyLogger
{
    public class LotwUploadResult
    {
        public bool Success { get; set; }
        public int ExitCode { get; set; }
        // The QSOs TQSL left out, with its reason. They did not reach LoTW.
        public List<LotwRefusal> Refused { get; set; } = new List<LotwRefusal>();
        // How many QSOs TQSL says it uploaded. -1 = it cannot be read (TQSL in another language).
        public int Uploaded { get; set; } = -1;
        // Full TQSL stdout+stderr, for writing to a diagnostic log file.
        public string Detail { get; set; }
    }

    // One QSO that TQSL refused to sign, as TQSL printed it.
    public class LotwRefusal
    {
        public string Call, Date, Time, Band, Mode, Reason;
        public string Key { get { return KeyOf(Call, Date, Time, Band, Mode); } }

        internal static string KeyOf(params string[] parts)
        {
            for (int i = 0; i < parts.Length; i++) parts[i] = Encoding.ASCII.GetString(Encoding.ASCII.GetBytes((parts[i] ?? string.Empty).Trim().ToUpperInvariant()));     // the file is ASCII, so TQSL says "?" for an odd letter
            return string.Join("|", parts);
        }
    }

    public static class LotwUploader
    {
        // Signs the temporary ADIF with TQSL and uploads it to LoTW in one step (TQSL -u).
        // TQSL authenticates the upload with the callsign certificate — the LoTW website
        // login is NOT used here. Returns a result with the QSOs that TQSL refused. Throws only on real errors (bad cert/password/location, no
        // connection, rejected upload).
        public static async Task<LotwUploadResult> SignAndUploadAsync(
            string tqslPath,
            string stationLocation,
            string password,
            string inputAdiPath,
            IProgress<string> progress = null,
            int totalQsos = 0)
        {
            if (!File.Exists(tqslPath))
                throw new FileNotFoundException($"TQSL executable not found: {tqslPath}");

            // -u      : sign AND upload directly to LoTW (no separate output file)
            // -a all  : process all QSOs, including ones previously signed (LoTW dedupes server-side)
            // -d      : batch / headless — suppress GUI dialog boxes
            // -x      : exit immediately when done
            var args = new StringBuilder();
            args.Append("-x -a all -d -u ");
            if (!string.IsNullOrWhiteSpace(password))
                args.Append($"-p \"{password}\" ");
            args.Append($"-l \"{stationLocation}\" \"{inputAdiPath}\"");

            var psi = new ProcessStartInfo
            {
                FileName = tqslPath,
                Arguments = args.ToString(),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            string tqslOutput;
            int exitCode;
            using (var proc = new Process { StartInfo = psi })
            using (var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(10)))
            {
                // Off the window's thread: starting TQSL froze the program for 3.4 s once.
                await Task.Run(() => proc.Start());

                // If TQSL hangs (e.g. hidden dialog, network stall), kill it after 10 minutes so
                // the app is never left frozen waiting forever.
                timeout.Token.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); } });

                // Drain stdout silently to prevent the process from blocking on a full stdout buffer.
                var drainStdout = proc.StandardOutput.ReadToEndAsync();

                // Read stderr line-by-line so we can count QSO blocks and report progress.
                // TQSL outputs one block per QSO it reports on (CALL: / QSO_DATE: / …).
                var sb = new StringBuilder();
                int qsosSeen = 0;
                string line;
                while ((line = await proc.StandardError.ReadLineAsync()) != null)
                {
                    sb.AppendLine(line);
                    if (line.StartsWith("CALL:", StringComparison.OrdinalIgnoreCase))
                    {
                        qsosSeen++;
                        if (qsosSeen % 50 == 0)
                        {
                            // Clamp so a duplicate's extra CALL: line can't push the count past the total.
                            int shown = totalQsos > 0 ? Math.Min(qsosSeen, totalQsos) : qsosSeen;
                            string label = totalQsos > 0
                                ? $"Signing QSO {shown:N0} / {totalQsos:N0}"
                                : $"Signing QSO {shown:N0}…";
                            progress?.Report(label);
                        }
                    }
                }
                string stdout = await drainStdout;
                await Task.Run(() => proc.WaitForExit());
                if (timeout.IsCancellationRequested)
                    throw new TimeoutException("TQSL did not complete within 10 minutes and was stopped.");
                exitCode = proc.ExitCode;
                tqslOutput = sb.ToString() + stdout;
            }

            // Some went and some did not (or all were refused one by one): told QSO by QSO, below.
            bool perQso = exitCode == 0 || exitCode == 9
                          || exitCode == 8 && ReadRefused(tqslOutput, stationLocation).Count > 0;
            if (!perQso) ThrowIfSetupProblem(tqslOutput, stationLocation, exitCode);

            // TQSL exit codes, from its own source (UploadLogFile in tqsl.cpp, 2.7.2 to 2.8.6), with "-u -a all":
            //   0 = the upload was accepted. SOME QSOs MAY STILL HAVE BEEN REFUSED: the 9 of the signing is
            //       thrown away once the upload itself went well, and only the text names them (2026-12-27)
            //   8 = not one QSO was signed: all were refused
            //   9 = some were refused (comes from the signing; read the same way as 0)
            // "-a all" sends the duplicates again, so what is left out is always a refused QSO.
            switch (exitCode)
            {
                case 0:
                case 8:
                case 9:
                    return new LotwUploadResult
                    {
                        Success = true,
                        ExitCode = exitCode,
                        Refused = ReadRefused(tqslOutput, stationLocation),
                        Uploaded = ReadUploaded(tqslOutput),
                        Detail = tqslOutput
                    };
                case 1:
                    throw new Exception("The upload was cancelled.");
                case 2:
                    throw new Exception("LoTW rejected the upload. " + Snippet(tqslOutput));
                case 3:
                    throw new Exception("Unexpected response from the LoTW server. " + Snippet(tqslOutput));
                case 11:
                    throw new Exception("Could not connect to the LoTW server. Check your internet connection and try again.");
                default:
                    throw new Exception($"TQSL upload failed (exit code {exitCode}). " + Snippet(tqslOutput));
            }
        }

        // The problems that stop the whole upload, each with a clear message.
        private static void ThrowIfSetupProblem(string tqslOutput, string stationLocation, int exitCode)
        {
            if (tqslOutput.IndexOf("Certificate Expired", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new Exception("Your LoTW certificate has expired. Please renew it in TQSL.");
            string mismatch = MismatchReason(tqslOutput, stationLocation);
            if (mismatch != null) throw new Exception(mismatch);
            if (tqslOutput.IndexOf("Station Location does not match", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new Exception($"A QSO does not match the TQSL location \"{stationLocation}\" (locator, zone or callsign). "
                    + "Most likely: My Locator was wrong when you logged it. Fix it in Log Workshop (right-click the QSO).");

            if (tqslOutput.IndexOf("Unknown Station Location", StringComparison.OrdinalIgnoreCase) >= 0 ||
                tqslOutput.IndexOf("station location", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new Exception($"Unknown station location \"{stationLocation}\". Check the name in TQSL.");
            if (tqslOutput.IndexOf("Invalid Password", StringComparison.OrdinalIgnoreCase) >= 0 ||
                tqslOutput.IndexOf("bad password", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new Exception("Invalid TQSL certificate password.");
        }

        private static string MismatchReason(string tqslOutput, string stationLocation)
        {
            // The QSO says one thing and the TQSL station location another - TQSL refuses to sign it.
            // TQSL prints: "Station Location does not match QSO details" and then
            // "The Station Location 'Gridsquare' has value 'km72or' while QSO has 'KM72SU' on line 2".
            // Seen 2026-12-17: a QSO logged while My Locator was already set for a field day. Must be
            // tested BEFORE the "station location" check below, which used to swallow it and blame
            // the location's NAME.
            var mismatch = System.Text.RegularExpressions.Regex.Match(tqslOutput,
                @"Station Location '([^']+)' has value '([^']*)' while QSO has '([^']*)'",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!mismatch.Success) return null;
            string field = mismatch.Groups[1].Value;
            string inLocation = mismatch.Groups[2].Value.ToUpperInvariant();
            string inQso = mismatch.Groups[3].Value.ToUpperInvariant();
            bool grid = field.IndexOf("grid", StringComparison.OrdinalIgnoreCase) >= 0;
            string what = grid ? "locator" : field;
            return
                $"The QSO has {what} {inQso}, but the TQSL location \"{stationLocation}\" has {inLocation}. "
                + "TQSL does not sign it.\n"
                + (grid
                    ? $"Most likely: My Locator was wrong when you logged it. Fix it in Log Workshop "
                      + $"(right-click the QSO), or, if you really were in {inQso}, make a TQSL location for it."
                    : $"Most likely: the QSO was logged with the wrong {what}. Fix it in Log Workshop "
                      + "(right-click the QSO), or make a TQSL location that matches it.");
        }

        // THE QSOS TQSL REFUSED. For each one it prints the reason, ending in "on line N", and then the QSO as it
        // stands in the file: one "NAME: value" line for each field, CALL first. When the file has duplicates too,
        // TQSL reads it twice, so the same refusal can come twice; and the duplicates are printed the same way,
        // though they are sent.
        internal static List<LotwRefusal> ReadRefused(string tqslOutput, string stationLocation)
        {
            var list = new List<LotwRefusal>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var said = new List<string>();
            Dictionary<string, string> fields = null;

            Action close = () =>
            {
                if (fields == null) return;
                string reason = string.Join("\n", said);
                if (fields.ContainsKey("CALL")
                    && reason.IndexOf("Duplicate", StringComparison.OrdinalIgnoreCase) < 0
                    && reason.IndexOf("Previously Signed", StringComparison.OrdinalIgnoreCase) < 0
                    && reason.IndexOf("Already Uploaded", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    var r = new LotwRefusal
                    {
                        Call = Value(fields, "CALL"),
                        Date = Value(fields, "QSO_DATE"),
                        Time = Value(fields, "TIME_ON"),
                        Band = Value(fields, "BAND"),
                        Mode = Value(fields, "MODE"),
                        Reason = MismatchReason(reason, stationLocation) ?? LastLine(said)
                    };
                    if (seen.Add(r.Key)) list.Add(r);
                }
                fields = null;
                said.Clear();
            };

            foreach (string raw in (tqslOutput ?? string.Empty).Split('\n'))
            {
                string line = raw.Trim();
                var field = System.Text.RegularExpressions.Regex.Match(line, "^([A-Z][A-Z0-9_]*): ?(.*)$");
                if (field.Success && (fields != null || field.Groups[1].Value == "CALL"))
                {
                    if (fields == null) fields = new Dictionary<string, string>(StringComparer.Ordinal);
                    fields[field.Groups[1].Value] = field.Groups[2].Value.Trim();
                }
                else
                {
                    close();
                    if (line.Length > 0) said.Add(line);
                }
            }
            close();
            return list;
        }

        /// <summary>The number in "Attempting to upload 12 QSOs". TQSL translates that line, so in another language it is
        /// known by its place: the last line with a number before the one that names the .tq8 file. -1 = not found.</summary>
        internal static int ReadUploaded(string tqslOutput)
        {
            string text = tqslOutput ?? string.Empty;
            var english = System.Text.RegularExpressions.Regex.Match(text, @"Attempting to upload (\d+|one) QSO",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.RightToLeft);
            int n;
            if (english.Success) return int.TryParse(english.Groups[1].Value, out n) ? n : 1;

            string[] lines = text.Split('\n');
            int end = Array.FindIndex(lines, l => l.IndexOf(".tq8", StringComparison.OrdinalIgnoreCase) >= 0);
            for (int i = end - 1; i >= 0; i--)
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(lines[i], "^[A-Z][A-Z0-9_]*: ?")) break;   // a QSO's own fields
                var number = System.Text.RegularExpressions.Regex.Match(lines[i], @"(?<![\w.])\d+(?![\w.])");
                if (number.Success && int.TryParse(number.Value, out n)) return n;
            }
            return -1;
        }

        private static string Value(Dictionary<string, string> fields, string name)
        {
            string v;
            return fields.TryGetValue(name, out v) ? v : string.Empty;
        }

        private static string LastLine(List<string> said)
        {
            if (said.Count == 0) return "TQSL refused it";
            string line = System.Text.RegularExpressions.Regex.Replace(said[said.Count - 1], @"\s+on line \d+\s*$", "");
            return System.Text.RegularExpressions.Regex.Replace(line, "^Error: ", "");
        }

        /// <summary>Which of the QSOs in the file reached LoTW. False when TQSL left some out and it cannot be told
        /// which: then none may be marked as sent. Sending one again does no harm, losing one does.</summary>
        internal static bool SortOut(IList<QSO> inFile, LotwUploadResult result, out List<QSO> sent)
        {
            sent = new List<QSO>();
            if (result.ExitCode == 8) return result.Refused.Count > 0;
            // As many as the file holds: every one went. What TQSL printed then were duplicates, which it sends - in
            // another language their words are not known here.
            // And success with a file of one QSO is that QSO.
            if (result.Uploaded == inFile.Count || result.ExitCode == 0 && inFile.Count == 1) { result.Refused.Clear(); sent.AddRange(inFile); return true; }

            var refused = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in result.Refused) refused.Add(r.Key);
            if (result.ExitCode == 9 && refused.Count == 0) return false;

            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (var q in inFile)
            {
                string key = LotwRefusal.KeyOf(q.DXCall, q.Date?.Replace("-", ""), q.Time?.Replace(":", ""), q.Band, q.Mode);
                if (refused.Contains(key)) found.Add(key); else sent.Add(q);
            }
            // What is left must also be as many as TQSL counted, when it can be read.
            if (found.Count == refused.Count && (result.Uploaded < 0 || result.Uploaded == sent.Count)) return true;
            sent.Clear();
            return false;
        }

        // Written by WriteAdif: without a band and a frequency TQSL takes no QSO.
        internal static bool CanBeSent(QSO q)
        {
            return !string.IsNullOrWhiteSpace(q.Band) || !string.IsNullOrWhiteSpace(q.Freq);
        }

        private static string Snippet(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            text = text.Trim();
            return text.Length > 400 ? text.Substring(0, 400) + "…" : text;
        }

        // Writes a minimal ADIF file for a list of QSOs.
        // QSOs with no Band AND no Freq are skipped (TQSL rejects them as "Invalid contact").
        // Returns the number of skipped QSOs; the caller is responsible for deleting the file.
        public static int WriteAdif(IList<QSO> qsos, string path, IProgress<string> progress = null)
        {
            int total = qsos.Count;
            int written = 0;
            int skipped = 0;
            using (var sw = new StreamWriter(path, false, Encoding.ASCII))
            {
                sw.WriteLine("HolyLogger LoTW export");
                sw.WriteLine("<ADIF_VER:5>3.1.0");
                sw.WriteLine("<EOH>");
                foreach (var q in qsos)
                {
                    if (!CanBeSent(q))
                    {
                        skipped++;
                        continue;
                    }
                    WriteField(sw, "CALL", q.DXCall);
                    WriteField(sw, "QSO_DATE", q.Date?.Replace("-", ""));
                    WriteField(sw, "TIME_ON", q.Time?.Replace(":", ""));
                    WriteField(sw, "BAND", q.Band);
                    WriteField(sw, "FREQ", FreqForLotw(q));
                    WriteField(sw, "MODE", q.Mode);
                    if (!string.IsNullOrWhiteSpace(q.SUBMode))
                        WriteField(sw, "SUBMODE", q.SUBMode);
                    if (!string.IsNullOrWhiteSpace(q.MyCall))
                        WriteField(sw, "STATION_CALLSIGN", q.MyCall);
                    if (!string.IsNullOrWhiteSpace(q.MyLocator))
                        WriteField(sw, "MY_GRIDSQUARE", q.MyLocator);
                    if (!string.IsNullOrWhiteSpace(q.RST_SENT))
                        WriteField(sw, "RST_SENT", q.RST_SENT);
                    if (!string.IsNullOrWhiteSpace(q.RST_RCVD))
                        WriteField(sw, "RST_RCVD", q.RST_RCVD);
                    sw.WriteLine("<EOR>");
                    written++;
                    if (written % 500 == 0)
                        progress?.Report($"Preparing QSO {written:N0} / {total:N0}");
                }
            }
            progress?.Report($"Preparing QSO {written:N0} / {total:N0}");
            return skipped;
        }

        // The QSO's frequency as TQSL wants it: MHz, via the shared normaliser.
        //
        // LoTW is stricter than the other services: TQSL rejects a contact whose FREQ contradicts its
        // BAND. So if the normalised number does not land inside the QSO's own band, FREQ is dropped
        // rather than guessed at - losing the frequency is much better than losing the QSO, and BAND
        // alone is what LoTW matches on.
        private static string FreqForLotw(QSO q)
        {
            if (q == null) return null;

            string text = HolyLogParser.NormalizeFreqToMhz(q.Freq);
            if (text == null) return null;

            if (!string.IsNullOrWhiteSpace(q.Band) &&
                !string.Equals(HolyLogParser.convertFreqToBand(text), q.Band.Trim(),
                               StringComparison.OrdinalIgnoreCase))
                return null;

            return text;
        }

        private static void WriteField(StreamWriter sw, string tag, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            sw.Write($"<{tag}:{value.Length}>{value} ");
        }
    }
}
