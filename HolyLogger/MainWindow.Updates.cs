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

        private async void UpdatesMenuItem_Click(object sender, RoutedEventArgs e)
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
                    // when "check for updates automatically" is on.
                    var response = await Task.Run(() => client.GetAsync(baseRequest));
                    var responseFromServer = await response.Content.ReadAsStringAsync();

                    if (CompareVersions(CurrentVersion, responseFromServer))
                    {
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

                        string ask = "New version is"
                                   + (newVersion.Length > 0 ? " " + newVersion : "")
                                   + ", would you like to upgrade?\n"
                                   + "Your version is: " + (CurrentVersion ?? "").Trim() + ".";

                        // AND WHAT HAPPENS NEXT, SAID BEFORE IT HAPPENS.
                        //
                        // Answering yes downloads the installer, starts it, and CLOSES HolyLogger -
                        // and nothing brings it back afterwards. An operator who was not told that
                        // sees his logger vanish in the middle of the afternoon and is left wondering
                        // whether the update broke it.
                        ask += "\n\nHolyLogger will close so that the update can install. "
                             + "It does NOT start again by itself — open it from your desktop or the "
                             + "Start menu once the update has finished.";

                        // FETCHED ONLY IF HE ASKS FOR IT, and only once however many times he asks:
                        // the question must not sit waiting on GitHub before it can be shown.
                        string notesFile = null;
                        bool upgrade = false;

                        while (true)
                        {
                            int answer = HolyMessageBox.ShowChoice(
                                ask, "New updates are available", HolyMsgType.Info, this,
                                "Yes", "Show me what is new", "No");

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

                            WhatsNewWindow.ShowIfAny(this, newVersion, notes.Trim());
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
                                StartMsiDownload(releaseUri, filename);
                            }
                            catch (Exception ex)
                            {
                                HolyMessageBox.ShowError(ex.Message, "Download Error", this);
                            }
                        }
                    }
                    else
                    {
                        if (NotifyVersionUpToDate)
                        {
                            HolyMessageBox.ShowSuccess("Your version is up-to-date.", "HolyLogger", this);
                        }
                        else
                        {
                            NotifyVersionUpToDate = true;
                        }
                    }
                }
                catch (Exception)
                {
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

            if (e.Error == null)
            {
                Process.Start(filename);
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
                    HolyMessageBox.ShowError(ex.Message, "Download Error", this);
                }
            }
            else
            {
                HolyMessageBox.ShowError(
                    "The new version could not be downloaded.\n\n"
                    + "Nothing was installed — your HolyLogger is untouched.\n\n"
                    + "Check your internet connection, or download it yourself from "
                    + "Help → Visit HolyLogger site.",
                    "Download Failed", this);
            }
        }

        private Uri _msiFallbackUri;   // the repository copy, tried when the Release download fails

        private void StartMsiDownload(Uri from, string filename)
        {
            WebClient wc = new WebClient();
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
