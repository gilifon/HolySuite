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
                string bareCall = Services.getBareCallsign(myCall);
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
                string grid = gridEl.Value.Trim().ToUpperInvariant();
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
            var win = new ViewLogsWindow(this, dal, filterCallsign, contestOnly, selectLogId) { Owner = this };
            win.ShowDialog();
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
            if (ServicesAlertMustWait)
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
                    if (ServicesAlertMustWait) return;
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
        private static bool IsHolylandSquare(string value)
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
            // the callsign resolves to a country we hold a boundary for (see CountryBoundaryService) -
            // most entities are, but for the ones that are not this says nothing, on purpose: a wrong
            // "does not match" here would be corrected by typing over a locator that was right all
            // along, which is worse than not asking.
            string myCall = ((TB_MyCallsign != null ? TB_MyCallsign.Text : null) ?? string.Empty).Trim();
            if (myCall.Length == 0) return;

            DXCC myEntity;
            try { myEntity = CountryLookup.Shared.Resolve(myCall); }
            catch { return; }
            if (myEntity == null || string.IsNullOrWhiteSpace(myEntity.Name)) return;

            LatLng ll;
            try { ll = MaidenheadLocator.LocatorToLatLng(locator); }
            catch { return; }

            // Each entity carries its own tolerance (see CountryBoundaryService) - tight for a
            // compact country, looser only for the few that genuinely need it.
            double distanceKm, toleranceKm;
            if (!CountryBoundaryService.TryCheck(myEntity.Name, ll.Lat, ll.Long, out distanceKm, out toleranceKm))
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

        // Tools > Setup Wizard (his decision 2026-12-07). The wizard itself is a later project; until then
        // the item says so. Kept here, beside My Station, until it gets its own file.
        private void SetupWizardMenuItem_Click(object sender, RoutedEventArgs e)
        {
            HolyMessageBox.Show("The Setup Wizard is coming in a later version.", "Setup Wizard", HolyMsgType.Info, this);
        }
    }
}
