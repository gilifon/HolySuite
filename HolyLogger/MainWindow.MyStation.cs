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
    // My callsign, operator, Holyland square and locator.
    public partial class MainWindow
    {
        private void TB_MyCallsign_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (TB_MyLocator == null || TB_MyCallsign == null) return;
            RefreshSpottedMyCall();   // the Spotted feeds look for this callsign
            // While the DX box is locked ("Select Log"), re-check on every keystroke so typing the
            // log's callsign back unlocks immediately — LostFocus alone is unreliable (clicking a
            // non-focusable element never fires it).
            if (_callsignLocked) RefreshCallsignLockState();
            RestartHeartbeatTimer();
            //TB_MyLocator.Text = rem.GetDXCC(TB_MyCallsign.Text).Locator;
            if (signboard != null)
            {
                signboard.signboardData.Callsign = TB_MyCallsign.Text;
            }
            if (TB_MyHolyland == null) return;
            UpdateMatrix();
            RefreshClusterMyCallsignHighlight();
        }

        // Remembers the callsign when editing begins, so LostFocus can tell whether it actually
        // changed (and avoid firing on a programmatic Text update, which never moves focus).
        private string _callsignOnFocus;

        private void TB_MyCallsign_GotFocus(object sender, RoutedEventArgs e)
        {
            _callsignOnFocus = TB_MyCallsign.Text?.Trim();
        }

        private void TB_MyCallsign_LostFocus(object sender, RoutedEventArgs e)
        {
            // Not inside CommitStationCallsignEdit: that one only runs when the callsign was actually
            // changed, while an empty My Locator is worth filling on every leave of the box - e.g. the
            // callsign was already set up long ago and the locator was cleared to be re-fetched.
            FillMyLocatorFromQrz(TB_MyCallsign.Text);

            CommitStationCallsignEdit();
        }

        // Same as the callsign: write the operator into the active profile so a restart keeps it.
        private void TB_Operator_LostFocus(object sender, RoutedEventArgs e)
        {
            Properties.Settings.Default.Operator = TB_Operator.Text?.Trim() ?? string.Empty;
            ProfileManager.SaveOneIntoActive("Operator");
        }

        // Runs the station-callsign change guard on a committed edit. Called on focus leave AND from
        // the lock button: locking approves whatever is typed, and the lock is a plain image whose
        // click never moves keyboard focus, so LostFocus alone would let a mismatched callsign be
        // locked in without ever being checked against the active log's identity.
        private void CommitStationCallsignEdit()
        {
            string now = TB_MyCallsign.Text?.Trim();
            if (string.IsNullOrEmpty(now)) return;
            if (string.Equals(now, _callsignOnFocus, StringComparison.OrdinalIgnoreCase)) return;
            _callsignOnFocus = now;

            // Changing the station callsign so it no longer matches the active log's identity would put
            // two different station callsigns in one log. Don't allow it: lock the box ("Select Log")
            // and send the user to the Log Manager to open or create a log for this callsign. (The
            // operator may vary within one log -- multi-op -- so only the callsign is enforced.)
            if (HandleStationCallsignChange(now)) return;   // mismatch handled -> skip the services alert

            // Keep it through a restart: startup reloads the profile, and a Windows shutdown skips
            // the "save into the profile?" question on close.
            Properties.Settings.Default.my_callsign = now;
            ProfileManager.SaveOneIntoActive("my_callsign");

            // The callsign agrees with the active log again (e.g. a mismatch was typed and then
            // reverted) -> clear a leftover "Select Log" lock.
            RefreshCallsignLockState();

            ShowStationCallsignServicesAlert(now);
        }

        // Fills My Locator from the station callsign's own QRZ.com record, and only while the box is
        // still empty. This is for setting HolyLogger up: type My Callsign, and the grid square you
        // published on QRZ is put in for you instead of being looked up by hand. A locator that is
        // already there is never touched - what the operator typed always wins - and the box stays
        // editable, so it can be corrected at any time. Silent by design: with no QRZ login (Options
        // > QRZ Service) and with no network, the box is simply left empty, exactly as before.
        private async void FillMyLocatorFromQrz(string myCall)
        {
            if (TB_MyLocator == null || TB_MyCallsign == null) return;
            if (!string.IsNullOrWhiteSpace(TB_MyLocator.Text)) return;
            if (string.IsNullOrWhiteSpace(myCall) || myCall.Trim().Length < 3) return;
            if (!isNetworkAvailable) return;

            myCall = myCall.Trim();

            try
            {
                if (string.IsNullOrWhiteSpace(SessionKey))
                    _SessionKey = await Helper.LoginToQRZAsync();
                if (string.IsNullOrWhiteSpace(SessionKey)) return;

                // Started on a background thread for the same reason as the DX-callsign lookup: on
                // .NET Framework the proxy is resolved on the thread that STARTS the request, and
                // with "automatically detect proxy settings" on that can stall the UI thread.
                // Away from home himself (EA6/4X1ABC): only a page of that very callsign - see IsAway.
                string bareCall = IsAway(myCall) ? myCall : Services.getBareCallsign(myCall);
                var response = await Task.Run(() => _sharedHttpClient.GetAsync(
                    "https://xmldata.qrz.com/xml/current/?s=" + SessionKey + ";callsign=" + bareCall));
                string body = await response.Content.ReadAsStringAsync();

                XDocument xDoc = XDocument.Parse(body);
                XNamespace ns = xDoc.Root.GetDefaultNamespace();
                XElement gridEl = xDoc.Root.Descendants(ns + "grid").FirstOrDefault();
                if (gridEl == null || string.IsNullOrWhiteSpace(gridEl.Value)) return;

                // Same shape check the My Locator box itself applies (MaidenheadLocator.Legal), so a
                // malformed QRZ grid is dropped rather than written into a field that would then
                // fail its own validation the next time focus leaves it.
                string grid = GridWhereItIs(myCall, (string)xDoc.Root.Descendants(ns + "call").FirstOrDefault(), gridEl.Value.Trim().ToUpperInvariant());
                if (!MaidenheadLocator.IsValidLocator(grid)) return;

                // The operator may have typed a locator, or changed the callsign again, while the
                // lookup was in flight. Either way, leave what is on screen alone.
                if (!string.IsNullOrWhiteSpace(TB_MyLocator.Text)) return;
                if (!string.Equals((TB_MyCallsign.Text ?? string.Empty).Trim(), myCall, StringComparison.OrdinalIgnoreCase)) return;

                TB_MyLocator.Text = grid;

                // The box writes back to its setting on LostFocus, and this set never moves focus, so
                // push it to the setting by hand - otherwise the locator is gone on the next start.
                var binding = TB_MyLocator.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty);
                if (binding != null) binding.UpdateSource();
                try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }
            catch (System.Exception swallowed)
            {
                Log.Swallow(swallowed);   // no grid from QRZ -> the box just stays empty
            }
        }

        // ── Station-callsign ↔ active-log identity guard ──────────────────────────────────────────
        // A log holds QSOs for exactly one station callsign (its permanent identity). The callsign box
        // must therefore always agree with the active log's identity. Changing it to something else is
        // treated as "I want to operate as a different call" and routes the user to the Log Manager to
        // open/create a log for that call, rather than silently mixing callsigns in the current log.

        private bool _callsignLocked;
        private string _pendingStationCallsign;   // the callsign typed while the box is locked

        // Handles a deliberate change of the station callsign. Returns true (and locks the DX box) when
        // the new callsign has no log set for it (differs from the active log's identity); false when
        // there's nothing to enforce. The station callsign box itself stays editable throughout.
        private bool HandleStationCallsignChange(string now)
        {
            if (dal == null || state != State.New) return false;   // only guard while logging new QSOs

            // Nothing open: there is nowhere for a QSO to go, whatever callsign is typed. Say so and
            // offer the Log Manager, where he can open a log for this call or create one.
            if (!dal.HasActiveLog)
            {
                SetCallsignLocked(true, null, "No log");
                bool openManager = HolyMessageBox.ShowConfirm(
                    "No log is open, so there is nowhere to put a QSO made as \"" + now + "\".\n\n" +
                    "Every QSO belongs to a log, and a log is for a station callsign. Open a log for " +
                    now + " or create one — the new log takes " + now + " as its callsign.\n\n" +
                    "Open the Log Manager now?",
                    "No log open", HolyMsgType.Warning, this);
                if (openManager) OpenLogManager(now);
                RefreshCallsignLockState();
                return true;
            }

            string idCall = ActiveLogIdentityCallsign();
            if (idCall.Length == 0) return false;                      // log has no callsign yet -> this becomes it
            // The log's current callsign, or one it already holds QSOs under (a call he used years ago
            // and still has contacts from). Either way this log is the right place - say nothing.
            if (ActiveLogAcceptsCallsign(now)) return false;

            SetCallsignLocked(true, now);   // block DX entry until a log for this callsign is set
            // Two ways out, and both are here in the window: put this callsign into the log he is
            // already in, or go and find/create a log for it. Cancelling is closing the Log Manager
            // without choosing - the box simply stays locked until the question is answered.
            bool dismissed;
            bool addHere = HolyMessageBox.ShowConfirm(
                "The log you have open is for \"" + idCall + "\", and it has no QSOs made as \"" + now + "\".\n\n" +
                "If " + now + " is your callsign now, add it to this log — the log keeps everything it " +
                "already holds and " + now + " becomes the callsign it is for. If " + now + " belongs " +
                "somewhere else, choose or create a log for it instead.",
                "Which log is " + now + " logging into?", HolyMsgType.Warning, this,
                out dismissed,
                yesText: "Add " + now + " to this log", noText: "Choose a log…");

            // CLOSED WITH THE X = NEITHER ANSWER. He is still deciding, or he mistyped the callsign
            // and wants to correct it. Opening the Log Manager on top of that (what "Choose a log"
            // does) takes the keyboard away from the box he was editing and buries the typo behind a
            // second window. So nothing is opened, and the caret goes back to the callsign box. The DX
            // box stays locked meanwhile - the question was not answered, only put off.
            if (dismissed)
            {
                RefreshCallsignLockState();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    TB_MyCallsign.Focus();
                    TB_MyCallsign.CaretIndex = (TB_MyCallsign.Text ?? string.Empty).Length;
                }), System.Windows.Threading.DispatcherPriority.Input);
                return true;
            }

            if (addHere)
            {
                dal.SetCurrentLogCallsign(dal.ActiveLogId, now);
                RefreshActiveLogCallsigns();
                RefreshCopyIndicator();
            }
            else
            {
                OpenLogManager(now);   // filter the list to logs for this callsign
            }

            // Adding it here, or opening/creating a matching log, unlocks; otherwise the DX box stays
            // "Select Log" until the callsign has a log.
            RefreshCallsignLockState();
            return true;
        }

        private void CallsignLockOverlay_MouseDown(object sender, MouseButtonEventArgs e)
        {
            OpenLogManager(_pendingStationCallsign);   // still resolving this callsign -> keep the list filtered
            RefreshCallsignLockState();
        }

        // Opens the Log Manager (same as File -> View Logs). When filterCallsign is given (the callsign-
        // change flow), the list shows only logs for that callsign.
        private void OpenLogManager(string filterCallsign = null, bool contestOnly = false, long selectLogId = 0)
        {
            bool asked = !string.IsNullOrWhiteSpace(filterCallsign);
            string what = contestOnly ? "contest" : "all";
            if (_logManager != null && !asked && selectLogId <= 0 && (string)_logManager.Tag == what)
            {
                if (_logManager.WindowState == WindowState.Minimized) _logManager.WindowState = WindowState.Normal;
                _logManager.Activate();
                return;
            }
            CloseLogManager();

            var win = new ViewLogsWindow(this, dal, filterCallsign, contestOnly, selectLogId) { Owner = this };
            // A callsign that has no log yet is a question that must be settled before the next QSO: that one waits.
            if (asked) { win.ShowDialog(); return; }

            // IT DOES NOT LOCK THIS WINDOW (4Z1TL, 2027-01-01): he saw something in it, wanted to write to us, and the
            // Help menu was locked. One at a time, as the mail window.
            win.Tag = what;
            _logManager = win;
            win.Closed += (s, e) =>
            {
                if (_logManager == win) _logManager = null;
                RefreshCallsignLockState();
            };
            win.Show();
        }

        private ViewLogsWindow _logManager;

        // Two of them would show two lists, and only one would be told of a change.
        private void CloseLogManager()
        {
            if (_logManager != null) _logManager.Close();
        }

        // The active log's permanent identity callsign (empty if it has none / on error).
        private string ActiveLogIdentityCallsign()
        {
            try
            {
                dal.GetLogIdentity(dal.ActiveLogId, out string idCall, out string _);
                return (idCall ?? string.Empty).Trim();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return string.Empty; }
        }

        // Shows/hides the "Select Log" overlay over the DX callsign box and blocks/unblocks typing a DX
        // callsign. The station callsign box stays editable; only starting a QSO is blocked until a log is
        // set for the current station callsign. `pending` = the station callsign with no log yet, used to
        // filter the Log Manager when the overlay is clicked.
        // caption: what the overlay says. "Select Log" for a callsign with no log of its own; "No log"
        // when nothing at all is open, because those are two different things to be told.
        private void SetCallsignLocked(bool locked, string pending, string caption = "Select Log")
        {
            _callsignLocked = locked;
            RefreshSetupFlag(true);   // a log opened, closed or changed, or another callsign
            _pendingStationCallsign = locked ? pending : null;
            if (CallsignLockOverlay != null)
            {
                CallsignLockOverlay.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
                if (CallsignLockText != null) CallsignLockText.Text = caption;
                CallsignLockOverlay.ToolTip = caption == "No log"
                    ? "No log is open, so there is nowhere to put a QSO. Click to open the Log Manager and open or create one."
                    : "No log is set for your current station callsign. Click to open the Log Manager and open or create a log for it before logging QSOs.";
            }
            if (TB_DXCallsign != null)
                TB_DXCallsign.IsReadOnly = locked;
        }

        // Locks the box iff the current callsign differs from the active log's identity callsign - or
        // there is no log open at all, which is the same situation in its purest form: there is nowhere
        // for the QSO to go. Locking the DX callsign box stops a QSO being STARTED, which is far better
        // than letting the operator fill in the whole form and refusing it at the end.
        private void RefreshCallsignLockState()
        {
            if (dal == null || TB_MyCallsign == null) return;
            string boxCall = (TB_MyCallsign.Text ?? string.Empty).Trim();

            if (!dal.HasActiveLog)
            {
                // No filter callsign: with nothing open, the Log Manager must show EVERY log, not only
                // those matching whatever is in the station box - the operator is choosing a log, not
                // resolving a callsign.
                SetCallsignLocked(true, null, "No log");
                return;
            }

            string idCall = ActiveLogIdentityCallsign();
            // Not "is this the log's callsign" but "does this log accept it": a call the log already
            // holds QSOs under is as much at home here as the current one.
            bool mismatch = idCall.Length > 0 && boxCall.Length > 0
                            && !ActiveLogAcceptsCallsign(boxCall);
            SetCallsignLocked(mismatch, boxCall);
        }

        // Keeps the callsign box in step with the active log: switching to a log shows that log's
        // identity callsign. Empty logs (no identity) keep whatever is typed -- it becomes their
        // identity on the first QSO. A stroke variant of the identity (4Z5SL/M for a 4Z5SL log)
        // is the same identity, so it stays as typed. Call after the active log changes.
        private void SyncCallsignToActiveLog()
        {
            if (dal == null || TB_MyCallsign == null) return;
            RefreshActiveLogCallsigns();
            string idCall = ActiveLogIdentityCallsign();
            if (idCall.Length > 0 &&
                !CallsignIdentity.Same(idCall, (TB_MyCallsign.Text ?? string.Empty).Trim()))
            {
                TB_MyCallsign.Text = idCall;    // updates the box + the my_callsign setting
                _callsignOnFocus = idCall;
            }
            RefreshCallsignLockState();
        }

        // For the Log Manager: the active log's callsigns were changed there (another one added, or a
        // different one made current), so the box on the main window has to follow - the two must never
        // disagree about which callsign is being used.
        public void SyncStationCallsignFromActiveLog() => SyncCallsignToActiveLog();

        // ── The active log's callsigns, held in memory ───────────────────────────────────────────────
        // The question "may this log hold a QSO made with this callsign?" is asked on every keystroke
        // while the DX box is locked. Asked of the database each time it would be a walk over the log's
        // QSOs per letter typed, so the answer is kept here and re-read only when it can have changed:
        // the active log changed, or its callsigns were edited.
        private HashSet<string> _activeLogCallsigns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private void RefreshActiveLogCallsigns()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (dal != null && dal.HasActiveLog)
                    foreach (var use in dal.GetCallsignsInLog(dal.ActiveLogId))
                        set.Add(use.Callsign);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            _activeLogCallsigns = set;
        }

        // True when the active log is for this callsign now, or already holds QSOs made with it.
        private bool ActiveLogAcceptsCallsign(string call)
        {
            call = (call ?? string.Empty).Trim();
            if (call.Length == 0) return false;
            return _activeLogCallsigns.Contains(CallsignIdentity.Base(call));
        }

        // Holds a services check that arrived while a dialog was open, until the dialog closes.
        private DispatcherTimer _servicesAlertWait;

        // True while something is on screen that the services alert must not cover: any modal dialog,
        // or an ADIF import still running behind its progress window.
        private bool ServicesAlertMustWait
        {
            get
            {
                if (System.Windows.Interop.ComponentDispatcher.IsThreadModal) return true;
                return AdifHandlerWorker != null && AdifHandlerWorker.IsBusy;
            }
        }

        // When the operator switches to a different Station Callsign, summarise how each upload
        // service will treat QSOs logged under it, so special-event calls aren't silently sent to
        // the wrong place. Only shown when at least one service needs attention.
        private void ShowStationCallsignServicesAlert(string call, bool isStartup = false)
        {
            if (string.IsNullOrWhiteSpace(call) || dal == null) return;
            call = call.Trim();

            // NO LOG, NOTHING TO SAY. With no log open no QSO can be made, so how eQSL and LoTW would
            // treat one is not a question yet. Deleting the last log used to be answered with this
            // window - a report about uploading contacts that cannot be logged at all - which is
            // noise at exactly the moment the operator is being told to go and open a log.
            if (!dal.HasActiveLog) return;

            // NEVER INTERRUPT AN IMPORT, OR A DIALOG THAT IS ALREADY ASKING SOMETHING. This alert is
            // modal and owned by the main window, so it opens ON TOP of whatever else is up - first over
            // the import's "Confirm the identity of this file" window, hiding the very button that
            // continues the import, and then over "Parsing ADIF 36%". Neither is a moment to be told
            // about eQSL: until the file has been read there is nothing to upload anywhere.
            //
            // Two things to wait for. A modal frame is running whenever IsThreadModal is set, whichever
            // dialog owns it, so that covers every question without naming the windows. And the import
            // worker covers the long silent stretch in between, which is not modal at all. The import's
            // own completion message is modal, so the check lands after the operator closes it - which
            // is the first moment the answer actually matters.
            //
            // A timer, not another Dispatcher post: a modal frame goes on pumping the dispatcher, so a
            // re-queued call would come straight back while the dialog is still up and spin.
            // At startup it also waits for What's New, which opens by itself then. Not later: when he changes
            // the callsign himself, he is told at once, whatever he left open.
            if (ServicesAlertMustWait || (isStartup && WhatsNewWindow.IsOpen))
            {
                if (_servicesAlertWait != null) return;   // one deferred check is enough
                string waitingCall = call;
                bool waitingStartup = isStartup;
                _servicesAlertWait = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
                {
                    Interval = TimeSpan.FromMilliseconds(400)
                };
                _servicesAlertWait.Tick += (s, e) =>
                {
                    if (ServicesAlertMustWait || (waitingStartup && WhatsNewWindow.IsOpen)) return;
                    _servicesAlertWait.Stop();
                    _servicesAlertWait = null;
                    ShowStationCallsignServicesAlert(waitingCall, waitingStartup);
                };
                _servicesAlertWait.Start();
                return;
            }

            // Per-service "use this service" master switches (Options pages). A service the user
            // switched off never triggers this alert and is reported as "not in use". With all
            // three off there is nothing to check at all.
            bool useEqsl = Properties.Settings.Default.UseEqslService;
            bool useLotw = Properties.Settings.Default.UseLotwService;
            bool useQrz  = Properties.Settings.Default.UseQrzLogbook;
            bool useClublog = Properties.Settings.Default.UseClublogService;
            if (!useEqsl && !useLotw && !useQrz && !useClublog) return;

            // eQSL — per-callsign accounts table.
            bool eqslHasAccount = false;
            try { eqslHasAccount = dal.IsCallsignInEqslTable(call); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // LoTW — per-callsign TQSL station location.
            string savedPicks = Properties.Settings.Default.LotwCallsignLocations;
            var choice = LotwStationResolver.Resolve(call, savedPicks);
            bool lotwOk = !choice.Ambiguous && !string.IsNullOrWhiteSpace(choice.LocationName);

            // QRZ — one logbook/API key for every callsign.
            bool qrzOn = useQrz && QrzPushEnabled;

            // Club Log — account-level (e-mail + password + the app key), not per-callsign.
            bool clublogConfigured = ClublogService.HasApiKey
                && !string.IsNullOrWhiteSpace(Properties.Settings.Default.ClublogEmail)
                && !string.IsNullOrWhiteSpace(Properties.Settings.Default.ClublogPassword);

            // A disabled service counts as "nothing to warn about". Club Log joins eQSL/LoTW here so a
            // Club-Log-only misconfiguration also opens this window on startup.
            bool registered = (!useEqsl || eqslHasAccount) && (!useLotw || lotwOk) && (!useClublog || clublogConfigured);
            if (isStartup)
            {
                // On startup only interrupt when the callsign is NOT registered for an eQSL/LoTW
                // service that is in use. A fully-registered call opens silently even if QRZ
                // auto-upload is on.
                if (registered) return;
            }
            else
            {
                // A DELIBERATE CHANGE IS JUDGED THE SAME WAY: only interrupt when a service in use
                // cannot handle this callsign. The QRZ single-logbook caveat used to open this window
                // on its own here, so every callsign change was answered by a window whose rows were
                // all green except a standing note about how QRZ works - nothing was set up wrong. It
                // still shows as a row whenever the window opens for a real gap.
                if (registered) return;
            }

            string eqslMsg = !useEqsl
                ? "Not in use — switched off in Options → eQSL Service."
                : eqslHasAccount
                    ? $"Account configured — QSOs will upload under {call}."
                    : $"No eQSL account for {call} — its QSOs will NOT be sent to eQSL.";

            string lotwMsg;
            if (!useLotw)
                lotwMsg = "Not in use — switched off in Options → LoTW Upload.";
            else if (choice.Ambiguous)
                lotwMsg = $"{call} has several TQSL locations — pick one in Options → LoTW Upload.";
            else if (!string.IsNullOrWhiteSpace(choice.LocationName))
                lotwMsg = $"Will sign with TQSL location: \"{choice.LocationName}\".";
            else
                lotwMsg = $"No TQSL certificate/location for {call} — its QSOs will NOT upload to LoTW.";

            string qrzMsg = !useQrz
                ? "Not in use — switched off in Options → QRZ Services."
                : qrzOn
                    ? $"QRZ uses ONE logbook for all callsigns. QSOs under {call} go into your configured QRZ logbook regardless of the call. Turn off QRZ auto-upload in Options → QRZ Services if that is not what you want."
                    : "QRZ auto-upload is off — nothing is sent automatically.";

            string clublogMsg = !useClublog
                ? "Not in use — switched off in Options → Club Log Service."
                : !ClublogService.HasApiKey
                    ? "This copy of HolyLogger has no Club Log application key — QSOs will NOT be sent to Club Log."
                    : clublogConfigured
                        ? "Configured — QSOs will be uploaded to Club Log."
                        : "Club Log e-mail/password not set — QSOs will NOT be sent. Set them in Options → Club Log Service.";

            var alert = new StationServicesAlertWindow(
                call,
                !useEqsl || eqslHasAccount, eqslMsg,
                !useLotw || lotwOk,         lotwMsg,
                !qrzOn,                     qrzMsg,
                !useClublog || clublogConfigured, clublogMsg)
            { Owner = this };
            alert.ShowDialog();
        }
        
        // Shared by the My Locator and My Holyland Square boxes (both wire TextChanged here).
        private void TB_MyHolyland_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (signboard != null)
            {
                signboard.signboardData.Square = TB_MyHolyland.Text;
            }

            // The home map is centered on the LOCATOR, not the square — ShowHomeMap re-renders the
            // WebView map (and re-plots every cluster spot when the cluster map is on). Doing that on
            // each Holyland-square keystroke made typing feel sluggish, for a value the map ignores.
            // Only re-render when the change came from the locator box.
            if (!ReferenceEquals(sender, TB_MyHolyland))
            {
                ShowHomeMap();
            }
        }

        // The official Holyland squares (HolyLogParser.validSquares) are stored as "K-07-YZ"; the
        // square is typed here without the dashes ("K07YZ"). Normalize both to dash-free uppercase
        // for an O(1) membership check.
        private static readonly HashSet<string> _validHolylandSquares = new HashSet<string>(
            HolyParser.HolyLogParser.validSquares.Select(s => s.Replace("-", string.Empty).ToUpperInvariant()),
            StringComparer.OrdinalIgnoreCase);

        // Is this stored value a real Holyland square? Blank is not one - it is simply no square.
        internal static bool IsHolylandSquare(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            return _validHolylandSquares.Contains(
                value.Trim().Replace("-", string.Empty).Replace(" ", string.Empty).ToUpperInvariant());
        }

        // Validates the operator's own Holyland square against the official list. Blank is fine (only
        // Israeli 4X/4Z stations send a square). Only user edits fire this — programmatic changes don't.
        private void TB_MyHolyland_PreviewLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (TB_MyHolyland == null || _fieldWarningOpen)
                return;

            string typed = (TB_MyHolyland.Text ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(typed))
                return;

            if (!IsHolylandSquare(typed))
            {
                e.Handled = true;
                WarnInvalidField(TB_MyHolyland,
                    "\"" + typed + "\" is not a valid Holyland square.\n\nA square is a letter + 2 digits + a 2-letter region (e.g. K07YZ). It must be one of the official Holyland squares — see https://tools.iarc.org/holysquare/",
                    "Invalid Holyland Square");
            }
        }

        // Guards field-validation warnings against re-entrancy. HolyMessageBox is modal, so opening it
        // pulls keyboard focus off the field and fires PreviewLostKeyboardFocus AGAIN — without this
        // guard that stacked dialogs endlessly (looked like a freeze). The dialog is deferred until the
        // current focus change settles, then focus is returned to the field for correction.
        private bool _fieldWarningOpen;
        private void WarnInvalidField(System.Windows.Controls.TextBox box, string message, string title)
        {
            _fieldWarningOpen = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { HolyMessageBox.ShowWarning(message, title, this); }
                finally { _fieldWarningOpen = false; }
                if (box != null) { box.Focus(); box.SelectAll(); }
            }), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void TB_MyLocator_PreviewLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (TB_MyLocator == null || _fieldWarningOpen)
                return;

            string locator = (TB_MyLocator.Text ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(locator))
                return;

            // Validate against the same rules the map parser uses, so valid 4-char grids
            // (e.g. KM72) are accepted and malformed ones (e.g. KM720R, a zero where the
            // 5th-position letter belongs) are caught here rather than silently breaking the map.
            // "Same rules" is now literal: MaidenheadLocator.Legal is the only place the shape is
            // written down, and FormatHint below is the sentence that describes THAT regex.
            if (!MaidenheadLocator.IsValidLocator(locator))
            {
                e.Handled = true;
                WarnInvalidField(TB_MyLocator,
                    "\"" + locator + "\" is not a valid grid square.\n\n" + MaidenheadLocator.FormatHint,
                    "Invalid My Locator");
                return;
            }

            // Well-formed, but is it really where My Callsign says the station is? Only asked when
            // the callsign resolves to a country whose area is known (see CountryBoundaryService) -
            // for a name that is not known this says nothing, on purpose: a wrong
            // "does not match" here would be corrected by typing over a locator that was right all
            // along, which is worse than not asking.
            string myCall = ((TB_MyCallsign != null ? TB_MyCallsign.Text : null) ?? string.Empty).Trim();
            if (myCall.Length == 0) return;

            DXCC myEntity;
            try { myEntity = CountryLookup.Shared.Resolve(myCall); }
            catch { return; }
            if (myEntity == null || string.IsNullOrWhiteSpace(myEntity.Name)) return;

            double distanceKm, toleranceKm;
            if (!LogVerifierWindow.TryCheckLocator(myEntity.Name, locator, out distanceKm, out toleranceKm))
                return;

            if (distanceKm > toleranceKm)
            {
                e.Handled = true;
                WarnInvalidField(TB_MyLocator,
                    "\"" + locator + "\" is about " + Math.Round(distanceKm) + " km from " + myEntity.Name +
                    ", which is where \"" + myCall + "\" is.\n\nCheck the locator, or check My Callsign.",
                    "My Locator does not match My Callsign");
            }
        }

        // ── CHECK MY SETTINGS ─────────────────────────────────────────────────────────────────────
        //
        // His design, 2026-12-14. The report (CheckSettingsWindow, in StationServicesAlertWindow.xaml.cs)
        // opens from Tools, from the Setup Wizard's step 20, and by itself at start when a setting
        // that must be set is missing. The orange button over the log table stays until none is.
        // A warning only: what Add asks for is as it always was.
        private CheckSettingsWindow _checkSettings;

        private void CheckSettingsMenuItem_Click(object sender, RoutedEventArgs e) => OpenCheckSettings();

        internal void OpenCheckSettings()
        {
            try
            {
                if (_checkSettings == null)
                {
                    var win = new CheckSettingsWindow(ReadSettingsFacts, GoToSetting, RadioStateForCheck) { Owner = this };
                    win.Closed += (s, e) =>
                    {
                        if (_checkSettings == win) _checkSettings = null;
                        // Closed while the wizard waited for a setting: the wizard goes on.
                        var waiting = _checkTourWaiting;
                        _checkTourWaiting = null;
                        if (waiting != null) Dispatcher.BeginInvoke(waiting);
                    };
                    _checkSettings = win;
                }
                if (!_checkSettings.IsVisible) _checkSettings.Show();
                if (_checkSettings.WindowState == WindowState.Minimized) _checkSettings.WindowState = WindowState.Normal;
                _checkSettings.Activate();
                if (_checkTourWaiting != null)
                    Dispatcher.BeginInvoke(new Action(ResumeCheckSettingsTour), System.Windows.Threading.DispatcherPriority.Loaded);
            }
            catch (Exception ex)
            {
                Log.Warn("Check My Settings could not open: " + ex.GetType().Name + ": " + ex.Message);
                _checkSettings = null;
            }
        }

        // THE WIZARD'S TOUR OF IT (his request, 2026-12-14: "this is very important"). First the sign in the
        // title bar, then the window itself, part by part. KEEP IN STEP with the Subs of the wizard's
        // "Check My Settings" step.
        //
        // SET WORKS DURING THE TOUR, as everything lit does: the tour steps aside (_checkTourWaiting), the
        // setting opens with its own bubble, and when the report is back so is the tour, at the same part.
        private Action _checkTourDone;      // the wizard's "done", while the tour is on
        private Action _checkTourWaiting;   // the same, while a setting is being set
        private int _checkTourAt;           // the part to come back to
        private Func<int, int, string> _checkTourPath;   // the wizard's path line: not for the setting's own bubble

        internal void TourCheckSettings(Action done, Action lost = null)
        {
            try
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                _checkTourWaiting = null;
                _checkTourDone = done;
                var parts = new List<WizardSpotlight.Part>
                {
                    new WizardSpotlight.Part("This sign is always here, beside the clock.\n"
                        + "A green check mark means all is set.\n"
                        + "A blinking red \"!\" means a setting must be set before you log.\n"
                        + "An orange \"!\" means something is not ready.\n"
                        + "Click it at any time to open Check My Settings.",
                        TitleSetupFlag),
                };
                var tools = CheckSettingsMenuItem.Parent as FrameworkElement;
                AddGuidedWindowPart(parts, tools, null, "Check My Settings opens. It is also in the Tools menu.",
                    () =>
                    {
                        bool mine = _checkSettings == null;
                        OpenCheckSettings();
                        return (_checkSettings, mine);
                    },
                    w => CheckSettingsParts((CheckSettingsWindow)w));
                WizardSpotlight.Show(this, parts.ToArray(),
                    () => { _checkTourDone = null; done?.Invoke(); },
                    () => { _checkTourDone = null; lost?.Invoke(); });
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); _checkTourDone = null; lost?.Invoke(); }
        }

        internal static WizardSpotlight.Part[] CheckSettingsParts(CheckSettingsWindow w) => new[]
        {
            new WizardSpotlight.Part("Check My Settings looks at your whole setup.\n"
                + "This line, and the color of the window, tell you if you are ready to log.",
                w.WizHead),
            new WizardSpotlight.Part("Green means ready. Red means it must be set before you log.\n"
                + "Orange means it is not ready yet. Gray means it is not in use.",
                w.WizColumn(0)),
            new WizardSpotlight.Part("Every line that is not green has a Set button. Press it to set it now.\n"
                + "The right window opens and shows you what to do. Then you come back here.",
                w.WizColumn(1)),
            new WizardSpotlight.Part("Check again looks at everything once more.",
                w.WizCheckAgain),
        };

        // Set was pressed while the tour is on the report: the tour waits.
        private void PauseCheckSettingsTour()
        {
            if (_checkTourDone == null || _checkSettings == null || !WizardSpotlight.IsOn(_checkSettings)) return;
            _checkTourWaiting = _checkTourDone;
            _checkTourDone = null;
            _checkTourAt = WizardSpotlight.At;
            WizardSpotlight.Diary("Set pressed during the tour: it waits at part " + (_checkTourAt + 1));
            WizardSpotlight.Remove();
            _checkTourPath = WizardSpotlight.PathOf;
            WizardSpotlight.PathOf = null;
        }

        // The report is in front again after Set: the tour goes on where it was.
        private void ResumeCheckSettingsTour()
        {
            var win = _checkSettings;
            var done = _checkTourWaiting;
            if (win == null || done == null || !win.IsVisible || WizardSpotlight.Running) return;
            _checkTourWaiting = null;
            _checkTourDone = done;
            Action end = () =>
            {
                _checkTourDone = null;
                var how = WizardSpotlight.Ending;
                try { if (win.IsVisible) win.Close(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                WizardSpotlight.Ending = how;
                done();
            };
            WizardSpotlight.PathOf = _checkTourPath;
            WizardSpotlight._pendingAsideOf = 1;   // these are the parts of the window the tour's second part opens
            WizardSpotlight.Show(win, CheckSettingsParts(win), end, end, _checkTourAt);
        }

        private bool RadioOnlineNow()
        {
            try
            {
                return Properties.Settings.Default.EnableOmniRigCAT && OmniRigEngine != null && Rig != null
                       && Rig.Status == OmniRig.RigStatusX.ST_ONLINE;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        private string RadioStateForCheck()
            => Properties.Settings.Default.EnableOmniRigCAT + "|" + RadioOnlineNow();

        // The station boxes and the log - all the orange button needs, and no database read.
        private SettingsFacts ReadStationFacts()
        {
            return new SettingsFacts
            {
                Callsign = TB_MyCallsign.Text,
                Operator = TB_Operator.Text,
                Locator = TB_MyLocator.Text,
                LogOpen = dal != null && dal.HasActiveLog,
                LogFitsCallsign = !_callsignLocked,   // the same rule that puts "Select Log" on the DX callsign box
            };
        }

        private SettingsFacts ReadSettingsFacts()
        {
            var f = ReadStationFacts();
            var s = Properties.Settings.Default;
            string call = (f.Callsign ?? string.Empty).Trim();
            if (f.LogOpen) f.LogName = SafeActiveLogName();

            f.CatOn = s.EnableOmniRigCAT;
            f.RadioOnline = RadioOnlineNow();
            f.RadioChosen = HasRadio(ReadOmniRigRigTypeFromFile(s.SelectedOmniRig2));
            try
            {
                string rigType = Rig != null ? NormalizeRigType(Rig.RigType) : null;
                f.RadioName = rigType;
                f.RadioKeysCw = f.RadioOnline && CwRadio.CanKeyCw(rigType);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            f.CwByPort = string.Equals(s.CwVia, "PORT", StringComparison.OrdinalIgnoreCase);
            f.CwPort = s.CwKeyPort;
            // Looked up by name, never opened: opening a keying port can key the radio.
            try
            {
                string port = (s.CwKeyPort ?? string.Empty).Trim();
                f.CwPortPresent = System.IO.Ports.SerialPort.GetPortNames().Any(p => string.Equals(p, port, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            // The same answers as ShowStationCallsignServicesAlert.
            f.UseLotw = s.UseLotwService;
            if (f.UseLotw && call.Length > 0)
            {
                try
                {
                    var choice = LotwStationResolver.Resolve(call, s.LotwCallsignLocations);
                    f.LotwSeveral = choice.Ambiguous;
                    f.LotwLocation = choice.LocationName;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            f.UseEqsl = s.UseEqslService;
            if (f.UseEqsl && call.Length > 0 && dal != null)
            {
                try { f.EqslAccount = dal.IsCallsignInEqslTable(call); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            f.UseQrz = s.UseQrzLogbook;
            f.QrzKey = !string.IsNullOrWhiteSpace(s.qrz_api_key);
            f.QrzKeyValid = s.qrz_logbook_key_valid;
            f.UseClublog = s.UseClublogService;
            f.ClublogLogin = !string.IsNullOrWhiteSpace(s.ClublogEmail) && !string.IsNullOrWhiteSpace(s.ClublogPassword);

            f.SoundIn = s.CwDecodeInputDevice;
            f.SoundOut = s.SoundOutputDevice;
            try { f.SoundInPresent = !string.IsNullOrWhiteSpace(f.SoundIn) && WaveInRecorder.FindDevice(WaveInRecorder.GetInputDeviceNames(), f.SoundIn) != null; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            try { f.SoundOutPresent = !string.IsNullOrWhiteSpace(f.SoundOut) && WaveInRecorder.FindDevice(WaveOutPlayer.GetOutputDeviceNames(), f.SoundOut) != null; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            f.BackupFolder = s.ExtraBackupFolder;
            if (_watchedFolder == (s.ExtraBackupFolder ?? string.Empty).Trim()) f.BackupFolderFound = _watchedFolderFound;
            f.BackupFolder2 = s.ExtraBackupFolder2;
            if (_watchedFolder2 == (s.ExtraBackupFolder2 ?? string.Empty).Trim()) f.BackupFolder2Found = _watchedFolder2Found;
            f.Layout = s.WindowLayoutChosen;
            f.MyLayoutSaved = ParseMyLayout(s.MyWindowLayout).Count > 0 || ParseMyLayout(s.MyWindowLayout2).Count > 0;
            f.ClusterReviewed = s.ClusterSettingsReviewed;

            f.CwMacrosReviewed = s.CwMacrosReviewed;
            f.SsbReviewed = s.SsbMessagesReviewed;
            // Texts or recordings of his own: he knows he can.
            f.OwnCwMacros = !string.IsNullOrWhiteSpace(s.CwKeyerButtonsJson) || !string.IsNullOrWhiteSpace(s.CwKeyerButtonsSpJson)
                || !string.IsNullOrWhiteSpace(s.CwKeyerButtonsOffJson)
                || new[] { "CwMsgText1", "CwMsgText2", "CwMsgText3", "CwMsgText4" }.Any(n => (s[n] as string ?? "") != (s.Properties[n].DefaultValue as string ?? ""));
            try { f.OwnSsbMessages = Enumerable.Range(1, AudioMessages.Count).Any(n => AudioMessages.FilePath(n).Length > 0); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return f;
        }

        // THE ORANGE BUTTON. Asked after every change of a station box or of the log, once per round of
        // changes. Not while an old QSO is being edited: the boxes then hold THAT contact's values.
        //
        // AND THE "!" IN THE TITLE BAR (his request, 2026-12-14): the same, and also for a service or a
        // keying port turned on and not completed, and a radio that is off. Red while something must be set, orange otherwise.
        // all: read those others again too - files, devices, the database - so not for every letter typed.
        private bool _setupFlagAsked, _setupFlagAll;
        private int _setupOpen;              // not ready, but he can log: a steady orange "!"
        // A clear orange (his request, 2026-12-14): the report's own, made dark to carry white words, looked brown here.
        private static readonly Brush SetupFlagOrange = new SolidColorBrush(Color.FromRgb(0xFF, 0x8C, 0x00));
        private bool _setupRadioCounts;      // not before OmniRig has said whether the radio answers
        private string _setupRadioState;
        private void RefreshSetupFlag(bool all = false)
        {
            _setupFlagAll |= all;
            if (_setupFlagAsked) return;
            _setupFlagAsked = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _setupFlagAsked = false;
                try
                {
                    if (state == State.Edit || SetupFlagButton == null) return;
                    if (_setupFlagAll)
                    {
                        _setupFlagAll = false;
                        var report = SettingsCheck.Build(ReadSettingsFacts());
                        _setupOpen = SettingsCheck.NotReady(report, _setupRadioCounts);
                    }
                    int must = SettingsCheck.Station(ReadStationFacts()).Must;
                    SetupFlagButton.Visibility = must > 0 ? Visibility.Visible : Visibility.Collapsed;
                    TitleSetupFlag.Background = must > 0 ? CheckSettingsWindow.Fill(CheckMark.MustSet)
                        : _setupOpen > 0 ? SetupFlagOrange : CheckSettingsWindow.Fill(CheckMark.Ready);
                    // ALL SET: a white check mark on green (his request, 2026-12-14), the same as the report says.
                    // Not in the first seconds, before the radio has answered: it might turn into a "!".
                    bool ready = must == 0 && _setupOpen == 0;
                    TitleSetupFlag.Tag = ready ? "Ready" : null;
                    TitleSetupFlag.ToolTip = SettingsCheck.FlagTip(must, _setupOpen);
                    TitleSetupFlag.Visibility = ready && !_setupRadioCounts ? Visibility.Collapsed : Visibility.Visible;
                    if (_setupBlink == null) _setupBlink = new SetupBlink(TitleSetupFlag);
                    _setupBlink.On = must > 0;
                    if (_checkSettings != null && _checkSettings.IsVisible) _checkSettings.Refresh();
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        // From every radio event (ShowRigParams): asked again only when the radio comes or goes.
        private void RadioChangedForSetupFlag()
        {
            // OmniRig's first word on the radio comes within a second of the window, and it is right: in
            // his log a radio that is on says ONLINE in that first report. So the "!" need not wait.
            bool first = !_setupRadioCounts && Rig != null;
            if (first) _setupRadioCounts = true;
            string now = RadioStateForCheck();
            if (!first && now == _setupRadioState) return;
            _setupRadioState = now;
            RefreshSetupFlag(true);
        }

        // ALWAYS UP TO DATE (his request, 2026-12-14: "an active indicator about the status of my settings").
        // The sign and the report read the same things, and everything that can change them is followed:
        // the station boxes, the log and the radio by their own events, the settings below as they change,
        // and what is plugged into the computer by a look every three seconds. That look is on another
        // thread - a drive that is away can take many seconds to say so - and the report is read again
        // only when something is different from the last look.
        private static readonly HashSet<string> SetupSettings = new HashSet<string>
        {
            "EnableOmniRigCAT", "CatVia", "HamlibRig", "HamlibRadio1", "HamlibRadio2", "HamlibRadio3", "CwVia", "CwKeyPort", "UseLotwService", "LotwCallsignLocations", "UseEqslService",
            "UseQrzLogbook", "qrz_api_key", "qrz_logbook_key_valid", "UseClublogService", "ClublogEmail", "ClublogPassword",
            "CwDecodeInputDevice", "SoundOutputDevice", "ExtraBackupFolder", "ExtraBackupFolder2", "WindowLayoutChosen", "MyWindowLayout", "MyWindowLayout2",
            "ClusterSettingsReviewed", "CwMacrosReviewed", "SsbMessagesReviewed",
            "CwKeyerButtonsJson", "CwKeyerButtonsSpJson", "CwKeyerButtonsOffJson", "CwMsgText1", "CwMsgText2", "CwMsgText3", "CwMsgText4",
        };
        private string _watchedFolder, _watchedFolder2;
        private bool? _watchedFolderFound, _watchedFolder2Found;
        private string _watchedDevices;
        private bool _watchLooking;

        private void StartSetupWatch()
        {
            Properties.Settings.Default.PropertyChanged += (s, e) =>
            {
                if (!SetupSettings.Contains(e.PropertyName ?? string.Empty)) return;
                if (Dispatcher.CheckAccess()) RefreshSetupFlag(true);
                else Dispatcher.BeginInvoke(new Action(() => RefreshSetupFlag(true)));
            };
            var look = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            look.Tick += async (s, e) =>
            {
                if (_setupRadioCounts) RadioChangedForSetupFlag();   // a radio whose going away OmniRig did not report
                if (_setupFlagAll && state != State.Edit) RefreshSetupFlag();   // what waited while an old QSO was being edited
                if (_watchLooking) return;
                _watchLooking = true;
                try
                {
                    string folder = (Properties.Settings.Default.ExtraBackupFolder ?? string.Empty).Trim();
                    string folder2 = (Properties.Settings.Default.ExtraBackupFolder2 ?? string.Empty).Trim();
                    bool? found = null, found2 = null;
                    string devices = await System.Threading.Tasks.Task.Run(() =>
                    {
                        if (folder.Length > 0) found = System.IO.Directory.Exists(folder) && !ContactBackup.Failing(folder);
                        if (folder2.Length > 0) found2 = System.IO.Directory.Exists(folder2) && !ContactBackup.Failing(folder2);
                        return string.Join("|", System.IO.Ports.SerialPort.GetPortNames().OrderBy(p => p)) + "||"
                             + string.Join("|", WaveInRecorder.GetInputDeviceNames()) + "||"
                             + string.Join("|", WaveOutPlayer.GetOutputDeviceNames());
                    });
                    if (devices == _watchedDevices && folder == _watchedFolder && found == _watchedFolderFound
                        && folder2 == _watchedFolder2 && found2 == _watchedFolder2Found) return;
                    _watchedDevices = devices; _watchedFolder = folder; _watchedFolderFound = found;
                    _watchedFolder2 = folder2; _watchedFolder2Found = found2;
                    RefreshSetupFlag(true);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                finally { _watchLooking = false; }
            };
            look.Start();
            Closed += (s, e) => look.Stop();
        }

        private void SetupFlagButton_Click(object sender, RoutedEventArgs e)
        {
            // The sign lit by the wizard's tour: on to the tour's next part, which opens the window.
            if (_checkTourDone != null && WizardSpotlight.IsOn(this)) WizardSpotlight.JumpTo(1);
            else OpenCheckSettings();
        }

        // From Window_Loaded, once. Never on top of another question, and not when the Setup Wizard is
        // open or about to be offered: that one leads to the same settings.
        private void StartSetupFlag()
        {
            TextChangedEventHandler changed = (s, e) => RefreshSetupFlag();
            TB_MyCallsign.TextChanged += changed;
            TB_Operator.TextChanged += changed;
            TB_MyLocator.TextChanged += changed;
            RefreshSetupFlag(true);
            StartSetupWatch();

            // A radio OmniRig has said nothing about after six seconds counts as off.
            int ticks = 0;
            var ask = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            ask.Tick += (s, e) =>
            {
                ticks++;
                if (ticks < 3) return;
                if (ticks < 6 && !_setupRadioCounts && Properties.Settings.Default.EnableOmniRigCAT) return;
                ask.Stop();
                _setupRadioCounts = true;
                RefreshSetupFlag(true);
            };
            ask.Start();

            var started = DateTime.Now;
            var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            wait.Tick += (s, e) =>
            {
                if ((DateTime.Now - started).TotalSeconds < 5) return;
                if (ServicesAlertMustWait) return;
                wait.Stop();
                try
                {
                    if (_offerSetupWizard || _setupWizard != null || _checkSettings != null) return;
                    if (state == State.Edit || SettingsCheck.Station(ReadStationFacts()).Must == 0) return;
                    OpenCheckSettings();
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            };
            wait.Start();
        }

        private SetupBlink _setupBlink;

        // THE BLINKING OF THE "!" (his requests, 2026-12-14): only while he is not able to log - a station
        // detail or the log is missing - and then all the time. On and off, no fading: 0.75 s off, 0.75 s on.
        // It rests while the mouse is on it, so it can be read and pressed.
        internal sealed class SetupBlink
        {
            private readonly UIElement _flag;
            private bool _on;

            internal SetupBlink(UIElement flag)
            {
                _flag = flag;
                flag.MouseEnter += (s, e) => Stop();
                flag.MouseLeave += (s, e) => { if (_on) Start(); };
            }

            internal bool On
            {
                get => _on;
                set
                {
                    if (_on == value) return;
                    _on = value;
                    if (value && !_flag.IsMouseOver) Start(); else Stop();
                }
            }

            private void Stop() => _flag.BeginAnimation(OpacityProperty, null);

            private void Start()
            {
                var onOff = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames
                {
                    Duration = TimeSpan.FromMilliseconds(1500),
                    RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
                };
                onOff.KeyFrames.Add(new System.Windows.Media.Animation.DiscreteDoubleKeyFrame(0, TimeSpan.Zero));
                onOff.KeyFrames.Add(new System.Windows.Media.Animation.DiscreteDoubleKeyFrame(1, TimeSpan.FromMilliseconds(750)));
                _flag.BeginAnimation(OpacityProperty, onOff);
            }
        }

        // A row's Set button: the setting's own window, with the box lit as in the wizard.
        private void GoToSetting(CheckGoTo where)
        {
            try
            {
                PauseCheckSettingsTour();
                switch (where)
                {
                    case CheckGoTo.Callsign:
                        LightStationBox("Type the callsign you are on the air with.", TB_MyCallsign, LBL_StationCallsign); break;
                    case CheckGoTo.Operator:
                        LightStationBox("Type your own personal callsign.", TB_Operator, LBL_Operator); break;
                    case CheckGoTo.Locator:
                        LightStationBox("Type your grid locator, for example KM72.", TB_MyLocator, LBL_MyLocator); break;
                    case CheckGoTo.Log:
                        CloseLogManager();
                        ShowLitDialog(new ViewLogsWindow(this, dal), w => LogPart((ViewLogsWindow)w));
                        RefreshCallsignLockState();
                        if (_checkTourWaiting != null) OpenCheckSettings();   // the wizard's tour goes on
                        break;
                    case CheckGoTo.Backup:
                        ShowLitDialog(new BackupRestoreWindow(dal.BackupsFolder), w => BackupPart((BackupRestoreWindow)w));
                        if (_checkTourWaiting != null) OpenCheckSettings();
                        break;
                    case CheckGoTo.Layout:
                        AskWindowLayout();
                        if (_checkTourWaiting != null) OpenCheckSettings();
                        break;
                    case CheckGoTo.CwMacros: ReviewCwMacros(); break;
                    case CheckGoTo.SsbMessages: ReviewSsbMessages(); break;
                    case CheckGoTo.Cluster: OpenClusterSettingsFromWizard(OpenCheckSettings); break;
                    default:
                        OpenOptionsTour(o => CheckPageOf(where, o), o => CheckPartsOf(where, o), BackToCheckSettings);
                        break;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The Options page for a row, and what is lit on it. Static, so a test window can show each one.
        // The same boxes and words as the wizard's pages.
        internal static TreeViewItem CheckPageOf(CheckGoTo where, OptionsWindow o)
        {
            switch (where)
            {
                case CheckGoTo.Lotw: return o.LotwItem;
                case CheckGoTo.Eqsl: return o.EqslItem;
                case CheckGoTo.Qrz: return o.QRZItem;
                case CheckGoTo.Clublog: return o.ClublogItem;
                default: return o.GeneralItem;
            }
        }

        internal static WizardSpotlight.Part[] CheckPartsOf(CheckGoTo where, OptionsWindow o)
        {
            var g = o.GeneralSettingsControlControlInstance;
            switch (where)
            {
                case CheckGoTo.Radio:
                    return new[] { new WizardSpotlight.Part("Tick Enable CAT.\nThen choose your radio.",
                        g.CBX_EnableOmniRigCAT, g.groupBox) };
                case CheckGoTo.CwVia:
                    return new[] { new WizardSpotlight.Part("Choose how your radio is keyed for CW.\n"
                        + "Press Test to try it.", g.CwViaBox) };
                case CheckGoTo.SoundIn:
                    return new[] { new WizardSpotlight.Part("Choose the device the radio's audio comes in on, usually the radio's own USB codec.",
                        GroupBoxOf(g.CB_CwDecodeDevice)) };
                case CheckGoTo.SoundOut:
                    return new[] { new WizardSpotlight.Part("Choose the device the alert sounds play on.\nPick your speakers, not the radio's USB codec.",
                        GroupBoxOf(g.CBX_NonEnglishKeyBeep)) };
                case CheckGoTo.Lotw:
                    var l = o.LotwControlInstance;
                    return new[]
                    {
                        new WizardSpotlight.Part("Tick Use LoTW for QSOs logging.\nThen type your LoTW website username and password.",
                            l.CBX_UseLotw.Parent as FrameworkElement, l.TB_WebUser.Parent as FrameworkElement),
                        new WizardSpotlight.Part("Your QSOs are signed with the TQSL program.\n"
                            + "If TQSL is not found, press Browse and pick tqsl.exe.\n"
                            + "Type your certificate password, or leave it blank if it has none.",
                            l.TB_TqslPath.Parent as FrameworkElement, l.PB_Password.Parent as FrameworkElement),
                        new WizardSpotlight.Part("Check that your callsign has a station location here.\n"
                            + "You do not type anything: the locations come from TQSL.\n"
                            + "Did you change them in TQSL? Press Refresh from TQSL.",
                            l.TB_CurrentCallsign.Parent is FrameworkElement row ? row.Parent as FrameworkElement : null,
                            l.DG_Locations, l.RefreshLocationsBtn.Parent as FrameworkElement),
                    };
                case CheckGoTo.Eqsl:
                    var q = o.EqslServiceControlInstance;
                    return new[] { new WizardSpotlight.Part("Tick Use eQSL for QSOs logging.\n"
                        + "Then press Add row and type your callsign, eQSL user name and password.\n"
                        + "Select the row and press Test Connection (selected).",
                        q.CBX_UseEqsl.Parent as FrameworkElement, q.AddBtn, q.DG_Accounts, q.TestConnectionBtn.Parent as FrameworkElement) };
                case CheckGoTo.Qrz:
                    var z = o.QRZServicesControlInstance;
                    return new[] { new WizardSpotlight.Part("Do you want to upload your QSOs to your QRZ.com logbook?\n"
                        + "Tick Use QRZ Logbook, press Get My QRZ API Key Automatically, then press Test.\n"
                        + "Then tick Automatically upload each QSO.",
                        z.CBX_UseQrzLogbook.Parent as FrameworkElement, z.TB_ApiKey, z.GetKeyBtn.Parent as FrameworkElement, z.CB_AutoPush) };
                case CheckGoTo.Clublog:
                    var c = o.ClublogServiceControlInstance;
                    return new[] { new WizardSpotlight.Part("Tick Use Club Log for QSOs logging.\nThen type your Club Log e-mail and password, and press Test Connection.",
                        c.CBX_UseClublog.Parent as FrameworkElement, c.TB_Email.Parent as FrameworkElement, c.TestBtn.Parent as FrameworkElement) };
            }
            return null;
        }

        // OK or Skip in the bubble: the settings window closes, as in the wizard, and the report is there.
        private void BackToCheckSettings()
        {
            CloseOptionsFromWizard();
            OpenCheckSettings();
        }

        // EVERY SET SAYS WHAT TO DO (his report, 2026-12-14: Set beside the backup folder opened Backups &
        // Restore "and I have no idea what to do"). A window that is not an Options page opens with the
        // part it is about lit too; OK or Skip closes it.
        private void ShowLitDialog(Window win, Func<Window, WizardSpotlight.Part> part)
        {
            win.Owner = this;
            win.ContentRendered += (s, e) =>
            {
                try { WizardSpotlight.Show(win, new[] { part(win) }, () => { try { win.Close(); } catch (Exception swallowed) { Log.Swallow(swallowed); } }); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            };
            win.Closed += (s, e) => WizardSpotlight.EndIfOn(win);
            win.ShowDialog();
        }

        internal static WizardSpotlight.Part BackupPart(BackupRestoreWindow win)
            => new WizardSpotlight.Part("Do you want an extra copy of your backups? Tick this and choose a folder. Each QSO is saved there too, as you log it.\n"
                + "A cloud folder or an external drive is best: it is safe if this computer breaks.\n"
                + "If you do not want it, leave it unticked and press OK.",
                BorderOf(win.TB_ExtraFolder));

        // BACKUPS & RESTORE (2026-12-26, with Backup Now and the second folder). KEEP IN STEP with the Subs of
        // the wizard's step. Opened here as an ordinary window: from the menu it is a dialog, which a tour cannot use.
        private BackupRestoreWindow _backupTourWindow;

        internal void TourBackups(Action done, Action lost = null)
        {
            TourOwnWindow(() => _backupTourWindow, () =>
            {
                var win = new BackupRestoreWindow(dal.BackupsFolder) { Owner = this };
                win.Closed += (s, e) => { if (_backupTourWindow == win) _backupTourWindow = null; };
                _backupTourWindow = win;
                win.Show();
            }, () => _backupTourWindow?.Close(), w => BackupParts((BackupRestoreWindow)w), done, lost);
        }

        internal static WizardSpotlight.Part[] BackupParts(BackupRestoreWindow win) => new[]
        {
            new WizardSpotlight.Part("HolyLogger makes a backup of all your logs once a day, when it starts.\n"
                + "Press Backup Now to make one more at any time.",
                win.Btn_BackupNow),
            new WizardSpotlight.Part("These are your backups. Click one to see what is in it.\n"
                + "Restore This Backup puts all your logs back as they were then. The logs you have now are kept too.\n"
                + "If you logged QSOs after that backup, HolyLogger asks you if it should add them.\n"
                + "If your log is empty when HolyLogger starts, it asks you if you want your last backup back.",
                win.LB_Backups, win.Btn_Restore),
            new WizardSpotlight.Part("On a new computer this list is empty.\n"
                + "Press Other Folder and choose the folder where you keep your extra copies. Their backups then show in the list.",
                win.Btn_OtherFolder),
            BackupPart(win),
            new WizardSpotlight.Part("You can choose a second folder too, for example an external drive beside a cloud folder.",
                win.CB_ExtraCopy2, win.TB_ExtraFolder2, win.Btn_Browse2),
            new WizardSpotlight.Part("When you delete a log, its QSOs are first saved in this folder.\n"
                + "To bring the log back, use Import ADIF.",
                BorderOf(win.TB_DeletedFolder)),
        };

        internal static WizardSpotlight.Part LogPart(ViewLogsWindow win)
            => new WizardSpotlight.Part("Double-click your log to open it.\n"
                + "If you have no log yet, press Create New Regular Log.",
                win.Btn_NewRegularLog, win.LogsGrid);

        // The report steps aside (it would sit over the boxes) and comes back when he is done.
        private void LightStationBox(string say, TextBox box, FrameworkElement label)
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            _checkSettings?.Hide();
            Activate();
            Action back = () => { if (_checkSettings != null) OpenCheckSettings(); };
            var parts = new List<WizardSpotlight.Part>();
            if (Properties.Settings.Default.isLocked)
                parts.Add(new WizardSpotlight.Part(() => Properties.Settings.Default.isLocked
                    ? "The boxes are locked.\nPress the lock, then OK."
                    : "The lock is open now. Press OK.", LockBtnBorder));
            parts.Add(new WizardSpotlight.Part(say, label, box));
            try { WizardSpotlight.Show(this, parts.ToArray(), back, back); }
            catch (Exception swallowed) { Log.Swallow(swallowed); back(); }
        }

        // ── THE SETUP WIZARD ──────────────────────────────────────────────────────────────────────
        //
        // Tools > Setup Wizard (his decision 2026-12-07: Tools menu, at the top), and on a brand-new
        // install the first start offers it once (his rule, 2026-12-09): an operator who never ran
        // HolyLogger before is asked; he may skip it; the menu item stays either way.
        // The wizard writes no setting of its own. Each step opens the settings window that already
        // does that job, at the right page, so there is one place for every setting.
        // Kept here, beside My Station, until it gets its own file (VS holds the .csproj).
        private SetupWizardWindow _setupWizard;

        private void SetupWizardMenuItem_Click(object sender, RoutedEventArgs e)
        {
            OpenSetupWizard();
        }

        internal void OpenSetupWizard()
        {
            try
            {
                if (_setupWizard != null)
                {
                    // HIDDEN, NOT GONE (his report, 2026-12-10: "Tools > Setup Wizard is not opening"):
                    // the wizard steps out of sight while a tour runs on the main window, and only
                    // bringing it forward did nothing for a hidden window. Any tour still running ends.
                    WizardSpotlight.Diary("menu pressed, the wizard was already open" + (_setupWizard.IsVisible ? "" : " but hidden")
                             + (WizardSpotlight.Running ? "; a tour was running - ended" : ""));
                    if (_checkTourWaiting != null) WizardSpotlight.PathOf = _checkTourPath;
                    _checkTourWaiting = null;   // he came back to the wizard himself
                    if (WizardSpotlight.Running) WizardSpotlight.SkipNow();
                    if (!_setupWizard.IsVisible) _setupWizard.Show();
                    if (_setupWizard.WindowState == WindowState.Minimized) _setupWizard.WindowState = WindowState.Normal;
                    _setupWizard.Activate();
                    return;
                }
                WizardSpotlight.Diary("opened" + (WizardSpotlight.Running ? "; a tour was still running - ended" : ""));
                if (WizardSpotlight.Running) WizardSpotlight.SkipNow();
                var wiz = new SetupWizardWindow(this) { Owner = this };
                _setupWizard = wiz;
                wiz.Closed += (s, e) =>
                {
                    if (_setupWizard == wiz) _setupWizard = null;
                    // Closing the wizard ends its tour too: menus and the windows the tour opened close.
                    WizardSpotlight.Diary("closed" + (WizardSpotlight.Running ? "; its tour ended" : ""));
                    if (WizardSpotlight.Running) WizardSpotlight.SkipNow();
                };
                wiz.Show();
            }
            catch (Exception ex)
            {
                Log.Warn("Setup Wizard could not open: " + ex.GetType().Name + ": " + ex.Message);
                _setupWizard = null;
            }
        }

        // Options at one page - used by the wizard's buttons. THE SPOTLIGHT (his request, 2026-12-09):
        // Options > General is full of boxes, and a new operator sent there "has no chance" to find
        // the one the step is about. So the page opens with everything dimmed except that box, which
        // gets a glowing frame and a bubble beside it saying what to do there (WizardSpotlight).
        internal void OpenOptionsAt(Func<OptionsWindow, TreeViewItem> page,
                                    Func<OptionsWindow, FrameworkElement[]> spot = null, string say = null,
                                    Action done = null)
        {
            OpenOptionsTour(page, spot == null ? (Func<OptionsWindow, WizardSpotlight.Part[]>)null
                                               : o => new[] { new WizardSpotlight.Part(say, spot(o)) }, done);
        }

        // The same, for a page with several parts to go through one after the other.
        internal void OpenOptionsTour(Func<OptionsWindow, TreeViewItem> page,
                                      Func<OptionsWindow, WizardSpotlight.Part[]> tour, Action done = null)
        {
            try
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                OptionsMenuItemMenuItem_Click(null, null);
                if (options == null) return;
                long opened = clock.ElapsedMilliseconds;
                var win = options;
                var item = page(win);
                if (item != null) item.IsSelected = true;
                long picked = clock.ElapsedMilliseconds;
                win.Activate();
                WizardSpotlight.Diary("settings window opened in " + opened + " ms, its page picked in " + (picked - opened)
                                      + " ms, brought forward in " + (clock.ElapsedMilliseconds - picked) + " ms");
                if (tour == null) return;
                // After the page has been laid out, or the box has no place on the screen yet.
                win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    WizardSpotlight.Diary("settings page laid out, " + clock.ElapsedMilliseconds + " ms after the button");
                    try { WizardSpotlight.Show(win, tour(win), done); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                    WizardSpotlight.Diary("first card up, " + clock.ElapsedMilliseconds + " ms after the button");
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        internal void OpenOmniRigFromWizard() => OpenOmniRigMenuItem_Click(null, null);

        // "I did" in the spotlight: the settings window closes the ordinary way (Options_Closed saves
        // and backs up the logins, as for any close) and the wizard moves on.
        internal void CloseOptionsFromWizard()
        {
            try { options?.Close(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }
        // Cluster Settings gets the same tour as the Options pages (his request, 2026-12-09: "the user
        // will expect to see I did here as well"): one box at a time, Skip / I did, and after the last
        // one the window closes and the wizard moves on.
        internal void OpenClusterSettingsFromWizard(Action done = null)
        {
            try
            {
                OpenClusterSettingsWindow();
                if (!(clusterSettingsWindow is ClusterSettingsWindow win)) return;
                Action tour = () =>
                {
                    try
                    {
                        WizardSpotlight.Show(win, new[]
                        {
                            // The Display box one item at a time (his request, 2026-12-09): the two LoTW
                            // rows together, then auto fill, then the map. The pop-ups tick is not toured.
                            new WizardSpotlight.Part("Mark LOTW User tints the spots of stations that upload to LoTW yellow.\n"
                                + "LOTW Users Only shows only their spots.",
                                win.CBX_ShowLotw, win.CBX_LotwOnly),
                            new WizardSpotlight.Part("Auto fill DX callsign puts a spotted station's callsign into the DX callsign box when your radio "
                                + "is on its frequency.\n"
                                + "When it is not ticked, only a double-click on a spot fills the box.",
                                win.CBX_AutoFillDxCall),
                            new WizardSpotlight.Part("Plot spots on map shows the spotted stations on the map.",
                                win.CBX_PlotMap),
                            new WizardSpotlight.Part("The QRZ card is a small card with the station's details. It shows when the mouse is on a callsign.\n"
                                + "Untick it to stop the card.",
                                win.CBX_QrzCard),
                            new WizardSpotlight.Part("Choose where spots come from: the DX cluster, POTA, SOTA or WWFF.",
                                GroupBoxOf(win.CBX_SourceTelnet)),
                            new WizardSpotlight.Part("Choose which spots play a sound: a new entity, a spot on your Alerts list, or an entity not yet "
                                + "confirmed on LoTW.\n"
                                + "Browse plays the sounds one after the other, so you can choose. You can also choose a WAV or MP3 file of your own.\n"
                                + "Test plays the sound you chose. Spoken by chooses the voice that says the spoken alerts.",
                                GroupBoxOf(win.CBX_NewCountrySound)),
                        }, () =>
                        {
                            // Gone through to the last box: reviewed, from the wizard and from Check My
                            // Settings alike. Skip is not.
                            var how = WizardSpotlight.Ending;
                            if (how == WizardSpotlight.End.Ok) Reviewed("ClusterSettingsReviewed");
                            try { win.Close(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                            WizardSpotlight.Ending = how;
                            done?.Invoke();
                        });
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                };
                // A window opened just now is laid out first; one already open goes at once.
                if (win.IsLoaded) win.Dispatcher.BeginInvoke(tour, System.Windows.Threading.DispatcherPriority.Loaded);
                else
                {
                    RoutedEventHandler once = null;
                    once = (s, e) =>
                    {
                        win.Loaded -= once;
                        win.Dispatcher.BeginInvoke(tour, System.Windows.Threading.DispatcherPriority.Loaded);
                    };
                    win.Loaded += once;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Gone through to the end: Check My Settings need not ask about it again.
        private void Reviewed(params string[] settings)
        {
            var s = Properties.Settings.Default;
            if (settings.All(n => (bool)s[n])) return;
            foreach (string n in settings) s[n] = true;
            s.Save();
            RefreshSetupFlag(true);
        }

        // CHECK MY SETTINGS > CW MACROS and SSB MESSAGES > Set (his request, 2026-12-14): the window with the
        // wizard's bubbles. It stays open when they are over, so he can write or record right away - closing
        // it would throw away what he typed on the way. The report comes back once he closes it.
        private void ReviewCwMacros()
        {
            var editor = new CwMacroEditorWindow(this,
                n => GetCwMessageTextIn(false, n),
                (n, text) => { SetCwMessageTextIn(false, n, text); UpdateMessageButtonLabels(); });
            editor.ContentRendered += (s, e) =>
            {
                try { WizardSpotlight.Show(editor, MacrosEditorParts(editor), () => { if (WizardSpotlight.Ending == WizardSpotlight.End.Ok) Reviewed("CwMacrosReviewed"); }); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            };
            editor.Closed += (s, e) => WizardSpotlight.EndIfOn(editor);
            if (editor.ShowDialog() == true)
            {
                UpdateMessageButtonLabels();
                if (cwKeyboard != null) cwKeyboard.ReloadButtonTexts();
                RefreshSetupFlag(true);
            }
            OpenCheckSettings();
        }

        private void ReviewSsbMessages()
        {
            TourOwnWindow(() => _audioMessagesWindow, () =>
            {
                OpenAudioMessagesWindow(0);
                var win = _audioMessagesWindow;
                if (win == null) return;
                win.Closed += (s, e) => { WizardSpotlight.EndIfOn(win); RefreshSetupFlag(true); OpenCheckSettings(); };
            },
            () => { }, w => AudioMessagesParts((AudioMessageManagerWindow)w),
            () => { if (WizardSpotlight.Ending == WizardSpotlight.End.Ok) Reviewed("SsbMessagesReviewed"); }, null);
        }

        // THE ALERTS WINDOW (his request, 2026-12-13: the wizard follows what was added to it). KEEP IN STEP
        // with the Subs of the wizard's "Cluster Alerts" step.
        internal void TourClusterAlerts(Action done, Action lost = null)
        {
            TourOwnWindow(() => clusterAlertsWindow, OpenClusterAlertsWindow, () => clusterAlertsWindow?.Close(),
                          w => ClusterAlertsParts((ClusterAlertsWindow)w), done, lost);
        }

        internal static WizardSpotlight.Part[] ClusterAlertsParts(ClusterAlertsWindow a) => new[]
        {
            new WizardSpotlight.Part("This is the Alerts window. The red bell in the Cluster window opens it.\n"
                + "Choose here which spots you want to be told about. They ring, and they go to the top of the spots.\n"
                + "Tick this one to be told about every DXpedition. Its callsign has a yellow frame, as in the sample beside it.",
                a.CHK_Dxpedition),
            new WizardSpotlight.Part("To be alerted on an entity, type its number or name, then press Enter.",
                a.PNL_Entity),
            new WizardSpotlight.Part("To be alerted on a USA state, type its two letters or its name, then press Enter.\n"
                + "The state comes from the station's QRZ page, so it needs a QRZ subscription.",
                a.PNL_State),
            new WizardSpotlight.Part("To be alerted on a CQ zone or an ITU zone, type its number, then press Enter.\n"
                + "The zone comes from HolyCluster, or from the callsign when it tells the zone for sure.",
                a.PNL_Zone),
            new WizardSpotlight.Part("This is your list. To add a callsign, type it on the empty line at the bottom.\n"
                + "A star stands for any letters and digits: *WWA is every callsign that ends with WWA.\n"
                + "In Mode, leave Any, or choose the one mode you want to be told about.\n"
                + "Click Callsign, Entity or Mode at the top to sort from A to Z. Click again for Z to A, and a "
                + "third time to put the list back.\n"
                + "Each line has the frame of its spots in the Cluster: purple for your own lines, and green for a certificate.",
                a.GRD_Calls),
            new WizardSpotlight.Part("Tick a mode or a band, and every spot in it is an alert.\n"
                + "The name you tick gets a purple frame, like its spots in the Cluster.",
                GroupBoxOf(a.PNL_Modes), GroupBoxOf(a.PNL_Bands)),
            new WizardSpotlight.Part("To remove a line, click it so it turns blue, then press Remove.",
                a.BTN_Remove),
            new WizardSpotlight.Part("The ? shows a sample spot of each kind of alert, and tells the reason and the sound.\n"
                + "The ? inside it tells how to use this window.\n"
                + "In the Cluster, point at the entity name of a spot to see why it is an alert.",
                a.BTN_What),
            new WizardSpotlight.Part("These are the colours of a callsign, in the Cluster and in the decoders.\n" + CallsignLetters,
                a.BTN_What),
            new WizardSpotlight.Part(CallsignMarksSaid, a.BTN_What),
        };

        internal static FrameworkElement GroupBoxOf(FrameworkElement e)
        {
            for (var p = e; p != null; p = p.Parent as FrameworkElement)
                if (p is GroupBox) return p;
            return e;
        }

        // THE STATION BOXES ON THE MAIN WINDOW (his request, 2026-12-09), the same tour as a settings
        // page: each box with its name lit in turn, then the lock that keeps them from being changed
        // by mistake. The wizard window steps aside meanwhile (it would sit on top of them).
        internal void TourStationBoxes(Action done, Action lost = null)
        {
            try
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                // THE TOUR STARTS AND ENDS ON THE LOCK (his report, 2026-12-09): the boxes were locked,
                // so he could not type in them. First open the lock, last close it again.
                // Every text follows the lock AS IT IS NOW (his request, 2026-12-09): it may be open at
                // the start, and he may press it at any part - Lock_Btn_MouseUp calls Refresh().
                Func<bool> locked = () => Properties.Settings.Default.isLocked;
                Func<string, Func<string>> box = say => () => locked()
                    ? say + "\nThe boxes are locked: press the lock first to type here."
                    : say;
                WizardSpotlight.Show(this, new[]
                {
                    new WizardSpotlight.Part(() => locked()
                        ? "This is the lock key. It is locked now.\nPress it to unlock, so you can type in the next boxes."
                        : "This is the lock key. It is unlocked now.\nYou can proceed.",
                        LockBtnBorder),
                    new WizardSpotlight.Part(box("The Station Callsign is the one you are on the air with now.\n"
                        + "Every QSO is logged under it."),
                        LBL_StationCallsign, TB_MyCallsign),
                    new WizardSpotlight.Part(box("The Operator Callsign is your own personal callsign."),
                        LBL_Operator, TB_Operator),
                    new WizardSpotlight.Part(box("My Locator is your grid locator."),
                        LBL_MyLocator, TB_MyLocator),
                    new WizardSpotlight.Part(box("The Holyland square is your square in Israel.\nOutside Israel, leave it empty."),
                        LBL_MyHolyland, TB_MyHolyland),
                    new WizardSpotlight.Part(() => locked()
                        ? "The lock is closed: these boxes cannot be changed by mistake."
                        : "Now press the lock again,\nso these boxes cannot be changed by mistake.",
                        LockBtnBorder),
                }, done, lost);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); lost?.Invoke(); }
        }

        // THE BOXES A QSO IS ENTERED IN (his request, 2026-12-14): the frequency, the DX station's boxes, the
        // buttons, the table under them, and the switch and Qso/Hour in the bottom line. KEEP IN STEP with the Subs of
        // the wizard's "Entering a QSO" step. What is on the screen only at times (the Undo keys, Try Again) is
        // told at the place it shows in.
        internal void TourQsoEntry(Action done, Action lost = null)
        {
            try
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                // The blue frame round the two halves of a switch in the bottom line and its name.
                Func<RadioButton, FrameworkElement> frameOf = rb =>
                    (((rb.Parent as FrameworkElement)?.Parent as FrameworkElement)?.Parent as FrameworkElement)?.Parent as FrameworkElement ?? rb;
                bool contest = ContestRxPanel.IsVisible;
                bool radioUndo = MainUndoIconGrid.IsVisible, undo = Btn_UndoMain.IsVisible, again = Btn_TryAgain.IsVisible;
                WizardSpotlight.Show(this, new[]
                {
                    new WizardSpotlight.Part(() => FreqLedBezel.IsVisible
                        ? "This is the frequency your radio is on.\nRoll the mouse wheel over it to tune the radio.\n"
                          + "Right-click it to put the frequency on the \"Try Again\" list."
                        : "This is the frequency. Type it here, for example 14.250, and press Enter.\n"
                          + "Light red means you type it yourself.\n"
                          + "Right-click it to put the frequency on the \"Try Again\" list.",
                        FreqLedBezel, FreqNoCatBezel),
                    new WizardSpotlight.Part(() => (SatRxBezel.IsVisible
                            ? "Satellite mode is on, so the green number is the frequency you receive. The box beside it is the mode.\n"
                              + (FreqNoCatBezel.IsVisible
                                  ? "Its background is pink, because you can type in it. Type the frequency, or roll the mouse wheel over it. The frequency you send changes with it.\n"
                                  : "Roll the mouse wheel over the green number to tune the radio. The frequency you send changes with it.\n")
                            : "These are the band and the mode. The band follows the frequency.\n")
                        + "When Mode is light blue, the radio sets it, and the box has no list to open.\n"
                        + "When Mode is light red, you choose it yourself.",
                        TB_Band, CB_Band, SatRxBezel, CB_Mode),
                    new WizardSpotlight.Part("Freq & Mode sets where the frequency and the mode come from.\n"
                        + "With CAT, they are read from the radio.\n"
                        + "With Manual, you type the frequency and choose the mode yourself. Manual turns light red, like "
                        + "the boxes you type in.\n"
                        + "HolyLogger always starts in CAT. In Manual, the Radio Control Panel says so in red. Press Follow the radio there to go back to CAT.",
                        frameOf(RB_CatMode)),
                    new WizardSpotlight.Part("In DX Callsign, type the callsign of the station you work.\n"
                        + "The boxes below fill in by themselves from QRZ.com.\n"
                        + "If you are not sure of a part of it, type one ? for that part: 4?DX finds 4Z4DX.\n"
                        + "The box turns yellow when the station uses LoTW.",
                        TB_DXCallsign),
                    new WizardSpotlight.Part("When Suggest is ticked, a list of matching callsigns opens while you type.\n"
                        + "Choose one with the arrow keys and press Enter: it goes into the box. The QSO is not logged yet.",
                        CB_SuggestToggle, BtnSuggestToggle),
                    new WizardSpotlight.Part("The QRZ.com icon fills the boxes again and opens the station's page on QRZ.com.\n"
                        + "A red ! on it means there is no connection to QRZ.com. Then click it to open the QRZ.com settings.",
                        QRZBtn),
                    new WizardSpotlight.Part("This is the date and time of the QSO, in UTC.\n"
                        + "A lock on light blue means Auto: they follow the UTC clock.\n"
                        + "A pencil on light red means Manual: you set them.\n"
                        + "Click the lock or the pencil to switch.",
                        L_Date, IC_DateLock, TP_Date, L_Time, IC_TimeLock, TP_Time),
                    new WizardSpotlight.Part("The exchange is what the other station sends you in a contest.\n"
                        + (contest ? "The boxes here are the ones of your contest."
                                   : "In a contest log, the boxes of that contest come here."),
                        contest ? (FrameworkElement)ContestRxPanel : TB_Exchange),
                    new WizardSpotlight.Part("RST is the signal report. S is the one you send, and R is the one you get."
                        + (contest ? ""
                           : SMeter.IsVisible ? "\nThe bar below them is the S meter of your radio: green up to S9, red over S9. The value is beside it.\nDouble-click the bar to write the strongest signal of this contact in the S box. Right-click it to reset that signal."
                           : "\nWith CAT on, many radios also show their S meter here, as a bar. The list of radios is in Help > User Manual, under S Meter."),
                        contest ? new FrameworkElement[] { ContestRxPanel, ContestTxPanel }
                                : SMeter.IsVisible ? new FrameworkElement[] { L_RstSLabel, TB_RSTSent, L_RstRLabel, TB_RSTRcvd, SMeter }
                                : new FrameworkElement[] { L_RstSLabel, TB_RSTSent, L_RstRLabel, TB_RSTRcvd }),
                    new WizardSpotlight.Part("QTH is the town of the station.", L_QTHLabel, TB_QTH),
                    new WizardSpotlight.Part("These are the station's name, its entity with the entity's number, and its state.\n"
                        + "If the entity is wrong, type its name or number here and choose it from the list.",
                        TB_DX_Name, CB_DXCC, TB_DxccCode, TB_State),
                    new WizardSpotlight.Part("These are the station's grid locator, and its ITU and CQ zones.\n"
                        + "When QRZ.com gives no locator for the station, that box stays empty.\n"
                        + "Some stations have a wrong zone on their web page. A zone that the country does not have is not taken. "
                        + "The right zone stays in the box, and a yellow message tells you about it.",
                        TB_DXLocator, TB_ITUZone, TB_CQZone),
                    new WizardSpotlight.Part("In Comment, write your own words about the QSO.\n"
                        + "The lock keeps the same comment for the next QSOs.",
                        TB_Comment, LockComment_Btn),
                    new WizardSpotlight.Part("Is the other station on an island, a summit or in a park?\n"
                        + "Type its IOTA, SOTA, POTA or WWFF reference here. Or press the small arrow in an empty box "
                        + "and pick it from the list.",
                        TB_Iota, TB_SotaRef, TB_PotaRef, TB_WwffRef),
                    // MY OWN activation, not the other station's (his rule, 2026-12-22: it goes out as MY_SIG).
                    new WizardSpotlight.Part("Activity is for you, when you are in a park, a castle, a lighthouse or another special place yourself.\n"
                        + "Choose the program here, and write your own reference in the box beside it. "
                        + "For WWFF, POTA and COTA, the small arrow in that box opens a list.\n"
                        + "The box turns red when it needs a look, for example when your park is far from your locator.",
                        CB_ActivitySig, TB_ActivitySigInfo),
                    new WizardSpotlight.Part("Add saves the QSO in your log.\n"
                        + "F1 does the same, while the CW Keyer is closed.", AddBtn),
                    new WizardSpotlight.Part("Clear empties the boxes, and nothing is saved.\n"
                        + "F9 does the same, while the CW Keyer is closed.", ClearBtn),
                    new WizardSpotlight.Part("Spot tells other hams about this station on the DX Cluster.\n"
                        + "A small window opens first, with the callsign from the DX Callsign box. If the box is empty, it "
                        + "takes your last QSO, when it is not older than 2 minutes.", Btn_Spot),
                    new WizardSpotlight.Part("Worked before shows the bands you worked this station on, in SSB, CW and DIGI. The bands go from 70 cm to 160 meters, and the dish is for satellite.\n"
                        + "The frame of each mode has its color: SSB is blue, CW is red and DIGI is purple.\n"
                        + "A green tick means you worked the station on this band. Yellow behind it means the QSO is also confirmed."
                        + (MatrixC.IsVisible ? "\nIn Tools > Options > User Interface you choose if it shows all modes, or only the mode you are using now."
                                             : "\nIt shows below these boxes when you tick it in Tools > Options > User Interface."),
                        MatrixC.IsVisible ? (FrameworkElement)MatrixC : TB_DXCallsign),
                    new WizardSpotlight.Part("This is the log table, with your QSOs.\n"
                        + "Click any column title to sort by it. Click Date to see the newest QSO on top again.\n"
                        + "Double-click a QSO to change it in the boxes above. Add becomes Update, and Clear becomes Exit.\n"
                        + "Right-click a QSO to open its QRZ.com page, edit it, copy it, export it or delete it.\n"
                        + "Right-click also has Choose Columns, to pick which columns you see.\n"
                        + "White on black marks a deleted country, one that no longer counts.",
                        QSODataGrid),
                    new WizardSpotlight.Part("Qso/Hour shows how many QSOs you made in the last 60 minutes.\n"
                        + "It changes when you save or delete a QSO, and by itself every minute.\n"
                        + "Press the words Qso/Hour to see a graph of the last 24 hours, with day and night behind it. Move "
                        + "the mouse over the graph to read the number at any time.",
                        QsoRateFrame),
                    new WizardSpotlight.Part("Undo takes back your last change or delete of a QSO."
                        + (undo ? "" : "\nThe button shows here when there is something to take back."),
                        undo || !ActivityRow.IsVisible ? (FrameworkElement)Btn_UndoMain : ActivityRow),
                    new WizardSpotlight.Part("Try Again holds the stations you put aside to come back to later."
                        + (again ? "" : "\nThe button shows here when there is one on the list."),
                        again || !ActivityRow.IsVisible ? (FrameworkElement)Btn_TryAgain : ActivityRow),
                    new WizardSpotlight.Part("When a click in the log or in the Cluster has moved your radio, the round arrow "
                        + "takes you back to where you were."
                        + (radioUndo ? "" : "\nIt shows below this name when there is a place to go back to."),
                        radioUndo ? (FrameworkElement)MainUndoIconGrid : L_ExchangeLabel),
                }, done, lost);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); lost?.Invoke(); }
        }

        // THE CLUSTER WINDOW ITSELF (his request, 2026-12-14). Hidden before the tour = hidden again after it;
        // neither "Visible" in the options nor "was minimized" is changed by it. KEEP IN STEP with the Subs of the
        // wizard's "Cluster Window" step.
        internal void TourClusterWindow(Action done, Action lost = null)
        {
            bool wasMinimized = Properties.Settings.Default.ClusterWindowMinimized;
            TourOwnWindow(() => clusterWindow, () =>
            {
                Properties.Settings.Default.ClusterWindowMinimized = false;   // a minimized one cannot be shown to him
                GenerateNewClusterWindow();
            }, () =>
            {
                clusterWindow?.Close();
                Properties.Settings.Default.ClusterWindowMinimized = wasMinimized;
                SettingsFlush.RequestSave();
            }, w =>
            {
                var iconRow = clusterUndoButton?.Parent as Panel;
                var gear = iconRow?.Children.OfType<Button>().FirstOrDefault(b => b != clusterUndoButton);
                return new[]
                {
                    new WizardSpotlight.Part("The Cluster shows the stations other hams report now.\n"
                        + "Double-click a spot: your radio goes to it, and its callsign goes into the DX Callsign box.\n"
                        + "Rest the mouse on a callsign to see its QRZ card. Click it to open its page on QRZ.com.",
                        clusterSpotsGrid),
                    new WizardSpotlight.Part("Right-click a spot to put it on the \"Try Again\" list or on your Alerts list.\n"
                        + "Click a column's title to sort by it.",
                        clusterSpotsGrid),
                    // Short parts: this window can be low, and a tall bubble would not fit in it.
                    new WizardSpotlight.Part("This shows what the colours mean. The two numbers show how many new and how many unconfirmed "
                        + "entities are in the list now.\n"
                        + "A green background means the spot is on your radio's frequency.",
                        clusterLegendPanel),
                    new WizardSpotlight.Part(CallsignLetters, clusterSpotsGrid),
                    new WizardSpotlight.Part(CallsignMarksSaid, clusterSpotsGrid),
                    new WizardSpotlight.Part("Tick the bands you want to see. The red number shows how many spots the band has now.\n"
                        + "Rest the mouse on a band to see only its spots for a moment.\n"
                        + "Right-click a band to change its colour.",
                        clusterBandSelectorPanel),
                    new WizardSpotlight.Part("Tick the modes you want to see.\n"
                        + "In the list, SSB is blue, CW is red and the digital modes are purple.", clusterModeSelectorPanel),
                    new WizardSpotlight.Part("Selected shows the bands you ticked.\n"
                        + "All Bands shows every band.\n"
                        + "Active Band shows only the band your radio is on.",
                        clusterBandFilterPreSelectedBtn, clusterBandFilterAllBtn, clusterBandFilterActiveBtn),
                    new WizardSpotlight.Part("Live Scale shows the spots of your band, by frequency. The line in the middle is your radio's "
                        + "frequency.\n"
                        + "Roll the mouse wheel over the list, or drag the list, to tune the radio.\n"
                        + "Click Live Scale again for the usual list.",
                        clusterLiveScaleBtn),
                    new WizardSpotlight.Part("Last sets how old a spot may be, in minutes. Older ones leave the list.\n"
                        + "The orange number shows how many spots are in the list now.",
                        clusterLastMinutesFilterPanel, clusterSpotCountBadge),
                    new WizardSpotlight.Part("Latest shows only the newest spot of each callsign on each band.", clusterLatestBtn),
                    new WizardSpotlight.Part("The round arrow takes your radio back to where it was before you went to a spot.\n"
                        + "It is gray when there is nothing to take back.",
                        clusterUndoButton),
                    new WizardSpotlight.Part("The bell is for the spots you want to be told about. The number shows how many things you wait "
                        + "for.\n"
                        + "Click it to open the Alerts window.\n"
                        + "Right-click it to turn all the alerts off, and again to turn them on. The bell is gray while they are off.",
                        clusterAlertsBtn),
                    new WizardSpotlight.Part("Only shows nothing but the spots on your Alerts list. The button is blue while it is on.\n"
                        + "Click it again to see all the spots.",
                        clusterOnlyAlertsBtn),
                    new WizardSpotlight.Part("This is the state of the sun and the radio waves, from NOAA. It is read once an hour.\n"
                        + "For A and K, lower is better. For SFI, higher is better.",
                        _propagationFrame),
                    new WizardSpotlight.Part("The gear opens the settings of the Cluster. The next step shows them.",
                        gear ?? (FrameworkElement)clusterUndoButton),
                    new WizardSpotlight.Part("The arrow keeps this window on top of the others. Click it again to stop that.",
                        FindVisualChild<KeepOnTopButton>(w)),
                };
            }, done, lost);
        }

        // THE MACRO BUTTONS (his request, 2026-12-10): the four Msg buttons, the CQ / ANS choice (CW only),
        // the macro set in the title, and the two windows they are written in - the Macros Editor (CW)
        // and Audio Messages (the SSB recordings). KEEP IN STEP with the step's Subs in the wizard.
        internal void TourMacroButtons(Action done, Action lost = null)
        {
            try
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                var parts = new List<WizardSpotlight.Part>
                {
                    new WizardSpotlight.Part("These are the four macro buttons, Msg1 to Msg4. They are also on F5 to F8 while the CW Keyer is "
                        + "closed.\n"
                        + "Click one to send it: your voice message in SSB, its CW text in CW, and its RTTY text in RTTY.\n"
                        + "Right-click one to change it.",
                        PlayCommandsBorder),
                    // The repeating message (his request, 2026-12-20) - see MainWindow.MsgRepeat.
                    new WizardSpotlight.Part("Hold a button for 1 second and its message repeats, in SSB and in CW.\n"
                        + "The button pops up when the repeat starts. Big green numbers count down to the next transmit.\n"
                        + "PTT, Esc, Space or the same button stops it.\n"
                        + "On the keyboard, hold F5 in SSB, or the key of a CQ macro in CW.",
                        PlayCommandsBorder),
                    new WizardSpotlight.Part("This button is for CW. With CQ, the four buttons call CQ. With ANS, they answer somebody else's CQ.",
                        MsgSetToggle),
                    // On the bar only at times (CwLiteKeyer), so its words say when, as Record QSO's do.
                    new WizardSpotlight.Part(() => "This is the CW line. Type here and your radio sends it as you type. Esc stops it."
                        + (cwLiteKeyer != null && cwLiteKeyer.IsVisible ? ""
                           : "\nIt shows above these buttons in CW, while the CW Keyer window is closed."),
                        cwLiteKeyer != null && cwLiteKeyer.IsVisible ? (FrameworkElement)cwLiteKeyer : PlayCommandsBorder),
                    new WizardSpotlight.Part("This is the macro set the CW buttons send from.\n"
                        + "Click it to pick another set. Right-click it to edit the macros.",
                        TitleMacroSetTag),
                };
                // THE MACROS EDITOR. A dialog (its Save and Cancel answer as a dialog does), so it is opened
                // as one - a moment later, so this part has finished first; the tour then runs inside it.
                AddGuidedWindowPart(parts, PlayCommandsBorder, null, "The Macros Editor opens.", () =>
                {
                    var editor = new CwMacroEditorWindow(this,
                        n => GetCwMessageTextIn(false, n),
                        (n, text) => { SetCwMessageTextIn(false, n, text); UpdateMessageButtonLabels(); });
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            if (editor.ShowDialog() != true) return;
                            UpdateMessageButtonLabels();
                            if (cwKeyboard != null) cwKeyboard.ReloadButtonTexts();
                        }
                        catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }));
                    return (editor, true);
                }, w => MacrosEditorParts((CwMacroEditorWindow)w));
                // AUDIO MESSAGES: the SSB recordings. Its own window (not a dialog); one already open is left open.
                AddGuidedWindowPart(parts, PlayCommandsBorder, null, "The Audio Messages window opens, with your voice messages for SSB.", () =>
                {
                    bool mine = _audioMessagesWindow == null;
                    OpenAudioMessagesWindow(1);
                    return (_audioMessagesWindow, mine);
                }, w => AudioMessagesParts((AudioMessageManagerWindow)w));
                // RECORD QSO AND PLAY (his request, 2026-12-13). They are on the screen only in SSB; otherwise the
                // Msg buttons they stand above are lit instead, so the tour does not pass over them without a
                // word. A grey one says why, as its tooltip does; the others say what a click does when it is grey.
                bool shown = QsoAudioBar.IsVisible;
                Func<Button, string, string> state = (b, why) =>
                    shown && IsQsoGrey(b) ? "\n" + why.Replace("Gray: ", "It is gray: ")
                    : (shown ? "" : "\nIt shows above these buttons in SSB.")
                      + "\nIf it is gray, click on it: the setting it needs opens, in a red frame.";
                parts.Add(new WizardSpotlight.Part(() => "Record QSO records what you hear from the radio.\n"
                    + "Press it again to stop, then choose where to save it." + state(Btn_QsoRecord, QsoRecordGrey),
                    shown ? (FrameworkElement)Btn_QsoRecord : PlayCommandsBorder));
                parts.Add(new WizardSpotlight.Part(() => "PLAY sends a recording on the air, or plays it to you on your speakers.\n"
                    + "With Transmit file, you first hear the recordings on your speakers. Nothing goes on the air until you press Transmit.\n"
                    + "Press it again, or Esc, to stop." + state(Btn_QsoPlay, QsoPlayGrey),
                    shown ? (FrameworkElement)Btn_QsoPlay : PlayCommandsBorder));
                WizardSpotlight.Show(this, parts.ToArray(), () =>
                {
                    if (WizardSpotlight.Ending == WizardSpotlight.End.Ok) Reviewed("CwMacrosReviewed", "SsbMessagesReviewed");
                    done?.Invoke();
                }, lost);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); lost?.Invoke(); }
        }

        internal static WizardSpotlight.Part[] AudioMessagesParts(AudioMessageManagerWindow am) => new[]
        {
            new WizardSpotlight.Part("Choose where the Msg buttons play from in SSB: your recordings on this computer, or the messages "
                + "stored in the radio.",
                am.WizSource),
            new WizardSpotlight.Part("Choose your microphone here, see how loud it is now, and set its level.",
                am.WizMic),
            new WizardSpotlight.Part("These are the four messages. Press Record, speak, then press Stop. Play lets you hear it first.\n"
                + "Clear empties the button; the sound file stays on your disk. The folder button plays your "
                + "sound files one after the other, so you can choose another one.\n"
                + "Rename Button gives the button your own name.",
                am.WizRows),
            new WizardSpotlight.Part("Choose the speakers you hear it on, the sound card to the radio and its level. Choose also how "
                + "the transmitter goes on: by CAT, by a COM port, or by the radio's VOX.\n"
                + "PLAY stays gray until the sound card to the radio is chosen here.",
                am.WizOuts),
            new WizardSpotlight.Part("The ? explains how the sound gets to your radio.",
                am.WizWhat),
        };

        internal static WizardSpotlight.Part[] SoundBrowserParts(SoundBrowserWindow sb) => new[]
        {
            new WizardSpotlight.Part("This is the sound browser. Every Browse button for a sound opens it.\n"
                + "Press the down and up arrow keys, or click a sound, and you hear it. The Space key stops it, or plays it again.",
                sb.List, sb.WizKeys),
            new WizardSpotlight.Part("Choose another folder here, or press Other Folder.\n"
                + "Find My Sounds finds the MP3 files on your computer, and the WAV files in Music, Documents, Desktop and Downloads.\n"
                + "Tick MP3 files or WAV files to choose what you see.",
                sb.WizFolders, sb.WizKinds),
            new WizardSpotlight.Part("When you like a sound, press OK. Cancel changes nothing.",
                sb.WizButtons),
        };

        internal static WizardSpotlight.Part[] MacrosEditorParts(CwMacroEditorWindow ed) => new[]
        {
            new WizardSpotlight.Part("This is the Macros Editor. Its title is CW Macros, and it holds every CW macro.\n"
                + "The folder tabs are the macro sets. Click a tab to see its set, or click + to add a set.\n"
                + "The keys send from the set with the check mark. Press Active to choose another one.",
                ed.WizFolders),
            new WizardSpotlight.Part("These are the CW Keyer's keys, F1 to F12, and the ; and ' keys under them.\n"
                + "General holds the button text and the macro for everyday use. Contest holds the Run and S&P "
                + "macros.\n"
                + "Drag a blue key up or down to move its row.",
                ed.WizKeyerTable),
            new WizardSpotlight.Part("This button gives you ready contest texts for F1 to F12, to accept or change.",
                ed.WizStandard),
            new WizardSpotlight.Part("This is the wait between two repeats, 1 to 60 seconds. It is used in CW and in SSB.",
                ed.WizRepeat),
            new WizardSpotlight.Part("These are the four Msg buttons of the main window. One group is for when you call CQ, and the "
                + "other is for when you answer a CQ.\n"
                + "The CQ / ANS button on the main window picks the group.",
                ed.WizMsgTable),
            // His request, 2026-12-03: a color for each key. The little square at the end of every macro box.
            new WizardSpotlight.Part("The small square at the end of a macro box is the color of that key.\n"
                + "Click it to set or paste a color. Right-click it to copy the color, or to go back to the standard one.",
                ed.WizKeyerTable, ed.WizMsgTable),
            new WizardSpotlight.Part("These are the shortcuts, like your callsign or his.\n"
                + "Click one to put it in the macro box you are in.",
                ed.WizShortcuts),
            // The signs of 2026-12-12 and 13 (his request, 2026-12-13).
            new WizardSpotlight.Part("AR, BT, SK and AS are each sent as one sign, with no gap between the letters.\n"
                + "Use the one-key sign or the long form. They send the same.",
                ShortcutRows(ed, "<AR>", "<AS>")),
            new WizardSpotlight.Part("> makes the CW 1 WPM faster from there on, and < makes it 1 WPM slower.\n"
                + "For example, >>5NN<< sends 5NN faster by 2 WPM. After the macro your own speed is back.",
                ShortcutRows(ed, "1 WPM faster", "1 WPM faster")),
            new WizardSpotlight.Part("^ joins the letters after it, up to the next space: ^VE sends VE as one sign.",
                ShortcutRows(ed, "joins letters", "joins letters")),
            new WizardSpotlight.Part("With Short numbers, 0 is sent as T and 9 as N, so 003 goes out as TT3.\n"
                + "Your log keeps the full number.",
                ed.WizShortNumbers),
            new WizardSpotlight.Part("When Ask is ticked, the CQ button first sends this text, to ask if the frequency is free.\n"
                + "It asks only after your radio has moved to another frequency.",
                ed.WizQrl),
            new WizardSpotlight.Part("Nothing is kept until you press Save. Cancel throws the changes away.",
                ed.WizSave),
        };

        // The lines of the Shortcuts list from one to another, found by the start of their explanation.
        private static FrameworkElement[] ShortcutRows(CwMacroEditorWindow ed, string from, string to)
        {
            var found = new List<FrameworkElement>();
            Action<DependencyObject> look = null;
            look = e =>
            {
                if (e is TextBlock t && t.Parent is Grid g && Grid.GetColumn(t) == 2
                    && (t.Text.StartsWith(from, StringComparison.Ordinal) || t.Text.StartsWith(to, StringComparison.Ordinal)))
                    found.AddRange(g.Children.OfType<FrameworkElement>().Where(c => Grid.GetRow(c) == Grid.GetRow(t)));
                foreach (var child in LogicalTreeHelper.GetChildren(e).OfType<DependencyObject>()) look(child);
            };
            look(ed.WizShortcuts);
            return found.Count > 0 ? found.ToArray() : new[] { ed.WizShortcuts };
        }

        // THE MAP (his request, 2026-12-10). The map is a web page in a window of its own, laid over the
        // main window when pinned, so its buttons cannot be lit one by one: the bubble names them, and the
        // light is on the map's place. Shown for the tour if it was hidden, and hidden again after.
        internal void TourMap(Action done, Action lost = null)
        {
            try
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                if (_mapWindow == null) { lost?.Invoke(); return; }
                bool opened = !_mapWindow.IsVisible;
                if (opened) ShowMapWindow();
                // The page frames the buttons each part is about (WizardMark); the frames go with the tour.
                Action<string> mark = ids => { try { _mapWindow?.Map?.WizardMark(ids); } catch (Exception swallowed) { Log.Swallow(swallowed); } };
                Action close = () =>
                {
                    mark("");
                    try { if (opened && _mapWindow != null && _mapWindow.IsVisible) _mapWindow.HideMap(); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                };
                Func<FrameworkElement> floating = () => _mapWindow != null && _mapWindow.IsVisible && !_mapWindow.IsPinned ? _mapWindow : null;
                Func<string, Func<string>> say = text => () =>
                    (floating() != null ? "The map floats in its own window now. The pin in its corner puts it back here.\n" : "") + text;
                Action go = () => WizardSpotlight.Show(this, new[]
                {
                    new WizardSpotlight.Part(say("The map shows the path from you to the DX station, and its distance at the bottom right.\n"
                        + "When Plot spots on map is ticked in Cluster Settings, the spots are dots. Rest the mouse on one "
                        + "to read it, or click it to tune your radio to it."), MapPinArea) { Above = floating, Enter = () => mark("distance-stack") },
                    new WizardSpotlight.Part(say("At the bottom left, the home button takes the map back to your home, and the list sets how far "
                        + "the map reaches.\n"
                        + "On the round map with spots, Auto Zoom (top left) fits all the spots in view.\n"
                        + "Right-click outside the round map to choose the color there."), MapPinArea)
                        { Above = floating, Enter = () => mark("radius-stack,autozoom-wrap") },
                    new WizardSpotlight.Part(say("At the top right, the map button goes round Flat, Polar and 4X (the map of Israel).\n"
                        + "The pin beside it keeps the map here on the main window. Click it to let the map float.\n"
                        + "View > Map shows or hides the map."), MapPinArea) { Above = floating, Enter = () => mark("proj-btn,hl-pin-btn") },
                    new WizardSpotlight.Part(say("If you have an antenna rotator, the Polar map shows where your antenna looks, with a yellow line and a "
                        + "number.\n"
                        + "Drag the yellow circle to turn the antenna. Or type a callsign and click its short path or its long path at the top left."),
                        MapPinArea) { Above = floating, Enter = () => mark("hl-rotor-az,az-only") },
                }, () => { close(); done?.Invoke(); }, () => { close(); lost?.Invoke(); });
                if (opened) Dispatcher.BeginInvoke(go, System.Windows.Threading.DispatcherPriority.ContextIdle);
                else go();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); lost?.Invoke(); }
        }

        // A TOUR ON A WINDOW OF ITS OWN (the CW Keyer, the CW Decoder). Opened for the tour if it was
        // closed, and closed again after it (shut); one that was open is left open.
        private void TourOwnWindow(Func<Window> get, Action open, Action shut, Func<Window, WizardSpotlight.Part[]> partsOf,
            Action done, Action lost)
        {
            try
            {
                bool mine = get() == null;
                if (mine) open();
                var win = get();
                if (win == null) { lost?.Invoke(); return; }
                if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal;
                win.Activate();
                Action close = () => { if (mine) { try { shut(); } catch (Exception swallowed) { Log.Swallow(swallowed); } } };
                Action go = () => win.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (!win.IsVisible) { close(); lost?.Invoke(); return; }
                        WizardSpotlight.Show(win, partsOf(win), () => { close(); done?.Invoke(); }, () => { close(); lost?.Invoke(); });
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); close(); lost?.Invoke(); }
                }), System.Windows.Threading.DispatcherPriority.ContextIdle);
                if (win.IsLoaded) go();
                else
                {
                    RoutedEventHandler once = null;
                    once = (s, e) => { win.Loaded -= once; go(); };
                    win.Loaded += once;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); lost?.Invoke(); }
        }

        // THE CW KEYER (his request, 2026-12-10). Closed again by the program, so whether it opens at the
        // next start stays as it was.
        internal void TourCwKeyer(Action done, Action lost = null)
        {
            bool wasOpenAtStart = Properties.Settings.Default.CwKeyerWindowWasOpen;
            TourOwnWindow(() => cwKeyboard, () => OpenCwKeyboard(), () =>
            {
                CloseCwKeyboardByProgram("the Setup Wizard's tour of it ended");
                RememberCwKeyerOpen(wasOpenAtStart);
            }, w =>
            {
                var k = (CwKeyboardWindow)w;
                return new[]
                {
                    new WizardSpotlight.Part("This is the CW Keyer. Type here and your radio sends it in CW.\n"
                        + "Ctrl+K opens and closes this window.", k.WizSendLine),
                    new WizardSpotlight.Part("The arrow keeps this window on top of the others. Click it again to stop that.",
                        k.WizOnTop),
                    new WizardSpotlight.Part("Hold the mouse down on this key to send by hand, like a straight key.\n"
                        + "It works only when CW via is a COM port.", k.WizHandKey),
                    new WizardSpotlight.Part("This shows what has been sent, in blue.", k.WizHistory),
                    new WizardSpotlight.Part("These are twelve macro buttons. They are also on F1 to F12.\n"
                        + "Click one to send its text. Right-click one to change it.", k.WizButtons),
                    new WizardSpotlight.Part("Gen, Run and S&P choose which macros the buttons hold.\n"
                        + "Gen is for your everyday macros. Run is for when you call CQ. S&P is for when you answer others.\n"
                        + "In Run and S&P, Enter with nothing typed sends the next macro of the QSO.", k.WizEsm),
                    new WizardSpotlight.Part("With Type, each letter goes out as you type it.\n"
                        + "With Enter, the whole line goes out when you press Enter.", k.WizSendMode),
                    // The button is there only once the radio has told its break-in; until then the light is on
                    // the place beside it, and the words say so.
                    new WizardSpotlight.Part("BK-IN is your radio's break-in. Click it for the next setting.\n"
                        + "With break-in off, CW sent from here does not go on the air."
                        + (k.WizBreakIn.IsVisible ? "" : "\nThe button shows to the left of the speed when your radio tells its break-in."),
                        k.WizBreakIn.IsVisible ? k.WizBreakIn : k.WizSpeed),
                    new WizardSpotlight.Part("This is your radio's keyer speed. Roll the mouse wheel over it to change it.\n"
                        + "With many radios, the speed knob on the radio changes it too.", k.WizSpeed),
                    new WizardSpotlight.Part("This is the macro set the buttons send from. Click it to pick another, or right-click it to edit "
                        + "the macros.\n"
                        + "The gear opens the keyer's settings and its keys.", k.WizFolder, k.WizGear),
                };
            }, done, lost);
        }

        // What the look of a callsign says (CallsignLook), for the tours of the Cluster Alerts and of the CW
        // Decoder: the same look in both, so the same words (his request, 2026-12-14).
        // In TWO short parts: in one, the bubble was taller than his decoder window and its buttons were cut off
        // (his screenshot, the same day).
        internal const string CallsignLetters =
              "Red is a new entity that you never worked.\n"
            + "Orange is an entity you worked, but it is not confirmed on LoTW.\n"
            + "Blue is a station you worked before, on this band and in this mode.\n"
            + "Dark green is a new station in an entity you worked before.";
        // A part of its own: at the end of the colours nobody saw that a window opens (his report, the same day).
        internal const string StationWindowSaid =
              "Put the mouse on a callsign confirmed by QRZ.com, and a window opens with the station's info:\n"
            + "why it has its colours, its name, photo, town and country, and the azimuth to it.\n"
            + "It closes when the mouse leaves the callsign.\n"
            + "An example is open now, with an invented station.";
        internal const string CallsignMarksSaid =
              "A yellow background means the station uses LoTW.\n"
            + "A red star means you worked it before, but not on this band or not in this mode.\n"
            + "A purple frame means it is on your Alerts list. A green frame means you need it for a "
            + "certificate. A yellow frame means it is a DXpedition.";

        // THE CW DECODER (his request, 2026-12-10). Closed again by the program, as the keyer is.
        internal void TourCwDecoder(Action done, Action lost = null)
        {
            bool wasOpenAtStart = Properties.Settings.Default.CwDecodeWindowWasOpen;
            TourOwnWindow(() => cwDecodeWindow, () => OpenCwDecodeWindow(), () =>
            {
                CloseCwDecodeByProgram("the Setup Wizard's tour of it ended");
                RememberCwDecodeOpen(wasOpenAtStart);
            }, w =>
            {
                var d = (CwDecodeWindow)w;
                return new[]
                {
                    new WizardSpotlight.Part("The CW Decoder listens to your radio and reads the CW.\n"
                        + "The waterfall shows the sound, with your pitch marked in red.\n"
                        + "Ctrl+D opens and closes this window.", d.WizWaterfall),
                    new WizardSpotlight.Part("The arrow keeps this window on top of the others. Click it again to stop that.",
                        d.WizOnTop),
                    new WizardSpotlight.Part("This is what the other station is sending.\n"
                        + "Double-click a callsign in it to put it in the DX Callsign box.\n"
                        + "A report, like 5NN, is purple. Double-click it to put it in the RST-R box.", d.WizTexts),
                    new WizardSpotlight.Part("Each letter shows at once. About 3 seconds later the AI decoder reads it too.\n"
                        + "Bold letters are confirmed or corrected by the AI decoder. The newest ones may still change for a few seconds. Grey letters are not confirmed.\n"
                        + "White on blue means it looks like a callsign, but QRZ.com has not confirmed it. Right-click it to "
                        + "check it.", d.WizTexts),
                    new WizardSpotlight.Part("A callsign confirmed by QRZ.com looks as it does in the Cluster.\n"
                        + CallsignLetters, d.WizTexts),
                    new WizardSpotlight.Part(CallsignMarksSaid, d.WizTexts),
                    new WizardSpotlight.Part(StationWindowSaid, d.WizTexts)
                        { Enter = () => QrzCallsignWindow.ShowSample(d), Leave = QrzCallsignWindow.CloseSample },
                    new WizardSpotlight.Part("This shows just what your radio's filter lets through.\n"
                        + "Click a station on it and the radio moves it onto your pitch.", d.WizSpectrum),
                    new WizardSpotlight.Part("Auto tune moves a station heard steadily near your pitch onto it by itself.\n"
                        + "Click your pitch to change it.", d.WizAuto, d.WizPitch),
                    new WizardSpotlight.Part("When the loudspeaker is on, a callsign that QRZ.com confirms is said aloud.\n"
                        + "Click it to turn that on or off.", d.WizSay),
                    new WizardSpotlight.Part("The lamp shows the sound level. Grey means no sound, green means a good level, and red means too "
                        + "loud.\n"
                        + "Beside it are the speed and the note being read.", d.WizLevel),
                    new WizardSpotlight.Part("Save text writes each row to a file, with its time. Press it again to stop.\n"
                        + "The folder button opens the saved files.\n"
                        + "Clear empties the text.", d.WizSave, d.WizClear),
                    new WizardSpotlight.Part("The gear opens the decoder's settings.", d.WizGear),
                };
            }, done, lost);
        }

        // RADIO SETUP (his request, 2026-12-26), with its Find my radio. The window is there only for some
        // radios: with no radio chosen, or another one, one card on the Tools menu says so instead.
        internal void TourRadioSetup(Action done, Action lost = null)
        {
            try
            {
                if (_radioSetupWindow == null)
                {
                    string rig = Rig == null ? null : NormalizeRigType(Rig.RigType);
                    if (string.IsNullOrWhiteSpace(rig)) rig = NormalizeRigType(ReadOmniRigRigTypeFromFile(Properties.Settings.Default.SelectedOmniRig2));
                    if (string.IsNullOrWhiteSpace(rig) || RadioSetupModels.For(rig) == null)
                    {
                        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                        Activate();
                        WizardSpotlight.Show(this, new[]
                        {
                            new WizardSpotlight.Part("Radio Setup is in the Tools menu. It shows your radio's settings on one page, and it can find your radio's COM port and speed.\n"
                                + "It works with these radios: " + string.Join(", ", RadioSetupModels.All.Select(m => m.Name).OrderBy(n => n)) + ".\n"
                                + (string.IsNullOrWhiteSpace(rig)
                                    ? "No radio is chosen yet. Choose yours in " + (Hamlib.InUse ? "Tools > Options > General." : "Tools > Open OmniRig.")
                                    : "Your radio is the " + rig + ", so there is no Radio Setup for it yet."),
                                RadioSetupMenuItem.Parent as FrameworkElement),
                        }, done, lost);
                        return;
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); lost?.Invoke(); return; }
            TourOwnWindow(() => _radioSetupWindow, () => RadioSetupMenuItem_Click(null, null), () => _radioSetupWindow?.Close(), w =>
            {
                var r = (RadioSetupWindow)w;
                return new[]
                {
                    new WizardSpotlight.Part("Radio Setup shows your radio's settings on one page. You open it from the Tools menu.\n"
                        + "What you change here changes in the radio at once, and a knob you turn on the radio moves here too.\n"
                        + "Roll the mouse wheel over a slider to move it one step. A blue switch is on.\n"
                        + "Noise blanker and Noise reduction are switches above their sliders. A slider with a gray handle does nothing now, for example because its switch is off.", r.WizSettings),
                    new WizardSpotlight.Part("Find my radio finds your radio's COM port and speed for you. First switch the radio on and connect its " + r.Model.Cable + ".\n"
                        + "If the radio is connected already, they show at once. If it is not, HolyLogger tries every COM port at every speed until the radio answers.\n"
                        + "Nothing is changed before you choose.", r.WizConnection),
                    new WizardSpotlight.Part("When your radio is found, press Keep. HolyLogger puts its COM port and speed into " + (Hamlib.InUse ? "Hamlib" : "OmniRig") + " for you.\n"
                        + "A green dot means your radio is connected. A red dot means it is not.", r.WizConnection),
                    new WizardSpotlight.Part("Press Change speed if you want another speed.\n"
                        + (!r.Model.ChangesSpeed
                            ? "The speed of your radio is changed on the radio itself. HolyLogger shows you the steps, and then you press Look again."
                            : "Choose it from the list, and HolyLogger sets it in the radio and in " + (Hamlib.InUse ? "Hamlib." : "OmniRig.")), r.WizConnection),
                    new WizardSpotlight.Part("A Setup Profile keeps the radio's settings under a name, for example one for SSB and one for CW.\n"
                        + "Press Save as to make one from the radio as it is now.\n"
                        + "To use it, choose it from the list and press Send to radio. The last one you used is chosen when the window opens.", r.WizProfiles),
                    new WizardSpotlight.Part("This is what your radio does now: its mode, its frequency and the signal it hears.\n"
                        + "While you transmit, the bar shows the " + (r.Model.TransmitMeter == "SWR" ? "SWR" : "power") + ".", r.WizNow),
                    new WizardSpotlight.Part("A button with a red frame transmits.\n"
                        + "Stop transmitting puts your radio back to receive at once.", r.WizStop),
                    new WizardSpotlight.Part("These voice messages are kept in the radio itself.\n"
                        + "Choose a number, then press Play to send it once, or Repeat to send it again and again. Press the same button again to stop.\n"
                        + "If a red line says that the radio is in another mode, press Change to SSB beside it."
                        + (r.Model.RecordVoice != null ? "\nRecord makes a new one with the radio's microphone." : ""), r.WizVoice),
                }.Take(r.WizVoice == null ? 7 : 8).ToArray();     // the last card only for a radio that has voice messages
            }, done, lost);
        }

        // THE MAIN WINDOW'S MENUS (his request, 2026-12-09). One part per menu: the wizard opens it,
        // its name is lit, the open list stands bright above the dimmed window, and the bubble - kept
        // clear of the list - says what the menu is for. Every item carries its own tooltip, so the
        // bubble sends him there for the detail instead of naming all sixty of them.
        internal void TourMenus(Action done, Action lost = null)
        {
            try
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                var menu = (ViewLogsMenuItem.Parent as FrameworkElement)?.Parent as Menu;
                if (menu == null) { lost?.Invoke(); return; }
                // LOOK, DON'T OPEN (his ruling, 2026-12-10): during the tour a click on an item does nothing
                // - every item behaves differently, and the tour came apart. An item whose window matters
                // (Log Manager) has its own guided part instead, and a click on it goes there.
                const string hover = "\nRest the mouse on an item to read what it does. Items do not open during the tour.";
                var says = new Dictionary<string, string>
                {
                    { "File", "The File menu is for your logs. It has the Log Manager, Import ADIF, export to ADIF, Cabrillo or CSV, Send Log to IARC, "
                        + "backups and restore, Google Drive Sync, Compact the Database, the reports folder, Profile Manager and Exit.\n"
                        + "Import ADIF takes the QSOs from an ADIF file. It asks you if they go into a new log or into the log that is open now.\n"
                        + "Before an export to ADIF, HolyLogger tells you if the log has mode names that are not official." },
                    { "View", "The View menu has the colors, the window layout and the other windows: Map, Cluster, Radio Control Panel, CW Keyer, "
                        + "CW and RTTY Decoders, Signboard, Timer, Matrix and Who Spotted Me.\n"
                        + "A green light at the end of a line means that this window is open now." },
                    { "Tools", "The Tools menu has Check My Settings (what is set and what is missing), this Setup Wizard, " + (Hamlib.InUse ? "Open Hamlib" : "Open OmniRig") + " (your radio and its COM port), Radio Setup (your radio's settings on one page), Audio Messages, "
                        + "Reset QSO Counter, Full-Log QRZ Service, Remove Duplicates, the upload queues, Log Workshop, Statistics and Options.\n"
                        + "Remove Duplicates finds the QSOs that are in the log twice. The one with more details stays, and it gets what only the other one has. "
                        + "Two QSOs with different submodes, such as PSK31 and PSK63, are two contacts, and both stay.\n"
                        + "Right-click an upload queue to view or clear it." },
                    { "Links", "The Links menu opens pages in your browser: your LoTW, eQSL, QRZ.com and Club Log pages, the HolyLogger and Omni-Rig pages, "
                        + "Grid / Square Map, HF Propagation Map (which bands are open now), HolyLogger On The Air and Sukkot uploaded logs." },
                    { "Help", "The Help menu has the User Manual, updates, Support, What's New, which radios can send CW "
                        + "or play a voice message, the HolyLogger site and About." },
                };
                var parts = new List<WizardSpotlight.Part>();
                foreach (var item in menu.Items.OfType<MenuItem>())
                {
                    // A hidden menu still gets its part (passed over when shown): the parts stay in the
                    // order of the wizard's sub-step list.
                    var it = item;
                    if (it == MyChannelsMenuItem)
                    {
                        // THE WINDOW ITSELF IS SHOWN (his request, 2026-12-09), so he sees how it looks.
                        // Opened by the tour, it is closed again when the tour moves on.
                        parts.Add(new WizardSpotlight.Part("My Favorite Channels is your own list of channels, with a name, a frequency and a mode for each. "
                            + "Double-click a channel to set the radio to it.\n"
                            + "This icon opens the window.", it)
                            {
                                Enter = () =>
                                {
                                    CloseAllMenus();
                                    if (_channelsWindow == null) { ShowChannelsWindow(); _wizardOpenedChannels = true; }
                                    else _channelsWindow.Activate();
                                },
                                Above = () => _channelsWindow,
                            });
                        continue;
                    }
                    if (!(it.Header is string name) || !says.TryGetValue(name, out string say)) continue;
                    parts.Add(new WizardSpotlight.Part(say + hover, it)
                    {
                        Enter = () => { CloseAllMenus(); it.IsSubmenuOpen = true; _tourReopen = () => it.IsSubmenuOpen = true; },
                        Above = () => PopupOf(it),
                    });
                    if (name == "View") { AddWindowLayoutPart(parts, it); AddLogColumnsPart(parts, it); AddSpottedPart(parts, it); }
                    if (name == "Help") AddSupportParts(parts, it);
                    if (name == "File") { AddLogManagerPart(parts, it); AddProfileManagerPart(parts, it); }
                    if (name == "Tools") AddToolsWindowParts(parts, it);
                }
                if (parts.Count == 0) { lost?.Invoke(); return; }
                if (!_tourReopenHooked)
                {
                    // BACK FROM AN ITEM'S WINDOW (his report, 2026-12-10: he clicked Log Manager in the
                    // toured File menu, closed it, and the bubble was there with the menu shut): when the
                    // main window is in front again, the menu of the part shown opens again.
                    _tourReopenHooked = true;
                    Activated += (s, e) =>
                    {
                        var again = _tourReopen;
                        if (again == null || !WizardSpotlight.Running) return;
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            try { if (_tourReopen == again && WizardSpotlight.Running) { again(); WizardSpotlight.PlaceAgain(); } }
                            catch (Exception swallowed) { Log.Swallow(swallowed); }
                        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    };
                    // AN ITEM THAT OPENS NO WINDOW (a tick in View, a click beside the menu): the window
                    // never leaves the front, so the above never runs. The menu opens again a moment
                    // after it shut - if this window still has the front, the mouse is up, and the tour
                    // is on the same part. An item that opened a window is caught by Activated instead.
                    foreach (var top in menu.Items.OfType<MenuItem>())
                    {
                        // A click on an item while the menu tour is on it: nothing, or its guided part.
                        top.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((s, e) =>
                        {
                            if (_tourReopen == null || !WizardSpotlight.Running) return;
                            MenuItem hit = null;
                            for (var d = e.OriginalSource as DependencyObject; d != null && hit == null;
                                 d = d is Visual || d is System.Windows.Media.Media3D.Visual3D
                                     ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                                hit = d as MenuItem;
                            if (hit == null || hit == s || hit.HasItems) return;   // a menu header: works as always
                            e.Handled = true;
                            WizardSpotlight.Diary("menu item \"" + (hit.Header is TextBlock htb ? htb.Text : hit.Header) + "\" clicked during the tour" + (_tourGuided.ContainsKey(hit) ? " - its guided part" : " - disabled, said so"));
                            if (_tourGuided.TryGetValue(hit, out int part))
                                Dispatcher.BeginInvoke(new Action(() => WizardSpotlight.JumpTo(part)));
                            else
                                // Said, not silent (his request, 2026-12-10). The message takes the front;
                                // when it closes, the menu opens again (Activated).
                                Dispatcher.BeginInvoke(new Action(() => HolyMessageBox.Show(
                                    "This menu item is disabled during the wizard tour.", "Setup Wizard", HolyMsgType.Info, this)));
                        }), true);
                        // Which windows were open when the menu opened, and when an item in it was
                        // clicked - to tell a window an item OPENED from one it only brought forward.
                        top.SubmenuOpened += (s, e) =>
                        {
                            if (e.OriginalSource == s)
                                _windowsAtMenuOpen = new HashSet<Window>(Application.Current.Windows.OfType<Window>());
                        };
                        top.AddHandler(MenuItem.ClickEvent, new RoutedEventHandler((s, e) => _tourItemClickedAt = Environment.TickCount));
                        top.SubmenuClosed += (s, e) =>
                        {
                            if (e.OriginalSource != s) return;   // a submenu inside it, not the menu itself
                            var again = _tourReopen;
                            if (again == null || !WizardSpotlight.Running) return;
                            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                            t.Tick += (s2, e2) =>
                            {
                                t.Stop();
                                try
                                {
                                    if (_tourReopen != again || !WizardSpotlight.Running) return;
                                    if (Mouse.LeftButton == MouseButtonState.Pressed) return;
                                    if (!IsActive)
                                    {
                                        // An item that only BROUGHT FORWARD a window already open (his report,
                                        // 2026-12-10: View > Radio Control Panel with the panel open) - the main
                                        // window takes the front back, so the menu and the bubble show again; the
                                        // panel, owned by it, stays in view. A window the item OPENED, or a
                                        // dialog, is left alone: the menu comes back when it closes (Activated).
                                        var active = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive);
                                        bool broughtForward = active != null && _windowsAtMenuOpen != null && _windowsAtMenuOpen.Contains(active);
                                        if (!broughtForward || !IsEnabled || Environment.TickCount - _tourItemClickedAt > 2000) return;
                                        Activate();
                                    }
                                    if (menu.Items.OfType<MenuItem>().Any(m => m.IsSubmenuOpen)) return;
                                    again();
                                    WizardSpotlight.PlaceAgain();
                                }
                                catch (Exception swallowed) { Log.Swallow(swallowed); }
                            };
                            t.Start();
                        };
                    }
                }
                WizardSpotlight.Show(this, parts.ToArray(), () => { CloseAllMenus(); done?.Invoke(); },
                                     () => { CloseAllMenus(); lost?.Invoke(); });
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); lost?.Invoke(); }
        }

        private bool _wizardOpenedChannels;   // the menu tour opened My Favorite Channels, and closes it again
        private SupportMailWindow _wizardMail;  // the mail window the menu tour opened, closed again after

        // THE LOG MANAGER, SHOWN (his request, 2026-12-10: "very important, we shall not skip it"). Its
        // own part after the File menu: the tour opens the Log Manager and lights its parts one by one,
        // as a side trip on its window; at the end the window closes and the tour goes on. A click on
        // File > Log Manager during the tour comes here too (_tourGuided).
        private void AddLogManagerPart(List<WizardSpotlight.Part> parts, MenuItem file)
        {
            AddGuidedWindowPart(parts, file, ViewLogsMenuItem, "The Log Manager opens.",
                () =>
                {
                    // Without blocking (the menu item opens it as a dialog), so the bubble's buttons work.
                    CloseLogManager();
                    var w = new ViewLogsWindow(this, dal) { Owner = this };
                    w.Show();
                    return (w, true);
                },
                w =>
                {
                    var win = (ViewLogsWindow)w;
                    return new[]
                    {
                                    new WizardSpotlight.Part("This is the Log Manager, with all your logs. It can stay open while you log QSOs in the main window.\n"
                                        + "Double-click a log to open it. Right-click a log to rename it, delete it or copy it into another "
                                        + "log. A contest log's settings are there too.",
                                        win.LogsGrid),
                                    new WizardSpotlight.Part("These buttons create a new, empty log. It can be a regular log or a contest log.",
                                        win.Btn_NewRegularLog, win.Btn_NewContestLog),
                                    new WizardSpotlight.Part("Import ADIF takes QSOs from an ADIF file into a new log or the current one. It is in the File menu too.\n"
                                        + "Import Deleted Log brings back a log you deleted.",
                                        win.Btn_Import, win.Btn_ImportDeleted),
                                    new WizardSpotlight.Part("After Activate & Open Log, the program writes into the selected log.\n"
                                        + "Callsigns shows the station callsigns the log holds QSOs under.",
                                        win.Btn_Callsigns, win.Btn_Open),
                                    new WizardSpotlight.Part("Deleted Logs opens the folder where deleted logs are kept.\n"
                                        + "Copy QSO to... copies this log's new QSOs into another log as well.\n"
                                        + "Search In Log searches a log without opening it.\n"
                                        + "Log Fixer checks every QSO for errors and offers corrections.",
                                        win.Btn_DeletedLogs, win.Btn_CopySettings, win.Btn_Search, win.Btn_Verify),
                                    new WizardSpotlight.Part("Export the selected log to an ADIF or a Cabrillo file.\n"
                                        + "Export Cabrillo is gray when the log is not a contest log.",
                                        win.Btn_Adif, win.Btn_Cabrillo),
                                    new WizardSpotlight.Part("Extract Database to ADIF saves every log as its own ADIF file.\n"
                                        + "You choose the open database or a backup.",
                                        win.Btn_ExtractDb),
                                    // Begins with the button's own words (his request, 2026-12-10): "Database
                                    // synced" or "Database not synced".
                                    new WizardSpotlight.Part("\"" + win.SyncText.Text + "\" lets you sync the database "
                                        + "among your other computers.\n"
                                        + "Green means your logs are kept in step with Google Drive. "
                                        + "Red means they are only on this computer.\nPress it to set up Google Drive Sync.\n"
                                        + "The cloud on the main window shows it too. Blue with turning arrows means it is syncing now.\n"
                                        // Profile sync (2026-12-21): his profiles go with the logs, but in files of their own.
                                        + "Your profiles are kept in step on all your computers too, with your macros, your recorded messages and your eQSL accounts. "
                                        + "COM ports, sound cards and folders stay as they are on each computer.",
                                        win.Btn_Sync),
                    };
                });
        }

        // THE PROFILE MANAGER, SHOWN (2026-12-22, when its buttons were made new), after the Log Manager
        // and the same way. A click on File > Profile Manager during the tour comes here too.
        private void AddProfileManagerPart(List<WizardSpotlight.Part> parts, MenuItem file)
        {
            AddGuidedWindowPart(parts, file, ProfilesMenuItem, "The Profile Manager opens.",
                () =>
                {
                    // Without blocking (the menu item opens it as a dialog), so the bubble's buttons work.
                    var w = new ProfilesWindow(this);
                    w.Show();
                    return (w, true);
                },
                w =>
                {
                    var win = (ProfilesWindow)w;
                    return new[]
                    {
                                    new WizardSpotlight.Part("This is the Profile Manager. A profile is your whole setup, saved under a name. "
                                        + "It holds your settings, your logins and your macros.\n"
                                        + "The profile in use has the word Active beside it. Your changes are saved to it when you close HolyLogger, unless you untick Auto-save in Tools > Options > General.",
                                        win.LB_Profiles),
                                    new WizardSpotlight.Part("The green button activates the selected profile. HolyLogger closes and starts again with that setup.\n"
                                        + "The button below it stops using the active profile. Your settings stay as they are, and the profile is kept.",
                                        win.BTN_Switch, win.BTN_StopUsing),
                                    new WizardSpotlight.Part("Save your current settings as a new profile. It becomes the active profile.\n"
                                        + "Or store them in the selected profile. This replaces what that profile held before.",
                                        win.BTN_SaveAs, win.BTN_Update),
                                    new WizardSpotlight.Part("Rename the selected profile, or delete it. Your logs are not touched.\n"
                                        + "When Google Drive Sync is on, a deleted profile is also deleted on your other computers.",
                                        win.BTN_Rename, win.BTN_Delete),
                                    new WizardSpotlight.Part("Export saves the selected profile to a file. HolyLogger asks who the file is for.\n"
                                        + "The file for your other computer holds everything, also your passwords, so keep it to yourself.\n"
                                        + "The file for a friend has your colors and macros, but not your callsign and not your passwords.",
                                        win.BTN_Export),
                                    new WizardSpotlight.Part("Import loads a profile from such a file. HolyLogger then asks if you want to activate it.",
                                        win.BTN_Import),
                    };
                });
        }

        // THE LOG WORKSHOP AND STATISTICS, SHOWN (his request, 2026-12-10), after the Tools menu, the
        // same way as the Log Manager. Both need an open log; with none, their parts are passed over.
        private void AddToolsWindowParts(List<WizardSpotlight.Part> parts, MenuItem tools)
        {
            // THE UPLOAD QUEUES (his request, 2026-12-10): the Tools menu open, its four queue items
            // marked in yellow (a menu is its own window above the dim cover, so they cannot be lit the
            // way the boxes are). The mark comes off in CloseAllMenus, which every part runs first.
            var queues = new[] { SendQueueToEqslMenuItem, SendQueueToLotwMenuItem, UploadQueueToQrzMenuItem, UploadQueueToClublogMenuItem };
            int queuesAt = parts.Count;
            foreach (var q in queues) if (q != null) _tourGuided[q] = queuesAt;
            parts.Add(new WizardSpotlight.Part("The upload queues (marked in yellow) hold the QSOs waiting to be sent to eQSL, LoTW, QRZ Logbook "
                + "and Club Log. The number shows how many are waiting.\n"
                + "Click one to send them now. Right-click it to view the queue or clear it.", tools)
            {
                Enter = () =>
                {
                    CloseAllMenus();
                    Action open = () =>
                    {
                        tools.IsSubmenuOpen = true;
                        foreach (var q in queues)
                        {
                            if (q == null || _tourMarked.ContainsKey(q)) continue;
                            _tourMarked[q] = (q.ReadLocalValue(Control.BackgroundProperty), q.ReadLocalValue(Control.ForegroundProperty));
                            q.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF1, 0x76));
                            q.Foreground = Brushes.Black;   // readable on yellow in the dark schemes too
                        }
                    };
                    open();
                    _tourReopen = open;
                },
                Above = () => PopupOf(tools),
            });
            AddGuidedWindowPart(parts, tools, SearchMenuItem, "The Log Workshop opens.",
                () =>
                {
                    if (dal == null || !dal.HasActiveLog) return (null, false);
                    bool mine = searchWindow == null || !searchWindow.IsLoaded;
                    OpenSearchWindow();
                    return (searchWindow, mine);
                },
                w =>
                {
                    var win = (SearchWindow)w;
                    return new[]
                    {
                        new WizardSpotlight.Part("This is the Log Workshop, with the QSOs of your active log.\n"
                            + "Look for QSOs by callsign (Prefix, Suffix), country, band, mode, name, locator and more.\n"
                            + "The country list shows every country once. You can type the beginning of its name, or its number.\n"
                            + "Deleted countries, at the top of the country list, finds the QSOs with countries that no "
                            + "longer count.\n"
                            + "A country you choose is found by its number, so QSOs with another spelling of its name are found too.\n"
                            + "The State list has all the 50 states of the USA. After them come the states of other countries that are in your log.",
                            BorderOf(win.TB_Prefix)),
                        new WizardSpotlight.Part("Confirmed on finds the QSOs that are confirmed, or not, on LoTW, QRZ, eQSL, Club Log or by paper "
                            + "card.",
                            BorderOf(win.CB_Lotw)),
                        new WizardSpotlight.Part("Uploaded to finds the QSOs you have sent, or not yet sent, to each service.\n"
                            + "Paper sent finds the QSOs you sent a paper card for, or did not. To mark a card you sent, edit the QSO and tick Paper QSL sent.",
                            BorderOf(win.CB_UpLotw)),
                        new WizardSpotlight.Part("Pick dates if you like, then press Search.\n"
                            + "Any text finds a word in any field of the QSO, such as the name, the QTH or the comment. "
                            + "The table then shows the columns where the word was found.\n"
                            + "Clear empties the boxes. Undo puts back your last saved change.",
                            win.DP_From, win.DP_To, win.TB_AnyText, win.Btn_Undo, win.Btn_Search, win.Btn_Clear),
                        new WizardSpotlight.Part("Statistics shows the numbers of the QSOs listed.\n"
                            + "Log Fixer checks the QSOs listed for errors. Nothing is changed until you approve it.\n"
                            + "Its Full internet check button looks up every callsign on QRZ.com and HamQTH.com. It compares the name, the state, the zones and the locator with your log. "
                            + "When you have chosen a kind of error, it checks only the QSOs in the table, and the button shows how many. "
                            + "A yellow kind is not an error. It asks you to check, because the internet says where the station is today.\n"
                            + "First click a kind of error at the top. Then, on each row, tick Fix to take the correction, or Do not change to keep the QSO as it is. "
                            + "Fix by deleting takes out only the wrong value, and the QSO stays. "
                            + "But for a country that did not exist on the date of the QSO, Fix deletes the whole QSO, and HolyLogger asks you first. Every kind of error is answered by itself.\n"
                            + "Edit opens the QSO, and you can correct it there. For a QSO that is in the log twice, Edit shows the two, and you choose which one to keep.\n"
                            + "It also finds country names with wrong capital letters, like israel, and offers Israel.",
                            win.Btn_Statistics, win.Btn_Verify),
                        new WizardSpotlight.Part("You can go on working while the Log Fixer is open. The main window and the other windows work as usual.\n"
                            + "In a big log, the Full internet check can take more than an hour. Minimize the Log Fixer if you like, and log your QSOs.\n"
                            + "A green bar at the bottom of the main window shows how far the check is, and about how long it will still take. "
                            + "When the check is finished, the bar is orange. Click it to see the results.\n"
                            + "Stop ends the check and keeps what was found. Do not close the Log Fixer before the end, because what it found would be lost.",
                            win.Btn_Verify),
                        new WizardSpotlight.Part("The Log Fixer also says which sign of a locator is wrong, and it finds a WWFF park that is written in a comment.\n"
                            + "It finds a callsign that belongs to no country, and a CQ or ITU zone that the country does not have.\n"
                            + "When it has no correction to offer, type the right value in the lower half of the row.\n"
                            + "Click a column title to sort the table by it. Click again to turn the order around.\n"
                            + "The ? on a row explains its problem. If a QSO is wrong entirely, press Edit and then Delete QSO.\n"
                            + "The User Manual explains all the 50 kinds of errors.\n"
                            + "Send email writes to the developers while the Log Fixer is open.",
                            win.Btn_Verify),
                        new WizardSpotlight.Part("These are the QSOs found. Right-click a QSO to edit it, delete it, export it, copy it to another "
                            + "log or send it to an upload queue.\n"
                            + "Tick several QSOs to do it to all of them at once. Edit these QSOs changes the same thing in all "
                            + "of them, like your locator, the contest or the band.\n"
                            + "Right-click also has Choose Columns, to pick which columns you see here.",
                            win.ResultsGrid),
                    };
                });
            int folderBefore = -1;
            AddGuidedWindowPart(parts, tools, StatisticsMenuItem, "Statistics & Confirmations opens.",
                () =>
                {
                    if (dal == null || !dal.HasActiveLog) return (null, false);
                    bool mine = statisticsWindow == null || !statisticsWindow.IsLoaded;
                    OpenStatisticsWindow();
                    folderBefore = statisticsWindow?.LB_Source.SelectedIndex ?? -1;
                    return (statisticsWindow, mine);
                },
                w =>
                {
                    var win = (StatisticsWindow)w;
                    // Opens a folder (only the page shown changes - nothing is downloaded). onlyOff: only to leave
                    // the two certificate folders, whose pages are different from all the others.
                    Action<string, bool> pick = (folder, onlyOff) =>
                    {
                        string now = (win.LB_Source.SelectedItem as ListBoxItem)?.Tag?.ToString();
                        if (onlyOff && now != "Potential" && now != "Summary") return;
                        for (int k = 0; k < win.LB_Source.Items.Count; k++)
                            if ((win.LB_Source.Items[k] as ListBoxItem)?.Tag?.ToString() == folder)
                                win.LB_Source.SelectedIndex = k;
                    };
                    return new[]
                    {
                        new WizardSpotlight.Part("This is Statistics & Confirmations, for your active log.\n"
                            + "The folders are Worked, LoTW, QRZ, eQSL, Club Log, Paper QSL, ARRL Granted DXCC Award, Potential "
                            + "Certificates and Achievements Summary. Click one to see it.",
                            win.LB_Source),
                        // These two are not on the last two folders' pages, so the window leaves those first.
                        new WizardSpotlight.Part("QSO shows how many contacts you made, by band and mode.\n"
                            + "DXCC shows how many DXCC entities you have, by band and mode, for the folder picked.",
                            win.LB_LeftView, win.LeftPageBorder) { Enter = () => pick("Worked", true) },
                        new WizardSpotlight.Part("These are the DXCC entities you have worked, have confirmed and still need, for the folder picked.",
                            win.TilesRow) { Enter = () => pick("Worked", true) },
                        new WizardSpotlight.Part("The LoTW folder shows your LoTW confirmations, and which of them are new.\n"
                            + "Check LoTW Updates downloads what is new. QRZ and eQSL have the same button.\n"
                            + "Get All LoTW Confirmations downloads your whole LoTW history, and what the ARRL has granted. It is needed only once, for past "
                            + "years.\n"
                            + "In the list of entities, a gold G under Granted means that the ARRL has granted this entity.",
                            win.ConfirmSummaryPanel, win.BTN_CheckLotw) { Enter = () => pick("Lotw", false) },
                        new WizardSpotlight.Part("Potential Certificates shows the certificates of ARRL, eQSL, QRZ.com and CQ, and how close you are to "
                            + "each one. CQ WAZ is for the 40 CQ zones.\n"
                            + "What to do next tells you what is missing. With Alert me in the cluster, the spots you need for "
                            + "it get a green frame.",
                            win.PotentialPanel) { Enter = () => pick("Potential", false) },
                        new WizardSpotlight.Part("Click a certificate to see its report. A table there shows how many are confirmed on each band and in each mode.\n"
                            + "Click a number in the table, and its QSOs open in the Log Workshop.\n"
                            + "In a WAS certificate, Show the 50 states by band opens a table of all the states. In a DXCC certificate, Show the entities by band does the same for the entities. A gold G there means that the ARRL has granted it.",
                            win.PotentialPanel) { Enter = () => pick("Potential", false) },
                        new WizardSpotlight.Part("Achievements Summary shows on one page what you have worked and confirmed, the certificates you "
                            + "earned and the nearest ones.",
                            win.SummaryPanel) { Enter = () => pick("Summary", false) },
                    };
                },
                w =>
                {
                    // Left open (it was open before the tour): back on the folder it was on.
                    var win = (StatisticsWindow)w;
                    if (folderBefore >= 0 && folderBefore < win.LB_Source.Items.Count) win.LB_Source.SelectedIndex = folderBefore;
                });
        }

        // VIEW > LOG TABLE COLUMNS, SHOWN (2026-12-27), after Window Layout. Closed by the tour without OK,
        // so a tick tried out during it is put back.
        private void AddLogColumnsPart(List<WizardSpotlight.Part> parts, MenuItem view)
        {
            AddGuidedWindowPart(parts, view, LogTableColumnsMenuItem, "Choose Columns opens.",
                () =>
                {
                    var win = NewChooseColumnsWindow();
                    win.Show();
                    return (win, true);
                },
                w =>
                {
                    var win = (ChooseColumnsWindow)w;
                    return new[]
                    {
                        new WizardSpotlight.Part("Here you choose which columns the log table shows. Tick a column to show it, and untick it to hide it.\n"
                            + "The log table changes at once, so you see what you get. Date, Time and Callsign are always shown.\n"
                            + "There are also columns for what was uploaded to LoTW, QRZ, eQSL and Club Log. The Log Workshop offers the same columns, and keeps its own choice.\n"
                            + "A hidden column is only out of sight. Nothing is deleted from your log.",
                            win.WizTicks),
                        new WizardSpotlight.Part("The six Received Confirmation columns are one tick. They are shown or hidden together.",
                            win.WizConfirmations),
                        new WizardSpotlight.Part("OK keeps your choice, and Cancel puts the table back as it was. Standard brings back the columns HolyLogger comes with.\n"
                            + "You can also open this window with a right-click anywhere on the log table.",
                            win.WizButtons),
                    };
                });
        }

        // VIEW > WHO SPOTTED ME, SHOWN (his request, 2026-12-11), after Window Layout, the same way as
        // the Log Manager. Its list may well be empty during the wizard - the parts say what will be there.
        private void AddSpottedPart(List<WizardSpotlight.Part> parts, MenuItem view)
        {
            AddGuidedWindowPart(parts, view, SpottedMenuItem, "Who Spotted Me opens.",
                () =>
                {
                    bool mine = _spottedWindow == null;
                    RefreshSpottedMyCall();
                    OpenSpottedWindow();
                    return (_spottedWindow, mine);
                },
                w =>
                {
                    var win = (SpottedWindow)w;
                    return new[]
                    {
                        new WizardSpotlight.Part("Who Spotted Me shows the stations that heard you or spotted you since the program started.\n"
                            + "There are three sources, each in its own colour: Cluster (blue), RBN skimmers (orange) and PSK "
                            + "Reporter (purple). Untick a source to hide it.",
                            win.WizSources),
                        new WizardSpotlight.Part("The table shows who heard you: the time, the station, its country, the frequency, the mode and "
                            + "your signal there.\n"
                            + "Call CQ on CW or FT8 and the skimmers usually report you within a minute. PSK Reporter is asked "
                            + "every 5 minutes.\n"
                            + "Click Signal to put the strongest first. Click it again for the weakest first, and a third time "
                            + "for the newest first.",
                            win.WizTable),
                        new WizardSpotlight.Part("On the map you are the red cross, and each dot is a station that heard you.\n"
                            + "The ring shows the source. The inside and the number show how strong you were: blue is weak, and "
                            + "red is strong.\n"
                            + "Use the wheel to zoom, drag to move, and press the home button to go back. The ? explains it all.",
                            win.WizMap),
                        new WizardSpotlight.Part("This row has your radio's frequency, a CW button and CALL.\n"
                            + "CALL sends your CQ at 20 WPM so the skimmers hear you. It works on CW, in the CW part of the band.\n"
                            + "Right-click CALL to change its text.",
                            win.WizRadio),
                    };
                });
        }

        // The rounded box a control sits in (the Log Workshop's coloured filter rows).
        private static FrameworkElement BorderOf(FrameworkElement e)
        {
            for (DependencyObject d = e; d != null; d = LogicalTreeHelper.GetParent(d))
                if (d is Border b && d != e) return b;
            return e;
        }

        // ONE WAY FOR EVERY WINDOW THE MENU TOUR SHOWS (his rule, 2026-12-10: more will come). A part
        // after the menu: it opens the window (open: the window, and whether the tour opened it), then
        // runs a side tour on it (tour: its parts). At the end, or on Skip, the window closes if the tour
        // opened it (one that was already open is left open - leftOpen runs for it), and the tour goes
        // on. A click on the menu item during the tour comes here too (_tourGuided). No window (e.g. no
        // log open): the part is passed over.
        // menuOf: what the opening part lights - a menu, or (outside the menu tour) any box; item: the
        // menu item a click on which comes here, or null.
        internal void AddGuidedWindowPart(List<WizardSpotlight.Part> parts, FrameworkElement menuOf, MenuItem item, string opening,
            Func<(Window win, bool mine)> open, Func<Window, WizardSpotlight.Part[]> tour, Action<Window> leftOpen = null)
        {
            int at = parts.Count;
            if (item != null) _tourGuided[item] = at;
            parts.Add(new WizardSpotlight.Part(opening, menuOf)
            {
                Quiet = true,
                Enter = () =>
                {
                    CloseAllMenus();
                    (Window win, bool mine) got = (null, false);
                    try { got = open(); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                    var win = got.win;
                    bool mine = got.mine;
                    if (win == null)
                    {
                        WizardSpotlight.NextAsideStart = -1;   // the part picked in the list is not there
                        Dispatcher.BeginInvoke(new Action(() => WizardSpotlight.JumpTo(at + 1)));
                        return;
                    }
                    win.Closed += (s, e) => WizardSpotlight.EndIfOn(win);   // closed by hand: the tour goes on
                    Action start = () => win.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            if (!win.IsVisible) return;
                            if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal;
                            win.Activate();
                            WizardSpotlight.ShowAside(win, tour(win), () =>
                            {
                                try
                                {
                                    if (!win.IsVisible) return;
                                    if (mine) win.Close();
                                    else leftOpen?.Invoke(win);
                                }
                                catch (Exception swallowed) { Log.Swallow(swallowed); }
                            }, thenNext: true);
                        }
                        catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }), System.Windows.Threading.DispatcherPriority.Loaded);
                    if (win.IsLoaded) start();
                    else
                    {
                        RoutedEventHandler once = null;
                        once = (s, e) => { win.Loaded -= once; start(); };
                        win.Loaded += once;
                    }
                },
            });
        }

        // VIEW > WINDOW LAYOUT (his request, 2026-12-10): the View menu and its Window Layout list open,
        // and the bubble says what its items do. A click on any of them during the tour comes here.
        private void AddWindowLayoutPart(List<WizardSpotlight.Part> parts, MenuItem view)
        {
            int at = parts.Count;
            foreach (var m in new[] { WindowLayoutMenuItem, ResetWindowLayoutMenuItem, MyLayoutMenuItem, MyLayout2MenuItem, SaveMyLayoutMenuItem, SaveMyLayout2MenuItem })
                if (m != null) _tourGuided[m] = at;
            parts.Add(new WizardSpotlight.Part("Window Layout sets where your windows stand.\n"
                + "Factory Layout puts the Radio Control Panel, the log and the Cluster side by side, and in CW the CW Decoder too. Other windows close.\n"
                + "You can also have two layouts of your own. Save My Layout 1 remembers the windows that are open now, their places and their sizes. "
                + "My Layout 1 puts them back the same way. My Layout 2 works the same.\nA green light shows the layout you chose last. HolyLogger starts with that layout.", view)
            {
                Enter = () =>
                {
                    CloseAllMenus();
                    LayoutChosen("Seen");
                    Action open = () =>
                    {
                        view.IsSubmenuOpen = true;
                        // The Window Layout item exists on the screen only once the View menu has opened.
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            try { if (view.IsSubmenuOpen) WindowLayoutMenuItem.IsSubmenuOpen = true; }
                            catch (Exception swallowed) { Log.Swallow(swallowed); }
                        }), System.Windows.Threading.DispatcherPriority.Loaded);
                    };
                    open();
                    _tourReopen = open;
                },
                Above = () => PopupOf(view),
                Above2 = () => PopupOf(WindowLayoutMenuItem),
            });
        }

        private static FrameworkElement PopupOf(MenuItem it)
            => (it?.Template?.FindName("PART_Popup", it) as System.Windows.Controls.Primitives.Popup)?.Child as FrameworkElement;

        // HELP > SUPPORT, AND THE MAIL WINDOW ITSELF (his request, 2026-12-09): after the Help menu, the
        // tour opens Support to show where mail to the developers is sent from, then opens the mail
        // window so he sees it. It is the menu item's own window then (_supportMail), so a mail he starts
        // here is asked about on closing too. Closed when the tour moves on, unless he started writing.
        private void AddSupportParts(List<WizardSpotlight.Part> parts, MenuItem help)
        {
            parts.Add(new WizardSpotlight.Part("Help > Support sends mail to the developers. Write to us about anything, in any language, and add "
                + "pictures. The error log goes with it, to help us find a fault.\n"
                + "You can go on using the log while the mail window is open.\n"
                + "Messages you sent shows the mails you sent us before.\n"
                + "You can also open the error log here, or the folder that holds it.", help)
            {
                Enter = () =>
                {
                    CloseAllMenus();
                    Action open = () =>
                    {
                        help.IsSubmenuOpen = true;
                        // The Support item exists on the screen only once the Help menu has opened.
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            try { if (help.IsSubmenuOpen) SupportMenuItem.IsSubmenuOpen = true; }
                            catch (Exception swallowed) { Log.Swallow(swallowed); }
                        }), System.Windows.Threading.DispatcherPriority.Loaded);
                    };
                    open();
                    _tourReopen = open;
                },
                Above = () => PopupOf(help),
                Above2 = () => PopupOf(SupportMenuItem),
            });
            // THE BUBBLE IS ON THE MAIL WINDOW (his report, 2026-12-09: the window covered the main one,
            // bubble and all, and there was no way on). This part only opens it; the bubble goes to the
            // mail window as a side trip, and its I did / Skip close it (if empty) and the tour goes on.
            parts.Add(new WizardSpotlight.Part("The mail window opens.", help)
            {
                Enter = () =>
                {
                    CloseAllMenus();
                    string from = (TB_MyCallsign?.Text ?? string.Empty).Trim();
                    var mail = new SupportMailWindow(from) { Owner = this };
                    _wizardMail = mail;
                    if (_supportMail == null) _supportMail = mail;
                    mail.Closed += (s, e) =>
                    {
                        if (_wizardMail == mail) _wizardMail = null;
                        if (_supportMail == mail) _supportMail = null;
                        WizardSpotlight.EndIfOn(mail);   // closed with Cancel or X: the tour goes on all the same
                    };
                    RoutedEventHandler once = null;
                    once = (s, e) =>
                    {
                        mail.Loaded -= once;
                        mail.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            try
                            {
                                if (!mail.IsVisible) return;
                                WizardSpotlight.ShowAside(mail,
                                    new WizardSpotlight.Part("This is the mail window. Write your message, add pictures "
                                        + "if you like, and press Send.\nNothing is sent until you press Send.",
                                        mail.TB_Subject, mail.TB_Body),
                                    CloseAllMenus, thenNext: true);
                            }
                            catch (Exception swallowed) { Log.Swallow(swallowed); }
                        }), System.Windows.Threading.DispatcherPriority.Loaded);
                    };
                    mail.Loaded += once;
                    mail.Show();
                },
                Above = () => _wizardMail,
            });
        }

        private Action _tourReopen;        // opens the menu of the menu-tour part shown (see TourMenus)
        // Menu items with their own guided part in the menu tour, and that part's place in it.
        private readonly Dictionary<MenuItem, int> _tourGuided = new Dictionary<MenuItem, int>();
        private HashSet<Window> _windowsAtMenuOpen;   // the windows open when a toured menu opened
        private int _tourItemClickedAt = int.MinValue / 2;   // when an item in a toured menu was last clicked
        private bool _tourReopenHooked;

        // Menu items the tour has marked, with the background each had before.
        private readonly Dictionary<MenuItem, (object bg, object fg)> _tourMarked = new Dictionary<MenuItem, (object bg, object fg)>();

        private void CloseAllMenus()
        {
            _tourReopen = null;
            foreach (var m in _tourMarked)
            {
                try
                {
                    if (m.Value.bg == DependencyProperty.UnsetValue) m.Key.ClearValue(Control.BackgroundProperty);
                    else m.Key.SetValue(Control.BackgroundProperty, m.Value.bg);
                    if (m.Value.fg == DependencyProperty.UnsetValue) m.Key.ClearValue(Control.ForegroundProperty);
                    else m.Key.SetValue(Control.ForegroundProperty, m.Value.fg);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            _tourMarked.Clear();
            try
            {
                // The tour's mail window goes - unless he has started writing in it: that is his mail now.
                if (_wizardMail != null && string.IsNullOrWhiteSpace(_wizardMail.TB_Body.Text)
                    && string.IsNullOrWhiteSpace(_wizardMail.TB_Subject.Text))
                {
                    var m = _wizardMail;
                    _wizardMail = null;
                    m.Close();
                    Activate();
                }
                if (_wizardOpenedChannels)
                {
                    _wizardOpenedChannels = false;
                    _channelsWindow?.Close();
                    Activate();
                }
                var menu = (ViewLogsMenuItem.Parent as FrameworkElement)?.Parent as Menu;
                if (menu == null) return;
                foreach (var m in menu.Items.OfType<MenuItem>()) m.IsSubmenuOpen = false;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ── FIRST START OF A BRAND-NEW INSTALL ──
        //
        // "Never ran HolyLogger before" = no version has ever been recorded as seen (whatsnew.seen is
        // empty) AND there is no callsign anywhere (main window box and Options > Personal Info are both
        // empty - read after FillEmptyMainWindowFromPersonal). An old version brought forward has a
        // callsign, so it is not asked. A marker file beside whatsnew.seen makes it ask only once.
        private bool _offerSetupWizard;

        private static string SetupWizardOfferedFile =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                         "4Z1KD", "HolyLogger", "setupwizard.offered");

        private void DecideSetupWizardOffer()
        {
            try
            {
                _offerSetupWizard =
                       string.IsNullOrWhiteSpace(ReleaseNotes.LastSeenVersion)
                    && string.IsNullOrWhiteSpace(Properties.Settings.Default.my_callsign)
                    && !File.Exists(SetupWizardOfferedFile);
                if (!_offerSetupWizard) return;
                Log.Warn("FIRST START: new operator - the Setup Wizard will be offered.");

                // After the first paint and the Factory Layout (2 s), and never on top of another
                // question: What's New and the update check also open on a first start, so wait
                // until no dialog is up.
                EventHandler once = null;
                once = (s, e) =>
                {
                    ContentRendered -= once;
                    var started = DateTime.Now;
                    var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                    wait.Tick += (s2, e2) =>
                    {
                        if ((DateTime.Now - started).TotalSeconds < 4) return;
                        if (System.Windows.Interop.ComponentDispatcher.IsThreadModal || WhatsNewWindow.IsOpen) return;
                        wait.Stop();
                        if (_setupWizard != null) return;   // already started, from What's New
                        OfferSetupWizard();
                    };
                    wait.Start();
                };
                ContentRendered += once;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void OfferSetupWizard()
        {
            try
            {
                // Written first: whatever he answers, he is asked once.
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(SetupWizardOfferedFile));
                    File.WriteAllText(SetupWizardOfferedFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                bool start = HolyMessageBox.ShowConfirm(
                    "Welcome to HolyLogger!\n\n"
                    + "The Setup Wizard helps you set up your station, radio, CW, online logbooks and cluster, step by step.\n\n"
                    + "You can also start it later from Tools > Setup Wizard.",
                    "Setup Wizard", HolyMsgType.Info, this, out bool _,
                    yesText: "Start the Wizard", noText: "Skip");
                Log.Warn("FIRST START: Setup Wizard offer - " + (start ? "started" : "skipped") + ".");
                if (start) OpenSetupWizard();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }
    }

    // THE SPOTLIGHT. Laid over a settings window: everything dimmed except the box (or boxes) the
    // wizard step is about, which keeps full colour inside a pulsing frame, with a bubble beside it
    // saying what to do there. The box itself works normally - the dim layer has a hole where it is,
    // so clicks go straight through. "I did" in the bubble ends it and moves the wizard to its next
    // step (his request, 2026-12-09: without the bubble the page is the full window again, with
    // nothing saying what to do - so a click on the dimmed part does NOT take it away). The box
    // leaving the screen (another page picked) takes the spotlight away.
    //
    // A PAGE WITH MANY SETTINGS IS A TOUR (his request, 2026-12-09: "there are many more settings
    // needed in the LoTW window"). The spotlight then holds a list of parts, each its own boxes and
    // its own words; "I did" or "Skip" moves it to the next part on the same page, and only after the
    // last part does the window close and the wizard move on. The bubble counts them: "2 of 5".
    internal class WizardSpotlight : System.Windows.Documents.Adorner
    {
        internal class Part
        {
            public FrameworkElement[] Targets;
            public string Say;
            // Done to the page just before the part is lit - e.g. open the folder the part is about.
            public Action Enter;
            // Done when the tour goes to another part, or ends: puts away what Enter opened.
            public Action Leave;
            // Text that depends on how things stand NOW (e.g. the lock open or closed). Read each time
            // the part is shown, and again on Refresh().
            public Func<string> SayNow;
            // Something drawn above the window while the part is shown (a menu opened by Enter): the
            // bubble keeps clear of it, as it does of the windows above.
            public Func<FrameworkElement> Above;
            public Func<FrameworkElement> Above2;   // a second one (a submenu beside its menu): kept clear of both
            public Part(Func<string> sayNow, params FrameworkElement[] targets) { SayNow = sayNow; Targets = targets; }
            public Part(string say, params FrameworkElement[] targets) { Say = say; Targets = targets; }
            // Not said aloud: it only opens a window and is gone in a moment - its words would be cut short.
            public bool Quiet;
        }

        // THE CARDS SPEAK (his request, 2026-12-20; first on the General page only, then all of them). Each is
        // said when it shows, unless the speaker in the wizard's window is off; the round arrows in the bubble
        // say it again, also then.
        private void SayPart(Part part)
        {
            if (part.Quiet || !Properties.Settings.Default.WizardSpeaks) return;
            VoiceAlerts.SayCard(_text.Text);
            var next = _index + 1 < _parts.Length ? _parts[_index + 1] : null;
            if (next != null && !next.Quiet) VoiceAlerts.PrepareCard(SayOf(next));
        }

        private static WizardSpotlight _current;

        private readonly Part[] _parts;
        private Action _lost;
        private Action _advance;   // on to the next part, or the end of the tour
        private Action _skipAll;   // the end of the tour at once
        private Action<End> _end;  // the end of the tour, saying how it ended (Ending)
        private Action _done;      // kept so a side trip (ShowAside) can bring this tour back
        private bool _pastCapturePending;   // ClickPastCapture is handling the click: the button's Click is not
        private bool _moving;      // between GoTo and the part being shown
        private int _index;
        private FrameworkElement[] _targets;
        private readonly System.Windows.Media.VisualCollection _kids;
        private readonly Border _frame, _bubble;
        private Button _skipBtn, _okBtn, _backBtn, _againBtn;
        private Window _host;
        private readonly TextBlock _text, _count, _stepName;
        // WHERE IN THE WIZARD THIS IS, in yellow at the bubble's top, as a path (his request, 2026-12-10):
        // "Main Window Menus > Tools > Log Workshop > Search boxes". PathOf(part, aside) is given by the
        // wizard as it shows a step (part: the tour's part; aside: the part of the window it opened, or
        // -1); null when the wizard is closed.
        internal static Func<int, int, string> PathOf;
        private int _asideOf = -1;          // a side trip: the part of the tour that opened it
        internal static int _pendingAsideOf = -1;
        private Rect _hole = Rect.Empty;

        internal static void Show(Window win, FrameworkElement[] targets, string say, Action done = null)
        {
            Show(win, new[] { new Part(say, targets) }, done);
        }

        // lost: called if the spotlight goes away by itself (its boxes left the screen) - not by Skip / I did.
        // Set just before a tour is opened from a sub-step in the wizard's list: the next tour shown starts
        // at that part. Used once, then back to 0.
        internal static int NextStart;

        // BACK FROM A STEP'S FIRST PART (his request, 2026-12-10): to the LAST part of the step before.
        // Set by the wizard just before it opens a step's tour: the tour shown next has a Back on its
        // first part too. That Back ends the tour the ordinary way (its done: windows and menus
        // close as on Skip) with Ending = Back, and the wizard's done goes back instead of on.
        internal static bool NextBackable;
        // COMING BACK INTO A WINDOW'S TOUR FROM THE END (his report, 2026-12-10: Back from View opened
        // the Log Manager at 1 of 7, not 7 of 7). Back to a part that opens a window - and the wizard's
        // Back into the previous step - starts that window's side trip at its LAST part.
        // NextFromEnd: set by the wizard before a step's tour is opened at its last part.
        internal static bool NextFromEnd;
        // A part of a window's own tour picked in the wizard's list (the Log Manager's "Export"): the
        // next side trip starts there. Used once, then back to -1.
        internal static int NextAsideStart = -1;
        private static bool _asideAtEnd;
        // HOW THE TOUR ENDED, for its done (his concept, 2026-12-10: every sub-step is one item in one
        // long list). OK on the last part = on to the next step's FIRST part; Back on the first part =
        // the previous step's LAST part; Skip (or the window closed by hand) = the wizard's next page.
        internal enum End { Skip, Ok, Back }
        internal static End Ending;
        private bool _backable;

        internal static void Show(Window win, Part[] parts, Action done = null, Action lost = null, int start = 0,
                                  bool backable = false, bool fromBack = false)
        {
            if (NextStart > 0) { start = NextStart; NextStart = 0; }
            if (NextBackable) { backable = true; NextBackable = false; }
            if (NextFromEnd) { fromBack = true; NextFromEnd = false; }
            Remove();
            if (win == null || parts == null || parts.Length == 0) return;
            var root = win.Content as FrameworkElement;
            if (root == null) return;
            var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(root);
            if (layer == null) return;
            _current = new WizardSpotlight(root, parts, done) { _lost = lost, _host = win, _done = done, _backable = backable, _asideOf = _pendingAsideOf };
            _pendingAsideOf = -1;
            Diary("tour shown on " + win.GetType().Name + ": " + parts.Length + " parts, starting at " + (Math.Max(0, Math.Min(start, parts.Length - 1)) + 1)
                  + (backable ? ", Back allowed on its first part" : ""));
            layer.Add(_current);
            // AN OPEN MENU TAKES THE MOUSE: the first click anywhere else only closes it. A click on
            // Skip / I did while the tour has a menu open must still do its job, with one click.
            Mouse.AddPreviewMouseDownOutsideCapturedElementHandler(win, _current.ClickPastCapture);
            // Esc = Skip (his request, 2026-12-10), wherever the keyboard is in the window toured - and in
            // a menu the tour opened (his report, 2026-12-10: on the Links menu Esc did nothing - the open
            // menu took the key and closed itself, and the tour opened it again). So the key is caught
            // before any window or menu sees it.
            if (!_escHooked) { InputManager.Current.PreProcessInput += EscBeforeAll; _escHooked = true; }
            _current.GoTo(Math.Max(0, Math.Min(start, parts.Length - 1)), fromBack);
        }

        // A SIDE TRIP (his report, 2026-12-09: the "Sounds" link in Cluster Settings, pressed during the
        // tour, opened Options > General and showed nothing). One part in another window; when it is
        // done - I did, Skip, or gone - "after" runs, and a tour that was running goes on where it was.
        // thenNext: the tour goes on at the part AFTER the one it was on (that part opened the window).
        internal static void ShowAside(Window win, Part part, Action after, bool thenNext = false)
            => ShowAside(win, new[] { part }, after, thenNext);

        internal static void ShowAside(Window win, Part[] parts, Action after, bool thenNext = false)
        {
            Diary("side trip on " + win?.GetType().Name + " (" + (parts?.Length ?? 0) + " parts), from part " + ((_current?._index ?? -1) + 1)
                  + " of the tour on " + _current?._host?.GetType().Name);
            var prev = _current;
            Window pWin = prev?._host;
            Part[] pParts = prev?._parts;
            int pIndex = prev?._index ?? 0;
            Action pDone = prev?._done, pLost = prev?._lost;
            bool pBackable = prev?._backable ?? false;
            Action back = () =>
            {
                // Back on the side trip's first part: to the part before the one that opened it (that
                // one would only open it again) - or, from the tour's own first part, out of the tour.
                var how = Ending;
                bool goingBack = how == End.Back;
                Ending = End.Skip;
                Diary("side trip on " + win?.GetType().Name + " ended by " + how);
                try { after?.Invoke(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                if (pParts == null || pWin == null || !pWin.IsVisible) return;
                int at = goingBack ? (thenNext ? pIndex - 1 : pIndex) : (thenNext ? pIndex + 1 : pIndex);
                pWin.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        pWin.Activate();
                        if (at < 0) { Ending = End.Back; pDone?.Invoke(); }   // out of the tour, backwards
                        else if (at >= pParts.Length) { Ending = how; pDone?.Invoke(); }   // it was the last part: the tour is over
                        else Show(pWin, pParts, pDone, pLost, at, pBackable, goingBack);
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            };
            bool atEnd = _asideAtEnd;
            _asideAtEnd = false;
            int first = atEnd ? parts.Length - 1 : 0;
            if (NextAsideStart >= 0) { first = NextAsideStart; NextAsideStart = -1; }
            _pendingAsideOf = pParts != null ? pIndex : -1;
            Show(win, parts, back, back, first, pParts != null && (!thenNext || pIndex > 0 || pBackable), atEnd);
        }

        internal static bool Running => _current != null;
        internal static bool IsOn(Window win) => _current != null && _current._host == win;
        internal static int At => _current?._index ?? 0;

        // Straight to another part of the tour shown (a guided menu item was clicked).
        internal static void JumpTo(int index)
        {
            var c = _current;
            if (c == null || c._parts == null || index < 0 || index >= c._parts.Length) return;
            c.GoTo(index);
        }

        // Something above the window has changed (a menu opened again): place the bubble again, now
        // and a little later, once the menu is on the screen.
        internal static void PlaceAgain()
        {
            var c = _current;
            if (c == null) return;
            int at = c._index;
            foreach (int ms in new[] { 0, 120, 300, 600 })
            {
                var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                t.Tick += (s, e) =>
                {
                    t.Stop();
                    if (_current == c && c._index == at) { c.InvalidateMeasure(); c.InvalidateArrange(); }
                };
                t.Start();
            }
        }

        // THE WIZARD'S DIARY (his request, 2026-12-10: "add logs about the wizard"): every tour, part,
        // button and window it opens goes into holylogger.log, as "WIZARD ...".
        internal static void Diary(string what) => Log.Warn("WIZARD  " + what);
        private static string Short(string t)
        {
            t = (t ?? "").Replace("\n", " / ");
            return t.Length > 70 ? t.Substring(0, 70) + "..." : t;
        }

        // End the tour shown, as Skip would (the wizard was closed, or opened again).
        internal static void SkipNow()
        {
            var c = _current;
            if (c == null) return;
            Diary("tour on " + c._host?.GetType().Name + " ended from outside");
            try { c._skipAll?.Invoke(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            if (_current == c) Remove();   // no Skip of its own: just take it away
        }

        // The window the spotlight is on was closed by hand: end this part as Skip would.
        internal static void EndIfOn(Window win)
        {
            var c = _current;
            if (c == null || c._host != win) return;
            Diary(win.GetType().Name + " closed by hand during the tour: as Skip");
            try { c._skipAll?.Invoke(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static string SayOf(Part part)
        {
            try { if (part.SayNow != null) return part.SayNow() ?? ""; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return part.Say ?? "";
        }

        // Something the text depends on has changed (the lock was pressed): say it again.
        internal static void Refresh()
        {
            var c = _current;
            if (c == null || c._parts == null || c._index >= c._parts.Length) return;
            string before = c._text.Text;
            c._text.Text = SayOf(c._parts[c._index]);
            if (c._text.Text != before) c.SayPart(c._parts[c._index]);
            c._widthTriedFor = null;   // a text of another length
            c.InvalidateMeasure();
            c.InvalidateArrange();
        }

        private static bool _escHooked;

        private static void EscBeforeAll(object sender, PreProcessInputEventArgs e)
        {
            try
            {
                var c = _current;
                if (c == null) return;
                if (!(e.StagingItem.Input is KeyEventArgs k) || k.RoutedEvent != Keyboard.PreviewKeyDownEvent || k.Key != Key.Escape) return;
                // Only for the window toured, or a menu (a menu is in no window of its own). Esc in any
                // other window - a message box, a dialog - does what it always does there.
                var w = k.OriginalSource is DependencyObject d ? Window.GetWindow(d) : null;
                if (w != null && w != c._host) return;
                e.Cancel();
                // SENDING STOPS FIRST, as Esc does everywhere in the program: with a message or CW going
                // out, Esc stops it and the tour stays where it is.
                var main = Application.Current?.MainWindow as MainWindow;
                if (main != null && main.StopTransmissionFromEsc()) { Diary("Esc pressed: stopped the sending; the tour stays"); return; }
                Diary("Esc pressed: as Skip");
                c.Dispatcher.BeginInvoke(new Action(() => { if (_current == c) c._skipAll?.Invoke(); }));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void GoTo(int i, bool fromBack = false)
        {
            _asideAtEnd = fromBack;   // a window this part opens starts its tour at the end
            // MOVING: from here until the part is shown, the spotlight does not judge where its boxes
            // are. Enter may force a layout pass before the new boxes are set (opening a menu does -
            // its popup is laid out on the spot), and that pass used to find "no box on screen" and end
            // the tour before it began (his report, 2026-12-09: "Show the Menus" did nothing).
            _moving = true;
            _index = i;
            VoiceAlerts.StopCard();   // the card before
            Diary("part " + (i + 1) + " of " + _parts.Length + " on " + _host?.GetType().Name + ": \"" + Short(SayOf(_parts[i])) + "\"");
            _text.MaxWidth = BubbleTextWidth;   // a part may have widened it to find room (ArrangeOverride)
            _widthTriedFor = null;
            var part = _parts[i];
            LeavePart();
            _leave = part.Leave;
            try { part.Enter?.Invoke(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            _targets = (part.Targets ?? new FrameworkElement[0]).Where(t => t != null).ToArray();
            _text.Text = SayOf(part);
            _count.Text = (i + 1) + " of " + _parts.Length;
            string path = "";
            try { path = PathOf?.Invoke(_asideOf < 0 ? i : _asideOf, _asideOf < 0 ? -1 : i) ?? ""; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            _stepName.Text = path;
            _stepName.Visibility = string.IsNullOrEmpty(_stepName.Text) ? Visibility.Collapsed : Visibility.Visible;
            _count.Visibility = _parts.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (_backBtn != null) _backBtn.Visibility = i > 0 || _backable ? Visibility.Visible : Visibility.Collapsed;
            _againBtn.Visibility = part.Quiet ? Visibility.Collapsed : Visibility.Visible;
            _hole = Rect.Empty;

            // SCROLL FIRST, SHOW AFTER (his rule, 2026-12-09). The spotlight is hidden while the page
            // scrolls to the part, and appears only once the part stands where it will stay - never
            // lit at the bottom edge and then jumping up. Scrolled twice: a part further down may only
            // have its final place after the layout pass the first scroll causes.
            Visibility = Visibility.Hidden;
            ScrollIntoView();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_current != this) return;
                _moving = false;
                ScrollIntoView();
                try { ((FrameworkElement)AdornedElement).UpdateLayout(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                // A PART WITH NOTHING TO SHOW IS PASSED OVER, not the end of the tour: some boxes are
                // shown only some of the time (the OmniRig note, a service with no choice to make).
                if (!_targets.Any(t => t.IsVisible)) { _advance?.Invoke(); return; }
                Follow(null, EventArgs.Empty);
                if (_current != this) return;
                InvalidateMeasure();
                InvalidateArrange();
                InvalidateVisual();
                Visibility = Visibility.Visible;
                if (_index == i) SayPart(part);
                // A menu opened by Enter is laid out a moment later: place the bubble again then.
                // And again a little later (his report, 2026-12-09: the Tools menu covered the bubble) -
                // a menu opened by "I did" may only be on the screen after its opening has run.
                if (part.Above != null)
                {
                    Dispatcher.BeginInvoke(new Action(() => { if (_current == this) InvalidateArrange(); }),
                        System.Windows.Threading.DispatcherPriority.ContextIdle);
                    foreach (int ms in new[] { 120, 300, 600 })
                    {
                        var again = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                        again.Tick += (s2, e2) =>
                        {
                            again.Stop();
                            if (_current == this && _index == i) { InvalidateMeasure(); InvalidateArrange(); }
                        };
                        again.Start();
                    }
                }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private Action _leave;   // the shown part's Leave, until it is done

        private void LeavePart()
        {
            var leave = _leave;
            _leave = null;
            try { leave?.Invoke(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // To the part before. A part with nothing to show is passed over going back, too.
        private void GoBack()
        {
            for (int j = _index - 1; j >= 0; j--)
            {
                var t = (_parts[j].Targets ?? new FrameworkElement[0]).Where(x => x != null);
                if (_parts[j].Enter != null || t.Any(x => x.IsVisible)) { GoTo(j, true); return; }
            }
            if (!_backable) { Diary("Back: nothing before this part"); return; }
            _end?.Invoke(End.Back);
        }

        private void ClickPastCapture(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (_current != this || Visibility != Visibility.Visible) return;
                foreach (var b in new[] { _skipBtn, _okBtn, _backBtn })
                {
                    if (b == null || !b.IsVisible) continue;
                    Point p = e.GetPosition(b);
                    if (p.X >= 0 && p.Y >= 0 && p.X <= b.ActualWidth && p.Y <= b.ActualHeight)
                    {
                        var which = b;
                        // ONE CLICK, ONE STEP (his report, 2026-12-09: View was jumped over). The button's
                        // own Click can still come on the release; while this one waits, that Click is ignored.
                        _pastCapturePending = true;
                        Action act = () =>
                        {
                            if (_current != this) return;
                            Diary((which == _backBtn ? "Back" : which == _skipBtn ? "Skip" : "OK") + " pressed (past an open menu)");
                            if (which == _backBtn) GoBack();
                            else if (which == _skipBtn) _skipAll?.Invoke();
                            else _advance?.Invoke();
                        };
                        // ONLY ONCE THE BUTTON IS LET GO (his report, 2026-12-09: View and Tools never
                        // showed their items). The next part opens the next menu; opened while the mouse
                        // button was still down, the release that followed - outside that menu - closed it
                        // again at once. So wait for the release, then move on.
                        var wait = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input)
                        { Interval = TimeSpan.FromMilliseconds(30) };
                        int tries = 0;
                        wait.Tick += (s2, e2) =>
                        {
                            if (Mouse.LeftButton == MouseButtonState.Pressed && ++tries < 100) return;   // 3 s at most
                            wait.Stop();
                            Dispatcher.BeginInvoke(new Action(() => _pastCapturePending = false),
                                                   System.Windows.Threading.DispatcherPriority.ContextIdle);
                            Dispatcher.BeginInvoke(act, System.Windows.Threading.DispatcherPriority.Background);
                        };
                        wait.Start();
                        return;
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE WHOLE LIT PART ON THE SCREEN (his report, 2026-12-09: QRZ's "On exit" box was lit below
        // the bottom edge of the window). BringIntoView alone left it there, so the page's own scroller
        // is moved: just far enough for the part, with room to spare, top first if it is taller.
        private void ScrollIntoView()
        {
            try
            {
                if (_current != this || _targets.Length == 0) return;
                var sv = FindScroller(_targets[0]);
                if (sv == null) { _targets[0].BringIntoView(); return; }
                sv.UpdateLayout();
                Rect r = Rect.Empty;
                foreach (var t in _targets)
                    if (t.IsVisible) r.Union(t.TransformToAncestor(sv).TransformBounds(new Rect(t.RenderSize)));
                if (r.IsEmpty) return;
                const double room = 24;
                double view = sv.ViewportHeight;
                if (r.Top - room < 0 || r.Height + 2 * room > view)
                    sv.ScrollToVerticalOffset(sv.VerticalOffset + r.Top - room);
                else if (r.Bottom + room > view)
                    sv.ScrollToVerticalOffset(sv.VerticalOffset + r.Bottom + room - view);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static ScrollViewer FindScroller(DependencyObject d)
        {
            for (var p = System.Windows.Media.VisualTreeHelper.GetParent(d); p != null; p = System.Windows.Media.VisualTreeHelper.GetParent(p))
                if (p is ScrollViewer sv) return sv;
            return null;
        }

        private System.Windows.Media.RotateTransform _againTurn;
        private bool _turning;

        // The voice began or ended: the arrows turn, or stand upright again. Comes from any thread.
        private void TalkingChanged() => Dispatcher.BeginInvoke(new Action(() =>
        {
            bool turn = _current == this && VoiceAlerts.CardTalking;
            if (turn == _turning) return;
            _turning = turn;
            System.Windows.Media.Animation.DoubleAnimation spin = null;
            if (turn)
            {
                spin = new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.6))
                       { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
                System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(spin, 30);
            }
            _againTurn.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, spin);   // null = stop, upright
        }));

        internal static void Remove()
        {
            var c = _current;
            _current = null;
            if (c == null) return;
            VoiceAlerts.CardTalkingChanged -= c.TalkingChanged;
            VoiceAlerts.StopCard();
            c.LeavePart();
            try
            {
                ((FrameworkElement)c.AdornedElement).LayoutUpdated -= c.Follow;
                if (c._host != null) Mouse.RemovePreviewMouseDownOutsideCapturedElementHandler(c._host, c.ClickPastCapture);
                System.Windows.Documents.AdornerLayer.GetAdornerLayer(c.AdornedElement)?.Remove(c);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private WizardSpotlight(FrameworkElement root, Part[] parts, Action done) : base(root)
        {
            _parts = parts;
            _targets = new FrameworkElement[0];
            _kids = new System.Windows.Media.VisualCollection(this);

            var accent = ThemeManager.Brush("AccentBrush") ?? System.Windows.Media.Brushes.DodgerBlue;
            var glow = System.Windows.Media.Color.FromRgb(0xFF, 0xB3, 0x00);   // amber: seen on any scheme

            _frame = new Border
            {
                BorderBrush = new System.Windows.Media.SolidColorBrush(glow),
                BorderThickness = new Thickness(4),
                CornerRadius = new CornerRadius(8),
                IsHitTestVisible = false,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = glow, BlurRadius = 18, ShadowDepth = 0, Opacity = 1 },
            };
            _frame.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1.0, 0.35, TimeSpan.FromSeconds(0.7))
            {
                AutoReverse = true,
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
            });
            _kids.Add(_frame);

            _count = new TextBlock
            {
                FontSize = 16,
                Foreground = System.Windows.Media.Brushes.White,
                Opacity = 0.8,
                Margin = new Thickness(0, 0, 0, 4),
            };
            _text = new TextBlock
            {
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = System.Windows.Media.Brushes.White,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = BubbleTextWidth,
            };
            // "I did" and "Skip" (his request, 2026-12-09) do the same thing - on to the next part,
            // and after the last one the settings window closes and the wizard moves on - and say
            // two different things: set, or not wanted.
            _end = how =>
            {
                Remove();
                Ending = how;
                try { done?.Invoke(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                finally { Ending = End.Skip; }
            };
            _advance = () =>
            {
                if (_index < _parts.Length - 1) { GoTo(_index + 1); return; }
                _end(End.Ok);
            };
            // SKIP LEAVES THE WHOLE TOUR (his rule, 2026-12-09): straight back to the wizard's window,
            // on its next step - the rest of this page is not wanted. "I did" goes part by part.
            _skipAll = () => _end(End.Skip);
            RoutedEventHandler finish = (s, e) => _advance();
            var skip = new Button { Content = "Skip", FontSize = 16, MinWidth = 90, Height = 32 };
            _skipBtn = skip;
            skip.Click += (s, e) => { if (!_pastCapturePending) { Diary("Skip pressed"); _skipAll(); } };
            // "OK", was "I did" until 2026-12-10 (his request); the comments here still call it "I did".
            var ok = new Button { Content = "OK", FontSize = 16, FontWeight = FontWeights.Bold, MinWidth = 90, Height = 32,
                                  Margin = new Thickness(10, 0, 0, 0) };
            _okBtn = ok;
            ok.Click += (s, e) => { if (!_pastCapturePending) { Diary("OK pressed"); finish(s, e); } };
            // BACK (his request, 2026-12-09): to the part before, on the left, away from the two that
            // go forward. Not there on the first part, which has nothing before it.
            var back = new Button { Content = "Back", FontSize = 16, MinWidth = 90, Height = 32, Margin = new Thickness(0, 0, 10, 0) };
            _backBtn = back;
            back.Click += (s, e) => { if (!_pastCapturePending) { Diary("Back pressed"); GoBack(); } };
            var buttons = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(back, Dock.Left);
            DockPanel.SetDock(ok, Dock.Right);
            DockPanel.SetDock(skip, Dock.Right);
            buttons.Children.Add(back);
            buttons.Children.Add(ok);
            buttons.Children.Add(skip);
            _stepName = new TextBlock
            {
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xEB, 0x3B)),   // yellow
                Margin = new Thickness(0, 0, 12, 4),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = BubbleTextWidth - 120,   // the count and the round arrows beside it
            };
            var topLine = new StackPanel { Orientation = Orientation.Horizontal };
            topLine.Children.Add(_stepName);
            topLine.Children.Add(_count);
            // SAY IT AGAIN (his request, 2026-12-20): at the bubble's top right corner, the two round arrows of
            // the Google Drive Sync cloud (his choice, the same day; it was a rewind sign). They turn while
            // the voice is heard (his request), as they do on the cloud.
            _againTurn = new System.Windows.Media.RotateTransform();
            _againBtn = new Button
            {
                Content = new System.Windows.Shapes.Path
                {
                    Data = System.Windows.Media.Geometry.Parse(MainWindow.TwoArrows),
                    Stroke = System.Windows.Media.Brushes.White,
                    StrokeThickness = 2.6,
                    StrokeStartLineCap = System.Windows.Media.PenLineCap.Round,
                    StrokeEndLineCap = System.Windows.Media.PenLineCap.Round,
                    StrokeLineJoin = System.Windows.Media.PenLineJoin.Round,
                    Stretch = System.Windows.Media.Stretch.Uniform,
                    Width = 21,   // the height follows, so the middle of the box is the middle of the arrows
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = _againTurn,
                },
                Cursor = Cursors.Hand,
                Focusable = false,
                VerticalAlignment = VerticalAlignment.Top,
                ToolTip = "Say it again",
                Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                    "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' "
                    + "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>"
                    + "<Border x:Name='face' Width='32' Height='28' CornerRadius='6' Background='#01FFFFFF'>"
                    + "<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>"
                    + "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'>"
                    + "<Setter TargetName='face' Property='Background' Value='#55FFFFFF'/></Trigger></ControlTemplate.Triggers>"
                    + "</ControlTemplate>"),
            };
            _againBtn.Click += (s, e) => { Diary("Say it again pressed"); VoiceAlerts.SayCard(_text.Text); };
            var top = new DockPanel();
            DockPanel.SetDock(_againBtn, Dock.Right);
            top.Children.Add(_againBtn);
            top.Children.Add(topLine);
            var stack = new StackPanel();
            stack.Children.Add(top);
            stack.Children.Add(_text);
            stack.Children.Add(buttons);
            _bubble = new Border
            {
                Background = accent,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 12, 16, 12),
                Child = stack,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = 0.5 },
            };
            _kids.Add(_bubble);

            VoiceAlerts.CardTalkingChanged += TalkingChanged;   // until Remove
            root.LayoutUpdated += Follow;
            MouseLeftButtonDown += (s, e) => { if (!_bubble.IsMouseOver) e.Handled = true; };
        }

        // The box moves when the window is resized or the page scrolled; it vanishes when another
        // page is picked.
        private void Follow(object sender, EventArgs e)
        {
            if (_moving) return;
            Rect r = Rect.Empty;
            foreach (var t in _targets)
            {
                if (t == null || !t.IsVisible) continue;
                try
                {
                    var b = t.TransformToAncestor(AdornedElement).TransformBounds(new Rect(t.RenderSize));
                    r.Union(b);
                }
                catch (Exception) { }
            }
            if (r.IsEmpty)
            {
                Diary("LOST: part " + (_index + 1) + " - its boxes are not on the screen; the tour ends");
                Remove();
                try { _lost?.Invoke(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                return;
            }
            r.Inflate(8, 8);
            if (r != _hole)
            {
                _hole = r;
                InvalidateArrange();
                InvalidateVisual();
            }
        }

        protected override int VisualChildrenCount => _kids.Count;
        protected override System.Windows.Media.Visual GetVisualChild(int index) => _kids[index];

        protected override Size MeasureOverride(Size constraint)
        {
            _bubble.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return AdornedElement.RenderSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            if (_hole.IsEmpty) Follow(null, EventArgs.Empty);
            if (_hole.IsEmpty) return finalSize;
            _frame.Arrange(_hole);
            // The glow only OUTSIDE the frame: inside, it tinted the lit settings orange.
            _frame.Clip = new System.Windows.Media.CombinedGeometry(System.Windows.Media.GeometryCombineMode.Exclude,
                new System.Windows.Media.RectangleGeometry(new Rect(-40, -40, _hole.Width + 80, _hole.Height + 80)),
                new System.Windows.Media.RectangleGeometry(new Rect(4, 4, Math.Max(0, _hole.Width - 8), Math.Max(0, _hole.Height - 8)), 4, 4));

            // THE BUBBLE NEVER COVERS THE LIT BOX (his report, 2026-12-09: on the LoTW page it sat on
            // the very tick he had to click). Right of the box, else below, else left, else above -
            // the first place where it fits whole inside the window. If none does, the window's
            // bottom-right corner: the end of a box is what matters least, its start the most.
            Size area = AdornedElement.RenderSize;
            Size b = _bubble.DesiredSize;
            const double gap = 20, edge = 4;
            // TALLER THAN THE WINDOW (his screenshot, 2026-12-14: a low CW Decoder window cut the bubble's last
            // lines and its buttons off): wider, so fewer lines, until it fits. Usual width again on the next part.
            // ONCE FOR EACH SITUATION. A width tried and put back asks WPF for another layout, which would try it
            // again, and so on for ever: the program froze for 11 s while the example station window was open over
            // the CW Decoder (his log, 2026-12-14).
            var above = WindowsAbove();
            string situation = _index + "|" + area + "|" + string.Join(" ", above);
            bool mayWiden = situation != _widthTriedFor;
            _widthTriedFor = situation;
            foreach (double wide in new[] { 440.0, 520.0, 600.0, 700.0, 800.0, 900.0 })
            {
                if (!mayWiden) break;
                if (b.Height <= area.Height - 2 * edge) break;
                double was = _text.MaxWidth;
                if (wide <= was) continue;
                _text.MaxWidth = wide;
                RemeasureBubble();
                if (_bubble.DesiredSize.Width > area.Width - 2 * edge)
                {
                    _text.MaxWidth = was;
                    RemeasureBubble();
                    b = _bubble.DesiredSize;
                    break;
                }
                b = _bubble.DesiredSize;
            }
            var spots = new[]
            {
                new Point(_hole.Right + gap, _hole.Top),
                new Point(_hole.Left, _hole.Bottom + gap),
                new Point(_hole.Left - gap - b.Width, _hole.Top),
                new Point(_hole.Left, _hole.Top - gap - b.Height),
            };
            // Windows that sit ON TOP of this one (the map, owned by the main window) hide whatever is
            // drawn under them - his report, 2026-12-09: the bubble went behind the map. Keep clear of them.
            double x = area.Width - b.Width - edge, y = area.Height - b.Height - edge;
            bool found = false;
            foreach (var p in spots)
            {
                double px = Math.Max(edge, Math.Min(p.X, area.Width - b.Width - edge));   // slide along, inside
                double py = Math.Max(edge, Math.Min(p.Y, area.Height - b.Height - edge));
                var r = new Rect(px, py, b.Width, b.Height);
                if (!r.IntersectsWith(_hole) && !above.Exists(a => a.IntersectsWith(r))) { x = px; y = py; found = true; break; }
            }
            // Every place that lines the bubble up with the lit box, the window's edges or an obstacle's
            // edge; the one clear of the obstacles that is nearest the lit box.
            bool Search(System.Collections.Generic.List<Rect> obstacles, double g = gap)
            {
                var xs = new System.Collections.Generic.List<double> { _hole.Right + g, _hole.Left, _hole.Right - b.Width,
                    _hole.Left - g - b.Width, edge, area.Width - b.Width - edge };
                var ys = new System.Collections.Generic.List<double> { _hole.Top, _hole.Bottom + g, _hole.Top - g - b.Height,
                    _hole.Bottom - b.Height, edge, area.Height - b.Height - edge };
                foreach (var a in obstacles)
                {
                    xs.Add(a.Left - g - b.Width); xs.Add(a.Right + g);
                    ys.Add(a.Top - g - b.Height); ys.Add(a.Bottom + g);
                }
                double best = double.MaxValue;
                bool ok = false;
                foreach (double cx in xs)
                    foreach (double cy in ys)
                    {
                        double px = Math.Max(edge, Math.Min(cx, area.Width - b.Width - edge));
                        double py = Math.Max(edge, Math.Min(cy, area.Height - b.Height - edge));
                        var r = new Rect(px, py, b.Width, b.Height);
                        if (r.IntersectsWith(_hole) || obstacles.Exists(a => a.IntersectsWith(r))) continue;
                        double dx = Math.Max(0, Math.Max(_hole.Left - r.Right, r.Left - _hole.Right));
                        double dy = Math.Max(0, Math.Max(_hole.Top - r.Bottom, r.Top - _hole.Bottom));
                        double d = dx * dx + dy * dy;
                        if (d < best) { best = d; x = px; y = py; ok = true; }
                    }
                return ok;
            }
            // None of the four plain places is clear (his report, 2026-12-09: below the Holyland box the
            // bubble still ran under the map): search every place clear of all of them.
            if (!found && above.Count > 0) found = Search(above);
            // A WIDER, SHORTER BUBBLE (his report, 2026-12-09: in a 1031 x 706 window the Tools menu took
            // the left, the map the right, and below the map was 556 wide but only 256 high - the 387 x 285
            // bubble fitted nowhere). Its text is allowed wider, which makes it fewer lines, and the
            // search runs again. Back to the usual width on the next part (GoTo).
            if (!found && above.Count > 0 && _text.MaxWidth >= 480) found = Search(above, 2);   // widened for this before
            if (!found && mayWiden && above.Count > 0 && _text.MaxWidth < 480)
            {
                double usual = _text.MaxWidth;
                // Closer to the windows too: 2 more than their shadows (each obstacle is already 10 larger).
                foreach (double wide in new[] { 480.0, 520.0 })
                {
                    _text.MaxWidth = wide;
                    RemeasureBubble();
                    b = _bubble.DesiredSize;
                    if (Search(above) || Search(above, 2)) { found = true; break; }
                }
                if (!found)
                {
                    _text.MaxWidth = usual;
                    RemeasureBubble();
                    b = _bubble.DesiredSize;
                }
            }
            // STILL NONE (his report, 2026-12-09: the Tools menu covered the bubble - between the open
            // menu and the map there was no room): keep clear of the part's own box at least - an open
            // menu is what the bubble talks about - and let a window above cover it if it must.
            if (!found)
            {
                Rect own = PartAboveRect();
                if (!own.IsEmpty)
                {
                    found = Search(new System.Collections.Generic.List<Rect> { own });
                    if (_loggedPlacement != _index)
                    {
                        _loggedPlacement = _index;
                        Log.Warn("Setup Wizard bubble: no place clear of every window above; area " + area + ", lit " + _hole
                                 + ", bubble " + b + ", above [" + string.Join(" | ", above) + "], own " + own
                                 + (found ? ", placed at " + x + "," + y : ", NO place clear of the open menu"));
                    }
                }
            }
            if (!found)   // nothing clear of the windows above: at least never on the lit box
                foreach (var p in spots)
                {
                    double px = Math.Max(edge, Math.Min(p.X, area.Width - b.Width - edge));
                    double py = Math.Max(edge, Math.Min(p.Y, area.Height - b.Height - edge));
                    if (!new Rect(px, py, b.Width, b.Height).IntersectsWith(_hole)) { x = px; y = py; break; }
                }
            x = Math.Max(edge, x);
            y = Math.Max(edge, y);
            _bubble.Arrange(new Rect(new Point(x, y), b));
            return finalSize;
        }

        // The rectangles (in this layer's units) of the app's visible windows that are always above the
        // window being toured: ones it owns (directly or further down) and Topmost ones.
        private System.Collections.Generic.List<Rect> WindowsAbove()
        {
            var list = new System.Collections.Generic.List<Rect>();
            try
            {
                Window host = Window.GetWindow(AdornedElement);
                if (host == null || PresentationSource.FromVisual(AdornedElement) == null) return list;
                foreach (Window w in Application.Current.Windows)
                {
                    if (w == host || !w.IsVisible || w.WindowState == WindowState.Minimized || w is SetupWizardWindow) continue;
                    bool owned = w.Topmost;
                    for (Window o = w.Owner; o != null && !owned; o = o.Owner) owned = o == host;
                    if (!owned || PresentationSource.FromVisual(w) == null) continue;
                    Point a = AdornedElement.PointFromScreen(w.PointToScreen(new Point(0, 0)));
                    Point z = AdornedElement.PointFromScreen(w.PointToScreen(new Point(w.ActualWidth, w.ActualHeight)));
                    var r = new Rect(a, z);
                    r.Inflate(10, 10);   // its frame and shadow
                    list.Add(r);
                }
            }
            catch (Exception ex) { Log.Swallow(ex); }
            // The part's own box after the windows, and on its own: one window that fails above must
            // not lose it.
            Rect own = PartAboveRect();
            if (!own.IsEmpty) list.Add(own);
            return list;
        }

        // The part's Above box (an open menu, the window a part opened), in this layer's units; Empty if
        // none. With an Above2 (a submenu beside its menu), the box round both.
        private Rect PartAboveRect()
        {
            var part = _parts != null && _index < _parts.Length ? _parts[_index] : null;
            Rect r1 = RectOf(part?.Above), r2 = RectOf(part?.Above2);
            if (r1.IsEmpty) return r2;
            if (!r2.IsEmpty) r1.Union(r2);
            return r1;
        }

        private Rect RectOf(Func<FrameworkElement> get)
        {
            try
            {
                var el = get?.Invoke();
                if (el != null && el.IsVisible && PresentationSource.FromVisual(el) != null)
                {
                    Point a = AdornedElement.PointFromScreen(el.PointToScreen(new Point(0, 0)));
                    Point z = AdornedElement.PointFromScreen(el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight)));
                    var r = new Rect(a, z);
                    r.Inflate(10, 10);
                    return r;
                }
            }
            catch (Exception ex) { Log.Swallow(ex); }
            return Rect.Empty;
        }
        // A new text width reaches the bubble's size only if every box from the text up is measured
        // again: WPF skips a parent that was not itself marked, and kept the old size.
        private void RemeasureBubble()
        {
            for (System.Windows.DependencyObject d = _text; d != null && d != this; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
                (d as UIElement)?.InvalidateMeasure();
            _bubble.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }

        private string _widthTriedFor;      // the part, window size and windows above the bubble's width was last tried for
        private int _loggedPlacement = -1;
        private const double BubbleTextWidth = 360;   // the bubble's usual text width   // the part whose hard placement was written to the log

        protected override void OnRender(System.Windows.Media.DrawingContext dc)
        {
            if (_hole.IsEmpty) return;
            var all = new System.Windows.Media.RectangleGeometry(new Rect(AdornedElement.RenderSize));
            var hole = new System.Windows.Media.RectangleGeometry(_hole, 8, 8);
            var dim = new System.Windows.Media.CombinedGeometry(System.Windows.Media.GeometryCombineMode.Exclude, all, hole);
            // HOW DARK: 0xA0 (63%) was too dark (his request, 2026-12-09), 0x60 (38%) too light (2026-12-13) - 0x80 is half.
            dc.DrawGeometry(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x80, 0, 0, 0)), null, dim);
        }
    }

    // The wizard's window: one step at a time, Back / Next, and a button per step that opens the
    // settings window for it. Nothing is required - Next always moves on, Close ends it.
    internal class SetupWizardWindow : Window
    {
        private readonly MainWindow _main;
        private int _step;
        private readonly TextBlock _counter, _title, _text;
        private readonly WrapPanel _actions;
        private readonly ListBox _list;   // every step, always in view: a click goes straight to it
        // NO NEXT AND NO BACK HERE (his request, 2026-12-14): the list goes to any step, and a tour that is
        // done goes on to the next step by itself. Back in the tour's own bubble stays.
        private readonly Button _start;   // on the Welcome page only

        private class Step
        {
            public string Title, Text;
            public (string Label, Action Open)[] Buttons;
            // The parts of the step's tour, in the tour's order (his request, 2026-12-10): listed under
            // the step, and a click starts the tour at that part. KEEP IN STEP with the tour's parts.
            // A name starting with a tab is one level further in, under the sub-step before it (his
            // request, 2026-12-10: Log Workshop and Statistics under Tools); the index is still the part.
            public string[] Subs;
        }

        private readonly Step[] _steps;

        public SetupWizardWindow(MainWindow main)
        {
            _main = main;
            Title = "Setup Wizard";
            // Room for the list of all the steps beside the step itself (his request, 2026-12-09) - but never
            // taller than a small screen; the list scrolls then.
            double tall = Math.Min(840, SystemParameters.WorkArea.Height - 20);
            Width = 900;
            Height = tall;
            MinWidth = 820;
            MinHeight = tall;
            FontSize = 16;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "WindowBg");

            _steps = new[]
            {
                new Step
                {
                    Title = "Welcome",
                    Text = "This wizard takes you through the settings HolyLogger needs.\n\n"
                         + "Each step has a button that opens the right settings window, with the place to set lit up. "
                         + "Set it, then press OK.\n\n"
                         + "All the steps are in the list on the left. Click any step to go to it.\n\n"
                         + "A voice reads each card to you. The speaker at the top right turns the voice off and on. "
                         + "The two round arrows on a card say it again.",
                    Buttons = new (string, Action)[0]
                },
                // THE STEPS FOLLOW THE OPTIONS WINDOW'S LEFT BAR, top to bottom (his request, 2026-12-09),
                // and every setting on a page has its part in the tour. The Main Window step comes after
                // Personal Info, whose callsign, locator and square fill its boxes; the Cluster comes last,
                // as it has its own settings window.
                new Step
                {
                    Title = "General",
                    Subs = new[] { "Filter QSOs table", "Upload to IARC", "Heartbeat", "Validate HAM frequency", "Auto-save to the profile", "New version", "Omni-Rig or Hamlib", "Find my radio", "Open OmniRig or Hamlib", "Radio in other programs", "CW Mode", "CW via", "CW Decoder", "Input Device", "UDP Ports Manager", "ADIF Monitor Manager", "Audio Alerts", "Sound browser", ">*The sounds", ">*Folders and kinds", ">*OK or Cancel", "RTTY sending", "Recordings" },
                    Text = "Your radio, CW, the CW decoder, RTTY, other programs and alert sounds.",
                    // No OmniRig button here (his rule, 2026-12-09): OmniRig has its own Tools menu item,
                    // and it is guided when the Tools menu is.
                    Buttons = new (string, Action)[]
                    {
                        ("Open General Settings", () => _main.OpenOptionsTour(o => o.GeneralItem, o =>
                        {
                            var g = o.GeneralSettingsControlControlInstance;
                            var parts = new List<WizardSpotlight.Part>
                            {
                                new WizardSpotlight.Part("When Filter QSOs table by DX callsign is ticked, the QSOs table shows only your QSOs with the "
                                    + "station whose callsign you type.",
                                    g.CBX_IsFilterGrid),
                                // Verified in the code: the upload runs only while IARC has switched it on
                                // (the LiveLog flag read at start, checkForAutoUpload) - during its events.
                                new WizardSpotlight.Part("With Allow automatic upload to IARC, each QSO you log is sent to IARC at once. It works only "
                                    + "during an IARC event, when IARC turns it on.\n"
                                    + "At other times nothing is sent.",
                                    g.CBX_IsAllowLiveLog),
                                new WizardSpotlight.Part("Send heartbeat to HolyLogger On The Air shows you there, with your frequency and mode.\n"
                                    + "The small button at the top right of the main window turns it on and off too. Green is on, and gray is off.",
                                    g.CBX_ShowOnTheAir),
                                new WizardSpotlight.Part("Validate for HAM frequency warns you on Add (F1) when the frequency is not in a ham band. You can "
                                    + "still save.",
                                    g.CBX_ValidateHamFrequency),
                                new WizardSpotlight.Part("When Auto-save settings to active profile is ticked, HolyLogger saves your changes to your profile when you close it. It does not ask you.\n"
                                    + "If you untick it, HolyLogger asks you first. Then you choose Save or Don't save.\n"
                                    + "With no active profile the box is gray, and your changes are always remembered.",
                                    g.CBX_AutoSaveProfile),
                                new WizardSpotlight.Part("When Tell me when there is a new version is ticked, HolyLogger looks for one when it starts and "
                                    + "every hour.\n"
                                    + "Help > Check for updates works either way.",
                                    g.CBX_AutoCheckUpdates),
                                new WizardSpotlight.Part(() => "Tick Enable CAT with, and choose Omni-Rig or Hamlib. Both connect HolyLogger to your radio.\n"
                                    + "Hamlib comes with HolyLogger. Omni-Rig is a separate program that you install yourself.\n"
                                    + "If OmniRig is running when you choose Hamlib, HolyLogger asks you if it may close OmniRig, because Hamlib needs the radio for itself.\n"
                                    + (Hamlib.InUse ? "Then open the list of radios, type a part of the name, like 7300, and choose your radio. You can keep three radios." : "Then pick the rig number you set up in OmniRig."),
                                    g.CBX_EnableOmniRigCAT, g.RB_ViaOmniRig, g.RB_ViaHamlib, g.groupBox),
                                // The button is there only for a radio the search knows (MainWindow.CanFindRadio).
                                new WizardSpotlight.Part(() => (MainWindow.CanFindRadio()
                                        ? "Switch your radio on, connect its USB cable and press Find my radio. HolyLogger finds the COM port and the speed, and connects.\n"
                                          + "Nothing is changed in the radio itself.\n"
                                        : "Find my radio finds the COM port and the speed for you. With Omni-Rig it is here only for some radios. With Hamlib it is here for every radio, and works for those with a COM port.\n")
                                    + "The bold line at the top is green when your radio is connected, and red when it is not.\n"
                                    + "With Hamlib, connecting can take up to 30 seconds. A small circle turns there meanwhile.",
                                    g.OmniRigPollFrame),
                                // The Hamlib window has no tour of its own: it opens filled in, and most users only look at it.
                                new WizardSpotlight.Part(() => Hamlib.InUse
                                        ? "Open Hamlib shows the COM port, the speed and the other settings of your radio.\n"
                                          + "Usual values puts back the ones that suit your radio. Test asks the radio once, and tells you if it answers."
                                        : "Open OmniRig opens the window of OmniRig, where you choose your radio, its COM port and its speed."
                                          + (g.OmniRigPollNote.IsVisible ? "\nIf the note above the button is red, press it and do what the note says." : ""),
                                    g.OmniRigOpenBtn),
                                new WizardSpotlight.Part("With Hamlib, other programs can use your radio while HolyLogger runs.\n"
                                    + "In the other program, choose the radio Hamlib NET rigctl, with the address 127.0.0.1 and the port " + Hamlib.UsualPort + ". Do not give it the COM port.\n"
                                    + "If the other program must hold the radio itself, like TRXdeck, turn it around. Choose Hamlib NET rigctl here, in the list of radios.",
                                    g.RB_ViaHamlib),
                                new WizardSpotlight.Part("If your radio goes to CW-R when it should go to CW, tick Swap CW and CW-R.",
                                    MainWindow.GroupBoxOf(g.CBX_SwapCwSideband)),
                                new WizardSpotlight.Part("Choose how your radio is keyed for CW, then press Test to try it.\n"
                                    + "Start speed is your CW speed when HolyLogger starts. With CAT, it is set on the radio.",
                                    g.CwViaBox),
                                new WizardSpotlight.Part("For the CW Decoder, type the CW note you like to hear, 300 to 1000 Hz.\n"
                                    + "When Say a callsign is ticked, a decoded callsign that QRZ.com confirms is spoken. Test says "
                                    + "yours.\n"
                                    + "Tick the box to hide letters the AI decoder did not confirm.\n"
                                    + "On band switch, you can leave the text, show a bar with the band, or clear the text.",
                                    g.CwDecoderBox),
                                new WizardSpotlight.Part("In Input Device, choose the device the radio's audio comes in on, usually the radio's own USB "
                                    + "codec.\n"
                                    + "Record QSO needs it too. With System default it stays gray.\n"
                                    + "Press Set the radio for CW decoding once, before you first use the CW Decoder.",
                                    MainWindow.GroupBoxOf(g.CB_CwDecodeDevice)),
                                new WizardSpotlight.Part("UDP Ports Manager receives information from other software, and sends yours out to it.\n"
                                    + "Its window shows what to write to reach one program, one PC or every PC. A line sends nothing until you tick it.",
                                    g.BTN_UdpPorts),
                                new WizardSpotlight.Part("ADIF Monitor Manager adds new contacts from ADIF files that other software writes.",
                                    g.BTN_AdifMonitor),
                                new WizardSpotlight.Part("In Audio Alerts, you can have a beep when you type in a non-English keyboard.\n"
                                    + "You can also have a sound each time a QSO is saved. Browse opens the sound browser, which is shown next. "
                                    + "Chime goes back to the Windows chime, and Test plays the sound at the Volume you set.\n"
                                    + "Choose also the device the sounds play on. Pick your speakers, not the radio's USB codec.",
                                    MainWindow.GroupBoxOf(g.CBX_NonEnglishKeyBeep)),
                            };
                            // The window Browse opens. KEEP IN STEP with SoundBrowserParts.
                            _main.AddGuidedWindowPart(parts, MainWindow.GroupBoxOf(g.CBX_NonEnglishKeyBeep), null, "The sound browser opens.", () =>
                            {
                                var browser = g.NewQsoSavedSoundBrowser();
                                Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    try { g.BrowseQsoSavedSound(browser); }
                                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                                }));
                                return (browser, true);
                            }, w => MainWindow.SoundBrowserParts((SoundBrowserWindow)w));
                            parts.AddRange(new[]
                            {
                                new WizardSpotlight.Part("In RTTY sending, FSK keys a line of a COM port, and AFSK sends the tones to an audio device.\n"
                                    + "If you do not use RTTY, just press OK.",
                                    g.RttySendingBox),
                                new WizardSpotlight.Part("Recordings sets the kind of file that Record QSO and your voice messages are saved as.\n"
                                    + "MP3 files are much smaller. HolyLogger plays both.",
                                    g.RecordingsBox),
                            });
                            return parts.ToArray();
                        }, Done())),
                    }
                },
                new Step
                {
                    Title = "User Interface",
                    Subs = new[] { "What the main window shows", "Highlight last QSO", "CW keyer on CW", "CW windows on any CW", "Suggest list lines", "Map Auto Fit and distance", "The Enter key", "Log table rows", "Mark LoTW users", "Matrix on the main window", "Matrix modes", "Matrix colors", "Picture box", "Map", "Cluster", "Control Panel" },
                    Text = "What the main window shows, what Enter does, the map and the cluster.",
                    Buttons = new (string, Action)[] { ("Open User Interface Settings", () => _main.OpenOptionsTour(o => o.UlItem, o =>
                    {
                        var u = o.UserInterfaceControlInstance;
                        return new[]
                        {
                            new WizardSpotlight.Part("Tick what the main window shows: the network icon, the photo from QRZ.com.",
                                u.CBX_ShowNetworkFlag, u.CBX_ShowPhotoFromQrz),
                            new WizardSpotlight.Part("With Highlight last QSO, your last QSO stays at the top while the QSOs table is filtered by a "
                                + "callsign.",
                                u.CBX_DisplayLastQSOinGrid),
                            new WizardSpotlight.Part("Show CW keyer opens the keyer when the radio goes into CW.\n"
                                + "When it is not ticked, the keyer opens only with Ctrl+K or from the View menu.",
                                u.CBX_OpenCwKeyerOnCw),
                            new WizardSpotlight.Part("When Open on any switching to CW is ticked, the CW Keyer or the CW Decoder opens every time the "
                                + "radio goes into CW, even after you closed it.",
                                u.CBX_AlwaysOpenCwKeyerOnCw, u.CBX_AlwaysOpenCwDecoderOnCw),
                            new WizardSpotlight.Part("Choose how many callsigns the Suggest list shows while you type a callsign.",
                                u.LBL_SuggestRows, u.CB_CallsignSuggestionRows),
                            new WizardSpotlight.Part("Choose how much Auto Fit enlarges the map around the stations. Choose also kilometres or miles "
                                + "for the distance to a DX station.",
                                u.LBL_MapAutoFit, u.CB_MapAutoFitMargin, u.LBL_MapAutoFitPct, u.LBL_DistanceUnit, u.CB_MapDistanceUnit),
                            new WizardSpotlight.Part("Choose what the Enter key does in the main window: nothing, or add the QSO.",
                                u.groupBox),
                            // Two things in one frame, lit one at a time (his rule, 2026-12-09).
                            new WizardSpotlight.Part("Choose how many QSO rows the log table shows when you pick View > Window Layout > Factory Layout.",
                                u.CB_LogTableRows.Parent as FrameworkElement),
                            new WizardSpotlight.Part("Mark LOTW User tints the callsign of a station that uploads to LoTW yellow, in the log table, "
                                + "in the Log Workshop and in the DX Callsign box.",
                                u.CBX_MarkLotwUsers, u.MarkLotwNote),
                            new WizardSpotlight.Part("Tick it to see the matrix in the main window: on which bands and modes you worked the station.",
                                u.CBX_IsShowMatrix),
                            new WizardSpotlight.Part("Choose what the matrix shows: only the mode you are using now, or the modes you tick.",
                                u.SP_MatrixModes),
                            new WizardSpotlight.Part("A green tick means you worked the station on this band. Yellow behind it means the QSO is "
                                + "also confirmed. Tick who may confirm it: LoTW, eQSL, QRZ.com or Club Log. One of them is enough.\n"
                                + "White with a black frame means you have a paper card. Tick Paper card to see it.",
                                u.SP_MatrixSamples),
                            new WizardSpotlight.Part("Choose what the picture box shows when the map is not pinned there: nothing, a compass, the "
                                + "QRZ.com photo, or your own picture (Browse...).",
                                MainWindow.GroupBoxOf(u.RB_MapDisplay_None)),
                            new WizardSpotlight.Part("Choose if the map shows the day/night overlay, and if it is colored or black & white.\n"
                                + "View > Map shows or hides the map.",
                                MainWindow.GroupBoxOf(u.CBX_MapShowDayNight)),
                            new WizardSpotlight.Part("Active runs the Cluster, and Visible shows its window.\n"
                                + "Its other settings are behind the gear in the Cluster window.\n"
                                + "In its list, a blue callsign is one you worked before. A red * after it means not on this band or "
                                + "not in this mode.",
                                MainWindow.GroupBoxOf(u.CBX_ClusterActive)),
                            new WizardSpotlight.Part("Show Control Panel opens a small window with buttons to set the radio's bands and modes.",
                                MainWindow.GroupBoxOf(u.CBX_ShowRadioControlPanel)),
                        };
                    }, Done())) }
                },
                new Step
                {
                    Title = "My Station",
                    Subs = new[] { "Callsign, locator, square", "Address and club" },
                    Text = "Your callsign, grid locator and Holyland square, and your name, e-mail and address for contest logs.",
                    Buttons = new (string, Action)[] { ("Open Personal Info", () => _main.OpenOptionsTour(o => o.PersonalInfoItem, o =>
                    {
                        var p = o.PersonalInfoControlInstance;
                        return new[]
                        {
                            new WizardSpotlight.Part("Type your callsign, name, e-mail, grid locator and Holyland square.\n"
                                + "Your callsign, locator and square fill empty boxes in the main window.",
                                p.SP_Fields),
                            new WizardSpotlight.Part("Type your postal address and club here. They go into contest logs (Cabrillo).",
                                p.SP_FieldsRight),
                        };
                    }, Done())) }
                },
                new Step
                {
                    Title = "Main Window",
                    Subs = new[] { "The lock key", "Station Callsign", "Operator Callsign", "My Locator", "Holyland square", "The lock key again" },
                    Text = "The station boxes at the top of the main window: the callsign you are on the air with, "
                         + "your own callsign, your locator and Holyland square.",
                    Buttons = new (string, Action)[] { ("Show Main Window", () =>
                    {
                        var done = Done();
                        Hide();
                        _main.TourStationBoxes(done, () => { if (!IsVisible) Show(); Activate(); });
                    }) }
                },
                // KEEP IN STEP with TourQsoEntry.
                new Step
                {
                    Title = "Entering a QSO",
                    Subs = new[] { "Frequency", "Band and Mode", "CAT or Manual", "DX Callsign", "Suggest", "QRZ.com icon",
                                   "Date and time", "Exchange", "RST", "QTH", "Name, entity, state",
                                   "Locator and zones", "Comment", "IOTA, SOTA, POTA, WWFF", "Activity", "Add", "Clear", "Spot",
                                   "Worked before", "The log table", "Qso/Hour", "Undo", "Try Again", "Back to the last frequency" },
                    Text = "The boxes you fill in for each QSO, the buttons beside them, and the log table.",
                    Buttons = new (string, Action)[] { ("Show the QSO Boxes", () =>
                    {
                        var done = Done();
                        Hide();
                        _main.TourQsoEntry(done, () => { if (!IsVisible) Show(); Activate(); });
                    }) }
                },
                new Step
                {
                    Title = "Main Window Menus",
                    // KEEP IN STEP with the tour's parts (TourMenus) and the windows' own parts
                    // (AddLogManagerPart, AddProfileManagerPart, AddToolsWindowParts): '>' = under the one above, '*' = a part
                    // of the window it opens.
                    Subs = new[] { "File", ">Log Manager",
                                   ">>*Your logs", ">>*New log", ">>*Import", ">>*Activate & Open, Callsigns",
                                   ">>*Deleted Logs, Copy, Search, Log Fixer", ">>*Export", ">>*Database sync",
                                   ">Profile Manager",
                                   ">>*Your profiles", ">>*Activate or stop", ">>*Save and store", ">>*Rename and delete", ">>*Export", ">>*Import",
                                   "View", ">Window Layout", ">Log Table Columns", ">>*The columns", ">>*Confirmations", ">>*OK and Standard", ">Who Spotted Me",
                                   ">>*Sources and colours", ">>*Who heard you", ">>*The map", ">>*Frequency, CW and CALL", "Tools", ">Upload queues", ">Log Workshop",
                                   ">>*Search boxes", ">>*Confirmed on", ">>*Uploaded to", ">>*Dates, Any text, Search",
                                   ">>*Statistics and Log Fixer", ">>*Working beside the Log Fixer", ">>*More in the Log Fixer", ">>*The QSOs found",
                                   ">Statistics", ">>*The folders", ">>*QSO and DXCC", ">>*Entities", ">>*LoTW confirmations",
                                   ">>*Potential Certificates", ">>*One certificate", ">>*Achievements Summary",
                                   "Links", "My Favorite Channels", "Help", ">Help > Support", ">The mail window" },
                    Text = "What is in each menu at the top of the main window.",
                    Buttons = new (string, Action)[] { ("Show the Menus", () =>
                    {
                        var done = Done();
                        Hide();
                        _main.TourMenus(done, () => { if (!IsVisible) Show(); Activate(); });
                    }) }
                },
                // THE MACRO BUTTONS, THE MAP, THE CW KEYER AND THE CW DECODER (his request, 2026-12-10).
                // KEEP IN STEP with the tours' parts (TourMacroButtons and its MacrosEditorParts,
                // TourMap, TourCwKeyer, TourCwDecoder).
                new Step
                {
                    Title = "Macro Buttons",
                    Subs = new[] { "The Msg buttons", "Repeat a message", "CQ or ANS", "The CW line", "The macro set",
                                   "Macros Editor", ">*Macro sets", ">*Keyer keys", ">*Standard contest texts", ">*Wait between repeats", ">*Msg buttons", ">*Key colors", ">*Shortcuts",
                                   ">*AR, BT, SK, AS", ">*Faster and slower", ">*Joined letters", ">*Short numbers",
                                   ">*QRL?", ">*Save",
                                   "Audio Messages", ">*Play from", ">*Microphone", ">*The four messages", ">*Playing", ">*The ? button",
                                   "Record QSO", "PLAY" },
                    Text = "The four macro buttons on the main window, where their CW texts and SSB recordings are made, "
                         + "and the Record QSO and PLAY buttons.",
                    Buttons = new (string, Action)[] { ("Show the Macro Buttons", () =>
                    {
                        var done = Done();
                        Hide();
                        _main.TourMacroButtons(done, () => { if (!IsVisible) Show(); Activate(); });
                    }) }
                },
                new Step
                {
                    Title = "Map",
                    Subs = new[] { "Path and spots", "Home and zoom", "Map kind and pin", "Your antenna" },
                    Text = "The map on the main window: the path to the DX station and the cluster spots.",
                    Buttons = new (string, Action)[] { ("Show the Map", () =>
                    {
                        var done = Done();
                        Hide();
                        _main.TourMap(done, () => { if (!IsVisible) Show(); Activate(); });
                    }) }
                },
                new Step
                {
                    Title = "CW Keyer",
                    Subs = new[] { "Typing line", "Keep on top", "The key", "Sent text", "Macro buttons", "Gen, Run, S&P", "Type or Enter", "Break-in", "Speed", "Macro set and settings" },
                    Text = "Type CW and your radio sends it.",
                    Buttons = new (string, Action)[] { ("Show the CW Keyer", () =>
                    {
                        var done = Done();
                        Hide();
                        _main.TourCwKeyer(done, () => { if (!IsVisible) Show(); Activate(); });
                    }) }
                },
                new Step
                {
                    Title = "CW Decoder",
                    Subs = new[] { "Waterfall", "Keep on top", "Decoded text", "Bold, grey, white on blue", "Callsign colours", "Callsign marks", "Station window", "Filter waterfall", "Auto tune and pitch", "The loudspeaker", "Level and speed", "Save and Clear", "Settings" },
                    Text = "It listens to your radio and reads the CW.",
                    Buttons = new (string, Action)[] { ("Show the CW Decoder", () =>
                    {
                        var done = Done();
                        Hide();
                        _main.TourCwDecoder(done, () => { if (!IsVisible) Show(); Activate(); });
                    }) }
                },
                // ONE STEP PER LOGBOOK, so "I did" always has a next step to go to.
                new Step
                {
                    Title = "QRZ.com",
                    Subs = new[] { "Login", "QRZ Logbook", "Other callsigns", "On exit" },
                    Text = "Your QRZ.com login, for callsign lookups and the QRZ logbook.\n\nNo QRZ.com account? Click the next step in the list.",
                    Buttons = new (string, Action)[] { ("Open QRZ Settings", () => _main.OpenOptionsTour(o => o.QRZItem, o =>
                    {
                        var q = o.QRZServicesControlInstance;
                        return new[]
                        {
                            new WizardSpotlight.Part("Type your QRZ.com user name and password.\nThen press Test Connection.",
                                q.LBL_QrzUserName, q.BTN_ShowPassword, q.TestConnectionBtn),
                            new WizardSpotlight.Part("Do you want to upload your QSOs to your QRZ.com logbook?\n"
                                + "Tick Use QRZ Logbook, press Get My QRZ API Key Automatically, then press Test.\n"
                                + "Then tick Automatically upload each QSO.",
                                q.CBX_UseQrzLogbook.Parent as FrameworkElement, q.TB_ApiKey,
                                q.GetKeyBtn.Parent as FrameworkElement, q.CB_AutoPush),
                            new WizardSpotlight.Part("Did you log QSOs under another callsign too? Type that callsign and its QRZ logbook key here, so "
                                + "its confirmations are downloaded as well.\n"
                                + "If you have no other callsign, leave it empty.",
                                q.DG_MoreKeys, q.RemoveKeyBtn),
                            new WizardSpotlight.Part("Choose what to do with QSOs not yet uploaded when you close HolyLogger.",
                                q.CB_OnExit.Parent as FrameworkElement),
                        };
                    }, Done())) }
                },
                // THE FREE SECOND SOURCE (2026-12-31), after QRZ because it is asked after QRZ.
                new Step
                {
                    Title = "HamQTH",
                    Subs = new[] { "Use HamQTH", "Login", "Open a free account" },
                    Text = "HamQTH.com is a free callsign site. HolyLogger asks it when QRZ.com gives no name or no locator.\n\n"
                         + "You do not want to use HamQTH? Click the next step in the list.",
                    Buttons = new (string, Action)[] { ("Open HamQTH Settings", () => _main.OpenOptionsTour(o => o.HamQthItem, o =>
                    {
                        var h = o.HamQthServiceControlInstance;
                        return new[]
                        {
                            new WizardSpotlight.Part("Leave this ticked, and HolyLogger asks HamQTH when QRZ.com gives no name or no locator.\n"
                                + "It fills in only the boxes that are still empty.",
                                h.CBX_UseHamQth.Parent as FrameworkElement),
                            new WizardSpotlight.Part("Type your HamQTH user name and password.\nThen press Test Connection.",
                                h.TB_UserName, h.PB_Password, h.TG_ShowPassword, h.TestBtn),
                            new WizardSpotlight.Part("You have no HamQTH account? Press this button and register. It is free.",
                                h.RegisterBtn),
                        };
                    }, Done())) }
                },
                new Step
                {
                    Title = "eQSL",
                    Subs = new[] { "Login", "Upload each QSO", "On exit" },
                    Text = "Your eQSL.cc login.\n\nNo eQSL account? Click the next step in the list.",
                    Buttons = new (string, Action)[] { ("Open eQSL Settings", () => _main.OpenOptionsTour(o => o.EqslItem, o =>
                    {
                        var q = o.EqslServiceControlInstance;
                        return new[]
                        {
                            new WizardSpotlight.Part("Tick Use eQSL for QSOs logging.\n"
                                + "Then press Add row and type your callsign, eQSL user name and password.\n"
                                + "Select the row and press Test Connection (selected).",
                                q.CBX_UseEqsl.Parent as FrameworkElement, q.AddBtn, q.DG_Accounts,
                                q.TestConnectionBtn.Parent as FrameworkElement),
                            new WizardSpotlight.Part("Tick this to upload each QSO to eQSL as soon as you log it.",
                                q.CB_AutoUpload),
                            new WizardSpotlight.Part("Choose what to do with QSOs not yet uploaded when you close HolyLogger.",
                                q.CB_OnExit.Parent as FrameworkElement),
                        };
                    }, Done())) }
                },
                new Step
                {
                    Title = "Club Log",
                    Subs = new[] { "Login", "Upload each QSO", "On exit" },
                    Text = "Your Club Log login.\n\nNo Club Log account? Click the next step in the list.",
                    Buttons = new (string, Action)[] { ("Open Club Log Settings", () => _main.OpenOptionsTour(o => o.ClublogItem, o =>
                    {
                        var c = o.ClublogServiceControlInstance;
                        return new[]
                        {
                            new WizardSpotlight.Part("Tick Use Club Log for QSOs logging.\nThen type your Club Log e-mail and password, and press Test Connection.",
                                c.CBX_UseClublog.Parent as FrameworkElement, c.TB_Email.Parent as FrameworkElement,
                                c.TestBtn.Parent as FrameworkElement),
                            new WizardSpotlight.Part("Tick this to upload each QSO to Club Log as soon as you log it.",
                                c.CB_AutoUpload),
                            new WizardSpotlight.Part("Choose what to do with QSOs not yet uploaded when you close HolyLogger.",
                                c.CB_OnExit.Parent as FrameworkElement),
                        };
                    }, Done())) }
                },
                new Step
                {
                    Title = "LoTW",
                    Subs = new[] { "Login", "TQSL", "Test TQSL", "Station locations", "On exit" },
                    Text = "Your ARRL Logbook of the World (LoTW) details.\n\nNo LoTW account? Click the next step in the list.",
                    Buttons = new (string, Action)[] { ("Open LoTW Settings", () => _main.OpenOptionsTour(o => o.LotwItem, o =>
                    {
                        var l = o.LotwControlInstance;
                        // Left out on purpose: Reset Upload Queue - a repair tool, not part of setting up.
                        return new[]
                        {
                            // The yellow master tick first: the page stays grey until it is ticked.
                            new WizardSpotlight.Part("Tick Use LoTW for QSOs logging.\nThen type your LoTW website username and password.",
                                l.CBX_UseLotw.Parent as FrameworkElement, l.TB_WebUser.Parent as FrameworkElement),
                            new WizardSpotlight.Part("Your QSOs are signed with the TQSL program.\n"
                                + "If TQSL is not found, press Browse and pick tqsl.exe.\n"
                                + "Type your certificate password, or leave it blank if it has none.",
                                l.TB_TqslPath.Parent as FrameworkElement, l.PB_Password.Parent as FrameworkElement),
                            new WizardSpotlight.Part("Press Test TQSL to check that TQSL works.",
                                l.TestBtn),
                            new WizardSpotlight.Part("Check that your callsign has a station location here.\n"
                                + "You do not type anything: the locations come from TQSL.\n"
                                + "Did you change them in TQSL? Press Refresh from TQSL.",
                                l.TB_CurrentCallsign.Parent is FrameworkElement row ? row.Parent as FrameworkElement : null,
                                l.DG_Locations, l.RefreshLocationsBtn.Parent as FrameworkElement),
                            new WizardSpotlight.Part("Choose what to do with QSOs not yet uploaded when you close HolyLogger.",
                                l.CB_UploadOnExit.Parent as FrameworkElement),
                        };
                    }, Done())) }
                },
                new Step
                {
                    Title = "Import Settings",
                    Text = "How QSOs from other software are taken in.",
                    Buttons = new (string, Action)[] { ("Open Import Settings", () => _main.OpenOptionsTour(o => o.ImportItem, o =>
                    {
                        var i = o.ImportControlInstance;
                        return new[]
                        {
                            new WizardSpotlight.Part("Tick it, and QSOs that come in by UDP from other software take "
                                + "the Operator from your main window's Operator box.",
                                i.CBX_IsOverrideOperator),
                        };
                    }, Done())) }
                },
                new Step
                {
                    Title = "Satellite Mode",
                    Subs = new[] { "Name and Tx shift", "Rx shift" },
                    Text = "For QSOs through a satellite.\n\nNo satellites? Click the next step in the list.",
                    Buttons = new (string, Action)[] { ("Open Satellite Settings", () => _main.OpenOptionsTour(o => o.SatelliteItem, o =>
                    {
                        var s = o.SatelliteControlInstance;
                        return new[]
                        {
                            new WizardSpotlight.Part("Tick Satellite Mode while you work through a satellite.\n"
                                + "Then type the satellite's name and its Tx shift in MHz.",
                                s.CBX_IsSatelliteMode, s.SatName_lbl, s.TB_SatelliteName, s.Shift_lbl, s.TB_SatelliteShift),
                            new WizardSpotlight.Part("The Rx shift is how far the frequency you receive is above the final frequency you send. "
                                + "For the QO-100 satellite, it is 8089.5.\n"
                                + "While Satellite Mode is ticked, the main window shows both frequencies. The arrow up is what you send, and the green arrow down is what "
                                + "you receive.\n"
                                + "You can change either one, and the other changes with it.",
                                s.RxShift_lbl, s.TB_SatelliteRxShift),
                        };
                    }, Done())) }
                },
                // KEEP IN STEP with TourRadioSetup. Its first name must also suit the one card shown when there is
                // no Radio Setup for his radio.
                new Step
                {
                    Title = "Radio Setup",
                    Subs = new[] { "Your radio's settings", "Find my radio", "When it is found", "Change speed", "Setup Profiles", "What the radio does now", "Stop transmitting", "Voice messages" },
                    Text = "Your radio's settings on one page, and Find my radio, which finds its COM port and speed for you.",
                    Buttons = new (string, Action)[] { ("Show Radio Setup", () =>
                    {
                        var done = Done();
                        Hide();
                        _main.TourRadioSetup(done, () => { if (!IsVisible) Show(); Activate(); });
                    }) }
                },
                // THE RADIO CONTROL PANEL (his request, 2026-12-09), with its four folders: the tour
                // opens each folder in turn before lighting it. Then Split and the spectrum width.
                new Step
                {
                    Title = "Radio Control Panel",
                    Subs = new[] { "Regular folder", "WWFF folder", "COTA folder", "Band limits folder", "Split", "Spectrum width" },
                    Text = "The frequencies behind the panel's band buttons, the Split button, and your radio's scope width.",
                    Buttons = new (string, Action)[] { ("Open Radio Control Panel Settings", () => _main.OpenOptionsTour(o => o.RadioPanelItem, o =>
                    {
                        var p = o.RadioControlPanelControlInstance;
                        return new[]
                        {
                            new WizardSpotlight.Part("In the Regular folder, each band button holds an SSB, a CW and an RTTY frequency. You may change "
                                + "any of them.\n"
                                + "Untick Select for a band your radio does not have.",
                                p.LB_Folder, p.FolderFrame) { Enter = () => p.LB_Folder.SelectedIndex = 0 },
                            new WizardSpotlight.Part("The WWFF folder holds the frequencies used while Activity is WWFF.\n"
                                + "An empty box uses the Regular one.",
                                p.LB_Folder, p.FolderFrame) { Enter = () => p.LB_Folder.SelectedIndex = 1 },
                            new WizardSpotlight.Part("The COTA folder holds the frequencies used while Activity is COTA.\n"
                                + "An empty box uses the Regular one.",
                                p.LB_Folder, p.FolderFrame) { Enter = () => p.LB_Folder.SelectedIndex = 2 },
                            new WizardSpotlight.Part("The Band limits folder shows where each band starts and ends. You only read it here.\n"
                                + "The limits cover all countries, so your own country may allow less.",
                                p.LB_Folder, p.FolderFrame) { Enter = () => p.LB_Folder.SelectedIndex = 3 },
                            new WizardSpotlight.Part("Split sets how far up the Split button moves your other VFO, for SSB and for CW, and the mouse "
                                + "wheel step.\n"
                                + "\"Split ends if main moves more than\" is a limit. Tune your main VFO farther than that, and "
                                + "split is turned off.",
                                p.SplitSettings) { Enter = () => p.LB_Folder.SelectedIndex = 0 },
                            new WizardSpotlight.Part("Press Spectrum width manager and choose your radio scope's width for each mode.\n"
                                + "Close it, then press OK.",
                                p.Btn_SpectrumWidths),
                        };
                    }, Done())) }
                },
                // THE ANTENNA ROTATOR (2026-12-22; the turning 2026-12-24).
                new Step
                {
                    Title = "Antenna Rotator",
                    Subs = new[] { "I have a rotator", "Another program", "Your rotator", "How often to read", "Test the connection", "Limited azimuth", "Auto turn", "Turn it on the map" },
                    Text = "The motor that turns your antenna.\n\nNo rotator? Click the next step in the list.",
                    Buttons = new (string, Action)[] { ("Open Antenna Rotator Settings", () => _main.OpenOptionsTour(o => o.RotatorItem, o =>
                    {
                        var r = o.RotatorHostInstance.Content as OptionsUserControls.RotatorSettingsControl;
                        if (r == null) return new[] { new WizardSpotlight.Part("Tell HolyLogger here which rotator you have.", o.RotatorHostInstance) };
                        return new[]
                        {
                            new WizardSpotlight.Part("If you have an antenna rotator, tick this.", r.WizUse),
                            new WizardSpotlight.Part("Tick this only if another program already controls your rotator. The boxes below then turn gray, "
                                + "because you do not need them.",
                                r.WizShared),
                            new WizardSpotlight.Part("Choose your rotator from the list. HolyLogger then asks for its COM port and speed, or for "
                                + "its network address.\n"
                                + "To try it without an antenna, choose Virtual rotator.",
                                r.WizOwn),
                            new WizardSpotlight.Part("This is how often HolyLogger asks the rotator where the antenna looks. 1 second is good for most "
                                + "rotators. Write a bigger number only if yours does not answer well.",
                                r.WizAsk),
                            new WizardSpotlight.Part("Press this to see if HolyLogger talks to your rotator. Green means it works. Red means it does not, and the text tells you what to check.",
                                r.WizTest),
                            new WizardSpotlight.Part("Write the direction your antenna must never pass, so the cables are safe. "
                                + "If north is the middle of your rotator's turn, it is 180.",
                                r.WizLimit),
                            new WizardSpotlight.Part("Tick this if you want the antenna to turn by itself when you type a callsign. "
                                + "Below it, write how big the difference must be before it turns.",
                                r.WizTurn),
                            new WizardSpotlight.Part("You turn the antenna on the Polar map. The yellow line shows where it looks now.\n"
                                + "Drag the yellow circle, and the antenna turns there. Or type a callsign and click its short path or its long path.\n"
                                + "A red STOP button is on the map while the antenna turns.",
                                r.WizHowTo),
                        };
                    }, Done())) }
                },
                new Step
                {
                    Title = "AI Service",
                    Subs = new[] { "Choose the service", "Get an API key", "Save the API key", "Choose the AI model" },
                    Text = "An AI service that helps you check your QSOs.\n\nNot wanted? Click the next step in the list.",
                    Buttons = new (string, Action)[] { ("Open AI Service Settings", () => _main.OpenOptionsTour(o => o.AiItem, o =>
                    {
                        var a = o.AiHostInstance.Children.OfType<AiServicePanel>().FirstOrDefault();
                        if (a == null) return new[] { new WizardSpotlight.Part("Choose the AI service and save its API key.", o.AiHostInstance) };
                        return new[]
                        {
                            new WizardSpotlight.Part("Choose the AI service. Google Gemini is free, and OpenRouter is paid.",
                                a.ServiceChooser),
                            new WizardSpotlight.Part(() => a.StepsBehindButton
                                    ? "Press Show me how to set this up. It shows you how to get your API key."
                                    : "Follow these steps to get your API key.",
                                a.ServiceHelp),
                            new WizardSpotlight.Part("Paste your API key here and press Save API key.",
                                a.KeyRow),
                            new WizardSpotlight.Part("This is the AI model to use. You can leave it as it is, or choose another one from the list.",
                                a.ModelRow),
                        };
                    }, Done())) }
                },
                // KEEP IN STEP with TourClusterWindow.
                new Step
                {
                    Title = "Cluster Window",
                    Subs = new[] { "The spots", "Right-click and sort", "The colour names", "Callsign colours", "Callsign marks", "Bands", "Modes",
                                   "Selected, All, Active", "Live Scale", "Last minutes", "Latest", "Undo", "The bell", "Only",
                                   "A, K and SFI", "The gear", "Keep on top" },
                    Text = "The stations other hams report now, and how to choose which of them you see.",
                    Buttons = new (string, Action)[] { ("Show the Cluster", () =>
                    {
                        var done = Done();
                        Hide();
                        _main.TourClusterWindow(done, () => { if (!IsVisible) Show(); Activate(); });
                    }) }
                },
                new Step
                {
                    Title = "Cluster Settings",
                    Subs = new[] { "LoTW users", "Auto fill DX callsign", "Plot spots on map", "QRZ card", "Spot source", "Sound alerts" },
                    Text = "How the Cluster shows its spots, where they come from, and the sound alerts.",
                    Buttons = new (string, Action)[] { ("Open Cluster Settings", () => _main.OpenClusterSettingsFromWizard(Done())) }
                },
                // KEEP IN STEP with ClusterAlertsParts.
                new Step
                {
                    Title = "Cluster Alerts",
                    Subs = new[] { "DXpeditions", "Alert on Entity", "Alert on USA State", "CQ and ITU Zone", "Callsigns and Mode", "Modes and bands", "Remove", "The ? button", "Callsign colours", "Callsign marks" },
                    Text = "Be told when a spot you are waiting for comes in.",
                    Buttons = new (string, Action)[] { ("Open Alerts", () =>
                    {
                        var done = Done();
                        Hide();
                        _main.TourClusterAlerts(done, () => { if (!IsVisible) Show(); Activate(); });
                    }) }
                },
                // KEEP IN STEP with BackupParts.
                new Step
                {
                    Title = "Backups & Restore",
                    Subs = new[] { "Backup Now", "Restore a backup", "Other Folder", "An extra copy", "A second folder", "Deleted logs" },
                    Text = "Keep your logs safe, and bring them back if something happens.",
                    Buttons = new (string, Action)[] { ("Open Backups & Restore", () =>
                    {
                        var done = Done();
                        Hide();
                        _main.TourBackups(done, () => { if (!IsVisible) Show(); Activate(); });
                    }) }
                },
                // KEEP IN STEP with TourCheckSettings and CheckSettingsParts. Last, when he has been through
                // the settings: what is still missing shows here.
                new Step
                {
                    Title = "Check My Settings",
                    Subs = new[] { "The sign beside the clock", "Check My Settings window",
                                   ">*Ready to log?", ">*The colors", ">*The Set button", ">*Check again" },
                    Text = "See what is set, what is still missing, and set it from there.",
                    Buttons = new (string, Action)[] { ("Show Check My Settings", () =>
                    {
                        var done = Done();
                        Hide();
                        _main.TourCheckSettings(done, () => { if (!IsVisible) Show(); Activate(); });
                    }) }
                },
                new Step
                {
                    Title = "All done",
                    Text = "HolyLogger is ready.\n\nYou can run this wizard again at any time from Tools > Setup Wizard.",
                    // NO BUTTON: the last tour's OK comes here, and a step's first button is pressed for him - the
                    // report opened again with no bubble and the wizard stayed hidden (his report, 2026-12-14).
                    Buttons = new (string, Action)[0]
                },
            };

            // THE LIST OF STEPS IS THE NAVIGATOR (his request, 2026-12-09): it replaces Back / Next. All
            // the steps are in view on the left, and a click on one goes straight to it.
            var outer = new Grid { Margin = new Thickness(18, 18, 24, 18) };
            outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });   // the longest sub-step name, whole
            outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // THE SUB-STEPS (his request, 2026-12-10): every step has its tour's parts listed under it,
            // and a click on one opens the tour right there. Rebuilt by ShowStep (FillList).
            _list = new ListBox { FontSize = 16, Margin = new Thickness(0, 0, 18, 0) };
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            // Scrolled by pixels, not by lines: the list is short, and FillList puts the scroll back
            // exactly where it was after rebuilding it.
            ScrollViewer.SetCanContentScroll(_list, false);
            _list.SelectionChanged += (s, e) =>
            {
                if (_filling || !(_list.SelectedItem is ListBoxItem li) || !(li.Tag is int[] at)) return;
                int step = at[0], sub = at[1];
                WizardSpotlight.Diary("list: " + (sub < 0 ? "step " + step + " " + _steps[step].Title : "sub-step " + SubName(_steps[step].Subs[sub]) + " of step " + step) + " clicked");
                // ONE CLICK OPENS, A DOUBLE-CLICK STARTS (his rule, 2026-12-10). One click picks the line
                // (and opens or closes its list - the line's own handler, on the release); the tour
                // starts on a double-click (below) or Enter. The list is NOT rebuilt here: rebuilt while
                // the button is still down, it could scroll, and the release would land on another line.
                if (step != _step) ShowStep(step);
            };
            // THE DOUBLE-CLICK: the tour starts at that line - a main step at its first part.
            // Counted here, not by Windows (his report, 2026-12-10: a double-click on Tools did nothing):
            // the first click opens Tools' list, which REBUILDS the lines, and Windows starts counting
            // again on a new line. Two presses on the same step or sub-step, quickly, are a double-click.
            _list.PreviewMouseLeftButtonDown += (s, e) =>
            {
                var item = ItemsControl.ContainerFromElement(_list, e.OriginalSource as DependencyObject) as ListBoxItem;
                if (!(item?.Tag is int[] at)) { _clicks = 1; return; }
                int now = Environment.TickCount;
                bool twice = _lastPress != null && _lastPress[0] == at[0] && _lastPress[1] == at[1]
                             && unchecked(now - _lastPressAt) <= System.Windows.Forms.SystemInformation.DoubleClickTime;
                _lastPress = twice ? null : at;   // a third press starts again
                _lastPressAt = now;
                _clicks = twice ? 2 : 1;
                if (!twice) return;
                e.Handled = true;
                WizardSpotlight.Diary("list: double-click on " + (at[1] < 0 ? "step " + at[0] + " " + _steps[at[0]].Title : "sub-step " + SubName(_steps[at[0]].Subs[at[1]])));
                StartFromList(at[0], at[1]);
            };
            // The keys too, as in any such list: Right opens the step picked, Left closes it, Enter
            // starts the tour there (as a double-click does).
            _list.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter && _list.SelectedItem is ListBoxItem sel && sel.Tag is int[] at0)
                {
                    e.Handled = true;
                    WizardSpotlight.Diary("list: Enter on " + (at0[1] < 0 ? "step " + at0[0] : "sub-step " + SubName(_steps[at0[0]].Subs[at0[1]])));
                    StartFromList(at0[0], at0[1]);
                    return;
                }
                if (!(_list.SelectedItem is ListBoxItem li) || !(li.Tag is int[] at) || at[1] >= 0) return;
                if (!HasSubs(_steps[at[0]])) return;
                if (e.Key == Key.Right && !_openSteps.Contains(at[0])) { ToggleStep(at[0], true); e.Handled = true; }
                else if (e.Key == Key.Left && _openSteps.Contains(at[0])) { ToggleStep(at[0], false); e.Handled = true; }
            };
            Grid.SetColumn(_list, 0);
            outer.Children.Add(_list);

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _counter = new TextBlock { FontSize = 16, Opacity = 0.7 };
            Grid.SetRow(_counter, 0);
            root.Children.Add(_counter);

            // THE SPEAKER (his request, 2026-12-20): the cards' speaking on and off, at the top right corner.
            var speaker = new Button
            {
                FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 22, Width = 44, Height = 36, Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Focusable = false,
                // A light blue button, the drawing black (his request, 2026-12-20).
                Background = new SolidColorBrush(Color.FromRgb(0x90, 0xCA, 0xF9)), Foreground = Brushes.Black,
            };
            // Blue under the mouse and pressed too: the dark scheme's own colours there would hide the black drawing.
            speaker.Resources["ButtonHoverBg"] = new SolidColorBrush(Color.FromRgb(0xBB, 0xDE, 0xFB));
            speaker.Resources["SelectionBg"] = new SolidColorBrush(Color.FromRgb(0x64, 0xB5, 0xF6));
            Action paintSpeaker = () =>
            {
                bool on = Properties.Settings.Default.WizardSpeaks;
                speaker.Content = on ? "\uE767" : "\uE74F";   // Segoe MDL2: Volume / Mute
                speaker.ToolTip = on ? "The cards are read aloud. Click to turn the voice off."
                                     : "The voice is off. Click to have the cards read aloud.";
            };
            paintSpeaker();
            speaker.Click += (s, e) =>
            {
                Properties.Settings.Default.WizardSpeaks = !Properties.Settings.Default.WizardSpeaks;
                SettingsFlush.RequestSave();
                if (!Properties.Settings.Default.WizardSpeaks) VoiceAlerts.StopCard();
                WizardSpotlight.Diary("speaker " + (Properties.Settings.Default.WizardSpeaks ? "on" : "off"));
                paintSpeaker();
            };
            Grid.SetRowSpan(speaker, 2);   // beside the counter and the title
            root.Children.Add(speaker);

            _title = new TextBlock { FontSize = 22, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 4, 0, 12) };
            _title.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            Grid.SetRow(_title, 1);
            root.Children.Add(_title);

            // THE BUTTON STANDS IN THE MIDDLE (his request, 2026-12-14), at the same place on every step:
            // equal room above and below it, the text at the top. A text that needs more pushes it down.
            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _text = new TextBlock { FontSize = 16, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Top };
            body.Children.Add(_text);
            _actions = new WrapPanel { Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
            Grid.SetRow(_actions, 1);
            body.Children.Add(_actions);
            var scroller = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            body.SetBinding(MinHeightProperty, new System.Windows.Data.Binding("ViewportHeight") { Source = scroller });
            Grid.SetRow(scroller, 2);
            root.Children.Add(scroller);
            Grid.SetColumn(root, 1);
            outer.Children.Add(root);

            var nav = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false };
            var close = new Button { Content = "Close", MinWidth = 100, Height = 34, FontSize = 16, IsCancel = true };
            close.Click += (s, e) => Close();
            DockPanel.SetDock(close, Dock.Left);
            nav.Children.Add(close);
            _start = new Button { Content = "Start", MinWidth = 100, Height = 34, FontSize = 16, FontWeight = FontWeights.Bold,
                                  IsDefault = true };
            _start.SetResourceReference(StyleProperty, "BlueActionButtonStyle");   // white over blue (his request, 2026-12-10)
            _start.Click += (s, e) => ShowStep(1);
            DockPanel.SetDock(_start, Dock.Right);
            nav.Children.Add(_start);
            Grid.SetRow(nav, 1);
            Grid.SetColumn(nav, 1);
            outer.Children.Add(nav);

            Content = outer;
            ShowStep(0);

            WindowBounds.Attach(this, "SetupWizard");
            Closed += (s, e) => { _closed = true; WizardSpotlight.PathOf = null; };
            // Esc closes the wizard, as Close does (his request, 2026-12-10) - the list or any button
            // having the keyboard.
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                WizardSpotlight.Diary("Esc pressed in the wizard window: closed");
                Close();
            };
        }

        // What "I did" in the spotlight does: the settings window closes and the wizard goes to the
        // step after the one the button was pressed on - unless he has moved the wizard meanwhile.
        private Action Done()
        {
            int from = _step;
            return () =>
            {
                // ONE LONG LIST OF SUB-STEPS (his concept, 2026-12-10): Back on the tour's first part
                // goes to the previous step's last part, OK on its last part to the next step's first.
                // Skip still leaves the tour for the wizard's next page.
                var how = WizardSpotlight.Ending;
                WizardSpotlight.Ending = WizardSpotlight.End.Skip;
                WizardSpotlight.NextBackable = false;   // in case a step's button opened no tour
                WizardSpotlight.Diary("tour of step " + from + " (" + _steps[from].Title + ") ended by " + how
                         + (_closed ? " - the wizard is closed" : ""));
                _main.CloseOptionsFromWizard();
                if (_closed) return;   // closed meanwhile: nothing to show
                if (how == WizardSpotlight.End.Back && _step == from) { TourOf(from - 1, int.MaxValue); return; }
                if (how == WizardSpotlight.End.Ok && _step == from) { TourOf(from + 1, 0); return; }
                if (_step == from) ShowStep(from + 1);
                if (!IsVisible) Show();   // stepped aside for a tour of the main window
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                // AND AGAIN ONCE THE TOURED WINDOW HAS GONE (his report, 2026-12-10: Esc did not close the
                // wizard after the CW Keyer's tour). The keyer is closed just before this, and Windows hands
                // the keyboard to another window only after that close is over - after this Activate.
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { if (!_closed && IsVisible && !IsActive) { WizardSpotlight.Diary("wizard window active again"); Activate(); } }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            };
        }

        private bool _filling;   // the list is being rebuilt: its selection changes are not clicks
        private bool _closed;    // the wizard window has closed: a tour that ends now shows nothing
        // THE STEPS WHOSE SUB-STEPS ARE OPEN (his request, 2026-12-10: the list grew too long). Each
        // main step has an arrow, as in Outlook's folder list: pointing right = closed, down = open.
        // All closed when the wizard opens.
        private readonly HashSet<int> _openSteps = new HashSet<int>();

        private void ToggleStep(int step, bool? open = null)
        {
            bool want = open ?? !_openSteps.Contains(step);
            // One step open at a time (his request, 2026-12-10): opening a step closes the others.
            if (want) { _openSteps.Clear(); _openSteps.Add(step); }
            else _openSteps.Remove(step);
            FillList(false);
        }

        private static bool HasSubs(Step st) => st.Subs != null && st.Subs.Length >= 2;

        private static ScrollViewer FindScroller(DependencyObject d)
        {
            if (d == null) return null;
            if (d is ScrollViewer found) return found;
            for (int k = 0; k < VisualTreeHelper.GetChildrenCount(d); k++)
            {
                var r = FindScroller(VisualTreeHelper.GetChild(d, k));
                if (r != null) return r;
            }
            return null;
        }

        // Sub-steps with sub-steps of their own (Tools), open: (step, sub).
        private readonly HashSet<(int, int)> _openSubs = new HashSet<(int, int)>();
        // THE NAMES IN Subs: each leading '>' is one level further in, under the sub-step above it
        // (his request, 2026-12-10: Log Workshop and Statistics under Tools, and the same wherever a
        // sub-step has sub-steps). A '*' after them marks a part of the WINDOW that sub-step opens
        // (the Log Manager's own parts): those are not parts of the step's tour, but of its side trip.
        private static int Depth(string sub) { int d = 0; while (d < (sub ?? "").Length && sub[d] == '>') d++; return d; }
        private static bool IsWindowPart(string sub) => (sub ?? "").TrimStart('>').StartsWith("*");
        private static string SubName(string sub) => (sub ?? "").TrimStart('>').TrimStart('*');
        private static bool HasChildren(string[] subs, int k) => k + 1 < subs.Length && Depth(subs[k + 1]) > Depth(subs[k]);
        // The bubble's path: the step, then the sub-step the part is, under the ones it is in.
        private string PathIn(int step, int part, int aside)
        {
            if (step < 0 || step >= _steps.Length) return "";
            var st = _steps[step];
            string path = st.Title;
            var subs = st.Subs;
            if (subs == null) return path;
            for (int k = 0; k < subs.Length; k++)
            {
                if (PlaceOf(subs, k) != (part, aside) || (k == 0 && part == 0 && aside < 0 && IsWindowPart(subs[0]))) continue;
                var chain = new List<string>();
                for (int j = k; j >= 0; j = ParentOf(subs, j)) chain.Insert(0, SubName(subs[j]));
                return path + " > " + string.Join(" > ", chain);
            }
            return path;
        }

        private static int ParentOf(string[] subs, int k)
        {
            int d = Depth(subs[k]);
            for (int j = k - 1; j >= 0; j--) if (Depth(subs[j]) < d) return j;
            return -1;
        }
        private bool AncestorsOpen(int step, string[] subs, int k)
        {
            for (int j = ParentOf(subs, k); j >= 0; j = ParentOf(subs, j))
                if (!_openSubs.Contains((step, j))) return false;
            return true;
        }
        // Where a sub-step is in the tour: its part, and for a window's part, its place in the window's
        // side trip (-1 for an ordinary part).
        private static (int part, int aside) PlaceOf(string[] subs, int k)
        {
            int part = -1, aside = -1;
            for (int j = 0; j <= k; j++)
            {
                if (IsWindowPart(subs[j])) aside++;
                else { part++; aside = -1; }
            }
            return (Math.Max(0, part), aside);
        }

        // scrollToCurrent: false when only a list was opened or closed - the list stays where it is.
        private void FillList() => FillList(true);
        private void FillList(bool scrollToCurrent)
        {
            _filling = true;
            // THE LIST STAYS WHERE IT WAS (found 2026-12-10): rebuilt, it jumped back to the top, so
            // the line under the mouse changed between the press and the release.
            var sv = FindScroller(_list);
            double offset = sv?.VerticalOffset ?? 0;
            try
            {
                _list.Items.Clear();
                ListBoxItem current = null;
                for (int i = 0; i < _steps.Length; i++)
                {
                    bool numbered = i > 0 && i < _steps.Length - 1;
                    bool hasSubs = HasSubs(_steps[i]);
                    bool open = hasSubs && _openSteps.Contains(i);
                    // The arrow shows whether the sub-steps are open. A step with no sub-steps keeps the same room empty,
                    // so all the step names start in one line.
                    var arrow = new TextBlock
                    {
                        Text = hasSubs ? (open ? "\uE70D" : "\uE76C") : "",   // chevron down / chevron right
                        FontFamily = new FontFamily("Segoe MDL2 Assets"),
                        FontSize = 12,   // a little smaller than the text (his request, 2026-12-10); an icon, not text
                        Width = 26,
                        VerticalAlignment = VerticalAlignment.Center,
                        Background = Brushes.Transparent,   // the whole box is clickable, not only the glyph's ink
                        Cursor = hasSubs ? Cursors.Hand : null,
                        ToolTip = hasSubs ? (open ? "Hide the sub-steps" : "Show the sub-steps") : null,   // the arrow
                    };
                    var head = new StackPanel { Orientation = Orientation.Horizontal };
                    head.Children.Add(arrow);
                    head.Children.Add(new TextBlock { Text = numbered ? i + ".  " + _steps[i].Title : _steps[i].Title });
                    var li = new ListBoxItem
                    {
                        Content = head,
                        Padding = new Thickness(4, 4, 8, 4),
                        Tag = new[] { i, -1 },
                        FontWeight = FontWeights.Bold,   // every main step bold (his request, 2026-12-10)
                    };
                    // A CLICK ON THE STEP OPENS ITS SUB-STEPS, a second click closes them (his request,
                    // 2026-12-10) - the arrow included. On the RELEASE: the press selects the step (and
                    // shows it), and the step already shown gets no selection change at all, so only
                    // the release is seen on both the first click and the second. HandledEventsToo:
                    // the list item takes the mouse for itself.
                    if (hasSubs)
                    {
                        int step = i;
                        li.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler((s, e) =>
                        {
                            e.Handled = true;
                            if (_clicks >= 2) return;   // the end of a double-click: the tour starts instead
                            Dispatcher.BeginInvoke(new Action(() => ToggleStep(step)));
                        }), true);
                    }
                    if (i == _step)
                    {
                        // The step shown stands out: in the accent colour.
                        li.SetResourceReference(ForegroundProperty, "AccentBrush");
                        current = li;
                    }
                    _list.Items.Add(li);
                    var subs = _steps[i].Subs;
                    if (!open) continue;
                    for (int k = 0; k < subs.Length; k++)
                    {
                        int depth = Depth(subs[k]);
                        // A deeper sub-step shows only when every sub-step above it is open.
                        if (!AncestorsOpen(i, subs, k)) continue;
                        bool parent = HasChildren(subs, k);
                        var sli = new ListBoxItem
                        {
                            // well to the right of its step (his request, 2026-12-10), each level further;
                            // one with an arrow starts the arrow's width earlier, so the names line up
                            Padding = new Thickness(64 + 30 * depth - (parent ? 26 : 0), 3, 8, 3),
                            Tag = new[] { i, k },
                            ToolTip = parent ? "Click: show or hide what is under it. Double-click: start the tour here"
                                             : "Double-click: start the tour here",
                        };
                        if (parent)
                        {
                            // THE SAME ARROW AS A MAIN STEP, on its left (his request, 2026-12-10). A press
                            // opens or closes the sub-steps under it; the tour starts from those.
                            bool subOpen = _openSubs.Contains((i, k));
                            var head2 = new StackPanel { Orientation = Orientation.Horizontal };
                            head2.Children.Add(new TextBlock
                            {
                                Text = subOpen ? "" : "",   // chevron down / chevron right
                                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                                FontSize = 12, Width = 26, VerticalAlignment = VerticalAlignment.Center,
                            });
                            head2.Children.Add(new TextBlock { Text = SubName(subs[k]) });
                            sli.Content = head2;
                            int step = i, sub = k;
                            sli.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler((s, e) =>
                            {
                                e.Handled = true;
                                if (_clicks >= 2) return;   // the end of a double-click: the tour starts instead
                                Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    if (!_openSubs.Remove((step, sub))) _openSubs.Add((step, sub));
                                    FillList(false);
                                }));
                            }), true);
                        }
                        else sli.Content = SubName(subs[k]);
                        _list.Items.Add(sli);
                    }
                }
                _list.SelectedItem = current;
                if (sv != null)
                {
                    _list.UpdateLayout();
                    sv.ScrollToVerticalOffset(offset);
                }
                if (current != null && scrollToCurrent) _list.ScrollIntoView(current);   // only if out of sight
            }
            finally { _filling = false; }
        }

        // A sub-step was clicked: the step's tour starts at that part.
        private int _clicks;   // the last press in the list: 1, or 2 = the second press of a double-click
        private int[] _lastPress;   // the line of the press before, and when
        private int _lastPressAt;

        // A double-click or Enter in the list: the tour starts at that line, once the mouse button is
        // let go (his report, 2026-12-10: File from the list showed the bubble but no menu - a menu
        // opened while the button was down was closed again by the release, in this window).
        private void StartFromList(int step, int sub)
        {
            if (step != _step) ShowStep(step);
            var at2 = sub < 0 ? (part: 0, aside: -1) : PlaceOf(_steps[step].Subs, sub);
            var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            int tries = 0;
            wait.Tick += (s2, e2) =>
            {
                if (Mouse.LeftButton == MouseButtonState.Pressed && ++tries < 100) return;   // 3 s at most
                wait.Stop();
                StartTourAt(at2.part, at2.aside);
            };
            wait.Start();
        }

        private void StartTourAt(int sub, int aside = -1)
        {
            var st = _steps[_step];
            if (st.Buttons == null || st.Buttons.Length == 0) return;
            WizardSpotlight.NextStart = sub;
            WizardSpotlight.NextAsideStart = aside;   // a part of the window that part opens
            WizardSpotlight.NextBackable = true;
            try { st.Buttons[0].Open(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); WizardSpotlight.NextStart = 0; WizardSpotlight.NextBackable = false; }
        }

        // A step's tour, started at a part: from Back, the step before at its LAST part (Show keeps
        // the start inside the tour, so "the last" is any number past it); from OK, the step after at
        // its first. A step with no tour (Welcome, All done) is only shown.
        private void TourOf(int step, int part)
        {
            WizardSpotlight.Diary("on to step " + step + (part == 0 ? ", first part" : ", last part"));
            if (step < 0) step = 0;
            if (step >= _steps.Length) step = _steps.Length - 1;
            ShowStep(step);
            var st = _steps[step];
            if (st.Buttons == null || st.Buttons.Length == 0)
            {
                if (!IsVisible) Show();
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                return;
            }
            // After the window the last tour closed has gone.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                WizardSpotlight.NextFromEnd = part > 0;
                StartTourAt(part);
            }),
                                   System.Windows.Threading.DispatcherPriority.Background);
        }

        private void ShowStep(int step)
        {
            if (step < 0 || step >= _steps.Length) return;
            if (step != _step) WizardSpotlight.Diary("wizard page: step " + step + " " + _steps[step].Title);
            _step = step;
            var st = _steps[step];
            WizardSpotlight.PathOf = (part, aside) => PathIn(step, part, aside);
            _counter.Text = step == 0 || step == _steps.Length - 1
                ? "Setup Wizard"
                : "Step " + step + " of " + (_steps.Length - 2);
            _title.Text = st.Title;
            _text.Text = st.Text;
            _actions.Children.Clear();
            foreach (var (label, open) in st.Buttons)
            {
                // White over green, the program's "go" key (his request, 2026-12-10). Its template
                // ignores Padding, so the room at the sides is the label's own margin.
                var b = new Button { Content = new TextBlock { Text = label, Margin = new Thickness(10, 0, 10, 0) },
                                     MinWidth = 120, Height = 34, FontSize = 16, Margin = new Thickness(5, 0, 5, 10) };
                b.IsDefault = _actions.Children.Count == 0;   // Enter opens the step
                b.SetResourceReference(StyleProperty, "GoActionButtonStyle");
                b.Click += (s, e) =>
                {
                    WizardSpotlight.Diary("button \"" + label + "\" pressed on step " + step);
                    WizardSpotlight.NextBackable = true;   // Back on its first part: to the step before
                    try { open(); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); WizardSpotlight.NextBackable = false; }
                };
                _actions.Children.Add(b);
            }
            FillList();
            _start.Visibility = step == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
