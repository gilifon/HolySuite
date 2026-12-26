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
    // Program updates and the What is New window.
    public partial class MainWindow
    {
        private async void WhatsNewMenuItem_Click(object sender, RoutedEventArgs e)
        {
            string file = await ReleaseNotes.FetchAsync();

            if (string.IsNullOrWhiteSpace(file))
            {
                HolyMessageBox.Show(file == null
                    ? "The list of changes could not be fetched. Check your internet connection and try again."
                    : "Nothing has been written down yet.",
                    "What's New", HolyMsgType.Info, this);
                return;
            }

            // No version in the heading: this is every version there has been.
            WhatsNewWindow.ShowIfAny(this, null, file.Trim());
        }

        // THE FIRST RUN AFTER AN INSTALL SHOWS WHAT CHANGED, BY ITSELF - and the first run after ANY
        // install, not merely after one that carried a new version number. Reinstalling, repairing,
        // or being handed a rebuilt MSI whose number never moved all used to show nothing at all,
        // because the only question asked was whether the version had changed.
        //
        // So the install itself is the flag now: the moment the program file was written. An
        // installer sets that simply by putting the file there and cannot forget to.
        //
        // The version is still watched as well, for the one case the stamp cannot cover - a program
        // updated by some other means than a run of the installer.
        private async Task ShowWhatsNewIfVersionChanged()
        {
            try
            {
                string current = ReleaseNotes.CurrentVersion;
                if (string.IsNullOrWhiteSpace(current)) return;

                string stamp = ReleaseNotes.CurrentInstallStamp;
                bool freshInstall = !string.IsNullOrEmpty(stamp)
                                 && !string.Equals(stamp, ReleaseNotes.SeenInstallStamp, StringComparison.Ordinal);


                string seen = ReleaseNotes.LastSeenVersion;
                bool newVersion = !string.Equals(seen, current, StringComparison.Ordinal);

                if (!freshInstall && !newVersion) return;

                // Written FIRST, and whatever happens next. If the fetch fails, or the file has nothing
                // for this version, the operator must not be asked the same question at every startup
                // for ever after.
                ReleaseNotes.LastSeenVersion = current;

                // A FIRST-EVER INSTALL IS GREETED TOO. It used to be passed over on the grounds that
                // there is no "before" to report on - but a new operator is exactly the one who has
                // never seen what the program can do, and the news file is where that is written down.

                // THE WHOLE HISTORY HERE TOO. This window used to show only what had changed since the
                // version that was running - defensible, and not what was asked for. A release with
                // one small fix in it then opened saying one line, and the twenty things that arrived
                // in the version before were nowhere, which reads as though the program had barely
                // changed. The newest section is at the top, so what IS new is still the first thing
                // read; everything else is underneath for whoever wants it.
                string file = await ReleaseNotes.FetchAsync();
                bool shown = WhatsNewWindow.ShowIfAny(this, null, (file ?? string.Empty).Trim());

                // ONLY NOW IS THE INSTALL COUNTED AS GREETED. It used to be written before the fetch,
                // so a moment without internet at the wrong startup swallowed the announcement for
                // good. If nothing was shown, the next startup tries again.
                if (shown && !string.IsNullOrEmpty(stamp)) ReleaseNotes.SeenInstallStamp = stamp;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Help > Check for updates: he asked, so he is always answered - "up to date" and "could not
        // check" included, and "Do not show again" does not apply.
        private async void UpdatesMenuItem_Click(object sender, RoutedEventArgs e)
        {
            await CheckForUpdates(automatic: false);
        }

        // THE CHECK THAT RUNS BY ITSELF: once at startup and then every hour while the program stays
        // open (user, 2026-12-09) - a logger left running for days otherwise never hears of a release.
        // It costs one tiny text file from GitHub, fetched off the UI thread.
        //
        // By itself it speaks ONLY when there is a new version. No internet, GitHub down, already up
        // to date: silence, and the next hour tries again. A warning every hour about a check nobody
        // asked for would be worse than the thing it reports.
        private DispatcherTimer _updateCheckTimer;
        private bool _updateCheckRunning;
        private AfterDialogs _updateCheckAfterDialogs;

        private void CheckAgainWhenDialogsClose(string why)
        {
            if (_updateCheckAfterDialogs == null)
                _updateCheckAfterDialogs = new AfterDialogs(
                    () => System.Windows.Interop.ComponentDispatcher.IsThreadModal || WhatsNewWindow.IsOpen,
                    async () => await CheckForUpdates(automatic: true),
                    TimeSpan.FromSeconds(1));
            if (_updateCheckAfterDialogs.Waiting) return;

            Log.Warn(VersionCheckTag + why + ", so it is done when that closes. Open: " + OpenWindowNames());
            _updateCheckAfterDialogs.Wait();
        }

        private void StartAutomaticUpdateChecks()
        {
            if (_updateCheckTimer != null) return;

            _updateCheckTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
            {
                Interval = TimeSpan.FromHours(1)
            };
            // The Options tick is read at every tick, not once here, so turning it on or off takes
            // effect without a restart.
            _updateCheckTimer.Tick += async (s, e) => await CheckForUpdates(automatic: true);
            _updateCheckTimer.Start();
            Log.Warn(VersionCheckTag + "the first check waits for the window to be ready, then one every hour");

            Dispatcher.BeginInvoke(new Action(async () => await CheckForUpdates(automatic: true)),
                                   DispatcherPriority.ApplicationIdle);
        }

        private async Task CheckForUpdates(bool automatic)
        {
            if (automatic)
            {
                if (!Properties.Settings.Default.isAutoCheckUpdates)
                {
                    Log.Warn(VersionCheckTag + "not done: Tell me when there is a new version is not ticked (Options > General)");
                    return;
                }

                // "Do not show again" - until the next install (ReleaseNotes.UpdateQuestionSilenced).
                if (ReleaseNotes.UpdateQuestionSilenced)
                {
                    Log.Warn(VersionCheckTag + "not done: Do not show again was pressed in this installed version");
                    return;
                }

                // This same question is still on the screen from an hour ago: nothing to wait for.
                if (_updateCheckRunning) return;

                // NOT ON TOP OF ANOTHER QUESTION - but as soon as it is closed, not an hour later.
                if (System.Windows.Interop.ComponentDispatcher.IsThreadModal || WhatsNewWindow.IsOpen)
                {
                    CheckAgainWhenDialogsClose("another window waits for an answer");
                    return;
                }
            }
            else
            {
                _updateCheckAfterDialogs?.Cancel();   // he asks now himself: not a second time afterwards
            }

            // Already downloading: no second question. Asked from the menu, its window comes to the front.
            if (_updateDownload != null)
            {
                if (!automatic) _updateDownload.Activate();
                return;
            }

            // One at a time: the hourly check and a click on the menu must not both be asking.
            if (_updateCheckRunning) return;
            _updateCheckRunning = true;

            try { await CheckForUpdatesCore(automatic); }
            finally { _updateCheckRunning = false; }
        }

        // EVERY CHECK SAYS IN THE LOG WHAT CAME OF IT (2026-12-20): 10.0.19 did not tell an operator about
        // 10.0.20, and each of the ways it can stay silent left nothing behind.
        private const string VersionCheckTag = "VERSION CHECK  ";

        private static string OpenWindowNames()
        {
            try
            {
                return string.Join(", ", Application.Current.Windows.Cast<Window>()
                                             .Where(w => w.IsVisible).Select(w => w.GetType().Name));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return "?"; }
        }

        private async Task CheckForUpdatesCore(bool automatic)
        {
            string tempPath = Path.GetTempPath();
            string filename = tempPath + @"\HolyLogger_x86.msi";
            Uri uri = new Uri("http://github.com/4Z1KD/HolyLogger/raw/master/HolyLogger_x86.msi");

            System.Reflection.Assembly assembly = System.Reflection.Assembly.GetExecutingAssembly();
            FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(assembly.Location);
            string CurrentVersion = fvi.FileVersion;

            WebRequestHandler _webRequestHandler = new WebRequestHandler() { CachePolicy = new HttpRequestCachePolicy(HttpRequestCacheLevel.BypassCache) };

            ServicePointManager.Expect100Continue = true;
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

            using (var client = new HttpClient(_webRequestHandler))
            {
                try
                {
                    string baseRequest = "http://raw.githubusercontent.com/4Z1KD/HolyLogger/master/Version?v=" + DateTime.Now.Ticks;
                    // Off the UI thread. This is a menu item, but it also fires by itself at startup
                    // and every hour when "check for updates automatically" is on.
                    var response = await Task.Run(() => client.GetAsync(baseRequest));
                    var responseFromServer = await response.Content.ReadAsStringAsync();

                    bool isNewer = CompareVersions(CurrentVersion, responseFromServer);
                    Log.Warn(VersionCheckTag + (automatic ? "by itself" : "from the menu") + ": this is " + CurrentVersion
                             + ", GitHub has " + responseFromServer.Trim() + (isNewer ? " - newer" : " - nothing newer"));

                    if (isNewer)
                    {
                        // A dialog may have opened while GitHub was answering.
                        if (automatic && (System.Windows.Interop.ComponentDispatcher.IsThreadModal || WhatsNewWindow.IsOpen))
                        {
                            CheckAgainWhenDialogsClose("another window opened meanwhile");
                            return;
                        }

                        // A SHORT QUESTION, AND THE NEWS BEHIND A BUTTON.
                        //
                        // The release notes used to be printed inside this question - everything
                        // between the version he was running and the one on offer - so that he could
                        // see what he was installing before he decided. On paper that is right; on
                        // screen it was not. An operator still on 8.9.0 was handed a message box of
                        // 277 lines to answer yes or no to, and a question that long stops being read.
                        //
                        // So the question is two lines, and "Show me what is new" opens the same
                        // scrolling window Help > What's New opens. Reading it brings the question
                        // straight back, so the news costs him nothing and he still ends on yes or no.
                        //
                        // BOTH NUMBERS, SIDE BY SIDE. "There is a new version" leaves the operator to
                        // remember which one he is running before he can tell whether it matters to
                        // him - and the one place he cannot go and look is here, with the question on
                        // screen in front of him.
                        string newVersion = (responseFromServer ?? "").Trim();

                        string ask = "New version"
                                   + (newVersion.Length > 0 ? " " + newVersion : "")
                                   + " is available.\n"
                                   + "Your version is: " + (CurrentVersion ?? "").Trim() + ".";

                        // AND WHAT HAPPENS NEXT, SAID BEFORE IT HAPPENS.
                        //
                        // Install downloads the installer, starts it, and CLOSES HolyLogger -
                        // and nothing brings it back afterwards. An operator who was not told that
                        // sees his logger vanish in the middle of the afternoon and is left wondering
                        // whether the update broke it.
                        ask += "\n\nInstall: HolyLogger will close so that the update can install. "
                             + "It does NOT start again by itself — open it from your desktop or the "
                             + "Start menu once the update has finished.";

                        // FETCHED ONLY IF HE ASKS FOR IT, and only once however many times he asks:
                        // the question must not sit waiting on GitHub before it can be shown.
                        string notesFile = null;
                        bool upgrade = false;

                        while (true)
                        {
                            // THE ANSWERS (user, 2026-12-09): Install, Remind me later, Do not show again -
                            // and the news, as before. "Remind me later" is the last button, so Esc
                            // and the X mean it too: the next hourly check asks again. "Do not show
                            // again" is offered only when the program asked by itself; a man who
                            // pressed Help > Check for updates is not being shown anything unasked.
                            int answer = HolyMessageBox.ShowChoice(
                                ask, "New version available", HolyMsgType.Info, this,
                                "Install", "Show me what is new", "Remind me later",
                                extra2Text: automatic ? "Do not show again" : null, topmost: true);

                            Log.Warn(VersionCheckTag + "asked about " + newVersion + ", answer: "
                                     + (answer == 1 ? "Install" : answer == 2 ? "Show me what is new"
                                        : answer == 3 ? "Do not show again" : "Remind me later"));

                            if (answer == 3) ReleaseNotes.SilenceUpdateQuestion();
                            if (answer != 2) { upgrade = answer == 1; break; }

                            if (notesFile == null) notesFile = await ReleaseNotes.FetchAsync() ?? string.Empty;

                            // EVERYTHING HE HAS NOT SEEN, not merely the newest one: a man who skipped
                            // three releases is looking at all three of them here.
                            string notes = ReleaseNotes.Since(notesFile, CurrentVersion);

                            if (string.IsNullOrWhiteSpace(notes))
                            {
                                HolyMessageBox.Show(
                                    "The list of changes could not be fetched. Check your internet "
                                    + "connection, or read it later under Help > What's New.",
                                    "What's New", HolyMsgType.Info, this);
                                continue;
                            }

                            // THE WIZARD STARTED FROM THE NEWS: the question does not come back on top
                            // of it. Same as "Remind me later" - the next check asks again.
                            bool wizardStarted;
                            WhatsNewWindow.ShowAndWait(this, newVersion, notes.Trim(), out wizardStarted);
                            if (wizardStarted) break;
                        }

                        if (upgrade)
                        {
                            try
                            {
                                if (File.Exists(filename))
                                {
                                    File.Delete(filename);
                                }
                                // FROM THE RELEASE OF THAT VERSION FIRST, so GitHub counts the download
                                // (it counts files on a Release, not files in the repository). The exact
                                // version the Version file offered, not "latest": a Release that was not
                                // made would otherwise hand out the one before. No such Release: the
                                // repository copy, as always (wc_DownloadFileCompleted).
                                _msiFallbackUri = uri;
                                var releaseUri = new Uri("https://github.com/4Z1KD/HolyLogger/releases/download/v"
                                                         + responseFromServer.Trim() + "/HolyLogger_x86.msi");
                                ShowUpdateDownload(newVersion);
                                StartMsiDownload(releaseUri, filename);
                            }
                            catch (Exception ex)
                            {
                                CloseUpdateDownload();
                                HolyMessageBox.ShowError(ex.Message, "Download Error", this);
                            }
                        }
                    }
                    else
                    {
                        if (!automatic)
                        {
                            HolyMessageBox.ShowSuccess("Your version is up-to-date.", "HolyLogger", this);
                        }
                    }
                }
                catch (Exception ex)
                {
                    // By itself: silence, and the next hour tries again (see StartAutomaticUpdateChecks).
                    Log.Warn(VersionCheckTag + "failed: " + ex.GetType().Name + ": " + ex.Message);
                    if (automatic) return;

                    HolyMessageBox.ShowWarning(
                        "HolyLogger could not check whether there is a new version.\n\n"
                        + "Nothing was installed — your HolyLogger is untouched.\n\n"
                        + "Help → Check for updates asks again, and Help → Visit HolyLogger site "
                        + "has the new version to download yourself.",
                        "HolyLogger Update", this);
                }
            }
        }

        private void wc_DownloadFileCompleted(object sender, AsyncCompletedEventArgs e)
        {
            string tempPath = Path.GetTempPath();
            string filename = tempPath + @"\HolyLogger_x86.msi";

            (sender as WebClient)?.Dispose();
            if (ReferenceEquals(sender, _updateClient)) _updateClient = null;

            // He pressed Cancel, or HolyLogger was closed: nothing to install and nothing to say.
            if (e.Cancelled || _updateDownload == null)
            {
                try { File.Delete(filename); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                return;
            }

            if (e.Error == null)
            {
                _updateDownload.ShowInstalling();
                SyncDiary.NoHiddenSender = true;   // it would hold HolyLogger.exe while the installer replaces it
                try { Process.Start(filename); }
                catch (Exception ex)
                {
                    // Windows did not start it (he answered No to its question, for one): HolyLogger stays open.
                    SyncDiary.NoHiddenSender = false;
                    CloseUpdateDownload();
                    HolyMessageBox.ShowError("The installation did not start.\n\n" + ex.Message, "HolyLogger Update", this);
                    return;
                }
                Application.Current.Dispatcher.Invoke(() => Application.Current.Shutdown());
            }
            else if (_msiFallbackUri != null)
            {
                // The Release was not there (or not reachable): the repository copy, once.
                Log.Swallow(e.Error);
                var fallback = _msiFallbackUri;
                _msiFallbackUri = null;
                try
                {
                    if (File.Exists(filename)) File.Delete(filename);
                    StartMsiDownload(fallback, filename);
                }
                catch (Exception ex)
                {
                    CloseUpdateDownload();
                    HolyMessageBox.ShowError(ex.Message, "Download Error", this);
                }
            }
            else
            {
                CloseUpdateDownload();
                HolyMessageBox.ShowError(
                    "The new version could not be downloaded.\n\n"
                    + "Nothing was installed — your HolyLogger is untouched.\n\n"
                    + "Check your internet connection, or download it yourself from "
                    + "Help → Visit HolyLogger site.",
                    "Download Failed", this);
            }
        }

        private Uri _msiFallbackUri;   // the repository copy, tried when the Release download fails

        // The window that shows the download, and the download itself. Both null when nothing is coming down.
        private UpdateDownloadWindow _updateDownload;
        private WebClient _updateClient;

        private void ShowUpdateDownload(string version)
        {
            // On top: the decoder's Keep on top must not hide the download's progress or its Cancel.
            var window = new UpdateDownloadWindow(version) { Owner = this, Topmost = true };
            window.CancelAsked += () =>
            {
                _updateDownload = null;
                _updateClient?.CancelAsync();
            };
            _updateDownload = window;
            window.Show();
        }

        private void CloseUpdateDownload()
        {
            var window = _updateDownload;
            _updateDownload = null;
            window?.CloseQuietly();
        }

        private void StartMsiDownload(Uri from, string filename)
        {
            WebClient wc = new WebClient();
            _updateClient = wc;
            _updateDownload?.Restart();
            wc.DownloadProgressChanged += (s, e) => _updateDownload?.Report(e.BytesReceived, e.TotalBytesToReceive);
            wc.DownloadFileCompleted += new AsyncCompletedEventHandler(wc_DownloadFileCompleted);
            wc.DownloadFileAsync(from, filename);
        }

        private bool CompareVersions(string current, string server)
        {
            var version1 = new Version(current.Trim());
            var version2 = new Version(server.Trim());
            var result = version2.CompareTo(version1);
            return result > 0;
        }
    }
}
