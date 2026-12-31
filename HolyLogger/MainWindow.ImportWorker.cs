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
    // The import itself, done in the background: reading the file, storing the QSOs, and the progress
    // shown meanwhile.
    public partial class MainWindow
    {
        // From the start of the reading until the last message about it is closed: until then the import still has its
        // log to finish, or to take away again.
        System.Threading.Tasks.TaskCompletionSource<bool> _importDone;
        internal bool ImportRunning { get { return _importDone != null && !_importDone.Task.IsCompleted; } }

        private void AdifHandlerWorker_ProgressChanged(object sender, ProgressChangedEventArgs e)
        {
            // A PROGRESS REPORT THAT ARRIVES AFTER THE END IS THROWN AWAY.
            //
            // ReportProgress does not deliver the message, it POSTS it: the worker can finish, the
            // completion handler can hide the spinner, and a report posted a moment before the end then
            // arrives and shows it again - with nothing left to hide it, so it turned for ever. That is
            // what was seen after a stop: the import really had stopped, and the spinner was left
            // spinning over a program that had finished.
            if (!_importRunning) return;

            // NOTHING MOVES WHILE THE STOP QUESTION IS ON THE SCREEN. The import holds still at its next
            // checkpoint until the question is answered, so there is nothing new to report anyway - and
            // any report already posted before it stopped is dropped here rather than climbing behind
            // the very dialog asking whether to stop. Answer No and it picks up where it left off.
            if (_stopConfirmOpen) return;

            ToggleUploadProgress(Visibility.Visible);

            // ONCE HE HAS SAID STOP, THE PERCENTAGES ARE NOT SHOWN ANY MORE. The worker reports its
            // progress for a few seconds yet - it has a batch to finish, a log to put back and a grid to
            // reload - and those numbers climbing after Stop read as "it ignored me". What it is
            // actually doing is said instead, and it is the last thing this label says.
            if (_importStopping)
            {
                UploadProgress = "Stopping — putting your log back…";
                return;
            }

            UploadProgress = e.UserState as string ?? (e.ProgressPercentage.ToString() + "%");
        }

        // HAS THE OPERATOR STOPPED IT? Asked at every checkpoint: before each file, before the import
        // puts a question on the screen, before each batch is saved, and once more before anything is
        // made permanent.
        //
        // IT ASKS AND RETURNS. It used to WAIT here while the "Stop the import?" question was on the
        // screen, so that the import would pause while the operator decided. That waiting froze the
        // whole program: a worker thread that blocks on a flag the screen thread owns is one half of a
        // deadlock, and the program stopped answering the mouse with the spinner still turning - drawn
        // by Windows, over a program that was no longer running. The pause was worth nothing anyway:
        // whatever the import does in those few seconds is undone with the rest of it.
        //
        // Called on the worker thread only.
        private bool StopWasAskedFor()
        {
            // THE IMPORT HOLDS STILL WHILE THE QUESTION IS ON THE SCREEN.
            //
            // Without this it went on working behind the dialog and could FINISH before the operator
            // answered - and a finished import has nothing left to stop, so it announced its success
            // and opened the Log Fixer over the question asking whether to stop it. That is what a man
            // who pressed Stop and then read something for a minute actually got.
            //
            // BOUNDED, because this is a worker thread waiting on the screen thread and that is the
            // shape a hang has. Five minutes is far longer than anyone stares at a Yes/No box, and if
            // it is ever reached the import simply carries on rather than standing there for ever.
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (_stopConfirmOpen && waited.Elapsed.TotalMinutes < 5)
                System.Threading.Thread.Sleep(50);

            if (_stopConfirmOpen)
                Log.Warn("STOP: the question has been on screen for five minutes; the import is carrying on.");

            return AdifHandlerWorker != null && AdifHandlerWorker.CancellationPending;
        }

        private void AdifHandlerWorker_DoWork(object sender, DoWorkEventArgs e)
        {
            // Capture UI-dependent values on the calling thread before going to background work
            // FIXED SINCE 2026-12-09 (his ruling): two ticks are gone from Options > Import Settings. A
            // general logger takes every WARC QSO in a file ("Allow WARC Bands" as if ticked), and keeps
            // the file's own Operator ("Override file with GUI value" as if unticked - the loop that put
            // the main window's Operator into every imported QSO is gone). The settings IsParseWARC and
            // IsOverrideOperatorFromFile are no longer read, whatever they say.
            bool isParseDuplicates = Properties.Settings.Default.IsParseDuplicates;
            bool isParseWARC = true;
            // THE BOX, NOT THE SAVED SETTING. A callsign typed into the station box is written to the
            // setting only when the box loses focus, so typing one and importing straight away left this
            // holding the callsign BEFORE the change - and the import then answered for the old station.
            string myCallsign = this.Dispatcher.Invoke(() => (TB_MyCallsign.Text ?? string.Empty).Trim());
            List<string> files = this.Dispatcher.Invoke(() => ImportFileQ.ToList());

            int faultyQSO = 0;
            int importedQsoCount = 0;
            int completedQso = 0;    // records that completed a QSO the log already had
            int ambiguousQso = 0;    // matched, but two candidates were equally close - left alone
            var rejects = new List<ImportReject>();                    // what did not make it, and why
            var filledIn = new List<HolyLogParser.FilledField>();      // what was worked out from the record
            // WHAT THE MERGE DID TO QSOs THE LOG ALREADY HELD. Filling empty fields on stored contacts is
            // the one thing an import does that leaves no trace of its own - afterwards the QSO looks as
            // though it always held the value - so it is written down as it happens.
            var mergeFilled = new List<DataAccess.MergeNote>();
            var mergeAmbiguous = new List<DataAccess.MergeNote>();
            // Records the "Import Duplicates" option threw away before the log was ever consulted -
            // empty unless that option is off. Gathered so the report can account for them.
            var droppedDuplicates = new List<QSO>();
            // How many were dropped ALL TOLD. The list above stops collecting after 10,000 - they are
            // whole QSOs and this program has 3 GB to live in - so its Count is not the answer.
            int droppedCount = 0;

            // No list of country disagreements and no list of contacts that count towards no country:
            // both were this code judging a QSO, and the Log Fixer is the one authority on that. It opens
            // by itself when the import finishes. What is gathered here is only what the import alone
            // knows - what could not be stored, and what had to be worked out.
            // THE OPERATOR PRESSED STOP. Two facts, not one: that it was stopped, and whether it was
            // stopped early enough that the log was never touched.
            bool stopped = false;
            bool stoppedWhileReading = false;

            int recordsRead = 0;                                       // what the file(s) held, all told
            const int importBatchSize = 500;
            int lastReportedPercent = 0;
            const int readPhasePercent = 3;
            const int parsePhaseEndPercent = 78;
            const int savePhaseStartPercent = 79;
            const int savePhaseEndPercent = 95;
            const int refreshPhaseStartPercent = 96;
            const int refreshPhaseEndPercent = 100;

            // Named once, for the failure report: which log the operator is importing INTO and how much
            // it already holds is half the explanation when an import runs out of room.
            string logName = null;
            int qsosAlreadyInLog = -1;
            // WHERE THE LOG STOOD BEFORE THIS IMPORT TOUCHED IT, so that pressing Stop can put it back.
            // Taken before the first record is read, and only good for the log open now.
            DataAccess.ImportUndo undo = null;
            // A file was missing, empty, gave no QSO, or broke off part-way. A Replace must then not throw
            // the old QSOs away - see DataAccess.SettleReplace.
            bool aFileFailed = false;
            try
            {
                lock (_syncLock)
                {
                    logName = dal.GetLogName(dal.ActiveLogId);
                    qsosAlreadyInLog = dal.GetQsoCountForLog(dal.ActiveLogId);
                }
                undo = new DataAccess.ImportUndo
                {
                    LogId = dal.ActiveLogId,
                    HighWaterQsoId = dal.MaxQsoId(dal.ActiveLogId)
                };
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            foreach (var filename in files)
            {
                // Several files can be dropped at once. Stop means stop: the ones not started are not
                // started, and a stop being decided on right now is waited for rather than raced.
                if (StopWasAskedFor()) { stopped = true; break; }

                long fileBytes = 0;
                try
                {
                    _importPhase = "getting ready";
                    lastReportedPercent = 1;
                    AdifHandlerWorker.ReportProgress(lastReportedPercent, "Preparing import 1%");

                    if (!File.Exists(filename))
                    {
                        aFileFailed = true;
                        this.Dispatcher.Invoke(() =>
                            HolyMessageBox.ShowError($"File not found:\n{filename}\n\n"
                                + "It has been moved, renamed or deleted since you picked it. Choose it again.",
                                "Import Error", this));
                        continue;
                    }

                    try { fileBytes = new FileInfo(filename).Length; }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }

                    _importPhase = "reading the file from the disk";
                    lastReportedPercent = readPhasePercent;
                    AdifHandlerWorker.ReportProgress(lastReportedPercent, "Reading file 3%");
                    string RawAdif = AdifText.ReadFile(filename);

                    if (string.IsNullOrWhiteSpace(RawAdif))
                    {
                        aFileFailed = true;
                        this.Dispatcher.Invoke(() =>
                            HolyMessageBox.ShowWarning($"File is empty:\n{filename}\n\n"
                                + "There is nothing in it to import. Export it again from the program that made it.",
                                "Import Error", this));
                        continue;
                    }

                    var parser = new HolyLogParser(RawAdif,
                        HolyLogParser.IsIsraeliStation(myCallsign) ? HolyLogParser.Operator.Israeli : HolyLogParser.Operator.Foreign,
                        isParseDuplicates, isParseWARC);

                    // Stop while READING costs the log nothing: not one record has been written yet.
                    // Waits while the "Stop the import?" question is on screen, so the file stops being
                    // read the moment the operator presses Stop rather than carrying on behind the
                    // question he is answering. If he says No it goes straight back to reading.
                    parser.StopRequested = StopWasAskedFor;

                    // Whose log this is, for records that name no station callsign at all. The identity
                    // just confirmed for a brand-new log comes first (it is not written to the log until
                    // the import finishes), then the log's stored identity, then the station callsign
                    // the program is set to.
                    parser.DefaultStationCall = FallbackStationCall(myCallsign);

                    _importPhase = "reading the records out of the file";
                    parser.Parse(parseProgress =>
                    {
                        // The phase carries HOW FAR, because "it died reading the file" and "it died
                        // reading the file at 96%" point at different things.
                        _importPhase = $"reading the records out of the file ({parseProgress}% of it read)";
                        int percent = readPhasePercent + (int)Math.Floor((parseProgress * (parsePhaseEndPercent - readPhasePercent)) / 100.0);
                        if (percent > lastReportedPercent)
                        {
                            lastReportedPercent = percent;
                            AdifHandlerWorker.ReportProgress(percent, $"Parsing ADIF {parseProgress}%");
                        }
                    });
                    // STOPPED WHILE READING: the file is abandoned whole. Keeping the part that had
                    // been read would put a piece of a logbook in the log - chosen by how fast the
                    // disk was, which is no way to decide what an operator's log contains. Nothing was
                    // written, so there is nothing to undo either.
                    if (parser.Stopped)
                    {
                        stopped = true;
                        stoppedWhileReading = true;
                        recordsRead += parser.RecordsRead;
                        break;
                    }

                    List<QSO> rawQSOList = parser.GetRawQSO();

                    // Everything the file held that could not become a QSO, kept with its own text so
                    // the report can name it and hand it back.
                    string shortName = System.IO.Path.GetFileName(filename);
                    foreach (var r in parser.GetRejected())
                        rejects.Add(new ImportReject
                        {
                            FileName = shortName, Number = r.Number, Reason = r.Reason, Raw = r.Raw,
                            Call = r.Call, Date = r.Date, Time = r.Time, Band = r.Band, Mode = r.Mode,
                        });
                    filledIn.AddRange(parser.GetFilled());
                    droppedDuplicates.AddRange(parser.GetDroppedDuplicates());
                    droppedCount += parser.DroppedDuplicateCount;
                    recordsRead += parser.RecordsRead;

                    RawAdif = null;   // large file string no longer needed; free it before the save phase
                    int count = rawQSOList.Count;

                    // WHAT THE FILE ACTUALLY GAVE, written down every time. An import that took nothing
                    // was reported twice from two different machines and the log said nothing at all
                    // about it - not the file, not its size, not whether the records were read and
                    // turned away or never read. One line, so the next report answers itself.
                    Log.Warn(string.Format(CultureInfo.InvariantCulture,
                        "IMPORT: file={0}  {1:N0} bytes  mode={2}  ->  {3:N0} records read, " +
                        "{4:N0} QSOs, {5:N0} turned away, {6:N0} dropped as repeats",
                        System.IO.Path.GetFileName(filename), fileBytes, _importChoice,
                        parser.RecordsRead, count, parser.GetRejected().Count,
                        parser.DroppedDuplicateCount));

                    if (count == 0)
                    {
                        aFileFailed = true;
                        // "Nothing here" and "everything here was turned away" are two different
                        // things, and the operator of a file whose every record is missing a field
                        // must not be told their file is empty. The report written at the end says
                        // which records and why; this only points at it.
                        int turnedAway = parser.GetRejected().Count;
                        string why = turnedAway > 0
                            ? $"All {turnedAway:N0} of its records were turned away. The report says which, and why. Open it with File → Open Reports Folder."
                            : "The file may be in an unsupported format or empty.";
                        if (StopWasAskedFor()) { stopped = true; break; }
                        this.Dispatcher.Invoke(() =>
                            HolyMessageBox.ShowWarning($"No QSOs were taken from:\n{filename}\n\n{why}", "Import Warning", this));
                        continue;
                    }

                    // NO CALLSIGN QUESTION HERE ANY MORE. It was asked at this point - after the whole
                    // file had been read - and then before the reading started, and is now not asked at
                    // all: the log's own identity dialogs cover it, before the import runs.

                    // IMPORTING A FILE THE LOG ALREADY HOLDS. Every record is first matched against the
                    // QSOs already in this log: the ones that are already here COMPLETE those QSOs (filling
                    // only empty fields), and only the genuinely new ones go on to be inserted.
                    //
                    // That is what makes "just import your file again" a safe instruction. Older versions
                    // kept about a third of an ADIF and dropped the rest, so the only copy of an operator's
                    // award credits, counties and QSL routes is the file they imported from - and asking
                    // them to import it again used to double their log. It also means someone who has been
                    // logging here since their first import keeps those newer QSOs: they are not in the
                    // file, so nothing here touches them.
                    // NOT WHEN REPLACING. Replace means the file becomes the log; the QSOs still sitting
                    // in it are the ones about to be thrown away, and matching against them would fill
                    // in QSOs that are on their way out and drop records that belong in the new log.
                    // They are only still there because the deleting now happens at the end.
                    int completedThisFile = 0, ambiguousThisFile = 0;
                    var matchedInLog = new List<KeyValuePair<QSO, QSO>>();
                    if (_importChoice != ImportChoice.Replace)
                    {
                        _importPhase = $"checking which of the file's {count:N0} QSOs this log already has";
                        AdifHandlerWorker.ReportProgress(lastReportedPercent, "Checking for QSOs already in this log");
                        lock (_syncLock)
                        {
                            rawQSOList = dal.CompleteExistingQsos(rawQSOList, dal.ActiveLogId,
                                                                  out completedThisFile, out ambiguousThisFile,
                                                                  null, mergeFilled, mergeAmbiguous, undo,
                                                                  matchedInLog);
                        }
                    }

                    _importPhase = "settling the comments of contacts the file holds twice";
                    ResolveImportComments(parser.GetDroppedCommentCopies(), matchedInLog, undo);
                    completedQso += completedThisFile;
                    ambiguousQso += ambiguousThisFile;
                    count = rawQSOList.Count;   // what is left is what actually gets inserted

                    // Sent, waiting or not sent, as the file says; nothing is asked and nothing is guessed.
                    ApplyImportUploadStates(rawQSOList);
                    if (count > 0)
                        Log.Warn(string.Format(CultureInfo.InvariantCulture,
                            "IMPORT: {0} does not say if sent, imported as not sent - LoTW {1:N0}, eQSL {2:N0}, QRZ {3:N0}, Club Log {4:N0}",
                            shortName, rawQSOList.Count(q => q.FileLotwSent == null), rawQSOList.Count(q => q.FileEqslSent == null),
                            rawQSOList.Count(q => q.FileQrzSent == null), rawQSOList.Count(q => q.FileClublogSent == null)));

                    for (int i = 0; i < count; i += importBatchSize)
                    {
                        // BETWEEN BATCHES, never inside one. A batch is one transaction; stopping in
                        // the middle of it would leave the question of what a half-written batch is,
                        // and 500 QSOs is a fraction of a second. What went in before the press stays
                        // in - it is stored, and the report says how much of the file made it.
                        if (StopWasAskedFor()) { stopped = true; break; }

                        _importPhase = $"saving to the log (QSO {i + 1:N0} of {count:N0})";
                        List<QSO> batch = rawQSOList.Skip(i).Take(importBatchSize).ToList();
                        int batchFaulty;
                        int batchStartIndex = i;
                        var refused = new List<KeyValuePair<QSO, string>>();
                        lock (_syncLock)
                        {
                            batchFaulty = dal.InsertBatch(batch, processedInBatch =>
                            {
                                int processedOverall = batchStartIndex + processedInBatch;
                                int savePercent = (int)Math.Ceiling((float)processedOverall * 100 / count);
                                int percent = savePhaseStartPercent + (int)Math.Floor((savePercent * (savePhaseEndPercent - savePhaseStartPercent)) / 100.0);
                                if (percent > lastReportedPercent)
                                {
                                    lastReportedPercent = percent;
                                    AdifHandlerWorker.ReportProgress(percent, $"Saving to log {savePercent}%");
                                }
                            }, refused, statusesFromQso: true, undo: undo);
                        }

                        // A QSO the database itself refused. It parsed fine, so its record is rebuilt
                        // from what was read rather than kept from the file - the operator still gets
                        // a correctable ADIF record and the reason the database gave.
                        foreach (var f in refused)
                            rejects.Add(new ImportReject
                            {
                                FileName = shortName,
                                Number   = 0,
                                Reason   = "the log would not store it: " + f.Value,
                                Raw      = SafeRecordText(f.Key),
                                Call     = f.Key?.DXCall, Date = f.Key?.Date, Time = f.Key?.Time,
                                Band     = f.Key?.Band,   Mode = f.Key?.Mode,
                            });

                        faultyQSO += batchFaulty;
                        importedQsoCount += batch.Count - batchFaulty;
                    }
                }
                catch (Exception ex)
                {
                    aFileFailed = true;
                    // Written to the log FIRST: the operator may close the dialog without reading it,
                    // and the stack trace is the half they cannot read out over the air anyway.
                    Log.Warn($"Import failed while {_importPhase} - file={filename} "
                           + $"({fileBytes:N0} bytes), log=\"{logName}\" ({qsosAlreadyInLog:N0} QSOs)"
                           + Environment.NewLine + MemoryReport()
                           + Environment.NewLine + ex);

                    string errorMsg = ImportFailureText(ex, filename, fileBytes, logName, qsosAlreadyInLog);
                    this.Dispatcher.Invoke(() => ShowImportFailure(errorMsg));
                }

                // Several files can be queued by dropping them on the grid. Stop means stop - the ones
                // not yet started are not started.
                if (stopped) break;
            }

            // ONE LAST LOOK BEFORE ANY OF IT IS MADE PERMANENT.
            //
            // The checks inside the loop are per record read and per batch saved, so a Stop pressed in
            // the last of those - or during the merge check, which runs as one uninterruptible
            // statement - was found by nothing and the import finished as though the button had never
            // been touched. It was: 28,426 QSOs went in and the operator was shown "Import completed
            // successfully" for an import he had stopped. Asked once more here, where the answer still
            // means something, because everything below undoes, replaces or reports.
            if (!stopped && StopWasAskedFor()) stopped = true;

            // ── PUTTING THE LOG BACK, when the operator said stop and meant it ──────────────────────
            //
            // A new log is not undone here: it is DELETED afterwards, whole, which undoes it better than
            // any row-by-row work could. This is for an import that went into a log that already held
            // QSOs, where the rows it added and the empty fields it filled are the only difference
            // between the log now and the log an hour ago.
            //
            // Before the reload and before the report, so both of them describe the log as it ends up
            // rather than as it was mid-import.
            int undoneQsos = 0, undoneFields = 0;
            bool undoFailed = false;
            if (stopped && _importChoice != ImportChoice.NewLog && undo != null)
            {
                _importPhase = "putting the log back as it was";
                AdifHandlerWorker.ReportProgress(lastReportedPercent, "Undoing the import…");
                try
                {
                    lock (_syncLock) { undoneQsos = dal.UndoImport(undo, out undoneFields); }
                }
                catch (Exception ex)
                {
                    // SAID OUT LOUD, never swallowed. An operator told "your log is untouched" about a
                    // log that is not would find out months later, if ever.
                    undoFailed = true;
                    Log.Warn("Could not undo a stopped import: " + ex);
                }
            }

            // ── THE SECOND HALF OF A REPLACE ────────────────────────────────────────────────────────
            //
            // The file is in. Only now do the QSOs the log started with go, in one statement, and only
            // if the file actually brought something: a replace that stored NOTHING would otherwise
            // empty a log and put nothing in its place, which is the exact disaster this reordering
            // exists to prevent. Nothing was read that could be read? Then the log is left as it is and
            // the operator still has it.
            //
            // Not after a stop, either - the rollback above has already taken the new QSOs out again,
            // and the old ones must stay where they are.
            int replacedQsos = 0;
            bool replaceLeftAlone = false;
            bool replaceTakenBack = false;   // part of the import failed: what went in came out again
            if (!stopped && _importChoice == ImportChoice.Replace)
            {
                if (importedQsoCount > 0)
                {
                    _importPhase = "removing the QSOs the log held before";
                    AdifHandlerWorker.ReportProgress(lastReportedPercent, aFileFailed ? "Undoing the import…" : "Replacing the log…");
                    try
                    {
                        lock (_syncLock) { replacedQsos = dal.SettleReplace(undo, aFileFailed); }
                        if (aFileFailed)
                        {
                            replaceLeftAlone = replaceTakenBack = true;
                            Log.Warn("Part of the import failed, so the replace was not done: the log is as it was.");
                        }
                    }
                    catch (Exception ex)
                    {
                        // The log now holds BOTH sets. Said out loud - it is not a state to leave a
                        // man in without telling him.
                        replaceLeftAlone = true;
                        Log.Warn("Could not finish a replace (the old QSOs are still in the log): " + ex);
                    }
                }
                else
                {
                    replaceLeftAlone = true;
                    Log.Warn("Replace stored no QSOs, so the log was left exactly as it was.");
                }
            }

            if (lastReportedPercent < savePhaseEndPercent)
            {
                lastReportedPercent = savePhaseEndPercent;
                AdifHandlerWorker.ReportProgress(lastReportedPercent, $"Saving to log {savePhaseEndPercent}%");
            }

            // THE BUTTON GOES WHEN THE ANSWER WOULD BE NO. From here on the import is drawing the log on
            // the screen; there is nothing left to stop, and a Stop button that cannot stop anything is
            // a lie. It was pressed here once and the import carried on to its success message, which
            // is exactly what a button standing there for seconds after its last checkpoint invites.
            this.Dispatcher.Invoke(() => ShowStopButton(false));

            _importPhase = "reloading the log to show it on screen";
            ObservableCollection<QSO> refreshedQsos;
            lock (_syncLock)
            {
                // THE LOG THAT IS OPEN, not the whole database. This used to reload every QSO of every log
                // into the main grid, so an import left the window showing other logs' contacts mixed in
                // with this one's until the next restart or log switch - and the count in the completion
                // message came from the same collection, announcing 67,622 after an import into a log
                // holding 28,366. A total across all logs is not a number this program has any use for.
                refreshedQsos = dal.GetQSOsForLog(dal.ActiveLogId, refreshProgress =>
                {
                    int percent = refreshPhaseStartPercent + (int)Math.Floor((refreshProgress * (refreshPhaseEndPercent - refreshPhaseStartPercent)) / 100.0);
                    if (percent > lastReportedPercent)
                    {
                        lastReportedPercent = percent;
                        AdifHandlerWorker.ReportProgress(percent, $"Refreshing log table {refreshProgress}%");
                    }
                });
            }

            AdifHandlerWorker.ReportProgress(100, "Import complete 100%");

            string reportPath = null, rejectsAdifPath = null;
            // EVERY IMPORT THAT READ A RECORD LEAVES A REPORT. It used to be written only when there was
            // a PROBLEM to describe, which meant the imports that went perfectly - the great majority -
            // left no trace of themselves at all: two runs of 28,513 QSOs each produced no file, and the
            // operator had nothing to check afterwards except his own memory. What went in, what was
            // already there and what the log now holds is worth recording whether or not anything went
            // wrong; a report that appears only in trouble is one that teaches its absence means nothing.
            //
            // The only import with nothing to say is one that read no records at all - a cancelled file
            // dialog, or a file with nothing in it.
            if (recordsRead > 0 || rejects.Count > 0 || stopped)
            {
                int totalInLog = 0;
                try { totalInLog = dal.GetQsoCountForLog(dal.ActiveLogId); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                WriteImportReport(rejects, filledIn, mergeFilled, mergeAmbiguous, droppedDuplicates, droppedCount,
                                  importedQsoCount, completedQso, ambiguousQso,
                                  recordsRead, totalInLog, files, logName,
                                  stopped, stoppedWhileReading, undoneQsos, undoneFields, undoFailed,
                                  qsosAlreadyInLog, replacedQsos, replaceTakenBack,
                                  out reportPath, out rejectsAdifPath);
            }

            e.Result = new AdifImportResult
            {
                FaultyQso = faultyQSO,
                ImportedQsoCount = importedQsoCount,
                CompletedQsoCount = completedQso,
                AmbiguousQsoCount = ambiguousQso,
                RefreshedQsos = refreshedQsos,
                RejectedCount = rejects.Count,
                FilledCount = filledIn.Count,
                RecordsRead = recordsRead,
                ReportPath = reportPath,
                RejectsAdifPath = rejectsAdifPath,
                Stopped = stopped,
                StoppedBeforeAnythingWasStored = stoppedWhileReading,
                UndoneQsoCount = undoneQsos,
                UndoneFieldCount = undoneFields,
                UndoFailed = undoFailed,
                ReplacedQsoCount = replacedQsos,
                ReplaceLeftAlone = replaceLeftAlone,
                ReplaceTakenBack = replaceTakenBack,
                NewLogId = _importChoice == ImportChoice.NewLog && dal != null ? dal.ActiveLogId : 0,
                NewLogName = _importChoice == ImportChoice.NewLog ? logName : null,
                Undo = undo,
            };
            this.Dispatcher.Invoke(() => ImportFileQ.Clear());
        }
    }
}
