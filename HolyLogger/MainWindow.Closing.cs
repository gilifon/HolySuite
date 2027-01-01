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
    // Closing the program: unsaved work, saving the state, and cleaning up.
    public partial class MainWindow
    {
        // Guards against asking about the profile twice in one close attempt.
        private bool _profileSaveOnExitHandled = false;

        // Asks whether to keep this session's changes in the active profile. Returns false when the
        // operator cancelled the close. Startup reloads the profile from its file, so "No" genuinely
        // discards the changes - the wording says so rather than leaving it to be discovered.
        private bool GuardUnsavedProfile(System.ComponentModel.CancelEventArgs e)
        {
            try
            {
                var changed = ProfileManager.UnsavedChanges();
                if (changed.Count == 0) return true;

                // Options > General, Auto-save settings to active profile: saved, and nothing is asked.
                bool auto = Properties.Settings.Default.AutoSaveProfile;
                if (auto && ProfileManager.Restarting) return true;   // the new profile stays as it is

                // ── WHICH SETTINGS, BY NAME ─────────────────────────────────────────────────────
                //
                // The question could not be answered as it stood. A man is asked whether to keep
                // "the changes" without being told what they are, so Yes and No are both a guess -
                // and the safe-looking guess, Yes, writes whatever moved into his profile for good.
                // Told that it is the CW keyer speed, he knows in a second which he wants.
                //
                // Six at most: the list is here to be recognised, not read through, and a profile
                // that differs in forty places is a different situation with a different answer.
                const int MostToName = 6;
                string what = string.Join("\n",
                    changed.Take(MostToName).Select(s => "   • " + ProfileManager.PlainName(s)));
                if (changed.Count > MostToName)
                    what += "\n   • and " + (changed.Count - MostToName) + " more";

                string name = ProfileManager.ActiveProfile;
                bool save = auto || HolyMessageBox.ShowConfirm(
                    // The name stands on its own line, in bold, so it is never cut between two rows.
                    $"Save your changes to the active profile?\n\n**{name}**\n\nChanged:\n" + what,
                    "Unsaved profile changes", HolyMsgType.Warning, this,
                    yesText: "Save", noText: "Don't save", fitLongestLine: true);

                // Windows closing: no message may hold it up. The reason is in the log.
                if (save && !ProfileManager.SaveChanges(changed) && !App.IsWindowsSessionEnding)
                    HolyMessageBox.ShowError(
                        $"The profile \"{name}\" could not be saved.\n\n"
                        + (string.IsNullOrWhiteSpace(ProfileManager.LastError)
                               ? string.Empty : ProfileManager.LastError + "\n\n")
                        + "Profiles are files in the Profiles folder. If this keeps happening, check "
                        + "that folder is not read-only and that the drive it is on has room.",
                        "Profile Manager", this);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return true;
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_isShutdownCleanupDone)
                return;

            // Closed in the middle of a macro with > or < in it: the radio goes back to his own CW speed.
            if (cwSpeedOffset != 0) ChangeCwSpeedBy(0);

            // X WINS: while closing, the received-grid check steps aside (see ContestRxGridOkBeforeSave).
            // Cleared again once this pass is over, in case the close was cancelled.
            _closeInProgress = true;
            Dispatcher.BeginInvoke(new Action(() => _closeInProgress = false), DispatcherPriority.Background);

            // A re-entrant Closing call (Alt+F4, or the taskbar/system-menu close, arriving while the
            // async upload from a PRIOR Closing pass is still running -- this.IsEnabled=false disables
            // our own custom title-bar close button, but not OS-level close signals) must not fall
            // through to the unconditional cleanup below and close the window out from under that
            // in-flight work. Doing so left UploadProgressWindow (and the per-service confirmation
            // dialogs) with Owner pointing at a window WPF had already torn down, throwing
            // InvalidOperationException: "Cannot set Owner property to a Window that has been closed."
            // This flag is only true while the upload is genuinely in flight; UploadAllAndCloseAsync
            // clears it right before its own, legitimate, final Close() call, so that one isn't blocked.
            if (_uploadInFlight)
            {
                e.Cancel = true;
                return;
            }

            // The QRZ queue upload no longer locks the main window, so closing can now be asked for in
            // the middle of it. Closing then would tear down its progress window (it is owned by this
            // one) and cut the queue off half-sent. Nothing would be lost - unsent QSOs stay queued -
            // but say so plainly instead and let it finish. Not during Windows logoff/shutdown.
            if (_qrzQueueUploadRunning && !App.IsWindowsSessionEnding)
            {
                e.Cancel = true;
                HolyMessageBox.Show("The QRZ upload is still running.\nClose HolyLogger when it is done.",
                    "QRZ Logbook", HolyMsgType.Info, this);
                return;
            }

            // A mail to the developers that was not sent yet (its window no longer locks this one).
            if (!_uploadOnExitHandled && !App.IsWindowsSessionEnding && !GuardUnsentMail())
            {
                e.Cancel = true;
                return;
            }

            // The Log Fixer writes for some seconds, and its internet check can take an hour.
            if (!_uploadOnExitHandled && !App.IsWindowsSessionEnding
                && (LogVerifierWindow.IsWriting
                    || LogVerifierWindow.IsCheckingInternet && !HolyMessageBox.ShowConfirm(
                           "The internet check of the Log Fixer is still running.\n\nClose HolyLogger and lose what it found?",
                           "Log Fixer", HolyMsgType.Warning, this)))
            {
                e.Cancel = true;
                return;
            }

            // Offer to save an in-progress QSO before the app closes (unless Windows is ending the
            // session, where we must not block with a dialog). Only runs once per close attempt.
            if (!_uploadOnExitHandled && !App.IsWindowsSessionEnding)
                GuardUnsavedQso("close HolyLogger");

            // The program starts from whatever the active profile holds, so anything changed this
            // session and not saved into it would be lost. Say so and let the operator decide. Skipped
            // during Windows logoff/shutdown, where a modal dialog would stall the whole session.
            // Auto-save asks nothing, so it runs then too, and again if an earlier close was cancelled.
            if (Properties.Settings.Default.AutoSaveProfile || (!_profileSaveOnExitHandled && !App.IsWindowsSessionEnding))
            {
                _profileSaveOnExitHandled = true;
                if (!GuardUnsavedProfile(e)) return;   // cancelled -> stop closing
            }

            // Upload-on-exit: show ALL service dialogs in one pass before any uploading starts,
            // so we never call Close() from inside an async upload (which caused freezes when the
            // second/third dialog tried to show while the main window was already half-destroyed).
            // A single UploadAllAndCloseAsync call does all uploads, then calls Close() exactly once.
            // Skipped entirely during Windows logoff/shutdown: a modal dialog would stall the whole
            // session end, and e.Cancel is ignored there anyway -- queued QSOs stay safely in the
            // queues and upload on the next normal exit.
            if (!_uploadOnExitHandled && !App.IsWindowsSessionEnding)
            {
                _uploadOnExitHandled = true;

                List<QSO> lotwToUpload = null;
                bool uploadEqsl = false;
                bool uploadQrz = false;
                bool uploadClublog = false;

                // ── LoTW ─────────────────────────────────────────────────────────────────────
                int lotwMode = Properties.Settings.Default.UseLotwService
                    ? Contests.ContestUploads.LotwOnExitMode   // Options, or the open contest log's Logging Service
                    : 0;   // service switched off in Options -> never prompt or upload on exit
                if (lotwMode != 0)
                {
                    List<QSO> lotwPending = null;
                    try { lotwPending = dal?.GetPendingLotwQsos(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                    if (lotwPending != null && lotwPending.Count > 0)
                    {
                        bool doUpload = lotwMode == 2;
                        if (lotwMode == 1)
                        {
                            var dlg = new LotwUploadOnExitDialog(lotwPending.Count) { Owner = this };
                            dlg.ShowDialog();
                            if (dlg.Choice == LotwExitChoice.Cancel)
                            {
                                _uploadOnExitHandled = false;
                                e.Cancel = true;
                                return;
                            }
                            doUpload = dlg.Choice == LotwExitChoice.Upload;
                        }
                        if (doUpload) lotwToUpload = lotwPending;
                    }
                }

                // ── eQSL ─────────────────────────────────────────────────────────────────────
                int eqslMode = Properties.Settings.Default.UseEqslService
                    ? Properties.Settings.Default.EqslUploadOnExitMode
                    : 0;   // service switched off in Options -> never prompt or upload on exit
                if (eqslMode != 0)
                {
                    int eqslPending = 0;
                    try { eqslPending = dal?.GetPendingEqslCount() ?? 0; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                    if (eqslPending > 0)
                    {
                        bool doUpload = eqslMode == 2;
                        if (eqslMode == 1)
                        {
                            var dlg = new ServiceUploadOnExitDialog("eQSL", eqslPending) { Owner = this };
                            dlg.ShowDialog();
                            if (dlg.DialogResult2 == ServiceUploadOnExitDialog.Result.Cancel)
                            {
                                _uploadOnExitHandled = false;
                                e.Cancel = true;
                                return;
                            }
                            doUpload = dlg.DialogResult2 == ServiceUploadOnExitDialog.Result.Yes;
                        }
                        uploadEqsl = doUpload;
                    }
                }

                // ── QRZ ──────────────────────────────────────────────────────────────────────
                int qrzMode = Properties.Settings.Default.UseQrzLogbook
                    ? Properties.Settings.Default.QrzUploadOnExitMode
                    : 0;   // service switched off in Options -> never prompt or upload on exit
                if (qrzMode != 0)
                {
                    int qrzPending = 0;
                    try { qrzPending = dal?.GetPendingQrzCount() ?? 0; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                    if (qrzPending > 0)
                    {
                        bool doUpload = qrzMode == 2;
                        if (qrzMode == 1)
                        {
                            var dlg = new ServiceUploadOnExitDialog("QRZ Logbook", qrzPending) { Owner = this };
                            dlg.ShowDialog();
                            if (dlg.DialogResult2 == ServiceUploadOnExitDialog.Result.Cancel)
                            {
                                _uploadOnExitHandled = false;
                                e.Cancel = true;
                                return;
                            }
                            doUpload = dlg.DialogResult2 == ServiceUploadOnExitDialog.Result.Yes;
                        }
                        uploadQrz = doUpload;
                    }
                }

                // ── Club Log ─────────────────────────────────────────────────────────────────
                int clublogMode = Properties.Settings.Default.UseClublogService
                    ? Properties.Settings.Default.ClublogUploadOnExitMode
                    : 0;   // service switched off in Options -> never prompt or upload on exit
                if (clublogMode != 0)
                {
                    int clublogPending = 0;
                    try { clublogPending = dal?.GetPendingClublogCount() ?? 0; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                    if (clublogPending > 0)
                    {
                        bool doUpload = clublogMode == 2;
                        if (clublogMode == 1)
                        {
                            var dlg = new ServiceUploadOnExitDialog("Club Log", clublogPending) { Owner = this };
                            dlg.ShowDialog();
                            if (dlg.DialogResult2 == ServiceUploadOnExitDialog.Result.Cancel)
                            {
                                _uploadOnExitHandled = false;
                                e.Cancel = true;
                                return;
                            }
                            doUpload = dlg.DialogResult2 == ServiceUploadOnExitDialog.Result.Yes;
                        }
                        uploadClublog = doUpload;
                    }
                }

                if (lotwToUpload != null || uploadEqsl || uploadQrz || uploadClublog)
                {
                    e.Cancel = true;
                    _uploadInFlight = true;
                    UploadAllAndCloseAsync(lotwToUpload, uploadEqsl, uploadQrz, uploadClublog);
                    return;
                }
            }

            DoShutdownCleanup();
        }

        // Timer/socket/event teardown shared by the normal Closing path and the Window_Closed
        // fallback. MUST stay dialog-free and window-free: Window_Closed runs it after the window
        // is already closed, where creating any window with Owner = this throws
        // InvalidOperationException ("Cannot set Owner property to a Window that has been closed").
        // That crash happened when a close proceeded despite e.Cancel (WPF ignores Cancel during
        // Application.Shutdown / Windows session end): the old fallback re-invoked Window_Closing
        // itself, which re-entered the upload-on-exit block and tried to show the LoTW dialog
        // owned by the dead window.
        private void DoShutdownCleanup()
        {
            // First of all: stop the Radio Control Panel's own close handler from firing as the
            // program tears its windows down, or the exit itself unticks "Show Control Panel".
            try { DetachRadioPanelForShutdown(); }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // Windows still OPEN at shutdown never run their own Closing save - the program tears them
            // down instead - so a window left open lost the position it had been moved to. Persist them
            // here, BEFORE the flush below, so their placement lands in the same write.
            try { WindowBounds.SaveAllOpen(); }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            try { _channelsWindow?.PersistNow(); }   // same exposure for the channel list itself
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // (Nothing is recorded here about My Favorite Channels being open. It reopens only when it is
            // pinned, which is a setting the operator turns on himself and nothing else may write.)

            // Land any debounced settings write still waiting on its timer (window bounds saved
            // moments before exit would otherwise be lost with the timer).
            SettingsFlush.FlushNow();
            _isShutdownCleanupDone = true;

            // The keying port is let go first of all: a key left down is a transmitter left on.
            try { ClosePortKeyer(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            // And a recording from this PC going out lets the transmitter go the same way.
            try { StopPcMessage(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            // and the radio's SSB input goes back to what it was before the message.
            try { PutBackRadioInputNow(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            try { CloseRttyKeyer(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }   // and the RTTY one, transmit off
            // If something was going out just now, "receive" gets the time to reach the radio before the program goes.
            try { _txGuard.Finish(1000); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // The antenna rotator's COM port is given back.
            try { RotatorLink.Stop(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // THE UDP PORTS, BEFORE SyncDiary.Stop. The hidden copy it starts inherits every socket still open
            // here and holds the ports until it has finished sending. HolyLogger opened again in that time
            // could not open its own port, said so, and switched the line off (4X1ZQ, 2026-12-26).
            try { CloseUdpListeners(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // The last changes into this computer's sync diary before the program goes. A hidden copy sends
            // it to Google Drive, so this does not wait for the internet (SyncDiary.Stop).
            try { SyncDiary.Stop(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // THE CW DECODER CLOSED BY US, PROPERLY, BEFORE THIS WINDOW GOES: torn down along with it instead, its
            // waterfall's drawing thread could still be hooked in and WPF threw "Index was out of range" (see
            // App.IsTheHostVisualTeardownBug). After _isShutdownCleanupDone, so it still counts as open and comes
            // back at the next start (see RememberCwDecodeOpen).
            try { if (cwDecodeWindow != null) cwDecodeWindow.Close(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // Stop all timers before shutdown to prevent pending async operations
            try { if (HeartbeatTimer != null && HeartbeatTimer.IsEnabled) HeartbeatTimer.Stop(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            try { if (UTCTimer != null && UTCTimer.IsEnabled) UTCTimer.Stop(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            try { if (CallsignLookupDebounceTimer != null && CallsignLookupDebounceTimer.IsEnabled) CallsignLookupDebounceTimer.Stop(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            try { if (_msgEndWatch != null) _msgEndWatch.Stop(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            try { VoiceMessageAvailabilityTimer.Tick -= VoiceMessageAvailabilityTimer_Tick; if (VoiceMessageAvailabilityTimer.IsEnabled) VoiceMessageAvailabilityTimer.Stop(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            // Null after disposing so Window_Closed's teardown (which runs after this on a normal
            // close) can tell it's already done and doesn't Stop()/Dispose() a disposed timer.
            try { if (NewDXCCTimer != null) { NewDXCCTimer.Tick -= NewDXCCTimer_Tick; NewDXCCTimer.Stop(); NewDXCCTimer.Dispose(); NewDXCCTimer = null; } } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            try { if (_homeMapTimer != null) _homeMapTimer.Stop(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            try { if (_mapUpdateDebounceTimer != null) { _mapUpdateDebounceTimer.Stop(); _mapUpdateDebounceTimer = null; } } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // Unsubscribe from network availability events
            try { NetworkChange.NetworkAvailabilityChanged -= NetworkChange_NetworkAvailabilityChanged; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // Dispose CallsignUploader to unsubscribe from NetworkChange events
            try { _callsignUploader?.Dispose(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // Stop checking the monitored ADIF files
            try { StopAdifMonitors(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // Close cluster WebSocket
            try { CloseClusterWebSocket(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // Unsubscribe from the map's events, and let its window really close with this one - until
            // now its X only hid it.
            if (_mapWindow != null)
            {
                var map = _mapWindow.Map;
                try { map.RadiusChanged -= OnMapRadiusChanged; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                try { map.SpotTuneRequested -= OnMapSpotTuneRequested; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                try { map.SpotHovered -= OnMapSpotHovered; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                try { map.SpotHoverEnded -= OnMapSpotHoverEnded; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                try { _mapWindow.AllowClose(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        private void Window_Closed(object sender, EventArgs e)
        {
            if (!_isShutdownCleanupDone)
            {
                // Cleanup only — never Window_Closing, whose upload-on-exit block shows dialogs
                // with Owner = this and throws now that the window is closed (see DoShutdownCleanup).
                DoShutdownCleanup();
            }

            // Unsubscribe from event handlers to prevent memory leaks
            try { this.Loaded -= MainWindow_Loaded; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            try { Properties.Settings.Default.PropertyChanged -= Settings_PropertyChanged; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            if (AdifHandlerWorker != null)
            {
                try { AdifHandlerWorker.DoWork -= AdifHandlerWorker_DoWork; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                try { AdifHandlerWorker.ProgressChanged -= AdifHandlerWorker_ProgressChanged; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                try { AdifHandlerWorker.RunWorkerCompleted -= AdifHandlerWorker_RunWorkerCompleted; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }

            UTCTimer.Tick -= UTCTimer_Elapsed;
            if (OmniRigEngine != null)
            {
                UnsubscribeFromEvents();
                Rig = null;
                var hamlib = OmniRigEngine as HamlibEngine;
                if (hamlib != null) hamlib.Dispose();       // ends Hamlib's program, and with it the COM port is free
                OmniRigEngine = null;
            }
            // DoShutdownCleanup normally disposed and nulled this already; only tear it down here
            // if that path was somehow skipped (Stop() on a disposed WinForms timer throws).
            if (NewDXCCTimer != null)
            {
                try { NewDXCCTimer.Tick -= NewDXCCTimer_Tick; NewDXCCTimer.Stop(); NewDXCCTimer.Dispose(); NewDXCCTimer = null; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }
            // SignBoardWindowIsOpen is kept up to date as the window opens and closes (see GenerateNewSignboardWindow): by
            // the time this runs the owned window may already be gone, which read as "closed" every time.
            Properties.Settings.Default.MatrixWindowIsOpen = Application.Current.Windows.Cast<Window>().SingleOrDefault(w => w == matrix) != null;
            Properties.Settings.Default.TimerWindowIsOpen = Application.Current.Windows.Cast<Window>().SingleOrDefault(w => w == timerscreen) != null;
            // Where every column sits AND how wide it is - the widths can only be read now, since dragging
            // a column divider raises no event we listen for. See SaveLogColumnLayout.
            SaveLogColumnLayout();
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            try { _mapWindow?.Map.DisposeBrowser(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            if (dal != null) dal.Close();
        }
    }
}
