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
    // Backups of the log and making the database file smaller.
    public partial class MainWindow
    {
        // Shown once (to both new and existing users) so the extra-backup-folder feature gets
        // discovered. The ExtraBackupPrompted flag guarantees it is never shown again, whatever the
        // user chooses. If a folder is already set, we just mark it prompted and skip.
        private void MaybePromptForExtraBackupFolder()
        {
            var s = Properties.Settings.Default;
            if (s.ExtraBackupPrompted)
                return;

            // Mark as asked up front, so a crash/close mid-prompt can't make it reappear next launch.
            s.ExtraBackupPrompted = true;
            s.Save();

            if (!string.IsNullOrWhiteSpace(s.ExtraBackupFolder))
                return;   // already configured (e.g. via Backups & Restore) -- nothing to offer

            bool wantsToSet = HolyMessageBox.ShowConfirm(
                "HolyLogger keeps daily backups of your log on this computer.\n\n" +
                "Would you like to also save a copy of each backup to another folder — for example a " +
                "cloud folder (Dropbox / OneDrive / Google Drive) or an external drive? That gives you an " +
                "off-machine copy in case something happens to this PC.\n\n" +
                "You can always set or change this later in File → Backups & Restore.",
                "Extra backup copy", HolyMsgType.Info, this);

            if (!wantsToSet)
                return;

            if (BackupRestoreWindow.TryPickWritableFolder(this, null, out string chosen))
            {
                s.ExtraBackupFolder = chosen;
                s.Save();
                ContactBackup.Wake();
                HolyMessageBox.ShowSuccess("Extra backups will be saved to:\n" + chosen, "Extra backup copy", this);
            }
        }

        // For "Replace": let the user save a backup of the current log to a file they choose. Returns
        // false (import abandoned) if the user cancels the save dialog or the backup fails.
        //
        // IT NO LONGER CLEARS THE LOG. It used to: backup, empty the log, then start reading the file -
        // so between those two steps the operator's log existed only in the ADIF just written, and a
        // file that could not be read, an import that ran out of memory, or a press of Stop left him
        // with nothing and a manual re-import to do. The old QSOs are now removed at the END, once the
        // new ones are safely in (DataAccess.FinishReplace), and the backup stands as it always did.
        // ASYNC BECAUSE THE MESSAGE HAS TO BE SEEN. Showing an overlay and then doing seconds of work on
        // this same thread does not put it on the screen - WPF cannot paint while the thread that paints
        // is busy, so the operator gets a frozen window and then, out of nowhere, the next dialog. The
        // reading and the ADIF building happen on a worker; this thread does nothing but hold the
        // message up, which is all it was ever asked to do.
        // The backup window. Returns the file to write, or null if the operator backed out.
        private string AskWhereToSaveTheBackup(string logName, int qsoCount, string suggestedPath)
        {
            string chosen = null;
            var dialog = new Window
            {
                Title = "Back up your log & Replace",
                SizeToContent = SizeToContent.Height,
                Width = 640,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ShowInTaskbar = false,
                Background = (System.Windows.Media.Brush)FindResource("WindowBg")
            };
            var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };

            root.Children.Add(new TextBlock
            {
                Text = "Back up your log & Replace", FontSize = 16, FontWeight = FontWeights.Bold,
                Foreground = (System.Windows.Media.Brush)FindResource("AccentBrush"),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12)
            });

            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 16 };
            line.Inlines.Add(new System.Windows.Documents.Run("Your log "));
            line.Inlines.Add(new System.Windows.Documents.Run(string.IsNullOrWhiteSpace(logName) ? "this log" : logName)
                { FontWeight = FontWeights.Bold });
            line.Inlines.Add(new System.Windows.Documents.Run(" has "));
            line.Inlines.Add(new System.Windows.Documents.Run(qsoCount.ToString("N0") + (qsoCount == 1 ? " QSO" : " QSOs"))
                { FontWeight = FontWeights.Bold });
            line.Inlines.Add(new System.Windows.Documents.Run("."));
            root.Children.Add(line);

            root.Children.Add(new TextBlock
            {
                Text = "They will be saved to a file before the import replaces them.",
                TextWrapping = TextWrapping.Wrap, FontSize = 16, Margin = new Thickness(0, 4, 0, 16)
            });

            root.Children.Add(new TextBlock { Text = "Save to:", FontSize = 16, Margin = new Thickness(0, 0, 0, 4) });

            var pathRow = new Grid();
            pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var pathBox = new TextBox { Text = suggestedPath, FontSize = 16, Padding = new Thickness(4, 3, 4, 3), VerticalContentAlignment = VerticalAlignment.Center };
            Grid.SetColumn(pathBox, 0);
            var browse = new Button { Content = "Browse…", FontSize = 16, MinWidth = 100, Height = 30, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 0, 12, 0) };
            Grid.SetColumn(browse, 1);
            pathRow.Children.Add(pathBox);
            pathRow.Children.Add(browse);
            root.Children.Add(pathRow);

            browse.Click += (s, e) =>
            {
                var picker = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "ADIF files (*.adi)|*.adi",
                    Title = "Where to save the backup of your log"
                };
                try
                {
                    picker.InitialDirectory = System.IO.Path.GetDirectoryName(pathBox.Text);
                    picker.FileName = System.IO.Path.GetFileName(pathBox.Text);
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                if (picker.ShowDialog() == true) pathBox.Text = picker.FileName;
            };

            var buttonRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0) };
            var okBtn = new Button { Content = "Save & Replace", FontSize = 16, FontWeight = FontWeights.Bold, MinWidth = 150, Height = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
            var cancelBtn = new Button { Content = "Cancel", FontSize = 16, MinWidth = 100, Height = 32, Padding = new Thickness(12, 0, 12, 0), IsCancel = true };
            okBtn.Click += (s, e) =>
            {
                string p = (pathBox.Text ?? string.Empty).Trim();
                if (p.Length == 0)
                {
                    HolyMessageBox.ShowWarning("Choose where to save the backup.", "Backing up your log", dialog);
                    return;
                }
                chosen = p;
                dialog.Close();
            };
            cancelBtn.Click += (s, e) => { chosen = null; dialog.Close(); };
            buttonRow.Children.Add(okBtn);
            buttonRow.Children.Add(cancelBtn);
            root.Children.Add(buttonRow);

            dialog.Content = root;
            dialog.ShowDialog();
            return chosen;
        }

        private async System.Threading.Tasks.Task<bool> BackupLogForReplace()
        {
            // The active log's name is part of the proposed backup filename so it is easy to tell which
            // log the backup belongs to. Invalid filename characters are replaced with '_'.
            string logName = null;
            try { logName = dal.GetLogName(dal.ActiveLogId); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            string safeLog = string.IsNullOrWhiteSpace(logName)
                ? string.Empty
                : string.Join("_", logName.Split(System.IO.Path.GetInvalidFileNameChars())).Trim() + "_";

            // ONE WINDOW THAT SAYS WHY IT IS THERE. The file picker used to open on its own, with its
            // reason written in the small print of its title bar - so the operator was handed a Save
            // dialog out of nowhere. This says what is about to happen, in his own log's terms, and
            // holds the place the file will go; the picker only opens if he presses Browse.
            string suggested = System.IO.Path.Combine(
                DataAccess.LogBackupsFolder,
                "HolyLogger_backup_" + safeLog + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".adi");

            int qsoCount = 0;
            try { qsoCount = dal.GetQsoCountForLog(dal.ActiveLogId); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            string backupPath = AskWhereToSaveTheBackup(logName, qsoCount, suggested);
            if (string.IsNullOrWhiteSpace(backupPath)) return false;   // cancelled -> abort the replace

            // Read here, on the thread that owns them, and handed to the worker as plain values.
            long logId = dal.ActiveLogId;
            string contestName = Contests.ContestService.Active?.CabrilloName;

            try
            {
                ShowBusyOverlay("Saving a backup of your log\u2026");

                await System.Threading.Tasks.Task.Run(() =>
                {
                    // Back up ONLY the active log (Replace replaces just this log, not every log).
                    // A backup that drops fields is not a backup: carried imported fields go in too -
                    // and since the log read no longer carries them, they are fetched for this backup.
                    var backupQsos = dal.GetQSOsForLog(logId);
                    dal.FillCarriedAdif(backupQsos);
                    string adif = Services.GenerateAdif(backupQsos, contestName, includeImportedFields: true);
                    System.IO.File.WriteAllText(backupPath, adif);
                });
            }
            catch (Exception ex)
            {
                HideBusyOverlay();
                HolyMessageBox.ShowError(
                    "The safety copy of your log could not be written, so the replace was "
                    + "cancelled.\n\n" + ex.Message + "\n\n"
                    + "Your log still holds every QSO it had. Nothing is replaced until a copy "
                    + "of it exists.\n\n"
                    + "Check the drive the database is on has room, then import again.",
                    "Backup Failed", this);
                return false;
            }
            finally { HideBusyOverlay(); }

            // Backup succeeded. The log is NOT touched here - it keeps every QSO it holds until the
            // import has read the file and stored it.
            return true;
        }

        // File -> Backups & Restore: shows the restore instructions in-app (the same text as
        // HOW TO RESTORE.txt) with a button to open the daily-backups folder, so the user sees
        // exactly what to do without having to hunt for and open the text file.
        // WHAT THE DATABASE REMEMBERS ABOUT THIS OFFER. Kept in the log file, so it belongs to that
        // file and comes back with it when a backup is restored.
        private const string CompactDeclinedKey = "compact_declined_at_free_bytes";

        // THE PROGRAM OFFERS; THE OPERATOR DECIDES.
        //
        // A deleted QSO does not give its space back - the file keeps it and re-uses it later. Nobody
        // watches that, so it goes unnoticed until the log file is 382 MB with 143 MB of nothing in it,
        // which is where this operator's log had got to. The whole file is read at every start, so the
        // empty space is paid for every morning.
        //
        // NOT DONE BY ITSELF, ever. It holds the log for half a minute, and a program that stops
        // answering in the middle of a contact because it decided to tidy up is worse than a large
        // file. So it asks, once, and only when there is enough to be worth the half minute.
        //
        // AND IT DOES NOT NAG. "Not now" is remembered, and the question only comes back when it has
        // become a DIFFERENT question - another 100 MB of empty space, or another 100 MB of file.
        //
        // The second of those was missing, and it is the one that mattered. As new QSOs fill the pages
        // deleted ones left behind, the empty space FALLS while the file goes on growing - so a log
        // that was declined once was never asked about again, however big it got. Measured on this
        // operator's log (2026-09-03): declined at 143 MB empty, and a fortnight later 111 MB empty in
        // a 400 MB file - a quarter of it wasted, with the question silent for good.
        //
        // Asking merely because the waste is a large SHARE of the file was the obvious answer and it is
        // wrong: the share does not change from one morning to the next, so it would put the same
        // question every single start, which is precisely what "not now" was meant to stop. The share
        // is told to the operator instead, in the question itself.
        private void OfferToCompactDatabase()
        {
            try
            {
                if (dal == null || !dal.HasActiveLog) return;

                const long WorthIt = 100L * 1024 * 1024;

                long free = dal.DatabaseFreeBytes;
                if (free < WorthIt) return;

                long fileBytes = dal.DatabaseFileBytes;

                long declinedFree, declinedFile;
                ReadCompactDecline(fileBytes, out declinedFree, out declinedFile);
                if (declinedFree > 0 &&
                    free < declinedFree + WorthIt &&
                    fileBytes < declinedFile + WorthIt) return;

                // Never over a dialog that is already asking something.
                if (System.Windows.Interop.ComponentDispatcher.IsThreadModal || WhatsNewWindow.IsOpen) return;

                string file = (fileBytes / 1048576.0).ToString("0");
                string empty = (free / 1048576.0).ToString("0");
                string share = fileBytes > 0
                    ? (100.0 * free / fileBytes).ToString("0")
                    : "0";

                bool now = HolyMessageBox.ShowConfirm(
                    "Your log file is " + file + " MB, and about " + empty + " MB of it - " + share
                    + " out of every 100 - is empty space left behind by QSOs that were deleted.\n\n"
                    + "Compacting gives that space back, so the log opens from a smaller file. Nothing "
                    + "is deleted and no QSO is changed.\n\n"
                    + "It takes about half a minute, and HolyLogger cannot use the log while it runs. "
                    + "You can also do it later from File > Compact the Database.\n\n"
                    + "Do it now?",
                    "Compact the log database", HolyMsgType.Info, this);

                if (!now)
                {
                    // Both numbers, so either one growing by 100 MB makes it a different question.
                    dal.SetDbState(CompactDeclinedKey,
                                   free.ToString(CultureInfo.InvariantCulture) + "|"
                                   + fileBytes.ToString(CultureInfo.InvariantCulture));
                    return;
                }

                new CompactDatabaseWindow(dal) { Owner = this }.ShowDialog();
                dal.SetDbState(CompactDeclinedKey, string.Empty);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE REMEMBERED "NOT NOW": the empty space and the file size it was said about, kept as
        // "free|file". A log written by an older build holds the empty space alone; for those the file
        // size is taken as it is today, so installing this build never turns into an extra question.
        private void ReadCompactDecline(long fileNow, out long declinedFree, out long declinedFile)
        {
            declinedFree = 0;
            declinedFile = fileNow;

            string saved = dal.GetDbState(CompactDeclinedKey) ?? string.Empty;
            if (saved.Length == 0) return;

            string[] parts = saved.Split('|');
            long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out declinedFree);

            long savedFile;
            if (parts.Length > 1 &&
                long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out savedFile) &&
                savedFile > 0)
                declinedFile = savedFile;
        }

        // Gives back the empty space a deleted QSO leaves behind in the log file. Never automatic:
        // the window says what it will cost and what it will save before anything is rewritten.
        private void CompactDatabaseMenuItem_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                new CompactDatabaseWindow(dal) { Owner = this }.ShowDialog();
            }
            catch (Exception ex)
            {
                Log.Warn("Compact database window failed: " + ex.GetType().Name + ": " + ex.Message);
                HolyMessageBox.ShowError(
                    "Could not open Compact the Database.\n\n"
                    + ex.Message + "\n\n"
                    + HolyMessageBox.WhatToDo(ex.Message, null),
                    "Compact the Database", this);
            }
        }

        // Today's backup is read, well after the start, and he hears of it only when something is wrong (DailyBackupCheck.cs).
        private async void StartDailyBackupCheck()
        {
            try
            {
                await Task.Delay(30000);
                if (_isShutdownCleanupDone || dal == null) return;
                DataAccess log = dal;
                DailyBackupCheck.Result result = null;
                await Task.Factory.StartNew(() =>
                {
                    ThreadPriority was = Thread.CurrentThread.Priority;
                    Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                    try { result = log.CheckDailyBackup(); }
                    finally { Thread.CurrentThread.Priority = was; }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

                if (result.Made) { Log.Warn("DAILY BACKUP: read whole, and good"); ContactBackup.Wake(); }
                string message = DailyBackupCheck.Message(result);
                if (message == null) return;
                Log.Warn("DAILY BACKUP: " + (result.Damage != null ? "THE LOG IS DAMAGED: " + result.Damage : "not made: " + result.NotMade));
                if (!_isShutdownCleanupDone) HolyMessageBox.ShowWarning(message, "Daily Backup", this);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }     // could not be read now: it is read at the next start
        }

        private void BackupRestoreMenuItem_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var win = new BackupRestoreWindow(dal.BackupsFolder) { Owner = this };
                win.ShowDialog();
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                HolyMessageBox.ShowError(
                    "Could not open Backups & Restore.\n\n"
                    + ex.Message + "\n\n"
                    + HolyMessageBox.WhatToDo(ex.Message, null),
                    "Backups & Restore", this);
            }
        }
    }
}
