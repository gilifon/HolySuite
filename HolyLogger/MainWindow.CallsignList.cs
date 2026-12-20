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
        // Everything here that is written lies in the operator's own folder - see CallsignAddedList.
        private static string CallsignDataFile(string name)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                "4Z1KD", "HolyLogger", name);
        }

        // A QSO WENT INTO THE LOG: if nobody's list has this callsign, everybody's gets it (his wish,
        // 2026-12-19). It used to happen when QRZ knew what was being typed, worked or not - so a call
        // QRZ did not know never went, and the word WHY did.
        // What does not look like a callsign at all is left out; a stroke (/P, 4X/) is taken off first.
        private void AddLoggedCallsignToList(string dxCall)
        {
            try
            {
                string call = (Services.getBareCallsign(dxCall ?? string.Empty) ?? string.Empty).Trim().ToUpperInvariant();
                if (call.Length < 3 || call.Length > 15) return;
                if (!CallsignIdentity.HasOnlyCallsignCharacters(call) || !CallsignIdentity.HasCallsignShape(call)) return;
                AddNewCallsignIfMissing(call);
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void AddNewCallsignIfMissing(string bareCallsign)
        {
            if (string.IsNullOrWhiteSpace(bareCallsign)) return;
            string call = bareCallsign.Trim().ToUpperInvariant();

            // The big list is still being read: nobody can say yet whether this one is new. It is asked
            // again when the list has landed.
            if (_callsignsAddedWhileIndexLoaded != null)
            {
                _callsignsAddedWhileIndexLoaded.Add(call);
                return;
            }

            // If the callsign is already known from the big index, it is not "new".
            if (callsignIndex.BinarySearch(call) >= 0)
                return;

            // Add truly new callsigns to the in-memory dropdown index. They are kept beside the packed
            // block rather than in it - one new callsign must not rewrite a four-megabyte array.
            callsignIndex.Add(call);

            try { _pendingCallsigns.Add(call); }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            _callsignUploader?.TrySendFireAndForget();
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
                    callsignIndex = loaded;

                    // Worked earlier and still waiting for the server: known here all the same.
                    try { foreach (string call in _pendingCallsigns.All()) loaded.Add(call); }
                    catch (System.Exception swallowed) { Log.Swallow(swallowed); }

                    // Worked while the big list was still being read.
                    if (addedMeanwhile != null)
                        foreach (string call in addedMeanwhile) AddNewCallsignIfMissing(call);

                    Log.Warn("STARTUP  callsign index: " + loaded.Count.ToString("N0")
                             + " callsigns, read in " + sw.ElapsedMilliseconds + " ms, off the startup path");

                    // Only now is it known which change was the last one this list has. Asked before
                    // the list was read, the server was asked from number 0 at every start and sent
                    // every callsign ever added, two at a time.
                    FetchCallsignListUpdateInfoFireAndForget();
                    _callsignUploader.TrySendFireAndForget();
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

                // And what the server has sent since this list was made.
                var added = new CallsignAddedList(CallsignDataFile("callsigns_added.txt"), version);
                foreach (string call in added.Added) index.Add(call);
                foreach (string call in added.Removed) index.Remove(call);

                _callsignAddedList = added;
                callsignListVersion = added.Version;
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
                try
                {
                    if (pending != null)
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

            });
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

        // What the server has sent since the big list was made. Set when the list is read.
        private CallsignAddedList _callsignAddedList;

        // ONCE, WHEN EVERY PAGE IS IN: keep the changes in the operator's own file and show them in the
        // list. The big list itself is never written on a user's computer (see CallsignAddedList).
        private string CommitCallsignListUpdate(PendingCallsignUpdate pending)
        {
            CallsignAddedList list = _callsignAddedList;
            if (pending == null || list == null) return "OK: nothing to write";

            string result = "OK: nothing new, nothing written";
            if (pending.Any)
            {
                list.Apply(pending.Add, pending.Remove, pending.Version);
                list.Save();

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    foreach (string call in pending.Add) callsignIndex.Add(call);
                    foreach (string call in pending.Remove) callsignIndex.Remove(call);
                }));

                result = "OK: +" + pending.Add.Count.ToString(CultureInfo.InvariantCulture)
                       + " -" + pending.Remove.Count.ToString(CultureInfo.InvariantCulture)
                       + " at version " + list.Version.ToString(CultureInfo.InvariantCulture);
                Log.Warn("Callsign list: " + pending.Batches.ToString(CultureInfo.InvariantCulture)
                         + " page(s) from the server, " + result);
            }

            string project = UpdateProjectCallsignFile(list);
            return project == null ? result : result + " | project file: " + project;
        }

        // ON THE PROGRAMMER'S COMPUTER ONLY: the project's own big list, the one the next installer takes,
        // gets the same changes. Null = this is not a run from the project's bin folder, or it has them.
        private static string UpdateProjectCallsignFile(CallsignAddedList list)
        {
            try
            {
                string path = Path.GetFullPath(Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "Data", "callsigns_merged_big.txt"));
                if (!File.Exists(path)) return null;

                // Read line by line rather than ReadAllLines: the same result without holding an array
                // of every callsign on top of the set they go into.
                var callsignSet = new HashSet<string>(StringComparer.Ordinal);
                using (var reader = new StreamReader(path))
                {
                    int fileVersion;
                    if (!int.TryParse((reader.ReadLine() ?? "").Trim(), NumberStyles.Integer,
                                      CultureInfo.InvariantCulture, out fileVersion)) return "no version number";
                    if (fileVersion >= list.Version) return null;
                    if (fileVersion < list.BaseVersion) return "too old, build once more";   // a hole between them

                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        string token = FirstToken(line);
                        if (token == null || token.Length == 0) continue;
                        if (token[0] == '#' || token[0] == ';') continue;
                        if (token.Length <= 15) callsignSet.Add(token);
                    }
                }

                int wasHolding = callsignSet.Count;
                foreach (string call in list.Added) callsignSet.Add(call);
                foreach (string call in list.Removed) callsignSet.Remove(call);

                var sortedCallsigns = new List<string>(callsignSet);
                sortedCallsigns.Sort(StringComparer.Ordinal);

                // THE LIST IS NEVER ALLOWED TO SHRINK BY ITSELF.
                //
                // This has already happened once: the file lost 921,961 of its 1.5 million callsigns on
                // 1 August 2026 and had to be restored by hand from the repository. The only callsigns
                // allowed to leave are the ones the server asked to remove; anything beyond that is a
                // fault, and the safe answer is to write nothing.
                if (wasHolding - sortedCallsigns.Count > list.Removed.Count || sortedCallsigns.Count < 1000)
                {
                    Log.Warn("CALLSIGN LIST NOT WRITTEN - it would have SHRUNK from " + wasHolding.ToString("N0")
                             + " to " + sortedCallsigns.Count.ToString("N0") + ".");
                    return "refused to write, it would have shrunk";
                }

                using (var writer = new StreamWriter(path, false))
                {
                    writer.WriteLine(list.Version.ToString(CultureInfo.InvariantCulture));
                    for (int i = 0; i < sortedCallsigns.Count; i++) writer.WriteLine(sortedCallsigns[i]);
                }
                return sortedCallsigns.Count.ToString("N0") + " callsigns at version "
                       + list.Version.ToString(CultureInfo.InvariantCulture);
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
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
