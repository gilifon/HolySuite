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
    // Jobs done once when the program starts: repair offers, background fills, settings carried over from
    // an older version, update checks of the country files.
    public partial class MainWindow
    {
        // Offers to correct QSOs whose frequency was stored in kHz instead of MHz (see
        // DataAccess.FindKhzFrequencyFixes). Nothing is written without the operator saying yes: this
        // is their logged data, and a program that quietly rewrites a log is a program you cannot trust.
        //
        // The full before/after list is written to the Desktop BEFORE the question is asked, so the
        // answer can be given with the actual QSOs in front of you rather than on the word of a dialog.
        private void OfferFrequencyRepair()
        {
            try
            {
                if (dal == null) return;

                // HOW FAR THIS HAS ALREADY READ. Kept in the database itself, so it survives a restore
                // and describes THAT file rather than this machine. Empty on the first run after the
                // change, which means one last reading of the whole log - and never again.
                long checkedUpTo = 0;
                long.TryParse(dal.GetDbState(FreqRepairMarkKey), NumberStyles.Integer,
                              CultureInfo.InvariantCulture, out checkedUpTo);

                var declined = ReadDeclinedFrequencyIds();

                long readUpTo;
                var fixes = dal.FindKhzFrequencyFixes(checkedUpTo, declined, out readUpTo);

                // Remembered whatever the answer turns out to be: these QSOs have now been read, and
                // reading them again next time would cost the same seconds for the same result. The
                // ones being offered are kept by number just below, so declining still brings them back.
                if (readUpTo > checkedUpTo)
                    dal.SetDbState(FreqRepairMarkKey, readUpTo.ToString(CultureInfo.InvariantCulture));

                if (fixes.Count == 0)
                {
                    if (declined.Count > 0) dal.SetDbState(FreqRepairDeclinedIdsKey, string.Empty);
                    return;
                }

                // "Not now" is remembered as the number of QSOs it was said about, rather than a plain
                // yes/no. Nothing changes -> the question stays away; but import a log that brings in
                // more of them and the count differs, so the offer comes back for the new ones.
                if (Properties.Settings.Default.FreqRepairDeclinedCount == fixes.Count) return;

                string reportPath = System.IO.Path.Combine(
                    DataAccess.ReportsFolder,
                    "holylogger_frequency_changes.txt");

                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"HolyLogger — frequency corrections — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine();
                sb.AppendLine("These QSOs have their frequency stored in kHz. HolyLogger works in MHz,");
                sb.AppendLine("so they show wrongly in the log and are uploaded wrongly to LoTW, eQSL,");
                sb.AppendLine("QRZ and Club Log. Listed below is exactly what would change.");
                sb.AppendLine();
                sb.AppendLine($"{"DATE",-12}{"TIME",-8}{"CALLSIGN",-14}{"BAND",-8}{"WAS",-16}{"BECOMES",-16}");
                sb.AppendLine(new string('-', 74));
                foreach (var f in fixes)
                    sb.AppendLine($"{f.Date,-12}{f.Time,-8}{f.Callsign,-14}{f.Band,-8}{f.OldFreq,-16}{f.NewFreq,-16}");
                sb.AppendLine();
                sb.AppendLine($"Total: {fixes.Count} QSO(s).");
                sb.AppendLine();
                sb.AppendLine("QSOs with no band, and any value that would not land back inside the band");
                sb.AppendLine("it is logged on, are never touched — they are not in this list.");
                System.IO.File.WriteAllText(reportPath, sb.ToString(), System.Text.Encoding.UTF8);
                Reports.Note(reportPath);

                bool confirmed = HolyMessageBox.ShowConfirm(
                    $"{fixes.Count} QSO(s) in your log have the frequency stored in kHz (for example " +
                    $"\"{fixes[0].OldFreq}\" instead of \"{fixes[0].NewFreq}\").\n\n" +
                    "This is an old HolyLogger fault, not something you did. Those QSOs are uploaded to " +
                    "LoTW, eQSL, QRZ and Club Log with a wrong frequency.\n\n" +
                    "The full list of what would change was saved to your Desktop:\n" +
                    "holylogger_frequency_changes.txt\n\n" +
                    "Correct them now?",
                    "Correct QSO frequencies", HolyMsgType.Warning, this);

                if (!confirmed)
                {
                    Properties.Settings.Default.FreqRepairDeclinedCount = fixes.Count;
                    Properties.Settings.Default.Save();
                    WriteDeclinedFrequencyIds(fixes);
                    return;
                }

                int changed = dal.ApplyFrequencyFixes(fixes);
                Properties.Settings.Default.FreqRepairDeclinedCount = 0;
                Properties.Settings.Default.Save();
                dal.SetDbState(FreqRepairDeclinedIdsKey, string.Empty);

                if (changed > 0)
                {
                    // Through the one door, like every other reload. This line used to set Qsos and
                    // nothing else, so the table went on showing the OLD list - the frequencies as
                    // they were before the correction - and every QSO logged afterwards went into a
                    // list that was not on screen, until the program was restarted.
                    ShowLogOnScreen(dal.GetQSOsForLog(dal.ActiveLogId));
                    HolyMessageBox.ShowSuccess(
                        $"{changed} QSO(s) corrected.\n\n" +
                        "The list of changes is on your Desktop:\nholylogger_frequency_changes.txt",
                        "Frequencies corrected", this);
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // What the database remembers about this one-off repair: how far it has been read, and which
        // QSOs the operator has already been shown and left alone.
        private const string FreqRepairMarkKey = "freq_repair_read_upto";
        private const string FreqRepairDeclinedIdsKey = "freq_repair_declined_ids";

        // The QSOs already offered and not corrected. Held by NUMBER rather than by count, so they can
        // be fetched straight back by number - instant, however large the log - and offering them again
        // costs nothing. Saying "not now" should not mean "never ask me again".
        private List<long> ReadDeclinedFrequencyIds()
        {
            var ids = new List<long>();
            try
            {
                string saved = dal.GetDbState(FreqRepairDeclinedIdsKey);
                if (string.IsNullOrWhiteSpace(saved)) return ids;

                foreach (string part in saved.Split(','))
                {
                    long id;
                    if (long.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out id)
                        && id > 0)
                        ids.Add(id);
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return ids;
        }

        private void WriteDeclinedFrequencyIds(IList<DataAccess.FreqFix> fixes)
        {
            try
            {
                var numbers = new List<string>();
                foreach (var f in fixes) numbers.Add(f.Id.ToString(CultureInfo.InvariantCulture));
                dal.SetDbState(FreqRepairDeclinedIdsKey, string.Join(",", numbers.ToArray()));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Fills the entity number in for every QSO logged before there was a column to put it in.
        //
        // ON A BACKGROUND THREAD and never awaited: it reads tens of thousands of rows and resolves each
        // callsign, and the operator did not ask for it - it must not hold the window for a second. It
        // only ever writes rows whose number is missing, so an interrupted run simply finishes next time,
        // and a number the operator has corrected by hand is never overwritten.
        // HOUSEKEEPING, AND IT WAITS ITS TURN.
        //
        // It used to start the moment the window loaded, and it takes the database lock for its whole
        // run - so the window's very next question stood in the queue behind it. With the partial index
        // in place (DataAccess: idx_qso_dxcc_missing) the scan is now instant, but the principle holds:
        // nothing whose result nobody is waiting for should run while the program is still coming up.
        //
        // Five seconds in, the window is on screen and the operator is reading his log.
        // THE COUNTRY DATABASES, BUILT BEFORE ANYBODY ASKS FOR THEM.
        //
        // cty.dat and Club Log's 10 MB file are built on FIRST USE, and first use turns out to be the
        // cluster asking which countries have been worked - about a second after the window appears,
        // which is exactly when the operator is trying to type into it. Measured: 13.7 MB and some 275
        // ms, on the thread that draws the window, inside the stretch where it cannot answer at all.
        //
        // STARTED HERE, AND NOT EARLIER. The log read just above wants the disk to itself; reading a
        // 10 MB file beside it is how the callsign list once turned a 3.2 second log read into 7.1.
        // From here there is a second or more of window-building left, which is more than enough.
        //
        // Nothing waits on this, and nothing can be made worse by it. CountryLookup.Shared is built
        // under its own lock: a caller arriving first builds it exactly as before, and one arriving
        // while this is running waits no longer than it would have waited to build it itself.
        private void StartCountryDatabasesInBackground()
        {
            var worker = new System.Threading.Thread(() =>
            {
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    _ = DXCCManager.CountryLookup.Shared;
                    Log.Warn("STARTUP  country databases: built off the startup path in "
                             + sw.ElapsedMilliseconds + " ms");
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private void StartEntityCodeBackfill()
        {
            var start = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            start.Tick += (s, e) =>
            {
                start.Stop();
                RunEntityCodeBackfill();
            };
            start.Start();
        }

        private void RunEntityCodeBackfill()
        {
            Task.Run(() =>
            {
                try
                {
                    var dal = DataAccess.GetInstance();
                    if (dal == null) return;
                    int filled = dal.BackfillEntityCodes(EntityCodeForCall);
                    if (filled > 0)
                        Log.Warn($"Entity numbers filled in for {filled:N0} QSO(s) logged before the column existed.");
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            });
        }

        // Same idea as the entity backfill above, and started the same way - five seconds after the
        // window is up, off the UI thread, so an operator with a big log is never made to wait on it.
        private void StartNotesBackfill()
        {
            var start = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            start.Tick += (s, e) =>
            {
                start.Stop();
                RunNotesBackfill();
            };
            start.Start();
        }

        private void RunNotesBackfill()
        {
            Task.Run(() =>
            {
                try
                {
                    var dal = DataAccess.GetInstance();
                    if (dal == null) return;
                    int filled = dal.BackfillNotesFromExtraAdif();
                    if (filled > 0)
                        Log.Warn($"Notes filled in for {filled:N0} QSO(s) that carried it before the column existed.");
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            });
        }

        // WHICH WORK HELD THE WINDOW. The watch in MainWindow_Loaded says HOW LONG the window could not
        // answer, but not what was running: every start of 2026-09-29 froze 2.4-4.2 s around the paint,
        // and nothing marked the stretch. This times each piece of work the window's thread takes from
        // its queue, and names any that runs long. A timer is named by its own Tick handler (see
        // FreezeWatch.NameOfWork), not by WPF's FireTick, which said nothing in 66 lines of the log.
        //
        // 2026-11-25: it watches the WHOLE run now, not the first 40 seconds - the operator asked about
        // the program once it runs, and the slow spots there were never measured. First 40 s: over
        // 150 ms, written as STARTUP. After that: over 250 ms, written as SLOW, so normal use does not
        // fill the log. The cost: one timestamp per piece of work, no allocation.
        private void StartSlowWorkWatch()
        {
            try
            {
                var hooks = Dispatcher.Hooks;
                var running = new Stack<KeyValuePair<DispatcherOperation, long>>();
                long startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                long freq = System.Diagnostics.Stopwatch.Frequency;

                DispatcherHookEventHandler onStarted = (s, e) =>
                    running.Push(new KeyValuePair<DispatcherOperation, long>(
                        e.Operation, System.Diagnostics.Stopwatch.GetTimestamp()));

                DispatcherHookEventHandler onEnded = (s, e) =>
                {
                    // Nested work (a dialog shown from inside other work) ends first, so a stack.
                    while (running.Count > 0)
                    {
                        var top = running.Pop();
                        if (top.Key != e.Operation) continue;
                        long now = System.Diagnostics.Stopwatch.GetTimestamp();
                        long ms = (now - top.Value) * 1000 / freq;
                        bool startup = (now - startedAt) < 40 * freq;
                        if (ms > (startup ? 150 : 250))
                            Log.Warn((startup ? "STARTUP" : "SLOW") + "  slow work on the window's thread: " + ms + " ms in "
                                     + FreezeWatch.NameOfWork(e.Operation) + "  [" + e.Operation.Priority + "]  ("
                                     + Log.SinceLaunch() + ")");
                        break;
                    }
                };

                hooks.OperationStarted += onStarted;
                hooks.OperationCompleted += onEnded;
                hooks.OperationAborted += onEnded;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ── settings forced back to default on a new install ──────────────
        //
        // user.config SURVIVES an upgrade, so a setting the operator switched off stays off forever on
        // their machine. A tester reported "the cluster does not show up" when in fact ShowClusterWindowOption
        // had simply been unchecked and was carried forward by the upgrade.
        //
        // ADD A SETTING'S NAME HERE to make it return to its declared default on every newly-installed
        // version. Use the exact name from Settings.settings. Note this triggers on a VERSION CHANGE
        // (user.config is per-version) — reinstalling the SAME version resets nothing, so bump the
        // version for each build handed out.
        private static readonly string[] SettingsForcedToDefaultOnUpgrade =
        {
            "ClusterActive",           // Options > User Interface > Cluster > Active   (default True)
            "ShowClusterWindowOption", // Options > User Interface > Cluster > Visible  (default True)
        };

        // A handful of settings used to be stored as loose .txt files under AppData instead of in
        // Properties.Settings. They have been moved in with the rest so a PROFILE (a snapshot of
        // Properties.Settings) captures them. This imports any old file once, so nobody loses the value
        // they had, then deletes it. Safe to run repeatedly; gated by LegacyFileSettingsMigrated.
        private void MigrateLegacyFileSettings()
        {
            var s = Properties.Settings.Default;
            if (s.LegacyFileSettingsMigrated) return;

            string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HolyLogger");
            string localData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HolyLogger");

            ImportLegacyFile(Path.Combine(appData, "cluster-hover-popup-enabled.txt"), text =>
            { if (bool.TryParse(text, out bool v)) s.ClusterHoverPopupEnabled = v; });

            ImportLegacyFile(Path.Combine(appData, "cluster-last-minutes-filter.txt"), text =>
            { if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) s.ClusterLastMinutesFilter = v; });

            ImportLegacyFile(Path.Combine(appData, "cluster-country-col-width.txt"), text =>
            { if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) s.ClusterCountryColumnWidth = v; });

            ImportLegacyFile(Path.Combine(appData, "cluster-country-col-display-index.txt"), text =>
            { if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) s.ClusterCountryColumnDisplayIndex = v; });

            ImportLegacyFile(Path.Combine(appData, "cluster-col-order.txt"), text => { s.ClusterColumnOrder = text; });

            ImportLegacyFile(Path.Combine(localData, "qrz_photo_window_bounds.txt"), text =>
            {
                string[] p = text.Split('|');
                if (p.Length == 4 &&
                    double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double l) &&
                    double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double t) &&
                    double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double w) &&
                    double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double h))
                {
                    s.QrzPhotoWindowLeft = l; s.QrzPhotoWindowTop = t;
                    s.QrzPhotoWindowWidth = w; s.QrzPhotoWindowHeight = h;
                }
            });

            s.LegacyFileSettingsMigrated = true;
            try { s.Save(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Reads one legacy setting file into Properties.Settings, then removes it. Any failure is
        // ignored: the setting simply keeps its default, which is never worse than crashing at startup.
        private static void ImportLegacyFile(string path, Action<string> apply)
        {
            try
            {
                if (!File.Exists(path)) return;
                string text = File.ReadAllText(path).Trim();
                if (!string.IsNullOrWhiteSpace(text)) apply(text);
                File.Delete(path);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Puts each named setting back to the DefaultSettingValue declared in Settings.Designer.cs.
        // Unknown names are skipped, so renaming or removing a setting can never crash startup.
        private static void ForceSettingsToDefault(params string[] names)
        {
            var s = Properties.Settings.Default;
            foreach (string name in names)
            {
                try
                {
                    var prop = s.Properties[name];
                    if (prop == null) continue;

                    // DefaultValue comes from the attribute as a string; convert it to the real type.
                    object def = prop.DefaultValue;
                    s[name] = def is string text
                        ? System.ComponentModel.TypeDescriptor.GetConverter(prop.PropertyType)
                                .ConvertFromInvariantString(text)
                        : def;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // Background check for a newer cty.dat from country-files.com. The download (if any) is
        // saved to disk and applied on the next launch; we stay silent so startup is undisturbed.
        private void CheckCtyDatUpdateFireAndForget()
        {
            Task.Run(async () =>
            {
                try { await CtyDatService.CheckForUpdateAsync(_sharedHttpClient, isNetworkAvailable); }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            });
        }

        // Background check for a newer Club Log country database. A download is saved to disk and used
        // from the next launch, so a session's country answers never change under the operator's feet.
        private void CheckClublogCtyUpdateFireAndForget()
        {
            Task.Run(async () =>
            {
                try { await ClublogCtyService.CheckForUpdateAsync(_sharedHttpClient, isNetworkAvailable); }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            });
        }

        private void CheckLotwUpdateFireAndForget()
        {
            Task.Run(async () =>
            {
                try { await LotwUserService.RefreshIfStaleAsync(_sharedHttpClient); }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            });
        }
    }
}
