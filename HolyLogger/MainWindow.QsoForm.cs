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
    // The entry form: saving a QSO, clearing the form, editing a saved QSO, and the checks before saving.
    public partial class MainWindow
    {
        private void Lock_Btn_MouseUp(object sender, MouseButtonEventArgs e)
        {
            Properties.Settings.Default.isLocked = !Properties.Settings.Default.isLocked;
            // Lock via IsReadOnly (not IsEnabled) so the field keeps full opacity — a disabled TextBox
            // dims to ~56%, which washed out the lock-blue background and greyed the text.
            ApplyStationBoxLock();
            //TB_MyGrid.IsEnabled = !Properties.Settings.Default.isLocked;
            setLockBtnState();

            // Locking approves the callsign as typed, so it must pass the same identity guard as
            // leaving the box (this image click doesn't move focus, so LostFocus won't run it).
            if (Properties.Settings.Default.isLocked)
                CommitStationCallsignEdit();

            WizardSpotlight.Refresh();   // a Setup Wizard tour on the lock says what it is now
        }

        private void setLockBtnState()
        {
            bool locked = Properties.Settings.Default.isLocked;
            LockMask.ImageSource = locked ? lock_path : unlock_path;

            var lightRed  = new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0xB0)); // unlocked / editable
            var lightBlue = new SolidColorBrush(Color.FromRgb(0x64, 0xB5, 0xF6)); // locked (matches the status-bar lock)
            var bg = locked ? lightBlue : lightRed;

            if (LockBtnBorder != null) LockBtnBorder.Background = bg;

            // The station boxes take a lighter blue than the lock button when locked (#90CAF9 against
            // the button's #64B5F6 - the next step up the same blue). The button is a small square of
            // colour and can carry the strong shade; four filled boxes of it across the top of the form
            // were heavy, and the callsigns inside them read better on the lighter ground.
            var boxLocked = new SolidColorBrush(Color.FromRgb(0x90, 0xCA, 0xF9));
            var boxBg = locked ? boxLocked : lightRed;

            // The four station boxes carry the same red/blue background as the lock, with bold black
            // text in both states (legible on the light red and the lock-blue alike). They describe the
            // station, not the contact, so they never take the edit-mode yellow - this colour is the
            // only thing they wear, and it says whether they can be typed in.
            foreach (var box in new[] { TB_MyCallsign, TB_Operator, TB_MyLocator, TB_MyHolyland })
            {
                if (box == null) continue;
                box.Background = boxBg;
                box.Foreground = System.Windows.Media.Brushes.Black;
                box.FontWeight = FontWeights.Bold;
            }
        }

        // The lock covers all four station boxes. Read-only rather than disabled, for the reason given
        // at each call site: a disabled TextBox dims to ~56% and washes the lock colour out.
        private void ApplyStationBoxLock()
        {
            bool locked = Properties.Settings.Default.isLocked;
            if (TB_MyCallsign != null) TB_MyCallsign.IsReadOnly = locked;
            if (TB_Operator != null) TB_Operator.IsReadOnly = locked;
            if (TB_MyLocator != null) TB_MyLocator.IsReadOnly = locked;
            if (TB_MyHolyland != null) TB_MyHolyland.IsReadOnly = locked;
        }

        private void LockComment_Btn_MouseUp(object sender, MouseButtonEventArgs e)
        {
            Properties.Settings.Default.isCommentLocked = !Properties.Settings.Default.isCommentLocked;
            TB_Comment.IsEnabled = !Properties.Settings.Default.isCommentLocked;
            setLockCommentBtnState();
        }

        private void setLockCommentBtnState()
        {
            if (!Properties.Settings.Default.isCommentLocked) LockCommentMask.ImageSource = unlock_path;
            else LockCommentMask.ImageSource = lock_path;
        }

        private void RefreshDateTime_Btn_MouseUp(object sender, MouseButtonEventArgs e)
        {
            TP_Date.Value = DateTime.UtcNow;
            TP_Time.Value = DateTime.UtcNow;
        }

        private void RefreshIcon_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            TP_Date.Value = DateTime.UtcNow;
            TP_Time.Value = DateTime.UtcNow;
            e.Handled = true;
        }

        // The band to store with a QSO. Read out of the frequency as it always was; only when there is
        // no frequency to read does the band the operator picked stand in for it. Written this way round
        // so that with a frequency present the answer is byte-for-byte the one this used to give.
        private string BandForLog()
        {
            // Only when there really is a frequency - a stale stored one behind an emptied box must not
            // decide the band of the QSO being logged.
            if (!FrequencyIsEmpty)
            {
                string fromFreq = HolyLogParser.convertFreqToBand(TB_Frequency.Text);
                if (!string.IsNullOrWhiteSpace(fromFreq)) return fromFreq;
            }
            return (TB_Band.Text ?? string.Empty).Trim();
        }

        // The frequency to store. What was typed, or - for a QSO logged by band alone - that band's
        // calling frequency, which is where such a contact almost certainly was. It is an estimate, not
        // a reading, but a QSO with no frequency at all is worse: the log grid, the map and every
        // confirmation service that matches on frequency have nothing to work with.
        private string FreqForLog(string band)
        {
            string typed = FrequencyIsEmpty ? string.Empty : (TB_Frequency.Text ?? string.Empty).Trim();
            if (typed.Length > 0) return typed;
            if (string.IsNullOrWhiteSpace(band)) return string.Empty;
            return HolyLogParser.BandModeToFreq(band, CB_Mode != null ? CB_Mode.Text : null);
        }

        // WHO ASKED FOR THIS QSO. Not for the operator - he never sees it - but for the log file, so a
        // report of a contact nobody made can be answered with a fact instead of an argument. A QSO can
        // reach the database from the Add button, from F1 (in the main window OR forwarded from the
        // Cluster window), from Enter, from a CW message carrying {LOG}, from the unsaved-QSO question,
        // or from another program over UDP. Until this line existed, all six looked identical afterwards.
        //
        // Set by AddQsoFrom just before the call and read once at the top of AddBtn_Click, so a click on
        // the button itself - which sets nothing - is correctly reported as the button.
        private string _addRequestedBy;

        // Every road to Add except the button itself goes through here, so each one names itself.
        private void AddQsoFrom(string requestedBy)
        {
            _addRequestedBy = requestedBy;
            AddBtn_Click(null, null);
        }

        private void AddBtn_Click(object sender, RoutedEventArgs e)
        {
            // Taken now and cleared now: whatever happens below, the next Add starts from the button
            // again unless something names itself.
            string requestedBy = _addRequestedBy ?? "the Add button";
            _addRequestedBy = null;
            _skipCopyForThisAdd = false;   // only the empty-exchange question below can set it

            // A frequency still being typed in the no-CAT box is settled first; a wrong one stops here.
            if (!FreqNoCatReadyForAdd()) return;

            // Work that runs only after the callsign box is empty again - see the end of this method.
            var afterTyping = new List<Action>();

            // Before anything else: a QSO must have a log to go into. Without this the INSERT would
            // name a log id that matches no row, and the contact would be stored where nothing reads.
            if (!RequireActiveLog("log a QSO into")) return;
            if (!Validate()) return;
            // A received contest grid that is not a grid locator is not saved (see the method).
            if (!ContestRxGridOkBeforeSave()) return;
            if (!ContestMyGridOkBeforeSave()) return;   // the grid you send is My Locator
            if (!ContestNotesOkBeforeSave()) return;   // and the Holyland Square box
            // Soft callsign guard: warn when what is in the callsign box is not shaped like a callsign,
            // and let him log it anyway. Runs before the frequency question so the most basic thing
            // about the contact is settled first.
            if (!CallsignHasNoQuestionMark()) return;
            if (!ConfirmCallsignBeforeSave()) return;
            if (!ConfirmContestExchangeBeforeSave()) return;   // an empty contest exchange box
            // Optional HAM-frequency check (Options > General). Applies in Manual AND CAT: if the
            // frequency is not an amateur band the operator is warned and can save anyway, bail out, or
            // jump to the setting to switch the check off. Runs after Validate so field-presence is
            // already satisfied and this is the only thing standing between here and the log.
            if (!ConfirmHamFrequencyBeforeSave()) return;
            // A QSO can't be logged into a log that has no identity yet — enforce it here too (belt and
            // suspenders; startup / log-switch already prompt).
            if (!EnsureActiveLogHasIdentity())
            {
                HolyMessageBox.ShowWarning("Set this log's station callsign before logging QSOs into it.\n\n"
                    + "File → Log Manager, pick this log and press Set Identity.",
                    "Log identity required", this);
                return;
            }
            // A malformed activity reference is worth one question before it goes into the log, because
            // an award program matching on it will never find "EU-5". Answering "log it anyway" keeps
            // what was typed - the operator's data is never silently dropped.
            if (!ConfirmActivityBeforeSave()) return;
            // The same contact twice over, minutes apart, is almost never a contact - see the method.
            if (!ConfirmNotJustLoggedBeforeSave()) return;

            // TIMED, from here - after the questions, so a question he took ten seconds to answer is not
            // counted as the program's time. One "SAVE" line per QSO in holylogger.log says how long until
            // he could type the next callsign, and how long the work queued behind the keyboard took, each
            // part named. Put back 2026-11-25: the September line was removed once that round was fixed,
            // and "saving feels slow" could then no longer be answered with numbers.
            var saveClock = System.Diagnostics.Stopwatch.StartNew();
            string savedKind = state == State.Edit ? "edit" : "new";   // read now: clearing the form resets it
            var saveSteps = new StringBuilder();
            long saveLapAt = 0;
            void SaveLap(string step)
            {
                long at = saveClock.ElapsedMilliseconds;
                saveSteps.Append(saveSteps.Length == 0 ? "" : ", ").Append(step).Append(' ').Append(at - saveLapAt);
                saveLapAt = at;
            }

            // SET WHEN THE CONTACT DID NOT REACH THE DATABASE, so the form is left exactly as he typed
            // it instead of being emptied at the end of this method. Telling a man his QSO was not saved
            // and wiping the form in the same breath leaves him with a message and nothing to act on -
            // he has to remember a callsign, a time, a band and a mode and type them all again. With the
            // form still standing, the advice in that message is one word long: press Add again.
            bool notSaved = false;

            if (state == State.New)
            {
                QSO qso = new QSO();
                qso.Comment = CommentWithContestNotes(TB_Comment.Text);   // + Sukkot's Holyland Square
                qso.DXCall = TB_DXCallsign.Text;
                qso.Mode = CB_Mode.Text;
                qso.SRX = TB_Exchange.Text;
                qso.Band = BandForLog();
                qso.Freq = RttyStationFreqForLog() ?? FreqForLog(qso.Band);   // RTTY: the station's own frequency
                qso.Country = Country;
                qso.Continent = Continent;
                qso.CQZone = TB_CQZone.Text;
                qso.ITUZone = TB_ITUZone.Text;
                qso.State = TB_State.Text;          // ADIF STATE - now stored with the QSO
                qso.Qth = TB_QTH.Text;              // ADIF QTH - the worked station's town
                // The country's identity. Worked out from the callsign - unless the operator picked a
                // country in the box himself, which is him overruling the callsign, and the number must
                // then be the one he chose or the log says one country and counts as another.
                qso.DxccCode = _countryPickedCode > 0
                             ? _countryPickedCode
                             : EntityCodeForCall(qso.DXCall, qso.Date);
                qso.Name = FName.Length > 25 ? FName.Substring(0,25): FName;
                qso.MyCall = TB_MyCallsign.Text;
                qso.Operator = TB_Operator.Text;
                qso.STX = ContestSendExchangeForLog();
                qso.MyLocator = TB_MyLocator.Text;
                qso.DXLocator = DxLocatorForLog();   // Sukkot: the received Grid Locator
                ActivityToQso(qso);                 // IOTA / SOTA / POTA / WWFF and the Other pair
                qso.RST_RCVD = RstForLog(TB_RSTRcvd);
                qso.RST_SENT = RstForLog(TB_RSTSent);
                DateTime date = TP_Date.Value.Value;
                qso.Date = date.Year.ToString("D4") + date.Month.ToString("D2") + date.Day.ToString("D2");
                DateTime time = TP_Time.Value.Value;
                qso.Time = time.Hour.ToString("D2") + time.Minute.ToString("D2") + time.Second.ToString("D2");
                qso.PROP_MODE = Properties.Settings.Default.IsSatelliteMode ? "SAT" : "";
                qso.SAT_NAME = "";
                if (Properties.Settings.Default.IsSatelliteMode && !string.IsNullOrWhiteSpace(Properties.Settings.Default.SatelliteName))
                {
                    qso.SAT_NAME = Properties.Settings.Default.SatelliteName;
                }
                if (Properties.Settings.Default.isAllowLiveLog && isRemoteServerLiveLog)
                {
                    _ = LiveUploadToIarc(qso);
                }
                bool lookupsWereCurrent = false;
                try
                {
                    lock (_syncLock)
                    {
                        lookupsWereCurrent = LogLookupsAreCurrent();
                        LastQSO = dal.Insert(qso);
                        Log.Warn("QSO logged: " + (qso.DXCall ?? "?") + " " + (qso.Band ?? "?") + " "
                                 + (qso.Mode ?? "?") + " " + (qso.Date ?? "?") + " " + (qso.Time ?? "?")
                                 + " | asked for by " + requestedBy);
                        Qsos.Insert(0, LastQSO);
                        Properties.Settings.Default.RecentQSOCounter++;
                    }
                    SaveLap("database + table");

                    // dal.Insert returns a fresh object (LastQSO) carrying the new database Id; copy it
                    // back onto qso so the eQSL auto-upload can mark THIS row as sent (without it,
                    // SetEqslStatus would target Id 0 and the QSO would stay "pending" forever).
                    if (LastQSO != null) qso.id = LastQSO.id;

                    // Copy-to-log: mirror this QSO into the active log's copy-target, if configured.
                    // Not when he said "Only this log" for a QSO saved with an empty exchange box.
                    bool copyAsked = !_skipCopyForThisAdd;
                    if (copyAsked) CopyLoggedQsoToTargetLog(LastQSO);
                    else Log.Warn("QSO " + (qso.DXCall ?? "?") + " not copied to the copy-target log: he chose Only this log (empty exchange box)");
                    AddSavedQsoToLogLookups(LastQSO, lookupsWereCurrent, copyAsked ? 1 : 0);
                    SaveLap("copy to log");

                    // Tell the other programs, on every broadcast line the operator ticked in the UDP
                    // Ports Manager (nothing is sent if there are none). See MainWindow.UdpSend.cs.
                    BroadcastQsoLogged(LastQSO);
                    SaveLap("udp");

                    // In a contest whose sent exchange is a serial number, advance it for the next QSO.
                    // NOT deferred: the next QSO's exchange must already carry the new number.
                    AdvanceContestSerial();
                    RefreshContestScore();   // Sukkot's total km, with this QSO in it
                    SaveLap("contest");

                    // EVERYTHING ELSE WAITS UNTIL HE CAN TYPE (see afterTyping below).
                    afterTyping.Add(() =>
                    {
                        if (QSODataGrid.Items != null && QSODataGrid.Items.Count > 0)
                            QSODataGrid.ScrollIntoView(QSODataGrid.Items[0]);

                        AddWorkedCountryAndRefreshCluster(qso.DXCall);

                        // He was on the Try Again list and he is in the log now, so he comes off it.
                        RemoveFromTryAgainAfterLogging(qso.DXCall);

                        // Auto-upload THIS QSO to the eQSL account of the callsign it was logged under.
                        // If it WILL be auto-uploaded (auto-upload on + callsign in the table + user name
                        // and password present), don't show the "!" now — let SendOneQsoToEqsl update the
                        // badge AFTER the attempt, so a successful upload never flashes a "!". Otherwise
                        // (manual mode, no credentials, or a callsign not set up to send) update the badge
                        // now so the QSO is shown as queued.
                        EqslAccount eqslAcct = dal.GetEqslAccount(qso.MyCall);
                        bool willAutoUpload = Contests.ContestUploads.EqslAuto
                                              && eqslAcct != null
                                              && !string.IsNullOrWhiteSpace(eqslAcct.Username)
                                              && !string.IsNullOrWhiteSpace(eqslAcct.Password);
                        if (!willAutoUpload)
                            UpdateEqslQueueIndicator();
                        _ = SendOneQsoToEqsl(qso);

                        // Real-time push of THIS just-logged QSO to the QRZ.com online logbook (fire and
                        // forget). Does nothing unless the feature is enabled and an API key is configured;
                        // a failed/offline push simply leaves the QSO pending for a later silent retry.
                        _ = SendOneQsoToQrz(qso);

                        // Real-time push of THIS just-logged QSO to Club Log (fire and forget). Does
                        // nothing unless the Club Log service is enabled with credentials configured.
                        _ = SendOneQsoToClublog(qso);
                    });
                }
                catch (Exception ex)
                {
                    HolyMessageBox.ShowError(
                        "This QSO is NOT in your log.\n\n"
                        + ex.Message + "\n\n"
                        + "It is still in the form, so nothing you typed is lost.\n"
                        + HolyMessageBox.WhatToDo(ex.Message, "press Add"),
                        "Save Error", this);
                    notSaved = true;
                }
            }
            else if (state == State.Edit)
            {
                // WHAT IT SAID BEFORE, taken before a single field is overwritten. The main window
                // could delete a QSO and put it back, but an EDIT was final: a mistyped callsign or a
                // date changed by accident had to be found and typed again from memory. The Log
                // Workshop has had an undo for its edits all along; this side had none.
                _editUndoTarget = QsoToUpdate;
                _editUndoBefore = CopyOfQso(QsoToUpdate);

                QsoToUpdate.Comment = TB_Comment.Text;
                QsoToUpdate.DXCall = TB_DXCallsign.Text;
                QsoToUpdate.Mode = CB_Mode.Text;
                QsoToUpdate.SRX = TB_Exchange.Text;
                QsoToUpdate.Band = BandForLog();
                QsoToUpdate.Freq = FreqForLog(QsoToUpdate.Band);
                QsoToUpdate.Country = Country;
                QsoToUpdate.Continent = Continent;
                QsoToUpdate.CQZone = TB_CQZone.Text;
                QsoToUpdate.ITUZone = TB_ITUZone.Text;
                QsoToUpdate.State = TB_State.Text;   // ADIF STATE - now stored with the QSO
                QsoToUpdate.Qth = TB_QTH.Text;       // ADIF QTH - the worked station's town
                QsoToUpdate.DxccCode = _countryPickedCode > 0
                                     ? _countryPickedCode
                                     : EntityCodeForCall(QsoToUpdate.DXCall, QsoToUpdate.Date);
                QsoToUpdate.Name = TB_DX_Name.Text.Length > 25 ? TB_DX_Name.Text.Substring(0, 25) : TB_DX_Name.Text; //FName.Length > 25 ? FName.Substring(0, 25) : FName;
                QsoToUpdate.MyCall = TB_MyCallsign.Text;
                QsoToUpdate.Operator = TB_Operator.Text;
                // STX and MyLocator are deliberately absent: the Holyland Square and My Locator boxes
                // are station settings the edit never loaded, so writing them back would overwrite what
                // the QSO was logged with (its sent contest exchange, its locator at the time) with
                // whatever the station happens to be set to today. Both are edited per QSO in the Log
                // Workshop editor instead.
                QsoToUpdate.DXLocator = DxLocatorForLog();   // Sukkot: the received Grid Locator
                ActivityToQso(QsoToUpdate);         // IOTA / SOTA / POTA / WWFF and the Other pair
                QsoToUpdate.RST_RCVD = RstForLog(TB_RSTRcvd);
                QsoToUpdate.RST_SENT = RstForLog(TB_RSTSent);
                DateTime date = TP_Date.Value.Value;
                QsoToUpdate.Date = date.Year.ToString("D4") + date.Month.ToString("D2") + date.Day.ToString("D2");
                DateTime time = TP_Time.Value.Value;
                QsoToUpdate.Time = time.Hour.ToString("D2") + time.Minute.ToString("D2") + time.Second.ToString("D2");
                QsoToUpdate.PROP_MODE = Properties.Settings.Default.IsSatelliteMode ? "SAT" : "";
                if (Properties.Settings.Default.IsSatelliteMode && !string.IsNullOrWhiteSpace(Properties.Settings.Default.SatelliteName))
                {
                    QsoToUpdate.SAT_NAME = Properties.Settings.Default.SatelliteName;
                }
                dal.Update(QsoToUpdate);
                SaveLap("database");
                QSO q = Qsos.FirstOrDefault(p => p.id == QsoToUpdate.id);
                if (q != null)
                {
                    q.Comment = QsoToUpdate.Comment;
                    q.DXCall = QsoToUpdate.DXCall;
                    q.Mode = QsoToUpdate.Mode;
                    q.SRX = QsoToUpdate.SRX;
                    q.Freq = QsoToUpdate.Freq;
                    q.Band = QsoToUpdate.Band;
                    q.Country = QsoToUpdate.Country;
                    q.Continent = QsoToUpdate.Continent;
                    q.Name = QsoToUpdate.Name;
                    q.MyCall = QsoToUpdate.MyCall;
                    q.STX = QsoToUpdate.STX;
                    q.RST_RCVD = QsoToUpdate.RST_RCVD;
                    q.RST_SENT = QsoToUpdate.RST_SENT;
                    q.Date = QsoToUpdate.Date;
                    q.Time = QsoToUpdate.Time;
                    q.PROP_MODE = QsoToUpdate.PROP_MODE;
                    q.SAT_NAME = QsoToUpdate.SAT_NAME;
                    q.DXLocator = QsoToUpdate.DXLocator;
                    q.Distance = QsoToUpdate.Distance;   // measured again by dal.Update
                    QSODataGrid.Items.Refresh();
                }
                SaveLap("table");

                // Rebuild worked countries list after edit (callsign/country may have changed).
                // A walk over the whole log, so it waits until the form is free (afterTyping).
                afterTyping.Add(RebuildWorkedCountriesAndRefreshCluster);

                ShowEditUndoBar();

                LoadPreEditUserData();
            }
            // THE FORM IS ONLY EMPTIED WHEN THE CONTACT REACHED THE DATABASE.
            //
            // It used to be emptied either way, so a failed save told the operator his QSO was not in
            // the log and wiped it off the screen in the same breath - callsign, time, band and mode
            // all to be remembered and typed again. Leaving the form standing costs nothing when the
            // save worked, and is the whole difference between a message he can act on and one he can
            // only read.
            if (notSaved) return;

            // THE CALLSIGN BOX FIRST. What the operator is waiting for after F1 is an empty DX
            // Callsign box to type the next station into. The QSO is safely in the database by now, so
            // the form is cleared at once, and everything that is not needed to type the next callsign -
            // the counters, the new-country picture, the uploads, the map back to the home view - is
            // queued behind the keyboard at Background priority: every key he presses is handled first.
            // It stays on this thread (the country lookup and the controls are not safe from another).
            string countryJustLogged = CB_DXCC.Text;   // read before the clear empties the box
            _skipHomeMapInClear = true;
            try { ClearBtn_Click(null, null); }
            finally { _skipHomeMapInClear = false; }
            ClearMatrix();
            RestoreDataContext();
            DateTime clearedAt = DateTime.UtcNow;
            SaveLap("form cleared");
            long readyMs = saveClock.ElapsedMilliseconds;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                long queuedMs = saveClock.ElapsedMilliseconds - readyMs;
                var later = System.Diagnostics.Stopwatch.StartNew();
                foreach (Action work in afterTyping)
                {
                    try { work(); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }
                long workMs = later.ElapsedMilliseconds;
                ShowNewDXCC(countryJustLogged);
                UpdateNumOfQSOs();
                long countsMs = later.ElapsedMilliseconds - workMs;

                // The map back to the home view - unless it is there already (the DX box's own clearing
                // draws it when the box empties), or the operator has typed far enough that the NEXT
                // station's map is showing, which the home map must never cover.
                if (!HomeMapWaiting && !HomeMapJustShown() && _dxMapDrawnAt < clearedAt
                    && (MapControl == null || !MapControl.IsClusterMode))
                    ShowHomeMapWhenQuiet();
                long mapMs = later.ElapsedMilliseconds - workMs - countsMs;

                // queued = the time between the form being cleared and this work starting: the screen
                // being redrawn, and any keys he pressed meanwhile (those go first, on purpose).
                Log.Warn("SAVE  QSO (" + savedKind + "): ready to type after " + readyMs + " ms (" + saveSteps
                         + ") | then " + queuedMs + " ms queued (redraw + his typing) | behind the keyboard "
                         + later.ElapsedMilliseconds + " ms (cluster + try-again + uploads " + workMs
                         + ", new country + counts " + countsMs + ", home map " + mapMs + ")");
            }), DispatcherPriority.Background);
        }

        // Set only while AddBtn_Click clears the form: the home map is then drawn after the operator can
        // type, not before (see AddBtn_Click). F9 and every other clear still draw it at once.
        private bool _skipHomeMapInClear;

        // THE NEW-COUNTRY GIF ANIMATES ONLY WHILE IT IS ON SCREEN.
        //
        // It used to be given its AnimatedSource in the XAML, which starts the animation the moment
        // the window loads - and an animation does not care that the picture is Hidden. It ran all
        // day, and while ANY animation is running WPF goes on drawing at about sixty frames a second.
        // That was the "CPU floor that never lifts" from the house check: 12% of one core, spent on a
        // picture nobody could see. It shows for two and a half seconds when a new country is worked;
        // the rest of the time there is nothing to animate.
        //
        // Found by asking WPF itself: UIElement.HasAnimatedProperties over every open window's tree
        // named this Image and the blinking text caret, and nothing else.
        private void ShowNewDXCC() => ShowNewDXCC(CB_DXCC.Text);

        // countryText: the country of the QSO just logged. Passed in by Add, which runs this after the
        // form - and CB_DXCC with it - has already been cleared.
        private void ShowNewDXCC(string countryText)
        {
            var dups = from qso in Qsos where qso.Country == countryText select qso;
            if (dups.Count() == 1) //if there is only one -> it is the one we just added -> it was a new one!
            {
                try
                {
                    WpfAnimatedGif.ImageBehavior.SetAnimatedSource(NewDXCC,
                        new System.Windows.Media.Imaging.BitmapImage(
                            new Uri("pack://application:,,,/HolyLogger;component/Images/newdxcc.gif")));
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                NewDXCC.Visibility = Visibility.Visible;
                NewDXCCTimer.Start();
            }
        }
        private void NewDXCCTimer_Tick(object sender, EventArgs e)
        {
            NewDXCCTimer.Stop();
            NewDXCC.Visibility = Visibility.Hidden;

            // AND THE ANIMATION STOPS WITH IT. Hiding the picture does not stop its animation - only
            // taking the animated source away does, which is the whole point of this change.
            try { WpfAnimatedGif.ImageBehavior.SetAnimatedSource(NewDXCC, null); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void LoadPreEditUserData()
        {
            //TB_Comment.Text = QsoPreUpdate.Comment;
            //TB_DXCallsign.Text = QsoPreUpdate.DXCall;
            //TB_Exchange.Text = QsoPreUpdate.SRX;
            TB_Frequency.Text = QsoPreUpdate.Freq;
            TB_MyCallsign.Text = QsoPreUpdate.MyCall;
            TB_Operator.Text = QsoPreUpdate.Operator;
            // Nothing to restore for My Locator or Holyland Square - the edit never wrote to them.
            //TB_DXLocator.Text = QsoPreUpdate.DXLocator;
            //TB_RSTRcvd.Text = QsoPreUpdate.RST_RCVD;
            //TB_RSTSent.Text = QsoPreUpdate.RST_SENT;
            //TB_DX_Name.Text = QsoPreUpdate.Name;
            CB_Mode.Text = QsoPreUpdate.Mode;
        }

        private void QRZBtn_Click(object sender, MouseButtonEventArgs e)
        {
            // When there is no QRZ.com connection (the icon shows the red "!" badge), the icon acts as
            // a shortcut to the QRZ Service options page so the user can fix their QRZ login.
            if (!_qrzConnected)
            {
                OpenQrzServiceOptions();
                return;
            }

            if (!string.IsNullOrWhiteSpace(TB_DXCallsign.Text))
            {
                GetQrzData();
                // Also open the QRZ.com web page for this callsign (in the default browser).
                OpenQrzPage(TB_DXCallsign.Text);
            }
        }

        // Opens (or focuses) the Options window and jumps straight to the QRZ Service page.
        private void OpenQrzServiceOptions()
        {
            OptionsMenuItemMenuItem_Click(null, null);
            if (options != null)
                options.QRZItem.IsSelected = true;
        }

        private void ClearBtn_Click(object sender, RoutedEventArgs e)
        {
            // An empty form is the start of the next contact, so ESM's next Enter is a CQ again.
            _esmStage = EsmStage.Nothing;
            RefreshEsmHint();

            // Remember whatever F9 clears so the on-frequency auto-fill won't put it straight back -- and
            // so it can't sneak back into the DX box and get captured into the undo history (the "undo
            // brought back a call I'd F9'd" bug). Recorded UNCONDITIONALLY for any non-empty callsign:
            // earlier versions gated this on on-frequency detection, which momentarily flickers (e.g.
            // while hovering a band checkbox), and in that window F9 recorded nothing and the call
            // reappeared. The dismissal is released only when the radio moves to ANOTHER filled spot, or
            // when the spot is double-clicked (both in UpdateClusterFrequencyHighlight / TuneToClusterSpot)
            // -- NOT by merely tuning off and back, so a dismissed spot stays dismissed. Harmless for a
            // user-typed call that isn't a spot -- there's simply no on-frequency spot for it to block.
            //
            // ...but ONLY when the operator pressed F9 / Clear. The cluster clears this box itself when
            // the radio tunes away from a spot it auto-filled, and that cleanup comes through here too.
            // Recording a dismissal for it meant that tuning off a spot and back on could never re-fill
            // the callsign: the auto-fill saw its own earlier clear as the operator's refusal, and the
            // DX box stayed empty with the spot sitting green on frequency.
            string clearedCall = (TB_DXCallsign.Text ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(clearedCall) && !IsClusterAutoClearingDxCall)
                _clusterDismissedCall = clearedCall.ToUpperInvariant();

            //TB_Frequency.Text = string.Empty;
            // Drop any stuck map-hover blue highlight on the cluster rows.
            SetClusterRowMapHighlight(null);

            // ...and the clicked-row selection with it. The highlighted row is what says "this is the
            // station in the form"; once the form has been emptied - by F9, or by the cluster clearing
            // a call whose station is no longer on frequency - a row left highlighted points at nothing.
            try { if (clusterSpotsGrid?.SelectedItem != null) clusterSpotsGrid.UnselectAll(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            TB_DXCallsign.Clear();
            TB_Exchange.Clear();
            // Contest mode: also empty the received-exchange cells beside RST-R (they mirror into
            // TB_Exchange, which we just cleared, but the visible cells keep their own text).
            ClearContestReceivedExchange();
            TB_DXLocator.Clear();
            TB_ITUZone.Text = "";
            TB_CQZone.Text = "";

            ResetRstForMode();
            if (TB_Comment.IsEnabled) TB_Comment.Clear();
            ClearActivityRow();
            TB_State.Text = string.Empty;
            TB_QTH.Text = string.Empty;
            FName = string.Empty;
            Country = string.Empty;
            UpdateCountryFlag(null);
            // A country chosen by hand belongs to ONE contact. This runs when that contact has been
            // logged (Add ends here) and when the form is thrown away with F9 - either way the contact
            // is over, and the next callsign is answered by the databases again.
            CB_DXCC.SelectedItem = null;
            _countryPickedCode = 0;

            ShowDxccCode(0);
            ClearQrzPhoto();
            Continent = string.Empty;
            // Clearing the form starts a new contact, so its date and time are now - unless the operator
            // is holding them (Time: Manual), e.g. while typing up a page of contacts made off-line.
            if (!Properties.Settings.Default.isTimeManual)
                RefreshDateTime_Btn_MouseUp(null, null);
            TB_DXCallsign.Focus();
            ClearMatrix();
            if (state == State.Edit)
            {
                LoadPreEditUserData();
            }
            UpdateState(State.New);
            ShowRigParams();
            // Don't reset the map to the home view while it is showing cluster spots — clearing the
            // QSO entry fields (F9) must not wipe the spotted stations from the cluster map.
            if (!_skipHomeMapInClear && (MapControl == null || !MapControl.IsClusterMode))
                ShowHomeMap();
            RestoreDataContext();
        }

        private void RestoreDataContext()
        {
            if (Properties.Settings.Default.IsFilterQSOs)
            {
                FilteredQsos = null;
                _foreignFilterRows = null;
                DataContext = Qsos;
            }
        }

        // Makes the given log the active one: reloads the log table, refreshes counts/title and sets
        // Contest Mode to match the log. Used by Create New Log, the contest flow and View Logs -> Open.
        // True if the entry form holds an in-progress QSO the user hasn't added yet: a new QSO
        // (state New) with a DX callsign typed in. Editing an existing QSO (state Edit) is not
        // treated as "unsaved" here -- that QSO already exists in the log.
        private bool HasUnsavedQso()
        {
            if (state != State.New) return false;

            string typed = (TB_DXCallsign?.Text ?? string.Empty).Trim();
            if (typed.Length == 0) return false;

            // A PREFIX IS NOT A QSO.
            //
            // Any text at all used to count as a started QSO, so typing "SV1" while looking for a
            // station and then closing the program was answered with "you have started a QSO for SV1,
            // save it?". There is no such station: SV1 is a country prefix, and half a callsign cannot
            // be logged. The question is worth asking about a contact; about three letters it is only
            // in the way.
            //
            // LooksLikeCallsign is the test the program already uses to tell a callsign from something
            // that is not one: a whole call, ending in a letter after its digit.
            if (CallsignIdentity.LooksLikeCallsign(typed)) return true;

            // AND ONE MORE CHANCE, for the shapes that test turns down. A few real callsigns end in a
            // digit, which the shape rule cannot allow without letting every bare country prefix in
            // beside them. If the big list has heard of it, it is a station whatever it looks like -
            // and being asked one question too many is better than losing a contact that was typed.
            try
            {
                if (callsignIndex != null && callsignIndex.BinarySearch(typed.ToUpperInvariant()) >= 0)
                    return true;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            return false;
        }

        // Call before any action that would discard the in-progress QSO (switch log, exit, import,
        // edit another QSO). If one is pending, offers to add (save) it first or discard it. Both
        // choices let the action continue; there is no unsaved data left either way. actionText is
        // a short phrase like "switch logs" or "close HolyLogger" for the prompt.
        private void GuardUnsavedQso(string actionText)
        {
            Log.Warn("GuardUnsavedQso('" + actionText + "'): state=" + state +
                     ", dxCall='" + (TB_DXCallsign?.Text ?? "<null>") + "' -> unsaved=" + HasUnsavedQso());
            if (!HasUnsavedQso()) return;
            string call = (TB_DXCallsign.Text ?? string.Empty).Trim();
            bool save = HolyMessageBox.ShowConfirm(
                "You have started a QSO for \"" + call + "\" but have not added it to the log yet.\n\n" +
                "YES — add (save) this QSO first, then " + actionText + ".\n" +
                "NO — discard it and " + actionText + ".",
                "Unsaved QSO", HolyMsgType.Warning, this);
            if (save)
                AddQsoFrom("the unsaved-QSO question");   // add the QSO to the log before the action proceeds
        }

        // THE FORM'S OWN EDIT: the QSO goes back into the boxes at the top of the main window, which
        // turn yellow to say they are holding an old contact rather than a new one, and Add becomes
        // Update. Reached by double-clicking the row.
        private void EditQsoInTheForm(QSO qso)
        {
            if (qso == null) return;

            // Offer to save (or discard) an in-progress new QSO before loading this one for editing,
            // so it isn't silently overwritten. Both choices proceed to the edit.
            GuardUnsavedQso("edit the selected QSO");
            {
                QsoToUpdate = qso;
                try
                {
                    if (state == State.New)
                    {
                        QsoPreUpdate = new QSO();
                        HoldPreEditUserData();
                    }
                    LoadQsoForUpdate();
                    ShowRigParams();
                }
                catch (Exception ex)
                {
                    HolyMessageBox.ShowError(
                        "That QSO could not be opened for editing.\n\n"
                        + ex.Message + "\n\n"
                        + HolyMessageBox.WhatToDo(ex.Message, null),
                        "Edit QSO", this);
                }
                UpdateMatrix();
            }
        }

        private void HoldPreEditUserData()
        {
            QsoPreUpdate.Comment = TB_Comment.Text;
            QsoPreUpdate.DXCall = TB_DXCallsign.Text;
            QsoPreUpdate.SRX = TB_Exchange.Text;
            QsoPreUpdate.Freq = TB_Frequency.Text;
            QsoPreUpdate.MyCall = TB_MyCallsign.Text;
            QsoPreUpdate.Operator = TB_Operator.Text;
            // My Locator and Holyland Square are not held: the edit does not touch those boxes, so
            // there is nothing to put back when it ends.
            QsoPreUpdate.DXLocator = TB_DXLocator.Text;
            QsoPreUpdate.RST_RCVD = RstForLog(TB_RSTRcvd);
            QsoPreUpdate.RST_SENT = RstForLog(TB_RSTSent);
            QsoPreUpdate.Name = TB_DX_Name.Text;
            QsoPreUpdate.Mode = CB_Mode.Text;
        }

        private void LoadQsoForUpdate()
        {
            // Suppress the DX-callsign typing lookup for the entire load — including the ClearBtn_Click
            // reset below, which also clears the callsign. Otherwise the lookup's deferred field-clearing
            // and QRZ re-query run after we set the fields and wipe the QSO's saved Name/Locator/Country.
            _suppressCallsignLookupForEdit = true;
            try
            {
                CallsignLookupDebounceTimer.Stop();
                ClearBtn_Click(null, null);
                UpdateState(State.Edit);
                CB_Mode.Text = QsoToUpdate.Mode;
                TB_Comment.Text = QsoToUpdate.Comment;
                TB_DXCallsign.Text = QsoToUpdate.DXCall;
                TB_Exchange.Text = QsoToUpdate.SRX;
                TB_Frequency.Text = QsoToUpdate.Freq;
                TB_MyCallsign.Text = QsoToUpdate.MyCall;
                TB_Operator.Text = QsoToUpdate.Operator;

                // MY LOCATOR AND HOLYLAND SQUARE ARE NOT LOADED. They are the station's own settings,
                // and the edit leaves them exactly as the operator set them. Loading the QSO into them
                // did real damage: a QSO holding no locator emptied the box, and with it the saved
                // setting the map reads, so the map went dead; and stx_string is the exchange that was
                // SENT, a Holyland square only in the Holyland contest - in IARU it is an ITU zone, in
                // CQ WW a CQ zone, elsewhere a serial - so a contest QSO put a number where the square
                // belongs. Both stay editable per QSO in the Log Workshop editor.
                TB_DXLocator.Text = QsoToUpdate.DXLocator;
                ActivityFromQso(QsoToUpdate);       // IOTA / SOTA / POTA / WWFF and the Other pair
                TB_RSTRcvd.Text = QsoToUpdate.RST_RCVD;
                TB_RSTSent.Text = QsoToUpdate.RST_SENT;
                TB_DX_Name.Text = QsoToUpdate.Name;

                // In a contest the received exchange (RST-R + e.g. Holyland Square) lives in the
                // ContestRxPanel boxes, not the now-hidden TB_RSTRcvd/TB_Exchange. Setting the DX
                // callsign above was suppressed, so the received frame was NOT rebuilt for this QSO —
                // do it now so the correct field shows, populated from the loaded values, and editable.
                if (Contests.ContestService.Active != null)
                    ApplyContestExchangeUI();
                // Country/Continent are normally filled by the (now-suppressed) callsign lookup, so
                // load the QSO's saved values directly into the bound properties, and show the
                // country flag the same way the lookup does (falls back to the text label if there
                // is no flag for that country).
                Country = QsoToUpdate.Country;
                Continent = QsoToUpdate.Continent;
                UpdateCountryFlag(QsoToUpdate.Country);

                ShowDxccCode(QsoToUpdate.DxccCode > 0 ? QsoToUpdate.DxccCode : EntityCodeForCall(QsoToUpdate.DXCall, QsoToUpdate.Date));

                // Load the QSO's stored ITU/CQ zones. For QSOs logged before zones were stored
                // (empty), fall back to re-deriving them from the callsign via cty.dat so the
                // boxes aren't blank.
                TB_CQZone.Text = QsoToUpdate.CQZone ?? string.Empty;
                TB_ITUZone.Text = QsoToUpdate.ITUZone ?? string.Empty;
                TB_State.Text = QsoToUpdate.State ?? string.Empty;   // ADIF STATE, stored with the QSO
                TB_QTH.Text = QsoToUpdate.Qth ?? string.Empty;       // ADIF QTH, stored with the QSO
                if (string.IsNullOrWhiteSpace(TB_CQZone.Text) || string.IsNullOrWhiteSpace(TB_ITUZone.Text))
                {
                    try
                    {
                        DXCC editDxcc = CountryLookup.Shared.Resolve((QsoToUpdate.DXCall ?? string.Empty).Trim(),
                                                                    CountryLookup.QsoDate(QsoToUpdate.Date, QsoToUpdate.Time));
                        if (string.IsNullOrWhiteSpace(TB_ITUZone.Text) && editDxcc.ItuZone > 0)
                            TB_ITUZone.Text = editDxcc.ItuZone.ToString();
                        if (string.IsNullOrWhiteSpace(TB_CQZone.Text) && editDxcc.CqZone > 0)
                            TB_CQZone.Text = editDxcc.CqZone.ToString();
                    }
                    catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                }

                try
                {
                    string date = QsoToUpdate.Date.Insert(4, "/").Insert(7, "/");
                    string time = QsoToUpdate.Time.Insert(2, ":").Insert(5, ":");
                    if (time.Length < 7) time = time.Insert(time.Length, "00");

                    TP_Date.Value = DateTime.Parse(date);
                    TP_Time.Value = DateTime.Parse(time);
                }
                catch (Exception e)
                {
                    // Malformed stored date/time (old import, corrupt row): recover with NOW and keep
                    // loading — throwing here aborted the rest of the edit-load (ShowRigParams etc.)
                    // and scared the user with an error box over a value we already fixed.
                    Log.Swallow(e);
                    TP_Date.Value = DateTime.UtcNow;
                    TP_Time.Value = DateTime.UtcNow;
                }
            }
            finally
            {
                _suppressCallsignLookupForEdit = false;
            }

            // The line between the two stations on the map, as it was drawn while the QSO was typed.
            ShowEditedQsoOnMap();
        }
        
        private void UpdateState(State newState)
        {
            state = newState;
            UpdateAddBtnLabel();
            UpdateEditModeBackground();
            // Editing an existing QSO means the radio is no longer setting the mode, so the combo has to
            // be the operator's for as long as the edit lasts - and locked again the moment it ends.
            UpdateModeComboLock();
        }

        // Kept as a name the rest of the window already calls, but it no longer writes anything
        // itself - see UpdateActionKeyLabels, which knows about the keyer as well as about the form.
        private void UpdateAddBtnLabel()
        {
            UpdateActionKeyLabels();
        }

        private void UpdateEditModeBackground()
        {
            // Theme-aware: normal = input surface (white in light, dark in dark); edit = highlight.
            var editModeColor = ThemeManager.Brush("EditFieldBg");
            var normalColor = ThemeManager.Brush("ControlBg");

            var backgroundColor = (state == State.Edit) ? editModeColor : normalColor;

            // THE RULE: every box the edit can change wears the yellow. If a field is loaded from the
            // QSO by LoadQsoForUpdate and written back by Update, it is part of the edit and has to say
            // so - otherwise the operator changes his own station details thinking he is only fixing an
            // old contact.
            //
            // The four station boxes are NOT in this list and never turn yellow: My Callsign, Operator,
            // My Locator and Holyland Square describe the station, not the contact. They carry the
            // lock's own colour instead - red while they can be typed in, blue once the lock is shut
            // (setLockBtnState) - and yellow on top would hide whether the lock is on.
            TB_Frequency.Background = backgroundColor;
            TB_DXCallsign.Background = backgroundColor;
            TB_Exchange.Background = backgroundColor;
            TB_RSTSent.Background = backgroundColor;
            TB_RSTRcvd.Background = backgroundColor;
            TB_DX_Name.Background = backgroundColor;
            TB_State.Background = backgroundColor;
            TB_QTH.Background = backgroundColor;
            TB_DXLocator.Background = backgroundColor;
            TB_Comment.Background = backgroundColor;
            CB_DXCC.Background = backgroundColor;
            // The activity row's "other program" pair belongs to the QSO like every box above it, so it
            // wears the edit-mode colour too - and is as editable in edit mode as it is when logging.
            CB_ActivitySig.Background = backgroundColor;
            TB_ActivitySigInfo.Background = backgroundColor;
            PaintModeCombo();   // yellow while editing, else red (typed) / blue (the radio sets it)
            TB_ITUZone.Background = backgroundColor;
            TB_CQZone.Background = backgroundColor;

            // Date and time. Editable, loaded from the QSO and saved back with it. Yellow while
            // editing; otherwise the Auto/Manual colour of the icon under their labels.
            PaintDateTimeBoxes();

            // The activity boxes take the same yellow, but they also paint themselves pale red while
            // what is in them is not a valid reference. Remember which colour "not complaining" means
            // right now, then let each box decide again - so an edit-mode box that holds rubbish stays
            // red instead of being quietly turned yellow.
            SetActivityNormalBackground(backgroundColor);

            // Contest mode replaces TB_RSTRcvd/TB_Exchange with the ContestRxPanel cells (RST-R +
            // e.g. Holyland Square). Highlight/reset those the same way, so leaving edit mode clears
            // their yellow like every other field.
            if (_contestRstRcvdBox != null) _contestRstRcvdBox.Background = backgroundColor;
            foreach (var b in _contestRxBoxes) b.Background = backgroundColor;
            // Sukkot's Holyland Square box sits in the same row but is kept out of _contestRxBoxes (it
            // is not the exchange), so it was missed here and stayed yellow after the edit ended.
            foreach (var b in _contestCommentBoxes) b.Background = backgroundColor;
        }
        
        private bool Validate()
        {
            bool allOK = true;
            // THE DX CALLSIGN IS NEVER FRAMED IN RED. It used to be, and the frame stayed there: it
            // was painted when Add was pressed on an empty box and taken off only by the NEXT Add, so
            // a form cleared and sitting empty went on wearing a warning about something the operator
            // had already dealt with. The station callsign wears red while it is empty because that
            // one is a setting - it should never be empty; the DX callsign is empty at the start of
            // every single contact, which is not a fault and must not look like one.
            //
            // SAID PLAINLY INSTEAD, at the moment it matters. Add used to refuse in silence and leave
            // the red frame to explain itself.
            if (string.IsNullOrWhiteSpace(TB_DXCallsign.Text))
            {
                allOK = false;
                HolyMessageBox.ShowWarning("Type the DX callsign before pressing Add.", "Add QSO", this);
                try { TB_DXCallsign.Focus(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            
            if (Properties.Settings.Default.validation_enabled)
            {
                //if (string.IsNullOrWhiteSpace(TB_Exchange.Text))
                //{
                //    allOK = false;
                //    TB_Exchange.BorderBrush = System.Windows.Media.Brushes.Red;
                //}
                //else
                //{
                //    TB_Exchange.BorderBrush = System.Windows.Media.Brushes.Gray;
                //}

                //if (!(TB_DXCallsign.Text.StartsWith("4X") || TB_DXCallsign.Text.StartsWith("4Z")))
                //{
                //    int n;
                //    if (!string.IsNullOrWhiteSpace(TB_Exchange.Text) && int.TryParse(TB_Exchange.Text, out n))
                //    {
                //        TB_Exchange.BorderBrush = System.Windows.Media.Brushes.Gray;
                //    }
                //    else
                //    {
                //        allOK = false;
                //        TB_Exchange.BorderBrush = System.Windows.Media.Brushes.Red;
                //    }
                //}


                // The frequency/band check is no longer here. Whether a QSO must sit on a real amateur band
                // is its own opt-in setting ("Validate for HAM frequency"), enforced as a soft warning in
                // ConfirmHamFrequencyBeforeSave on Add (F1) — independent of this general validation flag.
                // Still refresh the status so the frequency box keeps the right border colour (red = CAT
                // off/offline or Manual, which UpdateStatus owns and re-applies).
                UpdateStatus();

                // The red frame is not painted here any more. This ran only on a save attempt, and only
                // with validation switched on, and it wrote the colour as a LOCAL value - so the box
                // was left wearing a plain grey that no longer matched the theme, and nothing could
                // change it back. The style on the box (see the XAML) reddens it the moment it is
                // empty, whatever else is going on. All that is left to do here is fail the check.
                if (string.IsNullOrWhiteSpace(TB_MyCallsign.Text))
                {
                    allOK = false;
                }

                //if (TB_MyCallsign.Text.StartsWith("4X") || TB_MyCallsign.Text.StartsWith("4Z"))
                //{
                //    if (string.IsNullOrWhiteSpace(TB_MyHolyland.Text))// || !HolyLogParser.validSquares.Contains(TB_MyHolyland.Text))
                //    {
                //        allOK = false;
                //        TB_MyHolyland.BorderBrush = System.Windows.Media.Brushes.Red;
                //    }
                //    else
                //    {
                //        TB_MyHolyland.BorderBrush = System.Windows.Media.Brushes.Gray;
                //    }
                //}

                if (string.IsNullOrWhiteSpace(TB_RSTRcvd.Text))
                {
                    allOK = false;
                    TB_RSTRcvd.BorderBrush = System.Windows.Media.Brushes.Red;
                }
                else
                {
                    TB_RSTRcvd.BorderBrush = System.Windows.Media.Brushes.Gray;
                }

                if (string.IsNullOrWhiteSpace(TB_RSTSent.Text))
                {
                    allOK = false;
                    TB_RSTSent.BorderBrush = System.Windows.Media.Brushes.Red;
                }
                else
                {
                    TB_RSTSent.BorderBrush = System.Windows.Media.Brushes.Gray;
                }

                if (string.IsNullOrWhiteSpace(TP_Date.Text))
                {
                    allOK = false;
                    TP_Date.BorderBrush = System.Windows.Media.Brushes.Red;
                }
                else
                {
                    TP_Date.BorderBrush = System.Windows.Media.Brushes.Gray;
                }
                if (string.IsNullOrWhiteSpace(TP_Time.Text))
                {
                    allOK = false;
                    TP_Time.BorderBrush = System.Windows.Media.Brushes.Red;
                }
                else
                {
                    TP_Time.BorderBrush = System.Windows.Media.Brushes.Gray;
                }
            }
            return allOK;
        }

        private void ClearMatrix()
        {
            MatrixC.ClearMatrix();

            if (matrix != null)
                matrix.ClearMatrix();
        }

        // ---- Time: Manual / Auto -----------------------------------------------------------------

        // Guard, like _settingFreqModeRadios: ignore the clicks we raise ourselves.
        private bool _settingTimeModeRadios = false;

        // Clicking "Manual" or "Auto" in the status bar's Time box. Manual holds the QSO's date and time
        // exactly where the operator put them, so a contact that happened earlier can be logged with its
        // real time; Auto lets them follow the UTC clock. The frequency is not this switch's business -
        // that is the box next door.
        private void TimeMode_Click(object sender, RoutedEventArgs e)
        {
            if (_settingTimeModeRadios) return;

            SetTimeManual(sender == RB_TimeManual);
        }

        // The lock / pencil icon under the Date and Time labels: a click flips Auto <-> Manual.
        private void TimeLockIcon_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            SetTimeManual(!Properties.Settings.Default.isTimeManual);
            e.Handled = true;
        }

        private void SetTimeManual(bool wantManual)
        {
            if (wantManual == Properties.Settings.Default.isTimeManual)
            {
                // Already in that state; the click may still have moved the fill, so put it back.
                UpdateTimeModeRadios();
                return;
            }

            Properties.Settings.Default.isTimeManual = wantManual;
            UpdateTimeModeRadios();

            // Back to Auto: catch the clock up at once rather than waiting for the next tick, so the
            // click is visibly doing something. Never over a QSO being edited - its own time stands.
            if (!wantManual && state == State.New)
            {
                TP_Date.Value = DateTime.UtcNow;
                TP_Time.Value = DateTime.UtcNow;
            }
        }

        // Puts the Time toggle back to Auto and catches the clock up. Called when CAT takes the frequency
        // back over; does nothing if the clock is already running, so it costs nothing to call.
        private void ForceTimeAuto()
        {
            if (!Properties.Settings.Default.isTimeManual) return;

            Properties.Settings.Default.isTimeManual = false;
            UpdateTimeModeRadios();

            // Never over a QSO being edited - its own date and time stand.
            if (state == State.New)
            {
                TP_Date.Value = DateTime.UtcNow;
                TP_Time.Value = DateTime.UtcNow;
            }
        }

        // Shows which half of the Time toggle is live, driven from the setting so it follows the state
        // however it was changed. Bold on Manual for the same reason the frequency pill bolds its Manual:
        // the half that is holding something still is the one worth spotting.
        private void UpdateTimeModeRadios()
        {
            if (RB_TimeManual == null || RB_TimeAuto == null) return;

            bool manual = Properties.Settings.Default.isTimeManual;
            _settingTimeModeRadios = true;
            try
            {
                RB_TimeManual.IsChecked = manual;
                RB_TimeAuto.IsChecked = !manual;
                RB_TimeManual.FontWeight = manual ? FontWeights.Bold : FontWeights.Normal;
            }
            finally { _settingTimeModeRadios = false; }

            // The icon under the Date and Time labels, made like the menu-bar lock (his wish,
            // 2026-12-17): closed lock on light blue while the clock holds them (Auto), a pencil on
            // light red while the operator sets them (Manual). Same colours as setLockBtnState.
            string tip = manual
                ? "Manual: you set the date and time.\nClick to follow the UTC clock again."
                : "Auto: the date and time follow the UTC clock.\nClick to set them yourself.";
            var bg = manual ? TimeManualBg : TimeAutoBg;
            foreach (var set in new[] { (IC_DateLock, IC_DateLockImg, IC_DatePencil), (IC_TimeLock, IC_TimeLockImg, IC_TimePencil) })
            {
                if (set.Item1 == null || set.Item2 == null || set.Item3 == null) continue;
                set.Item2.Visibility = manual ? Visibility.Collapsed : Visibility.Visible;
                set.Item3.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
                set.Item1.Background = bg;
                set.Item1.ToolTip = tip;
            }
            PaintDateTimeBoxes();
        }

        // Light red = Manual (you can type), light blue = Auto (held to the UTC clock): the menu-bar
        // lock's own two colours.
        private static readonly SolidColorBrush TimeManualBg = new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0xB0));
        private static readonly SolidColorBrush TimeAutoBg = new SolidColorBrush(Color.FromRgb(0x64, 0xB5, 0xF6));

        // The Date and Time boxes wear the same colour as the icon under their labels (his wish,
        // 2026-12-17) - except while a QSO is being edited, when they are part of the edit and take
        // the edit-mode yellow like every other box of it. Black text on the light red/blue so it reads
        // in the dark themes too; the theme's own text colour otherwise.
        private void PaintDateTimeBoxes()
        {
            if (TP_Date == null || TP_Time == null) return;
            bool editing = state == State.Edit;
            Brush bg = editing
                ? ThemeManager.Brush("EditFieldBg")
                : (Properties.Settings.Default.isTimeManual ? TimeManualBg : TimeAutoBg);
            // LOCKED MEANS LOCKED (his rule, 2026-12-17): in Auto the clock owns the date and time, so
            // the boxes take no typing, no arrows and no wheel. Manual, or editing a saved QSO, opens them.
            bool locked = !editing && !Properties.Settings.Default.isTimeManual;
            foreach (var box in new[] { TP_Date, TP_Time })
            {
                box.IsReadOnly = locked;
                box.AllowSpin = !locked;
                box.Background = bg;
                if (editing) box.SetResourceReference(Control.ForegroundProperty, "TextBrush");   // follows the theme
                else box.Foreground = Brushes.Black;
            }
        }

        // The cty.dat continent ("NA","AS",…) for a callsign, used to pick asymmetric exchange variants.
        private string ContinentOf(string call)
        {
            if (rem == null || string.IsNullOrWhiteSpace(call)) return null;
            var d = CountryLookup.Shared.Resolve(call.Trim());
            return d != null ? d.Continent : null;
        }

        private static bool IsRstField(string f) =>
            string.Equals(f, "RST", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(f, "RS", StringComparison.OrdinalIgnoreCase);

        // The value your station sends for a given exchange field: the operator's override for the
        // current contest if set, otherwise the auto value (cty.dat zone / serial counter / my square).
        // THE OPERATOR'S OWN ENTITY AND ZONES, by the same rules as every other callsign in the program -
        // our own rules first (KG4, Russian calls), then the two country files. This used to ask cty.dat
        // alone, so an RA9 station signing /4 sent the zone of its home call.
        //
        // Club Log carries no ITU zone, so where the answer has none and cty.dat names the SAME entity,
        // cty.dat's zone is used; a zone from another entity would be worse than none.
        internal DXCC MyStationEntity(string myCall)
        {
            string call = (myCall ?? string.Empty).Trim();
            if (call.Length == 0) return null;
            DXCC d = null;
            try { d = CountryLookup.Shared.Resolve(call); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            DXCC raw = null;
            try { raw = rem != null ? rem.GetDXCC(call) : null; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            if (d == null) return raw;
            if (raw != null && string.Equals(raw.Entity, d.Entity, StringComparison.OrdinalIgnoreCase))
            {
                if (d.CqZone <= 0) d.CqZone = raw.CqZone;
                if (d.ItuZone <= 0) d.ItuZone = raw.ItuZone;
            }
            return d;
        }

        private string GetSendFieldValue(string field, string myCall)
        {
            string zoneOverride = (Properties.Settings.Default.ContestMyZoneOverride ?? string.Empty).Trim();
            switch ((field ?? string.Empty).ToUpperInvariant())
            {
                case "CQ_ZONE":
                {
                    if (zoneOverride.Length > 0) return zoneOverride;
                    var d = MyStationEntity(myCall);
                    return d != null && d.CqZone > 0 ? d.CqZone.ToString() : string.Empty;
                }
                case "ITU_ZONE":
                {
                    if (zoneOverride.Length > 0) return zoneOverride;
                    var d = MyStationEntity(myCall);
                    return d != null && d.ItuZone > 0 ? d.ItuZone.ToString() : string.Empty;
                }
                case "SERIAL":
                    return Properties.Settings.Default.ContestNextSerial.ToString("000");
                case "HOLYLAND_AREA":
                    return Properties.Settings.Default.my_square ?? string.Empty;
                default:
                    // Anything else (NAME, STATE, SECTION, CHECK, GRID, …) has no automatic source, so
                    // we reuse whatever the operator last typed for that field (remembered across the
                    // contest and restarts).
                    return GetRememberedSendValue((field ?? string.Empty).ToUpperInvariant());
            }
        }

        // A small remembered store of operator-typed send values keyed by field name, persisted as a
        // simple "FIELD=value" line list in settings so fields like NAME / STATE survive restarts.
        private static Dictionary<string, string> LoadRememberedSendValues()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string raw = Properties.Settings.Default.ContestSendValues ?? string.Empty;
            foreach (string line in raw.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = line.IndexOf('=');
                if (eq > 0) map[line.Substring(0, eq)] = line.Substring(eq + 1);
            }
            return map;
        }

        private static string GetRememberedSendValue(string fieldKey)
        {
            return LoadRememberedSendValues().TryGetValue(fieldKey, out string v) ? v : string.Empty;
        }

        private static void SetRememberedSendValue(string fieldKey, string value)
        {
            var map = LoadRememberedSendValues();
            map[fieldKey] = value;
            Properties.Settings.Default.ContestSendValues =
                string.Join("\n", map.Select(kv => kv.Key + "=" + kv.Value));
            Properties.Settings.Default.Save();
        }

        // Persists an operator edit to an auto-filled send box so it sticks for the rest of the contest
        // and across restarts. A serial keeps counting from the entered number; a zone overrides cty.dat.
        private void SaveSendFieldEdit(string fieldKey, string text)
        {
            string t = (text ?? string.Empty).Trim();
            switch (fieldKey)
            {
                case "SERIAL":
                    if (int.TryParse(t, out int n) && n > 0)
                    {
                        Properties.Settings.Default.ContestNextSerial = n;
                        Properties.Settings.Default.Save();
                    }
                    break;
                case "CQ_ZONE":
                case "ITU_ZONE":
                    Properties.Settings.Default.ContestMyZoneOverride = t;
                    Properties.Settings.Default.Save();
                    break;
                case "HOLYLAND_AREA":
                    Properties.Settings.Default.my_square = t;
                    Properties.Settings.Default.Save();
                    break;
                default:
                    SetRememberedSendValue(fieldKey, t);
                    break;
            }
        }

        // Sets a contest exchange label to "line1" alone, or "line1 / line2" (line2 bold) when twoLine.
        private static void SetExchangeLabel(TextBlock tb, string line1, string line2, bool twoLine)
        {
            if (tb == null) return;
            tb.Inlines.Clear();
            tb.Inlines.Add(new System.Windows.Documents.Run(line1) { FontWeight = FontWeights.Bold });
            if (twoLine)
            {
                tb.Inlines.Add(new System.Windows.Documents.LineBreak());
                tb.Inlines.Add(new System.Windows.Documents.Run(line2));
            }
        }

        // Original Margin.Top of each Grid.Row=1 control, captured once so layout toggles are exact.
        private Dictionary<FrameworkElement, double> _rowOrigTop;

        // How far each control moves in contest mode, by its normal Y band. Space is reclaimed from
        // BOTH ends — the top two rows nudge up, the lower rows slide down toward the X-icons — so the
        // Exchange row gets enough height to keep the label above the box without crowding.
        //
        // EVERY NUMBER HERE WAS RE-DERIVED when the normal-mode rows were re-pitched to an even 10px
        // gap (tops 11, 49, 87, 125, 163, 201, and the activity row at 239). The contest layout itself
        // did not change by one pixel: each shift grew by exactly as much as its row moved up, so
        // baseTop + shift still lands where it always did. The rows moved up by 0, 7, 14, 20, 26 and 30
        // pixels from the top down, which is where the odd-looking constants below come from.
        //
        // The activity row is not in this table at all: contest mode hides it (see SetActivityRowVisible).
        private double RowShift(FrameworkElement fe, double baseTop)
        {
            if (fe == MainFormBackgroundRect) return 0;     // page background never moves
            if (fe == FormFrame) return 0;                  // blue entry-form frame is fixed; must not shift
            if (fe == ContestExchangeFrame) return 0;       // frame is positioned for contest mode already
            if (fe == ActivityRow) return 0;                // hidden in contest mode; nothing to place

            // Duplicate/Legal banner: follows the DX Callsign box down so it keeps touching the box's
            // LOWER rim in contest mode, as in normal mode. L_LegalFrame is named explicitly because it
            // is the element that carries the margin (L_Legal is the TextBlock inside it), and it now
            // sits 5px above the DX Callsign row's band, so the band default would place it wrongly.
            if (fe == L_Duplicate || fe == L_Legal || fe == L_LegalFrame) return 45;

            if (fe.Margin.Left >= 670) return 0;            // right-hand map area never moves

            // THE FOUR MACRO BUTTONS AND SPOT STAY PUT (his request, 2026-12-03). The "top row up 5" below put
            // the frame at -1 in contest mode and cut its top line off; he wants them where they are in both
            // modes. Spot under them stays too, so the 1 px between them stays. Band and Mode still go up 3 with
            // their row (they must clear the contest score frame at 73), so in contest they meet the frame's
            // bottom edge with no gap.
            if (fe == PlayCommandsBorder || fe == Btn_Spot) return 0;

            if (fe == ContestSendBand) return -9;           // "You send" band sits in the freed top strip (~y73)
            if (fe == ContestScoreFrame) return -9;         // Score frame: beside the band, same height
            if (fe == ContestTxPanel) return -7;            // send cells (RST S + send field) centered in the band
            // Received cells: 41, not the 40 its row would give, so the 44px cell clears the frame's
            // 1px border by 1px at the top and 1px at the bottom (frame y161..209, inside 162..208).
            if (fe == ContestRxPanel) return 41;
            if (fe == L_SendLabel) return -2;               // "Exchange/send" 2-line label, centered in the band
            if (fe == ContestDividerLine) return 45;        // divider + DX Callsign row

            // "Exchange/received" 2-line label, centered in the frame. 46 = the old 38 + the 8px the
            // label was raised in normal mode (130 -> 122) for its "(received)" second line, so the
            // contest position (y168) did not move.
            if (fe == L_ExchangeLabel) return 46;

            // The received exchange box gets a label above it, which lowers it. Drop the RST
            // labels+boxes and the Add(F1) button to that same line so the Exchange row aligns.
            if (fe == TB_RSTSent || fe == TB_RSTRcvd || fe == L_RstSLabel || fe == L_RstRLabel
                || fe == TB_QTH || fe == L_QTHLabel
                || fe == SMeter || fe == AddBtn) return 52;

            if (baseTop < 40) return -5;                    // top row (Station / My Locator / Square) up
            if (baseTop < 70) return -3;                    // Operator / Freq / Band / Mode row up
            if (baseTop < 120) return 40;                   // DX Callsign row down
            if (baseTop < 155) return 40;                   // Exchange row content (boxes) down
            if (baseTop < 185) return 49;                   // Name / Country / State row down
            if (baseTop < 230) return 47;                   // DX Locator / ITU / CQ / Comment row down
            return 0;                                       // activity row, X icons + log table — fixed
        }

        // A '?' IS A SEARCH, NOT A CALLSIGN, so a new QSO is never logged with one (his decision,
        // 2026-12-19). QRZ has not been asked about the station either while the '?' is there. Every
        // road to Add passes here. An old QSO being edited is let through to the softer question below:
        // a paper log may really hold a call nobody could read, and its other fields must stay editable.
        private bool CallsignHasNoQuestionMark()
        {
            if (state != State.New) return true;
            int at = (TB_DXCallsign.Text ?? string.Empty).IndexOf('?');
            if (at < 0) return true;

            HolyMessageBox.ShowWarning("The DX callsign still has a ? in it." + Environment.NewLine + Environment.NewLine
                + "Put the full callsign in, then log the QSO.", "Add QSO", this);

            // The '?' itself is selected, so the missing letter can be typed straight over it.
            TB_DXCallsign.Focus();
            at = (TB_DXCallsign.Text ?? string.Empty).IndexOf('?');
            if (at >= 0) TB_DXCallsign.Select(at, 1);
            return false;
        }

        // Soft callsign guard on Add (F1). Returns true to let the save proceed, false to stop it.
        //
        // The two questions the Log Fixer asks of a callsign already in the log, asked before the QSO
        // goes in: are the characters ones a callsign can hold, and is there a letter and a digit in it.
        // A word typed into the callsign box passes the first and fails the second - that is how a name
        // or a note left in the box gets caught before it becomes a QSO.
        //
        // IT ONLY WARNS. He may be in a pile-up, know the call is not right, and have no second to spare
        // for it - so "Log it anyway" saves exactly what he typed, and the Log Fixer will put the same
        // QSO in front of him when he has the time. Refusing the save would cost him the contact.
        private bool ConfirmCallsignBeforeSave()
        {
            string call = (TB_DXCallsign.Text ?? string.Empty).Trim();
            if (call.Length == 0) return true;                  // Validate() already refused an empty box

            if (CallsignIdentity.HasOnlyCallsignCharacters(call)
                && CallsignIdentity.HasCallsignShape(call)) return true;

            // WHAT HE TYPED, IN BOLD, AND NOTHING ELSE. The message does not explain what a callsign
            // looks like: he has been licensed for years and knows better than the program does. The
            // one thing he needs to see is the text now sitting in the box.
            bool logItAnyway = HolyMessageBox.ShowConfirm(
                "**\"" + call + "\"** does not look like a callsign." + Environment.NewLine + Environment.NewLine
                + "Log the QSO with it as typed anyway?",
                "Check the callsign", HolyMsgType.Warning, this, 0, "Log it anyway", "Let me fix it");

            // He chose to fix it: put the caret back in the callsign box with the text selected, so the
            // right call can be typed straight over it.
            if (!logItAnyway)
            {
                TB_DXCallsign.Focus();
                TB_DXCallsign.SelectAll();
            }
            return logItAnyway;
        }

        // THE SAME CONTACT TWICE, MINUTES APART.
        //
        // 4X4ZP reported it on 2026-09-23: he logged a station, then spotted it, and a second line for
        // the same station appeared in his log as if he had worked it again. Nothing in the spotting
        // code writes a QSO - a contact can only be created by Add or by a UDP port - so something ran
        // Add a second time over a form that still held the whole contact. Which road it took is now in
        // the log (see _addRequestedBy); this is the question that stops the line appearing at all.
        //
        // The test is the same station, the same band and the same mode within ten minutes OF EACH
        // OTHER - the QSO times, not the clock, so a man typing an old paper log in the evening is
        // never asked. Ten minutes because working one station twice on one band in one mode inside
        // ten minutes is not something that happens; and in a contest it would not count anyway.
        //
        // IT ONLY ASKS. There is one honest reason to go ahead - a second genuine contact that really
        // was made - and the operator is the only one who can know.
        private bool ConfirmNotJustLoggedBeforeSave()
        {
            if (state != State.New) return true;        // editing a QSO is not adding one

            string call = (TB_DXCallsign.Text ?? string.Empty).Trim();
            if (call.Length == 0) return true;

            string band = BandForLog();
            string mode = CB_Mode.Text;
            DateTime when;
            if (!QsoText.TryQsoMoment(
                    TP_Date.Value.HasValue ? TP_Date.Value.Value : DateTime.MinValue,
                    TP_Time.Value.HasValue ? TP_Time.Value.Value : DateTime.MinValue,
                    out when)) return true;

            QSO already = null;
            try
            {
                foreach (QSO q in Qsos)
                {
                    if (q == null) continue;
                    if (!CallsignIdentity.Same(q.DXCall, call)) continue;
                    if (!string.Equals((q.Band ?? string.Empty).Trim(), (band ?? string.Empty).Trim(),
                                       StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.Equals((q.Mode ?? string.Empty).Trim(), (mode ?? string.Empty).Trim(),
                                       StringComparison.OrdinalIgnoreCase)) continue;

                    DateTime its;
                    if (!QsoText.TryQsoMoment(q.Date, q.Time, out its)) continue;
                    if (Math.Abs((when - its).TotalMinutes) > 10) continue;

                    already = q;
                    break;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return true; }

            if (already == null) return true;

            int minutes = (int)Math.Round(Math.Abs((when - QsoText.QsoMomentOrDefault(already, when)).TotalMinutes));
            string howLongAgo = minutes <= 0 ? "a moment ago" : minutes + (minutes == 1 ? " minute ago" : " minutes ago");

            Log.Warn("Add: " + call + " is already in the log on " + band + " " + mode + " ("
                     + (already.Date ?? "?") + " " + (already.Time ?? "?") + ") - asking before logging it again.");

            return HolyMessageBox.ShowConfirm(
                "**" + call.ToUpperInvariant() + "** is already in this log on **" + band + " " + mode
                + "**, " + howLongAgo + "." + Environment.NewLine + Environment.NewLine
                + "Log this contact as well?",
                "Already in the log", HolyMsgType.Warning, this, 0, "Log it as well", "Do not log it");
        }

        // Soft HAM-frequency guard on Add (F1). Returns true to let the save proceed, false to stop it.
        // Does nothing unless "Validate for HAM frequency" (Options > General) is ticked; a real amateur
        // band always passes. Otherwise it warns — Yes saves anyway, No stops, and the "here" link stops
        // and opens the setting so the check can be switched off. Deliberately mode-agnostic: it fires in
        // Manual and in CAT alike, because an out-of-band frequency is wrong however it got there.
        private bool ConfirmHamFrequencyBeforeSave()
        {
            if (!Properties.Settings.Default.ValidateHamFrequency) return true;

            // Already asked in the frequency box, and he chose to keep it.
            if (FreqNoCatShowing && _noCatKeptOutOfBandHz > 0 && StoredFrequencyHz == _noCatKeptOutOfBandHz)
                return true;

            string band = FrequencyIsEmpty
                ? string.Empty
                : HolyLogParser.convertMhzToBand(TB_Frequency.Text);
            if (!string.IsNullOrWhiteSpace(band)) return true;   // a real amateur band -> nothing to warn

            var dlg = new HamFreqWarningWindow(FrequencyInKhzText()) { Owner = this };
            dlg.ShowDialog();

            if (dlg.OpenSettingsRequested)
            {
                OpenOptionsOnHamFreqValidation();
                return false;   // don't save; the operator went to change the setting
            }
            return dlg.SaveAnyway;
        }

        // The entered frequency, in kHz, for the warning: the stored value (MHz) x1000. The no-CAT box
        // reads MHz.kHz.Hz since 2026-12-05 and is settled before this runs (FreqNoCatReadyForAdd), so
        // the stored value is what the box shows.
        private string FrequencyInKhzText()
        {
            string raw = (TB_Frequency.Text ?? string.Empty).Trim();
            if (raw.Length == 0) return string.Empty;
            if (!double.TryParse(raw, System.Globalization.NumberStyles.Float,
                                 System.Globalization.CultureInfo.InvariantCulture, out double mhz))
                return raw;
            return (mhz * 1000.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
