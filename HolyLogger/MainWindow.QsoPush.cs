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
    // Sending a saved QSO on to QRZ.com and Club Log.
    public partial class MainWindow
    {
        // THE AUTOMATIC UPLOADS OF ONE JUST-LOGGED QSO. Every way a QSO gets into the log live - typed in
        // the form, or sent by another program (JTDX, WSJT-X, N1MM+) - calls this. It used to stand in
        // the form's Add alone, so a contact from JTDX was stored and stayed in the queues.
        // 'qso' must carry its database Id. Call on the window's thread.
        private void UploadLoggedQso(QSO qso)
        {
            if (qso == null || dal == null) return;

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
        }

        // Only one QRZ upload runs at a time so the on-save push and the silent retry pass can never
        // double-send the same QSO.
        private readonly System.Threading.SemaphoreSlim _qrzPumpLock = new System.Threading.SemaphoreSlim(1, 1);
        // True while Tools > Upload Queue to QRZ is sending (the main window stays usable meanwhile).
        private bool _qrzQueueUploadRunning;

        // The distinct rejection reasons QRZ gave during the last manual queue upload, so a failed run
        // can tell the user WHY (duplicate, wrong callsign for the logbook, no subscription, ...) instead
        // of a generic "check your connection". Set by PumpQrzQueue, read by the menu handler.
        private readonly System.Collections.Generic.HashSet<string> _lastQrzFailReasons =
            new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        private bool _lastQrzHadNetworkError;
        // The last queue upload stopped because QRZ said the account has no paid subscription.
        private bool _lastQrzNoSubscription;

        // True when the QRZ Logbook real-time push is switched on and an API key is present.
        private static bool QrzPushEnabled
        {
            get
            {
                return Contests.ContestUploads.QrzAuto   // Options, or the open contest log's Logging Service
                       && !string.IsNullOrWhiteSpace(Properties.Settings.Default.qrz_api_key);
            }
        }

        // Pushes a single just-logged QSO to the QRZ.com online logbook. On success the QSO is marked
        // uploaded and QRZ's LOGID transaction id is stored next to it. A definitive rejection from QRZ
        // (bad key / no subscription / bad record) marks it rejected so it is not retried forever; an
        // offline/timeout leaves it pending for the next silent retry. Never throws (fire and forget).
        private async System.Threading.Tasks.Task SendOneQsoToQrz(QSO qso)
        {
            try
            {
                if (qso == null || dal == null) return;
                if (!QrzPushEnabled) return;

                // Wait for any concurrent pump to finish (e.g. the startup retry pass).
                // Using a timeout instead of WaitAsync(0) so a just-saved QSO is not silently
                // skipped when the startup pump is still holding the lock.
                if (!await _qrzPumpLock.WaitAsync(TimeSpan.FromSeconds(30))) return;
                try
                {
                    string key = Properties.Settings.Default.qrz_api_key.Trim();
                    QrzLogbookResult r = await QrzLogbookService.InsertAsync(key, BuildQrzAdif(qso));

                    if (r.Ok)
                        dal.SetQrzStatus(qso.id, 1, r.LogId);
                    // Anything else (rejection or network error) leaves the QSO pending so it stays in
                    // the queue and is retried. A QSO only leaves the queue once QRZ confirms it.
                }
                finally
                {
                    _qrzPumpLock.Release();
                }
                UpdateQrzMenuCount();
            }
            catch
            {
                // Auto-upload must never crash the app; the QSO remains pending for a later retry.
            }
        }

        // Club Log warns that a 403 (bad credentials) must stop real-time uploads at once or the IP
        // may be blocked. Once we see one auth failure we suspend Club Log pushes for the rest of the
        // session; the operator fixes their credentials and restarts. Reset only on app restart.
        private bool _clublogAuthBlockedThisSession;
        private readonly System.Threading.SemaphoreSlim _clublogPumpLock = new System.Threading.SemaphoreSlim(1, 1);

        // True when Club Log real-time upload is switched on, HolyLogger's application API key is
        // present, the user's credentials are set, and we have not been auth-blocked this session.
        private bool ClublogPushEnabled
        {
            get
            {
                var s = Properties.Settings.Default;
                return !_clublogAuthBlockedThisSession
                       && ClublogService.HasApiKey
                       && s.UseClublogService
                       && Contests.ContestUploads.ClublogAuto   // Options, or the open contest log's Logging Service
                       && !string.IsNullOrWhiteSpace(s.ClublogEmail)
                       && !string.IsNullOrWhiteSpace(s.ClublogPassword);
            }
        }

        // Pushes a single just-logged QSO to Club Log in real time (fire and forget). The station
        // callsign comes from the QSO, so one Club Log account serves all your callsigns. This is a
        // real-time-only service: a failed upload is not queued or retried (by design). Never throws.
        private async System.Threading.Tasks.Task SendOneQsoToClublog(QSO qso)
        {
            try
            {
                if (qso == null) return;
                if (!ClublogPushEnabled) return;

                if (dal == null) return;

                // Serialize with the queue pump so a just-logged QSO and a running pump don't collide.
                if (!await _clublogPumpLock.WaitAsync(TimeSpan.FromSeconds(30))) return;
                try
                {
                    var s = Properties.Settings.Default;
                    ClublogResult r = await ClublogService.UploadAsync(s.ClublogEmail, s.ClublogPassword, qso.MyCall, BuildQrzAdif(qso));

                    if (r.Ok)
                    {
                        dal.SetClublogStatus(qso.id, 1);   // uploaded
                    }
                    else if (r.NetworkError)
                    {
                        // offline / timeout -> leave pending (status stays 0) for a later retry
                    }
                    else if (r.StatusCode == 403)
                    {
                        // 403 = authentication failure. Club Log requires us to stop immediately
                        // (continuing risks an IP block), so suspend auto-upload for this session. The
                        // QSO stays pending (0) — it's a fixable credentials/key problem, not a bad record.
                        _clublogAuthBlockedThisSession = true;
                        Log.Warn("Club Log rejected the upload (403). Suspending Club Log auto-upload for this session. "
                                 + "Check the e-mail / password / API key in Options -> Club Log Service. Response: "
                                 + (r.Message ?? string.Empty));
                    }
                    else
                    {
                        // Rejected by Club Log -> keep the QSO pending (stays in the queue) instead of
                        // dropping it. Only a confirmed upload clears it.
                    }
                }
                finally
                {
                    _clublogPumpLock.Release();
                }
                UpdateClublogMenuCount();
            }
            catch
            {
                // Auto-upload must never crash the app; the QSO remains pending for a later retry.
            }
        }

        // Drains the Club Log pending queue (status 0). ONE waiting QSO goes through realtime.php like a
        // just-logged one. TWO OR MORE go as a batch: one ADIF file per station callsign through
        // putlogs.php. Club Log's own rules (knowledge base, Legacy API, checked 2026-11-16) say
        // realtime.php "must not be used for batch uploads" - a throttle exists and the user's IP can
        // be firewalled - and that catching up after a few days is what putlogs.php is for. Sending the
        // queue one QSO at a time through realtime.php, as this used to, broke that rule.
        // Network errors stop the pass (the rest stays pending); a 403 suspends Club Log for the
        // session; any other non-200 on a batch also stops the pass, because Club Log asks callers to
        // stop sending after an error. Only a confirmed upload clears a QSO from the queue.
        private async System.Threading.Tasks.Task PumpClublogQueue(bool force = false, UploadProgressWindow progressWindow = null)
        {
            try
            {
                if (dal == null) return;
                if (!Properties.Settings.Default.UseClublogService) return;
                if (!force && !ClublogPushEnabled) return;
                if (!ClublogService.HasApiKey) return;

                var s = Properties.Settings.Default;
                if (string.IsNullOrWhiteSpace(s.ClublogEmail) || string.IsNullOrWhiteSpace(s.ClublogPassword)) return;

                var lockTimeout = force ? TimeSpan.FromSeconds(30) : TimeSpan.Zero;
                if (!await _clublogPumpLock.WaitAsync(lockTimeout)) return;
                try
                {
                    System.Collections.Generic.List<QSO> pending = dal.GetPendingClublogQsos();

                    if (progressWindow != null)
                    {
                        if (pending.Count > 0)
                            progressWindow.StartService("Club Log", pending.Count);
                        else
                            progressWindow.SkipService("Club Log", "nothing to upload — queue is empty");
                    }

                    if (pending.Count >= 2)
                    {
                        await SendClublogQueueAsBatch(pending, s.ClublogEmail, s.ClublogPassword, progressWindow);
                        pending.Clear();   // the batch path handled every QSO; skip the one-by-one loop
                    }

                    foreach (var qso in pending)
                    {
                        ClublogResult r = await ClublogService.UploadAsync(s.ClublogEmail, s.ClublogPassword, qso.MyCall, BuildQrzAdif(qso));

                        if (r.NetworkError)
                            break;   // offline -> stop; the rest stays pending for next time

                        if (r.Ok)
                        {
                            dal.SetClublogStatus(qso.id, 1);
                            progressWindow?.ReportQso(qso.DXCall, qso.Band, qso.Mode, true);
                        }
                        else if (r.StatusCode == 403)
                        {
                            _clublogAuthBlockedThisSession = true;   // stop at once on auth failure
                            break;
                        }
                        else
                        {
                            // Rejected by Club Log -> keep the QSO pending (stays in the queue) and
                            // report it as not-sent for this run. Only a confirmed upload clears it.
                            progressWindow?.ReportQso(qso.DXCall, qso.Band, qso.Mode, false);
                        }
                    }
                }
                finally
                {
                    _clublogPumpLock.Release();
                }
                UpdateClublogMenuCount();
            }
            catch
            {
                // Best effort; anything not confirmed sent simply stays pending.
            }
        }

        // The batch half of PumpClublogQueue: one putlogs.php upload per station callsign (Club Log
        // files a log under one callsign per upload, and one account can hold several of them).
        // Caller holds _clublogPumpLock. A 200 means Club Log put the file on its upload queue - it is
        // added 5 to 60 seconds later - so the QSOs are marked uploaded then, the same way a LoTW
        // batch is. Any failure stops the pass and leaves the rest of the queue as it was.
        private async System.Threading.Tasks.Task SendClublogQueueAsBatch(
            System.Collections.Generic.List<QSO> pending, string email, string password, UploadProgressWindow progressWindow)
        {
            var groups = pending
                .GroupBy(q => (q.MyCall ?? string.Empty).Trim().ToUpperInvariant())
                .ToList();

            foreach (var group in groups)
            {
                var qsos = group.ToList();
                string call = group.Key;

                if (call.Length == 0)
                {
                    // No station callsign -> Club Log cannot file them. Nothing is sent, so this does
                    // not count as an error from Club Log; the QSOs stay in the queue.
                    progressWindow?.ReportBatchResult(qsos.Count + " QSO(s) have no station callsign — not sent", false, 0, qsos.Count);
                    continue;
                }

                string adif = Services.GenerateAdif(qsos);
                ClublogResult r = await ClublogService.UploadFullLogAsync(email, password, call, adif);

                if (r.NetworkError)
                {
                    progressWindow?.ReportBatchResult(call + ": no answer from Club Log — " + qsos.Count + " QSO(s) stay in the queue", false, 0, qsos.Count);
                    break;   // offline -> stop; the rest stays pending for next time
                }

                if (r.Ok)
                {
                    foreach (var q in qsos)
                        dal.SetClublogStatus(q.id, 1);
                    progressWindow?.ReportBatchResult(call + ": " + qsos.Count + " QSO(s) sent in one file", true, qsos.Count, 0);
                    continue;
                }

                string reply = (r.Message ?? string.Empty).Trim();
                if (reply.Length > 300) reply = reply.Substring(0, 300) + "…";
                Log.Warn("Club Log batch upload for " + call + " failed (HTTP " + r.StatusCode + "). Response: " + reply);
                progressWindow?.ReportBatchResult(call + ": Club Log said no (" + r.StatusCode + ") — " + qsos.Count + " QSO(s) stay in the queue", false, 0, qsos.Count);
                if (reply.Length > 0) progressWindow?.AddNote(reply);

                if (r.StatusCode == 403)
                    _clublogAuthBlockedThisSession = true;   // Club Log: stop at once on a 403
                break;   // Club Log asks callers to stop sending after any error
            }
        }

        // Refreshes the "Upload Queue to Club Log (N)" Tools-menu item: bold service name + live count.
        private void UpdateClublogMenuCount()
        {
            try
            {
                int count = dal?.GetPendingClublogCount() ?? 0;
                SyncUploadStateInMemory("clublog", (q, v) => q.ClublogStatus = v);
                if (UploadQueueToClublogMenuItem == null) return;
                var header = new System.Windows.Controls.TextBlock();
                header.Inlines.Add(new System.Windows.Documents.Run("Upload Queue to "));
                header.Inlines.Add(new System.Windows.Documents.Run("Club Log") { FontWeight = System.Windows.FontWeights.Bold });
                header.Inlines.Add(new System.Windows.Documents.Run("  (" + count + ")"));
                UploadQueueToClublogMenuItem.Header = header;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private async void UploadQueueToClublogMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireActiveLog("upload")) return;
            if (!RequireUploadServiceOn(Properties.Settings.Default.UseClublogService, "Club Log", o => o.ClublogItem)) return;
            if (!ClublogService.HasApiKey)
            {
                HolyMessageBox.ShowError(
                    "This copy of HolyLogger has no Club Log application key.\n\n"
                    + "Nothing you can set will fix this — the key is missing from the program "
                    + "itself, not from your account. Please report it with Help → Support.",
                    "Club Log", this);
                return;
            }
            var s = Properties.Settings.Default;
            if (string.IsNullOrWhiteSpace(s.ClublogEmail) || string.IsNullOrWhiteSpace(s.ClublogPassword))
            {
                OfferUploadServiceOptions(
                    "No Club Log e-mail and password are set, so nothing will be sent.\n\nPress Open Options, enter them and press Test.",
                    "Club Log", o => o.ClublogItem);
                return;
            }

            int before = dal?.GetPendingClublogCount() ?? 0;
            if (before == 0)
            {
                HolyMessageBox.Show("The Club Log queue is empty. Nothing to upload.", "Club Log", HolyMsgType.Info, this);
                return;
            }

            UploadQueueToClublogMenuItem.IsEnabled = false;
            this.IsEnabled = false;   // owned progress window stays live
            var progressWindow = new UploadProgressWindow { Owner = this };
            progressWindow.Show();
            try
            {
                // force: explicit "upload now" click. Progress window shows a ✓/✗ row per QSO.
                await PumpClublogQueue(force: true, progressWindow);
                progressWindow.ShowComplete();
                UpdateClublogMenuCount();
                await progressWindow.WaitForOkAsync();
            }
            finally
            {
                this.IsEnabled = true;
                UploadQueueToClublogMenuItem.IsEnabled = true;
            }
        }

        // Tools -> Upload Full Log to Club Log: bulk-uploads the whole active log as one ADIF file
        // (putlogs.php). Club Log merges and de-duplicates, so it is safe to run again and is the way
        // to seed a log made before Club Log was switched on. Distinct from the real-time per-QSO push.
        // Recompute the queue size whenever the Tools menu is opened, so the menu item's gray state
        // and count are always current.
        private void ToolsMenu_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            UpdateEqslQueueIndicator();
            UpdateClublogMenuCount();
        }

        private void UpdateQrzMenuCount()
        {
            try
            {
                int count = dal?.GetPendingQrzCount() ?? 0;
                SyncUploadStateInMemory("qrz", (q, v) => q.QrzStatus = v);
                var header = new System.Windows.Controls.TextBlock();
                header.Inlines.Add(new System.Windows.Documents.Run("Upload Queue to "));
                header.Inlines.Add(new System.Windows.Documents.Run("QRZ") { FontWeight = System.Windows.FontWeights.Bold });
                header.Inlines.Add(new System.Windows.Documents.Run(" Logbook  (" + count + ")"));
                UploadQueueToQrzMenuItem.Header = header;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }
    }
}
