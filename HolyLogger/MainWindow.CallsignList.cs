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
    // The list of known callsigns: loading it and updating it from the server.
    public partial class MainWindow
    {
        private void AddNewCallsignIfMissing(string bareCallsign)
        {
            if (string.IsNullOrWhiteSpace(bareCallsign)) return;
            string call = bareCallsign.Trim().ToUpperInvariant();

            // If the callsign is already known from the big index, it is not "new".
            if (callsignIndex.BinarySearch(call) >= 0)
                return;

            // Add truly new callsigns to the in-memory dropdown index. They are kept beside the packed
            // block rather than in it - one new callsign must not rewrite a four-megabyte array.
            callsignIndex.Add(call);

            // The big index may still be on its way (it is read in the background at startup). Kept
            // here as well, so the hand-over does not throw this one away.
            if (_callsignsAddedWhileIndexLoaded != null) _callsignsAddedWhileIndexLoaded.Add(call);

            // Append to callsigns_new.txt only if not already recorded
            if (newCallsignsSet.Add(call))
            {
                try
                {
                    string filePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "callsigns_new.txt");
                    File.AppendAllText(filePath, call + Environment.NewLine);
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                _callsignUploader?.TrySendFireAndForget();
            }
        }

        private void LoadNewCallsignsSet()
        {
            try
            {
                string filePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "callsigns_new.txt");
                if (!File.Exists(filePath)) return;

                var deduped = new List<string>();
                foreach (var rawLine in File.ReadLines(filePath))
                {
                    string call = rawLine.Trim().ToUpperInvariant();
                    if (string.IsNullOrWhiteSpace(call)) continue;
                    if (newCallsignsSet.Add(call))
                        deduped.Add(call);
                }

                // Rewrite file without duplicates
                File.WriteAllLines(filePath, deduped);
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE CALLSIGN INDEX IS READ WHILE THE OPERATOR IS LOOKING AT HIS LOG, not before he can see it.
        //
        // It is a 100,000-line text file turned into a sorted list, and it cost 1,485 ms of every
        // startup - measured. Nothing needs it until a callsign is being TYPED, which cannot happen
        // before the window exists, so there is no reason for the window to wait for it.
        //
        // The list is built on a worker and then handed over in one assignment on the screen thread:
        // readers either see the old list or the new one, never a half-built one. Anything the operator
        // managed to add in the meantime (AddNewCallsignIfMissing) is folded in, so a callsign logged
        // in the first second is not lost when the big list lands.
        // ONE SECOND, NOT FIVE.
        //
        // Five was right when reading this list cost seven seconds and froze the program: the further
        // out of the way it was, the better. Packed, it costs 367 ms and almost no garbage - and the
        // waiting had become the whole problem, because the operator could see his window, type a
        // callsign, and get no suggestions for another nine seconds. He reported it as "the DX callsign
        // box does not respond": it responded perfectly, it just had nothing to suggest.
        //
        // A second is enough to let the window finish painting, and no more than that.
        // The LoTW user list, a second after the window is up and on a thread of its own - the same
        // shape as the callsign index below, and for the same reason.
        private void LoadLotwUserListInBackground()
        {
            var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            wait.Tick += (s, e) =>
            {
                wait.Stop();
                var worker = new System.Threading.Thread(() =>
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    LotwUserService.Initialize();
                    sw.Stop();
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        Log.Warn("STARTUP  LoTW user list: read in " + sw.ElapsedMilliseconds
                                 + " ms, off the startup path");
                        OnLotwUserListReady();
                    }), System.Windows.Threading.DispatcherPriority.Background);
                });
                worker.IsBackground = true;
                worker.Start();
            };
            wait.Start();
        }

        private void LoadCallsignIndexInBackground()
        {
            var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            wait.Tick += (s, e) => { wait.Stop(); ReadCallsignIndexNow(); };
            wait.Start();
        }

        // A THREAD OF ITS OWN, BELOW THE WINDOW'S PRIORITY.
        //
        // Task.Run was not enough. This machine has two cores; building a 588,000-entry set and sorting
        // it takes one of them outright, and the garbage it makes forces collections that pause EVERY
        // thread - including the one drawing the menus. The operator saw it plainly: the program came
        // up, and then the menus would not answer for a few seconds. The log put the index build at
        // 09:07:08.0 to 09:07:09.65, which is exactly when.
        //
        // BelowNormal means the window wins the processor whenever it wants it, and this waits. It has
        // nothing to be in a hurry about: nobody can type a callsign into a window that is not up yet.
        private void ReadCallsignIndexNow()
        {
            var worker = new System.Threading.Thread(() =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                LoadCallsignIndex();
                // STOPPED HERE, ON THIS THREAD. Read later, on the window's thread, it would include
                // however long that thread was busy - which is how a 123 ms load came to be reported as
                // 6,781 ms and sent me hunting the wrong thing twice.
                sw.Stop();
                var loaded = callsignIndex;

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var addedMeanwhile = _callsignsAddedWhileIndexLoaded;
                    _callsignsAddedWhileIndexLoaded = null;

                    // Anything worked while the big list was still being read is folded in. Add checks
                    // the block itself, so one the file already had is not kept twice.
                    if (addedMeanwhile != null)
                        foreach (string call in addedMeanwhile)
                            loaded.Add(call);

                    callsignIndex = loaded;
                    Log.Warn("STARTUP  callsign index: " + loaded.Count.ToString("N0")
                             + " callsigns, read in " + sw.ElapsedMilliseconds + " ms, off the startup path");
                }));
            });
            worker.IsBackground = true;
            // Normal priority now. BelowNormal was a guess at the freeze and it never helped - the
            // freeze was garbage, not the processor - and at below-normal on a busy two-core machine
            // this thread was left waiting long after its 367 ms of work was ready to do.
            worker.Start();
        }

        // Filled only while the big index is still being read - null once it has landed.
        private List<string> _callsignsAddedWhileIndexLoaded = new List<string>();

        private void LoadCallsignIndex()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string[] bigTextCandidatePaths = new[]
                {
                    Path.Combine(baseDir, @"Data\callsigns_merged_big.txt"),
                    Path.Combine(baseDir, "callsigns_merged_big.txt"),
                    Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\Data\callsigns_merged_big.txt")),
                    Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\callsigns_merged_big.txt")),
                    Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\Data\callsigns_merged_big.txt")),
                    Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\callsigns_merged_big.txt"))
                };

                string bigTextPath = bigTextCandidatePaths.FirstOrDefault(File.Exists);
                if (string.IsNullOrWhiteSpace(bigTextPath))
                {
                    callsignIndex = new CallsignIndex();
                    return;
                }

                LoadCallsignIndexFromText(bigTextPath);
            }
            catch
            {
                callsignIndex = new CallsignIndex();
            }
        }

        // The reading and the packing are CallsignIndex's business now - see the long note there for
        // why 588,000 separate strings could not stay.
        private bool LoadCallsignIndexFromText(string filePath)
        {
            try
            {
                var index = new CallsignIndex();
                int version;
                bool wasSorted;
                bool ok = index.LoadFromFile(filePath, out version, out wasSorted);

                if (!wasSorted)
                    Log.Warn("The callsign file is no longer in order - suggestions may be incomplete "
                             + "until it is rebuilt.");

                callsignListVersion = version;
                callsignIndex = index;
                return ok;
            }
            catch
            {
                return false;
            }
        }

        // The first word of a line, upper case, without making a new string unless it has to.
        // Returns null for a line with nothing on it.
        private static string FirstToken(string line)
        {
            if (line == null) return null;

            int start = 0, end = line.Length;
            while (start < end && char.IsWhiteSpace(line[start])) start++;
            while (end > start && char.IsWhiteSpace(line[end - 1])) end--;
            if (start == end) return null;

            for (int i = start; i < end; i++)
            {
                char c = line[i];
                if (c == ' ' || c == '	' || c == ',') { end = i; break; }
            }
            if (start == end) return null;

            // Already the whole line, already upper case: hand back the string ReadLine made, rather
            // than a copy of it. This is every line of the callsign file, and it is where the 2.3
            // million objects went.
            bool whole = start == 0 && end == line.Length;
            bool upper = true;
            for (int i = start; i < end; i++)
                if (char.IsLower(line[i])) { upper = false; break; }

            if (whole && upper) return line;

            string token = line.Substring(start, end - start);
            return upper ? token : token.ToUpperInvariant();
        }

        // THE DETAILED DIARY OF THE CALLSIGN DOWNLOAD (callsign_sync_trace.log). Its tick in Options
        // ("Verbose callsign sync log") was removed 2026-12-09 - an operator is not a programmer (his
        // ruling). Set this to true in a build made to find a fault in the download.
        private static readonly bool CallsignSyncDetailedDiary = false;   // readonly, not const: no "unreachable code" warning

        private void FetchCallsignListUpdateInfoFireAndForget()
        {
            // Log immediately at startup
            try
            {
                string logDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "HolyLogger",
                    "Logs");
                Directory.CreateDirectory(logDir);
                string logPath = Path.Combine(logDir, "callsign_update.log");
                File.WriteAllText(logPath, "Update process started at " + DateTime.Now.ToString() + "\n");
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // Run async work on background thread
            Task.Run(async () =>
            {
                // DECLARED OUT HERE so the pages that DID arrive are written even when a later one
                // never does. A run that dies halfway - the network goes, the server answers badly -
                // still holds good, whole batches, and each carries its own version, so writing them
                // is honest: the file records the last version actually merged and the next run asks
                // from there. Letting them go meant asking for the same pages again tomorrow.
                PendingCallsignUpdate pending = null;

                try
                {
                    string logDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "HolyLogger",
                        "Logs");
                    Directory.CreateDirectory(logDir);
                    string logPath = Path.Combine(logDir, "callsign_update.log");
                    string traceLogPath = Path.Combine(logDir, "callsign_sync_trace.log");
                    bool verboseSyncTrace = CallsignSyncDetailedDiary;

                    // Keep trace log bounded by rolling it when it gets too large.
                    try
                    {
                        if (verboseSyncTrace && File.Exists(traceLogPath))
                        {
                            var traceInfo = new FileInfo(traceLogPath);
                            if (traceInfo.Length > (10 * 1024 * 1024))
                            {
                                string rolledPath = Path.Combine(
                                    logDir,
                                    "callsign_sync_trace_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".log");
                                File.Move(traceLogPath, rolledPath);
                            }
                        }
                    }
                    catch (System.Exception swallowed) { Log.Swallow(swallowed); }

                    Action<string> appendTrace = message =>
                    {
                        if (!verboseSyncTrace)
                            return;

                        try
                        {
                            File.AppendAllText(traceLogPath, message + "\n");
                        }
                        catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                    };

                    appendTrace("============================================================");
                    appendTrace("SYNC START " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                    appendTrace("Initial local version: " + callsignListVersion.ToString(CultureInfo.InvariantCulture));

                    using (var client = new HttpClient())
                    {
                        client.Timeout = TimeSpan.FromSeconds(20);
                        const int maxBatches = 1000;
                        int batchNumber = 0;
                        bool hasMore;

                        // ONE of these for the whole run. Every page adds to it; nothing touches the
                        // file until the last page is in.
                        pending = new PendingCallsignUpdate { Version = callsignListVersion };

                        do
                        {
                            int requestVersion = callsignListVersion;
                            File.AppendAllText(logPath, "Building URL with version: " + requestVersion.ToString(CultureInfo.InvariantCulture) + "\n");

                            string url = "https://tools.iarc.org/holyland/server/getcallsign.php?version="
                                + requestVersion.ToString(CultureInfo.InvariantCulture);

                            appendTrace("---- BATCH " + (batchNumber + 1).ToString(CultureInfo.InvariantCulture) + " ----");
                            appendTrace("Request time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                            appendTrace("Local version before request: " + requestVersion.ToString(CultureInfo.InvariantCulture));
                            appendTrace("Request URL: " + url);

                            File.AppendAllText(logPath, "URL: " + url + "\n");
                            File.AppendAllText(logPath, "Making HTTP request...\n");

                            string serverReply = await client.GetStringAsync(url);
                            File.AppendAllText(logPath, "Server reply received: " + serverReply.Substring(0, Math.Min(200, serverReply.Length)) + "...\n");

                            appendTrace("Raw server reply:");
                            appendTrace(serverReply);

                            var response = Newtonsoft.Json.Linq.JObject.Parse(serverReply);
                            bool success = response["success"] != null && response["success"].ToObject<bool>();
                            hasMore = response["hasMore"] != null && response["hasMore"].ToObject<bool>();
                            int latestVersion = response["latestVersion"] != null
                                ? response["latestVersion"].ToObject<int>()
                                : -1;
                            int itemCount = response["count"] != null
                                ? response["count"].ToObject<int>()
                                : ((response["data"] as Newtonsoft.Json.Linq.JArray)?.Count ?? 0);

                            int addRequests = 0;
                            int removeRequests = 0;
                            var responseData = response["data"] as Newtonsoft.Json.Linq.JArray;
                            if (responseData != null)
                            {
                                foreach (var row in responseData)
                                {
                                    int active = row["active"] != null ? row["active"].ToObject<int>() : 0;
                                    if (active == 1)
                                        addRequests++;
                                    else if (active == -1)
                                        removeRequests++;
                                }
                            }

                            appendTrace(
                                "Parsed reply: success=" + success.ToString(CultureInfo.InvariantCulture)
                                + ", hasMore=" + hasMore.ToString(CultureInfo.InvariantCulture)
                                + ", latestVersion=" + latestVersion.ToString(CultureInfo.InvariantCulture)
                                + ", count=" + itemCount.ToString(CultureInfo.InvariantCulture));
                            appendTrace(
                                "Batch delta requests: adds=" + addRequests.ToString(CultureInfo.InvariantCulture)
                                + ", removes=" + removeRequests.ToString(CultureInfo.InvariantCulture)
                                + ", net=" + (addRequests - removeRequests).ToString(CultureInfo.InvariantCulture));

                            string updateResult = ApplyCallsignListUpdate(serverReply, pending);
                            File.AppendAllText(logPath, "Update result: " + updateResult + "\n");
                            appendTrace("Apply result: " + updateResult);
                            appendTrace("Local version after apply: " + callsignListVersion.ToString(CultureInfo.InvariantCulture));

                            if (updateResult.StartsWith("ERROR:", StringComparison.Ordinal))
                            {
                                appendTrace("Stopping sync because apply returned an error.");
                                break;
                            }

                            batchNumber++;

                            // Prevent infinite loops if the server reports hasMore without version progress.
                            if (hasMore && callsignListVersion <= requestVersion)
                            {
                                File.AppendAllText(logPath, "ERROR: hasMore=true but version did not advance. Stopping to avoid loop.\n");
                                appendTrace("Stopping sync because hasMore=true but version did not advance.");
                                break;
                            }

                            if (batchNumber >= maxBatches)
                            {
                                File.AppendAllText(logPath, "ERROR: Reached max batches (" + maxBatches.ToString(CultureInfo.InvariantCulture) + "). Stopping.\n");
                                appendTrace("Stopping sync because max batch limit was reached: " + maxBatches.ToString(CultureInfo.InvariantCulture));
                                break;
                            }

                            appendTrace("Will request next batch: " + hasMore.ToString(CultureInfo.InvariantCulture));
                        } while (hasMore);

                        File.AppendAllText(logPath, "Update process finished after " + batchNumber.ToString(CultureInfo.InvariantCulture) + " batch(es).\n");
                        appendTrace("SYNC END " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                        appendTrace("Final local version: " + callsignListVersion.ToString(CultureInfo.InvariantCulture));
                        appendTrace("Batches completed: " + batchNumber.ToString(CultureInfo.InvariantCulture));

                        // Keep startup UI quiet: no popup and no status bar updates.
                    }
                }
                catch (Exception ex)
                {
                    string msg = "Callsign update request failed: " + ex.Message;

                    string logDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "HolyLogger",
                        "Logs");
                    string logPath = Path.Combine(logDir, "callsign_update.log");
                    try
                    {
                        Directory.CreateDirectory(logDir);
                        File.AppendAllText(logPath, "ERROR: " + msg + "\n");

                        if (CallsignSyncDetailedDiary)
                        {
                            string traceLogPath = Path.Combine(logDir, "callsign_sync_trace.log");
                            File.AppendAllText(
                                traceLogPath,
                                "SYNC ERROR " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                                + " - " + msg + "\n");
                        }
                    }
                    catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                    
                    // No popup on failure; error is kept in status and log.
                }

                // AND NOW THE FILE. This call was missing altogether: every start of the program asked
                // the server what had changed, collected the answer into `pending` - and then let it
                // go out of scope. Nothing was ever written, so nothing the server has sent since the
                // installer was built had ever reached the list the suggestions come from. The whole
                // update path ran, logged every page, and changed nothing.
                //
                // It stays on this background thread: it reads and writes an 11 MB file and rebuilds
                // the index, which is not work to hand to the window.
                try
                {
                    if (pending != null && pending.Any)
                    {
                        string result = CommitCallsignListUpdate(pending);

                        string commitLogDir = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "HolyLogger",
                            "Logs");
                        Directory.CreateDirectory(commitLogDir);
                        File.AppendAllText(Path.Combine(commitLogDir, "callsign_update.log"),
                                           "Commit: " + result + "\n");
                    }
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }

                // AND THEN THE SECOND QUESTION: not "what has changed", but "how many should there
                // be". Asked after the deltas are in, so a list that is merely out of date is put
                // right by the cheap conversation and never provokes the expensive one.
                try
                {
                    string reconcileLogDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "HolyLogger",
                        "Logs");
                    Directory.CreateDirectory(reconcileLogDir);
                    await ReconcileCallsignListWithServer(Path.Combine(reconcileLogDir, "callsign_update.log"));
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            });
        }

        // ---- IS THE LIST STILL WHOLE? -------------------------------------------------------------
        //
        // THE HOLE THIS FILLS. The update the program has always done is a DELTA: it asks the server
        // "what has changed since version N" and merges the answer. That can only ever add what is
        // new. It cannot notice that the file is SHORT, because nothing in that conversation says how
        // many callsigns there are supposed to be - and on 1 August 2026 the file lost 921,961 of its
        // 1.5 million and no part of the program was able to tell. It had to be put back by hand from
        // the repository.
        //
        // So, once the delta run is over, the program asks a second question - HOW MANY SHOULD THERE
        // BE - and, only if the answer is more than it is holding, fetches the whole list and starts
        // again from that.
        //
        // WHAT THE SERVER HAS TO OFFER for any of this to happen:
        //
        //   1. getcallsigncount.php  ->  {"success":true,"total":1510342,"latestVersion":102}
        //      Cheap: it is asked at every start. `total` is how many callsigns the server's full
        //      list holds. Anything else in the reply is ignored.
        //
        //   2. getcallsignlist.php   ->  text/plain, the WHOLE list: one callsign per line, upper
        //      case, sorted, no duplicates, first line the version number - the same shape as the
        //      file the installer ships, because it replaces exactly that file.
        //
        // Neither is required. If the server does not answer them, or answers something else, this
        // writes a line in the log and the program goes on behaving exactly as it does today - so the
        // client end can be finished now and the server can catch up whenever it likes.
        //
        // NOTHING IS HELD IN MEMORY. The list is 11 MB and this is a 32-bit program that has already
        // been brought down by holding one big thing at once (see CallsignIndex): the download goes
        // straight to a temporary file, counted and checked for order as it is written, and only then
        // takes the place of the real one. A list that arrives short, out of order, or plainly wrong
        // is thrown away and the file on disk is not touched.
        private const string CallsignCountUrl = "https://tools.iarc.org/holyland/server/getcallsigncount.php";
        private const string CallsignFullListUrl = "https://tools.iarc.org/holyland/server/getcallsignlist.php";

        private async Task ReconcileCallsignListWithServer(string logPath)
        {
            Action<string> note = message =>
            {
                try { if (logPath != null) File.AppendAllText(logPath, message + "\n"); }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            };

            string callsignFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                                                   "Data" + Path.DirectorySeparatorChar + "callsigns_merged_big.txt");
            if (!File.Exists(callsignFilePath))
            {
                note("Reconcile: there is no callsign file to check.");
                return;
            }

            int serverTotal;
            using (var client = new HttpClient())
            {
                client.Timeout = TimeSpan.FromSeconds(20);
                try
                {
                    string reply = await client.GetStringAsync(CallsignCountUrl);
                    var json = Newtonsoft.Json.Linq.JObject.Parse(reply);
                    bool ok = json["success"] != null && json["success"].ToObject<bool>();
                    serverTotal = ok && json["total"] != null ? json["total"].ToObject<int>() : -1;
                }
                catch (Exception ex)
                {
                    // The endpoint is not there yet, or the network is not. Either way there is
                    // nothing to compare against, and so nothing to do.
                    note("Reconcile: the server could not say how many callsigns there are (" + ex.Message + ").");
                    return;
                }
            }

            if (serverTotal <= 1000)
            {
                note("Reconcile: the server answered " + serverTotal.ToString(CultureInfo.InvariantCulture)
                     + " - that is not a whole list, so nothing was done.");
                return;
            }

            int localTotal = CountCallsignsInFile(callsignFilePath);
            note("Reconcile: " + localTotal.ToString("N0") + " callsigns here, "
                 + serverTotal.ToString("N0") + " at the server.");

            // AHEAD IS NOT SHORT. A file holding more than the server does is not a fault to repair -
            // it is a station that has worked callsigns the server was never told about, and those are
            // not to be thrown away.
            if (localTotal < 0 || localTotal >= serverTotal)
            {
                note("Reconcile: the list is whole. Nothing was fetched.");
                return;
            }

            note("Reconcile: the list is short by " + (serverTotal - localTotal).ToString("N0")
                 + ". Fetching the whole list.");

            string tempPath = callsignFilePath + ".new";
            int written = 0;
            int version = callsignListVersion;
            bool sorted = true;

            try
            {
                using (var client = new HttpClient())
                {
                    // 11 MB over whatever line the operator has. Nothing is waiting on it - this runs
                    // on the background thread the update runs on - so it is given room.
                    client.Timeout = TimeSpan.FromMinutes(5);

                    using (var response = await client.GetAsync(CallsignFullListUrl, HttpCompletionOption.ResponseHeadersRead))
                    {
                        response.EnsureSuccessStatusCode();

                        using (var stream = await response.Content.ReadAsStreamAsync())
                        using (var reader = new StreamReader(stream))
                        using (var writer = new StreamWriter(tempPath, false))
                        {
                            string line;
                            string previous = null;
                            bool firstLine = true;

                            while ((line = reader.ReadLine()) != null)
                            {
                                if (firstLine)
                                {
                                    firstLine = false;
                                    int parsed;
                                    if (int.TryParse(line.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                                    {
                                        version = parsed;
                                        writer.WriteLine(parsed.ToString(CultureInfo.InvariantCulture));
                                        continue;
                                    }

                                    // No version line: keep the version we already have, and let this
                                    // first line fall through to be read as a callsign like any other.
                                    writer.WriteLine(version.ToString(CultureInfo.InvariantCulture));
                                }

                                string call = FirstToken(line);
                                if (call == null || call.Length == 0 || call.Length > 15) continue;
                                if (call[0] == '#' || call[0] == ';') continue;

                                // ORDER IS THE WHOLE POINT of this file: the index binary-searches it,
                                // and an unsorted file makes the suggestions answer nonsense. Checked
                                // as it goes past, which costs one comparison and no memory at all.
                                if (previous != null && string.CompareOrdinal(call, previous) <= 0) sorted = false;
                                previous = call;

                                writer.WriteLine(call);
                                written++;
                            }
                        }
                    }
                }

                // EVERY REASON TO THROW IT AWAY, found before anything on disk is touched. The rule is
                // the one the delta merge follows: the list is never allowed to shrink by itself.
                string refuse = null;
                if (!sorted) refuse = "the list did not arrive in order";
                else if (written < localTotal) refuse = "it holds " + written.ToString("N0")
                                                        + ", fewer than the " + localTotal.ToString("N0") + " already here";
                else if (written < serverTotal) refuse = "it holds " + written.ToString("N0")
                                                        + ", fewer than the " + serverTotal.ToString("N0") + " the server promised";

                if (refuse != null)
                {
                    note("Reconcile: NOT USED - " + refuse + ". The file on disk is untouched.");
                    Log.Warn("Callsign list: the whole list was fetched and refused - " + refuse + ".");
                    try { File.Delete(tempPath); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                    return;
                }

                // In place of the real one, and the project's own copy with it on a dev run - the same
                // two files the delta merge keeps in step.
                File.Copy(tempPath, callsignFilePath, true);
                File.Delete(tempPath);

                string projectDataFilePath = Path.GetFullPath(Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory,
                    ".." + Path.DirectorySeparatorChar + ".." + Path.DirectorySeparatorChar + ".." +
                    Path.DirectorySeparatorChar + "Data" + Path.DirectorySeparatorChar + "callsigns_merged_big.txt"));
                if (!string.Equals(callsignFilePath, projectDataFilePath, StringComparison.OrdinalIgnoreCase)
                    && File.Exists(projectDataFilePath))
                {
                    try { File.Copy(callsignFilePath, projectDataFilePath, true); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }

                callsignListVersion = version;
                LoadCallsignIndex();

                note("Reconcile: the whole list was fetched and put in place - " + written.ToString("N0")
                     + " callsigns at version " + version.ToString(CultureInfo.InvariantCulture) + ".");
                Log.Warn("Callsign list: refilled from the server - was " + localTotal.ToString("N0")
                         + ", now " + written.ToString("N0") + " callsigns at version "
                         + version.ToString(CultureInfo.InvariantCulture) + ".");
            }
            catch (Exception ex)
            {
                note("Reconcile: fetching the whole list failed (" + ex.Message + "). The file on disk is untouched.");
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // How many callsigns the file actually holds, counted by walking it. The first line is the
        // version and not a callsign, and blank or commented lines are not callsigns either - read the
        // same way the merge reads them, so that the two numbers can be compared at all.
        private static int CountCallsignsInFile(string path)
        {
            int n = 0;
            try
            {
                using (var reader = new StreamReader(path))
                {
                    string line;
                    bool firstLine = true;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (firstLine) { firstLine = false; continue; }
                        string token = FirstToken(line);
                        if (token == null || token.Length == 0) continue;
                        if (token[0] == '#' || token[0] == ';') continue;
                        if (token.Length <= 15) n++;
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return -1; }
            return n;
        }

        // WHAT A WHOLE RUN OF BATCHES ADDS UP TO.
        //
        // The update used to be applied batch by batch, and applying ONE batch meant: read all 588,120
        // lines of the file, build a set of them, copy that to a list, sort it, copy it again with the
        // version line on top, write the file TWICE, and rebuild the whole in-memory index. Five copies
        // of 588,000 strings and two 4.3 MB writes - for a batch that might carry twenty new callsigns.
        // Then the next batch did the same again.
        //
        // That is what froze the window for seven seconds a few seconds after it opened: forty-eight
        // garbage collections, four of them full, and a full collection stops every thread there is.
        //
        // The batches are collected here instead - only the callsigns to add and to take away - and the
        // file is read, merged, sorted, written and re-indexed ONCE, when they are all in.
        private sealed class PendingCallsignUpdate
        {
            public readonly HashSet<string> Add = new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<string> Remove = new HashSet<string>(StringComparer.Ordinal);
            public int Version;
            public int Batches;
            public bool Any { get { return Add.Count > 0 || Remove.Count > 0; } }
        }

        private string ApplyCallsignListUpdate(string jsonResponse, PendingCallsignUpdate pending)
        {
            try
            {
                var response = Newtonsoft.Json.Linq.JObject.Parse(jsonResponse);
                if (response == null || response["success"] == null || !response["success"].ToObject<bool>())
                    return "ERROR: Invalid server response or success field";

                var dataArray = response["data"] as Newtonsoft.Json.Linq.JArray;
                if (dataArray == null)
                    return "ERROR: Invalid data array in response";

                int newVersion = callsignListVersion;
                bool hasLatestVersion = false;
                if (response["latestVersion"] != null)
                {
                    int parsedLatestVersion;
                    if (int.TryParse(response["latestVersion"].ToString(), NumberStyles.Integer,
                                     CultureInfo.InvariantCulture, out parsedLatestVersion))
                    {
                        newVersion = parsedLatestVersion;
                        hasLatestVersion = true;
                    }
                }

                int lastItemVersion = 0;
                int added = 0, removed = 0;

                foreach (var item in dataArray)
                {
                    string callsign = (item["callsign"] == null ? "" : item["callsign"].ToString()).ToUpperInvariant();
                    int active = item["active"] != null ? item["active"].ToObject<int>() : 0;
                    int version = item["version"] != null ? item["version"].ToObject<int>() : 0;

                    if (callsign.Length > 0 && callsign.Length <= 15)
                    {
                        // A callsign named again later in the run overrides what an earlier page said
                        // about it, so it leaves the other set as it joins this one.
                        if (active == 1) { pending.Add.Add(callsign); pending.Remove.Remove(callsign); added++; }
                        else if (active == -1) { pending.Remove.Add(callsign); pending.Add.Remove(callsign); removed++; }
                    }

                    lastItemVersion = version;
                }

                if (!hasLatestVersion && lastItemVersion > 0) newVersion = lastItemVersion;

                callsignListVersion = newVersion;
                pending.Version = newVersion;
                pending.Batches++;

                // NOTHING IS READ OR WRITTEN HERE. The file and the index are done once, when every
                // page is in - see CommitCallsignListUpdate.
                return "OK: +" + added.ToString(CultureInfo.InvariantCulture)
                       + " -" + removed.ToString(CultureInfo.InvariantCulture)
                       + ", version " + newVersion.ToString(CultureInfo.InvariantCulture);
            }
            catch (Exception ex)
            {
                return "ERROR: " + ex.Message;
            }
        }

        // ONCE, WHEN EVERY PAGE IS IN: read the file, merge, sort, write, re-index.
        //
        // And not at all when there is nothing to do. The old code did the whole job even for an empty
        // answer - "count":0, "hasMore":false - so every start of the program rewrote 4.3 MB twice and
        // rebuilt 588,000 callsigns to change nothing whatever. That is why the file's timestamp moved
        // every time the program ran.
        private string CommitCallsignListUpdate(PendingCallsignUpdate pending)
        {
            if (pending == null || !pending.Any) return "OK: nothing new, nothing written";

            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();

                string callsignFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                                                       "Data" + Path.DirectorySeparatorChar + "callsigns_merged_big.txt");
                if (!File.Exists(callsignFilePath))
                    return "ERROR: Callsign file not found at " + callsignFilePath;

                // In dev runs (bin/x86/Debug or Release), also keep the project's own copy in step.
                string projectDataFilePath = Path.GetFullPath(Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory,
                    ".." + Path.DirectorySeparatorChar + ".." + Path.DirectorySeparatorChar + ".." +
                    Path.DirectorySeparatorChar + "Data" + Path.DirectorySeparatorChar + "callsigns_merged_big.txt"));

                // Read line by line rather than ReadAllLines: the same result without holding an array
                // of 588,120 strings on top of the set they go into.
                var callsignSet = new HashSet<string>(650000, StringComparer.Ordinal);
                bool firstLine = true;
                using (var reader = new StreamReader(callsignFilePath))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (firstLine) { firstLine = false; continue; }   // the version
                        string token = FirstToken(line);
                        if (token == null || token.Length == 0) continue;
                        if (token[0] == '#' || token[0] == ';') continue;
                        if (token.Length <= 15) callsignSet.Add(token);
                    }
                }

                // WHAT THE FILE HELD BEFORE THE CHANGES. Counted from the set, not from the lines, so a
                // repeated line in the file is not mistaken for a callsign lost in the merge.
                int wasHolding = callsignSet.Count;

                foreach (string call in pending.Add) callsignSet.Add(call);
                foreach (string call in pending.Remove) callsignSet.Remove(call);

                var sortedCallsigns = new List<string>(callsignSet);
                sortedCallsigns.Sort(StringComparer.Ordinal);

                // THE LIST IS NEVER ALLOWED TO SHRINK BY ITSELF.
                //
                // This has already happened once: the file lost 921,961 of its 1.5 million callsigns on
                // 1 August 2026 and had to be restored by hand from the repository. Nothing noticed at
                // the time, and nothing could have - the server is only ever asked "what changed since
                // version N", never "how many should there be", so a short file stays short for ever and
                // the missing callsigns are never asked for again.
                //
                // The rule is exact, not a guess at a sensible margin. The only callsigns allowed to
                // leave are the ones the server asked to remove; anything beyond that is a fault in the
                // reading, the merge or the file itself, and the safe answer is to write NOTHING and
                // keep what we have. A file that is still whole can be updated tomorrow. One that has
                // been overwritten with half of itself cannot be got back.
                int lost = wasHolding - sortedCallsigns.Count;
                if (lost > pending.Remove.Count || sortedCallsigns.Count < 1000)
                {
                    Log.Warn("CALLSIGN LIST NOT WRITTEN - it would have SHRUNK. The file held "
                             + wasHolding.ToString("N0") + " callsigns, the merge produced "
                             + sortedCallsigns.Count.ToString("N0") + ", and the server asked to remove only "
                             + pending.Remove.Count.ToString(CultureInfo.InvariantCulture)
                             + ". Nothing was written; the file on disk is untouched and still holds "
                             + wasHolding.ToString("N0") + ".");
                    return "ERROR: refused to write - the list would have lost "
                           + lost.ToString("N0") + " callsigns";
                }

                // Written straight out, a line at a time - not built into one more list first.
                using (var writer = new StreamWriter(callsignFilePath, false))
                {
                    writer.WriteLine(pending.Version.ToString(CultureInfo.InvariantCulture));
                    for (int i = 0; i < sortedCallsigns.Count; i++) writer.WriteLine(sortedCallsigns[i]);
                }

                // Copied, not written again: the same bytes, at a fraction of the cost.
                if (!string.Equals(callsignFilePath, projectDataFilePath, StringComparison.OrdinalIgnoreCase)
                    && File.Exists(projectDataFilePath))
                {
                    try { File.Copy(callsignFilePath, projectDataFilePath, true); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }

                callsignListVersion = pending.Version;
                LoadCallsignIndex();
                sw.Stop();

                Log.Warn("Callsign list: " + pending.Batches.ToString(CultureInfo.InvariantCulture)
                         + " page(s) from the server, +" + pending.Add.Count.ToString(CultureInfo.InvariantCulture)
                         + " -" + pending.Remove.Count.ToString(CultureInfo.InvariantCulture)
                         + " -> " + sortedCallsigns.Count.ToString("N0") + " callsigns at version "
                         + pending.Version.ToString(CultureInfo.InvariantCulture)
                         + ". Written and re-indexed ONCE, in " + sw.ElapsedMilliseconds + " ms.");

                return "OK: written once, " + sortedCallsigns.Count.ToString(CultureInfo.InvariantCulture)
                       + " callsigns";
            }
            catch (Exception ex)
            {
                return "ERROR: " + ex.Message;
            }
        }

        private bool LoadCallsignIndexFromSqlite(string sqlitePath)
        {
            try
            {
                var set = new HashSet<string>(StringComparer.Ordinal);
                using (var con = new SQLiteConnection(@"Data Source = " + sqlitePath + @";Version=3"))
                {
                    con.Open();
                    using (var cmd = new SQLiteCommand("SELECT callsign FROM callsigns ORDER BY callsign", con))
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            string call = reader["callsign"].ToString().Trim().ToUpperInvariant();
                            if (string.IsNullOrWhiteSpace(call) || call.Length > 15) continue;
                            set.Add(call);
                        }
                    }
                }

                var packed = new CallsignIndex();
                bool ok = packed.LoadFromStrings(set);
                callsignIndex = packed;
                return ok;
            }
            catch
            {
                return false;
            }
        }
    }
}
