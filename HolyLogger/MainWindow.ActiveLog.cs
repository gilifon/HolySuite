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
    // The log that is open now: opening, switching, closing, and showing its QSOs on the screen.
    public partial class MainWindow
    {
        // THE LOG IS EMPTY AND A BACKUP IS NOT: he is asked, and only his Yes brings it back (his rule, 2026-12-30).
        private void OfferToPutTheLogBack()
        {
            string backup = dal?.BackupToOffer();
            if (backup == null) return;

            // The start-up picture is kept on top and would hide the question; and the pointer still says "wait".
            foreach (var splash in Application.Current.Windows.OfType<SplashWindow>()) splash.Topmost = false;
            var savedCursor = System.Windows.Input.Mouse.OverrideCursor;
            System.Windows.Input.Mouse.OverrideCursor = null;
            try
            {
                bool dismissed;
                bool yes = HolyMessageBox.ShowConfirm(PutBackQuestion(backup), "Bring back your log?", HolyMsgType.Warning,
                                                      null, out dismissed, "Yes", "No", 560);
                if (yes)
                {
                    string wrong = dal.PutTheLogBack(backup);
                    if (wrong != null)
                        HolyMessageBox.ShowError("The backup could not be brought back.\n\n" + wrong.Trim()
                            + "\n\nThe backup is kept. Try again in File > Backups & Restore.", "Bring back your log", null, 560);
                }
                else if (!dismissed) dal.DoNotOfferAgain(backup);   // closed with the X: no answer, so asked again next time
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            finally { System.Windows.Input.Mouse.OverrideCursor = savedCursor; }
        }

        internal static string PutBackQuestion(string backup)
        {
            DateTime made = ContactBackup.MadeAt(backup) ?? System.IO.File.GetLastWriteTime(backup);
            int n = DataAccess.QsosIn(backup);
            return "Your log is empty.\n\nHolyLogger has a backup from **" + made.ToString("dd-MM-yyyy") + "** with **" + n.ToString("N0")
                 + (n == 1 ? " QSO" : " QSOs") + "**.\n\n"
                 + "If you choose No, the backup is kept. You can bring it back later in File > Backups & Restore.\n\n"
                 // Last, right above the buttons: Yes and No must stand under the question they answer (his request).
                 + "**Do you want to bring the backup back now?**";
        }

        // Resolves which Log is active at startup.
        //
        // WHO IS ASKED TO CREATE A LOG, AND WHO IS NEVER ASKED.
        //
        // The setup window was written for one moment in this program's history: HolyLogger used to
        // hold ONE log with no name, and when it learned to hold many, the QSOs already in the
        // database belonged to no log. Those operators are asked to name their log and told what will
        // happen to the contacts they already have. That is the whole purpose of the window.
        //
        // AN OPERATOR WHO IS ALREADY ON A MULTI-LOG VERSION MUST NEVER SEE IT. His log is in the
        // database and the program's job is to open it, not to ask him anything. He saw it anyway,
        // once, and it was as bad as it sounds: the installer up to 8.9.0 owned a logDB.db in the
        // operator's own data folder, so updating deleted his log; the program made an empty database,
        // counted no logs in it, and could not tell him from a man who had never run it. He was asked
        // to create his first log with nine thousand contacts apparently gone.
        //
        // So the count of logs is no longer the whole question. Three cases:
        //
        //   QSOs with no log      - the single-log database. Ask: this is what the window is for.
        //   Nothing, but a backup - an operator whose log was lost, or who deleted it. He was asked
        //                           about the backup already (OfferToPutTheLogBack); after a No, make
        //                           him a log and let him in. He is not asked to start again.
        //   Nothing at all        - a new operator on a new machine. Ask.
        //
        // Returns false only if the user dismissed the mandatory setup dialog (app then shuts down).
        private bool EnsureActiveLog()
        {
            if (dal == null) return false;
            try
            {
                if (dal.GetLogCount() == 0)
                {
                    int existing = dal.CountUnassignedQSOs();

                    // A USER OF HOLYLOGGER IS NOT ASKED TO START AGAIN. Nothing in the database and a
                    // Backups folder that says he has been running this program for months: he is
                    // given a log and the program comes up, which is what he wanted when he opened it.
                    // The name is his callsign's, so the log he lands in is recognisably his.
                    if (existing == 0 && dal.HasBeenUsedBefore)
                    {
                        string mine = (Properties.Settings.Default.my_callsign ?? string.Empty).Trim();
                        long madeId = dal.CreateLog(mine.Length > 0 ? mine : "Main Log", "");
                        dal.ActiveLogId = madeId;
                        Log.Warn("The database held no logs on a machine that has used HolyLogger "
                                 + "before. A log was created rather than asking the operator to "
                                 + "start again.");
                        return true;
                    }

                    // The startup splash is Topmost and would hide this mandatory dialog behind it
                    // (the splash only closes once the main window has rendered, which happens after
                    // this call). Drop the splash's topmost so the setup window is sure to be on top
                    // and clickable.
                    foreach (var splash in Application.Current.Windows.OfType<SplashWindow>())
                        splash.Topmost = false;

                    // Startup shows an application-wide "wait" spinner (set while the splash is up and
                    // only cleared once the main window renders — which is after this dialog). Clear it
                    // while this interactive dialog is open so the pointer is a normal arrow and the user
                    // doesn't think the app is still busy; restore it afterwards for the rest of startup.
                    var savedCursor = System.Windows.Input.Mouse.OverrideCursor;
                    System.Windows.Input.Mouse.OverrideCursor = null;

                    // No Owner: the main window has no position yet at this point in startup (its Left
                    // and Top are restored further down). But it WILL open where its saved position
                    // says, so put this dialog on THAT monitor. The XAML asked for CenterScreen, and
                    // CenterScreen always means the primary screen - so on a two-monitor desk the first
                    // thing a new operator ever sees appeared on the other screen from the program.
                    var setup = new LogSetupWindow(existing);
                    Rect setupArea = WorkAreaContaining(Properties.Settings.Default.MainWindowLeft,
                                                        Properties.Settings.Default.MainWindowTop);
                    setup.WindowStartupLocation = WindowStartupLocation.Manual;
                    // Centred once its real size is known - the window sizes itself to its content, so
                    // the height does not exist until it has been laid out.
                    setup.Loaded += (snd, ev) =>
                    {
                        setup.Left = setupArea.Left + Math.Max(0, (setupArea.Width  - setup.ActualWidth)  / 2);
                        setup.Top  = setupArea.Top  + Math.Max(0, (setupArea.Height - setup.ActualHeight) / 2);
                    };
                    setup.ShowDialog();

                    System.Windows.Input.Mouse.OverrideCursor = savedCursor;
                    if (!setup.Completed) return false;

                    long mainId = dal.CreateLog(setup.LogName, "");   // day-by-day log, no event type
                    if (setup.ImportExisting)
                    {
                        dal.AssignUnassignedToLog(mainId);
                    }
                    else if (existing > 0)
                    {
                        // Option B: keep the old QSOs safe in a separate log; the new one stays empty.
                        long prevId = dal.CreateLog(UniqueLogName("Previous Log"), "");
                        dal.AssignUnassignedToLog(prevId);
                    }
                    dal.ActiveLogId = mainId;
                }
                else
                {
                    dal.ActiveLogId = Properties.Settings.Default.ActiveLogId;
                    // NoLogId is not a missing setting - it is the operator having closed or deleted
                    // their last log. That choice survives a restart; the program opens with no log,
                    // exactly as they left it. Any OTHER id that no longer exists is a log that went
                    // missing (a restore, a file swapped underneath us) - or a setting never written,
                    // which is every user upgrading from before this existed - and opening the first
                    // log is still the right answer for those.
                    if (dal.ActiveLogId != DataAccess.NoLogId && dal.GetLogName(dal.ActiveLogId) == null)
                    {
                        var logs = dal.GetLogs();
                        if (logs.Count > 0) dal.ActiveLogId = logs[0].Id;
                    }
                }
                Properties.Settings.Default.ActiveLogId = dal.ActiveLogId;
                Properties.Settings.Default.Save();
                return true;
            }
            catch (Exception ex)
            {
                HolyMessageBox.ShowError(
                    "Your log could not be set up.\n\n" + ex.Message + "\n\n"
                    + "No log was created, and nothing in your database was changed.\n"
                    + HolyMessageBox.WhatToDo(ex.Message, null),
                    "Log setup");
                return false;
            }
        }

        // Returns baseName, or baseName + " 2"/" 3"/... if that name is already taken by a log.
        private string UniqueLogName(string baseName)
        {
            string name = baseName;
            int i = 2;
            while (dal.LogNameExists(name)) name = baseName + " " + (i++);
            return name;
        }

        // Closes whatever log is open and leaves NONE open. Everything SwitchActiveLog does for a real
        // log - guarding an unsaved QSO, emptying the grid, resetting the entry form, retitling the
        // window, closing Search and Statistics - is exactly what closing needs, so it is the same road
        // with NoLogId at the end of it. A query scoped to it returns nothing, which is the truth.
        public void CloseActiveLog() => SwitchActiveLog(DataAccess.NoLogId);

        // The one gate for everything that cannot mean anything without a log: logging a QSO, importing
        // into one, exporting one, its statistics, its confirmations, its uploads. Says which action was
        // asked for, so the message answers "why can't I?" rather than only "you can't".
        //
        // Returns true when there IS a log and the caller may go ahead.
        public bool RequireActiveLog(string action)
        {
            if (dal != null && dal.HasActiveLog) return true;
            HolyMessageBox.ShowWarning(
                "No log is open, so there is nothing to " + action + ".\n\n" +
                "Open an existing log or create a new one:  Tools → Logs.",
                "No log open", this);
            return false;
        }

        public void SwitchActiveLog(long logId)
        {
            // Guard the in-progress QSO before the log changes: it is added to the CURRENT log
            // (ActiveLogId not changed yet) or discarded, per the user's choice.
            GuardUnsavedQso("switch logs");

            // Loading a large log freezes the UI thread while the grid binds/renders; show a busy
            // overlay + wait cursor so the user knows it is working, not hung.
            Mouse.OverrideCursor = Cursors.Wait;
            ShowLogLoadingOverlay(true);

            // TIMED, and written to the log. "Opening a log feels slower" is not something to settle by
            // argument: this records how long the database read took, how long everything after it took,
            // and how many QSOs were involved, so the answer comes from the operator's own machine.
            var swTotal = System.Diagnostics.Stopwatch.StartNew();
            long msRead = 0, msCounts = 0, msCluster = 0;
            try
            {
                dal.ActiveLogId = logId;
                Properties.Settings.Default.ActiveLogId = logId;
                Properties.Settings.Default.Save();

                var swRead = System.Diagnostics.Stopwatch.StartNew();
                var logToOpen = dal.GetQSOsForLog(logId);
                swRead.Stop();
                msRead = swRead.ElapsedMilliseconds;
                // The Log Workshop and Statistics are not told: both are closed further down.
                ShowLogOnScreen(logToOpen, tellLogWorkshop: false);

                ClearBtn_Click(null, null);       // reset the entry form for the newly active log

                // A DELETE OFFERED IN ANOTHER LOG IS NOT OFFERED IN THIS ONE. The bar would otherwise
                // still be standing over a table it says nothing about, and its Undo would put rows back
                // into a log the operator is no longer looking at - the restore would appear to do
                // nothing at all. The QSOs are still deleted; only the offer expires. The same goes for
                // an edit: the contact it belongs to is not in the table any more.
                ClearUndo();

                // A contest log with no QSOs yet starts clean: serial 001 and no zone override (cty.dat
                // decides). This used to happen when the log was made, but a new contest log is no
                // longer opened then (his request, 2026-12-02) - so it happens the first time it is.
                if (Qsos.Count == 0 && !string.IsNullOrWhiteSpace(dal.GetLogEventType(logId)))
                {
                    Properties.Settings.Default.ContestNextSerial = 1;
                    Properties.Settings.Default.ContestMyZoneOverride = string.Empty;
                    Properties.Settings.Default.Save();
                }

                ApplyContestModeForActiveLog();
                UpdateActiveLogTitle();

                // Timed separately: this one walks every QSO in the log and resolves its country, so on
                // a big log it is a second pass over everything the read above just fetched.
                var swCounts = System.Diagnostics.Stopwatch.StartNew();
                UpdateNumOfQSOs();
                swCounts.Stop();
                msCounts = swCounts.ElapsedMilliseconds;
                UpdateEqslQueueIndicator();
                UpdateQrzMenuCount();
                RefreshCopyIndicator();           // show/hide the red "copying is live" dot for this log
                // No log open: there is no identity to check and nothing to ask about.
                if (dal.HasActiveLog)
                    EnsureActiveLogHasIdentity(promptIfEmpty: false);   // legacy log with QSOs gets its identity now
                SyncCallsignToActiveLog();        // show this log's callsign; clears any "Select Log" lock
                // Recompute worked countries from the newly active log so the cluster's "new
                // country" (red) flags reflect THIS log immediately -- e.g. a brand-new empty log
                // makes every spotted entity needed. Without this they stayed stale until restart.
                // Timed: a THIRD pass over the log (worked countries) plus a cluster refresh, which
                // itself rebuilds the set of every callsign in the log.
                var swCluster = System.Diagnostics.Stopwatch.StartNew();
                RebuildWorkedCountriesAndRefreshCluster();
                swCluster.Stop();
                msCluster = swCluster.ElapsedMilliseconds;

                // Search and Statistics capture the Qsos collection at construction (readonly field)
                // and compute everything from it. We just REPLACED Qsos with the new log's collection,
                // so an open instance would silently keep showing the previous log's data. Close them;
                // reopening binds them to the new active log. (Both null their field on Closed.)
                try { searchWindow?.Close(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                try { statisticsWindow?.Close(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }
            finally
            {
                swTotal.Stop();
                long msBeforePaint = swTotal.ElapsedMilliseconds;

                // Clear the busy indicator only after the grid has finished its layout/render pass.
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    // Now the grid has laid out and painted, so this is the whole wait as the operator
                    // experiences it - not just the part that happens in this method.
                    swTotal.Stop();
                    Log.Warn("Open log " + logId + ": " + (Qsos == null ? 0 : Qsos.Count).ToString("N0")
                             + " QSOs | database read " + msRead + " ms | counts " + msCounts
                             + " ms | worked-countries+cluster " + msCluster
                             + " ms | ready in " + msBeforePaint
                             + " ms | painted after " + swTotal.ElapsedMilliseconds + " ms");

                    ShowLogLoadingOverlay(false);
                    Mouse.OverrideCursor = null;

                    // Switching logs changes the station callsign to the new log's identity (set above
                    // by SyncCallsignToActiveLog) — the same situation as startup, so run the same
                    // services check. It couldn't run on its own: SyncCallsignToActiveLog sets the box
                    // programmatically, which never fires LostFocus, so the manual-edit path missed it.
                    // Startup semantics (isStartup: true) keep routine switches quiet, only interrupting
                    // when the new log's callsign has a real gap in an in-use eQSL/LoTW/Club Log service.
                    // Deferred to here so the grid has painted and the busy cursor is gone first.
                    ShowStationCallsignServicesAlert(TB_MyCallsign.Text?.Trim(), isStartup: true);
                }), System.Windows.Threading.DispatcherPriority.ContextIdle);
            }
        }

        // Toggle the "Loading log…" overlay. When showing, force a render pass so it actually
        // paints before the heavy, UI-thread-blocking load begins.
        // THE SAME OVERLAY, SAYING WHAT IT IS DOING. Several steps of an import run on the UI thread
        // and take seconds with nothing on the screen at all - scanning a file for its callsigns,
        // writing a backup of a 28,000-QSO log before a replace. The operator's report of it was "it
        // looks like nothing is happening", and he was right: nothing was.
        //
        // Shown around work that BLOCKS this thread, so the window will not repaint afterwards - the
        // Render pass inside ShowLogLoadingOverlay is what puts it on the screen before the work starts.
        private void ShowBusyOverlay(string what)
        {
            if (LogLoadingText != null) LogLoadingText.Text = what;
            Mouse.OverrideCursor = Cursors.Wait;
            ShowLogLoadingOverlay(true);
        }

        private void HideBusyOverlay()
        {
            ShowLogLoadingOverlay(false);
            Mouse.OverrideCursor = null;
            if (LogLoadingText != null) LogLoadingText.Text = "Loading log\u2026";
        }

        private void ShowLogLoadingOverlay(bool show)
        {
            if (LogLoadingOverlay == null) return;
            FreezeWatch.BusyScreen(show, LogLoadingText?.Text);
            LogLoadingOverlay.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                LogLoadingOverlay.UpdateLayout();
                Dispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.Render);
            }
        }

        // "Create Regular Log" button in ViewLogsWindow: name it (duplicates rejected) and create it.
        // Returns the new log's Id, or 0 if cancelled.
        //
        // CREATING A LOG DOES NOT ACTIVATE IT. Making a log is one thing - starting to operate in it is
        // another, and the operator asked for exactly that separation: a new log goes into the database
        // and the log he is working in stays on the screen, untouched. Activating is its own deliberate
        // act in the Log Manager (Activate & Open Log, or a double-click), which is also what fills the
        // main window's Station callsign from the log's own callsign.
        //
        // The station callsign / operator currently entered on the main form — the callsign pre-fills a
        // new log's own callsign.
        public string CurrentStationCallsign => (TB_MyCallsign.Text ?? string.Empty).Trim();
        public string CurrentOperator => (TB_Operator.Text ?? string.Empty).Trim();

        public long CreateNewRegularLog(Window owner)
        {
            var dlg = new NewLogWindow(dal, "Enter a name for the new log:", string.Empty, 0,
                                       showCopyOptions: true, defaultCallsign: CurrentStationCallsign) { Owner = owner };
            if (dlg.ShowDialog() != true) return 0;

            // No confirmation: nothing is cleared and nothing is switched, so there is nothing to warn
            // about. The new log simply appears in the list.
            return dal.CreateLog(dlg.LogName, string.Empty, dlg.LogCallsign, dlg.CopyTargetLogId);   // normal (day-by-day) log
        }

        // File -> View Logs: open the log manager (list all logs; open / rename / delete / export).
        private void ViewLogsMenuItem_Click(object sender, RoutedEventArgs e)
        {
            OpenLogManager();
        }

        // ===== "My" menu: open each online service's personal area in the browser =====
        // We deliberately do NOT submit the operator's credentials to the site's web login (fragile and a
        // security risk). We just open the personal-area URL; the site authenticates via the browser
        // session or its own login page. The stored username/password only decide whether the service is
        // configured yet -- if not, we offer to jump straight to its settings section.

        // ── THE ONE WAY A LOG IS PUT ON SCREEN ───────────────────────────────────────────────────
        //
        // Every place that shows a freshly read list of QSOs comes through here: the start of the
        // program, opening another log, after an import, after Undo, after Remove Duplicates, after
        // the frequency repair, and ReloadActiveLogQsos below.
        //
        // THERE USED TO BE SEVEN COPIES OF THIS, AND NO TWO WERE THE SAME. One forgot the Log
        // Workshop, three forgot the callsign filter, one forgot the table itself. Each was a fault
        // waiting for the day somebody came in by that door. So the steps that must ALWAYS happen
        // together live here, and what differs from place to place (counts, sorting, messages)
        // stays with the caller.
        //
        // The steps, and why each one is needed:
        //  - The old list stops reporting to this window. It is about to be thrown away, and a
        //    handler left on it would keep it - and every QSO in it - in memory.
        //  - Qsos is a plain FIELD and the table binds to the window's DataContext, so setting Qsos
        //    alone changes nothing on screen. Both are set, always.
        //  - The callsign filter is dropped: its list holds the OLD QSO objects, and leaving it in
        //    place would keep showing them.
        //  - An open Log Workshop holds the previous list too, and is pointed at the new one.
        //  - So does an open Statistics window: it counts from the list and listens to it for new QSOs.
        //
        // DO NOT write "Qsos = ..." anywhere else. HolyLogger.Tests has a test that fails if you do.
        private void ShowLogOnScreen(ObservableCollection<QSO> fresh, bool tellLogWorkshop = true)
        {
            if (Qsos != null) Qsos.CollectionChanged -= Qsos_CollectionChanged;

            Qsos = fresh ?? new ObservableCollection<QSO>();
            Qsos.CollectionChanged += Qsos_CollectionChanged;

            FilteredQsos = null;
            _foreignFilterRows = null;

            DataContext = Qsos;
            LastQSO = Qsos.FirstOrDefault();

            if (tellLogWorkshop && searchWindow != null && searchWindow.IsLoaded)
                searchWindow.ReplaceSource(Qsos);
            if (tellLogWorkshop && statisticsWindow != null && statisticsWindow.IsLoaded)
                statisticsWindow.ReplaceSource(Qsos);
        }

        // Re-loads the active log's QSOs from the database.
        //
        // Needed after something writes to the QSOs behind the grid's back - the LoTW confirmation
        // marking does exactly that, updating rows in the database while the grid holds QSO objects
        // read when the log was opened. Without this the ticks appear only after switching logs or
        // restarting, which looks like the download did nothing.
        public void ReloadActiveLogQsos()
        {
            try
            {
                if (dal == null) return;

                ShowLogOnScreen(dal.GetQSOsForLog(dal.ActiveLogId));

                // THE CLUSTER TOO (2027-01-01): a country worked on the other computer, or put right in the Log
                // Fixer, stayed "needed" here until the program was started again. A replaced list raises
                // no CollectionChanged, so nothing else tells it. The rows are posted, to come after the marks.
                RebuildWorkedCountriesAndRefreshCluster();
                if (clusterVisibleSpots != null)
                    Dispatcher.BeginInvoke(new Action(RefreshClusterVisibleSpotsKeepingRows));

                // AND THE FIGURES ALONG THE FOOT OF THE WINDOW. This method is called when the log has
                // CHANGED underneath the grid, and the QSO / squares / countries counts are made from
                // exactly that. Without this, restoring 147 contacts from LoTW filled the table and left
                // the status bar still reporting the count from before them.
                UpdateNumOfQSOs();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Re-reads the log grid's rows so the LoTW callsign tint appears or disappears at once when the
        // option is toggled. Also refreshes any open Search window, which shows the same mark.
        public void RefreshLogTableMarks()
        {
            try { QSODataGrid?.Items.Refresh(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            foreach (var window in Application.Current.Windows.OfType<SearchWindow>())
            {
                try { window.RefreshRows(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // The active log's name for the Search window's title bar. Never throws: a search that opens
        // with a blank name is a nuisance, a search that fails to open because the name lookup hiccuped
        // is a bug.
        private string SafeActiveLogName()
        {
            try { return dal?.GetLogName(dal.ActiveLogId); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }
    }
}
