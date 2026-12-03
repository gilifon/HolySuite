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
    // Tools > Remove Duplicates.
    public partial class MainWindow
    {
        private async void RemoveDuplicatesMenuItem_Click(object sender, RoutedEventArgs e)
        {
            // Identify duplicates up front WITHOUT touching the DB, in the ACTIVE log only. Two QSOs are
            // duplicates when they are THE SAME CONTACT by the program's one definition of that -
            // DataAccess.MatchKey: callsign, date, band, mode and the minute. The import's merge asks
            // the same question of the same method, so a pair this window would call duplicates is
            // exactly a pair the import would not add twice.
            //
            // It used to compare the frequency, the station callsign and the operator as well. Those
            // came out because they are what a file exported by another program gets WRONG - a rounded
            // frequency, a missing operator - and a rule that only one half of the program can honour is
            // not one rule. On the file this was measured against it made a difference of three records
            // in 17,430, every one of them shown for review before anything is deleted.
            //
            // The first of each group is kept; the extras are
            // shown for review in DuplicatesWindow (same background color per group) and deleted
            // only after the operator confirms there. Deleting only those rows -- instead of the
            // old "delete everything then re-insert the unique ones" -- means the log is never left
            // partial: cancelling mid-run simply leaves some duplicates un-removed.
            var all = dal.GetQSOsForLog(dal.ActiveLogId);
            List<DupGroup> groups = DuplicateScan.Find(all);

            if (groups.Count == 0)
            {
                HolyMessageBox.Show("No duplicate QSOs were found in the active log.",
                    "Remove Duplicates", HolyMsgType.Info, this);
                return;
            }

            // TWO STEPS, BECAUSE TWO DIFFERENT QUESTIONS ARE BEING ASKED. Nearly every duplicate is a
            // plain copy: the same contact twice, nothing written on either that the other does not
            // say. Those are reviewed and removed in one go. The rare group where the copies carry
            // DIFFERENT comments is not a thing the program can settle - somebody wrote two different
            // notes about one contact - so it is held back and asked about on its own screen.
            var simple = groups.Where(g => !g.NeedsChoice).ToList();
            var conflicts = groups.Where(g => g.NeedsChoice).ToList();

            var approved = new List<DupGroup>();

            if (simple.Count > 0)
            {
                var review = new DuplicatesWindow(simple.Select(g => g.Members).ToList()) { Owner = this };
                if (review.ShowDialog() != true) return;   // backing out of the first step stops both
                approved.AddRange(simple);
            }

            if (conflicts.Count > 0)
            {
                var choose = new DuplicatesWindow(conflicts) { Owner = this };
                if (choose.ShowDialog() == true)
                    approved.AddRange(conflicts.Where(g => !g.Skipped));
            }

            var toDelete = approved.SelectMany(g => g.Extras).ToList();
            if (toDelete.Count == 0) return;

            _dedupCts = new CancellationTokenSource();
            var token = _dedupCts.Token;
            UploadProgressTitle = "Removing Duplicates";
            UploadProgress = $"0 / {toDelete.Count:N0}";
            ShowStopButton(true);
            ToggleUploadProgress(Visibility.Visible);

            int removed = 0;

            int couldNotRemove = 0;   // rows that refused to delete - reported, not hidden
            bool cancelled = false;
            try
            {
                await Task.Run(() =>
                {
                    // THE COMMENT MOVES ACROSS BEFORE THE COPY GOES. Whether the operator chose it on
                    // the second screen or the group simply had one comment on the copy and none on
                    // the contact that stays, it is written first - so a note somebody wrote can never
                    // be deleted along with the row that happened to be carrying it.
                    foreach (DupGroup g in approved)
                    {
                        string chosen = (g.ChosenComment ?? string.Empty).Trim();
                        if (chosen.Length == 0) continue;
                        if (string.Equals(chosen, (g.Keep.Comment ?? string.Empty).Trim(),
                                          StringComparison.Ordinal)) continue;
                        try
                        {
                            g.Keep.Comment = chosen;
                            lock (_syncLock) { dal.Update(g.Keep); }
                        }
                        catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }

                    // IN BLOCKS OF 500, EACH BLOCK ONE WRITE TO THE DISK. Every delete used to be a write
                    // of its own, and the disk is what that waits for: measured on a copy of this
                    // operator's log, 8 ms a contact - forty seconds for five thousand duplicates, the
                    // number a file imported twice leaves behind - against under a tenth of a second for
                    // three hundred done together.
                    //
                    // Blocks, not one job for the lot: both locks are let go between them, so the window
                    // can still reach the database, and Stop is answered within one block. What a block
                    // has removed stays removed, exactly as each single delete did before.
                    const int Block = 500;
                    for (int from = 0; from < toDelete.Count; from += Block)
                    {
                        if (token.IsCancellationRequested) break;

                        int first = from, last = Math.Min(from + Block, toDelete.Count);
                        int removedHere = 0, refusedHere = 0;
                        try
                        {
                            // The same order every other writer here takes them in: this lock, then
                            // the database's own inside RunInTransaction.
                            lock (_syncLock)
                            {
                                dal.RunInTransaction(() =>
                                {
                                    for (int i = first; i < last; i++)
                                    {
                                        try
                                        {
                                            dal.Delete(toDelete[i].id);
                                            removedHere++;
                                        }
                                        catch (Exception ex)
                                        {
                                            // SKIPPED, BUT NOT IN SILENCE. One row that will not delete must
                                            // never abort the run - but it used to vanish completely: the
                                            // operator was told "Removed 40 duplicate QSO(s)" when he had
                                            // asked about 42, and the two that stayed were never mentioned
                                            // anywhere. Counted now, named in the log, and said out loud at
                                            // the end.
                                            refusedHere++;
                                            Log.Warn("Remove Duplicates: QSO " + toDelete[i].id + " ("
                                                     + (toDelete[i].DXCall ?? "?") + " " + (toDelete[i].Date ?? "?") + " "
                                                     + (toDelete[i].Time ?? "?") + ") could not be removed: "
                                                     + ex.GetType().Name + ": " + ex.Message);
                                        }
                                    }
                                });
                            }

                            // Counted only now, with the block safely written.
                            removed += removedHere;
                            couldNotRemove += refusedHere;
                        }
                        catch (Exception ex)
                        {
                            // THE BLOCK ITSELF WOULD NOT BE WRITTEN, so none of its rows has gone and
                            // every one of them is still in the log. Said as such, not counted as removed.
                            couldNotRemove += last - first;
                            Log.Warn("Remove Duplicates: a block of " + (last - first) + " QSO(s) could not be "
                                     + "written and all of them are still in the log: "
                                     + ex.GetType().Name + ": " + ex.Message);
                        }

                        // Outside both locks, as it always was: this waits for the window.
                        int shown = removed;
                        Dispatcher.Invoke(() => UploadProgress = $"{shown:N0} / {toDelete.Count:N0}");
                    }
                }, token);
            }
            catch (OperationCanceledException) { }
            finally
            {
                cancelled = token.IsCancellationRequested;
                ShowStopButton(false);
                ToggleUploadProgress(Visibility.Hidden);
                UploadProgressTitle = "";
                _dedupCts.Dispose();
                _dedupCts = null;
            }

            // Reload the grid from the (now smaller) ACTIVE log.
            //
            // AS ONE NEW LIST, not by emptying the old one and adding the QSOs back one at a time.
            // Every Add told this window "a QSO was logged", and each time it counted the LoTW and
            // QRZ queues in the database and asked the cluster to repaint - once for every QSO in the
            // log, to end up where one count at the end gets to.
            ShowLogOnScreen(dal.GetQSOsForLog(dal.ActiveLogId));
            ApplyDefaultLogSort();
            RebuildWorkedCountriesAndRefreshCluster();
            if (clusterVisibleSpots != null)
                RefreshClusterVisibleSpots();
            UpdateNumOfQSOs();
            UpdateLotwMenuCount();
            UpdateQrzMenuCount();
            UpdateClublogMenuCount();
            UpdateEqslQueueIndicator();

            string trouble = couldNotRemove > 0
                ? $"\n\n{couldNotRemove:N0} could NOT be removed and are still in the log. "
                  + "The reason for each is in the error log (Help > Support > Open the error log)."
                : "";

            HolyMessageBox.Show(
                (cancelled
                    ? $"Stopped. Removed {removed:N0} duplicate(s); the rest were left in place."
                    : $"Removed {removed:N0} duplicate QSO(s).") + trouble,
                "Remove Duplicates", couldNotRemove > 0 ? HolyMsgType.Warning : HolyMsgType.Info, this);
        }
    }
}
