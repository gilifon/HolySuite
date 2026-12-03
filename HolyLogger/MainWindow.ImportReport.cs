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
    // The report shown and written after an import, and the small helpers that lay its text out.
    public partial class MainWindow
    {
        // The two files, each as a caption and its FULL path - shown as links, so the path can be read
        // and copied like text and opened with one click like a link.
        private static List<KeyValuePair<string, string>> FileLinks(AdifImportResult r)
        {
            var links = new List<KeyValuePair<string, string>>();
            if (!string.IsNullOrEmpty(r.ReportPath))
                links.Add(new KeyValuePair<string, string>("The report:", r.ReportPath));
            if (!string.IsNullOrEmpty(r.RejectsAdifPath))
                links.Add(new KeyValuePair<string, string>("The QSOs to correct:", r.RejectsAdifPath));
            return links;
        }

        // Opens a file in whatever the operator uses for it. If Windows has nothing associated, the
        // folder is shown instead with the file picked out, so the button always leads somewhere.
        private void OpenPath(string path)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception first)
            {
                Log.Swallow(first);
                try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\""); }
                catch (Exception swallowed)
                {
                    Log.Swallow(swallowed);
                    HolyMessageBox.ShowWarning("The report could not be opened. It is here:\n\n" + path,
                                               "Import report", this);
                }
            }
        }

        // The callsign to give a record that names no station of its own: the identity just confirmed
        // for a new log (not stored until the import finishes), else the log's own identity, else the
        // callsign the program is set to. Empty when nothing is known - such records are then rejected
        // rather than attributed to a station that may not have made them.
        private string FallbackStationCall(string programCallsign)
        {
            // Asked and answered "leave them out": nothing is filled in, so the parser turns them away.
            if (!_pendingImportFillMissingCall) return string.Empty;
            if (!string.IsNullOrWhiteSpace(_pendingImportCallsign)) return _pendingImportCallsign.Trim();
            try
            {
                if (dal != null)
                {
                    dal.GetLogIdentity(dal.ActiveLogId, out string logCall, out _);
                    if (!string.IsNullOrWhiteSpace(logCall)) return logCall.Trim();
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return (programCallsign ?? string.Empty).Trim();
        }

        // One ADIF record rebuilt from a QSO the database refused, so the rejects file holds a real
        // record for it too. Never throws: a report is not worth losing over a formatting slip.
        private static string SafeRecordText(QSO q)
        {
            if (q == null) return string.Empty;
            try { return BuildQrzAdif(q); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return string.Empty; }
        }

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
        private static string FormatAdifDate(string adif)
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

        // Centres a value in a fixed-width report column. The summary's two number columns sit under
        // headings much wider than the numbers ("NUMBER OF CASES" over a 7), and a right-justified
        // column of small numbers hugs the far edge of its heading instead of sitting beneath it.
        private static string Centred(string s, int width)
        {
            if (s == null) s = "";
            if (s.Length >= width) return s;
            int left = (width - s.Length) / 2;
            return new string(' ', left) + s + new string(' ', width - s.Length - left);
        }

        // HOW WIDE THE END-OF-IMPORT BOX IS.
        //
        // These two messages are the longest in the program - counts, a paragraph about what happens
        // next, two full file paths - and at the old 620 the box came out 1,022 pixels tall on a
        // 1,040-pixel desktop. Anything at all below the top of the screen, a remembered position or
        // an owner window that is not centred, and the OK button was under the bottom edge with no way
        // to reach it. The same words at 880 measure 860 tall: the SAME text, a shorter box, and 180
        // pixels of room under it. Measured, not guessed - wider than this buys almost nothing,
        // because what is left is mostly line breaks the width cannot take out.
        private const double ImportBoxWidth = 880;

        // The last line of any message that hands the operator a report: where to find it again. The
        // path above it is one click today and gone tomorrow - this says how to come back to it in a
        // week, when the message is long closed.
        private const string ReportsFooter =
            "Reports can be viewed at any time:\n**File → Open Reports Folder**";

        // How many individual rows a report section prints before it stops naming them one by one.
        //
        // A 77 MB ADIF holds a few hundred thousand contacts. A finding on even a tenth of them is tens
        // of thousands of lines - a report too big to open, built in a StringBuilder inside a 32-bit
        // process that ran out of memory on this very file once already. The COUNTS and the summary of
        // corrections stay complete and are what the operator acts on; only the naming stops.
        private const int MaxReportRows = 10000;

        // One cell of a report table: padded to its column, cut with an ellipsis when it will not fit.
        // Cutting matters more than showing every letter - one long value would otherwise push every
        // column after it out of line for that row alone, and a table that stops lining up is not one.
        // The Log Fixer's report has its own copy: these two files are read side by side and are meant
        // to look alike, but neither should have to reach into the other for a helper this small.
        private static string Pad(string text, int width)
        {
            string s = string.IsNullOrWhiteSpace(text) ? string.Empty : text.Trim();
            if (s.Length >= width) return s.Substring(0, Math.Max(1, width - 2)) + "… ";
            return s.PadRight(width);
        }

        // The rule that separates one section of a report from the next. The Log Fixer's report draws
        // the same line at the same width - the two files land in the same folder and are read one
        // after the other, and a reader should not have to notice which one they are holding.
        private const string ImportReportRule =
            "────────────────────────────────────────────────────────────────────";

        // A line of the summary: what it is, how many, and what to do about it.
        private static string SummaryRow(string label, int count, string tail)
        {
            return "  " + label.PadRight(27) + count.ToString("N0").PadLeft(9)
                 + (string.IsNullOrEmpty(tail) ? string.Empty : "   " + tail);
        }

        // "12.4 MB" / "873 KB" - the size the operator sees in Explorer, for the file the report names.
        private static string FileSizeText(string path)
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

        // What the operator answered when the import asked where the file should go, in his own words
        // rather than the enum's.
        private static string ChoiceSentence(ImportChoice choice)
        {
            switch (choice)
            {
                case ImportChoice.NewLog:  return "a NEW LOG of its own for this file";
                case ImportChoice.Replace: return "REPLACE the log that was open with this file";
                default:                   return "ADD this file to the log that was open";
            }
        }

        private void WriteImportReport(List<ImportReject> rejects, List<HolyLogParser.FilledField> filled,
                                       List<DataAccess.MergeNote> mergeFilled,
                                       List<DataAccess.MergeNote> mergeAmbiguous,
                                       List<QSO> droppedDuplicates, int droppedCount,
                                       int imported, int completed, int ambiguous,
                                       int recordsRead, int totalInLog,
                                       List<string> files, string logName,
                                       bool stopped, bool stoppedWhileReading,
                                       int undoneQsos, int undoneFields, bool undoFailed,
                                       int heldBefore, int replacedQsos,
                                       out string reportPath, out string rejectsAdifPath)
        {
            reportPath = null;
            rejectsAdifPath = null;
            try
            {
                string folder = DataAccess.ReportsFolder;
                string stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmm");
                string txt = System.IO.Path.Combine(folder, $"holylogger_import_report_{stamp}.txt");
                string adi = System.IO.Path.Combine(folder, $"holylogger_rejected_qsos_{stamp}.adi");

                ImportChoice choice = _importChoice;
                bool newLog = choice == ImportChoice.NewLog;
                int dropped = droppedCount;

                var sb = new StringBuilder();
                sb.AppendLine("HolyLogger — import report");
                sb.AppendLine(DateTime.Now.ToString("dddd d MMMM yyyy, HH:mm"));
                sb.AppendLine();

                // WHAT WAS ASKED FOR, AND OF WHAT.
                //
                // The report used to open on its numbers, and named neither the file it read nor the log
                // it wrote to nor which of the three things the operator had asked for. Read a week later
                // - or read by anyone but the person who ran it - "Added to the log: 0" cannot be judged
                // without them: it is a disaster under "replace the log", and it is exactly what
                // re-importing a file you already have is supposed to say.
                // STOPPED SAYS SO FIRST. Every number under it counts a PART of the file, and a report
                // that leads with "Added to the new log: 4,000" out of a file of 28,000 reads as a
                // failed import unless the first thing it says is that the operator stopped it.
                if (stopped)
                {
                    sb.AppendLine("YOU STOPPED THIS IMPORT.");
                    if (undoFailed)
                    {
                        sb.AppendLine("The import could NOT be undone. Part of the file is in your log.");
                        sb.AppendLine("What went in is listed below.");
                    }
                    else if (undoneQsos > 0 || undoneFields > 0)
                    {
                        sb.AppendLine("Everything it had done was put back. " + undoneQsos.ToString("N0")
                                      + " QSO(s) were taken out again and " + undoneFields.ToString("N0")
                                      + " QSO(s) had the fields this import filled emptied again.");
                        sb.AppendLine("Your log is exactly as it was before you started.");
                        sb.AppendLine("The numbers below are what the import HAD done before you stopped it.");
                        sb.AppendLine("None of it is in your log now.");
                    }
                    else if (stoppedWhileReading)
                    {
                        sb.AppendLine("It stopped while the file was still being read, so nothing was ever");
                        sb.AppendLine("stored. Your log is exactly as it was.");
                    }
                    else
                    {
                        sb.AppendLine("Nothing had been stored yet, so your log is exactly as it was.");
                    }
                    sb.AppendLine();
                }

                sb.AppendLine("What you asked for : " + ChoiceSentence(choice));
                if (files != null)
                {
                    bool first = true;
                    foreach (var f in files)
                    {
                        sb.AppendLine((first ? "File               : " : "                     ")
                                      + System.IO.Path.GetFileName(f));
                        string size = FileSizeText(f);
                        sb.AppendLine("                     " + f
                                      + (string.IsNullOrEmpty(size) ? string.Empty : "   (" + size + ")"));
                        first = false;
                    }
                }
                if (!string.IsNullOrWhiteSpace(logName))
                    sb.AppendLine((newLog ? "New log            : " : "Log                : ") + logName);
                string identity = ImportLogIdentity();
                if (!string.IsNullOrWhiteSpace(identity))
                    sb.AppendLine("Made under         : " + identity);
                sb.AppendLine();

                if (newLog)
                {
                    // EVERY RECORD THE FILE HELD, ACCOUNTED FOR.
                    //
                    // The numbers ADD UP, and that is the whole point of the block: read = added +
                    // repeated + turned away. Before, records could go missing between "read from the
                    // file" and "added to the log" with nothing to say where - the "Import Duplicates"
                    // option throws repeats away in silence, so a file of 100 could put 95 in the log
                    // and the report would print both figures without a word about the other five.
                    //
                    // The reconciliation is checked rather than trusted: if the numbers do not add up
                    // the report says so, instead of quietly presenting an arithmetic that is wrong.
                    sb.AppendLine(ImportReportRule);
                    sb.AppendLine(stopped ? "WHAT BECAME OF EVERY RECORD READ BEFORE YOU STOPPED"
                                          : "WHAT BECAME OF EVERY RECORD IN THE FILE");
                    sb.AppendLine(ImportReportRule);
                    sb.AppendLine();
                    sb.AppendLine(SummaryRow(stopped ? "Records read before Stop" : "Records read from the file",
                                             recordsRead, null));
                    sb.AppendLine("  " + new string('-', 36));
                    sb.AppendLine(SummaryRow("Added to the new log", imported, null));
                    if (dropped > 0)
                        sb.AppendLine(SummaryRow("Repeated inside the file", dropped, "not stored — listed below"));
                    if (completed > 0)
                        sb.AppendLine(SummaryRow("Already added by this import", completed, "nothing was added twice"));
                    sb.AppendLine(SummaryRow("Could not be stored", rejects.Count,
                                             rejects.Count > 0 ? "listed below, and handed back as an ADIF"
                                                               : "nothing was turned away"));
                    // A STOPPED RUN IS ALLOWED NOT TO ADD UP. Records read and then abandoned are the
                    // difference, and they are the operator's own doing - saying "please report this"
                    // about them would be crying wolf on the one line that has to keep its meaning.
                    int unaccounted = recordsRead - imported - dropped - completed - rejects.Count;
                    if (unaccounted != 0)
                        sb.AppendLine(SummaryRow(stopped ? "Read, then abandoned" : "Not accounted for", unaccounted,
                                                 stopped ? "you stopped the import before these were saved"
                                                         : "please report this - the figures above should add up"));
                    sb.AppendLine();

                    // A STOPPED NEW-LOG IMPORT KEEPS NOTHING, so "Now in this log" would name a log
                    // that is about to be deleted - the log was made for this file and goes with it.
                    // The report is written a moment before that happens, so it says what is about to
                    // be true rather than a count nobody will ever be able to check.
                    if (stopped)
                    {
                        sb.AppendLine("  Nothing was kept. The log created for this import is removed when you");
                        sb.AppendLine("  stop it, so your logs are as they were before you started. Import the");
                        sb.AppendLine("  file again when you want it - it starts from the beginning.");
                    }
                    else
                    {
                        sb.AppendLine(SummaryRow("Now in this log", totalInLog, null));
                    }
                    sb.AppendLine();
                }
                else
                {
                    // ── MERGE AND REPLACE, ACCOUNTED FOR THE SAME WAY ────────────────────────────────
                    //
                    // The same spine as the new-log summary: every record the file held, said once,
                    // ending in a total that can be checked against the log itself. What differs is
                    // where a record can END UP - a log that already holds QSOs can recognise one, and
                    // then the record adds nothing and is not lost either.
                    //
                    // The old block printed six unrelated lines that did not add up to anything and
                    // never named the log's size before the import, so "Added: 1,204" could not be
                    // placed against anything. Both ends are printed now: what the log held, and what
                    // it holds.
                    bool replacing = choice == ImportChoice.Replace;

                    sb.AppendLine(ImportReportRule);
                    sb.AppendLine(stopped ? "WHAT BECAME OF EVERY RECORD READ BEFORE YOU STOPPED"
                                          : "WHAT BECAME OF EVERY RECORD IN THE FILE");
                    sb.AppendLine(ImportReportRule);
                    sb.AppendLine();
                    sb.AppendLine(SummaryRow(stopped ? "Records read before Stop" : "Records read from the file",
                                             recordsRead, null));
                    sb.AppendLine("  " + new string('-', 36));
                    sb.AppendLine(SummaryRow("Added to the log", imported, null));

                    // Replace does not match against the log: the QSOs in it are the ones being thrown
                    // away, so these two lines are always zero there and are not printed at all.
                    if (!replacing)
                    {
                        int changed = mergeFilled == null ? 0 : mergeFilled.Count;
                        sb.AppendLine(SummaryRow("Already in your log", completed,
                                                 completed > 0 ? "nothing added twice" : null));
                        if (completed > 0)
                            sb.AppendLine(SummaryRow("   of those, filled in", changed,
                                                     changed > 0 ? "empty fields filled from the file — listed below"
                                                                 : "nothing was written; they were complete already"));
                        if (ambiguous > 0)
                            sb.AppendLine(SummaryRow("Matched two QSOs at once", ambiguous,
                                                     "left alone — listed below"));
                    }

                    if (dropped > 0)
                        sb.AppendLine(SummaryRow("Repeated inside the file", dropped, "not stored — listed below"));

                    sb.AppendLine(SummaryRow("Could not be stored", rejects.Count,
                                             rejects.Count > 0 ? "listed below, and handed back as an ADIF"
                                                               : "nothing was turned away"));

                    int unaccounted = recordsRead - imported - dropped - completed - ambiguous - rejects.Count;
                    if (unaccounted != 0)
                        sb.AppendLine(SummaryRow(stopped ? "Read, then abandoned" : "Not accounted for", unaccounted,
                                                 stopped ? "you stopped the import before these were saved"
                                                         : "please report this - the figures above should add up"));
                    sb.AppendLine();

                    // BOTH ENDS OF THE LOG. One number is a fact; two are a change, which is what an
                    // import is.
                    if (heldBefore >= 0)
                        sb.AppendLine(SummaryRow("This log held before", heldBefore, null));
                    if (replacing && replacedQsos > 0)
                        sb.AppendLine(SummaryRow("Removed by the replace", replacedQsos,
                                                 "the QSOs it held before — your backup ADIF has them"));
                    if (stopped)
                    {
                        sb.AppendLine();
                        if (undoFailed)
                            sb.AppendLine("  The import could NOT be undone, so some of the above is still in your log.");
                        else
                            sb.AppendLine("  Nothing above is in your log. It was all put back.");
                    }
                    sb.AppendLine(SummaryRow("This log holds now", totalInLog, null));
                    sb.AppendLine();
                }

                if (rejects.Count > 0)
                {
                    sb.AppendLine("────────────────────────────────────────────────────────────────────");
                    sb.AppendLine($"COULD NOT BE STORED ({rejects.Count:N0})");
                    sb.AppendLine("────────────────────────────────────────────────────────────────────");
                    sb.AppendLine();
                    sb.AppendLine("Each of these is in your file and is NOT in your log. A QSO cannot be");
                    sb.AppendLine("stored without a callsign, a date, a time, a band, a mode and the");
                    sb.AppendLine("station callsign it was made under.");
                    sb.AppendLine();
                    sb.AppendLine("The same records are saved beside this report as:");
                    sb.AppendLine("    " + System.IO.Path.GetFileName(adi));
                    sb.AppendLine("Correct them there and import that file — anything already in your log");
                    sb.AppendLine("is recognised, so nothing will be duplicated.");
                    sb.AppendLine();
                    sb.AppendLine("  " + Pad("Date", 12) + Pad("Time", 7) + Pad("Callsign", 14)
                                  + Pad("Band", 7) + Pad("Mode", 7) + Pad("Why it was not stored", 34)
                                  + "Where in the file");
                    sb.AppendLine("  " + Pad(new string('-', 10), 12) + Pad(new string('-', 5), 7)
                                  + Pad(new string('-', 12), 14) + Pad(new string('-', 5), 7)
                                  + Pad(new string('-', 5), 7) + Pad(new string('-', 32), 34)
                                  + new string('-', 30));

                    foreach (var r in rejects)
                    {
                        string where = r.Number > 0
                            ? $"{r.FileName}, record {r.Number:N0}"
                            : r.FileName;
                        sb.AppendLine(("  " + Pad(FormatAdifDate(r.Date), 12) + Pad(r.Time, 7)
                                       + Pad(string.IsNullOrWhiteSpace(r.Call) ? "—" : r.Call, 14)
                                       + Pad(r.Band, 7) + Pad(r.Mode, 7)
                                       + Pad(r.Reason, 34) + where).TrimEnd());
                    }
                    sb.AppendLine();
                }

                // WHAT THE "Import Duplicates" OPTION THREW AWAY.
                //
                // These never reached the log and never reached the rejects file either: with that option
                // off the parser drops them where it stands, so until now they were the difference between
                // two numbers in a report that never mentioned them. Named here, with the rule that
                // decided it spelled out - the rule is coarser than the one the log itself uses for a
                // duplicate, and an operator who is losing contacts to it deserves to see which.
                if (dropped > 0)
                {
                    sb.AppendLine(ImportReportRule);
                    sb.AppendLine($"REPEATED INSIDE THE FILE ({dropped:N0})");
                    sb.AppendLine(ImportReportRule);
                    sb.AppendLine();
                    sb.AppendLine("The file itself holds each of these contacts more than once, and Options →");
                    sb.AppendLine("Import → \"Import Duplicates\" is switched off, so only the first of each was");
                    sb.AppendLine("kept. Two records are the same contact when the callsign, the date, the");
                    sb.AppendLine("band, the mode and the MINUTE are all the same — the same rule the Log Fixer");
                    sb.AppendLine("and Tools → Remove Duplicates use. Two contacts with the same station at");
                    sb.AppendLine("different times of day are two contacts, and both were kept.");
                    sb.AppendLine();
                    sb.AppendLine("If you want them all, switch \"Import Duplicates\" on and import the file");
                    sb.AppendLine("again — whatever is already in the log is recognised, so nothing else will");
                    sb.AppendLine("be duplicated.");
                    sb.AppendLine();
                    sb.AppendLine("  " + Pad("Date", 12) + Pad("Time", 7) + Pad("Callsign", 14)
                                  + Pad("Band", 7) + Pad("Mode", 7) + "Station");
                    sb.AppendLine("  " + Pad(new string('-', 10), 12) + Pad(new string('-', 5), 7)
                                  + Pad(new string('-', 12), 14) + Pad(new string('-', 5), 7)
                                  + Pad(new string('-', 5), 7) + new string('-', 12));

                    int shownDupes = 0;
                    foreach (var q in droppedDuplicates)
                    {
                        if (shownDupes >= MaxReportRows)
                        {
                            sb.AppendLine($"  … and {dropped - shownDupes:N0} more, not listed one by one.");
                            break;
                        }
                        shownDupes++;
                        sb.AppendLine(("  " + Pad(FormatAdifDate(q.Date), 12) + Pad(q.Time, 7)
                                       + Pad(string.IsNullOrWhiteSpace(q.DXCall) ? "—" : q.DXCall, 14)
                                       + Pad(q.Band, 7) + Pad(q.Mode, 7) + (q.MyCall ?? string.Empty)).TrimEnd());
                    }

                    // The parser keeps at most 10,000 of them - they are whole QSOs and it has already
                    // thrown them away. The count above is the true one; this says why the list is
                    // shorter than the count, rather than leaving the two to disagree in silence.
                    if (dropped > droppedDuplicates.Count)
                        sb.AppendLine($"  … and {dropped - droppedDuplicates.Count:N0} more, not listed one by one.");

                    sb.AppendLine();
                }

                if (filled.Count > 0)
                {
                    sb.AppendLine("────────────────────────────────────────────────────────────────────");
                    sb.AppendLine($"FILLED IN FOR YOU ({filled.Count:N0})");
                    sb.AppendLine("────────────────────────────────────────────────────────────────────");
                    sb.AppendLine();
                    sb.AppendLine("These records were missing a field that the rest of the record already");
                    sb.AppendLine("answered, so it was worked out instead of turning the QSO away.");
                    sb.AppendLine();
                    // No Date or Time columns: the parser keeps neither for a filled field, and a column
                    // of nothing but dashes is worse than no column.
                    sb.AppendLine("  " + Pad("Callsign", 14) + Pad("Field", 20) + Pad("Value", 20)
                                  + "Taken from");
                    sb.AppendLine("  " + Pad(new string('-', 12), 14) + Pad(new string('-', 18), 20)
                                  + Pad(new string('-', 18), 20) + new string('-', 30));

                    foreach (var f in filled)
                        sb.AppendLine(("  " + Pad(string.IsNullOrWhiteSpace(f.Call) ? "—" : f.Call, 14)
                                       + Pad(f.Field, 20) + Pad(f.Value, 20) + f.From).TrimEnd());
                    sb.AppendLine();
                }

                // ── WHAT WAS CHANGED IN QSOs YOU ALREADY HAD ────────────────────────────────────────
                //
                // The one part of an import that alters contacts already in the log. Everything else
                // either adds a QSO or turns one away; this writes into stored ones, and afterwards they
                // look exactly as though they always held the values. Named field by field, with what
                // went in, because that is the only chance anyone has to spot a bad file writing over
                // good QSOs - and the only record of it that will ever exist.
                if (completed > 0)
                {
                    int changed = mergeFilled == null ? 0 : mergeFilled.Count;

                    sb.AppendLine("────────────────────────────────────────────────────────────────────");
                    sb.AppendLine($"ALREADY IN YOUR LOG ({completed:N0})");
                    sb.AppendLine("────────────────────────────────────────────────────────────────────");
                    sb.AppendLine();
                    sb.AppendLine("These records matched a QSO your log already held, so none of them added");
                    sb.AppendLine("a contact. Where the file held something in a field that was EMPTY here,");
                    sb.AppendLine("it was filled in; nothing that already had a value was touched.");
                    sb.AppendLine();
                    sb.AppendLine($"  Matched and changed  : {changed:N0}");
                    sb.AppendLine($"  Matched, nothing new : {completed - changed:N0}");
                    sb.AppendLine();

                    // A MERGE THAT CHANGED NOTHING STILL SAYS SO. Re-importing a file the log already
                    // holds is the commonest thing an operator does with an import, and "it added nothing
                    // and changed nothing" is the answer he is looking for - printed, not left to be
                    // inferred from a report that has no section about it.
                    if (changed == 0)
                    {
                        sb.AppendLine("  Nothing was written. Every record was already complete here.");
                        sb.AppendLine();
                    }
                    else
                    {
                        // ONE LINE PER FIELD, with the contact repeated on each. A QSO that gained three
                        // fields is three lines - which is longer, and is the shape that sorts, greps and
                        // pastes into a spreadsheet. The alternative, a contact line with its fields
                        // indented underneath, cannot do any of those.
                        sb.AppendLine("  " + Pad("Date", 12) + Pad("Time", 7) + Pad("Callsign", 14)
                                      + Pad("Band", 7) + Pad("Mode", 7) + Pad("Field", 16) + "Written");
                        sb.AppendLine("  " + Pad(new string('-', 10), 12) + Pad(new string('-', 5), 7)
                                      + Pad(new string('-', 12), 14) + Pad(new string('-', 5), 7)
                                      + Pad(new string('-', 5), 7) + Pad(new string('-', 14), 16)
                                      + new string('-', 30));

                        int shown = 0;
                        foreach (var m in mergeFilled)
                        {
                            if (shown >= MaxReportRows)
                            {
                                sb.AppendLine($"  … and {mergeFilled.Count - shown:N0} more, not listed one by one.");
                                break;
                            }
                            shown++;
                            foreach (var f in m.Fields)
                                sb.AppendLine(("  " + Pad(FormatAdifDate(m.Date), 12) + Pad(m.Time, 7)
                                               + Pad(string.IsNullOrWhiteSpace(m.Call) ? "—" : m.Call, 14)
                                               + Pad(m.Band, 7) + Pad(m.Mode, 7)
                                               + Pad(f.Key, 16) + f.Value).TrimEnd());
                        }
                        sb.AppendLine();
                    }
                }

                // MATCHED TWO CONTACTS AT ONCE, so nothing was done. The log holds this QSO more than
                // once for the same minute, and there is no honest way to choose which copy the record
                // belongs to. Naming them, not judging them: whether those copies are duplicates is the
                // Log Fixer's question and it has a kind of its own for it.
                if (mergeAmbiguous != null && mergeAmbiguous.Count > 0)
                {
                    sb.AppendLine("────────────────────────────────────────────────────────────────────");
                    sb.AppendLine($"MATCHED MORE THAN ONE QSO — LEFT ALONE ({ambiguous:N0})");
                    sb.AppendLine("────────────────────────────────────────────────────────────────────");
                    sb.AppendLine();
                    sb.AppendLine("Your log holds this contact more than once for the same minute, so there");
                    sb.AppendLine("was no way to tell which copy the record belonged to. Nothing was written");
                    sb.AppendLine("and nothing was added. The Log Fixer lists repeated contacts under");
                    sb.AppendLine("\"Duplicate contact\" if you want to deal with them.");
                    sb.AppendLine();

                    sb.AppendLine("  " + Pad("Date", 12) + Pad("Time", 7) + Pad("Callsign", 14)
                                  + Pad("Band", 7) + "Mode");
                    sb.AppendLine("  " + Pad(new string('-', 10), 12) + Pad(new string('-', 5), 7)
                                  + Pad(new string('-', 12), 14) + Pad(new string('-', 5), 7)
                                  + new string('-', 5));

                    int shown = 0;
                    foreach (var m in mergeAmbiguous)
                    {
                        if (shown >= MaxReportRows)
                        {
                            sb.AppendLine($"  … and {mergeAmbiguous.Count - shown:N0} more, not listed one by one.");
                            break;
                        }
                        shown++;
                        sb.AppendLine(("  " + Pad(FormatAdifDate(m.Date), 12) + Pad(m.Time, 7)
                                       + Pad(string.IsNullOrWhiteSpace(m.Call) ? "—" : m.Call, 14)
                                       + Pad(m.Band, 7) + m.Mode).TrimEnd());
                    }
                    sb.AppendLine();
                }

                // THE COUNTRY SECTIONS ARE GONE FROM THIS REPORT.
                //
                // They were 'HolyLogger suggests', 'same country spelled differently' and 'counts
                // towards no country' - three judgements about whether a QSO is right, made here while
                // the file was read. The Log Fixer judges the same QSOs from its own code a moment
                // later, and the two disagreed: T9/VE6PR was proposed for correction by this report and
                // accepted without comment by the Fixer, because only the Fixer knew that a stroke
                // callsign names two countries and the operator's own answer settles it.
                //
                // One question, one authority. This report now says only what the import DID - what it
                // could not store, and what it had to work out - and the Fixer, which opens by itself
                // when the import finishes, says whether the log is right.

                System.IO.File.WriteAllText(txt, sb.ToString(), Encoding.UTF8);
                reportPath = txt;
                Reports.Note(txt);

                if (rejects.Count > 0)
                {
                    var adif = new StringBuilder();
                    adif.AppendLine("HolyLogger — QSOs that could not be imported.");
                    adif.AppendLine("Each record below is preceded by the reason it was turned away.");
                    adif.AppendLine("Correct them and import this file; QSOs already in the log are recognised.");
                    adif.AppendLine("<adif_ver:5>3.1.4");
                    adif.AppendLine("<programid:10>HolyLogger");
                    adif.AppendLine("<eoh>");
                    adif.AppendLine();
                    foreach (var r in rejects)
                    {
                        // A record rebuilt from a refused QSO already ends with its own <eor>; one
                        // taken verbatim from the file does not, because the file's <EOR> is what the
                        // reader stopped at. Strip either way and write exactly one.
                        string body = (r.Raw ?? string.Empty).Trim();
                        if (body.EndsWith("<eor>", StringComparison.OrdinalIgnoreCase))
                            body = body.Substring(0, body.Length - "<eor>".Length).TrimEnd();
                        if (body.Length == 0) continue;   // nothing to correct; the report still names it

                        // The reason sits OUTSIDE the record's fields: a reader that understands ADIF
                        // takes the tags and ignores this line, and a person opening the file in an
                        // editor sees straight away what to fix.
                        adif.AppendLine($"// {r.Reason}");
                        adif.AppendLine(body);
                        adif.AppendLine("<eor>");
                        adif.AppendLine();
                    }
                    System.IO.File.WriteAllText(adi, adif.ToString(), Encoding.UTF8);
                    rejectsAdifPath = adi;
                }
            }
            catch (Exception swallowed)
            {
                // The import itself succeeded; failing to write a report must not undo it.
                Log.Swallow(swallowed);
            }
        }
    }
}
