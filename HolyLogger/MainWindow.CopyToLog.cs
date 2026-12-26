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
    // Copying each new QSO into a second log as it is saved.
    public partial class MainWindow
    {
        // ---- Copy-to-log "copying is live" indicator (red dot in the Date column header) ----------

        private Visibility _copyDotVisibility = Visibility.Collapsed;
        public Visibility CopyDotVisibility
        {
            get => _copyDotVisibility;
            private set { _copyDotVisibility = value; OnPropertyChanged("CopyDotVisibility"); }
        }

        private string _copyTargetTooltip = string.Empty;
        public string CopyTargetTooltip
        {
            get => _copyTargetTooltip;
            private set { _copyTargetTooltip = value; OnPropertyChanged("CopyTargetTooltip"); }
        }

        // Shows/hides the red dot from the ACTIVE log's copy-target. Call when the active log changes or
        // copy settings are edited.
        public void RefreshCopyIndicator()
        {
            try
            {
                long? target = dal?.GetCopyTargetLogId(dal.ActiveLogId);
                if (target.HasValue)
                {
                    string name = dal.GetLogName(target.Value) ?? "another log";
                    CopyTargetTooltip = "Copying new QSOs → " + name + "   (click to stop)";
                    CopyDotVisibility = Visibility.Visible;
                }
                else
                {
                    CopyTargetTooltip = string.Empty;
                    CopyDotVisibility = Visibility.Collapsed;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); CopyDotVisibility = Visibility.Collapsed; }
        }

        // Clicking the dot stops the active log's copying (its identity is kept). Handled so the click
        // doesn't also sort the Date column.
        private void CopyLiveDot_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            e.Handled = true;
            try
            {
                if (dal == null) return;
                long active = dal.ActiveLogId;
                if (dal.GetCopyTargetLogId(active) == null) return;
                if (!HolyMessageBox.ShowConfirm(
                        "Stop copying new QSOs from this log into the other log?\n\nQSOs already copied are not affected.",
                        "Stop copying", HolyMsgType.Info, this))
                    return;
                dal.SetCopyTarget(active, null);   // stop copying; identity is untouched (permanent)
                RefreshCopyIndicator();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // A log must carry a permanent identity (station callsign + operator) before you can log into it.
        // If the active log has none, prompt for it — pre-filled from the callsigns actually used in the
        // log's QSOs (imported/legacy logs), or from the main-window callsign/operator if the log is empty.
        // Returns true if the active log has an identity afterward. Called on startup and every log switch,
        // and guards the logging button.
        public bool EnsureActiveLogHasIdentity(bool promptIfEmpty = true)
        {
            try
            {
                if (dal == null) return true;
                long id = dal.ActiveLogId;
                if (dal.LogHasIdentity(id)) return true;

                var candidates = dal.GetStationIdentitiesInLog(id);
                // An empty log doesn't need an identity yet — it gets one when you import into it (from the
                // ADIF) or log the first QSO. Only nag at startup/switch for logs that already have QSOs.
                if (candidates.Count == 0 && !promptIfEmpty) return false;
                string logName = dal.GetLogName(id) ?? "this log";
                var dlg = new SetIdentityWindow(candidates, logName, CurrentStationCallsign, CurrentOperator) { Owner = this };
                if (dlg.ShowDialog() == true)
                {
                    dal.SetLogIdentity(id, dlg.Callsign, dlg.Operator);
                    RefreshActiveLogCallsigns();   // the log has a callsign now; the guard must know it
                    return dal.LogHasIdentity(id);
                }
                return false;   // cancelled -> still no identity; caller blocks logging
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        // Copy-to-log: after a QSO is logged into the active log, mirror it into that log's copy-target
        // (if one is configured and the QSO's station callsign + operator match the target's identity).
        // If a copy was placed, it enters the target log's upload queues, so refresh the queue counts.
        private void CopyLoggedQsoToTargetLog(QSO justLogged)
        {
            if (justLogged == null || dal == null) return;
            long copyId = dal.CopyQsoToTargetIfConfigured(justLogged, dal.ActiveLogId);
            if (copyId > 0)
            {
                // the copy is a QSO of the other log, and is saved for that log
                LogInfo target = dal.GetLogs().FirstOrDefault(l => l.Id == dal.ActiveLogId);
                if (target?.CopyTargetLogId != null) ContactBackup.Save(justLogged, dal.GetLogName(target.CopyTargetLogId.Value));
                try
                {
                    UpdateEqslQueueIndicator();
                    UpdateQrzMenuCount();
                    UpdateLotwMenuCount();
                    UpdateClublogMenuCount();
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }
    }
}
