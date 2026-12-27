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
    // IS SYNC WORKING RIGHT NOW (his wish, 2026-12-14: "like dropbox is doing"). His other computer took
    // many minutes to get a big log, and all that time the cloud had its green tick. SyncDiary says here
    // when it starts and ends sending or reading; the cloud turns meanwhile, and the tick means done.
    internal static class SyncWork
    {
        private static readonly object Lock = new object();
        private static int _sending, _receiving;
        private static DateTime _since, _ended;
        private static bool _moved;

        // The line was cut in the middle of another computer's changes: the rest comes next minute, so
        // it is not "done" in between.
        public static volatile bool MoreToCome;

        public static event Action Begun;

        public static IDisposable Begin(bool receiving)
        {
            lock (Lock)
            {
                // one step straight after another is one piece of work
                if (_sending + _receiving == 0 && DateTime.UtcNow - _ended > TimeSpan.FromSeconds(1.5))
                { _since = DateTime.UtcNow; _moved = false; }
                if (receiving) { _receiving++; MoreToCome = false; } else _sending++;
            }
            try { Begun?.Invoke(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            return new Part { Receiving = receiving };
        }

        private sealed class Part : IDisposable
        {
            public bool Receiving;
            private bool _done;
            public void Dispose()
            {
                lock (Lock)
                {
                    if (_done) return;
                    _done = true;
                    if (Receiving) _receiving--; else _sending--;
                    _ended = DateTime.UtcNow;
                }
            }
        }

        // Something really arrived from Google Drive: it is working again, whatever failed before.
        public static void DataMoved() { _moved = true; }

        // How long the work has gone on, TimeSpan.Zero when there is none.
        public static TimeSpan Running(out bool receiving, out bool moved)
        {
            lock (Lock)
            {
                receiving = _receiving > 0 || MoreToCome;
                moved = _moved;
                bool on = _sending + _receiving > 0 || DateTime.UtcNow - _ended < TimeSpan.FromSeconds(1.5);
                return on ? DateTime.UtcNow - _since : TimeSpan.Zero;
            }
        }

        internal enum Look { NotSynced, Problem, Working, Done }

        // The look at Google Drive every minute, with nothing new, takes a second or two and is not shown:
        // the cloud would twitch all day.
        internal static Look Decide(bool signedIn, bool problem, bool everReached, TimeSpan running, bool moved, bool moreToCome)
        {
            if (!signedIn) return Look.NotSynced;
            bool working = running > TimeSpan.FromSeconds(3) || moreToCome;
            if (problem) return working && moved ? Look.Working : Look.Problem;
            return working || !everReached ? Look.Working : Look.Done;
        }
    }

    // Google Drive Sync: the cloud icon and the offers to save the log there.
    public partial class MainWindow
    {
        // GOOGLE DRIVE SYNC (step 3 of one log on several computers): signing in and out, and what is
        // happening. The work itself is SyncDiary/GoogleDrive; this only asks and tells. Sign-in waits for
        // the browser off the UI thread, so the window stays alive while the operator is on Google's page.
        private async void GoogleDriveSyncMenuItem_Click(object sender, RoutedEventArgs e)
        {
            await ShowGoogleDriveSync(this);
        }

        private async void SyncCloud_MouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            await ShowGoogleDriveSync(this);
        }

        // The cloud on the top bar (see its note in MainWindow.xaml). Red + X: not signed in. Orange + "!":
        // signed in, but the last try to reach Google Drive failed - changes are kept here and go up when
        // it answers again. Green + tick: signed in and Google Drive answered last time (or nothing has
        // been tried yet since the start, which is ten seconds at most).
        // Since 2026-12-14 the tick is only for "all done": while changes come or go, and until the first
        // answer after the start, the cloud is blue and its arrows turn.
        // The two round arrows: also the Setup Wizard's "Say it again" (WizardSpotlight).
        internal const string TwoArrows = "M10.74,11.63 A4,4 0 0 1 18.26,11.63 M18.8,8.9 L18.26,11.7 L15.5,11.2 "
                                        + "M18.26,14.37 A4,4 0 0 1 10.74,14.37 M10.2,17.1 L10.74,14.3 L13.5,14.8";

        private void RefreshSyncCloud()
        {
            try
            {
                const string Tick = "M10,14.5 L13.5,17.6 L19.5,11";
                const string Cross = "M11.5,11.5 L17.5,17.5 M17.5,11.5 L11.5,17.5";
                const string Bang = "M14.5,10 L14.5,14.8 M14.5,17.6 L14.5,17.8";
                const string Arrows = TwoArrows;
                string colour, mark, tip;
                TimeSpan running = SyncWork.Running(out bool receiving, out bool moved);
                SyncWork.Look look = SyncWork.Decide(GoogleDrive.Registered && GoogleDrive.SignedIn, SyncDiary.LastProblem != null,
                                                     SyncDiary.LastContactUtc.HasValue, running, moved, SyncWork.MoreToCome);
                if (look == SyncWork.Look.NotSynced)
                {
                    colour = "#C62828"; mark = Cross;
                    tip = GoogleDrive.Registered
                        ? "Database not synced.\nThe log is only on this computer. Click to sign in with Google."
                        : "Google Drive Sync is not available in this copy of HolyLogger.";
                }
                else if (look == SyncWork.Look.Working)
                {
                    colour = "#1565C0"; mark = Arrows;
                    tip = !SyncDiary.LastContactUtc.HasValue && running <= TimeSpan.FromSeconds(3) ? "Checking Google Drive..."
                        : receiving ? "Syncing: getting the changes of your other computers.\nPlease leave HolyLogger open."
                        : "Syncing: sending this computer's changes to Google Drive.";
                }
                else if (look == SyncWork.Look.Problem)
                {
                    colour = "#EF6C00"; mark = Bang;
                    tip = "Database synced, but Google Drive cannot be reached now.\n"
                        + "Your changes are kept on this computer and sent when it is back.";
                }
                else
                {
                    colour = "#2E7D32"; mark = Tick;
                    DateTime? c = SyncDiary.LastContactUtc;
                    tip = "All done: database synced with Google Drive (" + GoogleDrive.Email + ").\n"
                        + "Last contact: " + c.Value.ToLocalTime().ToString("HH:mm") + ".";
                }
                SyncCloudShape.Fill = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(colour);
                SyncCloudMark.Data = System.Windows.Media.Geometry.Parse(mark);
                SyncCloudMark.StrokeThickness = mark == Arrows ? 1.7 : 2.2;   // thinner, so the arrows stay two arrows
                if ((SyncCloud.ToolTip as TextBlock)?.Text != tip) SyncCloud.ToolTip = new TextBlock { Text = tip, FontSize = 16 };
                TurnSyncCloud(look == SyncWork.Look.Working);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private bool _syncCloudTurning;

        private void TurnSyncCloud(bool turn)
        {
            if (turn == _syncCloudTurning) return;
            _syncCloudTurning = turn;
            System.Windows.Media.Animation.DoubleAnimation spin = null;
            if (turn)
            {
                spin = new System.Windows.Media.Animation.DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(1.6)))
                       { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
                // 15 pictures a second are enough for so small a sign, and cost the window less than 60
                System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(spin, 15);
            }
            SyncCloudTurn.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, spin);   // null = stop, upright
        }

        // Looks at the sync work every second while there is any, then stops by itself.
        private DispatcherTimer _syncWorkTimer;

        private void WatchSyncWork()
        {
            if (_syncWorkTimer == null)
            {
                _syncWorkTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _syncWorkTimer.Tick += (s, e) =>
                {
                    if (SyncWork.Running(out _, out _) == TimeSpan.Zero) _syncWorkTimer.Stop();
                    RefreshSyncCloud();
                };
            }
            if (!_syncWorkTimer.IsEnabled) _syncWorkTimer.Start();
        }

        // The one place both the File menu item and the Log Manager's sync button come to, so the two
        // can never act differently. owner = the window that asked; if it was closed while the operator
        // was on Google's page, the answer is shown over the main window instead.
        public async Task ShowGoogleDriveSync(Window asker)
        {
            const string title = "Google Drive Sync";
            Func<Window> owner = () => asker != null && PresentationSource.FromVisual(asker) != null ? asker : this;
            try
            {
                if (!GoogleDrive.Registered)
                {
                    HolyMessageBox.Show("Google Drive Sync is not available in this copy of HolyLogger.", title, HolyMsgType.Info, owner());
                    return;
                }
                if (GoogleDrive.SignedIn)
                {
                    // still undecided whether to take the log in Drive ("Not now" last time): ask that first
                    if (await OfferDriveSnapshot(owner)) return;
                    DateTime? sent = GoogleDrive.LastUploadUtc;
                    string when = sent.HasValue ? sent.Value.ToLocalTime().ToString("d MMM yyyy, HH:mm") : "not yet";
                    bool signOut = HolyMessageBox.ShowConfirm(
                        "Google Drive Sync is on.\n\n"
                        + "Signed in as " + GoogleDrive.Email + ".\n"
                        + "Last sent to Google Drive: " + when + ".",
                        title, HolyMsgType.Info, owner(), yesText: "Sign out", noText: "Close");
                    if (signOut)
                    {
                        await Task.Run(() => GoogleDrive.SignOut());
                        HolyMessageBox.Show("Signed out. This computer no longer sends its log changes to Google Drive.", title, HolyMsgType.Info, owner());
                    }
                    return;
                }

                bool go = HolyMessageBox.ShowConfirm(
                    "Keep this log the same on all your computers.\n\n"
                    + "Sign in with Google, and HolyLogger keeps this computer's log changes in your Google Drive, "
                    + "in a folder called \"" + GoogleDrive.FolderName + "\".\n\n"
                    + "HolyLogger can see only the files it makes there.",
                    title, HolyMsgType.Info, owner(), yesText: "Sign in with Google", noText: "Not now");
                if (!go) return;

                string email = await GoogleDrive.SignInAsync();
                // a log already in Drive from another computer: offered before anything else is sent
                if (await OfferDriveSnapshot(owner)) return;
                // the first copy goes up now, not in a minute, and the other computers' changes come down
                await Task.Run(() => SyncDiary.FlushSafe());
                HolyMessageBox.ShowSuccess("Signed in as " + email + ".\n\nThis computer's log changes now go to your Google Drive.", title, owner());
                // all of this computer's logs once, then the other computers' - in the background, as a
                // big log takes a while (SyncDiary.MakeDump)
                _ = Task.Run(() => { SyncDiary.DumpIfDueSafe(); SyncDiary.PullSafe(); });
            }
            catch (Exception ex)
            {
                Log.Warn("Google Drive Sync: " + ex.Message);
                HolyMessageBox.ShowError("Could not sign in to Google Drive.\n\n" + ex.Message, title, owner());
            }
            finally { RefreshSyncCloud(); }
        }

        // STEP 5, ON A NEW, EMPTY COMPUTER. When this computer's log is empty and another computer has
        // put a whole copy of the log in Drive, that copy is put in place of this computer's database -
        // which is kept as a backup, through the same safe swap as Backups & Restore. It is only a faster
        // start: a computer that already has QSOs is never asked, its logs are JOINED with the others'
        // (SyncDiary: "everything once" files and diaries). One question only, OK or Cancel (2026-11-17,
        // his choice); Cancel signs out again and changes nothing. Asked from the sign-in, and whenever the
        // diary reader finds such a copy (SyncDiary.CopyInDrive).
        // Returns true when the caller must stop: HolyLogger is restarting, or the operator signed out.
        private bool _offeringDriveLog;

        private async Task<bool> OfferDriveSnapshot(Func<Window> owner)
        {
            if (_offeringDriveLog) return true;
            _offeringDriveLog = true;
            try { return await OfferDriveSnapshotNow(owner); }
            finally { _offeringDriveLog = false; }
        }

        private async Task<bool> OfferDriveSnapshotNow(Func<Window> owner)
        {
            const string title = "Google Drive Sync";
            var dal = DataAccess.GetInstance();
            if (dal == null || !GoogleDrive.SignedIn) return false;
            long here = dal.CountAllQsos();
            if (here > 0) return false;   // its logs are joined with the others' instead

            GoogleDrive.DriveFile snap = await Task.Run(() => SyncDiary.NewestOtherSnapshot());
            if (snap == null) return false;

            bool take = HolyMessageBox.ShowConfirm(
                "Your log from Google Drive will now be put on this computer.\n"
                + "The log on this computer is kept as a backup.",
                title, HolyMsgType.Info, owner(), yesText: "OK", noText: "Cancel");
            if (!take)
            {
                await Task.Run(() => GoogleDrive.SignOut());
                HolyMessageBox.Show("Signed out. Nothing was changed on this computer.", title, HolyMsgType.Info, owner());
                return true;
            }

            // a small window of its own (code only) saying how far the download has got
            var text = new TextBlock { FontSize = 16, Margin = new Thickness(24), TextWrapping = TextWrapping.Wrap,
                                       Text = "Getting your log from Google Drive..." };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var progressWin = new Window
            {
                Title = title, Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = owner(), ShowInTaskbar = false,
                Content = text,
            };
            progressWin.SetResourceReference(Window.BackgroundProperty, "WindowBg");
            progressWin.Show();

            string db;
            long qsos;
            try
            {
                Action<long, long> progress = (done, total) => Dispatcher.BeginInvoke(new Action(() =>
                    text.Text = "Getting your log from Google Drive...\n" + (done / 1048576).ToString("N0")
                                + (total > 0 ? " of " + (total / 1048576).ToString("N0") : "") + " MB"));
                long q = 0;
                db = await Task.Run(() => SyncDiary.DownloadSnapshot(snap, progress, out q));
                qsos = q;
            }
            catch (Exception ex)
            {
                progressWin.Close();
                Log.Warn("Google Drive: the whole copy of the log was not received - " + ex.Message);
                HolyMessageBox.ShowError("Could not get your log from Google Drive. Nothing was changed on this computer.\n\n"
                    + ex.Message + "\n\nTry again later with the sync button in the Log Manager.", title, owner());
                return false;
            }
            finally { if (progressWin.IsVisible) progressWin.Close(); }

            string safety = dal.SafetyCopyName("sync");
            dal.MakeRoomForSafetyCopy(db);
            DataAccess.RestoreResult result = dal.RestoreFromBackup(db, safety);
            try { File.Delete(db); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            if (result == null || !result.Ok)
                HolyMessageBox.ShowError("The log from Google Drive could not be put in place, and this computer's log was not changed.\n\n"
                    + (result?.Error ?? "") + "\n\nHolyLogger will now restart.", title, owner());
            else
                HolyMessageBox.ShowSuccess("Your log is on this computer now: " + qsos.ToString("N0") + " QSOs.\n\n"
                    + (here > 0 ? "The old log of this computer was kept as:\n" + result.SafetyCopyPath + "\n\n" : "")
                    + "HolyLogger will now restart.", title, owner());

            // as Backups & Restore does: every window still holds the old log, so start again
            try
            {
                App.ReleaseSingleInstanceMutex();
                System.Diagnostics.Process.Start(System.Reflection.Assembly.GetExecutingAssembly().Location);
            }
            catch (Exception ex) { Log.Swallow(ex); }
            finally
            {
                TransmitGuard.ProgramIsCrashing(2500);      // nothing else says receive on this way out
                Environment.Exit(0);
            }
            return true;
        }
    }
}
