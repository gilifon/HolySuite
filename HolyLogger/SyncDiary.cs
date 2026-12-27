using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HolyLogger
{
    // ── THE DIARY: WHAT CHANGED IN THE LOG ON THIS COMPUTER ──────────────────────────────────────────
    //
    // Step 2 of one log on several computers (2026-11-10). Each computer will keep its own copy of the
    // log and a diary of the changes made on it; the others read that diary and make the same changes,
    // and nobody ever writes anyone else's diary - which is what lets a plain shared folder (Google
    // Drive, later) carry it without two computers ever writing one file.
    //
    // The diary is kept in <data folder>\Sync\<this computer's id>.diary, and - once the operator has
    // signed in with Google (step 3, GoogleDrive below) - a copy of it goes up to his Google Drive after
    // every write.
    //
    // The changes come from sync_journal (DataAccess.EnsureSyncJournal), which triggers fill whatever
    // wrote the QSO. Every minute, and when the program closes, the notes are turned into lines and
    // forgotten. One line per changed QSO or log, a JSON object:
    //
    //   {"at":"...Z","what":"qso","op":"put","id":"<sync_id>","fields":{...the whole QSO...}}
    //   {"at":"...Z","what":"qso","op":"del","id":"<sync_id>"}
    //
    // "what" is "qso", "log", or (since 2026-11-20) "granted": the ARRL's granted DXCC countries of one
    // station callsign (DataAccess.EnsureArrlGrantedTable). An older HolyLogger skips a kind it does not
    // know.
    //
    // "put" carries the WHOLE row as it is now - not just what changed - so a reader only ever has to
    // take the latest line for a QSO, and reading one line twice does no harm. The local numbers that
    // mean nothing on another computer are replaced by sync ids: log_id becomes "log", source_qso_id
    // "source", copy_target_log_id "copy_target". Empty fields are left out.
    //
    // The diary is written before the notes are forgotten, so a crash between the two can only repeat
    // a line, never lose one.
    public static class SyncDiary
    {
        private static readonly object Gate = new object();
        private static Timer _timer;
        private static int _ticks;
        private static int _pulling;

        // CLOSING DOES NOT WAIT FOR THE SYNC WORK (2026-12-14): his close took 82 s - another computer's
        // 11,000 QSOs were being read, and every 2,000 of them held the locks the close needs. Now Stop
        // raises this first, and whatever holds a lock lets go at its next line. Nothing half-made is
        // kept (the database undoes the batch), and the next start goes on.
        private static volatile bool _stopping;
        internal static bool Stopping() { return _stopping; }
        private static void LeaveIfStopping() { if (_stopping) throw new OperationCanceledException("HolyLogger is closing; it goes on at the next start"); }

        // Every minute (the first time soon after start) this computer's changes go up and the other
        // computers' changes come down (step 4, Pull) - every five minutes until 2026-11-17, when he asked
        // why so slow: a read with nothing new is one folder listing, on this timer's thread, never the
        // window's. Whether a whole copy is due is still looked at every five minutes.
        public static void Start()
        {
            _stopping = false;
            _timer = new Timer(_ =>
            {
                // each named for the freeze lines while it runs (FreezeWatch in Log.cs)
                using (FreezeWatch.Job("Google Drive: writing + sending the diary (" + DiaryMegabytes() + " MB)")) FlushSafe();
                using (FreezeWatch.Job("Google Drive: sending this computer's logs")) DumpIfDueSafe();
                using (FreezeWatch.Job("Google Drive: reading the other computers' diaries")) PullSafe();
                // the profiles: their own files in their own folder, never in the diary (ProfileSync)
                using (FreezeWatch.Job("Google Drive: the profiles")) ProfileSync.TickSafe();
                if (_ticks++ % 5 == 0)
                    Task.Run(() =>   // its own thread: it can take minutes
                    {
                        using (FreezeWatch.Job("Google Drive: whole copy of the log")) SnapshotIfDueSafe();
                    });
            }, null, TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1));
        }

        // THE PROGRAM CLOSES AT ONCE, AND THE SENDING IS FINISHED BY A HIDDEN COPY (his wish, 2026-12-13). The
        // window used to wait here for up to ten seconds. While another computer still has an old version
        // the whole diary has to go up (77 MB in his case, 15 s), so it waited the ten seconds, gave up -
        // and the next close waited again for what was left over, so even opening and closing with nothing
        // changed was slow.
        //
        // Now the last changes are only written to the diary on the disk, and HolyLogger.exe is started
        // once more with FinishArg: no window, no database, it sends the diary and ends (App.xaml.cs,
        // RunHiddenSender). If that does not come off (no internet, the computer turned off), the diary
        // goes up at the next start, as always.
        public const string FinishArg = "--finish-sync";

        // Set when a new version is about to be installed: a hidden copy would hold HolyLogger.exe open and
        // the installer would complain. The new version sends the diary when it starts.
        public static bool NoHiddenSender;

        public static void Stop()
        {
            _stopping = true;
            try { _timer?.Dispose(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            _timer = null;
            // Windows is shutting down: a program started now would be killed. Ten seconds at most, here.
            if (App.IsWindowsSessionEnding) { FlushSafe(TimeSpan.FromSeconds(10)); return; }

            try { Flush(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            if (NoHiddenSender) return;
            try
            {
                if (!GoogleDrive.Registered || !GoogleDrive.SignedIn) return;
                string path = DiaryPath(), gen = DiaryGen();
                var diary = new FileInfo(path);
                // a profile saved as it closed (the "save the changes?" question) goes with it
                bool profiles = ProfileSync.HasUnsent();
                bool allSent = !diary.Exists || Volatile.Read(ref _sending) == 0 && _sentLength == diary.Length && _sentGen == gen;
                if (allSent && !profiles) return;
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe,
                           FinishArg + " \"" + path + "\" " + ComputerId() + " " + (gen.Length == 0 ? "0" : gen))
                       { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe) })) { }
            }
            catch (Exception ex) { Log.Warn("Google Drive: the diary will be sent at the next start - " + ex.Message); }
        }

        // THE HIDDEN COPY'S WHOLE JOB. Everything it needs is on its command line, so it never opens the
        // database: the operator may be starting HolyLogger again this very moment. It waits while the
        // HolyLogger that is closing (or one started since) is still sending, and gives up after five
        // minutes - what is left goes up at the next start.
        public static void FinishInHiddenCopy(string path, string computerId, string gen)
        {
            GoogleDrive.HiddenCopy = true;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            TimeSpan most = TimeSpan.FromMinutes(5);
            ProfileSync.SendInHiddenCopy();   // small, and first: a profile saved as HolyLogger closed
            if (!File.Exists(path)) return;
            bool mine = OneSender(TimeSpan.FromMinutes(1), () =>
            {
                if (SendDiary(path, computerId, gen, most - watch.Elapsed))
                    Log.Warn("Google Drive: the sending was finished after HolyLogger closed, in "
                             + watch.Elapsed.TotalSeconds.ToString("0.0") + " s.");
            });
            if (!mine) Log.Warn("Google Drive: after closing - HolyLogger is sending the diary itself.");
        }

        // ONE SENDER AT A TIME ON THIS COMPUTER: the program, or the hidden copy that finishes after it.
        // Also held while the diary is made short, which puts a new file in its place. false = somebody
        // else had it for longer than `wait`. `work` must stay on this thread (a Mutex belongs to one).
        internal static bool OneSender(TimeSpan wait, Action work, string name = "Local\\HolyLogger.SendingTheDiary")
        {
            using (var only = new Mutex(false, name))
            {
                bool got;
                try { got = only.WaitOne(wait); }
                catch (AbandonedMutexException) { got = true; }   // the other one ended in the middle: ours now
                if (!got) return false;
                try { work(); }
                finally { only.ReleaseMutex(); }
                return true;
            }
        }

        private static string DiaryMegabytes()
        {
            try
            {
                var f = new FileInfo(DiaryPath());
                return f.Exists ? (f.Length / (1024 * 1024)).ToString() : "0";
            }
            catch (Exception) { return "?"; }
        }

        private static int _sending;

        // The diary as it was when all that was due last reached Google Drive, so a close with nothing new
        // starts no hidden copy.
        private static long _sentLength = -1;
        private static string _sentGen;

        // uploadLimit given = Windows is shutting down: no making short then (it can take seconds).
        public static void FlushSafe(TimeSpan? uploadLimit = null)
        {
            try { Flush(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            // the timer comes every minute whether or not the last send has finished
            if (Interlocked.Exchange(ref _sending, 1) == 1) return;
            try
            {
                using (SyncWork.Begin(false))
                // Not ours = the hidden copy of the last close is still sending: the next minute will do.
                OneSender(TimeSpan.Zero, () =>
                {
                    if (!uploadLimit.HasValue)
                    {
                        try { lock (Gate) { LeaveIfStopping(); MakeDiaryShortIfDue(); } }
                        catch (Exception ex) { Log.Warn("Sync diary: could not be made short - " + ex.Message); }
                    }
                    SendDiary(DiaryPath(), ComputerId(), DiaryGen(), uploadLimit);
                });
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            finally { Interlocked.Exchange(ref _sending, 0); }
        }

        // Sends what Google Drive does not have yet. Only inside OneSender, and never touches the database
        // (the hidden copy has none). uploadLimit given = all of it must be over by then. true = Drive now
        // has all of the diary that is due.
        private static bool SendDiary(string path, string computerId, string gen, TimeSpan? uploadLimit)
        {
            try
            {
                // a slow line gets longer for a big diary: a minute plus a minute per 6 MB
                long bytes = 0;
                try { var f = new FileInfo(path); if (f.Exists) bytes = f.Length; } catch (Exception) { }
                TimeSpan limit = uploadLimit ?? TimeSpan.FromSeconds(60 + bytes / (100 * 1024));
                if (!GoogleDrive.Registered || !GoogleDrive.SignedIn) return false;
                GoogleDrive.TakeUploadsFromDisk();
                bool hurry = uploadLimit.HasValue;
                DateTime until = DateTime.UtcNow + (uploadLimit ?? TimeSpan.Zero);
                // IN PIECES (2026-12-08): only what changed goes up; the whole diary once, when it is
                // not in the folder at all (DiaryPieces)
                var files = GoogleDrive.ListFolder(hurry && uploadLimit.Value < TimeSpan.FromSeconds(60) ? uploadLimit.Value : TimeSpan.FromSeconds(60));
                ISyncDrive drive = hurry ? GoogleDrive.DriveUntil(until) : GoogleDrive.Drive;
                bool all = true;
                // in a hurry, the whole file gets only the time the pieces left
                Func<bool> sendWhole = () =>
                {
                    TimeSpan left = hurry ? until - DateTime.UtcNow : limit;
                    if (left <= TimeSpan.FromSeconds(1)) { all = false; Log.Warn("Google Drive: no time left to send the whole diary."); return false; }
                    return GoogleDrive.UploadDiary(path, gen, left);
                };
                if (DiaryPieces.Send(drive, files, path, computerId, gen, sendWhole))
                    ReportContact(null);
                if (all) { _sentLength = bytes; _sentGen = gen; }
                return all;
            }
            catch (Exception ex)
            {
                Log.Warn("Google Drive: the diary was not sent - " + ex.Message);
                ReportContact(ex.Message);
                return false;
            }
        }

        // WHAT THE CLOUD ON THE MAIN WINDOW SHOWS. Only a real answer from Google Drive counts: a diary
        // actually sent, or the folder actually read. LastProblem is the last failure, cleared by the
        // next success; StatusChanged tells the window to look again (sign-in and sign-out too).
        public static string LastProblem { get; private set; }
        public static DateTime? LastContactUtc { get; private set; }
        public static event Action StatusChanged;

        public static void ReportContact(string problem)
        {
            LastProblem = problem;
            if (problem == null) LastContactUtc = DateTime.UtcNow;
            try { StatusChanged?.Invoke(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        public static string Folder
        {
            get { return Path.Combine(DataAccess.GetInstance().DataFolder, "Sync"); }
        }

        // THIS COMPUTER'S NAME IN THE DIARIES: a random id, kept in the database together with the
        // Windows name of the computer that made it. A database restored or copied onto ANOTHER computer
        // brings the id along, and two computers writing one diary is the one thing that must not happen
        // - so a different Windows name means a different computer, and it gets an id of its own.
        public static string ComputerId()
        {
            var dal = DataAccess.GetInstance();
            string id = dal.GetDbState("sync_computer_id");
            string machine = dal.GetDbState("sync_computer_machine");
            if (string.IsNullOrEmpty(id) || !string.Equals(machine, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            {
                id = Guid.NewGuid().ToString();
                dal.SetDbState("sync_computer_id", id);
                dal.SetDbState("sync_computer_machine", Environment.MachineName);
            }
            return id;
        }

        public static string DiaryPath()
        {
            return Path.Combine(Folder, ComputerId() + ".diary");
        }

        // Turns every waiting note into diary lines. Returns how many lines were written.
        public static int Flush()
        {
            lock (Gate)
            {
                var dal = DataAccess.GetInstance();
                if (dal == null) return 0;
                return FlushInto(dal, DiaryPath(), ComputerId());
            }
        }

        // The diary writer itself, for one database and one diary file. Flush gives it this computer's;
        // the sync simulation (HolyLogger.Tests) gives it several computers' at once.
        internal static int FlushInto(DataAccess dal, string path, string computerId)
        {
            int written = 0;
            while (true)
            {
                List<DataAccess.SyncNote> notes = dal.ReadSyncJournal(2000);
                if (notes.Count == 0) break;

                // Only the last note for a row matters: the line carries the row as it is now.
                var last = new Dictionary<string, DataAccess.SyncNote>();
                foreach (var n in notes) last[n.Kind + "|" + n.RowId] = n;
                var ordered = last.Values.OrderBy(n => n.Seq).ToList();

                var sb = new StringBuilder();
                var times = new Dictionary<string, string>();
                written += MakeLines(dal, ordered, sb, times);
                if (sb.Length > 0) Append(path, computerId, sb.ToString());
                // when each row was changed here: the latest change wins when other diaries are read
                dal.NoteSyncTimes(times);
                dal.ForgetSyncJournal(notes[notes.Count - 1].Seq);
            }
            if (written > 0) Log.Warn("Sync diary: " + written + " line(s) written.");
            return written;
        }

        // The diary lines for these notes, into sb; times gets when each row was changed. Returns how many.
        private static int MakeLines(DataAccess dal, List<DataAccess.SyncNote> ordered, StringBuilder sb, Dictionary<string, string> times)
        {
            int written = 0;
            var qsoIds = ordered.Where(n => n.Kind == "qso" && n.Op == "put").Select(n => n.RowId).ToList();
            var logIds = ordered.Where(n => n.Kind == "log" && n.Op == "put").Select(n => n.RowId).ToList();
            var grantedIds = ordered.Where(n => n.Kind == "granted" && n.Op == "put").Select(n => n.RowId).ToList();
            var qsos = dal.ReadRowsForSync("qso", qsoIds);
            var logs = dal.ReadRowsForSync("logs", logIds);
            var granted = dal.ReadRowsForSync("arrl_granted", grantedIds);

            // the local numbers inside the rows, as sync ids
            var logRefs = new HashSet<long>();
            var qsoRefs = new HashSet<long>();
            foreach (var r in qsos.Values)
            {
                if (r.TryGetValue("log_id", out object l)) logRefs.Add(Convert.ToInt64(l));
                if (r.TryGetValue("source_qso_id", out object s)) qsoRefs.Add(Convert.ToInt64(s));
            }
            foreach (var r in logs.Values)
                if (r.TryGetValue("copy_target_log_id", out object c)) logRefs.Add(Convert.ToInt64(c));
            var logSync = dal.SyncIdsOf("logs", logRefs);
            var qsoSync = dal.SyncIdsOf("qso", qsoRefs);

            foreach (var n in ordered)
            {
                var line = new JObject
                {
                    ["at"] = n.AtUtc,
                    ["what"] = n.Kind,
                    ["op"] = n.Op,
                };
                string sid;
                if (n.Op == "del")
                {
                    if (string.IsNullOrEmpty(n.SyncId)) continue;   // never given an id: nothing to name
                    sid = n.SyncId;
                    line["id"] = sid;
                }
                else
                {
                    var rows = n.Kind == "qso" ? qsos : n.Kind == "log" ? logs : n.Kind == "granted" ? granted : null;
                    if (rows == null) continue;
                    if (!rows.TryGetValue(n.RowId, out var row)) continue;   // gone already; its del follows
                    if (!row.TryGetValue("sync_id", out object id)) continue;
                    sid = id.ToString();
                    line["id"] = sid;
                    line["fields"] = Fields(row, logSync, qsoSync);
                    // which fields this version knows (DataAccess.NewerFields); last, as LineOp and LineKey want the start
                    if (n.Kind == "qso") line["v"] = DataAccess.FieldsVersion;
                }
                sb.Append(line.ToString(Formatting.None)).Append('\n');
                times[sid] = n.AtUtc;
                written++;
            }
            return written;
        }

        private static JObject Fields(Dictionary<string, object> row, Dictionary<long, string> logSync, Dictionary<long, string> qsoSync)
        {
            var f = new JObject();
            foreach (var kv in row)
            {
                switch (kv.Key)
                {
                    case "Id":
                    case "sync_id":
                        break;
                    case "log_id":
                        if (logSync.TryGetValue(Convert.ToInt64(kv.Value), out string lg)) f["log"] = lg;
                        break;
                    case "copy_target_log_id":
                        if (logSync.TryGetValue(Convert.ToInt64(kv.Value), out string ct)) f["copy_target"] = ct;
                        break;
                    case "source_qso_id":
                        if (qsoSync.TryGetValue(Convert.ToInt64(kv.Value), out string src)) f["source"] = src;
                        break;
                    default:
                        f[kv.Key] = JToken.FromObject(kv.Value);
                        break;
                }
            }
            return f;
        }

        // ── STEP 4: READING THE OTHER COMPUTERS' DIARIES ─────────────────────────────────────────────
        //
        // Each other computer's diary in the Drive folder is read from where this computer stopped last
        // time (kept in db_state as sync_read_<file>), so only the new lines come down. Only whole lines
        // are used; a line still being written is read next time. The lines are made here by
        // DataAccess.ApplySyncLines (latest change wins, no echo), and only then is the place moved on -
        // if anything fails, the same lines are simply read again later, which does no harm.
        //
        // The network part runs outside Gate, so closing HolyLogger never waits for a download.
        public static void PullSafe()
        {
            if (Interlocked.Exchange(ref _pulling, 1) == 1) return;
            try
            {
                using (SyncWork.Begin(true))
                    if (Pull()) ReportContact(null);
            }
            // the window is going: nothing to show it
            catch (Exception ex) when (_stopping) { Log.Warn("Google Drive: reading the other computers stopped - " + ex.Message); }
            catch (Exception ex)
            {
                Log.Warn("Google Drive: other computers' changes were not read - " + ex.Message);
                ReportContact(ex.Message);
            }
            finally { Interlocked.Exchange(ref _pulling, 0); }
        }

        // ── EVERYTHING ONCE: THE LOGS A COMPUTER HAD BEFORE SYNC ─────────────────────────────────────
        //
        // 2026-11-17, a friend's laptop: it read his home computer's diary and threw away 598 QSOs,
        // because they named a log that existed at home from before sync - a diary holds only the
        // changes made since sync began, so that log was in no diary at all. His rule: every computer
        // reads every other one's logs and in the end all databases are the same, with no computer
        // chosen as "the main one".
        //
        // So once, when a computer is first signed in to a Google account, it sends ALL its logs and
        // QSOs, as diary lines, in a file of their own: <its id>.dump, gzipped (the diary itself stays
        // small, as it goes up whole every minute). Each line carries the last change known for its row,
        // or 1970 when it was never changed since sync began - so any real change made on any computer
        // is newer and wins. The other computers read that file once, before its diary, and join what
        // they already have (DataAccess.ApplySyncLines: same log name = one log, same QSO by the
        // duplicate rule = one QSO).
        //
        // sync_dumped = the Google account it was sent to (another account gets it again);
        // sync_times_set = this computer's own rows have their times noted, which must be so before
        // anything is joined with them; sync_dump_read_<file> = "done" once another's file was read.
        private static int _dumping;

        public static void DumpIfDueSafe()
        {
            if (Interlocked.Exchange(ref _dumping, 1) == 1) return;
            try { using (SyncWork.Begin(false)) DumpIfDue(); }
            catch (Exception ex) { Log.Warn("Google Drive: this computer's logs were not sent - " + ex.Message); }
            finally { Interlocked.Exchange(ref _dumping, 0); }
        }

        private static void DumpIfDue()
        {
            if (!GoogleDrive.Registered || !GoogleDrive.SignedIn) return;
            var dal = DataAccess.GetInstance();
            if (dal == null) return;
            string account = GoogleDrive.Email ?? "";
            if (_ticks % 10 == 0) GoogleDrive.ForgetFolderIfGone(TimeSpan.FromSeconds(60));
            if (dal.GetDbState("sync_dumped") == account)
            {
                // SENT ONCE - BUT IS IT STILL THERE? (2026-11-18, a friend's computers.) His "HolyLogger
                // Sync" folder was deleted to start afresh minutes after his main computer had sent this
                // file. The computer remembered "sent" and never sent it again, so his second computer
                // never got the main one's 1,071 QSOs. Now, at the first tick and every ten minutes, the
                // folder is looked at: this computer's file missing means it is sent again (the others
                // simply find what they already have), and a missing diary is sent again too.
                if (_ticks % 10 != 0) return;
                var files = GoogleDrive.ListFolder(TimeSpan.FromSeconds(60));
                string me = ComputerId();
                if (!files.Any(f => f.Name == me + ".diary") && File.Exists(DiaryPath()))
                {
                    Log.Warn("Google Drive: this computer's diary is no longer in the folder; it is sent again.");
                    GoogleDrive.ForgetDiaryUpload();
                    _sentLength = -1;
                    OneSender(TimeSpan.Zero, () =>
                    {
                        if (GoogleDrive.UploadDiary(DiaryPath(), DiaryGen(), TimeSpan.FromSeconds(60))) ReportContact(null);
                    });
                }
                if (files.Any(f => f.Name == me + ".dump")) return;
                Log.Warn("Google Drive: this computer's logs and QSOs are no longer in the folder; they are sent again.");
            }
            MakeDump(dal, account);
        }

        private static void MakeDump(DataAccess dal, string account)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Directory.CreateDirectory(Folder);
            string gz = Path.Combine(Folder, "dump.gz");
            int lines = 0;
            ThreadPriority was = Thread.CurrentThread.Priority;
            try
            {
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;   // the operator is working
                lock (Gate)   // no diary line between: every change after this is newer than these lines
                {
                    LeaveIfStopping();
                    Flush();
                    using (var fs = File.Create(gz))
                    using (var z = new GZipStream(fs, CompressionLevel.Optimal))
                    using (var w = new StreamWriter(z, new UTF8Encoding(false)))
                    {
                        // logs first: a QSO names its log. Then the ARRL's granted countries.
                        foreach (string table in new[] { "logs", "qso", "arrl_granted" })
                        {
                            long after = 0;
                            while (true)
                            {
                                LeaveIfStopping();
                                List<DataAccess.SyncNote> notes = dal.AllRowsAsNotes(table, after, 2000);
                                if (notes.Count == 0) break;
                                after = notes[notes.Count - 1].RowId;
                                var sb = new StringBuilder();
                                var times = new Dictionary<string, string>();
                                lines += MakeLines(dal, notes, sb, times);
                                w.Write(sb.ToString());
                                dal.NoteSyncTimes(times);
                            }
                        }
                    }
                    dal.SetDbState("sync_times_set", "1");
                }
                Thread.CurrentThread.Priority = was;

                long bytes = new FileInfo(gz).Length;
                GoogleDrive.UploadLarge(gz, ComputerId() + ".dump", "application/gzip", TimeSpan.FromHours(3),
                    new JObject { ["machine"] = Environment.MachineName });
                dal.SetDbState("sync_dumped", account);
                Log.Warn("Google Drive: all of this computer's logs and QSOs sent once (" + lines + " lines, "
                         + (bytes / 1048576.0).ToString("0.0") + " MB) in " + watch.Elapsed.TotalSeconds.ToString("0") + " s.");
            }
            finally
            {
                Thread.CurrentThread.Priority = was;
                try { File.Delete(gz); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // ── STEP 4: READING THE OTHER COMPUTERS' DIARIES ─────────────────────────────────────────────
        //
        // A whole copy from another computer is in Drive and this computer's log is EMPTY: the window
        // asks the operator (MainWindow.OfferDriveSnapshot) - a faster start than reading everything -
        // and nothing is read before he has answered.
        public static event Action CopyInDrive;

        internal static DataAccess.SyncLine ParseLine(string raw, string fileName, ref string machine, DataAccess dal)
        {
            // DateParseHandling.None: by default Newtonsoft turns any text that looks like a date into a
            // DateTime, and "at" came back as "11/11/2026 20:44:57" - which sorts before every real time,
            // so a newer edit was thrown away as older (2026-11-11, the first laptop test). Every value
            // is taken exactly as it was written.
            JObject j;
            try
            {
                using (var jr = new JsonTextReader(new StringReader(raw)) { DateParseHandling = DateParseHandling.None })
                    j = JObject.Load(jr);
            }
            catch (Exception) { Log.Warn("Sync: a line of " + fileName + " could not be read; skipped."); return null; }
            if (j["diary"] != null)   // the header: whose diary this is
            {
                machine = (string)j["machine"];
                dal.SetDbState("sync_machine_" + fileName, machine);
                return null;
            }
            int.TryParse(Convert.ToString((j["v"] as JValue)?.Value), out int v);
            var line = new DataAccess.SyncLine
            {
                Version = v,
                At = (string)j["at"], What = (string)j["what"], Op = (string)j["op"], Id = (string)j["id"], Raw = raw,
            };
            if (j["fields"] is JObject fo)
                line.Fields = fo.Properties().ToDictionary(p => p.Name, p => (p.Value as JValue)?.Value);
            return line;
        }

        // THE OPEN LOG ON THE SCREEN FOLLOWS WHAT CAME (2026-12-14). It was asked for only after EVERYTHING
        // had been read: for many minutes of a first sync the Log Manager had the right number and the main
        // window the old one - and when the line was cut on the way it was never asked for, as the next
        // minute found nothing new. Now: while it comes, once every half minute, and at the end however it ends.
        private static bool _openLogChanged;
        private static DateTime _openLogShownUtc;

        private static void OpenLogChanged()
        {
            _openLogChanged = true;
            if (DateTime.UtcNow - _openLogShownUtc >= TimeSpan.FromSeconds(30)) ShowOpenLog();
        }

        private static void ShowOpenLog()
        {
            if (!_openLogChanged || _stopping) return;
            _openLogChanged = false;
            _openLogShownUtc = DateTime.UtcNow;
            var app = System.Windows.Application.Current;
            app?.Dispatcher.BeginInvoke(new Action(() =>
            {
                try { (app.MainWindow as MainWindow)?.ReloadActiveLogQsos(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }));
        }

        // true = Google Drive was reached and read
        private static bool Pull()
        {
            _openLogShownUtc = DateTime.UtcNow;   // the first half minute: the end of a short read does it
            try { return PullNow(); }
            finally { ShowOpenLog(); }
        }

        private static bool PullNow()
        {
            if (!GoogleDrive.Registered || !GoogleDrive.SignedIn) return false;
            var dal = DataAccess.GetInstance();
            if (dal == null) return false;
            // this computer's own rows must have their times before anything is joined with them
            if (dal.GetDbState("sync_times_set") != "1") return false;
            string mine = ComputerId() + ".diary";

            List<GoogleDrive.DriveFile> files = GoogleDrive.ListFolder(TimeSpan.FromSeconds(60));
            if (dal.CountAllQsos() == 0 && NewestOtherSnapshot(files) != null)
            {
                try { CopyInDrive?.Invoke(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                return true;
            }

            // the other computers' "everything once" files first, then their diaries
            foreach (var file in files)
            {
                if (!file.Name.EndsWith(".dump", StringComparison.OrdinalIgnoreCase) || file.Name == ComputerId() + ".dump") continue;
                if (dal.GetDbState("sync_dump_read_" + file.Name) == "done") continue;
                ReadDump(dal, file, mine);
            }

            // each other computer's diary - whole, or in pieces (DiaryPieces) - read on from where this one stopped
            string part = Path.Combine(Folder, "read.diary.part");
            foreach (DiaryPieces.Source src in DiaryPieces.Sources(files, ComputerId()))
                ReadSource(dal, GoogleDrive.Drive, src, mine, part,
                        (batch, who, theyWin) =>
                        {
                            lock (Gate)
                            {
                                LeaveIfStopping();
                                Flush();   // this computer's own latest changes first, so their times are known
                                DataAccess.SyncApplyResult r = dal.ApplySyncLines(batch, who, theyWin, Stopping);
                                if (r.ActiveLogTouched) OpenLogChanged();
                                return r;
                            }
                        });
            return true;
        }

        // Reads what is new in one other computer's diary and makes it here. The place reached and the
        // "made short" mark are kept under the diary's own name (sync_read_<id>.diary), whether it was read
        // whole or in pieces - both are the same bytes, so a computer can go from one to the other and go
        // on where it was. apply = make these lines here (Pull: under Gate, own changes written first).
        // true = the open log changed.
        internal static bool ReadSource(DataAccess dal, ISyncDrive drive, DiaryPieces.Source src, string mine, string part,
                                        Func<List<DataAccess.SyncLine>, string, bool, DataAccess.SyncApplyResult> applyLines)
        {
            string fileName = src.FileName;
            string readKey = "sync_read_" + fileName;
            string genKey = "sync_read_gen_" + fileName;
            long.TryParse(dal.GetDbState(readKey), out long offset);
            if (src.Size < offset) offset = 0;   // shorter than what was read: that diary started again
            // MADE SHORT on its computer (MakeDiaryShort): a new mark means it is a new, short diary - read
            // from its start, whatever its length (2026-11-24)
            string theirGen = src.Gen ?? "";
            if (theirGen != (dal.GetDbState(genKey) ?? "")) offset = 0;
            bool touched = TakeReadyWaiting(dal, fileName, mine, applyLines);
            if (src.Size == offset) return touched;

            // NEVER THE WHOLE DIARY IN MEMORY (2026-11-24): what is new goes to a file on the disk and
            // is read from there 2,000 lines at a time - a 463 MB diary ran a 32-bit program out of memory.
            Directory.CreateDirectory(Path.GetDirectoryName(part));
            long next = offset;
            string machine = dal.GetDbState("sync_machine_" + fileName);
            bool theyWin = TheyWinTies(fileName, mine);
            int applied = 0, older = 0, skipped = 0;
            var noLog = new List<DataAccess.SyncLine>();   // not yet put aside in sync_waiting
            var none = new long[0];
            var batch = new List<DataAccess.SyncLine>();
            var pace = new BatchPace();
            int sinceKept = 0;
            // THE PLACE IS KEPT AFTER EVERY BATCH (2026-12-14), not only at the end: closed in the middle of
            // a big diary, HolyLogger goes on from there at the next start. `taken` = the bytes of the lines
            // taken from `part` so far, -1 before and after it is read; kept only where a line
            // really ends.
            long taken = -1;
            FileStream reading = null;
            Action keepPlace = () =>
            {
                if (taken <= 0 || !EndsLine(reading, taken)) return;
                sinceKept = 0;
                dal.ChangeWaiting(fileName, none, noLog);
                noLog.Clear();
                dal.SetDbState(readKey, (offset + taken).ToString());
                dal.SetDbState(genKey, theirGen);
            };
            Action apply = () =>
            {
                if (batch.Count == 0) return;
                string who = string.IsNullOrEmpty(machine) ? Path.GetFileNameWithoutExtension(fileName) : machine;
                pace.Starting();
                DataAccess.SyncApplyResult r = applyLines(batch, who, theyWin);
                pace.Done();
                sinceKept += batch.Count;
                applied += r.Applied; older += r.Older; skipped += r.Skipped - r.NoLog.Count;
                noLog.AddRange(r.NoLog);
                if (r.ActiveLogTouched) touched = true;
                batch.Clear();
            };
            Action<string> take = rawLine =>
            {
                string raw = rawLine.Trim();
                if (raw.Length == 0) return;
                DataAccess.SyncLine line = ParseLine(raw, fileName, ref machine, dal);
                if (line != null) batch.Add(line);
                if (batch.Count >= pace.Size)
                {
                    apply();
                    if (sinceKept >= 2000) keepPlace();   // the place is noted every 2,000 lines or so, as before
                    BatchPace.Rest();
                }
            };
            try
            {
                if (src.Size > offset)
                {
                    // THE LINE WAS CUT: WHAT CAME IS KEPT (2026-12-14). His laptop started an 80 MB diary
                    // from the beginning every minute and never got to its end. What arrived is the diary's
                    // bytes in order from `offset`, so its whole lines are made here, the place is noted,
                    // and the next minute goes on from there. Nothing arrived = the fault is told, as before.
                    try { DiaryPieces.Fetch(drive, src, offset, part); }
                    catch (Exception ex)
                    {
                        if (!File.Exists(part) || WholeLinesLength(part) == 0) throw;
                        SyncWork.MoreToCome = true;   // the cloud keeps turning until the rest is here
                        Log.Warn("Google Drive: the diary of " + Path.GetFileNameWithoutExtension(fileName) + " came in part ("
                                 + new FileInfo(part).Length / 1024 + " KB of " + (src.Size - offset) / 1024 + " KB); the rest comes next time - " + ex.Message);
                    }
                    // only whole lines: a line still being written is read next time
                    long whole = WholeLinesLength(part);
                    if (whole > 0)
                    {
                        using (var fs = new FileStream(part, FileMode.Open, FileAccess.Read))
                        using (var rd = new StreamReader(new LimitedStream(fs, whole), new UTF8Encoding(false)))
                        {
                            string raw;
                            taken = 0;
                            reading = fs;
                            while ((raw = rd.ReadLine()) != null)
                            {
                                taken += Encoding.UTF8.GetByteCount(raw) + 1;
                                take(raw);
                            }
                        }
                        taken = -1;
                        next = offset + whole;
                    }
                }
                if (string.IsNullOrEmpty(machine)) machine = Path.GetFileNameWithoutExtension(fileName);
                apply();
            }
            finally { try { File.Delete(part); } catch (Exception swallowed) { Log.Swallow(swallowed); } }

            if (next == offset) return touched;
            dal.ChangeWaiting(fileName, none, noLog);
            dal.SetDbState(readKey, next.ToString());
            dal.SetDbState(genKey, theirGen);
            int waitingNow = dal.CountWaiting(fileName);
            Log.Warn("Sync: from " + machine + ": " + applied + " change(s) made, " + older
                     + " older than what is here, " + skipped + " skipped"
                     + (src.Parts.Count > 1 || src.InPieces ? " (read in pieces)" : "")
                     + (waitingNow > 0 ? ", " + waitingNow + " kept aside for later" : "") + ".");
            return touched;
        }

        // THE QSOs THAT WAITED FOR A LOG THAT IS HERE NOW (DataAccess.ReadReadyWaiting), a batch at a time;
        // each batch is taken off the pile as soon as it is made, so closing in the middle loses nothing and
        // repeats little. With no such log this is one quick question. true = the open log changed.
        internal static bool TakeReadyWaiting(DataAccess dal, string fileName, string mine,
                                              Func<List<DataAccess.SyncLine>, string, bool, DataAccess.SyncApplyResult> applyLines)
        {
            string machine = dal.GetDbState("sync_machine_" + fileName);
            Func<string, DataAccess.SyncLine> parse = raw => ParseLine(raw, fileName, ref machine, dal);

            // once, after the update: lines put aside by an older version do not say which log they need
            while (dal.NameWaitingLogs(fileName, 250, parse) > 0) { LeaveIfStopping(); BatchPace.Rest(); }

            TellWhatWaits(dal, fileName);
            string who = string.IsNullOrEmpty(machine) ? Path.GetFileNameWithoutExtension(fileName) : machine;
            bool theyWin = TheyWinTies(fileName, mine), touched = false;
            var pace = new BatchPace();
            long after = 0, upTo = dal.LastWaitingSeq();   // a line put back is above upTo: not taken twice
            int made = 0;
            // once in each run: the lines that could not be made before (DataAccess.FailedLine)
            bool failed;
            lock (TriedAgain) failed = TriedAgain.Add(mine + "|" + fileName);
            while (true)
            {
                var some = dal.ReadReadyWaiting(fileName, after, upTo, pace.Size, failed);
                if (some.Count == 0)
                {
                    if (!failed) break;
                    failed = false; after = 0;   // then those whose log is here now
                    continue;
                }
                after = some[some.Count - 1].Key;
                var batch = some.Select(kv => parse(kv.Value)).Where(l => l != null).ToList();
                pace.Starting();
                DataAccess.SyncApplyResult r = applyLines(batch, who, theyWin);
                pace.Done();
                dal.ChangeWaiting(fileName, some.Select(kv => kv.Key).ToList(), r.NoLog);
                made += r.Applied;
                if (r.ActiveLogTouched) touched = true;
                BatchPace.Rest();
            }
            if (made > 0) Log.Warn("Sync: from " + who + ": " + made + " change(s) that waited are made now.");
            return touched;
        }

        internal static readonly HashSet<string> TriedAgain = new HashSet<string>();

        // Once in each run: what waits and why, for the next time somebody sends his holylogger.log.
        private static readonly HashSet<string> _toldWaiting = new HashSet<string>();
        private static void TellWhatWaits(DataAccess dal, string fileName)
        {
            lock (_toldWaiting) if (!_toldWaiting.Add(fileName)) return;
            foreach (string s in dal.WhatWaits(fileName)) Log.Warn("Sync: kept aside from " + fileName + ": " + s + ".");
        }

        // Does a line end at this place of the file? (Its reader goes on where it was.)
        private static bool EndsLine(FileStream f, long place)
        {
            long was = f.Position;
            try
            {
                if (place > f.Length) return false;
                f.Position = place - 1;
                return f.ReadByte() == '\n';
            }
            finally { f.Position = was; }
        }

        // A tie (the same time on both sides) goes to the computer whose diary name sorts first, on
        // both computers alike (DataAccess.ApplySyncLines).
        private static bool TheyWinTies(string theirDiary, string myDiary)
        {
            return string.CompareOrdinal(theirDiary, myDiary) < 0;
        }

        // SMALL STEPS, SO THE WINDOW NEVER WAITS (2026-12-15). His laptop took about 18 s for each 2,000
        // lines of another computer's 11,000 QSOs, and all that time the database was held: the window
        // waited for it (opening Options, the setup check, the close) - 49, 75 and 90 s with no answer.
        // Now the number of lines made at once follows how long the last batch took: about half a second
        // a batch, never more than 2,000 (a fast computer works as before), never under 25. After each
        // full batch the sync rests a moment outside every lock, so the window takes its turn (a lock in
        // .NET is not given in order: without the rest the sync took it straight back). A sync smaller
        // than one batch - every minute's usual few lines - is done exactly as before, in one go.
        internal sealed class BatchPace
        {
            internal static int RestMs = 100;     // the tests set 0
            internal static int MaxSize = 2000;   // the tests set it small, for many batches
            public int Size = Math.Min(50, MaxSize);   // a slow computer is not held long even by the first batch
            private readonly System.Diagnostics.Stopwatch _sw = new System.Diagnostics.Stopwatch();
            public void Starting() { _sw.Restart(); }
            public void Done()
            {
                double ms = _sw.Elapsed.TotalMilliseconds;
                if (ms > 600 && Size > 25) Size = Math.Max(25, Size / 2);
                else if (ms < 200 && Size < MaxSize) Size = Math.Min(MaxSize, Size * 2);
                if (Size > MaxSize) Size = MaxSize;
            }
            public static void Rest() { if (RestMs > 0) Thread.Sleep(RestMs); }
        }

        // Reads another computer's "everything once" file, a batch at a time (BatchPace), never all in memory.
        // A QSO whose log is not here waits with that computer's diary lines.
        private static void ReadDump(DataAccess dal, GoogleDrive.DriveFile file, string mine)
        {
            string diary = Path.GetFileNameWithoutExtension(file.Name) + ".diary";
            string machine = !string.IsNullOrEmpty(file.Machine) ? file.Machine : dal.GetDbState("sync_machine_" + diary);
            if (string.IsNullOrEmpty(machine)) machine = Path.GetFileNameWithoutExtension(file.Name);
            bool theyWin = TheyWinTies(diary, mine);
            string gz = Path.Combine(Folder, "read.dump.gz");
            Directory.CreateDirectory(Folder);
            int applied = 0, older = 0, skipped = 0;
            int putAside = 0;
            var pace = new BatchPace();
            try
            {
                GoogleDrive.DownloadToFile(file.Id, gz, null, TimeSpan.FromHours(3));
                var batch = new List<DataAccess.SyncLine>();
                Action apply = () =>
                {
                    if (batch.Count == 0) return;
                    DataAccess.SyncApplyResult r;
                    pace.Starting();
                    lock (Gate)
                    {
                        LeaveIfStopping();
                        Flush();
                        r = dal.ApplySyncLines(batch, machine, theyWin, Stopping);
                    }
                    pace.Done();
                    applied += r.Applied; older += r.Older; skipped += r.Skipped - r.NoLog.Count;
                    dal.ChangeWaiting(diary, new long[0], r.NoLog);
                    putAside += r.NoLog.Count;
                    if (r.ActiveLogTouched) OpenLogChanged();
                    batch.Clear();
                };
                using (var z = new GZipStream(File.OpenRead(gz), CompressionMode.Decompress))
                using (var rd = new StreamReader(z, Encoding.UTF8))
                {
                    string m = machine, raw;
                    while ((raw = rd.ReadLine()) != null)
                    {
                        raw = raw.Trim();
                        if (raw.Length == 0) continue;
                        DataAccess.SyncLine line = ParseLine(raw, file.Name, ref m, dal);
                        if (line != null) batch.Add(line);
                        if (batch.Count >= pace.Size) { apply(); BatchPace.Rest(); }
                    }
                }
                apply();
            }
            finally { try { File.Delete(gz); } catch (Exception swallowed) { Log.Swallow(swallowed); } }

            dal.SetDbState("sync_dump_read_" + file.Name, "done");
            Log.Warn("Sync: all logs and QSOs of " + machine + " read: " + applied + " change(s) made, " + older
                     + " already here, " + skipped + " skipped"
                     + (putAside > 0 ? ", " + putAside + " kept aside for later" : "") + ".");
        }

        // ── STEP 5: THE WHOLE LOG IN DRIVE, FOR A NEW COMPUTER ───────────────────────────────────────
        //
        // A faster start for a new, EMPTY computer than reading every other computer's logs line by line
        // (everything else comes through the "everything once" files and the diaries). Once a week (when
        // the newest copy in Drive, from any of his computers, is more than seven days old) a computer
        // with QSOs puts a whole copy of its database there, gzipped, as <its id>.snapshot - each
        // computer writes only its own, like its diary.
        //
        // The copy says how far it is up to date: in its db_state, where the diaries are read from next
        // (the maker's own diary at its length when the copy was taken; the others where the maker had
        // read them). A new computer puts the copy in place of its own log, restarts, and reads the
        // diaries from those places - so it misses nothing made after the copy. A change made between
        // the length being taken and the copy is in both, and is simply made twice, which does no harm.
        //
        // The copy carries no computer id, so the new computer makes its own. Its maker's "everything
        // once" file counts as read, as every row in it is in the copy already. (sync_joined = 1 in it is
        // from before 9.1.4, when one computer was "the shared one"; nothing reads it now.)
        private static int _snapshotting;
        private static readonly TimeSpan SnapshotEvery = TimeSpan.FromDays(7);

        private static string SnapshotName() { return ComputerId() + ".snapshot"; }

        // AN EMPTY LOG IS NEVER COPIED (2026-11-16, a friend's new computer far from home). It sent a
        // copy of its EMPTY log - which would then have been offered to his home computer as "the log
        // from your other computer". So:
        //  - a computer never sends a whole copy of a log with no QSOs;
        //  - a copy in Drive with no QSOs is treated as no copy at all - never offered, and never
        //    counted as "a recent copy" that would stop the real one being sent.
        // Each copy says, in its Drive appProperties, which computer made it and how many QSOs it holds.
        // Copies from 9.1.0 do not say: a small one (under 5 MB) is fetched once to count; a bigger one
        // is taken to hold QSOs.
        private static readonly Dictionary<string, long> CountedCopies = new Dictionary<string, long>();

        public static long? SnapshotQsos(GoogleDrive.DriveFile f)
        {
            if (f.Qsos.HasValue) return f.Qsos;
            if (f.Size >= 5L * 1024 * 1024) return null;
            string key = f.Id + "|" + f.ModifiedUtc?.Ticks;
            lock (CountedCopies) if (CountedCopies.TryGetValue(key, out long known)) return known;
            try
            {
                string db = DownloadSnapshot(f, null, out long qsos, "count");
                try { File.Delete(db); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                lock (CountedCopies) CountedCopies[key] = qsos;
                return qsos;
            }
            catch (Exception ex) { Log.Warn("Google Drive: could not count the copy " + f.Name + " - " + ex.Message); return null; }
        }

        private static bool HasQsos(GoogleDrive.DriveFile f) { return (SnapshotQsos(f) ?? 1) > 0; }

        private static List<GoogleDrive.DriveFile> UsefulSnapshots(List<GoogleDrive.DriveFile> files)
        {
            return files
                .Where(f => f.Name.EndsWith(".snapshot", StringComparison.OrdinalIgnoreCase) && f.Size > 0 && HasQsos(f))
                .ToList();
        }

        // The newest whole copy, holding QSOs, that another of the operator's computers put in Drive;
        // null if none.
        public static GoogleDrive.DriveFile NewestOtherSnapshot()
        {
            return NewestOtherSnapshot(GoogleDrive.ListFolder(TimeSpan.FromSeconds(60)));
        }

        private static GoogleDrive.DriveFile NewestOtherSnapshot(List<GoogleDrive.DriveFile> files)
        {
            string mine = SnapshotName();
            return UsefulSnapshots(files)
                .Where(f => f.Name != mine)
                .OrderByDescending(f => f.ModifiedUtc ?? DateTime.MinValue)
                .FirstOrDefault();
        }

        public static void SnapshotIfDueSafe()
        {
            if (Interlocked.Exchange(ref _snapshotting, 1) == 1) return;
            try { using (SyncWork.Begin(false)) SnapshotIfDue(); }
            catch (Exception ex) { Log.Warn("Google Drive: the whole copy of the log was not sent - " + ex.Message); }
            finally { Interlocked.Exchange(ref _snapshotting, 0); }
        }

        // A whole copy is only a faster start for a new, empty computer - the logs themselves come through
        // the "everything once" files and the diaries - so any computer with QSOs may send it, whenever
        // the newest copy in Drive (from any of them) is more than a week old.
        private static void SnapshotIfDue()
        {
            if (!GoogleDrive.Registered || !GoogleDrive.SignedIn) return;
            var dal = DataAccess.GetInstance();
            if (dal == null) return;
            if (dal.CountAllQsos() == 0) return;   // never a copy of an empty log
            var snaps = UsefulSnapshots(GoogleDrive.ListFolder(TimeSpan.FromSeconds(60)));
            DateTime? newest = snaps.Max(f => f.ModifiedUtc);
            if (newest.HasValue && DateTime.UtcNow - newest.Value < SnapshotEvery) return;
            MakeSnapshot(dal);
        }

        private static void MakeSnapshot(DataAccess dal)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Directory.CreateDirectory(Folder);
            string copy = Path.Combine(Folder, "snapshot.db");
            string gz = Path.Combine(Folder, "snapshot.db.gz");
            string myDiary = ComputerId() + ".diary";
            ThreadPriority was = Thread.CurrentThread.Priority;
            try
            {
                long diaryLength, qsos;
                string diaryGen;
                lock (Gate)   // no diary line is written between the length and the copy
                {
                    LeaveIfStopping();
                    Flush();
                    string d = DiaryPath();
                    diaryLength = File.Exists(d) ? new FileInfo(d).Length : 0;
                    diaryGen = DiaryGen();
                    dal.CopyDatabaseTo(copy);
                }

                using (var c = new SQLiteConnection("Data Source=" + copy + ";Version=3"))
                {
                    c.Open();
                    foreach (string sql in new[]
                    {
                        "DELETE FROM sync_journal",
                        // the new computer's own diary starts long, never made short
                        "DELETE FROM db_state WHERE key IN ('sync_computer_id', 'sync_computer_machine', 'sync_diary_gen', 'sync_diary_short_bytes')",
                        "INSERT OR REPLACE INTO db_state (key, value) VALUES ('sync_joined', '1')",
                        "INSERT OR REPLACE INTO db_state (key, value) VALUES ('sync_dump_read_' || @me || '.dump', 'done')",
                        "INSERT OR REPLACE INTO db_state (key, value) VALUES (@k, @v)",
                        // this computer's diary as it was at the copy: made short later, it is read again
                        "INSERT OR REPLACE INTO db_state (key, value) VALUES (@gk, @gv)",
                    })
                        using (var cmd = new SQLiteCommand(sql, c))
                        {
                            cmd.Parameters.AddWithValue("@k", "sync_read_" + myDiary);
                            cmd.Parameters.AddWithValue("@me", ComputerId());
                            cmd.Parameters.AddWithValue("@v", diaryLength.ToString());
                            cmd.Parameters.AddWithValue("@gk", "sync_read_gen_" + myDiary);
                            cmd.Parameters.AddWithValue("@gv", diaryGen);
                            cmd.ExecuteNonQuery();
                        }
                    using (var cmd = new SQLiteCommand("SELECT count(*) FROM qso", c))
                        qsos = Convert.ToInt64(cmd.ExecuteScalar());
                }
                if (qsos == 0) return;   // never a copy of an empty log (see SnapshotQsos)

                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;   // the operator is working
                using (var src = File.OpenRead(copy))
                using (var dst = File.Create(gz))
                using (var z = new GZipStream(dst, CompressionLevel.Optimal))
                    src.CopyTo(z);
                Thread.CurrentThread.Priority = was;

                long bytes = new FileInfo(gz).Length;
                GoogleDrive.UploadLarge(gz, SnapshotName(), "application/gzip", TimeSpan.FromHours(3),
                    new JObject { ["machine"] = Environment.MachineName, ["qsos"] = qsos.ToString() });
                Log.Warn("Google Drive: whole copy of the log sent (" + (bytes / 1048576.0).ToString("0.0")
                         + " MB) in " + watch.Elapsed.TotalSeconds.ToString("0") + " s.");
            }
            finally
            {
                Thread.CurrentThread.Priority = was;
                try { File.Delete(copy); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                try { File.Delete(gz); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // Fetches a whole copy and unpacks it beside the diaries; checks it is a sound HolyLogger
        // database before anyone puts it in place. Returns its path and how many QSOs it holds.
        public static string DownloadSnapshot(GoogleDrive.DriveFile file, Action<long, long> progress, out long qsos, string tag = "from-drive")
        {
            Directory.CreateDirectory(Folder);
            string gz = Path.Combine(Folder, tag + ".db.gz");
            string db = Path.Combine(Folder, tag + ".db");
            try
            {
                GoogleDrive.DownloadToFile(file.Id, gz, progress, TimeSpan.FromHours(3));
                using (var src = new GZipStream(File.OpenRead(gz), CompressionMode.Decompress))
                using (var dst = File.Create(db))
                    src.CopyTo(dst);
            }
            finally { try { File.Delete(gz); } catch (Exception swallowed) { Log.Swallow(swallowed); } }

            using (var c = new SQLiteConnection("Data Source=" + db + ";Version=3;Read Only=True"))
            {
                c.Open();
                using (var cmd = new SQLiteCommand("PRAGMA quick_check", c))
                {
                    string ok = Convert.ToString(cmd.ExecuteScalar());
                    if (ok != "ok") throw new Exception("the copy in Google Drive is damaged (" + ok + ")");
                }
                using (var cmd = new SQLiteCommand("SELECT count(*) FROM qso", c))
                    qsos = Convert.ToInt64(cmd.ExecuteScalar());
            }
            Log.Warn("Google Drive: whole copy of the log received (" + qsos + " QSOs).");
            return db;
        }

        // A new diary starts with a line saying whose it is.
        private static void Append(string path, string computerId, string lines)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            bool isNew = !File.Exists(path);
            using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough))
            using (var w = new StreamWriter(fs, new UTF8Encoding(false)))
            {
                if (isNew)
                {
                    var head = new JObject
                    {
                        ["diary"] = 1,
                        ["computer"] = computerId,
                        ["machine"] = Environment.MachineName,
                        ["created"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                    };
                    w.Write(head.ToString(Formatting.None) + "\n");
                }
                w.Write(lines);
            }
        }

        // ── KEEPING THE DIARY SHORT (2026-11-24) ─────────────────────────────────────────────────────
        //
        // The diary only ever grew. A line is written each time a QSO changes, and carries the WHOLE QSO
        // as it is then - so only the newest line of a QSO matters, and every older one is out of date.
        // A user's diary reached 463 MB this way: four times in two days some 20,000-36,000 QSOs were
        // written again at once (what did it is not known yet - BigChangeWatch in Log.cs will name it).
        //
        // So once the diary is past 5 MB and twice the size it was when last made short, it is rewritten
        // with each QSO, log and ARRL row ONCE - its newest line - and every delete kept (the newest line of
        // a deleted QSO is its delete). The header line stays first, the logs come next (so a QSO's log is
        // there before the QSO), then the rest in the order of their newest change. No QSO is lost: what
        // is left is exactly what a computer reading the whole long diary would end up with.
        //
        // The other computers must then read it again from its start, as they would otherwise go on from
        // the place they had reached in the LONG diary. The new "made short" mark (DiaryGen, a time) goes
        // onto the Drive file and tells HolyLogger 9.1.12 and later. Older versions start again only when
        // the file has become shorter than what they had read - nearly always so, as it is made short only
        // once it has doubled; one that had read less than the short diary's length misses lines until it
        // is updated.
        //
        // It runs on the diary's timer thread, inside Gate, so no line can be written while it works; the
        // file is read three times from the disk, never held in memory.
        private const long ShortFromBytes = 5L * 1024 * 1024;

        // The diary's "made short" mark: "" until it is first made short.
        public static string DiaryGen()
        {
            try { return DataAccess.GetInstance()?.GetDbState("sync_diary_gen") ?? ""; }
            catch (Exception) { return ""; }
        }

        private static void MakeDiaryShortIfDue()
        {
            var dal = DataAccess.GetInstance();
            if (dal == null) return;
            MakeDiaryShortIfDue(dal, DiaryPath());
        }

        // ONCE MORE AFTER THE UPDATE (2026-12-08). The trim learned to leave out the QSOs of deleted logs
        // (5905543), but by the old rule a diary made short before is made short again only once it has
        // doubled - his 561 MB diary, last made short at 354 MB, would have waited until 708 MB. So the
        // first time this version looks, a diary past 5 MB is made short at once, whatever its size;
        // sync_diary_trim_v2 remembers that it was done.
        internal static void MakeDiaryShortIfDue(DataAccess dal, string path)
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length < ShortFromBytes)
            {
                if (dal.GetDbState("sync_diary_trim_v2") != "1") dal.SetDbState("sync_diary_trim_v2", "1");
                return;
            }
            if (dal.GetDbState("sync_diary_trim_v2") != "1")
            {
                MakeDiaryShort(dal, path);
                dal.SetDbState("sync_diary_trim_v2", "1");
                return;
            }
            long.TryParse(dal.GetDbState("sync_diary_short_bytes"), out long lastShort);
            if (lastShort > 0 && fi.Length < 2 * lastShort) return;
            MakeDiaryShort(dal, path);
        }

        // A diary line that deletes its row ("op":"del"), and the log a QSO line puts its QSO in. Lines are
        // written by MakeLines with at, what, op, id first, so the quick pattern answers; a quote inside a
        // field's value is always escaped (\"), so ,"log":" can only be the "log" field itself.
        private static readonly System.Text.RegularExpressions.Regex LineOp = new System.Text.RegularExpressions.Regex(
            "^\\{\"at\":(?:\"([^\"]*)\"|null),\"what\":\"[^\"]+\",\"op\":\"([^\"]*)\"",
            System.Text.RegularExpressions.RegexOptions.Compiled);
        private static readonly System.Text.RegularExpressions.Regex LineLog = new System.Text.RegularExpressions.Regex(
            "[{,]\"log\":\"([^\"\\\\]+)\"", System.Text.RegularExpressions.RegexOptions.Compiled);

        // true = the line deletes its row; at = the line's time
        private static bool IsDelete(string raw, out string at)
        {
            var m = LineOp.Match(raw);
            if (m.Success)
            {
                at = m.Groups[1].Success ? m.Groups[1].Value : null;
                return m.Groups[2].Value == "del";
            }
            at = null;
            try
            {
                using (var jr = new JsonTextReader(new StringReader(raw)) { DateParseHandling = DateParseHandling.None })
                {
                    JObject j = JObject.Load(jr);
                    at = (string)j["at"];
                    return (string)j["op"] == "del";
                }
            }
            catch (Exception) { return false; }
        }

        private static string LogOf(string raw)
        {
            int f = raw.IndexOf("\"fields\":{", StringComparison.Ordinal);
            if (f < 0) return null;
            var m = LineLog.Match(raw, f + 9);
            return m.Success ? m.Groups[1].Value : null;
        }

        internal static void MakeDiaryShort(DataAccess dal, string path)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string tmp = path + ".short";
            long before = new FileInfo(path).Length;
            ThreadPriority was = Thread.CurrentThread.Priority;
            int linesBefore = 0, kept = 0;
            try
            {
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;   // the operator is working

                // 1. where the newest line of each QSO, log and ARRL row is - and, for a QSO, which log its
                // newest line puts it in; for a log, whether its newest line deletes it
                var newest = new Dictionary<string, int>();
                var qsoLog = new Dictionary<string, KeyValuePair<string, string>>();   // QSO -> its log, when
                var logDeletedAt = new Dictionary<string, string>();                    // log -> when deleted
                ForEachLine(path, (raw, n) =>
                {
                    string what;
                    string key = KeyOf(raw, out what);
                    if (key != null)
                    {
                        newest[key] = n;
                        string at;
                        bool del = IsDelete(raw, out at);
                        if (what == "qso")
                        {
                            string log = del ? null : LogOf(raw);
                            if (log != null) qsoLog[key] = new KeyValuePair<string, string>(log, at ?? ""); else qsoLog.Remove(key);
                        }
                        else if (what == "log")
                        {
                            string id = key.Substring(4);
                            if (del) logDeletedAt[id] = at ?? ""; else logDeletedAt.Remove(id);
                        }
                    }
                    linesBefore = n + 1;
                });

                // THE QSOs OF A DELETED LOG GO (2026-12-08, a friend's diary: 561 MB for a 29,547-QSO log).
                // Deleting a log writes one line for the log, not one per QSO (DataAccess.DeleteLog), so each
                // of its QSOs still had a "put" as its newest line and was kept here for ever - his four
                // deleted copies of his log were 118,583 QSOs, 230 MB. A computer reading this diary deletes
                // a log's QSOs with the log, and a QSO whose log is not there only waits, never comes in - so
                // a QSO whose newest line puts it in a log that this diary deletes LATER (by the lines'
                // times) is left out, and every reader ends with exactly what it ended with before.
                // By time, not by place in the file: a diary made short before puts every log line first,
                // so there the log's delete stands above its QSOs (his diary, 2026-12-08).
                int dropped = 0;
                foreach (var kv in qsoLog)
                {
                    string deletedAt;
                    if (!logDeletedAt.TryGetValue(kv.Value.Key, out deletedAt)) continue;
                    if (string.CompareOrdinal(kv.Value.Value, deletedAt) <= 0) { newest[kv.Key] = -1; dropped++; }
                }

                // 2. the header, the logs, then the rest - each row once
                using (var w = new StreamWriter(tmp, false, new UTF8Encoding(false)))
                {
                    int done = 0;
                    ForEachLine(path, (raw, n) =>
                    {
                        string what;
                        string key = KeyOf(raw, out what);
                        bool header = n == 0 && key == null && raw.Contains("\"diary\"");
                        if (header || (key != null && what == "log" && newest[key] == n))
                        {
                            w.Write(raw); w.Write('\n'); done++;
                        }
                    });
                    ForEachLine(path, (raw, n) =>
                    {
                        string what;
                        string key = KeyOf(raw, out what);
                        if (key != null && what != "log" && newest[key] == n)
                        {
                            w.Write(raw); w.Write('\n'); done++;
                        }
                    });
                    kept = done;
                }

                // 3. in its place, and the new mark - the other computers read it again from its start
                File.Replace(tmp, path, null);
                long after = new FileInfo(path).Length;
                dal.SetDbState("sync_diary_short_bytes", after.ToString());
                dal.SetDbState("sync_diary_gen", DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
                Log.Warn("Sync diary: made short - " + (before / 1048576.0).ToString("0.0") + " MB, " + linesBefore
                         + " lines -> " + (after / 1048576.0).ToString("0.0") + " MB, " + kept + " lines (each QSO once"
                         + (dropped > 0 ? ", " + dropped + " QSOs of deleted logs left out" : "") + "), in "
                         + watch.Elapsed.TotalSeconds.ToString("0") + " s.");
            }
            finally
            {
                Thread.CurrentThread.Priority = was;
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        private static void ForEachLine(string path, Action<string, int> each)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var rd = new StreamReader(fs, new UTF8Encoding(false)))
            {
                string raw;
                int n = 0;
                while ((raw = rd.ReadLine()) != null)
                {
                    LeaveIfStopping();   // the diary is as it was until the short one takes its place
                    if (raw.Length > 0) each(raw, n);
                    n++;
                }
            }
        }

        // "qso|<sync id>" for a diary line (its kind and the row it is about); null for the header or a
        // line that cannot be read. Lines are written by MakeLines, always starting at, what, op, id, so
        // the quick pattern nearly always answers; anything else is read as JSON.
        private static readonly System.Text.RegularExpressions.Regex LineKey = new System.Text.RegularExpressions.Regex(
            "^\\{\"at\":(?:\"[^\"]*\"|null),\"what\":\"([^\"]+)\",\"op\":\"[^\"]*\",\"id\":\"([^\"]+)\"",
            System.Text.RegularExpressions.RegexOptions.Compiled);

        private static string KeyOf(string raw, out string what)
        {
            what = null;
            var m = LineKey.Match(raw);
            if (m.Success) { what = m.Groups[1].Value; return what + "|" + m.Groups[2].Value; }
            try
            {
                using (var jr = new JsonTextReader(new StringReader(raw)) { DateParseHandling = DateParseHandling.None })
                {
                    JObject j = JObject.Load(jr);
                    string w = (string)j["what"], id = (string)j["id"];
                    if (string.IsNullOrEmpty(w) || string.IsNullOrEmpty(id)) return null;
                    what = w;
                    return w + "|" + id;
                }
            }
            catch (Exception) { return null; }
        }

        // The length of the file up to and with its last '\n' (0 when there is none).
        private static long WholeLinesLength(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            {
                long end = fs.Length;
                var buf = new byte[64 * 1024];
                while (end > 0)
                {
                    int n = (int)Math.Min(buf.Length, end);
                    fs.Position = end - n;
                    int got = 0;
                    while (got < n) { int r = fs.Read(buf, got, n - got); if (r <= 0) break; got += r; }
                    for (int i = n - 1; i >= 0; i--)
                        if (buf[i] == (byte)'\n') return end - n + i + 1;
                    end -= n;
                }
                return 0;
            }
        }

        // A read-only view of the first `length` bytes of a stream.
        private sealed class LimitedStream : Stream
        {
            private readonly Stream _inner;
            private long _left;
            public LimitedStream(Stream inner, long length) { _inner = inner; _left = length; }
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count)
            {
                if (_left <= 0) return 0;
                int n = _inner.Read(buffer, offset, (int)Math.Min(count, _left));
                _left -= n;
                return n;
            }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
        }
    }

    // ── GOOGLE DRIVE: SIGNING IN, AND SENDING THIS COMPUTER'S DIARY UP ────────────────────────────────
    //
    // Step 3 of one log on several computers (2026-11-11). The operator signs in with Google once per
    // computer; from then on the diary is copied, whole, into a "HolyLogger Sync" folder in his Drive
    // whenever it has grown.
    //
    // HolyLogger talks to Google itself rather than leaving the file to the Google Drive app: at the next
    // step it must KNOW, when it starts, that it has every other computer's latest diary, and a folder the
    // Drive app may or may not have finished downloading cannot tell it that.
    //
    // THE PERMISSION IS THE SMALLEST GOOGLE HAS: drive.file - HolyLogger sees only the files it made
    // itself, never the rest of the operator's Drive. Signing in is the standard one for programs on a PC:
    // the browser opens Google's own page, the operator says Allow, and Google hands the answer back to a
    // port HolyLogger listens on at 127.0.0.1 for that one moment (with PKCE, so the answer is no use to
    // anyone else who sees it). What is kept is the refresh token, DPAPI-encrypted for this Windows user,
    // in %APPDATA%\HolyLogger\google.dat - the same protection as the service passwords in credentials.dat.
    //
    // HolyLogger's registration with Google (Cloud project "holylogger", a Desktop-app client, made
    // 2026-11-11) is NOT in the source code, which is public: the client id and secret are read from
    // google_client.json - first beside HolyLogger.exe, then in %APPDATA%\HolyLogger - as
    // {"client_id":"...","client_secret":"..."}. Without that file the Google Drive menu says so and
    // nothing else changes. How the file reaches other operators' computers is decided before release.
    //
    // No new library: plain HttpClient and the Newtonsoft.Json that HolyLogger already ships.
    public static class GoogleDrive
    {
        private const string Scope = "https://www.googleapis.com/auth/drive.file";
        public const string FolderName = "HolyLogger Sync";

        private static readonly HttpClient Http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        private static readonly object Gate = new object();

        private static string _clientId, _clientSecret;

        // True when HolyLogger's Google registration file is present (see above).
        public static bool Registered
        {
            get
            {
                if (_clientId != null) return true;
                foreach (string dir in new[]
                {
                    AppDomain.CurrentDomain.BaseDirectory,
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HolyLogger"),
                })
                {
                    try
                    {
                        string f = Path.Combine(dir, "google_client.json");
                        if (!File.Exists(f)) continue;
                        JObject j = JObject.Parse(File.ReadAllText(f));
                        string id = (string)j["client_id"], secret = (string)j["client_secret"];
                        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(secret)) continue;
                        _clientId = id; _clientSecret = secret;
                        return true;
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }
                return false;
            }
        }

        private sealed class State
        {
            public string RefreshToken, Email, FolderId, FileId;
            public string ProfilesFolderId;   // "Profiles" inside the sync folder (ProfileSync, 2026-12-21)
            public long UploadedBytes;
            public string UploadedGen;   // the diary's "made short" mark when it was last sent (null = never made short)
            public DateTime? UploadedUtc;
        }

        private static State _state;
        private static string _access;
        private static DateTime _accessUntil;

        private static string StatePath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HolyLogger");
                Directory.CreateDirectory(dir);
                return Path.Combine(dir, "google.dat");
            }
        }

        // TWO PROGRAMS MAY USE google.dat AT ONCE since 2026-12-13: HolyLogger, and the hidden copy that
        // finishes sending after a close (SyncDiary.FinishInHiddenCopy). So it is never seen half written
        // (a new file is put in its place), and a moment when the other one holds it is waited out -
        // reading it wrongly would look like being signed out.
        public static bool HiddenCopy;

        private static void WhileBusy(Action fileWork)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { fileWork(); return; }
                catch (Exception ex) when (attempt < 20 && (ex is IOException || ex is UnauthorizedAccessException)) { Thread.Sleep(50); }
            }
        }

        // What the file holds now; null = no file, or it cannot be read.
        private static State ReadState()
        {
            State s = null;
            try
            {
                WhileBusy(() =>
                {
                    if (!File.Exists(StatePath)) return;
                    byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(StatePath), null, DataProtectionScope.CurrentUser);
                    s = JsonConvert.DeserializeObject<State>(Encoding.UTF8.GetString(plain));
                });
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return s;
        }

        private static State Load()
        {
            lock (Gate)
            {
                return _state ?? (_state = ReadState() ?? new State());
            }
        }

        private static void Save(State s)
        {
            lock (Gate)
            {
                _state = s;
                // The hidden copy notes only what it sent. If the operator has signed out or in since, in the
                // HolyLogger he opened again, the file is his and stays as it is.
                if (HiddenCopy && (ReadState()?.RefreshToken ?? "") != (s.RefreshToken ?? "")) return;
                byte[] enc = ProtectedData.Protect(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(s)), null, DataProtectionScope.CurrentUser);
                string path = StatePath, tmp = path + "." + System.Diagnostics.Process.GetCurrentProcess().Id;
                File.WriteAllBytes(tmp, enc);
                WhileBusy(() => { if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path); });
            }
        }

        // What the hidden copy sent since this program read the file, so that it is not sent again.
        public static void TakeUploadsFromDisk()
        {
            lock (Gate)
            {
                State mine = Load(), disk = ReadState();
                if (disk == null || string.IsNullOrEmpty(disk.RefreshToken) || disk.RefreshToken != mine.RefreshToken) return;
                mine.FolderId = disk.FolderId; mine.FileId = disk.FileId;
                mine.UploadedBytes = disk.UploadedBytes; mine.UploadedGen = disk.UploadedGen; mine.UploadedUtc = disk.UploadedUtc;
            }
        }

        public static bool SignedIn { get { return !string.IsNullOrEmpty(Load().RefreshToken); } }
        public static string Email { get { return Load().Email; } }
        public static DateTime? LastUploadUtc { get { return Load().UploadedUtc; } }

        // ── signing in ──────────────────────────────────────────────────────────────────────────────
        //
        // Opens the browser at Google's sign-in page and waits (at most five minutes) for Google to send
        // the operator back. Returns the account's email address; throws with a plain reason otherwise.
        public static async Task<string> SignInAsync()
        {
            if (!Registered) throw new Exception("HolyLogger's Google registration file is missing.");
            string verifier = Base64Url(RandomBytes(32));
            string challenge;
            using (var sha = SHA256.Create())
                challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
            string expectState = Base64Url(RandomBytes(16));

            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            string code;
            string redirect;
            try
            {
                redirect = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
                string url = "https://accounts.google.com/o/oauth2/v2/auth"
                    + "?client_id=" + Uri.EscapeDataString(_clientId)
                    + "&redirect_uri=" + Uri.EscapeDataString(redirect)
                    + "&response_type=code"
                    + "&scope=" + Uri.EscapeDataString(Scope)
                    + "&code_challenge=" + challenge + "&code_challenge_method=S256"
                    + "&state=" + expectState
                    + "&access_type=offline&prompt=consent";
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

                var accept = listener.AcceptTcpClientAsync();
                if (await Task.WhenAny(accept, Task.Delay(TimeSpan.FromMinutes(5))) != accept)
                    throw new Exception("Google did not answer within five minutes.");

                using (TcpClient client = accept.Result)
                using (NetworkStream stream = client.GetStream())
                {
                    string request = ReadRequest(stream);
                    var query = ParseQuery(request);
                    if (query.TryGetValue("error", out string err))
                    {
                        Answer(stream, "HolyLogger was not allowed to use Google Drive. You can close this page.");
                        throw new Exception(err == "access_denied" ? "You did not allow HolyLogger." : "Google said: " + err);
                    }
                    if (!query.TryGetValue("code", out code) || !query.TryGetValue("state", out string gotState) || gotState != expectState)
                    {
                        Answer(stream, "Something went wrong. Please close this page and try again from HolyLogger.");
                        throw new Exception("Google's answer could not be read.");
                    }
                    Answer(stream, "HolyLogger is now signed in to Google Drive. You can close this page and go back to HolyLogger.");
                }
            }
            finally { listener.Stop(); }

            JObject tok = await PostForm("https://oauth2.googleapis.com/token", new Dictionary<string, string>
            {
                ["code"] = code,
                ["client_id"] = _clientId,
                ["client_secret"] = _clientSecret,
                ["redirect_uri"] = redirect,
                ["code_verifier"] = verifier,
                ["grant_type"] = "authorization_code",
            }, CancellationToken.None);
            string refresh = (string)tok["refresh_token"];
            if (string.IsNullOrEmpty(refresh)) throw new Exception("Google gave no lasting permission.");
            _access = (string)tok["access_token"];
            _accessUntil = DateTime.UtcNow.AddSeconds(((int?)tok["expires_in"] ?? 3600) - 120);

            // a different account (or the same one again) starts with nothing remembered about folders or files
            Save(new State { RefreshToken = refresh });
            JObject about = await Get("https://www.googleapis.com/drive/v3/about?fields=user(emailAddress)", CancellationToken.None);
            string email = (string)about["user"]?["emailAddress"];
            Save(new State { RefreshToken = refresh, Email = email });
            Log.Warn("Google Drive: signed in as " + email + ".");
            SyncDiary.ReportContact(null);
            return email;
        }

        // Signing out forgets the permission on THIS computer only. It used to tell Google to cancel it
        // too - and Google cancels HolyLogger's permission for the whole account, so signing out on the
        // home PC (2026-11-11) quietly signed the laptop out as well. Anyone who wants HolyLogger's
        // permission gone everywhere can remove it in his Google account.
        public static void SignOut()
        {
            Save(new State());
            _access = null;
            // Signing in again sends this computer's logs and QSOs once more (his request, 2026-11-18):
            // signing out and in is what an operator does when something looks wrong, and a second copy
            // does no harm - the others find what they already have.
            try { DataAccess.GetInstance()?.SetDbState("sync_dumped", ""); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            Log.Warn("Google Drive: signed out on this computer.");
            SyncDiary.ReportContact(null);
        }

        // IS THE FOLDER STILL THERE? (2026-11-18: a friend deleted his "HolyLogger Sync" folder to start
        // afresh.) A computer keeps the folder's Drive id, and Drive still accepts files into a folder
        // that is in the Trash - so without this, every send would quietly land in the Trash. Gone or in
        // the Trash: the folder, the diary's file and how much of it was sent are all forgotten, and the
        // next listing or send finds the folder again (or makes it).
        public static void ForgetFolderIfGone(TimeSpan limit)
        {
            State st = Load();
            if (string.IsNullOrEmpty(st.RefreshToken) || !Registered || string.IsNullOrEmpty(st.FolderId)) return;
            using (var cts = new CancellationTokenSource(limit))
            {
                var req = new HttpRequestMessage(HttpMethod.Get,
                    "https://www.googleapis.com/drive/v3/files/" + st.FolderId + "?fields=trashed");
                HttpResponseMessage res = Send(req, cts.Token);
                bool gone = res.StatusCode == HttpStatusCode.NotFound;
                if (!gone)
                {
                    JObject j = JObject.Parse(Check(res).Content.ReadAsStringAsync().GetAwaiter().GetResult());
                    gone = (bool?)j["trashed"] == true;
                }
                if (!gone) return;
                st.FolderId = null; st.FileId = null; st.UploadedBytes = 0; st.UploadedGen = null;
                st.ProfilesFolderId = null;   // it was inside
                Save(st);
                Log.Warn("Google Drive: the " + FolderName + " folder was deleted; it is found or made again.");
            }
        }

        // ── the folder as DiaryPieces sees it ───────────────────────────────────────────────────────
        // Small files only (a piece is 1 MB); each call gets a minute.
        public static readonly ISyncDrive Drive = new GoogleSyncDrive(null);

        // THE PROFILES' OWN FOLDER (2026-12-21, his rule: "the log is a log, and the profile is a
        // profile"). One small file per profile, "<name>.profile", in "Profiles" inside the sync folder -
        // never among the diaries, and the diary code never sees them (it lists the sync folder only).
        public static readonly ISyncDrive ProfilesDrive = new GoogleSyncDrive(null, profiles: true);

        // The same, with every call ending by `until` at the latest - for the send as HolyLogger closes,
        // which must never hold the program up waiting for the internet.
        public static ISyncDrive DriveUntil(DateTime untilUtc) { return new GoogleSyncDrive(untilUtc); }

        private sealed class GoogleSyncDrive : ISyncDrive
        {
            readonly DateTime? _until;
            readonly bool _profiles;
            public GoogleSyncDrive(DateTime? untilUtc, bool profiles = false) { _until = untilUtc; _profiles = profiles; }

            TimeSpan Limit
            {
                get
                {
                    var minute = TimeSpan.FromSeconds(60);
                    if (!_until.HasValue) return minute;
                    var left = _until.Value - DateTime.UtcNow;
                    return left < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : left < minute ? left : minute;
                }
            }

            public List<DriveFile> List() { return ListIn(_profiles, Limit); }

            public string Create(string name, byte[] data, IDictionary<string, string> props)
            {
                using (var cts = new CancellationTokenSource(Limit))
                {
                    string folder = FolderOf(_profiles, cts.Token);
                    var meta = new JObject { ["name"] = name, ["parents"] = new JArray(folder), ["mimeType"] = "text/plain" };
                    if (props != null && props.Count > 0) meta["appProperties"] = JObject.FromObject(props);
                    string id = (string)PostJson("https://www.googleapis.com/drive/v3/files?fields=id", meta, cts.Token)["id"];
                    Put(id, data, cts.Token);
                    return id;
                }
            }

            public void Replace(string fileId, byte[] data)
            {
                using (var cts = new CancellationTokenSource(Limit)) Put(fileId, data, cts.Token);
            }

            void Put(string fileId, byte[] data, CancellationToken ct)
            {
                var req = new HttpRequestMessage(new HttpMethod("PATCH"),
                    "https://www.googleapis.com/upload/drive/v3/files/" + fileId + "?uploadType=media")
                { Content = new ByteArrayContent(data) };
                req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
                Check(Send(req, ct));
            }

            public void SetProps(string fileId, IDictionary<string, string> props)
            {
                using (var cts = new CancellationTokenSource(Limit))
                {
                    var req = new HttpRequestMessage(new HttpMethod("PATCH"), "https://www.googleapis.com/drive/v3/files/" + fileId)
                    { Content = new StringContent(new JObject { ["appProperties"] = JObject.FromObject(props) }.ToString(Formatting.None), Encoding.UTF8, "application/json") };
                    Check(Send(req, cts.Token));
                }
            }

            public void ReadTo(string fileId, long offset, string path, bool append)
            {
                // NO LIMIT ON THE WHOLE TIME, ONLY ON SILENCE (2026-12-14): an 80 MB diary got two minutes,
                // and on his laptop's line that was never enough. Two minutes with nothing arriving = give up.
                if (_until.HasValue) DownloadToFile(fileId, path, null, Limit, offset, append);
                else DownloadToFile(fileId, path, null, TimeSpan.FromSeconds(120), offset, append, limitIsSilence: true);
            }

            public void Delete(string fileId)
            {
                using (var cts = new CancellationTokenSource(Limit))
                {
                    HttpResponseMessage res = Send(new HttpRequestMessage(HttpMethod.Delete, "https://www.googleapis.com/drive/v3/files/" + fileId), cts.Token);
                    if (res.StatusCode != HttpStatusCode.NotFound) Check(res);
                }
            }
        }

        // The diary is no longer in Drive: the next send sends it whole, into a file found or made anew.
        public static void ForgetDiaryUpload()
        {
            State st = Load();
            st.FileId = null; st.UploadedBytes = 0; st.UploadedGen = null;
            Save(st);
        }

        // ── sending the diary ───────────────────────────────────────────────────────────────────────
        //
        // Copies the whole diary to Drive when it has grown since the last copy; does nothing when the
        // operator is not signed in or nothing is new. The file's Drive id and the folder's are kept, so a
        // normal send is one request. Runs on the diary's own timer thread, never the window's.
        // true = it was actually sent (Google Drive was reached)
        //
        // NEVER THE WHOLE FILE IN MEMORY (2026-11-24). It used to be read into one array and sent as one
        // request. A user's diary had grown to 463 MB, and in a 32-bit program that array failed with
        // "out of memory" every minute for days. Now a small diary (under 5 MB) still goes as one request,
        // and a bigger one goes in Google's resumable way, 8 MB at a time straight from the disk.
        //
        // `gen` is the diary's "made short" mark (SyncDiary.DiaryGen). When it changes, the file is sent
        // the resumable way, which also writes the mark on the Drive file (appProperties "gen") - that is
        // how the other computers know to read the short diary again from its start.
        private const long OneRequestBytes = 5L * 1024 * 1024;

        public static bool UploadDiary(string path, string gen, TimeSpan limit)
        {
            State st = Load();
            if (string.IsNullOrEmpty(st.RefreshToken) || !Registered || !File.Exists(path)) return false;
            long length = new FileInfo(path).Length;
            bool genSent = (st.UploadedGen ?? "") == gen;
            if (length == st.UploadedBytes && st.FileId != null && genSent) return false;

            using (var cts = new CancellationTokenSource(limit))
            {
                CancellationToken ct = cts.Token;
                if (string.IsNullOrEmpty(st.FolderId)) st.FolderId = FindOrMakeFolder(ct);
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    if (string.IsNullOrEmpty(st.FileId)) st.FileId = FindOrMakeFile(st.FolderId, Path.GetFileName(path), ct);
                    HttpResponseMessage res;
                    if (length < OneRequestBytes && genSent)
                    {
                        byte[] data = new byte[length];
                        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        {
                            int n = 0;
                            while (n < data.Length) { int r = fs.Read(data, n, data.Length - n); if (r <= 0) break; n += r; }
                        }
                        var req = new HttpRequestMessage(new HttpMethod("PATCH"),
                            "https://www.googleapis.com/upload/drive/v3/files/" + st.FileId + "?uploadType=media")
                        { Content = new ByteArrayContent(data) };
                        req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
                        res = Send(req, ct);
                    }
                    else
                    {
                        var props = new JObject { ["machine"] = Environment.MachineName };
                        if (gen.Length > 0) props["gen"] = gen;
                        res = SendResumable(st.FileId, path, length, "text/plain", props, ct);
                    }
                    if (res.StatusCode == HttpStatusCode.NotFound && attempt == 0)
                    {
                        // the file was deleted in Drive (or the folder with it): find or make them again
                        st.FileId = null;
                        st.FolderId = FindOrMakeFolder(ct);
                        continue;
                    }
                    Check(res);
                    break;
                }
            }
            st.UploadedBytes = length;
            st.UploadedGen = gen;
            st.UploadedUtc = DateTime.UtcNow;
            Save(st);
            Log.Warn("Google Drive: diary sent (" + length + " bytes).");
            return true;
        }

        // ── reading the folder (step 4) ─────────────────────────────────────────────────────────────
        public sealed class DriveFile
        {
            public string Id, Name;
            public long Size;
            public DateTime? ModifiedUtc;
            public string Machine;   // the computer that made it (appProperties; diaries from 9.1.4)
            public long? Qsos;       // a whole copy: the QSOs in it; a diary: the QSOs on its computer; null = not said
            public string Gen;       // a diary: its "made short" mark (from 9.1.12); null = never made short
            public bool ReadsPieces; // a diary: its computer reads other diaries in pieces (DiaryPieces, 2026-12-08)
            public Dictionary<string, string> Props = new Dictionary<string, string>();   // all its labels (a profile's number, ProfileSync)
        }

        // The files in the HolyLogger Sync folder: every computer's diary (drive.file still shows them,
        // as HolyLogger made them all, on whichever computer).
        public static List<DriveFile> ListFolder(TimeSpan limit) { return ListIn(false, limit); }

        // The sync folder, or the profiles' folder inside it; found or made the first time.
        private static string FolderOf(bool profiles, CancellationToken ct)
        {
            State st = Load();
            if (string.IsNullOrEmpty(st.FolderId)) { st.FolderId = FindOrMakeFolder(ct); Save(st); }
            if (!profiles) return st.FolderId;
            if (string.IsNullOrEmpty(st.ProfilesFolderId)) { st.ProfilesFolderId = FindOrMakeFolder(ct, "Profiles", st.FolderId); Save(st); }
            return st.ProfilesFolderId;
        }

        private static List<DriveFile> ListIn(bool profiles, TimeSpan limit)
        {
            var list = new List<DriveFile>();
            State st = Load();
            if (string.IsNullOrEmpty(st.RefreshToken) || !Registered) return list;
            using (var cts = new CancellationTokenSource(limit))
            {
                string q = "'" + FolderOf(profiles, cts.Token) + "' in parents and trashed = false";
                // EVERY PAGE (2026-12-08): with the diaries in pieces a folder can pass the 1,000 files of
                // one page, and a piece left out would look missing
                string pageToken = null;
                do
                {
                JObject found = Get("https://www.googleapis.com/drive/v3/files?pageSize=1000&fields=nextPageToken,files(id,name,size,modifiedTime,appProperties)&q="
                                    + Uri.EscapeDataString(q) + (pageToken != null ? "&pageToken=" + Uri.EscapeDataString(pageToken) : ""),
                                    cts.Token).GetAwaiter().GetResult();
                pageToken = (string)found["nextPageToken"];
                if (found["files"] is JArray files)
                    foreach (JToken f in files)
                    {
                        long.TryParse((string)f["size"], out long size);
                        // Newtonsoft may already have made the time a DateTime (see SyncDiary.Pull)
                        DateTime? modified = null;
                        JToken m = f["modifiedTime"];
                        if (m != null && m.Type == JTokenType.Date) modified = m.Value<DateTime>().ToUniversalTime();
                        else if (m != null && DateTime.TryParse((string)m, System.Globalization.CultureInfo.InvariantCulture,
                                     System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out DateTime p))
                            modified = p;
                        var df = new DriveFile { Id = (string)f["id"], Name = (string)f["name"], Size = size, ModifiedUtc = modified };
                        if (f["appProperties"] is JObject ap)
                        {
                            df.Machine = (string)ap["machine"];
                            if (long.TryParse((string)ap["qsos"], out long qn)) df.Qsos = qn;
                            df.Gen = (string)ap["gen"];
                            df.ReadsPieces = (string)ap["pieces"] == "1";
                            foreach (var kv in ap) df.Props[kv.Key] = (string)kv.Value;
                        }
                        list.Add(df);
                    }
                } while (!string.IsNullOrEmpty(pageToken));
            }
            return list;
        }

        // The file from byte `offset` to its end.
        public static byte[] Download(string fileId, long offset, TimeSpan limit)
        {
            using (var cts = new CancellationTokenSource(limit))
            {
                var req = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/drive/v3/files/" + fileId + "?alt=media");
                if (offset > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(offset, null);
                HttpResponseMessage res = Check(Send(req, cts.Token));
                byte[] data = res.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                // a server that ignores the range sends the whole file: skip what was already read
                if (offset > 0 && res.StatusCode == HttpStatusCode.OK)
                    data = offset >= data.Length ? new byte[0] : data.Skip((int)offset).ToArray();
                return data;
            }
        }

        // ── big files (step 5: the whole database) ─────────────────────────────────────────────────
        //
        // A plain upload is for files up to 5 MB, so the database copy goes up in Google's "resumable"
        // way: ask for an upload address, then send 8 MB at a time, each piece tried again if the line
        // drops. Its own HttpClient, which does not follow redirects: Google answers 308 for "piece
        // received, send the next", and that must reach this code, not be followed.
        private static readonly HttpClient UploadHttp =
            new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };

        // appProperties: small labels kept on the Drive file itself (a whole copy says which computer
        // made it and how many QSOs it holds), readable in the folder listing without downloading it.
        public static void UploadLarge(string path, string name, string contentType, TimeSpan limit, JObject appProperties = null)
        {
            State st = Load();
            if (string.IsNullOrEmpty(st.RefreshToken) || !Registered) return;
            using (var cts = new CancellationTokenSource(limit))
            {
                CancellationToken ct = cts.Token;
                if (string.IsNullOrEmpty(st.FolderId)) { st.FolderId = FindOrMakeFolder(ct); Save(st); }
                string fileId = FindOrMakeFile(st.FolderId, name, ct, contentType);
                long total = new FileInfo(path).Length;
                Check(SendResumable(fileId, path, total, contentType, appProperties, ct));
            }
        }

        // The first `total` bytes of the file at `path` into the Drive file `fileId`, 8 MB at a time from
        // the disk. Only those bytes: the diary may grow while it is being sent, and what comes after is
        // sent the next time. Returns Google's last answer; an answer that is not a success (404: the
        // file is gone from Drive) comes back for the caller to deal with.
        private static HttpResponseMessage SendResumable(string fileId, string path, long total, string contentType,
                                                         JObject appProperties, CancellationToken ct)
        {
            var init = new HttpRequestMessage(new HttpMethod("PATCH"),
                "https://www.googleapis.com/upload/drive/v3/files/" + fileId + "?uploadType=resumable")
            {
                Content = new StringContent(
                    (appProperties == null ? new JObject() : new JObject { ["appProperties"] = appProperties }).ToString(Formatting.None),
                    Encoding.UTF8, "application/json")
            };
            init.Headers.Add("X-Upload-Content-Type", contentType);
            init.Headers.Add("X-Upload-Content-Length", total.ToString());
            HttpResponseMessage started = Send(init, ct);
            if (!started.IsSuccessStatusCode) return started;
            Uri session = started.Headers.Location;
            if (session == null) throw new Exception("Google Drive gave no upload address.");

            const int Piece = 8 * 1024 * 1024;   // a multiple of 256 KB, as Google asks
            var buf = new byte[(int)Math.Min(Piece, Math.Max(total, 1))];
            HttpResponseMessage res = started;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                long pos = 0;
                int stuck = 0;
                while (pos < total)
                {
                    fs.Position = pos;
                    int n = 0, want = (int)Math.Min(buf.Length, total - pos);
                    while (n < want) { int r = fs.Read(buf, n, want - n); if (r <= 0) break; n += r; }
                    if (n < want) throw new Exception("the file became shorter while it was being sent.");

                    for (int attempt = 0; ; attempt++)
                    {
                        var put = new HttpRequestMessage(HttpMethod.Put, session) { Content = new ByteArrayContent(buf, 0, n) };
                        put.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(pos, pos + n - 1, total);
                        try { res = UploadHttp.SendAsync(put, ct).GetAwaiter().GetResult(); }
                        catch (Exception) when (attempt < 3 && !ct.IsCancellationRequested) { Thread.Sleep(3000 * (attempt + 1)); continue; }
                        int code = (int)res.StatusCode;
                        if (code == 308 || code == 200 || code == 201) break;
                        if (code >= 500 && attempt < 3) { Thread.Sleep(3000 * (attempt + 1)); continue; }
                        Check(res);
                    }

                    if ((int)res.StatusCode != 308) { pos = total; break; }
                    // "Range: bytes=0-N" = what Google has so far; carry on from there
                    long had = pos;
                    if (res.Headers.TryGetValues("Range", out IEnumerable<string> rv))
                    {
                        string r = rv.First();
                        if (long.TryParse(r.Substring(r.LastIndexOf('-') + 1), out long last)) pos = last + 1;
                    }
                    stuck = pos == had ? stuck + 1 : 0;
                    if (stuck >= 3) throw new Exception("Google Drive stopped taking the file.");
                }
            }
            return res;
        }

        // The whole file, written to `path` as it arrives (never all in memory), telling `progress`
        // how far it has got: (bytes so far, bytes in all - or -1 when Google did not say).
        // offset > 0: from that byte to the end (a diary read on from where it was left).
        public static void DownloadToFile(string fileId, string path, Action<long, long> progress, TimeSpan limit, long offset = 0,
                                          bool append = false, bool limitIsSilence = false)
        {
            // limitIsSilence: the limit starts again with everything that arrives
            using (var cts = new CancellationTokenSource(limit))
            {
                CancellationToken ct = cts.Token;
                var req = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/drive/v3/files/" + fileId + "?alt=media");
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", AccessToken(ct));
                if (offset > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(offset, null);
                using (HttpResponseMessage res = Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).GetAwaiter().GetResult())
                {
                    Check(res);
                    // a server that ignores the range sends the whole file: what was already read is skipped
                    long skip = offset > 0 && res.StatusCode == HttpStatusCode.OK ? offset : 0;
                    long total = res.Content.Headers.ContentLength ?? -1;
                    using (Stream s = res.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                    using (var f = append ? new FileStream(path, FileMode.Append, FileAccess.Write) : File.Create(path))
                    {
                        var buf = new byte[1024 * 1024];
                        long done = 0;
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (limitIsSilence) cts.CancelAfter(limit);
                            SyncWork.DataMoved();
                            int from = 0;
                            if (skip > 0) { from = (int)Math.Min(skip, n); skip -= from; }
                            if (n > from) f.Write(buf, from, n - from);
                            done += n;
                            progress?.Invoke(done, total);
                        }
                    }
                }
            }
        }

        // The sync folder; or, given a parent, a folder of that name inside it (the profiles' folder).
        private static string FindOrMakeFolder(CancellationToken ct, string name = FolderName, string parentId = null)
        {
            string q = "name = '" + name + "' and mimeType = 'application/vnd.google-apps.folder' and trashed = false"
                       + (parentId != null ? " and '" + parentId + "' in parents" : "");
            JObject found = Get("https://www.googleapis.com/drive/v3/files?orderBy=createdTime&fields=files(id)&q=" + Uri.EscapeDataString(q), ct).GetAwaiter().GetResult();
            var files = (JArray)found["files"];
            if (files != null && files.Count > 0) return (string)files[0]["id"];
            var meta = new JObject { ["name"] = name, ["mimeType"] = "application/vnd.google-apps.folder" };
            if (parentId != null) meta["parents"] = new JArray(parentId);
            JObject made = PostJson("https://www.googleapis.com/drive/v3/files?fields=id", meta, ct);
            return (string)made["id"];
        }

        private static string FindOrMakeFile(string folderId, string name, CancellationToken ct, string mimeType = "text/plain")
        {
            string q = "name = '" + name + "' and '" + folderId + "' in parents and trashed = false";
            JObject found = Get("https://www.googleapis.com/drive/v3/files?fields=files(id)&q=" + Uri.EscapeDataString(q), ct).GetAwaiter().GetResult();
            var files = (JArray)found["files"];
            if (files != null && files.Count > 0) return (string)files[0]["id"];
            JObject made = PostJson("https://www.googleapis.com/drive/v3/files?fields=id",
                new JObject { ["name"] = name, ["parents"] = new JArray(folderId), ["mimeType"] = mimeType }, ct);
            return (string)made["id"];
        }

        // ── the plumbing ────────────────────────────────────────────────────────────────────────────
        private static string AccessToken(CancellationToken ct)
        {
            if (_access != null && DateTime.UtcNow < _accessUntil) return _access;
            JObject tok = PostForm("https://oauth2.googleapis.com/token", new Dictionary<string, string>
            {
                ["refresh_token"] = Load().RefreshToken,
                ["client_id"] = _clientId,
                ["client_secret"] = _clientSecret,
                ["grant_type"] = "refresh_token",
            }, ct).GetAwaiter().GetResult();
            _access = (string)tok["access_token"];
            _accessUntil = DateTime.UtcNow.AddSeconds(((int?)tok["expires_in"] ?? 3600) - 120);
            return _access;
        }

        private static HttpResponseMessage Send(HttpRequestMessage req, CancellationToken ct)
        {
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", AccessToken(ct));
            return Http.SendAsync(req, ct).GetAwaiter().GetResult();
        }

        private static async Task<JObject> Get(string url, CancellationToken ct)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", AccessToken(ct));
            HttpResponseMessage res = await Http.SendAsync(req, ct).ConfigureAwait(false);
            return JObject.Parse(await Check(res).Content.ReadAsStringAsync().ConfigureAwait(false));
        }

        private static JObject PostJson(string url, JObject body, CancellationToken ct)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url)
            { Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json") };
            HttpResponseMessage res = Send(req, ct);
            return JObject.Parse(Check(res).Content.ReadAsStringAsync().GetAwaiter().GetResult());
        }

        private static async Task<JObject> PostForm(string url, Dictionary<string, string> form, CancellationToken ct)
        {
            HttpResponseMessage res = await Http.PostAsync(url, new FormUrlEncodedContent(form), ct).ConfigureAwait(false);
            string text = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
            {
                // a refresh token Google no longer accepts (taken back in the account, or a test-mode sign-in
                // that ran out) means signed out - he is asked again instead of failing every minute
                if (text.Contains("invalid_grant")) { Save(new State()); _access = null; }
                throw new Exception("Google refused (" + (int)res.StatusCode + "): " + text);
            }
            return JObject.Parse(text);
        }

        private static HttpResponseMessage Check(HttpResponseMessage res)
        {
            if (res.IsSuccessStatusCode) return res;
            string text = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            throw new Exception("Google Drive answered " + (int)res.StatusCode + ": " + (text.Length > 300 ? text.Substring(0, 300) : text));
        }

        private static string ReadRequest(NetworkStream stream)
        {
            var buf = new byte[8192];
            var sb = new StringBuilder();
            stream.ReadTimeout = 10000;
            while (!sb.ToString().Contains("\r\n\r\n"))
            {
                int n = stream.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                sb.Append(Encoding.ASCII.GetString(buf, 0, n));
                if (sb.Length > 65536) break;
            }
            return sb.ToString();
        }

        private static Dictionary<string, string> ParseQuery(string request)
        {
            var map = new Dictionary<string, string>();
            string first = request.Split('\n')[0];              // GET /?code=...&state=... HTTP/1.1
            int q = first.IndexOf('?');
            int sp = first.LastIndexOf(' ');
            if (q < 0 || sp <= q) return map;
            foreach (string pair in first.Substring(q + 1, sp - q - 1).Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq > 0) map[Uri.UnescapeDataString(pair.Substring(0, eq))] = Uri.UnescapeDataString(pair.Substring(eq + 1).Replace('+', ' '));
            }
            return map;
        }

        private static void Answer(NetworkStream stream, string text)
        {
            string html = "<html><head><meta charset=\"utf-8\"><title>HolyLogger</title></head>"
                + "<body style=\"font-family:Segoe UI,Arial;font-size:20px;margin:60px\">" + WebUtility.HtmlEncode(text) + "</body></html>";
            byte[] body = Encoding.UTF8.GetBytes(html);
            byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: "
                + body.Length + "\r\nConnection: close\r\n\r\n");
            stream.Write(head, 0, head.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        private static byte[] RandomBytes(int n)
        {
            var b = new byte[n];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return b;
        }

        private static string Base64Url(byte[] b)
        {
            return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }

    // The Google Drive folder, as the diary pieces use it. GoogleDrive.Drive is the real one; the sync
    // simulation (HolyLogger.Tests) has one of its own in memory.
    public interface ISyncDrive
    {
        List<GoogleDrive.DriveFile> List();
        string Create(string name, byte[] data, IDictionary<string, string> props);   // the new file's id
        void Replace(string fileId, byte[] data);
        void SetProps(string fileId, IDictionary<string, string> props);
        void ReadTo(string fileId, long offset, string path, bool append);              // from offset to its end
        void Delete(string fileId);
    }

    // ── THE DIARY IN PIECES ON GOOGLE DRIVE (2026-12-08) ─────────────────────────────────────────────
    //
    // Google Drive cannot add to the end of a file, so the diary went up WHOLE after every change: a
    // friend's 561 MB diary was sent again after each QSO he logged. Now Drive holds it in pieces of
    // 1 MB - <id>.<mark>.<piece size>.<00000>.diarypart, <mark> being the diary's "made short" mark (0 =
    // never made short). Piece k is bytes k*size to (k+1)*size of the diary on its own computer, cut anywhere, even
    // in a line. A full piece is sent once and never again; only the last piece, still filling, is sent
    // again when it grew. Nothing is ever glued on Drive: a reading computer takes the pieces in order
    // from the place it reached, which gives exactly the bytes of the whole diary - so the place it keeps
    // (sync_read_<id>.diary) means the same whether it read whole or in pieces.
    //
    // THE WHOLE FILE GOES UP ONCE, when it is not in the folder yet, AND NEVER AGAIN (his decision, 2026-12-26: "every
    // new contact is going to be uploaded, and that's it"). It used to go up again after every QSO while any other
    // computer in the folder looked like an older version, which reads only <id>.diary: 84 MB for one line, four times
    // in four minutes. A computer with a HolyLogger older than 2026-12-08 gets nothing new until it is updated; then it
    // goes on from the place it reached. The mark "pieces" = "1" is still put on, for versions that look for it.
    // A computer that reads chooses, for each other computer, the newest mark, and for the same mark
    // whichever of the whole file or the pieces holds more.
    public static class DiaryPieces
    {
        // 1 MB: a minute with a new QSO sends at most this much (the last piece). The size is written in
        // every piece's NAME, and a reader takes it from there, never from its own copy of this number -
        // so a later version may choose another size and still read, and be read by, this one. The sync
        // simulation sets it to a few hundred bytes, so its diaries are cut into many pieces, mostly in
        // the middle of a line.
        public static long PieceBytes { get; internal set; } = 1024L * 1024;
        const string Ext = ".diarypart";
        // <computer>.<mark>.<piece size>.<number>.diarypart
        static readonly System.Text.RegularExpressions.Regex PieceName =
            new System.Text.RegularExpressions.Regex("^([^.]+)\\.([0-9]+)\\.([0-9]+)\\.([0-9]{5})\\.diarypart$");

        static string Token(string gen) { return string.IsNullOrEmpty(gen) ? "0" : gen; }
        static string GenOf(string token) { return token == "0" ? "" : token; }

        public static string NameOf(string computerId, string gen, int k)
        {
            return computerId + "." + Token(gen) + "." + PieceBytes + "." + k.ToString("00000") + Ext;
        }

        static bool TryPiece(string name, out string id, out string token, out long unit, out int k)
        {
            id = token = null; k = -1; unit = 0;
            var m = PieceName.Match(name ?? "");
            if (!m.Success || !long.TryParse(m.Groups[3].Value, out unit) || unit <= 0) return false;
            id = m.Groups[1].Value; token = m.Groups[2].Value; k = int.Parse(m.Groups[4].Value);
            return true;
        }

        // The computer a file in the folder belongs to; null for a file that is none of ours.
        static string ComputerOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (TryPiece(name, out string id, out _, out _, out _)) return id;
            foreach (string ext in new[] { ".diary", ".dump", ".snapshot" })
                if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return name.Substring(0, name.Length - ext.Length);
            return null;
        }

        // SENDING. Marks this computer's own .diary, sends the pieces that changed (in order, so a reader
        // never sees a piece before the full ones in front of it), takes away pieces of an older mark,
        // and sends the whole diary only when it is not in the folder yet. true = something was sent.
        public static bool Send(ISyncDrive drive, List<GoogleDrive.DriveFile> files, string path, string myId, string gen, Func<bool> sendWhole)
        {
            bool sent = false;
            var mine = files.FirstOrDefault(f => f.Name == myId + ".diary");
            if (mine != null && !mine.ReadsPieces)
                drive.SetProps(mine.Id, new Dictionary<string, string> { ["pieces"] = "1" });

            long length = File.Exists(path) ? new FileInfo(path).Length : 0;
            int count = (int)((length + PieceBytes - 1) / PieceBytes);
            string token = Token(gen);
            var pieces = new List<KeyValuePair<int, GoogleDrive.DriveFile>>();
            var stale = new List<GoogleDrive.DriveFile>();
            foreach (var f in files)
            {
                if (!TryPiece(f.Name, out string id, out string t, out long unit, out int k) || id != myId) continue;
                // the same piece twice (made again while Drive did not list it yet): the bigger one stays.
                // A piece of another mark or another piece size is old: it goes.
                bool current = t == token && unit == PieceBytes && k < count;
                var twin = pieces.Where(p => p.Key == k).Select(p => p.Value).FirstOrDefault();
                if (current && twin == null) pieces.Add(new KeyValuePair<int, GoogleDrive.DriveFile>(k, f));
                else if (current && f.Size > twin.Size)
                {
                    stale.Add(twin);
                    pieces.RemoveAll(p => p.Key == k);
                    pieces.Add(new KeyValuePair<int, GoogleDrive.DriveFile>(k, f));
                }
                else stale.Add(f);
            }
            if (count > 0)
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    for (int k = 0; k < count; k++)
                    {
                        long want = Math.Min(PieceBytes, length - k * PieceBytes);
                        var have = pieces.Where(p => p.Key == k).Select(p => p.Value).FirstOrDefault();
                        if (have != null && have.Size == want) continue;
                        var data = new byte[want];
                        fs.Position = k * PieceBytes;
                        int n = 0;
                        while (n < data.Length) { int r = fs.Read(data, n, data.Length - n); if (r <= 0) break; n += r; }
                        if (n < data.Length) Array.Resize(ref data, n);
                        if (have == null) drive.Create(NameOf(myId, gen, k), data, new Dictionary<string, string> { ["machine"] = Environment.MachineName });
                        else drive.Replace(have.Id, data);
                        sent = true;
                    }
            foreach (var f in stale) drive.Delete(f.Id);
            // THE WHOLE FILE LAST (2026-12-09): for older versions, and so that there is one to mark. It
            // is big and slow; sent first, it took all of the few seconds the program has when closing,
            // and the small pieces were never sent (his close waited 11 s on 81 MB, then gave up).
            if (mine == null)
                sent |= sendWhole();
            return sent;
        }

        // WHAT TO READ of one other computer's diary.
        public sealed class Source
        {
            public string Computer, Gen;
            public long Size;
            public bool InPieces;
            public List<KeyValuePair<string, long>> Parts = new List<KeyValuePair<string, long>>();   // file id, its first byte in the diary
            public string FileName { get { return Computer + ".diary"; } }
        }

        public static List<Source> Sources(List<GoogleDrive.DriveFile> files, string myId)
        {
            var result = new List<Source>();
            var ids = files.Select(f => ComputerOf(f.Name)).Where(x => x != null && x != myId).Distinct().ToList();
            foreach (string id in ids)
            {
                var choices = new List<Source>();
                var whole = files.FirstOrDefault(f => f.Name == id + ".diary");
                if (whole != null)
                {
                    var s = new Source { Computer = id, Gen = whole.Gen ?? "", Size = whole.Size };
                    s.Parts.Add(new KeyValuePair<string, long>(whole.Id, 0));
                    choices.Add(s);
                }
                // the pieces of one mark and one piece size go together
                var sets = new Dictionary<string, List<KeyValuePair<int, GoogleDrive.DriveFile>>>();
                var setOf = new Dictionary<string, KeyValuePair<string, long>>();   // set -> its mark token, its piece size
                foreach (var f in files)
                {
                    if (!TryPiece(f.Name, out string pid, out string t, out long unit, out int k) || pid != id) continue;
                    string key = t + "." + unit;
                    if (!sets.TryGetValue(key, out var list)) { sets[key] = list = new List<KeyValuePair<int, GoogleDrive.DriveFile>>(); setOf[key] = new KeyValuePair<string, long>(t, unit); }
                    list.Add(new KeyValuePair<int, GoogleDrive.DriveFile>(k, f));
                }
                foreach (var kv in sets)
                {
                    long unit = setOf[kv.Key].Value;
                    // the pieces in order from the first, as far as they run on without a gap: a piece
                    // short of the piece size is the last one that counts (the next may not be all there
                    // yet). Piece k starts at byte k x piece size - the size its NAME gives.
                    var s = new Source { Computer = id, Gen = GenOf(setOf[kv.Key].Key), InPieces = true };
                    // the same piece twice: each is the start of the same bytes, so the bigger one is right
                    var byK = kv.Value.GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.Value.Size).First().Value);
                    for (int k = 0; byK.TryGetValue(k, out var piece); k++)
                    {
                        if (piece.Size > unit) break;   // cannot be: never read past it
                        s.Parts.Add(new KeyValuePair<string, long>(piece.Id, k * unit));
                        s.Size = k * unit + piece.Size;
                        if (piece.Size < unit) break;
                    }
                    if (s.Parts.Count > 0) choices.Add(s);
                }
                if (choices.Count == 0) continue;
                // both there with the same bytes: the pieces (2026-12-14) - a cut line costs one piece, not all
                result.Add(choices.OrderByDescending(c => c.Gen, StringComparer.Ordinal).ThenByDescending(c => c.Size)
                                  .ThenByDescending(c => c.InPieces).First());
            }
            return result;
        }

        // The diary's bytes from `offset` on, into `part` (the pieces one after the other).
        public static void Fetch(ISyncDrive drive, Source src, long offset, string part)
        {
            bool first = true;
            if (File.Exists(part)) File.Delete(part);
            for (int i = 0; i < src.Parts.Count; i++)
            {
                long start = src.Parts[i].Value;
                long end = i + 1 < src.Parts.Count ? src.Parts[i + 1].Value : long.MaxValue;
                if (end <= offset) continue;
                drive.ReadTo(src.Parts[i].Key, Math.Max(0, offset - start), part, !first);
                first = false;
                if (!src.InPieces) break;
            }
            if (first) File.WriteAllBytes(part, new byte[0]);
        }
    }
}
