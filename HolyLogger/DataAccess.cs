using HolyParser;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace HolyLogger
{
    // ONE FIELD OF ONE CONTACT, AS THE LOG FIXER FOUND IT AND AS IT LEFT IT.
    //
    // Field is the name the operator READS at the top of the column - "Country", "DX Locator" - and
    // not the name of the database column or of the property. What is being kept here is a sentence
    // he will be shown a year from now, and "dx_locator" is not a word he ever typed.
    public class FixNote
    {
        public int QsoId;
        public string When;    // "yyyyMMdd HHmm", UTC, the moment Fix was pressed
        public string Field;
        public string Was;
        public string Now;
    }

    public class DataAccess
    {
        // Private static instance variable to hold the single instance of the class.
        private static DataAccess instance;
        private SQLiteConnection con = null;
        string dbPath = "";

        // Serializes every access to the single SQLite connection. The connection is not safe for
        // concurrent use, and it is touched from the UI thread, the UDP logging threads and the ADIF
        // import worker. Every public method takes this lock; it is re-entrant, so a public method
        // that calls another (e.g. Insert -> GetTopQSOs) is fine. The lock is only ever taken inside
        // DataAccess, so it cannot deadlock against outer locks held by callers.
        private readonly object _dbLock = new object();
        private static readonly object _instanceLock = new object();

        public bool SchemaHasChanged { get; set; }

        // The log currently loaded in the log table. New QSOs are stored under this log.
        // NO LOG IS OPEN - a real state, not an error: the operator may delete or close every log they
        // have, and the program then holds nothing open rather than adopting a log they did not choose.
        //
        // It is -1 and not 0 because the two must not be confused at startup. 0 is what the saved
        // setting reads when it was NEVER set - an upgrade from a version before this - and that user
        // must go on getting their first log opened for them. -1 can only have been written by closing
        // a log deliberately, and that choice is kept across a restart.
        public const long NoLogId = -1;

        public long ActiveLogId { get; set; }

        // Everything that needs a log asks this first. A query scoped to a log id that matches no row
        // returns nothing, which is the truthful answer to "what is in the log" when there is no log.
        public bool HasActiveLog => ActiveLogId > 0;

        // OPENING THE DATABASE IS ALLOWED TO FAIL FOR A MOMENT, AND ONLY FOR A MOMENT.
        //
        // Straight after an installation the very first launch met "attempt to write a readonly
        // database", HolyLogger showed it and SHUT ITSELF DOWN; starting it again worked. The
        // installer ships a logDB.db into the same folder the live database lives in, so for a second
        // or two after it finishes the file is still the installer's - being replaced, or held, or not
        // yet given the operator's own permissions. Trying once and giving up turned a two-second
        // condition into a program that appeared broken on the day it was installed.
        //
        // So: try, wait, try again - five times across about four seconds. A fault that is real (a
        // missing folder, a corrupt file, a genuinely read-only disk) still fails, only four seconds
        // later, which nobody minds. Each attempt is recorded, so a log from an operator this happens
        // to shows how long it took rather than nothing at all.
        //
        // The waits are deliberately not equal: the common case clears almost at once, and a first
        // wait of a quarter second keeps that case fast.
        private static readonly int[] OpenRetryWaitsMs = { 250, 500, 1000, 2000 };

        private void OpenWithRetry()
        {
            Exception last = null;

            for (int attempt = 0; attempt <= OpenRetryWaitsMs.Length; attempt++)
            {
                try
                {
                    // AND IF IT IS SIMPLY MARKED READ-ONLY, UNMARK IT. An installer can leave the
                    // attribute set on a file it laid down, and no amount of waiting clears that.
                    // HolyLogger's own log database is never meant to be read-only, so there is
                    // nothing to weigh up: it is put right and recorded.
                    try
                    {
                        if (File.Exists(dbPath))
                        {
                            var attrs = File.GetAttributes(dbPath);
                            if ((attrs & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                            {
                                File.SetAttributes(dbPath, attrs & ~FileAttributes.ReadOnly);
                                Log.Warn("The log database was marked read-only; the mark has been removed.");
                            }
                        }
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }

                    if (con != null)
                    {
                        try { con.Dispose(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                        con = null;
                    }

                    var opening = new SQLiteConnection(@"DataSource = " + dbPath + @";Version=3");
                    opening.Open();

                    // OPENING IS NOT THE TEST. SQLite opens a file it cannot write to perfectly
                    // happily and only complains at the first write - which would be some later
                    // innocent-looking operation, long past the point where retrying is possible.
                    // So the write is done here, deliberately, while there is still something to do
                    // about it: a transaction that is opened and immediately rolled back changes
                    // nothing and proves the file and its folder will take a write.
                    using (var probe = opening.BeginTransaction())
                    {
                        using (var cmd = new SQLiteCommand(
                            "CREATE TABLE IF NOT EXISTS holy_write_probe (x INTEGER)", opening, probe))
                            cmd.ExecuteNonQuery();
                        probe.Rollback();
                    }

                    con = opening;
                    BigChangeWatch.Attach(con);   // names the code behind 1,000+ QSO changes at once (Log.cs)
                    if (attempt > 0)
                        Log.Warn("The log database opened on attempt " + (attempt + 1)
                                 + " - it was busy or read-only until then.");
                    return;
                }
                catch (Exception ex)
                {
                    last = ex;
                    if (attempt == OpenRetryWaitsMs.Length) break;

                    Log.Warn("The log database could not be opened (attempt " + (attempt + 1) + " of "
                             + (OpenRetryWaitsMs.Length + 1) + "): " + ex.Message + " - waiting "
                             + OpenRetryWaitsMs[attempt] + " ms.");
                    System.Threading.Thread.Sleep(OpenRetryWaitsMs[attempt]);
                }
            }

            throw last ?? new Exception("the database could not be opened");
        }

        // -- A TEMPORARY COPY OF A DATABASE (DatabaseToAdif) --------------------------------------
        // A second database beside the open one: no daily backup, and never the shared instance.
        // The file is brought up to date by the program's own steps, so it must be a copy.
        internal static DataAccess OpenTemporaryCopy(string file) => new DataAccess(file);

        private DataAccess(string temporaryCopy)
        {
            dbPath = temporaryCopy;
            try
            {
                OpenWithRetry();
                UpdateSchema();
            }
            catch { CloseTemporaryCopy(); throw; }
        }

        // NOT Close(): that one also lets go of the program's own open database.
        internal void CloseTemporaryCopy()
        {
            lock (_dbLock) { con?.Dispose(); con = null; }
        }

        // QSOs from before the logs existed, or whose log is gone, get a log so that they are not
        // left out. For a temporary copy only.
        internal void PutStrayQsosInALog(string name)
        {
            const string Stray = " WHERE log_id IS NULL OR log_id NOT IN (SELECT Id FROM logs)";
            lock (_dbLock)
            {
                using (var count = new SQLiteCommand("SELECT count(*) FROM qso" + Stray, con))
                    if (Convert.ToInt32(count.ExecuteScalar()) == 0) return;
                long id = CreateLog(name, "");
                using (var move = new SQLiteCommand("UPDATE qso SET log_id = " + id + Stray, con))
                    move.ExecuteNonQuery();
            }
        }

        private DataAccess()
        {
            try
            {

                //string executable = System.Reflection.Assembly.GetExecutingAssembly().Location;
                //string path = (System.IO.Path.GetDirectoryName(executable));
                //AppDomain.CurrentDomain.SetData("DataDirectory", path);

                System.Reflection.Assembly assembly = System.Reflection.Assembly.GetExecutingAssembly();
                System.Diagnostics.FileVersionInfo fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(assembly.Location);
                string company = fvi.CompanyName;
                string product = fvi.ProductName;
                string ApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

                dbPath = Path.Combine(ApplicationData, company, product, "logDB.db");

                SchemaHasChanged = false;

                Directory.CreateDirectory(Path.GetDirectoryName(dbPath));

                // Daily rotating backup, taken before the database is opened or touched in any
                // way, so even a backup of an already-corrupted-by-us session is impossible.
                // TIMED, part by part (2026-11-25): opening the database took ~900 ms of the start on
                // an 11,006-QSO log, more than reading the QSOs, and nothing said which part.
                var openClock = System.Diagnostics.Stopwatch.StartNew();
                var openParts = new System.Text.StringBuilder();
                long openLapAt = 0;
                Action<string> openLap = part =>
                {
                    long at = openClock.ElapsedMilliseconds;
                    openParts.Append(openParts.Length == 0 ? "" : ", ").Append(part).Append(' ').Append(at - openLapAt);
                    openLapAt = at;
                };

                BackupDatabaseDaily();
                openLap("daily backup");

                OpenWithRetry();
                openLap("open");

                BackupBeforeLogsMigration();   // one-time safety copy before the logs-schema upgrade
                openLap("migration backup");
                UpdateSchema();
                openLap("schema");
                if (_dailyCopiedNow) _qsosAtOpen = CountOrMinusOne(con, "qso");
                Log.Warn("DATABASE opened in " + openClock.ElapsedMilliseconds + " ms (" + openParts + ")");

            }
            catch (Exception e)
            {
                // RECORDED. This is the one failure that stops the program dead - MainWindow shows it
                // and shuts down - and it was the only one that never reached the log, so the file an
                // operator is asked to send said nothing about the thing he was complaining of.
                Log.Warn("Could not open the log database at " + dbPath + " - " + e.GetType().Name
                         + ": " + e.Message);
                throw new Exception("Failed to connect to DB: " + e.Message);
            }
            
        }

        // -- A LOST LOG IS OFFERED BACK --------------------------------------------------------
        //
        // WHAT HAPPENED. Every installer up to 8.9.0 laid an empty logDB.db into
        // %LOCALAPPDATA%\4Z1KD\HolyLogger - the folder the operator's own log lives in - and
        // Windows Installer therefore owned that file. Installing a newer version uninstalls the old
        // one first, and an uninstall deletes the files it installed. So the update deleted the log:
        // nine thousand contacts on the machine of the operator who reported it. HolyLogger then
        // found no database, made an empty one, counted no logs in it, and could not tell him from a
        // man who had never run the program - so it asked him to create his first log. He was left
        // believing his logging life had gone.
        //
        // The installer stopped shipping that file in August, but every operator still on an older
        // version carries the fault with him: it fires on the day he updates.
        //
        // WHAT HAPPENS NOW. The daily backups are HolyLogger's own and no installer has ever touched
        // them. When the database holds nothing - a missing one is made empty on opening - the newest
        // backup that has QSOs in it is OFFERED: MainWindow.OfferToPutTheLogBack asks, Yes or No.
        //
        // IT USED TO BE DONE WITHOUT ASKING, and that brought back 139,890 QSOs an operator had just
        // deleted himself (4Z1TL, 2026-12-30). His rule: an action like this needs the user's yes,
        // whatever the reason. A No is remembered inside the database, so a database lost later - a
        // new file, without the mark - is asked about again.
        //
        // A GENUINELY NEW OPERATOR IS UNTOUCHED. He has no Backups folder, so nothing is found and
        // nothing is asked, and he gets the first-log window exactly as before.

        // THE OTHER SHAPE OF THE SAME FAULT: the file is there and there is nothing in it. That is
        // what an installer REPLACING the database rather than deleting it leaves behind - the empty
        // 13 KB one it used to ship - and it looks to the program exactly like a new install.
        //
        // NOT A CONTACT IN THE WHOLE DATABASE is the test, and the logs are not counted at all. It
        // used to want both at nought, and that missed the very operator this was written for: the
        // one who had already been asked to create a log and had done it. His database then holds one
        // empty log, which is not nought, and his nine thousand contacts sat in the Backups folder
        // with nothing coming to fetch them.
        //
        // A LOG WITH NO QSOS IN IT IS NOT ENOUGH ON ITS OWN. The database has to hold no contacts
        // anywhere, this machine must have run HolyLogger before, and there must be a backup with
        // real contacts in it. An operator with two logs who empties one still has the other's QSOs,
        // so nothing happens to him; a new operator has no backups, so nothing happens to him either.
        internal string BackupToOffer()
        {
            lock (_dbLock)
            {
                try
                {
                    if (con == null) return null;
                    using (var cmd = new SQLiteCommand("SELECT EXISTS (SELECT 1 FROM qso)", con))
                        if (Convert.ToInt32(cmd.ExecuteScalar()) != 0) return null;
                    if (GetDbState(PutBackDeclined).Length > 0) return null;
                    return NewestBackupWithQsos();
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
            }
        }

        private const string PutBackDeclined = "put_back_declined";

        // He said No. The same question is not asked at every start; Backups & Restore is there for later.
        internal void DoNotOfferAgain(string backup)
        {
            SetDbState(PutBackDeclined, Path.GetFileName(backup));
            Log.Warn("The log database held no QSOs. " + Path.GetFileName(backup) + " was offered, and the answer was No.");
        }

        // He said Yes: the backup goes in, and the QSOs logged after it too. null = done, else what went wrong.
        internal string PutTheLogBack(string backup)
        {
            lock (_dbLock)
            {
                RestoreResult r = RestoreFromBackup(backup, SafetyCopyName("restore"));
                if (!r.Ok) return r.Error ?? "unknown error";
                try
                {
                    if (con == null) OpenWithRetry();
                    BackupBeforeLogsMigration();
                    UpdateSchema();        // the backup may be from an older version
                }
                catch (Exception ex) { Log.Warn("The backup put back could not be opened: " + ex.Message); return ex.Message; }
                try { AddSavedContacts(ContactBackup.NotIn(backup)); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                Log.Warn("The log database held no QSOs. " + Path.GetFileName(backup) + " was put back; the answer was Yes.");
                return null;
            }
        }

        // HAS THIS MACHINE RUN HOLYLOGGER BEFORE? A backup is proof that it has: they are made on the
        // program's own start, one a day, and no installer has ever owned or touched them. So a
        // database with nothing in it and a Backups folder with something in it is not a new
        // operator - it is an old one whose file has just been lost.
        public bool HasBeenUsedBefore
        {
            get
            {
                try
                {
                    string dir = BackupsFolder;
                    if (!Directory.Exists(dir)) return false;

                    return Directory.GetFiles(dir, "logDB-????-??-??.db").Length > 0
                        || Directory.GetFiles(dir, BackupNowPattern).Length > 0
                        || Directory.GetFiles(dir, "logDB.db.pre-*.bak").Length > 0;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
            }
        }

        // The newest daily backup that actually holds contacts. Newest first, and the first one with
        // QSOs in it wins: a backup taken the morning after the log was lost holds nothing, and
        // putting THAT back would be no better than the empty file it replaced.
        private string NewestBackupWithQsos()
        {
            try
            {
                string dir = BackupsFolder;
                if (!Directory.Exists(dir)) return null;

                var candidates = Directory.GetFiles(dir, "logDB-????-??-??.db")
                                          .Concat(Directory.GetFiles(dir, BackupNowPattern))
                                          .Concat(Directory.GetFiles(dir, "logDB.db.pre-*.bak"))
                                          .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
                                          .ToList();

                foreach (string file in candidates)
                {
                    if (QsosIn(file) > 0) return file;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            return null;
        }

        // Opened read-only, so a backup this cannot make sense of is passed over rather than changed.
        internal static int QsosIn(string file)
        {
            try
            {
                using (var probe = new SQLiteConnection(@"DataSource = " + file + @";Version=3;Read Only=True"))
                {
                    probe.Open();
                    return CountOrMinusOne(probe, "qso");
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return -1; }
        }

        // -1 for "the question could not be asked" - a table that is not there, a file that is not a
        // database - which is never mistaken for the nought that means "empty".
        private static int CountOrMinusOne(SQLiteConnection connection, string table)
        {
            try
            {
                using (var cmd = new SQLiteCommand("SELECT count(*) FROM " + table, connection))
                    return Convert.ToInt32(cmd.ExecuteScalar());
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return -1; }
        }

        // "HAS ANYTHING THAT MOVES A CALLSIGN BEEN WRITTEN?"
        //
        // Counted so that a screen holding a lookup built from the log - the cluster's set of worked
        // callsigns, the duplicate check's per-station index - can tell in one comparison whether its
        // answer is still good, without walking 28,454 QSOs to find out.
        //
        // Bumped by the writes that can add a QSO, remove one, move one between logs, or change the
        // callsigns on one. Deliberately NOT by the confirmation marks, the upload-queue flags or the
        // entity-code backfill: none of those can change who was worked, so making the caches rebuild
        // after a LoTW check would be work for nothing.
        //
        // Every edit in the program funnels through Update() - the main form, the Log Workshop grid, the
        // QSO editor, the Log Fixer - which is what makes this a reliable signal rather than a hopeful
        // one. It is the reason the caches those callers refused to keep are safe to keep now.
        private static long _contentVersion;

        public static long ContentVersion
        {
            get { return System.Threading.Interlocked.Read(ref _contentVersion); }
        }

        private static void BumpContentVersion()
        {
            System.Threading.Interlocked.Increment(ref _contentVersion);
        }

        // PER-LOG STATE. Everything a confirmation service remembers about a log - what it last reported,
        // which countries it confirmed, how far the incremental download has got - belongs to THAT log
        // and nothing else. It used to live in the application settings, one copy shared by every log,
        // so opening a second log showed the first one's figures as if they were its own: a brand new
        // log claimed 5,936 confirmations at LoTW before it had ever been checked.
        //
        // A key/value table rather than columns, because each service keeps a different handful of
        // values and they change as services are added. An ABSENT key is the honest answer "this log has
        // never been checked", which the caller can show as such instead of borrowing someone else's
        // number.
        public string GetLogState(long logId, string key)
        {
            if (logId <= 0 || string.IsNullOrEmpty(key)) return string.Empty;
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return string.Empty;
                try
                {
                    using (var cmd = new SQLiteCommand("SELECT value FROM log_state WHERE log_id = @l AND key = @k", con))
                    {
                        cmd.Parameters.AddWithValue("@l", logId);
                        cmd.Parameters.AddWithValue("@k", key);
                        object v = cmd.ExecuteScalar();
                        return v == null || v == DBNull.Value ? string.Empty : v.ToString();
                    }
                }
                catch (Exception ex) { Log.Swallow(ex); return string.Empty; }
            }
        }

        public void SetLogState(long logId, string key, string value)
        {
            if (logId <= 0 || string.IsNullOrEmpty(key)) return;
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return;
                try
                {
                    using (var cmd = new SQLiteCommand(
                        "INSERT OR REPLACE INTO log_state (log_id, key, value) VALUES (@l, @k, @v)", con))
                    {
                        cmd.Parameters.AddWithValue("@l", logId);
                        cmd.Parameters.AddWithValue("@k", key);
                        cmd.Parameters.AddWithValue("@v", (object)value ?? string.Empty);
                        cmd.ExecuteNonQuery();
                    }
                }
                catch (Exception ex) { Log.Swallow(ex); }
            }
        }

        // True when this log has never been checked by that service - so the window can say so rather
        // than showing a zero that looks like a real answer.
        public bool HasLogState(long logId, string key)
        {
            return !string.IsNullOrEmpty(GetLogState(logId, key));
        }

        // WHOLE-FILE STATE, as against the per-log kind above.
        //
        // A few things are true of the DATABASE rather than of any one log inside it - how far the
        // one-off frequency repair has already read, for one. Kept in the database rather than in the
        // application settings so that it travels with the file: restore a backup and the file's own
        // record of what has been read comes back with it, instead of a setting still describing a
        // database that is no longer there.
        public string GetDbState(string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return string.Empty;
                try
                {
                    using (var cmd = new SQLiteCommand("SELECT value FROM db_state WHERE key = @k", con))
                    {
                        cmd.Parameters.AddWithValue("@k", key);
                        object v = cmd.ExecuteScalar();
                        return v == null || v == DBNull.Value ? string.Empty : v.ToString();
                    }
                }
                catch (Exception ex) { Log.Swallow(ex); return string.Empty; }
            }
        }

        public void SetDbState(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return;
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return;
                try
                {
                    using (var cmd = new SQLiteCommand(
                        "INSERT OR REPLACE INTO db_state (key, value) VALUES (@k, @v)", con))
                    {
                        cmd.Parameters.AddWithValue("@k", key);
                        cmd.Parameters.AddWithValue("@v", (object)value ?? string.Empty);
                        cmd.ExecuteNonQuery();
                    }
                }
                catch (Exception ex) { Log.Swallow(ex); }
            }
        }

        // Every db_state value whose key starts with `prefix`, for the support mail's sync section.
        public List<KeyValuePair<string, string>> GetDbStatesStartingWith(string prefix)
        {
            var list = new List<KeyValuePair<string, string>>();
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return list;
                try
                {
                    using (var cmd = new SQLiteCommand("SELECT key, value FROM db_state WHERE key LIKE @p ORDER BY key", con))
                    {
                        cmd.Parameters.AddWithValue("@p", prefix.Replace("_", "\\_") + "%");
                        cmd.CommandText = "SELECT key, value FROM db_state WHERE key LIKE @p ESCAPE '\\' ORDER BY key";
                        using (var rdr = cmd.ExecuteReader())
                            while (rdr.Read())
                                list.Add(new KeyValuePair<string, string>(rdr.GetString(0), rdr.IsDBNull(1) ? "" : Convert.ToString(rdr.GetValue(1))));
                    }
                }
                catch (Exception ex) { Log.Swallow(ex); }
            }
            return list;
        }

        // How many changes made here are still waiting to be written into this computer's diary.
        public long SyncJournalCount()
        {
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return -1;
                try
                {
                    using (var cmd = new SQLiteCommand("SELECT count(*) FROM sync_journal", con))
                        return Convert.ToInt64(cmd.ExecuteScalar());
                }
                catch (Exception ex) { Log.Swallow(ex); return -1; }
            }
        }

        // The folder holding logDB.db (and the Backups subfolder).
        public string DataFolder => Path.GetDirectoryName(dbPath);

        // The daily-backups folder (with HOW TO RESTORE.txt) -- for Help > Open Backups Folder.
        public string BackupsFolder => Path.Combine(DataFolder, "Backups");

        // HOW BIG THE LOG FILE IS, AND HOW MUCH OF IT IS NOTHING.
        //
        // A deleted QSO does not shrink the file; its pages are simply marked free and re-used later.
        // On this operator's log 147 MB of a 381 MB file was empty in that way. It costs nothing to
        // hold, but every read of the file walks past it, and the log is read at every start.
        public long DatabaseFileBytes
        {
            get
            {
                try { return File.Exists(dbPath) ? new FileInfo(dbPath).Length : 0; }
                catch (Exception ex) { Log.Swallow(ex); return 0; }
            }
        }

        public long DatabaseFreeBytes
        {
            get
            {
                lock (_dbLock)
                {
                    if (con == null || con.State != ConnectionState.Open) return 0;
                    try
                    {
                        long freePages, pageSize;
                        using (var c = new SQLiteCommand("PRAGMA freelist_count", con))
                            freePages = Convert.ToInt64(c.ExecuteScalar());
                        using (var c = new SQLiteCommand("PRAGMA page_size", con))
                            pageSize = Convert.ToInt64(c.ExecuteScalar());
                        return freePages * pageSize;
                    }
                    catch (Exception ex) { Log.Swallow(ex); return 0; }
                }
            }
        }

        // GIVES THE EMPTY SPACE BACK. Rewrites the file without the free pages.
        //
        // Minutes of work on a large log and it holds the database for all of it, so it is never done
        // by itself - the operator asks for it, and is told what it will cost first. SQLite writes the
        // new file beside the old one and swaps them at the end, so an interrupted run leaves the
        // original untouched; that is why this needs as much free disk space as the file itself.
        public bool CompactDatabase(out string error)
        {
            error = null;
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open)
                {
                    error = "The log database is not open.";
                    return false;
                }

                try
                {
                    long before = DatabaseFileBytes;
                    var sw = System.Diagnostics.Stopwatch.StartNew();

                    using (var cmd = new SQLiteCommand("VACUUM", con))
                    {
                        cmd.CommandTimeout = 3600;   // a big log takes minutes; the default would give up
                        cmd.ExecuteNonQuery();
                    }

                    sw.Stop();
                    long after = DatabaseFileBytes;
                    Log.Warn("Database compacted: " + (before / 1048576) + " MB -> " + (after / 1048576)
                             + " MB in " + (sw.ElapsedMilliseconds / 1000) + " s.");
                    return true;
                }
                catch (Exception ex)
                {
                    Log.Warn("Compacting the database FAILED: " + ex.GetType().Name + ": " + ex.Message);
                    error = ex.Message;
                    return false;
                }
            }
        }

        // WHERE EVERY REPORT GOES. The import report, the rejected-records ADIF, the LoTW upload log,
        // the unmatched-confirmations list - all of them used to be dropped on the operator's DESKTOP,
        // which is somebody's own space and not the program's to litter. One folder of the program's
        // own, beside the database and the backups, so a report can always be found and the desktop is
        // left alone.
        //
        // Static and independent of any open database, because a report can be written when no log is
        // open at all. Falls back to the desktop only if the folder cannot be made, which is better
        // than losing the report entirely.
        public static string ReportsFolder
        {
            get
            {
                try
                {
                    string dir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "4Z1KD", "HolyLogger", "Reports");
                    Directory.CreateDirectory(dir);
                    return dir;
                }
                catch (Exception swallowed)
                {
                    Log.Swallow(swallowed);
                    return Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                }
            }
        }

        // WHERE THE ADIF COPY OF A LOG GOES before an import replaces it. Beside the Reports folder,
        // for the same reason: the program's own place, always there, never the operator's desktop.
        // He can still choose anywhere else - this is only what the box opens holding.
        public static string LogBackupsFolder
        {
            get
            {
                try
                {
                    string dir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "4Z1KD", "HolyLogger", "Backups");
                    Directory.CreateDirectory(dir);
                    return dir;
                }
                catch (Exception swallowed)
                {
                    Log.Swallow(swallowed);
                    return Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                }
            }
        }

        // The live database file itself (logDB.db), for the in-app Restore feature.
        public string DbPath => dbPath;

        // WHERE A SAFETY COPY GOES, decided in ONE place. A safety copy is the whole database, taken
        // the moment before something rewrites it - the Log Fixer applying corrections, or a Restore
        // replacing the file. They used to be written by appending to the database's own path, which
        // landed them beside logDB.db while the daily backups went into Backups: two folders, for no
        // reason beyond how the code happened to be written, and an operator told "a copy was saved"
        // had to be told which of the two to look in.
        //
        // `kind` becomes part of the name - "fix", "restore" - so the Backups window can say what each
        // copy was taken before without being taught about every caller.
        //
        // Returns null when there is no database to copy, which the callers already treat as "no copy
        // was made" and ask the operator whether to go on regardless.
        public string SafetyCopyPath(string kind)
        {
            string name = SafetyCopyName(kind);
            if (name != null) MakeRoomForSafetyCopy(null);
            return name;
        }

        // JUST THE NAME. NOTHING IS DELETED, NOTHING IS WRITTEN.
        //
        // Split out because the Restore window shows this path in its "are you sure" question, and
        // that question must be answerable with NO. It used to call SafetyCopyPath to get the name -
        // and that deleted a safety copy on the spot, before the operator had said anything, so a
        // cancelled restore quietly cost him one of the copies he was looking at.
        public string SafetyCopyName(string kind)
        {
            try
            {
                if (string.IsNullOrEmpty(dbPath) || !File.Exists(dbPath)) return null;
                string dir = BackupsFolder;
                Directory.CreateDirectory(dir);
                return Path.Combine(dir, "logDB.db.pre-" + kind + "-"
                                         + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak");
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // ROOM FOR THE COPY ABOUT TO BE MADE - AND NEVER AT THE COST OF THE ONE BEING READ.
        //
        // `doNotDelete` is the file the operator is restoring FROM. Without it this deleted that very
        // file and the restore then failed with "That backup file no longer exists" - the operator
        // watching a copy he could see in the list vanish between choosing it and pressing the button.
        // Reported from his own machine on 2026-08-21.
        public void MakeRoomForSafetyCopy(string doNotDelete)
        {
            try
            {
                string dir = BackupsFolder;
                Directory.CreateDirectory(dir);
                PruneSafetyCopies(dir, SafetyCopiesToKeep - 1, doNotDelete);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // How many safety copies to keep. Unlike the daily backups, these are made on DEMAND - every
        // press of Fix in the Log Fixer makes another - and nothing was ever deleting them: eight
        // copies of a 131 MB database had quietly taken a gigabyte of the operator's disk in one
        // afternoon's testing. Four is enough to undo a run of corrections and think better of it a
        // few steps later, which is what these exist for.
        private const int SafetyCopiesToKeep = 4;

        // Runs in two places, which is why `keep` is a parameter rather than the constant: BEFORE a new
        // copy is written (keeping one fewer, so the count afterwards is exactly the limit), and at
        // STARTUP (keeping the full number). Startup matters because copies are only ever made on
        // demand - an operator who fixes a log once and never again would otherwise keep whatever was
        // lying about for ever, including the ones just moved in from the old location.
        //
        // Both folders are swept, for the copies older versions left beside the database in case the
        // move at startup could not shift one.
        private void PruneSafetyCopies(string backupsDir, int keep, string doNotDelete = null)
        {
            try
            {
                var all = new List<string>();
                foreach (string dir in new[] { backupsDir, DataFolder })
                {
                    if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                    if (all.Count > 0 && string.Equals(dir, backupsDir, StringComparison.OrdinalIgnoreCase)) continue;
                    all.AddRange(Directory.GetFiles(dir, "logDB.db.pre-*.bak"));
                }

                // THE ONE BEING READ IS NOT A CANDIDATE. It is taken out of the list entirely rather
                // than merely skipped, so it does not take up one of the places either: the operator
                // asked to restore FROM it, and deleting it to make room for a copy of what it is
                // about to replace is the one thing this must never do.
                string keepThis = null;
                try { if (!string.IsNullOrEmpty(doNotDelete)) keepThis = Path.GetFullPath(doNotDelete); }
                catch (Exception ex) { Log.Swallow(ex); }

                if (keepThis != null)
                    all = all.Where(f =>
                    {
                        try { return !string.Equals(Path.GetFullPath(f), keepThis, StringComparison.OrdinalIgnoreCase); }
                        catch (Exception ex) { Log.Swallow(ex); return true; }
                    }).ToList();

                // Newest first by the timestamp in the name, which sorts chronologically as text.
                foreach (string f in all.OrderByDescending(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
                                        .Skip(Math.Max(0, keep)))
                {
                    try { File.Delete(f); } catch (Exception ex) { Log.Swallow(ex); }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Outcome of RestoreFromBackup: Ok + where the operator's pre-restore log was safely kept, or a
        // human-readable Error and nothing was changed (the original database is exactly as it was).
        public class RestoreResult
        {
            public bool Ok;
            public string SafetyCopyPath;
            public string Error;
        }

        // Swaps in a chosen backup as the live database, in-app - replacing the manual "close the app,
        // rename logDB.db by hand, copy the backup over, rename it back" procedure the operator used to
        // have to get exactly right themselves. safetyCopyFileName is the EXACT name shown to the operator
        // in the confirmation dialog before this runs, so what they were told matches what actually
        // happens - it is not generated fresh in here.
        //
        // The current database is NEVER deleted - only renamed aside - so a failed or regretted restore
        // is always recoverable. If copying the backup into place fails partway (disk full, permissions),
        // the original file is automatically moved back before returning, so the operator is never left
        // with no database at all.
        //
        // Does not reopen a connection or reset the singleton: every window and cached QSO list already
        // in this process still refers to the OLD database's data, so the only safe way forward is for the
        // caller to restart the application. Called with the same lock every other DB access uses, so it
        // cannot race a concurrent read/write.
        //
        // IF IT FAILS, THE LOG IS OPENED AGAIN (2026-12-26). It used to stay closed: the message said that
        // nothing was changed, and every edit after it was quietly lost.
        public RestoreResult RestoreFromBackup(string backupFilePath, string safetyCopyFileName)
        {
            lock (_dbLock)
            {
                RestoreResult result = PutBackupInPlace(backupFilePath, safetyCopyFileName);
                // Only when the file is there: opening a missing one would make an empty log.
                if (!result.Ok && con == null && File.Exists(dbPath))
                {
                    try { OpenWithRetry(); }
                    catch (Exception ex) { Log.Warn("The log could not be opened again after a failed restore: " + ex.Message); }
                }
                return result;
            }
        }

        // Closes the database so that its file can be moved. A command nobody disposed keeps SQLite's file
        // open after Close, until .NET happens to clean it up: "The process cannot access the file because
        // it is being used by another process", and the other process was us. So it is cleaned up now.
        private void LetGoOfTheFile()
        {
            try { con?.Close(); con?.Dispose(); } catch (Exception ex) { Log.Swallow(ex); }
            con = null;
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        private RestoreResult PutBackupInPlace(string backupFilePath, string safetyCopyFileName)
        {
            var result = new RestoreResult();
            lock (_dbLock)
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(backupFilePath) || !File.Exists(backupFilePath))
                    {
                        result.Error = "That backup file no longer exists.";
                        return result;
                    }

                    // THE BACKUP IS COPIED FIRST, beside the log and under another name: a full disk is
                    // found out here, before the log itself is touched.
                    string incoming = dbPath + ".restoring";
                    try
                    {
                        File.Copy(backupFilePath, incoming, true);
                        // A backup marked read-only gives a read-only copy, and that could not be replaced next time.
                        File.SetAttributes(incoming, FileAttributes.Normal);
                    }
                    catch (Exception copyEx)
                    {
                        Log.Warn("Restore FAILED while copying the backup: " + copyEx.GetType().Name + ": " + copyEx.Message);
                        try { File.Delete(incoming); } catch (Exception ex) { Log.Swallow(ex); }
                        result.Error = "Could not copy the backup into place: " + copyEx.Message;
                        return result;
                    }

                    // The file cannot be moved or replaced while SQLite still has it open.
                    LetGoOfTheFile();

                    // A FULL PATH IS HONOURED. Safety copies now go to the Backups folder alongside the
                    // daily ones (see SafetyCopyPath), so the caller passes where it wants this one to
                    // land. A bare filename still means "beside the database", which is what every
                    // older caller meant.
                    string safetyCopyPath = Path.IsPathRooted(safetyCopyFileName)
                        ? safetyCopyFileName
                        : Path.Combine(Path.GetDirectoryName(dbPath), safetyCopyFileName);
                    try { Directory.CreateDirectory(Path.GetDirectoryName(safetyCopyPath)); }
                    catch (Exception ex) { Log.Swallow(ex); }

                    if (File.Exists(dbPath))
                        File.Move(dbPath, safetyCopyPath);   // the undo path - this file is never deleted

                    try
                    {
                        File.Move(incoming, dbPath);
                    }
                    catch (Exception copyEx)
                    {
                        // Roll back automatically: the operator asked for a restore, not to be left with
                        // nothing if the copy itself fails.
                        Log.Warn("Restore FAILED while copying the backup over the database: " +
                                 copyEx.GetType().Name + ": " + copyEx.Message);
                        try
                        {
                            if (File.Exists(safetyCopyPath) && !File.Exists(dbPath))
                                File.Move(safetyCopyPath, dbPath);
                        }
                        catch (Exception rollbackEx) { Log.Swallow(rollbackEx); }
                        try { File.Delete(incoming); } catch (Exception gone) { Log.Swallow(gone); }
                        result.Error = "Could not copy the backup into place: " + copyEx.Message;
                        return result;
                    }

                    result.Ok = true;
                    result.SafetyCopyPath = safetyCopyPath;
                    return result;
                }
                catch (Exception ex)
                {
                    Log.Warn("Restore FAILED: " + ex.GetType().Name + ": " + ex.Message);
                    try { File.Delete(dbPath + ".restoring"); } catch (Exception gone) { Log.Swallow(gone); }
                    result.Error = ex.Message;
                    return result;
                }
            }
        }

        // ── THE QSOS SAVED ONE BY ONE (ContactBackup) ─────────────────────────────────────────────────

        internal static string LogAndKey(string logName, string key)
        {
            return (logName ?? string.Empty).Replace('<', '(').Trim().ToUpperInvariant() + "|" + key;
        }

        // Every QSO in a backup, by its log's name and the duplicate rule. Opened read-only.
        internal static Dictionary<string, List<QSO>> ContactKeysIn(string backupPath)
        {
            var keys = new Dictionary<string, List<QSO>>(StringComparer.Ordinal);
            using (var cn = new SQLiteConnection("Data Source=" + backupPath + ";Version=3;Read Only=True;"))
            {
                cn.Open();
                using (var cmd = new SQLiteCommand("SELECT l.name, q.dx_callsign, q.date, q.time, q.band, q.mode, q.my_callsign, q.submode FROM qso q LEFT JOIN logs l ON l.Id = q.log_id", cn))
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                    {
                        var q = new QSO { DXCall = Convert.ToString(r[1]), Date = Convert.ToString(r[2]), Time = Convert.ToString(r[3]),
                                          Band = Convert.ToString(r[4]), Mode = Convert.ToString(r[5]), MyCall = Convert.ToString(r[6]), SUBMode = Convert.ToString(r[7]) };
                        string key = QSO.MatchKey(q);
                        if (key != null) AddIfNew(keys, LogAndKey(Convert.ToString(r[0]), key), q);
                    }
            }
            return keys;
        }

        // True when this contact was not in the list yet; it is now.
        internal static bool AddIfNew(Dictionary<string, List<QSO>> have, string key, QSO q)
        {
            List<QSO> same;
            if (!have.TryGetValue(key, out same)) have[key] = same = new List<QSO>(1);
            if (QSO.SameContact(q, same) != null) return false;
            same.Add(q);
            return true;
        }

        // After a restore: opens the database put in place, and adds these QSOs, each to its own log (made
        // if the backup is older than the log). Returns how many went in.
        internal int AddSavedContacts(List<ContactBackup.SavedQso> saved)
        {
            if (saved == null || saved.Count == 0) return 0;
            lock (_dbLock)
            {
                if (con == null)
                {
                    OpenWithRetry();
                    UpdateSchema();   // the backup may be from an older version
                }
                long wasActive = ActiveLogId;
                int added = 0;
                try
                {
                    foreach (var group in saved.GroupBy(x => LogAndKey(x.LogName, "")))
                    {
                        string name = group.First().LogName;
                        LogInfo log = GetLogs().FirstOrDefault(l => LogAndKey(l.Name, "") == group.Key);
                        ActiveLogId = log != null ? log.Id : CreateLog(string.IsNullOrWhiteSpace(name) ? "Restored QSOs" : name, "");
                        var qsos = group.Select(x => x.Qso).ToList();
                        added += qsos.Count - InsertBatch(qsos, null, null, true);
                    }
                }
                finally { ActiveLogId = wasActive; }
                Log.Warn("Restore: " + added + " QSO(s) saved after the backup were added.");
                return added;
            }
        }

        // How many daily backups to keep in the Backups folder; older ones are pruned.
        internal const int DailyBackupsToKeep = 12;

        // AND HOW MUCH ROOM THEY MAY TAKE, ALTOGETHER.
        //
        // Twelve was chosen when a log database was 10 MB. This operator's is 382 MB - half of it the
        // ADIF text carried on each QSO - so twelve of them is four and a half gigabytes, and the rule
        // never noticed, because it counted FILES. A backup that quietly fills a laptop is not a
        // safeguard; it is the next problem.
        //
        // So both rules apply, and the tighter one wins: at most twelve, and at most this many bytes.
        // The newest are always kept - what is given up is the oldest, which is also the least likely
        // to be wanted. At least TWO are always kept whatever their size: a single backup is one bad
        // copy away from none, and "your database was too big to protect" is not an answer.
        private const long DailyBackupsMaxBytes = 2L * 1024 * 1024 * 1024;   // 2 GB
        private const int DailyBackupsAlwaysKeep = 2;

        // Copies logDB.db to Backups\logDB-yyyy-MM-dd.db once per calendar day (extra app starts
        // on the same day are no-ops). CheckDailyBackup then reads it, and prunes to the newest DailyBackupsToKeep.
        // Runs BEFORE the SQLite connection opens, so the copied file is never mid-write.
        // A backup failure must never block startup: everything is swallowed (but logged).
        private void BackupDatabaseDaily()
        {
            try
            {
                if (!File.Exists(dbPath)) return;   // first run: nothing to back up yet

                string backupDir = Path.Combine(Path.GetDirectoryName(dbPath), "Backups");
                Directory.CreateDirectory(backupDir);

                // Safety copies used to be written beside the database; they belong in here with
                // everything else. Moved rather than explained: a line in the Backups window saying
                // "some older copies are still over there" is a note about the program's own history,
                // which is nothing an operator should have to read. Same volume, so this is a rename
                // and costs nothing however large the files are.
                foreach (string stray in Directory.GetFiles(Path.GetDirectoryName(dbPath), "logDB.db.pre-*.bak"))
                {
                    try
                    {
                        string moved = Path.Combine(backupDir, Path.GetFileName(stray));
                        if (!File.Exists(moved)) File.Move(stray, moved);
                        else File.Delete(stray);          // already there: the stray is the duplicate
                    }
                    catch (Exception ex) { Log.Swallow(ex); }
                }

                string todays = Path.Combine(backupDir,
                    "logDB-" + DateTime.Now.ToString("yyyy-MM-dd") + ".db");
                if (!File.Exists(todays) && !File.Exists(todays + DailyBackupCheck.NewSuffix))
                {
                    // Not a backup yet: it is read first, when the window is up (DailyBackupCheck.cs).
                    string part = Path.Combine(backupDir, "logDB-daily.tmp");
                    try
                    {
                        File.Copy(dbPath, part, true);
                        File.Move(part, todays + DailyBackupCheck.NewSuffix);
                        _dailyCopiedNow = true;
                    }
                    catch (Exception ex)
                    {
                        Log.Swallow(ex);
                        _dailyCopyFailed = ex.Message;
                        try { File.Delete(part); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }
                }

                // The safety copies get the same treatment as the daily ones, at the same moment. They
                // are only ever created on demand, so without this a folder full of them would simply
                // sit there until the operator happened to run the Log Fixer again.
                PruneSafetyCopies(backupDir, SafetyCopiesToKeep);

                // Self-documenting folder: the restore instructions live right next to the backups,
                // so they are exactly where the user is looking when disaster strikes. Rewritten on
                // every startup so they always match the current app version's behavior.
                WriteRestoreInstructions(backupDir);

                ContactBackup.ForgetOld(backupDir);   // the small files of single QSOs, too old for any backup kept

                // The copies in the extra folders are made by ContactBackup, on threads of its own: it
                // tries again until they are really there.
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
            }
        }

        private bool _dailyCopiedNow;           // today's copy was made at this start, and not at an earlier one
        private string _dailyCopyFailed;        // why it could not be made
        private long _qsosAtOpen = -1;

        // Reads today's new copy, and makes it a backup when it is good. Slow: never on the window's thread.
        internal DailyBackupCheck.Result CheckDailyBackup()
        {
            string dir = BackupsFolder;
            return DailyBackupCheck.Run(dir, "logDB-" + DateTime.Now.ToString("yyyy-MM-dd") + ".db",
                _dailyCopiedNow ? _qsosAtOpen : -1, _dailyCopyFailed, CopyDatabaseTo, () => PruneDailyBackups(dir));
        }

        private static void PruneDailyBackups(string backupDir)
        {
            try
            {
                // Prune: the date-stamped names sort chronologically, so ordering by name
                // descending puts the newest first - and then BOTH rules are applied, the count and
                // the total size, keeping whichever leaves fewer.
                var newestFirst = Directory.GetFiles(backupDir, "logDB-????-??-??.db")
                                   .OrderByDescending(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                                   .ToList();

                int keep = 0;
                long running = 0;
                foreach (string f in newestFirst)
                {
                    long size = 0;
                    try { size = new FileInfo(f).Length; } catch (Exception ex) { Log.Swallow(ex); }

                    bool withinCount = keep < DailyBackupsToKeep;
                    bool withinSize = running + size <= DailyBackupsMaxBytes;
                    bool mustKeep = keep < DailyBackupsAlwaysKeep;

                    if (mustKeep || (withinCount && withinSize))
                    {
                        keep++;
                        running += size;
                        continue;
                    }
                    break;   // everything from here down is older still, and goes
                }

                if (keep < newestFirst.Count)
                    Log.Warn("Backups: keeping " + keep + " of " + newestFirst.Count + " daily copies ("
                             + (running / (1024 * 1024)) + " MB); the rest are past the "
                             + (DailyBackupsMaxBytes / (1024 * 1024)) + " MB limit.");

                var old = newestFirst.Skip(keep).ToList();
                SpareTheLastWithQsos(newestFirst.Take(keep), old);
                foreach (string f in old)
                {
                    try { File.Delete(f); } catch (Exception ex) { Log.Swallow(ex); }
                }
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
            }
        }

        // THE LAST BACKUP THAT HOLDS QSOS IS NEVER DELETED. After the logs were deleted (or lost) every new backup is
        // empty, and twelve days of those pushed out every good one - the one he may still say Yes to.
        private static void SpareTheLastWithQsos(IEnumerable<string> kept, List<string> old)
        {
            if (old.Count == 0 || kept.Any(f => QsosIn(f) > 0)) return;
            string last = old.FirstOrDefault(f => QsosIn(f) > 0);
            if (last != null) old.Remove(last);
        }

        // The one or two folders he chose for extra copies (Backups & Restore), as they are used: each
        // computer has a folder of its own in there, with its Windows name. Two computers sharing one
        // cloud folder make files of the same name, and only the first one's backup was ever saved.
        public static List<string> ExtraBackupFolders()
        {
            var s = Properties.Settings.Default;
            return new[] { s.ExtraBackupFolder, s.ExtraBackupFolder2 }
                .Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => OwnBackupFolder(f.Trim()))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        internal static string OwnBackupFolder(string root)
        {
            return Path.Combine(root, Environment.MachineName);
        }

        // Under a temporary name first: a copy cut off half way must not stay there looking like a backup.
        internal static void CopyBackupToFolder(string file, string folder, string pattern, int keep)
        {
            Directory.CreateDirectory(folder);
            string dest = Path.Combine(folder, Path.GetFileName(file));
            if (!File.Exists(dest))
            {
                string part = dest + ".tmp";
                try
                {
                    File.Copy(file, part, true);
                    if (new FileInfo(part).Length != new FileInfo(file).Length) throw new IOException("The copy is not complete: " + dest);
                    File.Move(part, dest);
                }
                catch
                {
                    try { File.Delete(part); } catch (Exception ex) { Log.Swallow(ex); }
                    throw;
                }
            }
            KeepNewest(folder, pattern, keep, file);
        }

        // The date (and time) in the names sort as text, so the newest are the first by name.
        // newest: the file just added, on this computer. Read first, so that a folder on a slow drive is not.
        private static void KeepNewest(string folder, string pattern, int keep, string newest)
        {
            try
            {
                var all = Directory.GetFiles(folder, pattern)
                                   .OrderByDescending(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).ToList();
                var old = all.Skip(keep).ToList();
                SpareTheLastWithQsos(new[] { newest }.Concat(all.Take(keep)), old);
                foreach (string f in old)
                {
                    try { File.Delete(f); } catch (Exception ex) { Log.Swallow(ex); }
                }
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        // -- BACKUP NOW (his request, 2026-12-26) ---------------------------------------------------
        //
        // The daily backup is made only when HolyLogger starts. This one is made when he presses the
        // button. It has a name of its own, with the time in it: writing over today's daily backup
        // could replace a good log with one that was damaged since the morning. The newest four are
        // kept, as with the safety copies, because the database can be hundreds of megabytes.
        internal const string DailyBackupPattern = "logDB-????-??-??.db";
        public const string BackupNowPattern = "logDB-????-??-??-??????.db";
        public const string BackupNowTimeFormat = "yyyy-MM-dd-HHmmss";
        public const int BackupsNowToKeep = 4;

        public class BackupNowResult
        {
            public string File;                                              // null = no backup was made
            public string Error;
            public readonly List<string> CopiedTo = new List<string>();      // extra folders that got it
            public readonly List<string> NotCopiedTo = new List<string>();   // and those that did not
        }

        // Slow (the whole database is copied): never call it on the window's thread.
        public BackupNowResult BackupNow(IEnumerable<string> extraFolders)
        {
            var result = new BackupNowResult();
            string part = null;
            try
            {
                string dir = BackupsFolder;
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "logDB-" + DateTime.Now.ToString(BackupNowTimeFormat,
                    System.Globalization.CultureInfo.InvariantCulture) + ".db");
                part = Path.Combine(dir, "logDB-now.tmp");
                CopyDatabaseTo(part);          // the database is open and in use: SQLite's own backup
                if (File.Exists(file)) File.Delete(file);
                File.Move(part, file);
                result.File = file;
                KeepNewest(dir, BackupNowPattern, BackupsNowToKeep, file);
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                result.Error = ex.Message;
                try { if (part != null) File.Delete(part); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                return result;
            }

            foreach (string folder in extraFolders)
            {
                try
                {
                    CopyBackupToFolder(result.File, folder, BackupNowPattern, BackupsNowToKeep);
                    result.CopiedTo.Add(folder);
                }
                catch (Exception ex) { Log.Swallow(ex); result.NotCopiedTo.Add(folder); }
            }
            return result;
        }

        private static void WriteRestoreInstructions(string backupDir)
        {
            try
            {
                File.WriteAllText(Path.Combine(backupDir, "HOW TO RESTORE.txt"), GetRestoreInstructions(backupDir));
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
            }
        }

        // The restore instructions, written to HOW TO RESTORE.txt in the backups folder - a manual
        // fallback for the one case the in-app Restore button can't cover: HolyLogger failing to launch
        // at all. No longer shown in-app (the Backups & Restore window now restores with a button instead
        // of asking the operator to rename/copy files by hand); kept here only for that fallback case.
        public static string GetRestoreInstructions(string backupsFolder)
        {
            string backups = backupsFolder;   // ...\Backups
            string logFolder = Path.GetDirectoryName(backupsFolder.TrimEnd('\\', '/')) ?? backupsFolder;   // parent = folder holding logDB.db

            string step4 =
                "4. Open your backups folder:" + Environment.NewLine +
                "      " + backups + Environment.NewLine +
                "   and pick the backup with the most recent date from BEFORE the problem" + Environment.NewLine +
                "   happened, e.g.  logDB-2026-07-03.db" + Environment.NewLine;

            return
"HOW TO RESTORE YOUR LOG FROM A BACKUP" + Environment.NewLine +
"=====================================" + Environment.NewLine +
Environment.NewLine +
"Your daily backups are saved in this folder (one file per day, the last" + Environment.NewLine +
DailyBackupsToKeep + " days are kept):" + Environment.NewLine +
"   " + backups + Environment.NewLine +
Environment.NewLine +
"Your live log database (the file  logDB.db ) is in this folder:" + Environment.NewLine +
"   " + logFolder + Environment.NewLine +
Environment.NewLine +
"If your log is damaged or QSOs were lost by mistake, do this:" + Environment.NewLine +
Environment.NewLine +
"1. Close HolyLogger completely." + Environment.NewLine +
"2. Open your log-database folder (copy-paste this path into the address bar" + Environment.NewLine +
"   of File Explorer):" + Environment.NewLine +
"      " + logFolder + Environment.NewLine +
"3. Protect the damaged file first: rename  logDB.db  to  logDB.damaged" + Environment.NewLine +
"   (right-click -> Rename). Do NOT delete it - it may still be useful." + Environment.NewLine +
step4 +
"5. COPY that backup file into your log-database folder (from step 2), and" + Environment.NewLine +
"   rename the copy to exactly:  logDB.db" + Environment.NewLine +
"6. Start HolyLogger. Your log is back to how it was on that day." + Environment.NewLine +
Environment.NewLine +
"QSOs made after the backup are in the small files  QSOs-<date>-<log>.adi  in the" + Environment.NewLine +
"backups folder. Open the log and bring them in with Import ADIF." + Environment.NewLine;
        }

        // Public static method to get the single instance of the class.
        public static DataAccess GetInstance()
        {
            // Double-checked locking so the singleton is created exactly once even if two threads
            // race here at startup.
            if (instance == null)
            {
                lock (_instanceLock)
                {
                    if (instance == null)
                        instance = new DataAccess();
                }
            }
            return instance;
        }

        public void Close()
        {
            lock (_dbLock)
            {
                con.Close();
                con.Dispose();
                instance = null;
            }
        }

        public QSO Insert(QSO qso)
        {
            lock (_dbLock)
            {
            if (con != null && con.State == System.Data.ConnectionState.Open)
            {
                SQLiteCommand insertSQL = new SQLiteCommand("INSERT INTO qso (my_callsign,operator,my_square,my_locator,dx_locator,frequency,band,dx_callsign,rst_rcvd,rst_sent,date,time,mode,submode,exchange,comment,name,country,continent,cq_zone,itu_zone,state,qth,distance,dxcc,prop_mode,sat_name,soapbox,iota,sota_ref,pota_ref,wwff_ref,sig,sig_info,my_wwff_ref,my_pota_ref,log_id) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?," + ActiveLogId + ")", con);
                insertSQL.Parameters.Add(new SQLiteParameter("my_callsign", qso.MyCall));
                insertSQL.Parameters.Add(new SQLiteParameter("operator", qso.Operator));
                insertSQL.Parameters.Add(new SQLiteParameter("my_square", qso.STX));
                insertSQL.Parameters.Add(new SQLiteParameter("my_locator", qso.MyLocator));
                insertSQL.Parameters.Add(new SQLiteParameter("dx_locator", qso.DXLocator));
                insertSQL.Parameters.Add(new SQLiteParameter("frequency", qso.Freq));
                insertSQL.Parameters.Add(new SQLiteParameter("band", qso.Band));
                insertSQL.Parameters.Add(new SQLiteParameter("dx_callsign", qso.DXCall));
                insertSQL.Parameters.Add(new SQLiteParameter("rst_rcvd", qso.RST_RCVD));
                insertSQL.Parameters.Add(new SQLiteParameter("rst_sent", qso.RST_SENT));
                insertSQL.Parameters.Add(new SQLiteParameter("date", qso.Date));
                insertSQL.Parameters.Add(new SQLiteParameter("time", qso.Time));
                insertSQL.Parameters.Add(new SQLiteParameter("mode", qso.Mode));
                insertSQL.Parameters.Add(new SQLiteParameter("submode", qso.SUBMode));
                insertSQL.Parameters.Add(new SQLiteParameter("exchange", qso.SRX));
                insertSQL.Parameters.Add(new SQLiteParameter("comment", qso.Comment));
                insertSQL.Parameters.Add(new SQLiteParameter("name", qso.Name));
                insertSQL.Parameters.Add(new SQLiteParameter("country", qso.Country));
                insertSQL.Parameters.Add(new SQLiteParameter("continent", qso.Continent));
                insertSQL.Parameters.Add(new SQLiteParameter("cq_zone", qso.CQZone));
                insertSQL.Parameters.Add(new SQLiteParameter("itu_zone", qso.ITUZone));
                insertSQL.Parameters.Add(new SQLiteParameter("state", qso.State));
                insertSQL.Parameters.Add(new SQLiteParameter("qth", qso.Qth));
                qso.FillDistance();   // km between the two grids, measured as the QSO is saved
                insertSQL.Parameters.Add(new SQLiteParameter("distance", (object)qso.Distance ?? DBNull.Value));

                insertSQL.Parameters.Add(new SQLiteParameter("dxcc", qso.DxccCode > 0 ? (object)qso.DxccCode : DBNull.Value));
                insertSQL.Parameters.Add(new SQLiteParameter("prop_mode", qso.PROP_MODE));
                insertSQL.Parameters.Add(new SQLiteParameter("sat_name", qso.SAT_NAME));
                insertSQL.Parameters.Add(new SQLiteParameter("soapbox", qso.SOAPBOX));
                AddActivityParams(insertSQL, qso, "");
                try
                {
                    insertSQL.ExecuteNonQuery();
                    ObservableCollection<QSO> top1 = GetTopQSOs(1);
                    return top1.FirstOrDefault();
                }
                catch (Exception ex)
                {
                    throw new Exception(ex.Message);
                }
                finally { insertSQL.Dispose(); }   // left open, it keeps the file locked after con.Close - see LetGoOfTheFile
            }
            return null;
            }
        }
        // Inserts a COPY of an existing QSO into another log, tagged with source_qso_id. Never triggers
        // further copying. Returns the copy's Id. Caller holds _dbLock.
        //
        // A copy is NEVER uploaded on its own: the ORIGINAL is the single upload vehicle for the contact
        // (the copy is a record-only mirror, e.g. so contest QSOs also count for awards in the main log).
        // So every service is marked "already handled" (status 1 -- the same convention imported rows use)
        // and the copy stays out of every upload queue. Otherwise a live QSO (source pending, 0) would put
        // the SAME contact in the queue twice, once per log.
        private long InsertQsoCopy(QSO qso, long targetLogId, long sourceQsoId)
        {
            const int es = 1, qs = 1, ls = 1, cs = 1;
            using (var ins = new SQLiteCommand(
                "INSERT INTO qso (my_callsign,operator,my_square,my_locator,dx_locator,frequency,band,dx_callsign,rst_rcvd,rst_sent,date,time,mode,submode,exchange,comment,name,country,continent,cq_zone,itu_zone,state,qth,distance,dxcc,prop_mode,sat_name,soapbox,iota,sota_ref,pota_ref,wwff_ref,sig,sig_info,my_wwff_ref,my_pota_ref," + CarriedColumns + ",eqsl_status,qrz_status,lotw_status,clublog_status,log_id,source_qso_id) " +
                "VALUES (@my_callsign,@operator,@my_square,@my_locator,@dx_locator,@frequency,@band,@dx_callsign,@rst_rcvd,@rst_sent,@date,@time,@mode,@submode,@exchange,@comment,@name,@country,@continent,@cq_zone,@itu_zone,@state,@qth,@distance,@dxcc,@prop_mode,@sat_name,@soapbox,@iota,@sota_ref,@pota_ref,@wwff_ref,@sig,@sig_info,@my_wwff_ref,@my_pota_ref," + CarriedValues + ",@es,@qs,@ls,@cs,@log_id,@src)", con))
            {
                ins.Parameters.Add(new SQLiteParameter("@my_callsign", qso.MyCall));
                ins.Parameters.Add(new SQLiteParameter("@operator", qso.Operator));
                ins.Parameters.Add(new SQLiteParameter("@my_square", qso.STX));
                ins.Parameters.Add(new SQLiteParameter("@my_locator", qso.MyLocator));
                ins.Parameters.Add(new SQLiteParameter("@dx_locator", qso.DXLocator));
                ins.Parameters.Add(new SQLiteParameter("@frequency", qso.Freq));
                ins.Parameters.Add(new SQLiteParameter("@band", qso.Band));
                ins.Parameters.Add(new SQLiteParameter("@dx_callsign", qso.DXCall));
                ins.Parameters.Add(new SQLiteParameter("@rst_rcvd", qso.RST_RCVD));
                ins.Parameters.Add(new SQLiteParameter("@rst_sent", qso.RST_SENT));
                ins.Parameters.Add(new SQLiteParameter("@date", qso.Date));
                ins.Parameters.Add(new SQLiteParameter("@time", qso.Time));
                ins.Parameters.Add(new SQLiteParameter("@mode", qso.Mode));
                ins.Parameters.Add(new SQLiteParameter("@submode", qso.SUBMode));
                ins.Parameters.Add(new SQLiteParameter("@exchange", qso.SRX));
                ins.Parameters.Add(new SQLiteParameter("@comment", qso.Comment));
                ins.Parameters.Add(new SQLiteParameter("@name", qso.Name));
                ins.Parameters.Add(new SQLiteParameter("@country", qso.Country));
                ins.Parameters.Add(new SQLiteParameter("@continent", qso.Continent));
                ins.Parameters.Add(new SQLiteParameter("@cq_zone", qso.CQZone));
                ins.Parameters.Add(new SQLiteParameter("@itu_zone", qso.ITUZone));
                // A copy is the same contact, so it carries the same STATE. It did not: the column was
                // missing here while every other writer had it, so a mirrored QSO arrived in the target
                // log with its state blank and the operator had no way to tell where it went.
                ins.Parameters.Add(new SQLiteParameter("@state", qso.State));
                ins.Parameters.Add(new SQLiteParameter("@qth", qso.Qth));
                ins.Parameters.Add(new SQLiteParameter("@distance", (object)qso.Distance ?? DBNull.Value));

                ins.Parameters.Add(new SQLiteParameter("@dxcc", qso.DxccCode > 0 ? (object)qso.DxccCode : DBNull.Value));
                ins.Parameters.Add(new SQLiteParameter("@prop_mode", qso.PROP_MODE));
                ins.Parameters.Add(new SQLiteParameter("@sat_name", qso.SAT_NAME));
                ins.Parameters.Add(new SQLiteParameter("@soapbox", qso.SOAPBOX));
                AddActivityParams(ins, qso, "@");
                // A copy is a mirror of the contact, so it carries the same imported fields as its original.
                AddCarriedParams(ins, qso);
                ins.Parameters.Add(new SQLiteParameter("@es", es));
                ins.Parameters.Add(new SQLiteParameter("@qs", qs));
                ins.Parameters.Add(new SQLiteParameter("@ls", ls));
                ins.Parameters.Add(new SQLiteParameter("@cs", cs));
                ins.Parameters.Add(new SQLiteParameter("@log_id", targetLogId));
                ins.Parameters.Add(new SQLiteParameter("@src", sourceQsoId));
                ins.ExecuteNonQuery();
            }
            using (var idcmd = new SQLiteCommand("SELECT last_insert_rowid()", con))
                return Convert.ToInt64(idcmd.ExecuteScalar());
        }

        // Called right after a QSO is logged. If the source log has a copy-target, and the QSO's station
        // callsign AND operator both match the target log's identity, and the target doesn't already have
        // this contact, inserts a linked copy into the target log. Returns the copy Id, or 0 if nothing
        // was copied. Best-effort: never throws, so copying can't break logging.
        public long CopyQsoToTargetIfConfigured(QSO qso, long sourceLogId)
        {
            BumpContentVersion();   // this write can change who is in the log or what they are called
            try
            {
                lock (_dbLock)
                {
                    if (con == null || con.State != ConnectionState.Open || qso == null || qso.id <= 0) return 0;

                    long targetId = 0;
                    using (var tc = new SQLiteCommand("SELECT copy_target_log_id FROM logs WHERE Id = ?", con))
                    {
                        tc.Parameters.Add(new SQLiteParameter(null, sourceLogId));
                        var o = tc.ExecuteScalar();
                        if (o != null && o != DBNull.Value) targetId = Convert.ToInt64(o);
                    }
                    if (targetId <= 0 || targetId == sourceLogId) return 0;

                    // Never copy INTO a contest log — a contest log's QSOs must come only from contest
                    // operation (with its dupe-check / serial / Cabrillo logic), never as passive copies.
                    using (var ec = new SQLiteCommand("SELECT event_type FROM logs WHERE Id = ?", con))
                    {
                        ec.Parameters.Add(new SQLiteParameter(null, targetId));
                        var eo = ec.ExecuteScalar();
                        if (eo != null && eo != DBNull.Value && !string.IsNullOrWhiteSpace(eo.ToString())) return 0;
                    }

                    // NO CALLSIGN TEST. The target is whatever log the operator chose, and a QSO made
                    // under any callsign is copied there: a log that receives QSOs made as 4X6ZZ simply
                    // holds that callsign too from then on, which is the same thing that happens to any
                    // log whose owner changes his call. The filter that used to stand here (the target
                    // must already be for this callsign) meant a target could be chosen in the Log
                    // Manager and then silently receive nothing at all.
                    //
                    // The two rules that remain are above: never into a contest log, and never into
                    // itself. Below: never twice.

                    // Duplicate check in the target log (same worked call + band + mode + date + time).
                    using (var dc = new SQLiteCommand(SameMomentSql, con))
                    {
                        dc.Parameters.Add(new SQLiteParameter("@lid", targetId));
                        dc.Parameters.Add(new SQLiteParameter("@c", (object)(qso.DXCall ?? string.Empty)));
                        dc.Parameters.Add(new SQLiteParameter("@b", (object)(qso.Band ?? string.Empty)));
                        dc.Parameters.Add(new SQLiteParameter("@d", (object)(qso.Date ?? string.Empty)));
                        dc.Parameters.Add(new SQLiteParameter("@t", (object)(qso.Time ?? string.Empty)));
                        if (HasSameMode(dc, qso)) return 0;
                    }

                    return InsertQsoCopy(qso, targetId, qso.id);
                }
            }
            // A FAILURE HERE IS INVISIBLE UNLESS IT IS WRITTEN DOWN. Every "return 0" above is a
            // legitimate answer meaning "no copy was due" - no target log, wrong identity, already
            // there - and the caller cannot tell those apart from a fault. So a QSO that should have
            // been copied into the second log and was not leaves no mark anywhere: not in the target
            // log, not on screen, nowhere. The line names the callsign so the QSO can be found and
            // copied by hand.
            catch (Exception ex)
            {
                Log.Warn("The copy of " + (qso != null ? (qso.DXCall ?? "?") : "?") +
                         " into the copy-target log of log " + sourceLogId + " FAILED: " +
                         ex.GetType().Name + ": " + ex.Message);
                return 0;
            }
        }

        // What the log holds for the same station, band and second. HasSameMode: is one of them in the same mode, and
        // not in another submode (QSO.SameSubmode)?
        private const string SameMomentSql =
            "SELECT mode, submode FROM qso WHERE log_id = @lid AND dx_callsign = @c AND band = @b AND date = @d AND time = @t";

        private static bool HasSameMode(SQLiteCommand sameMoment, QSO q)
        {
            using (var r = sameMoment.ExecuteReader())
                while (r.Read())
                {
                    var there = new QSO { Mode = Convert.ToString(r[0]), SUBMode = Convert.ToString(r[1]) };
                    if (AdifModes.SameMode(there.Mode, there.SUBMode, q.Mode, q.SUBMode) && QSO.SameSubmode(there, q)) return true;
                }
            return false;
        }

        // AdifModes.SameMode, asked of the database: the same mode, or the same submode written the other way
        // (FT4 against MFSK/FT4). SetSameMode gives the three values it needs.
        private const string SameModeSql =
            "(mode = @mode COLLATE NOCASE OR mode = @subname COLLATE NOCASE OR (mode = @family COLLATE NOCASE AND submode = @subname COLLATE NOCASE))";

        private static void SetSameMode(SQLiteCommand cmd, string mode, string submode)
        {
            string sub = AdifModes.SubmodeIn(mode, submode);
            var values = new Dictionary<string, object>
            {
                { "@mode", (mode ?? string.Empty).Trim() },
                { "@subname", sub.Length > 0 ? sub : (object)DBNull.Value },     // NULL is equal to nothing
                { "@family", sub.Length > 0 ? AdifModes.ModeOfSubmode(sub) : (object)DBNull.Value },
            };
            foreach (var v in values)
                if (cmd.Parameters.Contains(v.Key)) cmd.Parameters[v.Key].Value = v.Value;
                else cmd.Parameters.Add(new SQLiteParameter(v.Key, v.Value));
        }

        // COPY A WHOLE LOG INTO ANOTHER LOG (Log Manager, right-click a log, his request 2026-12-08).
        // A ONE-TIME ACTION, SO THE COPIES ARE INDEPENDENT (his decision, 2026-12-08): each QSO is written
        // into the target as a QSO of its own - everything it holds, confirmations and upload state
        // included (RestoreQso writes the whole row) - with NO link back to the original. Editing or
        // deleting a QSO in one log afterwards leaves the other log alone. This is unlike the live
        // copying (InsertQsoCopy), whose copies stay linked. A QSO the target already has (same call,
        // band, mode, date, time) is skipped, so running it twice adds nothing.
        // Unlike the live copying, a contest log MAY be the target here - the operator chose it, after
        // a warning in the Log Manager. One transaction: all of it lands, or none of it.
        // Returns how many were copied; skipped = how many the target already had.
        public int CopyWholeLog(long sourceLogId, long targetLogId, out int skipped)
        {
            skipped = 0;
            if (sourceLogId <= 0 || targetLogId <= 0 || sourceLogId == targetLogId) return 0;

            return CopyQsosToLog(GetQSOsForLog(sourceLogId), targetLogId, out skipped);
        }

        // COPY SOME QSOs INTO ANOTHER LOG - one QSO or a selection, from the right-click menu of the main
        // log table or the Log Workshop (his request, 2026-12-08); also the body of CopyWholeLog above.
        // The same independent copies and the same skip-if-already-there rule. One transaction.
        public int CopyQsosToLog(IList<QSO> qsos, long targetLogId, out int skipped)
        {
            skipped = 0;
            if (targetLogId <= 0 || qsos == null || qsos.Count == 0) return 0;
            // The log read leaves out the carried ADIF text (extra_adif) to stay fast; a copy must carry
            // it, or the copied QSOs would lose every field HolyLogger has no column of its own for.
            FillCarriedAdif(qsos);

            BumpContentVersion();   // this write can change who is in the log or what they are called
            int copied = 0, already = 0;
            RunInTransaction(() =>
            {
                using (var dc = new SQLiteCommand(SameMomentSql, con))
                {
                    dc.Parameters.Add(new SQLiteParameter("@lid", targetLogId));
                    foreach (var p in new[] { "@c", "@b", "@d", "@t" })
                        dc.Parameters.Add(new SQLiteParameter(p));
                    foreach (var q in qsos)
                    {
                        if (q == null || q.id <= 0) continue;
                        dc.Parameters["@c"].Value = q.DXCall ?? string.Empty;
                        dc.Parameters["@b"].Value = q.Band ?? string.Empty;
                        dc.Parameters["@d"].Value = q.Date ?? string.Empty;
                        dc.Parameters["@t"].Value = q.Time ?? string.Empty;
                        if (HasSameMode(dc, q)) { already++; continue; }
                        if (RestoreQso(q, targetLogId) <= 0)
                            throw new InvalidOperationException("The QSO with " + (q.DXCall ?? "?") + " could not be copied.");
                        copied++;
                    }
                }
            });
            skipped = already;
            return copied;
        }

        // Which logs these QSOs are stored in - for the contest warning before copying a selection.
        public HashSet<long> GetLogIdsOfQsos(IEnumerable<QSO> qsos)
        {
            var result = new HashSet<long>();
            var ids = (qsos ?? Enumerable.Empty<QSO>()).Where(q => q != null && q.id > 0).Select(q => q.id).Distinct().ToList();
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return result;
                for (int start = 0; start < ids.Count; start += 900)   // SQLite allows 999 terms in one statement
                {
                    string list = string.Join(",", ids.Skip(start).Take(900).Select(i => i.ToString(CultureInfo.InvariantCulture)));
                    using (var cmd = new SQLiteCommand("SELECT DISTINCT log_id FROM qso WHERE log_id IS NOT NULL AND Id IN (" + list + ")", con))
                    using (var r = cmd.ExecuteReader())
                        while (r.Read()) result.Add(Convert.ToInt64(r[0]));
                }
            }
            return result;
        }

        // failed, when supplied, receives every QSO the database refused ALONG WITH what it said. The
        // count on its own told the operator that contacts had been lost without telling them which,
        // and a number is not something anyone can act on.
        //
        // statusesFromQso: the ADIF import has already decided, QSO by QSO, which upload queues each one
        // goes into (from what the file says; "Not sent" where it says nothing), so
        // all four upload states come from the QSO. Without it eQSL, QRZ and Club Log are written as
        // "already sent" (1) and only LoTW is taken from the QSO - what the LoTW restore has always done.
        public int InsertBatch(IEnumerable<QSO> qsos, Action<int> progressCallback = null,
                               List<KeyValuePair<QSO, string>> failed = null,
                               bool statusesFromQso = false, ImportUndo undo = null)
        {
            // undo: the import this belongs to. Its log is the one written to, and every row that goes in is noted there.
            long intoLog = undo != null ? undo.LogId : ActiveLogId;
            var stored = new List<long>();
            BumpContentVersion();   // this write can change who is in the log or what they are called
            lock (_dbLock)
            {
            if (con == null || con.State != System.Data.ConnectionState.Open)
                throw new InvalidOperationException("Database connection is not open.");

            int faultyQso = 0;
            int processedQso = 0;

            using (SQLiteTransaction transaction = con.BeginTransaction())
            using (SQLiteCommand insertSQL = new SQLiteCommand("INSERT INTO qso (my_callsign,operator,my_square,my_locator,dx_locator,frequency,band,dx_callsign,rst_rcvd,rst_sent,date,time,mode,submode,exchange,comment,name,country,continent,prop_mode,sat_name,soapbox,cq_zone,itu_zone,lotw_status,lotw_qsl_rcvd,lotw_qsl_rdate,lotw_deleted_entity,qrz_qsl_rcvd,qrz_qsl_rdate,qrz_deleted_entity,eqsl_qsl_rcvd,eqsl_qsl_rdate,eqsl_deleted_entity,clublog_qsl_rcvd,clublog_qsl_rdate,clublog_deleted_entity,paper_qsl_rcvd,state,iota,sota_ref,pota_ref,wwff_ref,sig,sig_info,credit_granted,cnty,qsl_via,qsl_rdate,qsl_sent,contest_id,time_off,date_off,extra_adif,qth,dxcc,notes,my_wwff_ref,eqsl_status,qrz_status,clublog_status,my_pota_ref,log_id) VALUES (" + string.Join(",", Enumerable.Repeat("?", 62)) + "," + intoLog + ")", con, transaction))
            {
                insertSQL.Parameters.Add(new SQLiteParameter("my_callsign"));
                insertSQL.Parameters.Add(new SQLiteParameter("operator"));
                insertSQL.Parameters.Add(new SQLiteParameter("my_square"));
                insertSQL.Parameters.Add(new SQLiteParameter("my_locator"));
                insertSQL.Parameters.Add(new SQLiteParameter("dx_locator"));
                insertSQL.Parameters.Add(new SQLiteParameter("frequency"));
                insertSQL.Parameters.Add(new SQLiteParameter("band"));
                insertSQL.Parameters.Add(new SQLiteParameter("dx_callsign"));
                insertSQL.Parameters.Add(new SQLiteParameter("rst_rcvd"));
                insertSQL.Parameters.Add(new SQLiteParameter("rst_sent"));
                insertSQL.Parameters.Add(new SQLiteParameter("date"));
                insertSQL.Parameters.Add(new SQLiteParameter("time"));
                insertSQL.Parameters.Add(new SQLiteParameter("mode"));
                insertSQL.Parameters.Add(new SQLiteParameter("submode"));
                insertSQL.Parameters.Add(new SQLiteParameter("exchange"));
                insertSQL.Parameters.Add(new SQLiteParameter("comment"));
                insertSQL.Parameters.Add(new SQLiteParameter("name"));
                insertSQL.Parameters.Add(new SQLiteParameter("country"));
                insertSQL.Parameters.Add(new SQLiteParameter("continent"));
                insertSQL.Parameters.Add(new SQLiteParameter("prop_mode"));
                insertSQL.Parameters.Add(new SQLiteParameter("sat_name"));
                insertSQL.Parameters.Add(new SQLiteParameter("soapbox"));
                insertSQL.Parameters.Add(new SQLiteParameter("cq_zone"));
                insertSQL.Parameters.Add(new SQLiteParameter("itu_zone"));
                insertSQL.Parameters.Add(new SQLiteParameter("lotw_status"));
                // Confirmation status, so an ADIF exported by HolyLogger keeps every tick on re-import
                // (even onto another computer). Positional parameters - keep this order matching the SQL.
                insertSQL.Parameters.Add(new SQLiteParameter("lotw_qsl_rcvd"));
                insertSQL.Parameters.Add(new SQLiteParameter("lotw_qsl_rdate"));
                insertSQL.Parameters.Add(new SQLiteParameter("lotw_deleted_entity"));
                insertSQL.Parameters.Add(new SQLiteParameter("qrz_qsl_rcvd"));
                insertSQL.Parameters.Add(new SQLiteParameter("qrz_qsl_rdate"));
                insertSQL.Parameters.Add(new SQLiteParameter("qrz_deleted_entity"));
                insertSQL.Parameters.Add(new SQLiteParameter("eqsl_qsl_rcvd"));
                insertSQL.Parameters.Add(new SQLiteParameter("eqsl_qsl_rdate"));
                insertSQL.Parameters.Add(new SQLiteParameter("eqsl_deleted_entity"));
                insertSQL.Parameters.Add(new SQLiteParameter("clublog_qsl_rcvd"));
                insertSQL.Parameters.Add(new SQLiteParameter("clublog_qsl_rdate"));
                insertSQL.Parameters.Add(new SQLiteParameter("clublog_deleted_entity"));
                insertSQL.Parameters.Add(new SQLiteParameter("paper_qsl_rcvd"));
                insertSQL.Parameters.Add(new SQLiteParameter("state"));
                // Activity references carried by the imported file - positional, so they stay last.
                insertSQL.Parameters.Add(new SQLiteParameter("iota"));
                insertSQL.Parameters.Add(new SQLiteParameter("sota_ref"));
                insertSQL.Parameters.Add(new SQLiteParameter("pota_ref"));
                insertSQL.Parameters.Add(new SQLiteParameter("wwff_ref"));
                insertSQL.Parameters.Add(new SQLiteParameter("sig"));
                insertSQL.Parameters.Add(new SQLiteParameter("sig_info"));
                // The award / QSL record carried in from the file - positional, so this order matches the
                // column list above exactly.
                insertSQL.Parameters.Add(new SQLiteParameter("credit_granted"));
                insertSQL.Parameters.Add(new SQLiteParameter("cnty"));
                insertSQL.Parameters.Add(new SQLiteParameter("qsl_via"));
                insertSQL.Parameters.Add(new SQLiteParameter("qsl_rdate"));
                insertSQL.Parameters.Add(new SQLiteParameter("qsl_sent"));
                insertSQL.Parameters.Add(new SQLiteParameter("contest_id"));
                insertSQL.Parameters.Add(new SQLiteParameter("time_off"));
                insertSQL.Parameters.Add(new SQLiteParameter("date_off"));
                // Every field of the imported record HolyLogger has no column for, kept verbatim so an
                // operator's log is never quietly stripped by passing through here. Last, positionally.
                insertSQL.Parameters.Add(new SQLiteParameter("extra_adif"));
                // ADIF QTH. Appended after extra_adif rather than next to state, because these parameters
                // are POSITIONAL: a new one in the middle would shift every index below it.
                insertSQL.Parameters.Add(new SQLiteParameter("qth"));

                insertSQL.Parameters.Add(new SQLiteParameter("dxcc"));
                // ADIF NOTES, appended at the end rather than beside the other carried fields above - these
                // parameters are POSITIONAL, and adding it there would shift every index below it.
                insertSQL.Parameters.Add(new SQLiteParameter("notes"));
                // ADIF MY_WWFF_REF, last for the same reason.
                insertSQL.Parameters.Add(new SQLiteParameter("my_wwff_ref"));
                // The eQSL, QRZ and Club Log upload states, last for the same reason (see statusesFromQso).
                insertSQL.Parameters.Add(new SQLiteParameter("eqsl_status"));
                insertSQL.Parameters.Add(new SQLiteParameter("qrz_status"));
                insertSQL.Parameters.Add(new SQLiteParameter("clublog_status"));
                // ADIF MY_POTA_REF, last because these parameters are positional.
                insertSQL.Parameters.Add(new SQLiteParameter("my_pota_ref"));

                foreach (var qso in qsos)
                {
                    insertSQL.Parameters[0].Value = (object)qso.MyCall ?? DBNull.Value;
                    insertSQL.Parameters[1].Value = (object)qso.Operator ?? DBNull.Value;
                    insertSQL.Parameters[2].Value = (object)qso.STX ?? DBNull.Value;
                    insertSQL.Parameters[3].Value = (object)qso.MyLocator ?? DBNull.Value;
                    insertSQL.Parameters[4].Value = (object)qso.DXLocator ?? DBNull.Value;
                    insertSQL.Parameters[5].Value = (object)qso.Freq ?? DBNull.Value;
                    insertSQL.Parameters[6].Value = (object)qso.Band ?? DBNull.Value;
                    insertSQL.Parameters[7].Value = (object)qso.DXCall ?? DBNull.Value;
                    insertSQL.Parameters[8].Value = (object)qso.RST_RCVD ?? DBNull.Value;
                    insertSQL.Parameters[9].Value = (object)qso.RST_SENT ?? DBNull.Value;
                    insertSQL.Parameters[10].Value = (object)qso.Date ?? DBNull.Value;
                    insertSQL.Parameters[11].Value = (object)qso.Time ?? DBNull.Value;
                    insertSQL.Parameters[12].Value = (object)qso.Mode ?? DBNull.Value;
                    insertSQL.Parameters[13].Value = (object)qso.SUBMode ?? DBNull.Value;
                    insertSQL.Parameters[14].Value = (object)qso.SRX ?? DBNull.Value;
                    insertSQL.Parameters[15].Value = (object)qso.Comment ?? DBNull.Value;
                    insertSQL.Parameters[16].Value = (object)qso.Name ?? DBNull.Value;
                    insertSQL.Parameters[17].Value = (object)qso.Country ?? DBNull.Value;
                    insertSQL.Parameters[18].Value = (object)qso.Continent ?? DBNull.Value;
                    insertSQL.Parameters[19].Value = (object)qso.PROP_MODE ?? DBNull.Value;
                    insertSQL.Parameters[20].Value = (object)qso.SAT_NAME ?? DBNull.Value;
                    insertSQL.Parameters[21].Value = (object)qso.SOAPBOX ?? DBNull.Value;
                    insertSQL.Parameters[22].Value = (object)qso.CQZone ?? DBNull.Value;
                    insertSQL.Parameters[23].Value = (object)qso.ITUZone ?? DBNull.Value;
                    insertSQL.Parameters[24].Value = qso.LotwStatus;
                    insertSQL.Parameters[25].Value = qso.LotwQslRcvd;
                    insertSQL.Parameters[26].Value = (object)qso.LotwQslRDate ?? DBNull.Value;
                    insertSQL.Parameters[27].Value = qso.LotwDeletedEntity;
                    insertSQL.Parameters[28].Value = qso.QrzQslRcvd;
                    insertSQL.Parameters[29].Value = (object)qso.QrzQslRDate ?? DBNull.Value;
                    insertSQL.Parameters[30].Value = qso.QrzDeletedEntity;
                    insertSQL.Parameters[31].Value = qso.EqslQslRcvd;
                    insertSQL.Parameters[32].Value = (object)qso.EqslQslRDate ?? DBNull.Value;
                    insertSQL.Parameters[33].Value = qso.EqslDeletedEntity;
                    insertSQL.Parameters[34].Value = qso.ClublogQslRcvd;
                    insertSQL.Parameters[35].Value = (object)qso.ClublogQslRDate ?? DBNull.Value;
                    insertSQL.Parameters[36].Value = qso.ClublogDeletedEntity;
                    insertSQL.Parameters[37].Value = qso.PaperQslRcvd;
                    insertSQL.Parameters[38].Value = (object)qso.State ?? DBNull.Value;
                    insertSQL.Parameters[39].Value = Blank(qso.Iota);
                    insertSQL.Parameters[40].Value = Blank(qso.SotaRef);
                    insertSQL.Parameters[41].Value = Blank(qso.PotaRef);
                    insertSQL.Parameters[42].Value = Blank(qso.WwffRef);
                    insertSQL.Parameters[43].Value = Blank(qso.Sig);
                    insertSQL.Parameters[44].Value = Blank(qso.SigInfo);
                    insertSQL.Parameters[45].Value = Blank(qso.CreditGranted);
                    insertSQL.Parameters[46].Value = Blank(qso.Cnty);
                    insertSQL.Parameters[47].Value = Blank(qso.QslVia);
                    insertSQL.Parameters[48].Value = Blank(qso.QslRDate);
                    insertSQL.Parameters[49].Value = Blank(qso.QslSent);
                    insertSQL.Parameters[50].Value = Blank(qso.ContestId);
                    insertSQL.Parameters[51].Value = Blank(qso.TimeOff);
                    insertSQL.Parameters[52].Value = Blank(qso.DateOff);
                    SetCarried(insertSQL.Parameters[53], qso.ExtraAdif);
                    insertSQL.Parameters[54].Value = Blank(qso.Qth);

                    insertSQL.Parameters[55].Value = qso.DxccCode > 0 ? (object)qso.DxccCode : DBNull.Value;
                    insertSQL.Parameters[56].Value = Blank(qso.Notes);
                    insertSQL.Parameters[57].Value = Blank(qso.MyWwffRef);
                    insertSQL.Parameters[58].Value = statusesFromQso ? qso.EqslStatus : 1;
                    insertSQL.Parameters[59].Value = statusesFromQso ? qso.QrzStatus : 1;
                    insertSQL.Parameters[60].Value = statusesFromQso ? qso.ClublogStatus : 1;
                    insertSQL.Parameters[61].Value = Blank(qso.MyPotaRef);

                    try
                    {
                        insertSQL.ExecuteNonQuery();
                        if (undo != null) stored.Add(con.LastInsertRowId);
                    }
                    catch (Exception ex)
                    {
                        faultyQso++;
                        if (failed != null) failed.Add(new KeyValuePair<QSO, string>(qso, ex.Message));
                        // Debug.WriteLine reaches a debugger and nobody else - in a shipped build it goes
                        // nowhere. A QSO that did not make it into the log is exactly the thing that must
                        // still be answerable a week later, so it goes in the file, named.
                        Log.Warn("QSO " + (qso != null ? (qso.DXCall ?? "?") : "?") + " on " +
                                 (qso != null ? (qso.Date ?? "?") : "?") + " could not be inserted: " + ex.Message);
                    }

                    processedQso++;
                    progressCallback?.Invoke(processedQso);
                }

                try
                {
                    transaction.Commit();
                    if (undo != null) undo.AddedIds.AddRange(stored);
                }
                catch
                {
                    transaction.Rollback();
                    throw;
                }
            }

            return faultyQso;
            }
        }
        // MANY WRITES AS ONE COMMIT. SQLite gives every statement its own transaction unless told
        // otherwise, and a commit means waiting for the disk - which is invisible for one QSO and
        // ruinous for thousands. The Log Fixer correcting 4,376 country spellings did 4,376 commits
        // and appeared to hang; inside one transaction the same work is a single commit at the end.
        //
        // The lock is the same one every writer here takes, and Monitor is re-entrant, so the Update
        // calls inside the action nest quietly. SQLite's transactions belong to the CONNECTION, so
        // those calls join this one without having to be told about it.
        //
        // If the action throws, nothing is committed: the log is left exactly as it was.
        public void RunInTransaction(Action work)
        {
            if (work == null) return;
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) { work(); return; }
                using (var tx = con.BeginTransaction())
                {
                    work();
                    tx.Commit();
                }
            }
        }

        // GROUP EDIT (Log Workshop, 2026-12-17): writes many already-changed QSOs back in ONE
        // transaction - all of them or none. Update throws on a failed write, which rolls the whole
        // group back, so the caller can put its in-memory values back and nothing is half-changed.
        public void UpdateMany(IList<QSO> qsos)
        {
            if (qsos == null || qsos.Count == 0) return;
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open)
                    throw new InvalidOperationException("The database is not open.");
                RunInTransaction(() => { foreach (var q in qsos) Update(q); });
            }
        }

        public void Update(QSO qso)
        {
            BumpContentVersion();   // this write can change who is in the log or what they are called
            lock (_dbLock)
            {
            if (con != null && con.State == System.Data.ConnectionState.Open)
            {
                // Copy-to-log: an edit must keep the linked partner (copy or original) identical. Collect
                // this QSO plus any linked row (parent original + child copies) and apply the same DATA
                // update to each. We never touch their log_id / source_qso_id / upload-status here, so a
                // one-shot loop is safe and cannot ping-pong.
                var ids = new List<long> { qso.id };
                try
                {
                    using (var pc = new SQLiteCommand("SELECT source_qso_id FROM qso WHERE Id = ?", con))
                    {
                        pc.Parameters.Add(new SQLiteParameter(null, (long)qso.id));
                        var o = pc.ExecuteScalar();
                        if (o != null && o != DBNull.Value) { long pid = Convert.ToInt64(o); if (pid > 0 && !ids.Contains(pid)) ids.Add(pid); }
                    }
                    using (var cc = new SQLiteCommand("SELECT Id FROM qso WHERE source_qso_id = ?", con))
                    {
                        cc.Parameters.Add(new SQLiteParameter(null, (long)qso.id));
                        using (var rdr = cc.ExecuteReader())
                            while (rdr.Read()) { long cid = Convert.ToInt64(rdr["Id"]); if (!ids.Contains(cid)) ids.Add(cid); }
                    }
                }
                // Best-effort: at minimum the QSO itself is updated below. Written down all the same,
                // because the consequence of failing here is the one thing an operator would never
                // suspect - the edit lands on this QSO and its copy in the other log keeps the old text.
                catch (Exception ex) { Log.Swallow(ex); }

                const string sql = "UPDATE qso SET my_callsign = @my_callsign ,operator = @operator ,my_square = @my_square,my_locator = @my_locator,dx_locator = @dx_locator,frequency = @frequency,band = @band,dx_callsign = @dx_callsign,rst_rcvd = @rst_rcvd,rst_sent = @rst_sent,date = @date,time = @time,mode = @mode,submode = @submode,exchange = @exchange,comment = @comment,name = @name,country = @country,continent = @continent,cq_zone = @cq_zone,itu_zone = @itu_zone,state = @state,qth = @qth,distance = @distance,dxcc = @dxcc,prop_mode = @prop_mode,sat_name = @sat_name, soapbox = @soapbox,iota = @iota,sota_ref = @sota_ref,pota_ref = @pota_ref,wwff_ref = @wwff_ref,sig = @sig,sig_info = @sig_info,my_wwff_ref = @my_wwff_ref,my_pota_ref = @my_pota_ref,notes = @notes,contest_id = @contest_id,cnty = @cnty,credit_granted = @credit_granted,qsl_sent = @qsl_sent WHERE id = @id";
                qso.FillDistance();   // the grids may have been edited, so measure again
                try
                {
                    // the QSO and its copy in another log: both or none (2026-12-27)
                    using (var tx = ids.Count > 1 && con.AutoCommit ? con.BeginTransaction() : null)
                    {
                    foreach (var uid in ids)
                    {
                        using (SQLiteCommand insertSQL = new SQLiteCommand(sql, con))
                        {
                        insertSQL.Parameters.Add(new SQLiteParameter("@my_callsign", qso.MyCall));
                        insertSQL.Parameters.Add(new SQLiteParameter("@operator", qso.Operator));
                        insertSQL.Parameters.Add(new SQLiteParameter("@my_square", qso.STX));
                        insertSQL.Parameters.Add(new SQLiteParameter("@my_locator", qso.MyLocator));
                        insertSQL.Parameters.Add(new SQLiteParameter("@dx_locator", qso.DXLocator));
                        insertSQL.Parameters.Add(new SQLiteParameter("@frequency", qso.Freq));
                        insertSQL.Parameters.Add(new SQLiteParameter("@band", qso.Band));
                        insertSQL.Parameters.Add(new SQLiteParameter("@dx_callsign", qso.DXCall));
                        insertSQL.Parameters.Add(new SQLiteParameter("@rst_rcvd", qso.RST_RCVD));
                        insertSQL.Parameters.Add(new SQLiteParameter("@rst_sent", qso.RST_SENT));
                        insertSQL.Parameters.Add(new SQLiteParameter("@date", qso.Date));
                        insertSQL.Parameters.Add(new SQLiteParameter("@time", qso.Time));
                        insertSQL.Parameters.Add(new SQLiteParameter("@mode", qso.Mode));
                        insertSQL.Parameters.Add(new SQLiteParameter("@submode", qso.SUBMode));
                        insertSQL.Parameters.Add(new SQLiteParameter("@exchange", qso.SRX));
                        insertSQL.Parameters.Add(new SQLiteParameter("@comment", qso.Comment));
                        insertSQL.Parameters.Add(new SQLiteParameter("@name", qso.Name));
                        insertSQL.Parameters.Add(new SQLiteParameter("@country", qso.Country));
                        insertSQL.Parameters.Add(new SQLiteParameter("@continent", qso.Continent));
                        insertSQL.Parameters.Add(new SQLiteParameter("@cq_zone", qso.CQZone));
                        insertSQL.Parameters.Add(new SQLiteParameter("@itu_zone", qso.ITUZone));
                        insertSQL.Parameters.Add(new SQLiteParameter("@state", qso.State));
                        insertSQL.Parameters.Add(new SQLiteParameter("@qth", qso.Qth));
                        insertSQL.Parameters.Add(new SQLiteParameter("@distance", (object)qso.Distance ?? DBNull.Value));

                        insertSQL.Parameters.Add(new SQLiteParameter("@dxcc", qso.DxccCode > 0 ? (object)qso.DxccCode : DBNull.Value));
                        insertSQL.Parameters.Add(new SQLiteParameter("@prop_mode", qso.PROP_MODE));
                        insertSQL.Parameters.Add(new SQLiteParameter("@sat_name", qso.SAT_NAME));
                        insertSQL.Parameters.Add(new SQLiteParameter("@soapbox", qso.SOAPBOX));
                        // ADIF NOTES. The edit window shows it, so this statement has to write it -
                        // a box that takes what is typed and drops it is worse than no box at all.
                        insertSQL.Parameters.Add(new SQLiteParameter("@notes", Blank(qso.Notes)));
                        // THE SAME THREE, FOR THE SAME REASON. Contest ID, County and Credit Granted have
                        // had boxes in the edit window since the row was added, and this statement never
                        // named their columns: the window took what was typed, wrote it onto the QSO in
                        // memory, and the next read of the log brought the old value back. Safe to write
                        // from here because every reader that produces a QSO for this method selects the
                        // whole row (SELECT *, or every column but extra_adif) and ReadActivityFields
                        // fills all three - so an unedited QSO writes back what it already held.
                        // extra_adif is deliberately NOT here: it is the one column the main log read
                        // leaves out, so a QSO from the table carries none of it and writing it would
                        // empty the carried ADIF of every contact edited.
                        insertSQL.Parameters.Add(new SQLiteParameter("@contest_id", Blank(qso.ContestId)));
                        insertSQL.Parameters.Add(new SQLiteParameter("@cnty", Blank(qso.Cnty)));
                        insertSQL.Parameters.Add(new SQLiteParameter("@credit_granted", Blank(qso.CreditGranted)));
                        // ADIF QSL_SENT: the edit window's "Paper QSL sent" tick. Read back by ReadActivityFields too.
                        insertSQL.Parameters.Add(new SQLiteParameter("@qsl_sent", Blank(qso.QslSent)));
                        AddActivityParams(insertSQL, qso, "@");
                        insertSQL.Parameters.Add(new SQLiteParameter("@id", uid));
                        insertSQL.ExecuteNonQuery();
                        }
                    }
                    tx?.Commit();
                    }
                }
                catch (Exception ex)
                {
                    throw new Exception(ex.Message);
                }
            }
            }
        }
        // forUndo: the rows are kept aside first, for RestoreQsos. Every delete that offers Undo says so.
        public void Delete(int Id, bool forUndo = false)
        {
            BumpContentVersion();   // this write can change who is in the log or what they are called
            lock (_dbLock)
            {
            if (con != null && con.State == System.Data.ConnectionState.Open)
            {
                // Copy-to-log: a single-QSO delete removes the contact EVERYWHERE. Follow the copy link
                // in BOTH directions — this QSO's copy (child: source_qso_id = Id), and, if this is itself
                // a copy, its original (parent: Id = this row's source_qso_id) plus that original's other
                // copies. Whole-log delete uses a different path (bulk by log_id) and does NOT cascade.
                var ids = new List<long> { Id };
                try
                {
                    long parent = 0;
                    using (var pc = new SQLiteCommand("SELECT source_qso_id FROM qso WHERE Id = ?", con))
                    {
                        pc.Parameters.Add(new SQLiteParameter(null, (long)Id));
                        var o = pc.ExecuteScalar();
                        if (o != null && o != DBNull.Value) parent = Convert.ToInt64(o);
                    }
                    if (parent > 0 && !ids.Contains(parent)) ids.Add(parent);
                    using (var cc = new SQLiteCommand("SELECT Id FROM qso WHERE source_qso_id = ?", con))
                    {
                        cc.Parameters.Add(new SQLiteParameter(null, (long)Id));
                        using (var rdr = cc.ExecuteReader())
                            while (rdr.Read()) { long cid = Convert.ToInt64(rdr["Id"]); if (!ids.Contains(cid)) ids.Add(cid); }
                    }
                    if (parent > 0)
                        using (var sc = new SQLiteCommand("SELECT Id FROM qso WHERE source_qso_id = ?", con))
                        {
                            sc.Parameters.Add(new SQLiteParameter(null, parent));
                            using (var rdr = sc.ExecuteReader())
                                while (rdr.Read()) { long sid = Convert.ToInt64(rdr["Id"]); if (!ids.Contains(sid)) ids.Add(sid); }
                        }
                }
                // Best-effort link lookup; the QSO itself is still deleted below. Written down because
                // the failure leaves the copy in the other log behind, alone, looking deliberate.
                catch (Exception ex) { Log.Swallow(ex); }

                try
                {
                    // the QSO and its copies in other logs: all or none (2026-12-27)
                    using (var tx = (ids.Count > 1 || forUndo) && con.AutoCommit ? con.BeginTransaction() : null)
                    {
                    // Not kept is not a reason to refuse the delete: Undo then does what it can from memory.
                    if (forUndo)
                        try { KeepForUndo(Id, ids); }
                        catch (Exception ex) { Log.Warn("The deleted QSO could not be kept whole for Undo: " + ex.Message); }
                    foreach (var delId in ids)
                    {
                        using (var del = new SQLiteCommand("DELETE FROM qso WHERE Id = ?", con))
                        {
                            del.Parameters.Add(new SQLiteParameter(null, delId));
                            del.ExecuteNonQuery();
                        }
                        // And what the Log Fixer wrote down about it: a record of a change to a
                        // contact that no longer exists is not history, it is litter.
                        ForgetFixHistory(delId);
                    }
                    tx?.Commit();
                    }
                }
                catch (Exception ex)
                {
                    throw new Exception(ex.Message);
                }
            }
            }
        }
        public void DeleteAll()
        {
            BumpContentVersion();   // this write can change who is in the log or what they are called
            lock (_dbLock)
            {
            if (con != null && con.State == System.Data.ConnectionState.Open)
            {
                try
                {
                    using (var deleteSQL = new SQLiteCommand("DELETE FROM qso", con))
                        deleteSQL.ExecuteNonQuery();
                }
                catch (Exception ex)
                {
                    throw new Exception(ex.Message);
                }
            }
            }
        }

        // Deletes only the QSOs of one log (used by "Import ADIF -> Replace", which replaces just the
        // active log, not every log in the database).
        public void DeleteQSOsForLog(long logId)
        {
            BumpContentVersion();   // this write can change who is in the log or what they are called
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("DELETE FROM qso WHERE log_id = ?", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, logId));
                    cmd.ExecuteNonQuery();
                }
        }
        // The six activity-program columns AND the carried ADIF text, read in one place. Every QSO
        // reader in this file calls this rather than repeating the lines, so a seventh program field
        // can never be added to some readers and forgotten in others.
        //
        // Guarded by HasColumn because a database that has not been through the migration yet - an old
        // backup opened by the Restore button, for instance - has no such columns, and rdr["iota"]
        // would throw rather than return null.
        private static void ReadActivityFields(SQLiteDataReader rdr, QSO q)
        {
            // Each field is found by its column NUMBER, looked up once here instead of the reader
            // finding the name's position again for every call. Nineteen fields, on every QSO of every
            // query in this file, so the saving is nineteen name searches per row.
            //
            // "as string" is kept exactly as it was: it yields null for a NULL column (DBNull is not a
            // string), and null is what "this QSO has no reference" means everywhere downstream. That
            // is NOT the same as the empty string TextAt gives the plain columns, and the difference
            // matters - an empty SIG would be exported as a field with no value.
            int o;
            if ((o = Ordinal(rdr, "iota")) >= 0) q.Iota = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "sota_ref")) >= 0) q.SotaRef = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "pota_ref")) >= 0) q.PotaRef = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "wwff_ref")) >= 0) q.WwffRef = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "sig")) >= 0) q.Sig = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "sig_info")) >= 0) q.SigInfo = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "my_wwff_ref")) >= 0) q.MyWwffRef = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "my_pota_ref")) >= 0) q.MyPotaRef = rdr.GetValue(o) as string;
            // The award / QSL record and the carried remainder. Read alongside the activity references for
            // the same reason: this is the ONE place every reader goes through, and a field that is
            // written but not read back is a field silently lost on the next export.
            if ((o = Ordinal(rdr, "credit_granted")) >= 0) q.CreditGranted = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "cnty")) >= 0) q.Cnty = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "qsl_via")) >= 0) q.QslVia = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "qsl_rdate")) >= 0) q.QslRDate = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "qsl_sent")) >= 0) q.QslSent = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "contest_id")) >= 0) q.ContestId = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "time_off")) >= 0) q.TimeOff = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "date_off")) >= 0) q.DateOff = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "notes")) >= 0) q.Notes = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "extra_adif")) >= 0) q.ExtraAdif = UnpackCarriedAdif(CarriedValue(rdr, o));
            // ADIF QTH (the worked station's town). Read here, in the one place every reader in this file
            // goes through, rather than repeated per query the way state is - a field that is written but
            // read back by only some of the readers is a field that vanishes from whichever screen uses
            // the other query.
            if ((o = Ordinal(rdr, "qth")) >= 0) q.Qth = rdr.GetValue(o) as string;
            if ((o = Ordinal(rdr, "distance")) >= 0 && !rdr.IsDBNull(o))
            {
                int km;
                if (int.TryParse(Convert.ToString(rdr.GetValue(o)), out km)) q.Distance = km;
            }
            if ((o = Ordinal(rdr, "dxcc")) >= 0 && !rdr.IsDBNull(o))
            {
                int code;
                if (int.TryParse(Convert.ToString(rdr.GetValue(o)), out code)) q.DxccCode = code;
            }

            // THE CONFIRMATION TICKS, for the same reason as qth above: whether a contact is confirmed
            // belongs to the contact, not to the query that happened to fetch it.
            //
            // The reference rows the main window shows from another log (the blue "also worked here"
            // rows) are read by GetQsosWithCallsignInLog, which fetched 25 fields and none of these -
            // so a QSO confirmed at LoTW showed its tick in its own log and an empty cell as a blue
            // row, for the very same contact. Read here, no query can lose them again.
            //
            // A reader that has already filled these from its own pre-computed ordinals simply writes
            // the same values twice; the ordinals come from a cached map, so it costs a lookup.
            ReadQslFlag(rdr, "lotw_qsl_rcvd",    v => q.LotwQslRcvd = v);
            ReadQslFlag(rdr, "qrz_qsl_rcvd",     v => q.QrzQslRcvd = v);
            ReadQslFlag(rdr, "eqsl_qsl_rcvd",    v => q.EqslQslRcvd = v);
            ReadQslFlag(rdr, "clublog_qsl_rcvd", v => q.ClublogQslRcvd = v);
            ReadQslFlag(rdr, "paper_qsl_rcvd",   v => q.PaperQslRcvd = v);

            // The dates behind the ticks: the grid's tooltip shows "confirmed on ...", which was blank
            // on those same rows.
            if ((o = Ordinal(rdr, "lotw_qsl_rdate")) >= 0)    q.LotwQslRDate = TextAt(rdr, o);
            if ((o = Ordinal(rdr, "qrz_qsl_rdate")) >= 0)     q.QrzQslRDate = TextAt(rdr, o);
            if ((o = Ordinal(rdr, "eqsl_qsl_rdate")) >= 0)    q.EqslQslRDate = TextAt(rdr, o);
            if ((o = Ordinal(rdr, "clublog_qsl_rdate")) >= 0) q.ClublogQslRDate = TextAt(rdr, o);
        }

        // One confirmation flag: absent column or NULL leaves the QSO as it was, so an old database
        // that predates the column reads exactly as it did before.
        private static void ReadQslFlag(SQLiteDataReader rdr, string column, Action<int> set)
        {
            int o = Ordinal(rdr, column);
            if (o < 0 || rdr.IsDBNull(o)) return;
            set(Convert.ToInt32(rdr.GetValue(o)));
        }

        // The write half of ReadActivityFields: binds the same six fields in the same fixed order.
        // An empty box is stored as NULL rather than "", so "has no reference" is one value in the
        // database and not two.
        private static void AddActivityParams(SQLiteCommand cmd, QSO qso, string prefix)
        {
            cmd.Parameters.Add(new SQLiteParameter(prefix + "iota", Blank(qso.Iota)));
            cmd.Parameters.Add(new SQLiteParameter(prefix + "sota_ref", Blank(qso.SotaRef)));
            cmd.Parameters.Add(new SQLiteParameter(prefix + "pota_ref", Blank(qso.PotaRef)));
            cmd.Parameters.Add(new SQLiteParameter(prefix + "wwff_ref", Blank(qso.WwffRef)));
            cmd.Parameters.Add(new SQLiteParameter(prefix + "sig", Blank(qso.Sig)));
            cmd.Parameters.Add(new SQLiteParameter(prefix + "sig_info", Blank(qso.SigInfo)));
            // MY park (ADIF MY_WWFF_REF). Seventh, after sig_info, in every statement that binds these.
            cmd.Parameters.Add(new SQLiteParameter(prefix + "my_wwff_ref", Blank(qso.MyWwffRef)));
            // MY POTA park (ADIF MY_POTA_REF). Eighth, after my_wwff_ref, for the same reason.
            cmd.Parameters.Add(new SQLiteParameter(prefix + "my_pota_ref", Blank(qso.MyPotaRef)));
        }

        // ── the fields a QSO CARRIES from the file it was imported from ───
        //
        // The award / QSL record plus the raw remainder. Kept as one named group with one binder, so the
        // statements that write a whole QSO (undo-delete, copy-to-log) cannot list a different set of
        // columns from the values they bind - the failure mode that quietly empties a field.
        private const string CarriedColumns = "credit_granted,cnty,qsl_via,qsl_rdate,qsl_sent,contest_id,time_off,date_off,notes,extra_adif";
        // NB @qslrd, not @qrd: @qrd is already the QRZ confirmation date in the undo-delete statement, and
        // two parameters of one name would silently bind the same value to both columns.
        private const string CarriedValues = "@cg,@cnty,@qvia,@qslrd,@qsent,@cid,@toff,@doff,@notes,@extra";

        private static void AddCarriedParams(SQLiteCommand cmd, QSO qso)
        {
            cmd.Parameters.Add(new SQLiteParameter("@cg", Blank(qso.CreditGranted)));
            cmd.Parameters.Add(new SQLiteParameter("@cnty", Blank(qso.Cnty)));
            cmd.Parameters.Add(new SQLiteParameter("@qvia", Blank(qso.QslVia)));
            cmd.Parameters.Add(new SQLiteParameter("@qslrd", Blank(qso.QslRDate)));
            cmd.Parameters.Add(new SQLiteParameter("@qsent", Blank(qso.QslSent)));
            cmd.Parameters.Add(new SQLiteParameter("@cid", Blank(qso.ContestId)));
            cmd.Parameters.Add(new SQLiteParameter("@toff", Blank(qso.TimeOff)));
            cmd.Parameters.Add(new SQLiteParameter("@doff", Blank(qso.DateOff)));
            cmd.Parameters.Add(new SQLiteParameter("@notes", Blank(qso.Notes)));
            cmd.Parameters.Add(new SQLiteParameter("@extra", PackCarriedAdif(Blank(qso.ExtraAdif))));
        }

        // ── FILLING IN NOTES FOR QSOs THAT CARRIED IT BEFORE THERE WAS A COLUMN ──────────────────
        //
        // NOTES joined credit_granted, cnty and the rest as a column of its own after already having
        // been carried, unreadable, inside extra_adif for however many imports came before it. This
        // reads it back out for the QSOs that already have it sitting there, the same way
        // BackfillEntityCodes fills in the DXCC number for QSOs logged before that column existed.
        //
        // NOTHING IS REMOVED FROM extra_adif. GenerateAdif's own de-duplication (AppendImportedFields)
        // already skips a field the record has already written under its own column, so a QSO backfilled
        // here is not written out twice on the next export - and the raw text is left alone rather than
        // edited on a guess about what else might be reading it.
        //
        // Only ever touches a row whose notes is still empty, so it can be interrupted, run again, and
        // never do the same row twice.
        //
        // ONCE PER FILE, NOT ONCE PER START. The SEARCH is what costs, not the filling: extra_adif holds
        // the whole raw record, no index can answer a LIKE against the middle of it, so the database
        // reads every QSO's carried text off the disk - measured at 13.3 seconds on a log of this size,
        // finding nothing, with _dbLock held for all of it and the window unable to answer a mouse wheel
        // for twelve of them. And it is a repair of what was imported BEFORE the column existed: every
        // import since writes NOTES into its own column (HolyLogParser fills QSO.Notes, AddCarriedParams
        // stores it, and "notes" is on the list of fields not re-stashed into extra_adif), so once the
        // file has been read through there is nothing a second pass could find. The mark is kept in
        // db_state, which travels with the file: restore a backup made before the column existed and it
        // is repaired again, which is right.
        private const string NotesBackfilledKey = "notes_backfilled";

        public int BackfillNotesFromExtraAdif(Action<int, int> progress = null)
        {
            if (GetDbState(NotesBackfilledKey) == "1") return 0;

            var sinceCalled = System.Diagnostics.Stopwatch.StartNew();
            lock (_dbLock)
            {
                Log.Warn("STARTUP  notes backfill: got the database after "
                         + sinceCalled.ElapsedMilliseconds + " ms");
                if (con == null || con.State != ConnectionState.Open) return 0;

                var rows = new List<KeyValuePair<long, string>>();
                try
                {
                    // SQLite's LIKE is case-insensitive over ASCII by default, so this catches "notes",
                    // "NOTES" and anything in between without needing to know which case an old import
                    // happened to write.
                    using (var cmd = new SQLiteCommand(
                        "SELECT Id, extra_adif FROM qso WHERE (notes IS NULL OR notes = '') "
                        + "AND extra_adif LIKE '%<notes:%'", con))
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                        {
                            string extra = rdr["extra_adif"] as string;
                            if (string.IsNullOrEmpty(extra)) continue;
                            rows.Add(new KeyValuePair<long, string>(Convert.ToInt64(rdr["Id"]), extra));
                        }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); return 0; }

                Log.Warn("STARTUP  notes backfill: " + rows.Count + " QSO(s) to fill, found in "
                         + sinceCalled.ElapsedMilliseconds + " ms");
                // A search that finds nothing is a finished job, not a job to try again tomorrow - it is
                // the whole file read through, which is exactly what the mark records.
                if (rows.Count == 0) { SetDbState(NotesBackfilledKey, "1"); return 0; }

                int filled = 0, done = 0;
                bool wentAllTheWay = false;
                try
                {
                    using (var tx = con.BeginTransaction())
                    using (var upd = new SQLiteCommand("UPDATE qso SET notes = @n WHERE Id = @id", con, tx))
                    {
                        upd.Parameters.Add(new SQLiteParameter("@n"));
                        upd.Parameters.Add(new SQLiteParameter("@id"));
                        foreach (var row in rows)
                        {
                            done++;
                            string note = ExtractAdifField(row.Value, "notes");
                            if (!string.IsNullOrEmpty(note))
                            {
                                upd.Parameters[0].Value = note;
                                upd.Parameters[1].Value = row.Key;
                                try { if (upd.ExecuteNonQuery() > 0) filled++; }
                                catch (Exception swallowed) { Log.Swallow(swallowed); }
                            }

                            if (progress != null && (done % 500 == 0 || done == rows.Count))
                                progress(done, rows.Count);
                        }
                        tx.Commit();
                        wentAllTheWay = true;
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                // Only a pass that reached the end is marked done. One that threw halfway has left rows
                // unread, and must be free to run again on the next start.
                if (wentAllTheWay) SetDbState(NotesBackfilledKey, "1");

                Log.Warn("STARTUP  notes backfill: DONE, held the database for "
                         + sinceCalled.ElapsedMilliseconds + " ms in all");
                return filled;
            }
        }

        // One "<field:len>value" tag out of a raw carried-ADIF fragment, read the same way
        // HolyLogParser.AdifValue reads it - duplicated here in miniature rather than exposed across the
        // assembly boundary for this one, one-time use.
        private static string ExtractAdifField(string raw, string field)
        {
            if (string.IsNullOrEmpty(raw)) return null;

            var m = Regex.Match(raw, "<" + field + @":(\d{1,7})(?::[a-zA-Z])?>", RegexOptions.IgnoreCase);
            if (!m.Success) return null;

            int len;
            if (!int.TryParse(m.Groups[1].Value, out len) || len < 0) return null;
            int start = m.Index + m.Length;
            if (start >= raw.Length) return string.Empty;
            if (start + len > raw.Length) len = raw.Length - start;
            return raw.Substring(start, len);
        }

        // ── FILLING IN THE ENTITY NUMBER FOR QSOs LOGGED BEFORE THERE WAS A COLUMN ────────────────
        //
        // Every QSO in every log, once. A column that is filled for new contacts and empty for the
        // 28,000 already in the log is worse than no column at all: anything reading it would have to
        // ask "is this a QSO with no entity, or a QSO from before we stored one?", and there would be no
        // way to tell. So the answer is worked out for the old ones too, from the callsign and the QSO's
        // own date - the same question the statistics ask every time they open.
        //
        // Only ever writes a row whose dxcc is NULL, so it can be interrupted, run again, and never
        // touches a number that is already there - including one the operator has corrected by hand.
        // Returns how many rows it filled.
        public int BackfillEntityCodes(Func<string, string, int> codeForCall, Action<int, int> progress = null)
        {
            if (codeForCall == null) return 0;

            // TIMED, AND THE WAIT FOR THE LOCK TIMED TOO. This runs on a background thread at startup
            // and holds _dbLock for its whole run, so anything the WINDOW asks the database meanwhile
            // stands and waits. Whether that is what costs the operator ten seconds of his start is a
            // question about numbers, and these are the numbers.
            var sinceCalled = System.Diagnostics.Stopwatch.StartNew();
            lock (_dbLock)
            {
                Log.Warn("STARTUP  entity backfill: got the database after "
                         + sinceCalled.ElapsedMilliseconds + " ms");
                if (con == null || con.State != ConnectionState.Open) return 0;

                var rows = new List<KeyValuePair<long, KeyValuePair<string, string>>>();
                try
                {
                    using (var cmd = new SQLiteCommand(
                        "SELECT Id, dx_callsign, date FROM qso WHERE dxcc IS NULL", con))
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                        {
                            string call = rdr["dx_callsign"] as string;
                            if (string.IsNullOrWhiteSpace(call)) continue;
                            rows.Add(new KeyValuePair<long, KeyValuePair<string, string>>(
                                Convert.ToInt64(rdr["Id"]),
                                new KeyValuePair<string, string>(call, rdr["date"] as string)));
                        }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); return 0; }

                Log.Warn("STARTUP  entity backfill: " + rows.Count + " QSO(s) to fill, found in "
                         + sinceCalled.ElapsedMilliseconds + " ms");
                if (rows.Count == 0) return 0;

                int filled = 0, done = 0;
                try
                {
                    using (var tx = con.BeginTransaction())
                    using (var upd = new SQLiteCommand("UPDATE qso SET dxcc = @c WHERE Id = @id", con, tx))
                    {
                        upd.Parameters.Add(new SQLiteParameter("@c"));
                        upd.Parameters.Add(new SQLiteParameter("@id"));
                        foreach (var row in rows)
                        {
                            done++;
                            int code = 0;
                            try { code = codeForCall(row.Value.Key, row.Value.Value); }
                            catch (Exception swallowed) { Log.Swallow(swallowed); }

                            // 0 is written as 0, not left NULL: "this contact belongs to no entity" is an
                            // answer, and leaving it blank would make the pass do the same work for ever.
                            upd.Parameters[0].Value = code;
                            upd.Parameters[1].Value = row.Key;
                            try { if (upd.ExecuteNonQuery() > 0) filled++; }
                            catch (Exception swallowed) { Log.Swallow(swallowed); }

                            if (progress != null && (done % 500 == 0 || done == rows.Count))
                                progress(done, rows.Count);
                        }
                        tx.Commit();
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                Log.Warn("STARTUP  entity backfill: DONE, held the database for "
                         + sinceCalled.ElapsedMilliseconds + " ms in all");
                return filled;
            }
        }

        private static object Blank(string s)
        {
            return string.IsNullOrWhiteSpace(s) ? (object)DBNull.Value : s.Trim();
        }

        // "Does this reader have that column?" - asked 18 times for EVERY QSO read (see
        // ReadActivityFields), because an old database that has not been through the migration has no
        // such column and rdr["iota"] would throw rather than return null.
        //
        // It used to answer by scanning all ~60 column names with a case-insensitive compare, every
        // time. That is 18 x 60 string comparisons per row: about 30 MILLION of them for a 28,454-QSO
        // log, and it is where opening that log spent its ELEVEN SECONDS - measured with the timing this
        // path now writes to the log, 10.9 s of an 11.2 s switch, while the same query in raw SQL takes
        // under a second.
        //
        // The names are the same for the whole reader, so they are collected once per reader and then
        // answered from a table. Held in a [ThreadStatic] pair rather than a dictionary keyed by reader:
        // readers are used and disposed one at a time on the thread doing the reading, so this both
        // holds nothing after the read and needs no locking.
        //
        // What is collected is the column's NUMBER, not merely its name, because reading a field by
        // name - rdr["dx_callsign"] - makes the reader find that name's position again on every single
        // call, the same linear scan this was built to end. With the number in hand the field is taken
        // straight out of the row.
        [ThreadStatic] private static SQLiteDataReader _columnsFor;
        [ThreadStatic] private static Dictionary<string, int> _columnOrdinals;

        private static void EnsureColumnMap(SQLiteDataReader rdr)
        {
            if (ReferenceEquals(_columnsFor, rdr)) return;
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rdr.FieldCount; i++) map[rdr.GetName(i)] = i;
            _columnOrdinals = map;
            _columnsFor = rdr;
        }

        private static bool HasColumn(SQLiteDataReader rdr, string name)
        {
            EnsureColumnMap(rdr);
            return _columnOrdinals.ContainsKey(name);
        }

        // The column's position in this reader, or -1 if the database has no such column (an old file
        // that predates it - the Restore button can open one). Callers must check for -1 exactly as
        // they used to check HasColumn.
        private static int Ordinal(SQLiteDataReader rdr, string name)
        {
            EnsureColumnMap(rdr);
            int i;
            return _columnOrdinals.TryGetValue(name, out i) ? i : -1;
        }

        // The text of a column that may be absent or NULL. Empty string for NULL, which is what
        // rdr[name].ToString() gave before - DBNull's own ToString() is "" - so nothing downstream
        // sees a value it did not see before.
        private static string TextAt(SQLiteDataReader rdr, int ordinal)
        {
            if (ordinal < 0 || rdr.IsDBNull(ordinal)) return string.Empty;
            return rdr.GetValue(ordinal).ToString();
        }

        // EVERY COLUMN EXCEPT THE CARRIED ADIF TEXT.
        //
        // extra_adif holds, for each imported QSO, the ADIF fields HolyLogger has no column of its own
        // for - kept word for word so an export gives them back. Measured on this operator's database it
        // is 58 MB of the 62 MB in one log: 93% of everything a log read fetches, for something no screen
        // ever shows. Only the ADIF export reads it, and it fetches it for itself (FillCarriedAdif).
        //
        // Left out by NAME rather than by listing the wanted columns, so a column added to the table in
        // future is read without anyone having to remember this list. ReadActivityFields asks HasColumn
        // before touching it, so a reader without the column simply leaves QSO.ExtraAdif null - and
        // Update never writes that column, so a QSO saved without it in hand keeps its text.
        private string ColumnsExceptCarriedAdif()
        {
            if (_columnsNoAdif != null) return _columnsNoAdif;

            var names = new List<string>();
            using (var cmd = new SQLiteCommand("PRAGMA table_info(qso)", con))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                {
                    string name = r["name"].ToString();
                    if (!string.Equals(name, "extra_adif", StringComparison.OrdinalIgnoreCase))
                        names.Add("\"" + name + "\"");
                }

            _columnsNoAdif = names.Count == 0 ? "*" : string.Join(",", names.ToArray());
            return _columnsNoAdif;
        }
        private string _columnsNoAdif;

        // ── THE CARRIED ADIF, KEPT SQUEEZED ──────────────────────────────────────────────────────
        //
        // extra_adif is the biggest thing in the database by far: 190 MB of this operator's 382 MB,
        // 557 bytes on each of 102,673 QSOs. It is the ADIF fields an imported file carried that this
        // program has no column for, kept word for word so an export gives them back - and much of it
        // is worth nothing (ANT_AZ:0, LAT:N000 00.000, QSO_COMPLETE:Y) or is already in a column of our
        // own (CONT, MY_COUNTRY). It is also why twelve daily backups run to gigabytes.
        //
        // Deflated, it is 2.1x smaller - measured on 2,000 of his own records. NOTHING IS LOST: this is
        // compression, not selection. An export after this change gives back exactly what an export
        // before it gave, byte for byte, which is the whole reason to do it this way round rather than
        // by dropping the fields nobody wants. Dropping them is a bigger saving and a different
        // decision - it changes what an exported file CONTAINS, and that is the operator's call.
        //
        // Stored as a BLOB with a four-byte mark. SQLite columns hold whatever they are given, so the
        // text column takes it without a schema change - and a row still holding plain text (every row
        // written before this, until the migration catches up) is read exactly as it always was.
        private static readonly byte[] CarriedAdifMark = { (byte)'H', (byte)'L', (byte)'Z', (byte)'1' };

        // Small strings are left alone: deflate has overhead, and below a few hundred bytes it can end
        // up bigger than what it was given.
        private const int CarriedAdifCompressAbove = 200;

        // Takes what Blank() gives - either DBNull or the trimmed text - so the call sites read the
        // same as every other parameter around them.
        internal static object PackCarriedAdif(object value)
        {
            string text = value as string;
            if (string.IsNullOrEmpty(text)) return value;
            if (text.Length < CarriedAdifCompressAbove) return value;

            try
            {
                byte[] raw = Encoding.UTF8.GetBytes(text);
                using (var mem = new System.IO.MemoryStream())
                {
                    mem.Write(CarriedAdifMark, 0, CarriedAdifMark.Length);
                    using (var zip = new System.IO.Compression.DeflateStream(
                               mem, System.IO.Compression.CompressionMode.Compress, true))
                        zip.Write(raw, 0, raw.Length);

                    byte[] packed = mem.ToArray();
                    // If it did not pay, keep the text. A record that compresses badly is rare, and a
                    // BLOB that is BIGGER than its own text would be a silly thing to store.
                    return packed.Length < raw.Length ? (object)packed : value;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return value; }
        }

        // Puts a QSO's carried text in a parameter that serves many QSOs. THE KIND IS SAID EVERY TIME
        // (2026-12-26): a parameter keeps the kind of its first value, so in one import a squeezed text
        // after a plain one was saved as the word "System.Byte[]", and a plain one after a squeezed one
        // had its QSO refused.
        private static void SetCarried(SQLiteParameter p, string text)
        {
            object packed = PackCarriedAdif(Blank(text));
            p.DbType = packed is byte[] ? DbType.Binary : DbType.String;
            p.Value = packed;
        }

        // The column as it is really stored: the bytes of a squeezed one, the text of a plain one, or null.
        //
        // NEVER rdr.GetValue OR rdr["extra_adif"] (2026-12-26). The column is declared text, so SQLite's
        // library hands a BLOB in it back as a string: the squeezed bytes came out as unreadable marks,
        // UnpackCarriedAdif took them for plain text, and the fields vanished from every export. The bytes
        // in the file were always whole. CarriedAdifTests holds this.
        private static object CarriedValue(SQLiteDataReader rdr, int ordinal)
        {
            if (rdr.IsDBNull(ordinal)) return null;
            if (rdr.GetFieldAffinity(ordinal) != TypeAffinity.Blob) return rdr.GetValue(ordinal);
            var bytes = new byte[rdr.GetBytes(ordinal, 0, null, 0, 0)];
            if (bytes.Length > 0) rdr.GetBytes(ordinal, 0, bytes, 0, bytes.Length);
            return bytes;
        }

        // Spoiled by the faults above and saved like that (a copied or restored QSO, an import, or a line
        // from a computer with an older version). Nothing can be read out of it; importing the file again
        // fills it in (CompleteExistingQsos).
        private static bool IsSpoiledCarriedAdif(object value)
        {
            return value is string s && (s.StartsWith("HLZ1", StringComparison.Ordinal) || s == "System.Byte[]");
        }

        // The same question, and "is it empty", asked of the database.
        private const string NoCarriedAdifSql =
            "(extra_adif IS NULL OR extra_adif = '' OR (typeof(extra_adif) = 'text' " +
            "AND (extra_adif = 'System.Byte[]' OR substr(extra_adif, 1, 4) = 'HLZ1')))";

        // For the sync diary: plain text, which every version of the program reads. A spoiled one goes as
        // it is, so that the other computer sees it and keeps its own - left out would mean "empty it".
        private static object CarriedForSync(object stored)
        {
            return IsSpoiledCarriedAdif(stored) ? stored : UnpackCarriedAdif(stored);
        }

        // Reads either kind: a squeezed BLOB, or the plain text every row held before this.
        internal static string UnpackCarriedAdif(object value)
        {
            if (value == null || value == DBNull.Value) return null;
            if (IsSpoiledCarriedAdif(value)) return null;   // nothing in it can be read: not shown, not exported

            var blob = value as byte[];
            if (blob == null) return value as string ?? value.ToString();

            if (blob.Length < CarriedAdifMark.Length) return Encoding.UTF8.GetString(blob);
            for (int i = 0; i < CarriedAdifMark.Length; i++)
                if (blob[i] != CarriedAdifMark[i])
                    return Encoding.UTF8.GetString(blob);   // a BLOB that is not ours: plain bytes

            try
            {
                using (var mem = new System.IO.MemoryStream(blob, CarriedAdifMark.Length,
                                                            blob.Length - CarriedAdifMark.Length))
                using (var zip = new System.IO.Compression.DeflateStream(
                           mem, System.IO.Compression.CompressionMode.Decompress))
                using (var outp = new System.IO.MemoryStream())
                {
                    zip.CopyTo(outp);
                    return Encoding.UTF8.GetString(outp.ToArray());
                }
            }
            catch (Exception ex)
            {
                // Never lose the operator's fields over this. A record that cannot be unpacked is
                // reported and left out of the export rather than exported as rubbish.
                Log.Warn("A QSO's carried ADIF could not be unpacked: " + ex.Message);
                return null;
            }
        }

        // Fills in the carried ADIF text for QSOs that are about to be exported - the one place that
        // needs it. One query for the lot, matched back by Id.
        public void FillCarriedAdif(IEnumerable<QSO> qsos)
        {
            if (qsos == null) return;
            var byId = new Dictionary<long, QSO>();
            foreach (QSO q in qsos)
                if (q != null && q.id > 0 && string.IsNullOrEmpty(q.ExtraAdif)) byId[q.id] = q;
            if (byId.Count == 0) return;

            // ASKED FOR BY ID, NOT SIFTED OUT OF THE WHOLE TABLE. This used to read every row in the
            // database that had any carried ADIF at all and throw away all but the wanted ones - and
            // extra_adif is the biggest column there is (190 MB of one operator's 382 MB), so exporting
            // or deleting a log of thirty QSOs still read and unpacked a hundred thousand blobs. The
            // ids are the primary key, so each batch is a straight index lookup.
            //
            // In batches because SQLite allows 999 terms in one statement by default, and the ids are
            // numbers that came out of this database - there is nothing here to quote or escape.
            var wanted = new List<long>(byId.Keys);
            const int IdsPerQuery = 900;

            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return;

                for (int start = 0; start < wanted.Count; start += IdsPerQuery)
                {
                    int take = Math.Min(IdsPerQuery, wanted.Count - start);

                    var sql = new StringBuilder("SELECT Id, extra_adif FROM qso WHERE Id IN (");
                    for (int i = 0; i < take; i++)
                    {
                        if (i > 0) sql.Append(',');
                        sql.Append(wanted[start + i].ToString(CultureInfo.InvariantCulture));
                    }
                    sql.Append(") AND extra_adif IS NOT NULL AND extra_adif <> ''");

                    using (var cmd = new SQLiteCommand(sql.ToString(), con))
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                        {
                            long id = Convert.ToInt64(rdr[0]);
                            QSO q;
                            if (byId.TryGetValue(id, out q)) q.ExtraAdif = UnpackCarriedAdif(CarriedValue(rdr, 1));
                        }
                }
            }
        }

        // Loads only the QSOs stored under one log (what the log table shows for the active log).
        public ObservableCollection<QSO> GetQSOsForLog(long logId, Action<int> progressCallback = null)
        {
            lock (_dbLock)
            {
                ObservableCollection<QSO> qso_list = new ObservableCollection<QSO>();
                int totalCount;
                using (var c = new SQLiteCommand("SELECT count(*) FROM qso WHERE log_id = ?", con))
                {
                    c.Parameters.Add(new SQLiteParameter(null, logId));
                    totalCount = Convert.ToInt32(c.ExecuteScalar());
                }
                int processedCount = 0;
                int lastReportedProgress = -1;
                using (SQLiteCommand cmd = new SQLiteCommand(
                    "SELECT " + ColumnsExceptCarriedAdif() + " FROM qso WHERE log_id = ? ORDER BY date DESC, time DESC", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, logId));
                    using (SQLiteDataReader rdr = cmd.ExecuteReader())
                    {
                        // THE COLUMN NUMBERS, FOUND ONCE FOR THE WHOLE QUERY.
                        //
                        // Every field used to be fetched by name - rdr["dx_callsign"] - and each of those
                        // makes the reader search its ~60 column names for that one. Forty-odd fields per
                        // QSO, 28,454 QSOs in this operator's log: over a million searches to hand over
                        // the same columns in the same order every time. A reader's columns cannot change
                        // while it is open, so their positions are taken here and used for every row.
                        //
                        // Ordinal() answers -1 for a column the database does not have, so an old file
                        // opened by Restore reads what it has and leaves the rest alone, instead of
                        // throwing the way rdr["state"] would.
                        int cId = Ordinal(rdr, "Id"), cComment = Ordinal(rdr, "comment"),
                            cDxCall = Ordinal(rdr, "dx_callsign"), cMode = Ordinal(rdr, "mode"),
                            cSubmode = Ordinal(rdr, "submode"), cExchange = Ordinal(rdr, "exchange"),
                            cFreq = Ordinal(rdr, "frequency"), cBand = Ordinal(rdr, "band"),
                            cMyCall = Ordinal(rdr, "my_callsign"), cOperator = Ordinal(rdr, "operator"),
                            cMySquare = Ordinal(rdr, "my_square"), cMyLocator = Ordinal(rdr, "my_locator"),
                            cDxLocator = Ordinal(rdr, "dx_locator"), cRstRcvd = Ordinal(rdr, "rst_rcvd"),
                            cRstSent = Ordinal(rdr, "rst_sent"), cName = Ordinal(rdr, "name"),
                            cCountry = Ordinal(rdr, "country"), cContinent = Ordinal(rdr, "continent"),
                            cCqZone = Ordinal(rdr, "cq_zone"), cItuZone = Ordinal(rdr, "itu_zone"),
                            cState = Ordinal(rdr, "state"), cTime = Ordinal(rdr, "time"),
                            cDate = Ordinal(rdr, "date"), cPropMode = Ordinal(rdr, "prop_mode"),
                            cSatName = Ordinal(rdr, "sat_name"), cSoapbox = Ordinal(rdr, "soapbox"),
                            cEqslStatus = Ordinal(rdr, "eqsl_status"), cLotwStatus = Ordinal(rdr, "lotw_status"),
                            cQrzStatus = Ordinal(rdr, "qrz_status"), cClublogStatus = Ordinal(rdr, "clublog_status"),
                            cLotwRcvd = Ordinal(rdr, "lotw_qsl_rcvd"), cLotwRDate = Ordinal(rdr, "lotw_qsl_rdate"),
                            cLotwDeleted = Ordinal(rdr, "lotw_deleted_entity"),
                            cQrzRcvd = Ordinal(rdr, "qrz_qsl_rcvd"), cQrzRDate = Ordinal(rdr, "qrz_qsl_rdate"),
                            cQrzDeleted = Ordinal(rdr, "qrz_deleted_entity"),
                            cEqslRcvd = Ordinal(rdr, "eqsl_qsl_rcvd"), cEqslRDate = Ordinal(rdr, "eqsl_qsl_rdate"),
                            cEqslDeleted = Ordinal(rdr, "eqsl_deleted_entity"),
                            cClublogRcvd = Ordinal(rdr, "clublog_qsl_rcvd"), cClublogRDate = Ordinal(rdr, "clublog_qsl_rdate"),
                            cClublogDeleted = Ordinal(rdr, "clublog_deleted_entity"),
                            cPaperRcvd = Ordinal(rdr, "paper_qsl_rcvd"),
                            cReviewState = Ordinal(rdr, "review_state"), cFixerMarks = Ordinal(rdr, "fixer_marks");

                        while (rdr.Read())
                        {
                            QSO q = new QSO();
                            if (cId >= 0) q.id = Convert.ToInt32(rdr.GetValue(cId));
                            q.Comment = TextAt(rdr, cComment);
                            q.DXCall = TextAt(rdr, cDxCall);
                            q.Mode = TextAt(rdr, cMode);
                            q.SUBMode = TextAt(rdr, cSubmode);
                            q.SRX = TextAt(rdr, cExchange);
                            q.Freq = TextAt(rdr, cFreq);
                            q.Band = TextAt(rdr, cBand);
                            q.MyCall = TextAt(rdr, cMyCall);
                            q.Operator = TextAt(rdr, cOperator);
                            q.STX = TextAt(rdr, cMySquare);
                            q.MyLocator = TextAt(rdr, cMyLocator);
                            q.DXLocator = TextAt(rdr, cDxLocator);
                            q.RST_RCVD = TextAt(rdr, cRstRcvd);
                            q.RST_SENT = TextAt(rdr, cRstSent);
                            q.Name = TextAt(rdr, cName);
                            q.Country = TextAt(rdr, cCountry);
                            q.Continent = TextAt(rdr, cContinent);
                            q.CQZone = TextAt(rdr, cCqZone);
                            q.ITUZone = TextAt(rdr, cItuZone);
                            q.State = TextAt(rdr, cState);
                            q.Time = TextAt(rdr, cTime);
                            q.Date = TextAt(rdr, cDate);
                            q.PROP_MODE = TextAt(rdr, cPropMode);
                            q.SAT_NAME = TextAt(rdr, cSatName);
                            q.SOAPBOX = TextAt(rdr, cSoapbox);
                            ReadActivityFields(rdr, q);
                            if (cEqslStatus >= 0 && !rdr.IsDBNull(cEqslStatus)) q.EqslStatus = Convert.ToInt32(rdr.GetValue(cEqslStatus));
                            if (cLotwStatus >= 0 && !rdr.IsDBNull(cLotwStatus)) q.LotwStatus = Convert.ToInt32(rdr.GetValue(cLotwStatus));
                            if (cQrzStatus >= 0 && !rdr.IsDBNull(cQrzStatus)) q.QrzStatus = Convert.ToInt32(rdr.GetValue(cQrzStatus));
                            if (cLotwRcvd >= 0 && !rdr.IsDBNull(cLotwRcvd)) q.LotwQslRcvd = Convert.ToInt32(rdr.GetValue(cLotwRcvd));
                            if (cLotwRDate >= 0 && !rdr.IsDBNull(cLotwRDate)) q.LotwQslRDate = rdr.GetValue(cLotwRDate).ToString();
                            if (cLotwDeleted >= 0 && !rdr.IsDBNull(cLotwDeleted)) q.LotwDeletedEntity = Convert.ToInt32(rdr.GetValue(cLotwDeleted));
                            if (cQrzRcvd >= 0 && !rdr.IsDBNull(cQrzRcvd)) q.QrzQslRcvd = Convert.ToInt32(rdr.GetValue(cQrzRcvd));
                            if (cQrzRDate >= 0 && !rdr.IsDBNull(cQrzRDate)) q.QrzQslRDate = rdr.GetValue(cQrzRDate).ToString();
                            if (cQrzDeleted >= 0 && !rdr.IsDBNull(cQrzDeleted)) q.QrzDeletedEntity = Convert.ToInt32(rdr.GetValue(cQrzDeleted));
                            if (cEqslRcvd >= 0 && !rdr.IsDBNull(cEqslRcvd)) q.EqslQslRcvd = Convert.ToInt32(rdr.GetValue(cEqslRcvd));
                            if (cEqslRDate >= 0 && !rdr.IsDBNull(cEqslRDate)) q.EqslQslRDate = rdr.GetValue(cEqslRDate).ToString();
                            if (cEqslDeleted >= 0 && !rdr.IsDBNull(cEqslDeleted)) q.EqslDeletedEntity = Convert.ToInt32(rdr.GetValue(cEqslDeleted));
                            if (cClublogRcvd >= 0 && !rdr.IsDBNull(cClublogRcvd)) q.ClublogQslRcvd = Convert.ToInt32(rdr.GetValue(cClublogRcvd));
                            if (cClublogRDate >= 0 && !rdr.IsDBNull(cClublogRDate)) q.ClublogQslRDate = rdr.GetValue(cClublogRDate).ToString();
                            if (cClublogDeleted >= 0 && !rdr.IsDBNull(cClublogDeleted)) q.ClublogDeletedEntity = Convert.ToInt32(rdr.GetValue(cClublogDeleted));
                            if (cPaperRcvd >= 0 && !rdr.IsDBNull(cPaperRcvd)) q.PaperQslRcvd = Convert.ToInt32(rdr.GetValue(cPaperRcvd));
                            if (cReviewState >= 0 && !rdr.IsDBNull(cReviewState)) q.ReviewState = Convert.ToInt32(rdr.GetValue(cReviewState));
                            if (cFixerMarks >= 0) q.FixerMarks = rdr.GetValue(cFixerMarks) as string;
                            if (cClublogStatus >= 0 && !rdr.IsDBNull(cClublogStatus)) q.ClublogStatus = Convert.ToInt32(rdr.GetValue(cClublogStatus));
                            q.StandartizeQSO();
                            qso_list.Add(q);

                            processedCount++;
                            if (totalCount > 0)
                            {
                                int progress = (int)Math.Floor((double)processedCount * 100 / totalCount);
                                if (progress > lastReportedProgress)
                                {
                                    lastReportedProgress = progress;
                                    progressCallback?.Invoke(progress);
                                }
                            }
                        }
                    }
                }
                return qso_list;
            }
        }
        // These QSOs as the database holds them now, whatever logs they are in. One that is not in the answer is deleted.
        // Null: it is there, but in no log, so it could not be read.
        public Dictionary<int, QSO> ReadAgain(ICollection<int> ids)
        {
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) throw new InvalidOperationException("The database is not open.");
                var found = new Dictionary<int, QSO>();
                var logs = new HashSet<long>();
                using (var cmd = new SQLiteCommand("SELECT Id, log_id FROM qso", con))
                using (var rdr = cmd.ExecuteReader())
                    while (rdr.Read())
                    {
                        int id = Convert.ToInt32(rdr.GetValue(0));
                        if (!ids.Contains(id)) continue;
                        found[id] = null;
                        if (!rdr.IsDBNull(1)) logs.Add(Convert.ToInt64(rdr.GetValue(1)));
                    }
                foreach (long log in logs)
                    foreach (QSO q in GetQSOsForLog(log))
                        if (found.ContainsKey(q.id)) found[q.id] = q;
                return found;
            }
        }

        // Returns QSOs in a specific log worked with EXACTLY this callsign (case-insensitive), newest
        // first, capped. Used to show "also worked in the copy-target log" rows in the live callsign
        // filter — reference only, so a light cap keeps it snappy.
        //
        // Exact, like the filter it feeds: a part-callsign match listed stations that were never
        // worked, which is worse than listing nothing.
        public List<QSO> GetQsosWithCallsignInLog(long logId, string dxCallsign)
        {
            var list = new List<QSO>();
            if (string.IsNullOrWhiteSpace(dxCallsign)) return list;
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return list;
                using (var cmd = new SQLiteCommand(
                    "SELECT * FROM qso WHERE log_id = @lid AND dx_callsign = @c COLLATE NOCASE ORDER BY date DESC, time DESC LIMIT 1000", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@lid", logId));
                    cmd.Parameters.Add(new SQLiteParameter("@c", dxCallsign.Trim()));
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                        {
                            QSO q = new QSO();
                            if (rdr["Id"] != null) q.id = int.Parse(rdr["Id"].ToString());
                            if (rdr["comment"] != null) q.Comment = rdr["comment"].ToString();
                            if (rdr["dx_callsign"] != null) q.DXCall = rdr["dx_callsign"].ToString();
                            if (rdr["mode"] != null) q.Mode = rdr["mode"].ToString();
                            if (rdr["submode"] != null) q.SUBMode = rdr["submode"].ToString();
                            if (rdr["exchange"] != null) q.SRX = rdr["exchange"].ToString();
                            if (rdr["frequency"] != null) q.Freq = rdr["frequency"].ToString();
                            if (rdr["band"] != null) q.Band = rdr["band"].ToString();
                            if (rdr["my_callsign"] != null) q.MyCall = rdr["my_callsign"].ToString();
                            if (rdr["operator"] != null) q.Operator = rdr["operator"].ToString();
                            if (rdr["my_square"] != null) q.STX = rdr["my_square"].ToString();
                            if (rdr["my_locator"] != null) q.MyLocator = rdr["my_locator"].ToString();
                            if (rdr["dx_locator"] != null) q.DXLocator = rdr["dx_locator"].ToString();
                            if (rdr["rst_rcvd"] != null) q.RST_RCVD = rdr["rst_rcvd"].ToString();
                            if (rdr["rst_sent"] != null) q.RST_SENT = rdr["rst_sent"].ToString();
                            if (rdr["name"] != null) q.Name = rdr["name"].ToString();
                            if (rdr["country"] != null) q.Country = rdr["country"].ToString();
                            if (rdr["continent"] != null) q.Continent = rdr["continent"].ToString();
                            if (rdr["cq_zone"] != null) q.CQZone = rdr["cq_zone"].ToString();
                            if (rdr["itu_zone"] != null) q.ITUZone = rdr["itu_zone"].ToString();
                        if (rdr["state"] != null) q.State = rdr["state"].ToString();
                    if (rdr["state"] != null) q.State = rdr["state"].ToString();
                            if (rdr["time"] != null) q.Time = rdr["time"].ToString();
                            if (rdr["date"] != null) q.Date = rdr["date"].ToString();
                            if (rdr["prop_mode"] != null) q.PROP_MODE = rdr["prop_mode"].ToString();
                            if (rdr["sat_name"] != null) q.SAT_NAME = rdr["sat_name"].ToString();
                            if (rdr["soapbox"] != null) q.SOAPBOX = rdr["soapbox"].ToString();
                            ReadActivityFields(rdr, q);
                            q.StandartizeQSO();
                            list.Add(q);
                        }
                }
            }
            return list;
        }

        public ObservableCollection<QSO> GetTopQSOs(int i)
        {
            lock (_dbLock)
            {
            CultureInfo enUS = new CultureInfo("en-US");
            ObservableCollection<QSO> qso_list = new ObservableCollection<QSO>();
            string stm = "SELECT * FROM qso ORDER BY Id DESC LIMIT " + i;
            using (SQLiteCommand cmd = new SQLiteCommand(stm, con))
            {
                using (SQLiteDataReader rdr = cmd.ExecuteReader())
                {
                    while (rdr.Read())
                    {
                        QSO q = new QSO();
                        // ToString, not a cast: a contact from another program may have no report, and the cast then failed
                        // after the contact was saved - so he was told that it was NOT saved (2026-12-27).
                        if (rdr["Id"] != null) q.id = int.Parse(rdr["Id"].ToString());
                        if (rdr["comment"] != null) q.Comment = rdr["comment"].ToString();
                        if (rdr["dx_callsign"] != null) q.DXCall = rdr["dx_callsign"].ToString();
                        if (rdr["mode"] != null) q.Mode = rdr["mode"].ToString();
                        if (rdr["submode"] != null) q.SUBMode = rdr["submode"].ToString();
                        if (rdr["exchange"] != null) q.SRX = rdr["exchange"].ToString();
                        if (rdr["frequency"] != null) q.Freq = rdr["frequency"].ToString();
                        if (rdr["band"] != null) q.Band = rdr["band"].ToString();
                        if (rdr["my_callsign"] != null) q.MyCall = rdr["my_callsign"].ToString();
                        if (rdr["operator"] != null) q.Operator = rdr["operator"].ToString();
                        if (rdr["my_square"] != null) q.STX = rdr["my_square"].ToString();
                        if (rdr["my_locator"] != null) q.MyLocator = rdr["my_locator"].ToString();
                        if (rdr["dx_locator"] != null) q.DXLocator = rdr["dx_locator"].ToString();
                        if (rdr["rst_rcvd"] != null) q.RST_RCVD = rdr["rst_rcvd"].ToString();
                        if (rdr["rst_sent"] != null) q.RST_SENT = rdr["rst_sent"].ToString();
                        if (rdr["name"] != null) q.Name = rdr["name"].ToString();
                        if (rdr["country"] != null) q.Country = rdr["country"].ToString();
                        if (rdr["continent"] != null) q.Continent = rdr["continent"].ToString();
                    if (rdr["cq_zone"] != null) q.CQZone = rdr["cq_zone"].ToString();
                    if (rdr["itu_zone"] != null) q.ITUZone = rdr["itu_zone"].ToString();
                    if (rdr["state"] != null) q.State = rdr["state"].ToString();
                        if (rdr["cq_zone"] != null) q.CQZone = rdr["cq_zone"].ToString();
                        if (rdr["itu_zone"] != null) q.ITUZone = rdr["itu_zone"].ToString();
                        if (rdr["state"] != null) q.State = rdr["state"].ToString();
                    if (rdr["state"] != null) q.State = rdr["state"].ToString();
                        if (rdr["time"] != null) q.Time = rdr["time"].ToString();
                        if (rdr["date"] != null) q.Date = rdr["date"].ToString();
                        if (rdr["prop_mode"] != null) q.PROP_MODE = rdr["prop_mode"].ToString();
                        if (rdr["sat_name"] != null) q.SAT_NAME = rdr["sat_name"].ToString();
                        if (rdr["soapbox"] != null) q.SOAPBOX = rdr["soapbox"].ToString();
                        ReadActivityFields(rdr, q);
                        if (rdr["eqsl_status"] != null && rdr["eqsl_status"] != DBNull.Value) q.EqslStatus = Convert.ToInt32(rdr["eqsl_status"]);
                        if (rdr["lotw_status"] != null && rdr["lotw_status"] != DBNull.Value) q.LotwStatus = Convert.ToInt32(rdr["lotw_status"]);
                        if (rdr["qrz_status"] != null && rdr["qrz_status"] != DBNull.Value) q.QrzStatus = Convert.ToInt32(rdr["qrz_status"]);
                        if (rdr["lotw_qsl_rcvd"] != null && rdr["lotw_qsl_rcvd"] != DBNull.Value) q.LotwQslRcvd = Convert.ToInt32(rdr["lotw_qsl_rcvd"]);
                        if (rdr["lotw_qsl_rdate"] != null && rdr["lotw_qsl_rdate"] != DBNull.Value) q.LotwQslRDate = rdr["lotw_qsl_rdate"].ToString();
                        if (rdr["lotw_deleted_entity"] != null && rdr["lotw_deleted_entity"] != DBNull.Value) q.LotwDeletedEntity = Convert.ToInt32(rdr["lotw_deleted_entity"]);
                        if (rdr["qrz_qsl_rcvd"] != null && rdr["qrz_qsl_rcvd"] != DBNull.Value) q.QrzQslRcvd = Convert.ToInt32(rdr["qrz_qsl_rcvd"]);
                        if (rdr["qrz_qsl_rdate"] != null && rdr["qrz_qsl_rdate"] != DBNull.Value) q.QrzQslRDate = rdr["qrz_qsl_rdate"].ToString();
                        if (rdr["qrz_deleted_entity"] != null && rdr["qrz_deleted_entity"] != DBNull.Value) q.QrzDeletedEntity = Convert.ToInt32(rdr["qrz_deleted_entity"]);
                        if (rdr["eqsl_qsl_rcvd"] != null && rdr["eqsl_qsl_rcvd"] != DBNull.Value) q.EqslQslRcvd = Convert.ToInt32(rdr["eqsl_qsl_rcvd"]);
                        if (rdr["eqsl_qsl_rdate"] != null && rdr["eqsl_qsl_rdate"] != DBNull.Value) q.EqslQslRDate = rdr["eqsl_qsl_rdate"].ToString();
                        if (rdr["eqsl_deleted_entity"] != null && rdr["eqsl_deleted_entity"] != DBNull.Value) q.EqslDeletedEntity = Convert.ToInt32(rdr["eqsl_deleted_entity"]);
                        if (rdr["clublog_qsl_rcvd"] != null && rdr["clublog_qsl_rcvd"] != DBNull.Value) q.ClublogQslRcvd = Convert.ToInt32(rdr["clublog_qsl_rcvd"]);
                        if (rdr["clublog_qsl_rdate"] != null && rdr["clublog_qsl_rdate"] != DBNull.Value) q.ClublogQslRDate = rdr["clublog_qsl_rdate"].ToString();
                        if (rdr["clublog_deleted_entity"] != null && rdr["clublog_deleted_entity"] != DBNull.Value) q.ClublogDeletedEntity = Convert.ToInt32(rdr["clublog_deleted_entity"]);
                        if (rdr["paper_qsl_rcvd"] != null && rdr["paper_qsl_rcvd"] != DBNull.Value) q.PaperQslRcvd = Convert.ToInt32(rdr["paper_qsl_rcvd"]);
                        if (rdr["review_state"] != null && rdr["review_state"] != DBNull.Value) q.ReviewState = Convert.ToInt32(rdr["review_state"]);
                        q.FixerMarks = rdr["fixer_marks"] as string;
                        if (rdr["clublog_status"] != null && rdr["clublog_status"] != DBNull.Value) q.ClublogStatus = Convert.ToInt32(rdr["clublog_status"]);
                        q.StandartizeQSO();
                        qso_list.Add(q);
                    }
                }
            }
            return qso_list;
            }
        }
        public int GetQsoCount()
        {
            lock (_dbLock)
            {
            string stm = "SELECT count(Id) FROM qso";
            using (SQLiteCommand cmd = new SQLiteCommand(stm, con))
            {
                cmd.CommandType = CommandType.Text;
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
            }
        }
        public int GetGridCount()
        {
            lock (_dbLock)
            {
            string stm = "SELECT count(distinct exchange) FROM qso where dx_callsign like '4X%' or dx_callsign like '4Z%'";
            using (SQLiteCommand cmd = new SQLiteCommand(stm, con))
            {
                cmd.CommandType = CommandType.Text;
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
            }
        }
        public int GetDXCCCount()
        {
            lock (_dbLock)
            {
            string stm = "SELECT count(distinct country) FROM qso";
            using (SQLiteCommand cmd = new SQLiteCommand(stm, con))
            {
                cmd.CommandType = CommandType.Text;
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
            }
        }

        // Per-log versions of the status-bar counts (the counts follow the active log).
        public int GetQsoCountForLog(long logId)
        {
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("SELECT count(Id) FROM qso WHERE log_id = ?", con))
                { cmd.Parameters.Add(new SQLiteParameter(null, logId)); return Convert.ToInt32(cmd.ExecuteScalar()); }
        }
        // How many QSOs of a log were made after "from" and not later than "to" (both UTC). By the QSO's
        // own date and time, so an old log that was just imported does not count as fresh work. A time
        // may be stored as HHmm or HHmmss. The date range has an index, so only the last day or two is read.
        public int GetQsoCountBetween(long logId, DateTime from, DateTime to)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            lock (_dbLock)
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM qso WHERE log_id = @log AND date >= @d1 AND date <= @d2 "
                    + "AND date || substr(time || '000000', 1, 6) > @t1 AND date || substr(time || '000000', 1, 6) <= @t2", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@log", logId));
                    cmd.Parameters.Add(new SQLiteParameter("@d1", from.ToString("yyyyMMdd", inv)));
                    cmd.Parameters.Add(new SQLiteParameter("@d2", to.ToString("yyyyMMdd", inv)));
                    cmd.Parameters.Add(new SQLiteParameter("@t1", from.ToString("yyyyMMddHHmmss", inv)));
                    cmd.Parameters.Add(new SQLiteParameter("@t2", to.ToString("yyyyMMddHHmmss", inv)));
                    return Convert.ToInt32(cmd.ExecuteScalar());
                }
        }
        // When those QSOs were made (UTC), for the Qso/Hour graph. Same rules as the count above; a QSO
        // whose date or time cannot be read is left out.
        public List<DateTime> GetQsoTimesBetween(long logId, DateTime from, DateTime to)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var times = new List<DateTime>();
            lock (_dbLock)
                using (var cmd = new SQLiteCommand(
                    "SELECT date || substr(time || '000000', 1, 6) FROM qso WHERE log_id = @log AND date >= @d1 AND date <= @d2", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@log", logId));
                    cmd.Parameters.Add(new SQLiteParameter("@d1", from.ToString("yyyyMMdd", inv)));
                    cmd.Parameters.Add(new SQLiteParameter("@d2", to.ToString("yyyyMMdd", inv)));
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                        {
                            DateTime t;
                            if (DateTime.TryParseExact(Convert.ToString(rdr.GetValue(0), inv), "yyyyMMddHHmmss", inv,
                                                       System.Globalization.DateTimeStyles.None, out t)
                                && t > from && t <= to)
                                times.Add(DateTime.SpecifyKind(t, DateTimeKind.Utc));
                        }
                }
            return times;
        }
        public int GetGridCountForLog(long logId)
        {
            lock (_dbLock)
                // "+log_id", not "log_id": the plus stops SQLite choosing a log_id index, which made it
                // read every QSO of the log (137 ms on a 28,580-QSO log, after every saved QSO). Without
                // it the callsign index finds the few 4X/4Z rows directly: 26 ms, same answer.
                using (var cmd = new SQLiteCommand("SELECT count(distinct exchange) FROM qso WHERE (dx_callsign like '4X%' or dx_callsign like '4Z%') AND +log_id = ?", con))
                { cmd.Parameters.Add(new SQLiteParameter(null, logId)); return Convert.ToInt32(cmd.ExecuteScalar()); }
        }
        public int GetDXCCCountForLog(long logId)
        {
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("SELECT count(distinct country) FROM qso WHERE log_id = ?", con))
                { cmd.Parameters.Add(new SQLiteParameter(null, logId)); return Convert.ToInt32(cmd.ExecuteScalar()); }
        }

        public ObservableCollection<RadioEvent> GetRadioEvents()
        {
            lock (_dbLock)
            {
            CultureInfo enUS = new CultureInfo("en-US");
            ObservableCollection<RadioEvent> radioEvent_list = new ObservableCollection<RadioEvent>();
            string stm = "SELECT * FROM radio_events ORDER BY Id ASC";
            using (SQLiteCommand cmd = new SQLiteCommand(stm, con))
            {
                using (SQLiteDataReader rdr = cmd.ExecuteReader())
                {
                    while (rdr.Read())
                    {
                        RadioEvent q = new RadioEvent();
                        if (rdr["Id"] != null) q.id = int.Parse(rdr["Id"].ToString());
                        if (rdr["name"] != null) q.Name = rdr["name"].ToString();
                        if (rdr["description"] != null) q.Description = rdr["description"].ToString();
                        if (rdr["is_categories"] != null) q.IsCategories = int.Parse(rdr["is_categories"].ToString()) == 1;
                        radioEvent_list.Add(q);
                    }
                }
            }
            return radioEvent_list;
            }
        }

        public ObservableCollection<GenericItem> GetTableData(string tableName, int eventId=1)
        {
            lock (_dbLock)
            {
            CultureInfo enUS = new CultureInfo("en-US");
            ObservableCollection<GenericItem> category_list = new ObservableCollection<GenericItem>();
            string stm = "SELECT * FROM " + tableName + " WHERE event_id = @eventId ORDER BY Id ASC";
            using (SQLiteCommand cmd = new SQLiteCommand(stm, con))
            {
                cmd.Parameters.Add(new SQLiteParameter("@eventId", eventId));
                using (SQLiteDataReader rdr = cmd.ExecuteReader())
                {
                    while (rdr.Read())
                    {
                        GenericItem q = new GenericItem();
                        if (rdr["Id"] != null) q.id = int.Parse(rdr["Id"].ToString());
                        if (rdr["name"] != null) q.Name = rdr["name"].ToString();
                        if (rdr["description"] != null) q.Description = rdr["description"].ToString();
                        if (rdr["event_id"] != null) q.EventId = int.Parse(rdr["event_id"].ToString());
                        category_list.Add(q);
                    }
                }
            }
            return category_list;
            }
        }

        // What each confirmation service remembers about each log. Keyed on the pair, so a log that has
        // never been checked simply has no rows and reports nothing rather than another log's figures.
        private void EnsureLogStateTable()
        {
            try
            {
                using (var cmd = new SQLiteCommand(
                    "CREATE TABLE IF NOT EXISTS [log_state] (" +
                    "[log_id] INTEGER NOT NULL, " +
                    "[key] nvarchar(60) NOT NULL COLLATE NOCASE, " +
                    "[value] TEXT NULL, " +
                    "PRIMARY KEY ([log_id], [key]))", con))
                    cmd.ExecuteNonQuery();
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        // The same idea for what belongs to the whole file rather than to one log - see GetDbState.
        private void EnsureDbStateTable()
        {
            try
            {
                using (var cmd = new SQLiteCommand(
                    "CREATE TABLE IF NOT EXISTS [db_state] (" +
                    "[key] nvarchar(60) NOT NULL COLLATE NOCASE PRIMARY KEY, " +
                    "[value] TEXT NULL)", con))
                    cmd.ExecuteNonQuery();
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        // ── WHAT THE LOG FIXER CHANGED, FIELD BY FIELD ──────────────────────────────────────
        //
        // review_state = 1 says a contact was corrected. It does not say WHAT was corrected, and the
        // man looking at "Already checked and fixed" months later has no way of finding out: the old
        // value is gone from the QSO, and the only copy of it left in the world is inside a whole-
        // database backup file. One row here per field per press - the value as it stood and the value
        // that replaced it - so the list can say "Country: Spain -> Balearic Is." instead of showing
        // him a contact he has to take on trust.
        //
        // Never dropped, and no foreign key: a contact that leaves the log takes its rows with it by
        // way of ForgetFixHistory, and a file made before this table existed simply has nothing in it.
        private void EnsureFixHistoryTable()
        {
            try
            {
                using (var cmd = new SQLiteCommand(
                    "CREATE TABLE IF NOT EXISTS [qso_fix] (" +
                    "[Id] INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL, " +
                    "[qso_id] INTEGER NOT NULL, " +
                    "[when_utc] nvarchar(20) NULL, " +
                    "[field] nvarchar(40) NOT NULL COLLATE NOCASE, " +
                    "[was] TEXT NULL, " +
                    "[now] TEXT NULL)", con))
                    cmd.ExecuteNonQuery();
                // The one question ever asked of it is "what was done to THIS contact", and the list
                // asks it four thousand times in a row.
                using (var ix = new SQLiteCommand(
                    "CREATE INDEX IF NOT EXISTS [ix_qso_fix_qso] ON [qso_fix] ([qso_id])", con))
                    ix.ExecuteNonQuery();
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        // Written from inside the Fixer's own transaction, so the record of what was changed is
        // committed with the change itself: a run that fails halfway leaves neither.
        public void SaveFixHistory(IEnumerable<FixNote> notes)
        {
            if (notes == null) return;
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return;
                try
                {
                    using (var cmd = new SQLiteCommand(
                        "INSERT INTO [qso_fix] ([qso_id],[when_utc],[field],[was],[now]) "
                        + "VALUES (?,?,?,?,?)", con))
                    {
                        var qsoId = new SQLiteParameter(); cmd.Parameters.Add(qsoId);
                        var when  = new SQLiteParameter(); cmd.Parameters.Add(when);
                        var field = new SQLiteParameter(); cmd.Parameters.Add(field);
                        var was   = new SQLiteParameter(); cmd.Parameters.Add(was);
                        var now   = new SQLiteParameter(); cmd.Parameters.Add(now);
                        foreach (FixNote n in notes)
                        {
                            if (n == null || n.QsoId <= 0 || string.IsNullOrEmpty(n.Field)) continue;
                            qsoId.Value = (long)n.QsoId;
                            when.Value  = n.When ?? "";
                            field.Value = n.Field;
                            was.Value   = n.Was ?? "";
                            now.Value   = n.Now ?? "";
                            cmd.ExecuteNonQuery();
                        }
                    }
                }
                catch (Exception ex) { Log.Swallow(ex); }
            }
        }

        // What was done to each of these contacts, oldest press first. Contacts with nothing recorded
        // are simply absent from the answer - the caller shows those as "not recorded" rather than as
        // contacts nothing was done to, which is a different thing and would be a lie.
        public Dictionary<int, List<FixNote>> GetFixHistory(IEnumerable<int> qsoIds)
        {
            var found = new Dictionary<int, List<FixNote>>();
            if (qsoIds == null) return found;
            var ids = qsoIds.Where(id => id > 0).Distinct().ToList();
            if (ids.Count == 0) return found;

            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return found;
                try
                {
                    // Nine hundred at a time, for the same reason SetReviewState does it: the list can
                    // be the whole log, and one IN clause carrying 28,000 numbers is a quarter of a
                    // megabyte of SQL to parse.
                    for (int at = 0; at < ids.Count; at += 900)
                    {
                        string batch = string.Join(",", ids.Skip(at).Take(900));
                        using (var cmd = new SQLiteCommand(
                            "SELECT [qso_id],[when_utc],[field],[was],[now] FROM [qso_fix] "
                            + "WHERE [qso_id] IN (" + batch + ") ORDER BY [Id]", con))
                        using (var rdr = cmd.ExecuteReader())
                            while (rdr.Read())
                            {
                                var n = new FixNote
                                {
                                    QsoId = Convert.ToInt32(rdr["qso_id"]),
                                    When  = rdr["when_utc"] == DBNull.Value ? "" : Convert.ToString(rdr["when_utc"]),
                                    Field = rdr["field"] == DBNull.Value ? "" : Convert.ToString(rdr["field"]),
                                    Was   = rdr["was"] == DBNull.Value ? "" : Convert.ToString(rdr["was"]),
                                    Now   = rdr["now"] == DBNull.Value ? "" : Convert.ToString(rdr["now"])
                                };
                                List<FixNote> list;
                                if (!found.TryGetValue(n.QsoId, out list))
                                    found[n.QsoId] = list = new List<FixNote>();
                                list.Add(n);
                            }
                    }
                }
                catch (Exception ex) { Log.Swallow(ex); }
            }
            return found;
        }

        // A contact that has left the log takes its record with it. Ids are never reused - the column
        // is AUTOINCREMENT - so leaving them would only be untidy, but untidy in a file that is
        // exported, backed up and read by hand.
        public void ForgetFixHistory(long qsoId)
        {
            if (qsoId <= 0) return;
            try
            {
                using (var cmd = new SQLiteCommand("DELETE FROM [qso_fix] WHERE [qso_id] = ?", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, qsoId));
                    cmd.ExecuteNonQuery();
                }
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        private void AddColToTable(string tableName, string colName, string definition)
        {

            string stm = $"SELECT count(*) FROM pragma_table_info('{tableName}') WHERE name = '{colName}'";
            try
            {
                int colCount;
                using (var ask = new SQLiteCommand(stm, con))
                    colCount = Convert.ToInt32(ask.ExecuteScalar());
                if (colCount == 0)
                {
                    stm = $"ALTER TABLE {tableName} ADD COLUMN [" + colName + "] " + definition;
                    try
                    {
                        using (var add = new SQLiteCommand(stm, con))
                            add.ExecuteNonQuery();
                        SchemaHasChanged = true;
                    }
                    catch (Exception ex)
                    {
                        throw new Exception(ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                throw new Exception(ex.Message);
            }

        }

        // True if the given column already exists on the table.
        private bool ColumnExists(string table, string col)
        {
            using (var cmd = new SQLiteCommand($"SELECT count(*) FROM pragma_table_info('{table}') WHERE name = '{col}'", con))
                return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
        }

        // The first time a build with the multi-log feature runs on an existing database (qso table
        // present but not yet migrated to logs), copy the whole DB file to a timestamped backup so the
        // user can be restored if anything ever looked wrong. Best-effort: never blocks startup.
        private void BackupBeforeLogsMigration()
        {
            try
            {
                if (!TableExists("qso")) return;          // brand-new DB: nothing to back up
                if (ColumnExists("qso", "log_id")) return; // already migrated in a previous run
                string backupPath = dbPath + ".pre-logs-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak";
                if (File.Exists(backupPath)) return;
                con.Close();
                try { File.Copy(dbPath, backupPath, false); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                con.Open();
            }
            catch (Exception ex)
            {
                Log.Warn("The one-time backup taken before the multi-log migration FAILED: " +
                         ex.GetType().Name + ": " + ex.Message);
                if (con.State != System.Data.ConnectionState.Open)
                {
                    try { con.Open(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                }
            }
        }

        // Creates the logs table (name is unique, case-insensitive) if it does not exist yet.
        private void EnsureLogsTable()
        {
            using (var cmd = new SQLiteCommand(
                "CREATE TABLE IF NOT EXISTS [logs] (" +
                "[Id] INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL, " +
                "[name] nvarchar(100) NOT NULL COLLATE NOCASE, " +
                "[event_type] nvarchar(100) NULL COLLATE NOCASE, " +
                "[created_utc] nvarchar(40) NULL);", con))
                cmd.ExecuteNonQuery();
            using (var idx = new SQLiteCommand(
                "CREATE UNIQUE INDEX IF NOT EXISTS idx_logs_name ON logs(name COLLATE NOCASE);", con))
                idx.ExecuteNonQuery();
        }

        // ---- Logs API ------------------------------------------------------------------------

        public int GetLogCount()
        {
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("SELECT count(*) FROM logs", con))
                    return Convert.ToInt32(cmd.ExecuteScalar());
        }

        public bool LogNameExists(string name)
        {
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("SELECT count(*) FROM logs WHERE name = ? COLLATE NOCASE", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, name ?? string.Empty));
                    return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
                }
        }

        // True if the name is free to use. excludeId lets a log keep its own name during a rename.
        public bool LogNameAvailable(string name, long excludeId = 0)
        {
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("SELECT count(*) FROM logs WHERE name = ? COLLATE NOCASE AND Id <> ?", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, name ?? string.Empty));
                    cmd.Parameters.Add(new SQLiteParameter(null, excludeId));
                    return Convert.ToInt32(cmd.ExecuteScalar()) == 0;
                }
        }

        // Inserts a new log and returns its Id. event_type is the contest name, or "" for a normal log.
        public long CreateLog(string name, string eventType)
        {
            lock (_dbLock)
            {
                using (var cmd = new SQLiteCommand("INSERT INTO logs (name, event_type, created_utc) VALUES (?,?,?)", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, name));
                    cmd.Parameters.Add(new SQLiteParameter(null, eventType ?? string.Empty));
                    cmd.Parameters.Add(new SQLiteParameter(null, DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss")));
                    cmd.ExecuteNonQuery();
                }
                using (var idcmd = new SQLiteCommand("SELECT last_insert_rowid()", con))
                    return Convert.ToInt64(idcmd.ExecuteScalar());
            }
        }

        // Full create: also stores the log's identity (its station callsign) and an optional copy-target
        // (another log this one's new QSOs are mirrored into). The identity callsign is stored in its
        // base form (4Z5SL/M -> 4Z5SL): stroke variants are one identity. The OPERATOR is not part of a
        // log's identity - one station callsign can be operated by many people (a club station), so the
        // operator belongs to the QSO, not to the log. log_operator is left empty on new logs.
        public long CreateLog(string name, string eventType, string callsign, long? copyTargetLogId)
        {
            lock (_dbLock)
            {
                using (var cmd = new SQLiteCommand("INSERT INTO logs (name, event_type, created_utc, log_callsign, log_operator, copy_target_log_id) VALUES (?,?,?,?,?,?)", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, name));
                    cmd.Parameters.Add(new SQLiteParameter(null, eventType ?? string.Empty));
                    cmd.Parameters.Add(new SQLiteParameter(null, DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss")));
                    cmd.Parameters.Add(new SQLiteParameter(null, (object)CallsignIdentity.Base(callsign)));
                    cmd.Parameters.Add(new SQLiteParameter(null, (object)string.Empty));
                    cmd.Parameters.Add(new SQLiteParameter(null, copyTargetLogId.HasValue ? (object)copyTargetLogId.Value : DBNull.Value));
                    cmd.ExecuteNonQuery();
                }
                using (var idcmd = new SQLiteCommand("SELECT last_insert_rowid()", con))
                    return Convert.ToInt64(idcmd.ExecuteScalar());
            }
        }

        // Sets a log's copy-target only (Log Manager "Copy settings"). Pass null to stop copying. The
        // log's identity is never touched here — identity is set once and then frozen (see SetLogIdentity).
        public void SetCopyTarget(long id, long? copyTargetLogId)
        {
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("UPDATE logs SET copy_target_log_id = ? WHERE Id = ?", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, copyTargetLogId.HasValue ? (object)copyTargetLogId.Value : DBNull.Value));
                    cmd.Parameters.Add(new SQLiteParameter(null, id));
                    cmd.ExecuteNonQuery();
                }
        }

        // True when a log has a station callsign. That callsign IS the log's identity; the operator is
        // not part of it (one callsign, many operators - a club station), so it is not required here.
        public bool LogHasIdentity(long logId)
        {
            GetLogIdentity(logId, out string c, out string _);
            return !string.IsNullOrWhiteSpace(c);
        }

        // Sets a log's identity ONCE. A log's identity is permanent: if it already has one this is a no-op.
        // The identity callsign is stored in its base form (4Z5SL/M -> 4Z5SL): stroke variants are one identity.
        public void SetLogIdentity(long logId, string callsign, string opr)
        {
            lock (_dbLock)
            {
                using (var chk = new SQLiteCommand("SELECT log_callsign, log_operator FROM logs WHERE Id = ?", con))
                {
                    chk.Parameters.Add(new SQLiteParameter(null, logId));
                    using (var rdr = chk.ExecuteReader())
                        if (rdr.Read())
                        {
                            string c = rdr["log_callsign"] == DBNull.Value ? string.Empty : rdr["log_callsign"].ToString();
                            if (!string.IsNullOrWhiteSpace(c)) return;   // already set -> frozen
                        }
                }
                using (var cmd = new SQLiteCommand("UPDATE logs SET log_callsign = ?, log_operator = ? WHERE Id = ?", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, (object)CallsignIdentity.Base(callsign)));
                    cmd.Parameters.Add(new SQLiteParameter(null, (object)((opr ?? string.Empty).Trim())));
                    cmd.Parameters.Add(new SQLiteParameter(null, logId));
                    cmd.ExecuteNonQuery();
                }
            }
        }

        // The distinct (station callsign, operator) pairs actually used in a log, most-frequent first —
        // to pre-fill / offer choices when assigning that log's identity.
        public List<LogIdentityCandidate> GetStationIdentitiesInLog(long logId)
        {
            var list = new List<LogIdentityCandidate>();
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return list;
                using (var cmd = new SQLiteCommand(
                    "SELECT my_callsign, operator, count(*) AS cnt FROM qso WHERE log_id = @lid GROUP BY my_callsign, operator ORDER BY cnt DESC", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@lid", logId));
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                        {
                            string c = rdr["my_callsign"] == DBNull.Value ? string.Empty : rdr["my_callsign"].ToString();
                            string o = rdr["operator"] == DBNull.Value ? string.Empty : rdr["operator"].ToString();
                            if (string.IsNullOrWhiteSpace(c) && string.IsNullOrWhiteSpace(o)) continue;
                            list.Add(new LogIdentityCandidate
                            {
                                Callsign = c.Trim(),
                                Operator = o.Trim(),
                                Count = rdr["cnt"] == DBNull.Value ? 0 : Convert.ToInt32(rdr["cnt"])
                            });
                        }
                }
            }

            // Collapse stroke variants into one identity (4Z5SL + 4Z5SL/M -> 4Z5SL): the candidate
            // offered/stored is the base form, with the variants' counts combined.
            var merged = new List<LogIdentityCandidate>();
            foreach (var cand in list)
            {
                string baseCall = CallsignIdentity.Base(cand.Callsign);
                var hit = merged.FirstOrDefault(m =>
                    string.Equals(m.Callsign, baseCall, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(m.Operator, cand.Operator, StringComparison.OrdinalIgnoreCase));
                if (hit == null)
                    merged.Add(new LogIdentityCandidate { Callsign = baseCall, Operator = cand.Operator, Count = cand.Count });
                else
                    hit.Count += cand.Count;
            }
            return merged.OrderByDescending(m => m.Count).ToList();
        }

        // ── The callsigns a log holds ────────────────────────────────────────────────────────────────
        // A log has ONE CURRENT callsign (log_callsign - the one that fills the main window when the log
        // is opened) and accepts every callsign it already holds QSOs under. Nothing is stored for the
        // older ones: the QSOs are the record. That is what lets a log made in 1991 under 4X6XX still be
        // the same log today under 4Z5SL, without splitting it or inventing a second identity.

        // Every callsign in this log, most-used first, with the current one included even when it has no
        // QSOs yet (a log just created). Stroke variants are merged (4Z5SL/M counts as 4Z5SL).
        public List<LogCallsignUse> GetCallsignsInLog(long logId)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return new List<LogCallsignUse>();
                using (var cmd = new SQLiteCommand(
                    "SELECT my_callsign, count(*) AS cnt FROM qso WHERE log_id = @lid GROUP BY my_callsign", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@lid", logId));
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                        {
                            string c = rdr["my_callsign"] == DBNull.Value ? string.Empty : rdr["my_callsign"].ToString();
                            if (string.IsNullOrWhiteSpace(c)) continue;
                            string baseCall = CallsignIdentity.Base(c);
                            int n = rdr["cnt"] == DBNull.Value ? 0 : Convert.ToInt32(rdr["cnt"]);
                            counts[baseCall] = (counts.TryGetValue(baseCall, out int had) ? had : 0) + n;
                        }
                }
            }

            GetLogIdentity(logId, out string current, out string _);
            current = CallsignIdentity.Base(current);
            if (current.Length > 0 && !counts.ContainsKey(current)) counts[current] = 0;

            return counts
                .Select(kv => new LogCallsignUse
                {
                    Callsign = kv.Key,
                    Count = kv.Value,
                    IsCurrent = current.Length > 0 && string.Equals(kv.Key, current, StringComparison.OrdinalIgnoreCase)
                })
                .OrderByDescending(u => u.IsCurrent).ThenByDescending(u => u.Count).ThenBy(u => u.Callsign)
                .ToList();
        }

        // True when this log may hold a QSO made with this callsign: it is the log's current callsign, or
        // the log already has QSOs under it. This is the one question every callsign guard asks.
        public bool LogAcceptsCallsign(long logId, string call)
        {
            call = (call ?? string.Empty).Trim();
            if (call.Length == 0) return false;
            return GetCallsignsInLog(logId).Any(u => CallsignIdentity.Same(u.Callsign, call));
        }

        // The callsigns held by EVERY log, in one pass over the QSO table. For callers that must ask the
        // question of many logs at once (which logs may receive a copy) - one scan instead of one query
        // per log per keystroke.
        public Dictionary<long, HashSet<string>> GetCallsignsByLog()
        {
            var map = new Dictionary<long, HashSet<string>>();
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return map;
                using (var cmd = new SQLiteCommand("SELECT DISTINCT log_id, my_callsign FROM qso", con))
                using (var rdr = cmd.ExecuteReader())
                    while (rdr.Read())
                    {
                        if (rdr["log_id"] == DBNull.Value) continue;
                        long lid = Convert.ToInt64(rdr["log_id"]);
                        string c = rdr["my_callsign"] == DBNull.Value ? string.Empty : rdr["my_callsign"].ToString();
                        if (string.IsNullOrWhiteSpace(c)) continue;
                        if (!map.TryGetValue(lid, out var set))
                            map[lid] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        set.Add(CallsignIdentity.Base(c));
                    }
            }
            return map;
        }

        // Changes WHICH callsign a log is currently for - the one that fills the main window when the log
        // is opened. Deliberate, unlike SetLogIdentity (which only ever fills in a blank). The previous
        // callsign is not erased anywhere: it stays accepted for as long as its QSOs are in the log.
        public void SetCurrentLogCallsign(long logId, string callsign)
        {
            string call = CallsignIdentity.Base(callsign);
            if (call.Length == 0) return;
            BumpContentVersion();
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("UPDATE logs SET log_callsign = ? WHERE Id = ?", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, (object)call));
                    cmd.Parameters.Add(new SQLiteParameter(null, logId));
                    cmd.ExecuteNonQuery();
                }
        }

        // A log's copy-target, or null if it doesn't copy. Used on QSO insert and for the live indicator.
        public long? GetCopyTargetLogId(long logId)
        {
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("SELECT copy_target_log_id FROM logs WHERE Id = ?", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, logId));
                    var o = cmd.ExecuteScalar();
                    return o == null || o == DBNull.Value ? (long?)null : Convert.ToInt64(o);
                }
        }

        // A log's (station callsign, operator) identity. Empty strings if unset.
        public void GetLogIdentity(long logId, out string callsign, out string opr)
        {
            callsign = string.Empty; opr = string.Empty;
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("SELECT log_callsign, log_operator FROM logs WHERE Id = ?", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, logId));
                    using (var rdr = cmd.ExecuteReader())
                        if (rdr.Read())
                        {
                            callsign = rdr["log_callsign"] == DBNull.Value ? string.Empty : rdr["log_callsign"].ToString();
                            opr = rdr["log_operator"] == DBNull.Value ? string.Empty : rdr["log_operator"].ToString();
                        }
                }
        }

        // Turns off copying for every log that was copying INTO targetId (used when that log is deleted).
        // Returns how many logs were affected so the caller can tell the user.
        public int ClearCopyTargetsPointingTo(long targetId)
        {
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("UPDATE logs SET copy_target_log_id = NULL WHERE copy_target_log_id = ?", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, targetId));
                    return cmd.ExecuteNonQuery();
                }
        }

        // Renames a log. Returns false (no change) if the new name is already used by another log.
        public bool RenameLog(long id, string newName)
        {
            lock (_dbLock)
            {
                using (var chk = new SQLiteCommand("SELECT count(*) FROM logs WHERE name = ? COLLATE NOCASE AND Id <> ?", con))
                {
                    chk.Parameters.Add(new SQLiteParameter(null, newName ?? string.Empty));
                    chk.Parameters.Add(new SQLiteParameter(null, id));
                    if (Convert.ToInt32(chk.ExecuteScalar()) > 0) return false;
                }
                using (var cmd = new SQLiteCommand("UPDATE logs SET name = ? WHERE Id = ?", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, newName));
                    cmd.Parameters.Add(new SQLiteParameter(null, id));
                    cmd.ExecuteNonQuery();
                }
                return true;
            }
        }

        // Deletes a log AND all QSOs stored under it. Caller must confirm with the user first.
        // NOTE: copies this log made into OTHER logs are intentionally NOT deleted (they survive) —
        // whole-log delete is archiving, not per-QSO correction. Any OTHER log that was copying INTO this
        // one has its copy-target cleared so it doesn't dangle.
        //
        // ALL OR NOTHING (2026-12-27): each part was a save of its own, so a crash or a full disk between two
        // of them left an empty log, or a delete note for every one of its QSOs.
        public void DeleteLog(long id)
        {
            RunInTransaction(() =>
            {
                using (var cc = new SQLiteCommand("UPDATE logs SET copy_target_log_id = NULL WHERE copy_target_log_id = ?", con))
                {
                    cc.Parameters.Add(new SQLiteParameter(null, id));
                    cc.ExecuteNonQuery();
                }
                // What the Log Fixer wrote down about these contacts goes with them. Before the QSOs
                // themselves, because afterwards there is nothing left to name them by. A single-QSO
                // delete does this through ForgetFixHistory; a whole log did not, and left its rows
                // behind for ever in a file that is backed up and compacted.
                using (var df = new SQLiteCommand(
                    "DELETE FROM [qso_fix] WHERE [qso_id] IN (SELECT Id FROM qso WHERE log_id = ?)", con))
                {
                    df.Parameters.Add(new SQLiteParameter(null, id));
                    df.ExecuteNonQuery();
                }
                long seqBefore = 0;
                try
                {
                    using (var cmd = new SQLiteCommand("SELECT ifnull(max(seq), 0) FROM sync_journal", con))
                        seqBefore = Convert.ToInt64(cmd.ExecuteScalar());
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                using (var dq = new SQLiteCommand("DELETE FROM qso WHERE log_id = ?", con))
                {
                    dq.Parameters.Add(new SQLiteParameter(null, id));
                    dq.ExecuteNonQuery();
                }
                // ONE DIARY LINE FOR THE WHOLE LOG (2026-11-17). Deleting his unused logs wrote a line for
                // each of their 108,644 QSOs, and the diary - sent whole to Google Drive after every
                // change - grew to 28 MB. The other computers delete a log's QSOs with the log anyway
                // (ApplySyncLines -> DeleteLogRows), so the QSOs' own notes are taken out again; _dbLock
                // is held, so the diary writer cannot have read them meanwhile.
                try
                {
                    using (var cmd = new SQLiteCommand("DELETE FROM sync_journal WHERE seq > @s AND kind = 'qso' AND op = 'del'", con))
                    {
                        cmd.Parameters.AddWithValue("@s", seqBefore);
                        cmd.ExecuteNonQuery();
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                using (var dl = new SQLiteCommand("DELETE FROM logs WHERE Id = ?", con))
                {
                    dl.Parameters.Add(new SQLiteParameter(null, id));
                    dl.ExecuteNonQuery();
                }
            });
        }

        public string GetLogName(long id)
        {
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("SELECT name FROM logs WHERE Id = ?", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, id));
                    var o = cmd.ExecuteScalar();
                    return o == null || o == DBNull.Value ? null : o.ToString();
                }
        }

        public string GetLogEventType(long id)
        {
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("SELECT event_type FROM logs WHERE Id = ?", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, id));
                    var o = cmd.ExecuteScalar();
                    return o == null || o == DBNull.Value ? string.Empty : o.ToString();
                }
        }

        // Assigns every QSO that has no log yet to the given log (used once during first-run migration).
        public int AssignUnassignedToLog(long logId)
        {
            BumpContentVersion();   // this write can change who is in the log or what they are called
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("UPDATE qso SET log_id = ? WHERE log_id IS NULL", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, logId));
                    return cmd.ExecuteNonQuery();
                }
        }

        public int CountUnassignedQSOs()
        {
            lock (_dbLock)
                using (var cmd = new SQLiteCommand("SELECT count(*) FROM qso WHERE log_id IS NULL", con))
                    return Convert.ToInt32(cmd.ExecuteScalar());
        }

        // Returns all logs with computed stats (QSO count, first/last QSO date) for the View Logs window.
        public List<LogInfo> GetLogs()
        {
            var list = new List<LogInfo>();
            lock (_dbLock)
            {
                string stm =
                    "SELECT l.Id, l.name, l.event_type, l.created_utc, l.copy_target_log_id, l.log_callsign, l.log_operator, " +
                    "(SELECT count(*) FROM qso q WHERE q.log_id = l.Id) AS qso_count, " +
                    "(SELECT min(q.date) FROM qso q WHERE q.log_id = l.Id) AS start_date, " +
                    "(SELECT max(q.date) FROM qso q WHERE q.log_id = l.Id) AS end_date " +
                    "FROM logs l ORDER BY l.Id ASC";
                using (var cmd = new SQLiteCommand(stm, con))
                using (var rdr = cmd.ExecuteReader())
                    while (rdr.Read())
                        list.Add(new LogInfo
                        {
                            Id = Convert.ToInt64(rdr["Id"]),
                            Name = rdr["name"]?.ToString() ?? string.Empty,
                            EventType = rdr["event_type"] == DBNull.Value ? string.Empty : rdr["event_type"].ToString(),
                            QsoCount = rdr["qso_count"] == DBNull.Value ? 0 : Convert.ToInt32(rdr["qso_count"]),
                            StartDate = rdr["start_date"] == DBNull.Value ? string.Empty : rdr["start_date"].ToString(),
                            EndDate = rdr["end_date"] == DBNull.Value ? string.Empty : rdr["end_date"].ToString(),
                            CopyTargetLogId = rdr["copy_target_log_id"] == DBNull.Value ? (long?)null : Convert.ToInt64(rdr["copy_target_log_id"]),
                            Callsign = rdr["log_callsign"] == DBNull.Value ? string.Empty : rdr["log_callsign"].ToString(),
                            Operator = rdr["log_operator"] == DBNull.Value ? string.Empty : rdr["log_operator"].ToString(),
                        });
            }
            return list;
        }

        // Adds the eqsl_status column to an existing qso table the first time the user runs a build
        // that has the eQSL queue feature. Existing rows are back-filled to 1 ("already handled") so
        // that upgrading does NOT suddenly queue the user's entire historical log for eQSL upload.
        // Only QSOs logged after the upgrade (inserted with the default 0) become pending.
        private void AddEqslStatusColumn()
        {
            string check = "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'eqsl_status'";
            using (var cmd = new SQLiteCommand(check, con))
            {
                int colCount = Convert.ToInt32(cmd.ExecuteScalar());
                if (colCount == 0)
                {
                    using (var alter = new SQLiteCommand("ALTER TABLE qso ADD COLUMN [eqsl_status] INTEGER NOT NULL DEFAULT 0", con))
                        alter.ExecuteNonQuery();
                    using (var backfill = new SQLiteCommand("UPDATE qso SET eqsl_status = 1", con))
                        backfill.ExecuteNonQuery();
                    SchemaHasChanged = true;
                }
            }
        }

        // Adds the qrz_status and qrz_logid columns to an existing qso table the first time the user
        // runs a build that has the QRZ Logbook real-time push feature. Existing rows are back-filled
        // to qrz_status = 1 ("already handled") so upgrading does NOT suddenly queue the user's whole
        // historical log for upload to QRZ. Only QSOs logged after the upgrade (inserted with the
        // default 0) become pending.
        private void AddQrzColumns()
        {
            string check = "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'qrz_status'";
            using (var cmd = new SQLiteCommand(check, con))
            {
                int colCount = Convert.ToInt32(cmd.ExecuteScalar());
                if (colCount == 0)
                {
                    using (var alter = new SQLiteCommand("ALTER TABLE qso ADD COLUMN [qrz_status] INTEGER NOT NULL DEFAULT 0", con))
                        alter.ExecuteNonQuery();
                    using (var alter2 = new SQLiteCommand("ALTER TABLE qso ADD COLUMN [qrz_logid] nvarchar(50) NULL", con))
                        alter2.ExecuteNonQuery();
                    using (var backfill = new SQLiteCommand("UPDATE qso SET qrz_status = 1", con))
                        backfill.ExecuteNonQuery();
                    SchemaHasChanged = true;
                }
            }
        }

        // Adds the clublog_status column to an existing qso table the first time the user runs a build
        // with the Club Log queue feature. Existing rows are back-filled to clublog_status = 1
        // ("already handled") so upgrading does NOT suddenly queue the whole historical log; only QSOs
        // logged after the upgrade (inserted with the default 0) become pending. The backlog can still
        // be pushed in bulk via Tools -> Club Log (Upload Full Log), which Club Log de-duplicates.
        private void AddClublogColumn()
        {
            string check = "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'clublog_status'";
            using (var cmd = new SQLiteCommand(check, con))
            {
                int colCount = Convert.ToInt32(cmd.ExecuteScalar());
                if (colCount == 0)
                {
                    using (var alter = new SQLiteCommand("ALTER TABLE qso ADD COLUMN [clublog_status] INTEGER NOT NULL DEFAULT 0", con))
                        alter.ExecuteNonQuery();
                    using (var backfill = new SQLiteCommand("UPDATE qso SET clublog_status = 1", con))
                        backfill.ExecuteNonQuery();
                    SchemaHasChanged = true;
                }
            }
        }

        // Returns the QSOs still waiting to be uploaded to QRZ Logbook (status 0), oldest first so they
        // are pushed in the order they were logged. Unlike eQSL there is no per-callsign opt-in table:
        // the single account API key plus the feature toggle govern whether these are actually sent.
        public List<QSO> GetPendingQrzQsos()
        {
            lock (_dbLock)
            {
            var list = new List<QSO>();
            if (con == null || con.State != ConnectionState.Open) return list;
            string stm = "SELECT *, (SELECT name FROM logs WHERE logs.Id = qso.log_id) AS log_name FROM qso WHERE qrz_status = 0 AND log_id = " + ActiveLogId + " ORDER BY date ASC, time ASC, Id ASC";
            using (SQLiteCommand cmd = new SQLiteCommand(stm, con))
            using (SQLiteDataReader rdr = cmd.ExecuteReader())
            {
                while (rdr.Read())
                {
                    QSO q = new QSO();
                    if (rdr["Id"] != null) q.id = int.Parse(rdr["Id"].ToString());
                    if (rdr["comment"] != null) q.Comment = rdr["comment"].ToString();
                    if (rdr["dx_callsign"] != null) q.DXCall = rdr["dx_callsign"].ToString();
                    if (rdr["mode"] != null) q.Mode = rdr["mode"].ToString();
                    if (rdr["submode"] != null) q.SUBMode = rdr["submode"].ToString();
                    if (rdr["exchange"] != null) q.SRX = rdr["exchange"].ToString();
                    if (rdr["frequency"] != null) q.Freq = rdr["frequency"].ToString();
                    if (rdr["band"] != null) q.Band = rdr["band"].ToString();
                    if (rdr["my_callsign"] != null) q.MyCall = rdr["my_callsign"].ToString();
                    if (rdr["operator"] != null) q.Operator = rdr["operator"].ToString();
                    if (rdr["my_square"] != null) q.STX = rdr["my_square"].ToString();
                    if (rdr["my_locator"] != null) q.MyLocator = rdr["my_locator"].ToString();
                    if (rdr["dx_locator"] != null) q.DXLocator = rdr["dx_locator"].ToString();
                    if (rdr["rst_rcvd"] != null) q.RST_RCVD = rdr["rst_rcvd"].ToString();
                    if (rdr["rst_sent"] != null) q.RST_SENT = rdr["rst_sent"].ToString();
                    if (rdr["name"] != null) q.Name = rdr["name"].ToString();
                    if (rdr["country"] != null) q.Country = rdr["country"].ToString();
                    if (rdr["continent"] != null) q.Continent = rdr["continent"].ToString();
                    if (rdr["cq_zone"] != null) q.CQZone = rdr["cq_zone"].ToString();
                    if (rdr["itu_zone"] != null) q.ITUZone = rdr["itu_zone"].ToString();
                    if (rdr["state"] != null) q.State = rdr["state"].ToString();
                    if (rdr["time"] != null) q.Time = rdr["time"].ToString();
                    if (rdr["date"] != null) q.Date = rdr["date"].ToString();
                    if (rdr["prop_mode"] != null) q.PROP_MODE = rdr["prop_mode"].ToString();
                    if (rdr["sat_name"] != null) q.SAT_NAME = rdr["sat_name"].ToString();
                    if (rdr["soapbox"] != null) q.SOAPBOX = rdr["soapbox"].ToString();
                    ReadActivityFields(rdr, q);
                    if (rdr["log_name"] != DBNull.Value) q.LogName = rdr["log_name"].ToString();
                    q.QrzStatus = 0;
                    list.Add(q);
                }
            }
            return list;
            }
        }

        // Number of QSOs still waiting to be uploaded to QRZ Logbook.
        public int GetPendingQrzCount()
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            using (SQLiteCommand cmd = new SQLiteCommand("SELECT count(Id) FROM qso WHERE qrz_status = 0 AND log_id = " + ActiveLogId, con))
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        // Updates the QRZ Logbook upload state of a single QSO (0 pending, 1 uploaded, 2 rejected) and,
        // on success, stores the LOGID transaction id QRZ returned next to the record.
        public void SetQrzStatus(int id, int status, string logId = null)
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return;
            using (SQLiteCommand cmd = new SQLiteCommand("UPDATE qso SET qrz_status = @s, qrz_logid = @logid WHERE Id = @id", con))
            {
                cmd.Parameters.Add(new SQLiteParameter("@s", status));
                cmd.Parameters.Add(new SQLiteParameter("@logid", (object)logId ?? DBNull.Value));
                cmd.Parameters.Add(new SQLiteParameter("@id", id));
                cmd.ExecuteNonQuery();
            }
            }
        }

        // Returns the QSOs still waiting to be uploaded to Club Log (status 0), oldest first so they
        // are sent in the order they were logged. Like QRZ there is no per-callsign opt-in table: the
        // single account (e-mail + password) plus the feature toggle govern whether these are sent.
        public List<QSO> GetPendingClublogQsos()
        {
            lock (_dbLock)
            {
            var list = new List<QSO>();
            if (con == null || con.State != ConnectionState.Open) return list;
            string stm = "SELECT *, (SELECT name FROM logs WHERE logs.Id = qso.log_id) AS log_name FROM qso WHERE clublog_status = 0 AND log_id = " + ActiveLogId + " ORDER BY date ASC, time ASC, Id ASC";
            using (SQLiteCommand cmd = new SQLiteCommand(stm, con))
            using (SQLiteDataReader rdr = cmd.ExecuteReader())
            {
                while (rdr.Read())
                {
                    QSO q = new QSO();
                    if (rdr["Id"] != null) q.id = int.Parse(rdr["Id"].ToString());
                    if (rdr["comment"] != null) q.Comment = rdr["comment"].ToString();
                    if (rdr["dx_callsign"] != null) q.DXCall = rdr["dx_callsign"].ToString();
                    if (rdr["mode"] != null) q.Mode = rdr["mode"].ToString();
                    if (rdr["submode"] != null) q.SUBMode = rdr["submode"].ToString();
                    if (rdr["exchange"] != null) q.SRX = rdr["exchange"].ToString();
                    if (rdr["frequency"] != null) q.Freq = rdr["frequency"].ToString();
                    if (rdr["band"] != null) q.Band = rdr["band"].ToString();
                    if (rdr["my_callsign"] != null) q.MyCall = rdr["my_callsign"].ToString();
                    if (rdr["operator"] != null) q.Operator = rdr["operator"].ToString();
                    if (rdr["my_square"] != null) q.STX = rdr["my_square"].ToString();
                    if (rdr["my_locator"] != null) q.MyLocator = rdr["my_locator"].ToString();
                    if (rdr["dx_locator"] != null) q.DXLocator = rdr["dx_locator"].ToString();
                    if (rdr["rst_rcvd"] != null) q.RST_RCVD = rdr["rst_rcvd"].ToString();
                    if (rdr["rst_sent"] != null) q.RST_SENT = rdr["rst_sent"].ToString();
                    if (rdr["name"] != null) q.Name = rdr["name"].ToString();
                    if (rdr["country"] != null) q.Country = rdr["country"].ToString();
                    if (rdr["continent"] != null) q.Continent = rdr["continent"].ToString();
                    if (rdr["cq_zone"] != null) q.CQZone = rdr["cq_zone"].ToString();
                    if (rdr["itu_zone"] != null) q.ITUZone = rdr["itu_zone"].ToString();
                    if (rdr["state"] != null) q.State = rdr["state"].ToString();
                    if (rdr["time"] != null) q.Time = rdr["time"].ToString();
                    if (rdr["date"] != null) q.Date = rdr["date"].ToString();
                    if (rdr["prop_mode"] != null) q.PROP_MODE = rdr["prop_mode"].ToString();
                    if (rdr["sat_name"] != null) q.SAT_NAME = rdr["sat_name"].ToString();
                    if (rdr["soapbox"] != null) q.SOAPBOX = rdr["soapbox"].ToString();
                    ReadActivityFields(rdr, q);
                    if (rdr["log_name"] != DBNull.Value) q.LogName = rdr["log_name"].ToString();
                    q.ClublogStatus = 0;
                    list.Add(q);
                }
            }
            return list;
            }
        }

        // Number of QSOs still waiting to be uploaded to Club Log.
        public int GetPendingClublogCount()
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            using (SQLiteCommand cmd = new SQLiteCommand("SELECT count(Id) FROM qso WHERE clublog_status = 0 AND log_id = " + ActiveLogId, con))
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        // Updates the Club Log upload state of a single QSO (0 pending, 1 uploaded, 2 rejected).
        public void SetClublogStatus(int id, int status)
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return;
            using (SQLiteCommand cmd = new SQLiteCommand("UPDATE qso SET clublog_status = @s WHERE Id = @id", con))
            {
                cmd.Parameters.Add(new SQLiteParameter("@s", status));
                cmd.Parameters.Add(new SQLiteParameter("@id", id));
                cmd.ExecuteNonQuery();
            }
            }
        }

        // Returns the QSOs still waiting to be uploaded to eQSL (status 0), oldest first so they
        // are sent in the order they were logged.
        public List<QSO> GetPendingEqslQsos()
        {
            lock (_dbLock)
            {
            var list = new List<QSO>();
            if (con == null || con.State != ConnectionState.Open) return list;
            // Not-yet-sent QSOs whose station callsign is in the eQSL accounts table (the opt-in list).
            // QSOs under a callsign that isn't in the table are intentionally left out (the user chose
            // not to upload them).
            string stm = "SELECT *, (SELECT name FROM logs WHERE logs.Id = qso.log_id) AS log_name FROM qso WHERE eqsl_status = 0 AND log_id = " + ActiveLogId + " AND my_callsign IN (SELECT callsign FROM eqsl_accounts) ORDER BY date ASC, time ASC, Id ASC";
            using (SQLiteCommand cmd = new SQLiteCommand(stm, con))
            using (SQLiteDataReader rdr = cmd.ExecuteReader())
            {
                while (rdr.Read())
                {
                    QSO q = new QSO();
                    if (rdr["Id"] != null) q.id = int.Parse(rdr["Id"].ToString());
                    if (rdr["comment"] != null) q.Comment = rdr["comment"].ToString();
                    if (rdr["dx_callsign"] != null) q.DXCall = rdr["dx_callsign"].ToString();
                    if (rdr["mode"] != null) q.Mode = rdr["mode"].ToString();
                    if (rdr["submode"] != null) q.SUBMode = rdr["submode"].ToString();
                    if (rdr["exchange"] != null) q.SRX = rdr["exchange"].ToString();
                    if (rdr["frequency"] != null) q.Freq = rdr["frequency"].ToString();
                    if (rdr["band"] != null) q.Band = rdr["band"].ToString();
                    if (rdr["my_callsign"] != null) q.MyCall = rdr["my_callsign"].ToString();
                    if (rdr["operator"] != null) q.Operator = rdr["operator"].ToString();
                    if (rdr["my_square"] != null) q.STX = rdr["my_square"].ToString();
                    if (rdr["my_locator"] != null) q.MyLocator = rdr["my_locator"].ToString();
                    if (rdr["dx_locator"] != null) q.DXLocator = rdr["dx_locator"].ToString();
                    if (rdr["rst_rcvd"] != null) q.RST_RCVD = rdr["rst_rcvd"].ToString();
                    if (rdr["rst_sent"] != null) q.RST_SENT = rdr["rst_sent"].ToString();
                    if (rdr["name"] != null) q.Name = rdr["name"].ToString();
                    if (rdr["country"] != null) q.Country = rdr["country"].ToString();
                    if (rdr["continent"] != null) q.Continent = rdr["continent"].ToString();
                    if (rdr["cq_zone"] != null) q.CQZone = rdr["cq_zone"].ToString();
                    if (rdr["itu_zone"] != null) q.ITUZone = rdr["itu_zone"].ToString();
                    if (rdr["state"] != null) q.State = rdr["state"].ToString();
                    if (rdr["time"] != null) q.Time = rdr["time"].ToString();
                    if (rdr["date"] != null) q.Date = rdr["date"].ToString();
                    if (rdr["prop_mode"] != null) q.PROP_MODE = rdr["prop_mode"].ToString();
                    if (rdr["sat_name"] != null) q.SAT_NAME = rdr["sat_name"].ToString();
                    if (rdr["soapbox"] != null) q.SOAPBOX = rdr["soapbox"].ToString();
                    ReadActivityFields(rdr, q);
                    if (rdr["log_name"] != DBNull.Value) q.LogName = rdr["log_name"].ToString();
                    q.EqslStatus = 0;
                    list.Add(q);
                }
            }
            return list;
            }
        }

        // Number of QSOs still waiting to be uploaded to eQSL.
        public int GetPendingEqslCount()
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            using (SQLiteCommand cmd = new SQLiteCommand("SELECT count(Id) FROM qso WHERE eqsl_status = 0 AND log_id = " + ActiveLogId + " AND my_callsign IN (SELECT callsign FROM eqsl_accounts)", con))
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        // Updates the eQSL upload state of a single QSO (0 pending, 1 sent, 2 rejected).
        public void SetEqslStatus(int id, int status)
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return;
            using (SQLiteCommand cmd = new SQLiteCommand("UPDATE qso SET eqsl_status = @s WHERE Id = @id", con))
            {
                cmd.Parameters.Add(new SQLiteParameter("@s", status));
                cmd.Parameters.Add(new SQLiteParameter("@id", id));
                cmd.ExecuteNonQuery();
            }
            }
        }

        // ---- eQSL accounts (one per station callsign) -------------------------------------------

        // True if a station callsign appears in the eQSL accounts table. The table is the user's
        // explicit opt-in list: a callsign that is NOT in the table means "do not upload my QSOs
        // under this callsign to eQSL" (so no "!" badge, no upload).
        public bool IsCallsignInEqslTable(string callsign)
        {
            lock (_dbLock)
            {
            if (string.IsNullOrWhiteSpace(callsign) || con == null || con.State != ConnectionState.Open) return false;
            using (var cmd = new SQLiteCommand("SELECT count(*) FROM eqsl_accounts WHERE callsign = @c COLLATE NOCASE", con))
            {
                cmd.Parameters.Add(new SQLiteParameter("@c", callsign.Trim()));
                return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
            }
            }
        }

        // Creates the index that backs the eQSL queue lookups. The badge/queue queries filter on
        // eqsl_status (and my_callsign), so without this they scan the whole qso table on every
        // refresh. Idempotent (IF NOT EXISTS), so it is effectively a one-time cost.
        private void EnsureEqslIndexes()
        {
            try
            {
                using (var cmd = new SQLiteCommand("CREATE INDEX IF NOT EXISTS idx_qso_eqsl_status ON qso(eqsl_status, my_callsign)", con))
                    cmd.ExecuteNonQuery();
            }
            catch (Exception ex) { Log.Swallow(ex); }   // an index is an optimization only; never block startup on it
        }

        // Index that backs the QRZ Logbook pending-queue lookups (filter on qrz_status). Idempotent.
        private void EnsureQrzIndexes()
        {
            try
            {
                using (var cmd = new SQLiteCommand("CREATE INDEX IF NOT EXISTS idx_qso_qrz_status ON qso(qrz_status)", con))
                    cmd.ExecuteNonQuery();
            }
            catch (Exception ex) { Log.Swallow(ex); }   // an index is an optimization only; never block startup on it
        }

        // Index that backs the Club Log pending-queue lookups (filter on clublog_status). Idempotent.
        private void EnsureClublogIndex()
        {
            try
            {
                using (var cmd = new SQLiteCommand("CREATE INDEX IF NOT EXISTS idx_qso_clublog_status ON qso(clublog_status)", con))
                    cmd.ExecuteNonQuery();
            }
            catch (Exception ex) { Log.Swallow(ex); }   // an index is an optimization only; never block startup on it
        }

        // Index that backs every per-log query (load, counts, dup checks, copy-dedupe — the qso table
        // is always filtered by log_id). Without it each of those scans the whole table, which is felt
        // on every log switch once the table holds thousands of QSOs. Idempotent.
        // ── SYNC IDs: ONE NAME FOR A QSO (OR A LOG) ON EVERY COMPUTER ─────────────────────────────────
        //
        // The first step of one log kept on several computers (2026-11-10). A QSO's Id is a local
        // number - the home computer's QSO 500 and the field laptop's QSO 500 are different contacts -
        // so the changes one computer passes to another must name a QSO by something that is the same
        // everywhere. That is sync_id: 128 random bits written as 8-4-4-4-12 hex, made by whichever
        // computer creates the row, with no one to ask. Two computers drawing the same one is not a
        // practical risk (about 1 in 3 x 10^38 for any two); the unique index makes this database refuse one
        // anyway.
        //
        // A TRIGGER, NOT A CHANGE TO EVERY INSERT. New QSO, import, copy-to-log, undo-delete and new
        // log all name their columns, so they leave sync_id empty and the trigger fills it in the same
        // statement. A copy is its own contact with its own id; an undone delete comes back as a new one.
        // (SQLite's ALTER TABLE cannot give a column a random DEFAULT, hence the trigger.)
        //
        // Existing rows are filled once, the first time this build starts. Any failure here is
        // recorded and passed over: nothing reads sync_id yet, and HolyLogger must still start.
        private const string NewSyncIdSql =
            "lower(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) || '-' || " +
            "hex(randomblob(2)) || '-' || hex(randomblob(6)))";

        // ── THE ARRL'S GRANTED DXCC COUNTRIES, ONE ROW PER STATION CALLSIGN ───────────────────────────
        //
        // What "Get All ARRL Granted DXCC" (StatisticsWindow) last received: how many credits, and the
        // DXCC entity numbers they are for. Kept because a granted country must count even when its QSO is
        // not in HolyLogger at all (worked before HolyLogger was used). station_call is the base form
        // (CallsignIdentity.Base, upper case), and is the row's natural key: two computers that each
        // downloaded before they synced join on it (ApplySyncLines). A synced table of its own - the
        // third kind in the diary after QSOs and logs, "granted".
        private void EnsureArrlGrantedTable()
        {
            try
            {
                using (var cmd = new SQLiteCommand(
                    "CREATE TABLE IF NOT EXISTS [arrl_granted] (" +
                    "[Id] INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL, " +
                    "[station_call] nvarchar(30) NOT NULL DEFAULT '', " +
                    "[credits] INTEGER NOT NULL DEFAULT 0, " +
                    "[codes] TEXT NOT NULL DEFAULT '', " +
                    "[downloaded_utc] nvarchar(30) NOT NULL DEFAULT '')", con))
                    cmd.ExecuteNonQuery();
                // 2026-11-24: the credits themselves (call, date, time, band, mode, country, award), as
                // JSON, so the folder can list them and set them beside the log's own credit marks. Synced
                // with the row like the rest; an older HolyLogger leaves the field it does not know alone.
                AddColToTable("arrl_granted", "credit_list", "TEXT NOT NULL DEFAULT ''");
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        public sealed class ArrlGrantedRow
        {
            public string StationCall, DownloadedUtc;
            public int Credits;
            public List<int> Codes = new List<int>();
            public string CreditList = "";   // JSON; empty when the list was saved by an older version
        }

        // The row for this station callsign (any spelling: 4Z5SL/6 finds 4Z5SL); null when never downloaded.
        public ArrlGrantedRow GetArrlGranted(string stationCall)
        {
            string key = CallsignIdentity.Base((stationCall ?? string.Empty).Trim()).ToUpperInvariant();
            if (key.Length == 0) return null;
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return null;
                using (var cmd = new SQLiteCommand(
                    "SELECT station_call, credits, codes, downloaded_utc, credit_list FROM arrl_granted " +
                    "WHERE station_call = @c COLLATE NOCASE ORDER BY downloaded_utc DESC LIMIT 1", con))
                {
                    cmd.Parameters.AddWithValue("@c", key);
                    using (var rdr = cmd.ExecuteReader())
                    {
                        if (!rdr.Read()) return null;
                        var row = new ArrlGrantedRow
                        {
                            StationCall = rdr.GetString(0),
                            Credits = Convert.ToInt32(rdr.GetValue(1)),
                            DownloadedUtc = rdr.IsDBNull(3) ? "" : rdr.GetString(3),
                            CreditList = rdr.IsDBNull(4) ? "" : Convert.ToString(rdr.GetValue(4)),
                        };
                        foreach (string p in (rdr.IsDBNull(2) ? "" : rdr.GetString(2)).Split(','))
                            if (int.TryParse(p.Trim(), out int code) && code > 0) row.Codes.Add(code);
                        return row;
                    }
                }
            }
        }

        // Replaces this station callsign's row (one row per callsign). The sync triggers send it on.
        public void SetArrlGranted(string stationCall, int credits, IEnumerable<int> codes, string creditList = "")
        {
            creditList = creditList ?? string.Empty;
            string key = CallsignIdentity.Base((stationCall ?? string.Empty).Trim()).ToUpperInvariant();
            if (key.Length == 0) return;
            string list = string.Join(",", (codes ?? Enumerable.Empty<int>()).Where(c => c > 0).Distinct().OrderBy(c => c));
            string at = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return;
                using (var tx = con.BeginTransaction())
                {
                    long? id = null;
                    using (var cmd = new SQLiteCommand("SELECT Id FROM arrl_granted WHERE station_call = @c COLLATE NOCASE ORDER BY Id LIMIT 1", con, tx))
                    {
                        cmd.Parameters.AddWithValue("@c", key);
                        object o = cmd.ExecuteScalar();
                        if (o != null && o != DBNull.Value) id = Convert.ToInt64(o);
                    }
                    using (var cmd = new SQLiteCommand(id.HasValue
                        ? "UPDATE arrl_granted SET station_call = @c, credits = @n, codes = @l, downloaded_utc = @a, credit_list = @k WHERE Id = @id"
                        : "INSERT INTO arrl_granted (station_call, credits, codes, downloaded_utc, credit_list) VALUES (@c, @n, @l, @a, @k)", con, tx))
                    {
                        cmd.Parameters.AddWithValue("@k", creditList);
                        cmd.Parameters.AddWithValue("@c", key);
                        cmd.Parameters.AddWithValue("@n", credits);
                        cmd.Parameters.AddWithValue("@l", list);
                        cmd.Parameters.AddWithValue("@a", at);
                        if (id.HasValue) cmd.Parameters.AddWithValue("@id", id.Value);
                        cmd.ExecuteNonQuery();
                    }
                    tx.Commit();
                }
            }
        }

        // An arriving granted row with the station callsign a row here has: the same row.
        private long? SameGrantedHere(Dictionary<string, object> fields, SQLiteTransaction tx)
        {
            if (!fields.TryGetValue("station_call", out object c) || c == null) return null;
            string call = Convert.ToString(c).Trim();
            if (call.Length == 0) return null;
            using (var cmd = new SQLiteCommand("SELECT Id FROM arrl_granted WHERE station_call = @c COLLATE NOCASE ORDER BY Id LIMIT 1", con, tx))
            {
                cmd.Parameters.AddWithValue("@c", call);
                object o = cmd.ExecuteScalar();
                return o == null || o == DBNull.Value ? (long?)null : Convert.ToInt64(o);
            }
        }

        // The diary's name for each synced table, and back. The alias table and the triggers use the
        // table name; the journal and the diary lines use these.
        public static string SyncKindOfTable(string table)
        {
            return table == "qso" ? "qso" : table == "logs" ? "log" : table == "arrl_granted" ? "granted" : null;
        }

        public static string SyncTableOfKind(string kind)
        {
            return kind == "qso" ? "qso" : kind == "log" ? "logs" : kind == "granted" ? "arrl_granted" : null;
        }

        private void AddSyncIds()
        {
            foreach (string table in SyncTables)
            {
                try
                {
                    AddColToTable(table, "sync_id", "nvarchar(36) NULL");
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    int filled;
                    using (var cmd = new SQLiteCommand(
                        "UPDATE " + table + " SET sync_id = " + NewSyncIdSql + " WHERE sync_id IS NULL", con))
                        filled = cmd.ExecuteNonQuery();
                    using (var cmd = new SQLiteCommand(
                        "CREATE UNIQUE INDEX IF NOT EXISTS idx_" + table + "_sync_id ON " + table + "(sync_id)", con))
                        cmd.ExecuteNonQuery();
                    using (var cmd = new SQLiteCommand(
                        "CREATE TRIGGER IF NOT EXISTS trg_" + table + "_sync_id AFTER INSERT ON " + table +
                        " WHEN NEW.sync_id IS NULL BEGIN UPDATE " + table + " SET sync_id = " + NewSyncIdSql +
                        " WHERE Id = NEW.Id; END", con))
                        cmd.ExecuteNonQuery();
                    if (filled > 0)
                        Log.Warn("Sync ids given to " + filled + " rows of " + table + " in "
                                 + watch.ElapsedMilliseconds + " ms.");
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // ── THE SYNC JOURNAL: EVERY CHANGE TO A QSO OR A LOG, NOTED AS IT HAPPENS ─────────────────────
        //
        // Step 2 of one log on several computers (2026-11-10). Each computer will keep a DIARY of the
        // changes made on it (SyncDiary.cs), and the diary has to miss nothing. QSOs and logs are written
        // in some fifty places - a new QSO, an import and its undo, copy-to-log, the Log Fixer, every
        // confirmation download, deleting, merging - so instead of a call in each one (and the one that
        // gets forgotten), triggers note every change in sync_journal, whatever wrote it. The diary
        // writer turns the notes into diary lines and then forgets them.
        //
        // A note says only WHICH row changed (its local Id) and whether it was written or deleted; the
        // writer reads the row as it is when it writes the line. A delete keeps the row's sync_id, as
        // the row is gone by then. sync_id itself is left out of "did anything change": the insert
        // trigger that fills it would otherwise note every new QSO twice.
        //
        // The triggers are taken away while UpdateSchema runs - its upgrades are done by every computer
        // for itself, not changes for the diary - and made again at its end, from the columns the table
        // has then, so a column added by a later version is covered without anyone remembering to.
        private static readonly string[] SyncTables = { "qso", "logs", "arrl_granted" };

        private void DropSyncJournalTriggers()
        {
            foreach (string t in SyncTables)
                foreach (string kind in new[] { "ins", "upd", "del" })
                {
                    try
                    {
                        using (var cmd = new SQLiteCommand("DROP TRIGGER IF EXISTS trg_" + t + "_journal_" + kind, con))
                            cmd.ExecuteNonQuery();
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }
        }

        private void EnsureSyncJournal()
        {
            try
            {
                using (var cmd = new SQLiteCommand(
                    "CREATE TABLE IF NOT EXISTS [sync_journal] (" +
                    "[seq] INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL, " +
                    "[kind] nvarchar(10) NOT NULL, " +
                    "[row_id] INTEGER NOT NULL, " +
                    "[op] nvarchar(5) NOT NULL, " +
                    "[sync_id] nvarchar(36) NULL, " +
                    "[at_utc] nvarchar(30) NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')))", con))
                    cmd.ExecuteNonQuery();

                // When each QSO or log was last changed, by any computer - what "the latest change wins"
                // is decided by (ApplySyncLines). Only rows that have been in a diary are here.
                using (var cmd = new SQLiteCommand(
                    "CREATE TABLE IF NOT EXISTS [sync_row_at] (" +
                    "[sync_id] nvarchar(36) PRIMARY KEY NOT NULL, " +
                    "[at_utc] nvarchar(30) NOT NULL) WITHOUT ROWID", con))
                    cmd.ExecuteNonQuery();

                // Lines of other computers' diaries that could not be made yet - a QSO whose log is not on
                // this computer - kept as they were written until that log is here (ReadReadyWaiting).
                using (var cmd = new SQLiteCommand(
                    "CREATE TABLE IF NOT EXISTS [sync_waiting] (" +
                    "[seq] INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL, " +
                    "[diary] nvarchar(80) NOT NULL, " +
                    "[line] TEXT NOT NULL)", con))
                    cmd.ExecuteNonQuery();
                // WHICH LOG EACH LINE WAITS FOR (2026-12-26), so that a line is taken out only when its log
                // is here (ReadReadyWaiting). NULL = kept by an older version, filled in by
                // NameWaitingLogs; "" = the line names no log at all. The index also keeps one line from
                // being there twice when a diary is read again from its start.
                AddColToTable("sync_waiting", "log_sync", "nvarchar(36) NULL");
                AddColToTable("sync_waiting", "row_sync", "nvarchar(36) NULL");
                AddColToTable("sync_waiting", "at_utc", "nvarchar(30) NULL");
                using (var cmd = new SQLiteCommand(
                    "CREATE UNIQUE INDEX IF NOT EXISTS idx_sync_waiting_log ON sync_waiting(diary, log_sync, row_sync, at_utc)", con))
                    cmd.ExecuteNonQuery();

                // Another computer's id for a row here, when the two were joined as one (same log name,
                // same QSO by the duplicate rule - ApplySyncLines). Gone with the row.
                using (var cmd = new SQLiteCommand(
                    "CREATE TABLE IF NOT EXISTS [sync_alias] (" +
                    "[sync_id] nvarchar(36) PRIMARY KEY NOT NULL, " +
                    "[kind] nvarchar(10) NOT NULL, " +
                    "[row_id] INTEGER NOT NULL) WITHOUT ROWID", con))
                    cmd.ExecuteNonQuery();
                // "Is this row joined already?" - asked for every arriving QSO (SameQsoSql) and by the
                // trigger below for every deleted one.
                using (var cmd = new SQLiteCommand(
                    "CREATE INDEX IF NOT EXISTS idx_sync_alias_row ON sync_alias(kind, row_id)", con))
                    cmd.ExecuteNonQuery();
                foreach (string t in SyncTables)
                    using (var cmd = new SQLiteCommand(
                        "CREATE TRIGGER IF NOT EXISTS trg_" + t + "_alias_del AFTER DELETE ON " + t +
                        " BEGIN DELETE FROM sync_alias WHERE kind = '" + t + "' AND row_id = OLD.Id; END", con))
                        cmd.ExecuteNonQuery();

                // Times stored by the first build of step 4 in the wrong form ("11/11/2026 20:41:18", see
                // SyncDiary.Pull) are thrown away, and every other computer's diary is read again from the
                // start - a change judged "older" because of them comes in this time. Reading a line twice
                // does no harm.
                try
                {
                    int bad;
                    using (var cmd = new SQLiteCommand("DELETE FROM sync_row_at WHERE at_utc NOT LIKE '____-__-__T%'", con))
                        bad = cmd.ExecuteNonQuery();
                    if (bad > 0)
                    {
                        using (var cmd = new SQLiteCommand("DELETE FROM db_state WHERE key LIKE 'sync_read_%'", con))
                            cmd.ExecuteNonQuery();
                        Log.Warn("Sync: " + bad + " badly stored time(s) removed; the other computers' diaries will be read again.");
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                foreach (string t in SyncTables)
                {
                    string kind = SyncKindOfTable(t);
                    var changed = new List<string>();
                    using (var cmd = new SQLiteCommand("SELECT name FROM pragma_table_info('" + t + "')", con))
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                        {
                            string col = rdr.GetString(0);
                            if (col != "sync_id") changed.Add("OLD.[" + col + "] IS NOT NEW.[" + col + "]");
                        }

                    string[] sql =
                    {
                        "CREATE TRIGGER IF NOT EXISTS trg_" + t + "_journal_ins AFTER INSERT ON " + t +
                        " BEGIN INSERT INTO sync_journal (kind, row_id, op) VALUES ('" + kind + "', NEW.Id, 'put'); END",
                        "CREATE TRIGGER IF NOT EXISTS trg_" + t + "_journal_upd AFTER UPDATE ON " + t +
                        " WHEN " + string.Join(" OR ", changed) +
                        " BEGIN INSERT INTO sync_journal (kind, row_id, op) VALUES ('" + kind + "', NEW.Id, 'put'); END",
                        "CREATE TRIGGER IF NOT EXISTS trg_" + t + "_journal_del AFTER DELETE ON " + t +
                        " BEGIN INSERT INTO sync_journal (kind, row_id, op, sync_id) VALUES ('" + kind + "', OLD.Id, 'del', OLD.sync_id); END",
                    };
                    foreach (string s in sql)
                        using (var cmd = new SQLiteCommand(s, con))
                            cmd.ExecuteNonQuery();
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        public sealed class SyncNote
        {
            public long Seq, RowId;
            public string Kind, Op, SyncId, AtUtc;
        }

        // The oldest notes not yet in the diary, at most `max` of them.
        public List<SyncNote> ReadSyncJournal(int max)
        {
            var list = new List<SyncNote>();
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return list;
                using (var cmd = new SQLiteCommand(
                    "SELECT seq, kind, row_id, op, sync_id, at_utc FROM sync_journal ORDER BY seq LIMIT " + max, con))
                using (var rdr = cmd.ExecuteReader())
                    while (rdr.Read())
                        list.Add(new SyncNote
                        {
                            Seq = rdr.GetInt64(0), Kind = rdr.GetString(1), RowId = rdr.GetInt64(2),
                            Op = rdr.GetString(3), SyncId = rdr.IsDBNull(4) ? null : rdr.GetString(4),
                            AtUtc = rdr.GetString(5)
                        });
            }
            return list;
        }

        // Notes up to and including `seq` are in the diary now.
        public void ForgetSyncJournal(long seq)
        {
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return;
                using (var cmd = new SQLiteCommand("DELETE FROM sync_journal WHERE seq <= @s", con))
                {
                    cmd.Parameters.AddWithValue("@s", seq);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        // Whole rows of qso or logs by local Id, as column -> value (empty values left out).
        public Dictionary<long, Dictionary<string, object>> ReadRowsForSync(string table, ICollection<long> ids)
        {
            var rows = new Dictionary<long, Dictionary<string, object>>();
            if (ids.Count == 0 || Array.IndexOf(SyncTables, table) < 0) return rows;
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return rows;
                var all = new List<long>(ids);
                for (int i = 0; i < all.Count; i += 500)
                {
                    string list = string.Join(",", all.GetRange(i, Math.Min(500, all.Count - i)));
                    using (var cmd = new SQLiteCommand("SELECT * FROM " + table + " WHERE Id IN (" + list + ")", con))
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                        {
                            var row = new Dictionary<string, object>();
                            for (int c = 0; c < rdr.FieldCount; c++)
                            {
                                object v = rdr.GetName(c) == "extra_adif" ? CarriedForSync(CarriedValue(rdr, c)) : rdr.GetValue(c);
                                if (v == null || v == DBNull.Value) continue;
                                if (v is string s && s.Length == 0) continue;
                                row[rdr.GetName(c)] = v;
                            }
                            rows[Convert.ToInt64(rdr["Id"])] = row;
                        }
                }
            }
            return rows;
        }

        // The sync_id of each of these local Ids (of qso or logs); an Id with no row is left out.
        public Dictionary<long, string> SyncIdsOf(string table, ICollection<long> ids)
        {
            var map = new Dictionary<long, string>();
            if (ids.Count == 0 || Array.IndexOf(SyncTables, table) < 0) return map;
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return map;
                var all = new List<long>(ids);
                for (int i = 0; i < all.Count; i += 500)
                {
                    string list = string.Join(",", all.GetRange(i, Math.Min(500, all.Count - i)));
                    using (var cmd = new SQLiteCommand("SELECT Id, sync_id FROM " + table + " WHERE Id IN (" + list + ")", con))
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                            if (!rdr.IsDBNull(1)) map[rdr.GetInt64(0)] = rdr.GetString(1);
                }
            }
            return map;
        }

        // These rows (by sync_id) were changed at these times. A time is only ever moved forward.
        public void NoteSyncTimes(ICollection<KeyValuePair<string, string>> idAt)
        {
            if (idAt.Count == 0) return;
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return;
                using (var tx = con.BeginTransaction())
                {
                    foreach (var kv in idAt) NoteSyncTime(kv.Key, kv.Value, tx);
                    tx.Commit();
                }
            }
        }

        private void NoteSyncTime(string syncId, string at, SQLiteTransaction tx)
        {
            if (string.IsNullOrEmpty(syncId) || string.IsNullOrEmpty(at)) return;
            using (var cmd = new SQLiteCommand(
                "INSERT INTO sync_row_at (sync_id, at_utc) VALUES (@i, @a) " +
                "ON CONFLICT(sync_id) DO UPDATE SET at_utc = excluded.at_utc WHERE excluded.at_utc > at_utc", con, tx))
            {
                cmd.Parameters.AddWithValue("@i", syncId);
                cmd.Parameters.AddWithValue("@a", at);
                cmd.ExecuteNonQuery();
            }
        }

        // ── STEP 5: A WHOLE COPY OF THE DATABASE, TAKEN WHILE IT IS IN USE ────────────────────────────
        //
        // SQLite's own backup, through the connection every write goes through, with _dbLock held - so
        // the copy is one consistent moment, never a file caught half-written. On this operator's 382 MB
        // database that is a second or two once a week, on the diary's timer thread.
        public void CopyDatabaseTo(string path)
        {
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) throw new Exception("the database is not open");
                if (File.Exists(path)) File.Delete(path);
                using (var dest = new SQLiteConnection("Data Source=" + path + ";Version=3"))
                {
                    dest.Open();
                    con.BackupDatabase(dest, "main", "main", -1, null, 0);
                }
            }
        }

        // ALL rows of a table, a piece at a time (Id above afterId), as notes for SyncDiary.MakeDump. Each
        // carries the last change known for the row, or 1970 when it was never in a diary - so any real
        // change made anywhere is newer and wins over this "everything once" line.
        public const string NeverChanged = "1970-01-01T00:00:00.000Z";

        public List<SyncNote> AllRowsAsNotes(string table, long afterId, int max)
        {
            var list = new List<SyncNote>();
            string kind = SyncKindOfTable(table);
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return list;
                using (var cmd = new SQLiteCommand(
                    "SELECT t.Id, t.sync_id, ifnull(r.at_utc, @never) FROM " + table + " t LEFT JOIN sync_row_at r ON r.sync_id = t.sync_id " +
                    "WHERE t.Id > @a ORDER BY t.Id LIMIT " + max, con))
                {
                    cmd.Parameters.AddWithValue("@never", NeverChanged);
                    cmd.Parameters.AddWithValue("@a", afterId);
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                            list.Add(new SyncNote
                            {
                                RowId = rdr.GetInt64(0), Kind = kind, Op = "put",
                                SyncId = rdr.IsDBNull(1) ? null : rdr.GetString(1), AtUtc = rdr.GetString(2)
                            });
                }
            }
            return list;
        }

        // ── QSOs WHOSE LOG IS NOT HERE (sync_waiting) ────────────────────────────────────────────────
        //
        // TAKEN OUT ONLY WHEN THEIR LOG IS HERE (2026-12-26). A friend's second computer kept 104,289 QSOs
        // of a log it does not have. All of them were read, tried and written back at every read, every
        // minute, for a month: the sync never ended and the window froze up to 47 s. Now a line stays where
        // it is, costing nothing, until the log it names is on this computer - under its own id or joined
        // with a log here. Nothing is thrown away: the log may still come from another computer.
        private const string LogsHereSql =
            "(SELECT sync_id FROM logs WHERE sync_id IS NOT NULL UNION " +
            "SELECT a.sync_id FROM sync_alias a JOIN logs l ON l.Id = a.row_id WHERE a.kind = 'logs')";

        // A LINE THAT COULD NOT BE MADE WAITS TOO (2026-12-27): it was thrown away, and that QSO never came to
        // this computer. It is kept under this name in place of its log's, and tried again once at every
        // start (SyncDiary.TakeReadyWaiting) - not every minute, as it may fail every time.
        private const string FailedLine = "!failed";

        // The next waiting lines of this diary whose log is here, oldest first, as seq -> line.
        // failed = the lines that could not be made, instead.
        public List<KeyValuePair<long, string>> ReadReadyWaiting(string diary, long afterSeq, long upToSeq, int max, bool failed = false)
        {
            var list = new List<KeyValuePair<long, string>>();
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return list;
                using (var cmd = new SQLiteCommand(
                    "SELECT seq, line FROM sync_waiting INDEXED BY idx_sync_waiting_log WHERE diary = @d AND log_sync " +
                    (failed ? "= '" + FailedLine + "'" : "IN " + LogsHereSql) +
                    " AND seq > @a AND seq <= @u ORDER BY seq LIMIT " + max, con))
                {
                    cmd.Parameters.AddWithValue("@d", diary);
                    cmd.Parameters.AddWithValue("@a", afterSeq);
                    cmd.Parameters.AddWithValue("@u", upToSeq);
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read()) list.Add(new KeyValuePair<long, string>(rdr.GetInt64(0), rdr.GetString(1)));
                }
            }
            return list;
        }

        public long LastWaitingSeq()
        {
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return 0;
                using (var cmd = new SQLiteCommand("SELECT ifnull(max(seq), 0) FROM sync_waiting", con))
                    return Convert.ToInt64(cmd.ExecuteScalar());
            }
        }

        public int CountWaiting(string diary)
        {
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return 0;
                using (var cmd = new SQLiteCommand("SELECT count(*) FROM sync_waiting WHERE diary = @d", con))
                {
                    cmd.Parameters.AddWithValue("@d", diary);
                    return Convert.ToInt32(cmd.ExecuteScalar());
                }
            }
        }

        // Takes the lines that are done out, and puts these in, in one go. A line that is there already
        // (the same row, time and log) is not kept twice.
        public void ChangeWaiting(string diary, ICollection<long> done, ICollection<SyncLine> add)
        {
            if (done.Count == 0 && add.Count == 0) return;
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return;
                using (var tx = con.BeginTransaction())
                {
                    using (var cmd = new SQLiteCommand("DELETE FROM sync_waiting WHERE seq = @s", con, tx))
                    {
                        var s = cmd.Parameters.Add("@s", DbType.Int64);
                        foreach (long seq in done) { s.Value = seq; cmd.ExecuteNonQuery(); }
                    }
                    using (var cmd = new SQLiteCommand(
                        "INSERT OR REPLACE INTO sync_waiting (diary, line, log_sync, row_sync, at_utc) VALUES (@d, @l, @g, @r, @a)", con, tx))
                        foreach (SyncLine l in add)
                        {
                            cmd.Parameters.Clear();
                            cmd.Parameters.AddWithValue("@d", diary);
                            cmd.Parameters.AddWithValue("@l", l.Raw);
                            cmd.Parameters.AddWithValue("@g", LogNamedBy(l));
                            cmd.Parameters.AddWithValue("@r", l.Id ?? "");
                            cmd.Parameters.AddWithValue("@a", l.At ?? "");
                            cmd.ExecuteNonQuery();
                        }
                    tx.Commit();
                }
            }
        }

        private static string LogNamedBy(SyncLine l)
        {
            if (l.Failed) return FailedLine;
            return l.Fields != null && l.Fields.TryGetValue("log", out object g) && g != null ? Convert.ToString(g) : "";
        }

        // Lines kept by an older version do not say which log they wait for: filled in here, up to `max` at
        // a time, so the window never waits long. A line that cannot be read is dropped, as before.
        // Returns how many were looked at; 0 = all done.
        public int NameWaitingLogs(string diary, int max, Func<string, SyncLine> parse)
        {
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return 0;
                var some = new List<KeyValuePair<long, string>>();
                using (var cmd = new SQLiteCommand(
                    "SELECT seq, line FROM sync_waiting WHERE diary = @d AND log_sync IS NULL LIMIT " + max, con))
                {
                    cmd.Parameters.AddWithValue("@d", diary);
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read()) some.Add(new KeyValuePair<long, string>(rdr.GetInt64(0), rdr.GetString(1)));
                }
                if (some.Count == 0) return 0;
                using (var tx = con.BeginTransaction())
                {
                    foreach (var kv in some)
                    {
                        SyncLine l = parse(kv.Value);
                        using (var cmd = new SQLiteCommand(l == null
                            ? "DELETE FROM sync_waiting WHERE seq = @s"
                            : "UPDATE OR REPLACE sync_waiting SET log_sync = @g, row_sync = @r, at_utc = @a WHERE seq = @s", con, tx))
                        {
                            cmd.Parameters.AddWithValue("@s", kv.Key);
                            if (l != null)
                            {
                                cmd.Parameters.AddWithValue("@g", LogNamedBy(l));
                                cmd.Parameters.AddWithValue("@r", l.Id ?? "");
                                cmd.Parameters.AddWithValue("@a", l.At ?? "");
                            }
                            cmd.ExecuteNonQuery();
                        }
                    }
                    tx.Commit();
                }
                return some.Count;
            }
        }

        // For holylogger.log: which logs this diary's lines wait for, and whether each was deleted.
        public List<string> WhatWaits(string diary)
        {
            var list = new List<string>();
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return list;
                using (var cmd = new SQLiteCommand(
                    "SELECT w.log_sync, w.n, r.at_utc FROM (SELECT log_sync, count(*) AS n FROM sync_waiting WHERE diary = @d GROUP BY log_sync) w " +
                    "LEFT JOIN sync_row_at r ON r.sync_id = w.log_sync ORDER BY w.n DESC LIMIT 5", con))
                {
                    cmd.Parameters.AddWithValue("@d", diary);
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                        {
                            string log = rdr.IsDBNull(0) ? "" : rdr.GetString(0);
                            list.Add(rdr.GetInt64(1) + " QSO(s) " + (log == FailedLine ? "that could not be made" : log.Length == 0 ? "that name no log"
                                : "for log " + log + (rdr.IsDBNull(2) ? ", never seen here" : ", last change or delete known here " + rdr.GetString(2))));
                        }
                }
            }
            return list;
        }

        public long CountAllQsos()
        {
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) return 0;
                using (var cmd = new SQLiteCommand("SELECT count(*) FROM qso", con))
                    return Convert.ToInt64(cmd.ExecuteScalar());
            }
        }

        // ── STEP 4: MAKING ANOTHER COMPUTER'S CHANGES HERE ───────────────────────────────────────────
        //
        // One line of another computer's diary (SyncDiary.cs explains the lines).
        public sealed class SyncLine
        {
            public string At, What, Op, Id;
            public Dictionary<string, object> Fields;
            public string Raw;   // the line as it was in the diary, kept if it has to wait (NoLog)
            public int Version;  // which fields the version that wrote it knows (NewerFields); 0 = before 2026-12-27
            public bool Failed;  // it could not be made: it waits, and is tried again at the next start
        }

        public sealed class SyncApplyResult
        {
            public int Applied, Older, Skipped;
            public bool ActiveLogTouched;
            // QSOs whose log is not on this computer (yet): kept until it is here (sync_waiting), never
            // thrown away (2026-11-17, a friend's laptop lost 598 QSOs this way). Counted in Skipped too.
            // The lines that could not be made (SyncLine.Failed) are here too, for the same reason.
            public List<SyncLine> NoLog = new List<SyncLine>();
        }

        // AN OLDER VERSION SAYS NOTHING OF A NEWER FIELD (2026-12-27). A field left out of a line means "empty",
        // so a QSO edited on a computer with an older HolyLogger came back here with its own POTA park
        // emptied. Every line says which version of the fields its writer knows; a field that is newer than
        // that and is left out stays as it is here. EVERY NEW qso COLUMN goes in this list with the next
        // number (SyncVersionTests fails until it does).
        internal static readonly Dictionary<string, int> NewerFields = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "my_pota_ref", 1 },
            { "fixer_marks", 2 },
        };
        internal static readonly int FieldsVersion = NewerFields.Values.Max();

        // Makes the changes in these lines in this database, in one transaction.
        //
        // THE LATEST CHANGE WINS. A line is used only when it is newer than the last change this
        // computer knows of for that row - its own (sync_row_at, or a change still waiting in the
        // journal) or another computer's. So a field laptop switched on after months, whose diary still
        // holds old edits, cannot undo what was changed at home since.
        //
        // NO ECHO. The triggers note these writes in sync_journal like any other; those notes are taken
        // out again before the transaction ends, or this computer's diary would send every change straight
        // back to where it came from. _dbLock is held throughout, so nothing else is written meanwhile.
        //
        // Logs first (a QSO names its log), deleted logs last. Two different logs may not share a name in
        // one database, so a log arriving with a name a different log has here is given the other
        // computer's name after it. The log open here is never deleted from under the operator.
        //
        // JOINED, NOT DOUBLED (2026-11-17, his rule). Two computers that had logs before sync began each
        // send all of them once (SyncDiary.MakeDump), so the same log or QSO can arrive under another
        // computer's id. A log with the name of a log here IS that log; a QSO that the duplicate rule
        // (MatchKey: call, date, band, mode, minute) finds in the same log here IS that QSO. The other
        // computer's id is then kept in sync_alias as a second name for the row here, so its later
        // changes and deletes find it. Each row here can be the match for one QSO only.
        //
        // A TIE - the same time on both sides, as two of these "everything once" lines carry when the
        // row was not changed since - is settled the same way on both computers, so they end up
        // identical: a field empty on one side takes the other's value, and where both have a value
        // the computer whose diary name sorts first wins (theyWinTies = the line's computer is that one).
        //
        // stop = true while the lines are being made: HolyLogger is closing. The whole batch is undone and
        // OperationCanceledException thrown; the same lines come again at the next start.
        public SyncApplyResult ApplySyncLines(IList<SyncLine> lines, string fromMachine, bool theyWinTies = false, Func<bool> stop = null)
        {
            var r = new SyncApplyResult();
            if (lines == null || lines.Count == 0) return r;
            lock (_dbLock)
            {
                if (con == null || con.State != ConnectionState.Open) throw new Exception("the database is not open");
                var qsoCols = SyncColumns("qso");
                var logCols = SyncColumns("logs");
                using (var tx = con.BeginTransaction())
                {
                    long seqBefore;
                    using (var cmd = new SQLiteCommand("SELECT ifnull(max(seq), 0) FROM sync_journal", con, tx))
                        seqBefore = Convert.ToInt64(cmd.ExecuteScalar());

                    var order = lines.Where(l => l.What == "log" && l.Op == "put")
                        .Concat(lines.Where(l => l.What == "qso"))
                        .Concat(lines.Where(l => l.What != "log" && l.What != "qso"))   // "granted", and kinds unknown here (skipped below)
                        .Concat(lines.Where(l => l.What == "log" && l.Op == "del"));
                    var copyTargets = new List<KeyValuePair<long, string>>();

                    foreach (SyncLine l in order)
                    {
                        if (stop != null && stop()) throw new OperationCanceledException("HolyLogger is closing; it goes on at the next start");
                        try
                        {
                            if (string.IsNullOrEmpty(l.Id) || string.IsNullOrEmpty(l.At)) { r.Skipped++; continue; }
                            string table = SyncTableOfKind(l.What);
                            if (table == null) { r.Skipped++; continue; }

                            long? localId = LocalIdOfSync(table, l.Id, tx);
                            if (!localId.HasValue && l.Op == "put" && l.Fields != null)
                            {
                                localId = table == "logs" ? SameNamedLog(l.Fields, tx)
                                        : table == "qso" ? SameQsoHere(l.Fields, tx)
                                        : SameGrantedHere(l.Fields, tx);
                                if (localId.HasValue) AddSyncAlias(l.Id, table, localId.Value, tx);
                            }
                            // a row joined with one here keeps the times of the row here
                            string timeId = localId.HasValue ? (SyncIdOfRow(table, localId.Value, tx) ?? l.Id) : l.Id;
                            string localAt = LocalSyncTime(l.What, timeId, localId, seqBefore, tx);
                            int newer = localAt == null ? 1 : string.CompareOrdinal(l.At, localAt);
                            bool tie = newer == 0 && l.Op == "put" && localId.HasValue;
                            // A DELETE WINS A TIE (2026-12-08, found by the sync simulation): one computer
                            // deleted a row and another changed it at the very same millisecond - each kept
                            // its own, and the two logs stayed different for good. Now the delete is done
                            // here too, and the other side already skips a put at the time of its delete, so
                            // both end without the row. The same holds for a row put and deleted at one
                            // millisecond on one computer.
                            bool delTie = newer == 0 && l.Op == "del" && localId.HasValue;
                            if (newer < 0 || (newer == 0 && !tie && !delTie)) { r.Older++; continue; }

                            if (l.Op == "del")
                            {
                                if (localId.HasValue)
                                {
                                    if (table == "logs")
                                    {
                                        if (localId.Value == ActiveLogId)
                                        {
                                            Log.Warn("Sync: another computer deleted the log open here; it is kept.");
                                            r.Skipped++;
                                            continue;
                                        }
                                        DeleteLogRows(localId.Value, tx);
                                    }
                                    else if (table == "qso")
                                    {
                                        if (LogIdOfQso(localId.Value, tx) == ActiveLogId) r.ActiveLogTouched = true;
                                        Exec("DELETE FROM [qso_fix] WHERE [qso_id] = @id", tx, localId.Value);
                                        Exec("DELETE FROM qso WHERE Id = @id", tx, localId.Value);
                                    }
                                    else
                                        Exec("DELETE FROM " + table + " WHERE Id = @id", tx, localId.Value);
                                }
                                NoteSyncTime(timeId, l.At, tx);
                                r.Applied++;
                                continue;
                            }

                            if (l.Op != "put" || l.Fields == null) { r.Skipped++; continue; }
                            var f = l.Fields;
                            var cols = table == "qso" ? qsoCols : table == "logs" ? logCols : SyncColumns(table);
                            var values = new Dictionary<string, object>();
                            foreach (var c in cols)
                            {
                                object v;
                                if (c.Key == "log_id")
                                {
                                    long? lid = f.TryGetValue("log", out object ls) ? LocalIdOfSync("logs", Convert.ToString(ls), tx) : null;
                                    if (!lid.HasValue) { values = null; break; }   // its log is not here
                                    v = lid.Value;
                                }
                                else if (c.Key == "source_qso_id")
                                    v = f.TryGetValue("source", out object ss) ? (object)LocalIdOfSync("qso", Convert.ToString(ss), tx) : null;
                                else if (c.Key == "copy_target_log_id")
                                {
                                    v = null;   // set after every log is in (it may name one further down)
                                    if (f.TryGetValue("copy_target", out object ct)) copyTargets.Add(new KeyValuePair<long, string>(-1, Convert.ToString(ct)));
                                }
                                else if (!f.TryGetValue(c.Key, out v) || v == null)
                                {
                                    if (localId.HasValue && table == "qso" && NewerFields.TryGetValue(c.Key, out int since) && l.Version < since) continue;
                                    v = c.Value;   // left out = empty: "" for text, NULL otherwise
                                }
                                values[c.Key] = v ?? DBNull.Value;
                            }
                            if (values == null)
                            {
                                r.NoLog.Add(l);   // its log is not here yet: it waits (SyncDiary.Pull)
                                r.Skipped++;
                                continue;
                            }

                            if (table == "logs" && values.TryGetValue("name", out object nm))
                                values["name"] = FreeLogName(Convert.ToString(nm), timeId, fromMachine, tx);

                            // Unreadable carried fields from an older version: what is here is kept.
                            if (table == "qso" && values.TryGetValue("extra_adif", out object spoiled) && IsSpoiledCarriedAdif(spoiled))
                            {
                                if (localId.HasValue) values.Remove("extra_adif"); else values["extra_adif"] = DBNull.Value;
                            }

                            if (tie)
                            {
                                // the same time on both sides: settled field by field, the same way on both computers
                                Dictionary<string, object> mineNow = RowValues(table, localId.Value, tx);
                                bool differs = false;
                                foreach (string k in values.Keys.ToList())
                                {
                                    if (k == "log_id" || k == "source_qso_id" || k == "copy_target_log_id") { values.Remove(k); continue; }
                                    mineNow.TryGetValue(k, out object have);
                                    object got = values[k];
                                    object pick = theyWinTies ? (IsEmptySyncValue(got) ? have : got) : (IsEmptySyncValue(have) ? got : have);
                                    if (!SameSyncValue(pick, have)) differs = true;
                                    values[k] = pick ?? DBNull.Value;
                                }
                                // a joined log keeps the copy target it has here
                                if (table == "logs" && copyTargets.Count > 0 && copyTargets[copyTargets.Count - 1].Key == -1)
                                    copyTargets.RemoveAt(copyTargets.Count - 1);
                                if (!differs) { r.Older++; continue; }
                            }

                            // It travels as plain text and is squeezed again here.
                            if (table == "qso" && values.TryGetValue("extra_adif", out object carried))
                                values["extra_adif"] = PackCarriedAdif(carried);

                            long rowId;
                            if (localId.HasValue)
                            {
                                rowId = localId.Value;
                                if (table == "qso" && LogIdOfQso(rowId, tx) == ActiveLogId) r.ActiveLogTouched = true;
                                var keys = values.Keys.ToList();
                                using (var cmd = new SQLiteCommand(
                                    "UPDATE " + table + " SET " + string.Join(", ", keys.Select((k, i) => "[" + k + "] = @p" + i)) +
                                    " WHERE Id = @id", con, tx))
                                {
                                    for (int i = 0; i < keys.Count; i++) cmd.Parameters.AddWithValue("@p" + i, values[keys[i]]);
                                    cmd.Parameters.AddWithValue("@id", rowId);
                                    cmd.ExecuteNonQuery();
                                }
                            }
                            else
                            {
                                values["sync_id"] = l.Id;
                                var keys = values.Keys.ToList();
                                using (var cmd = new SQLiteCommand(
                                    "INSERT INTO " + table + " (" + string.Join(", ", keys.Select(k => "[" + k + "]")) + ") VALUES (" +
                                    string.Join(", ", keys.Select((k, i) => "@p" + i)) + "); SELECT last_insert_rowid();", con, tx))
                                {
                                    for (int i = 0; i < keys.Count; i++) cmd.Parameters.AddWithValue("@p" + i, values[keys[i]]);
                                    rowId = Convert.ToInt64(cmd.ExecuteScalar());
                                }
                            }
                            if (table == "qso" && values.TryGetValue("log_id", out object lidNow) && Convert.ToInt64(lidNow) == ActiveLogId) r.ActiveLogTouched = true;
                            if (table == "logs" && copyTargets.Count > 0 && copyTargets[copyTargets.Count - 1].Key == -1)
                                copyTargets[copyTargets.Count - 1] = new KeyValuePair<long, string>(rowId, copyTargets[copyTargets.Count - 1].Value);
                            NoteSyncTime(timeId, l.At, tx);
                            r.Applied++;
                        }
                        // The computer's trouble, not the line's (a full disk): the whole batch is undone, and
                        // the same lines are read again the next minute.
                        catch (Exception ex) when (!IsDatabaseTrouble(ex))
                        {
                            Log.Warn("Sync: a change from " + fromMachine + " could not be made, it is kept and tried again at the next start - " + ex.Message);
                            l.Failed = true;
                            r.NoLog.Add(l);
                            r.Skipped++;
                            // its copy target must not go to the next log in the batch
                            if (copyTargets.Count > 0 && copyTargets[copyTargets.Count - 1].Key == -1)
                                copyTargets.RemoveAt(copyTargets.Count - 1);
                        }
                    }

                    foreach (var ct in copyTargets)
                    {
                        if (ct.Key <= 0) continue;
                        long? target = LocalIdOfSync("logs", ct.Value, tx);
                        using (var cmd = new SQLiteCommand("UPDATE logs SET copy_target_log_id = @t WHERE Id = @id", con, tx))
                        {
                            cmd.Parameters.AddWithValue("@t", target.HasValue ? (object)target.Value : DBNull.Value);
                            cmd.Parameters.AddWithValue("@id", ct.Key);
                            cmd.ExecuteNonQuery();
                        }
                    }

                    // no echo: what was just written came from the diary, it does not go back into one
                    using (var cmd = new SQLiteCommand("DELETE FROM sync_journal WHERE seq > @s", con, tx))
                    {
                        cmd.Parameters.AddWithValue("@s", seqBefore);
                        cmd.ExecuteNonQuery();
                    }
                    tx.Commit();
                }
            }
            return r;
        }

        private static bool IsDatabaseTrouble(Exception ex)
        {
            if (ex is OutOfMemoryException) return true;
            if (!(ex is SQLiteException sq)) return false;
            switch ((SQLiteErrorCode)((int)sq.ResultCode & 0xFF))   // without the extended part
            {
                case SQLiteErrorCode.Full:
                case SQLiteErrorCode.IoErr:
                case SQLiteErrorCode.Busy:
                case SQLiteErrorCode.Locked:
                case SQLiteErrorCode.NoMem:
                case SQLiteErrorCode.ReadOnly:
                case SQLiteErrorCode.CantOpen:
                case SQLiteErrorCode.Corrupt:
                case SQLiteErrorCode.NotADb:
                    return true;
                default:
                    return false;
            }
        }

        // The columns another computer's line may fill, each with what "left out" means for it: the
        // column's own default if it has one, else "" for a text column, 0 for a number that may not be
        // empty (NOT NULL), NULL for any other.
        private Dictionary<string, object> SyncColumns(string table)
        {
            var cols = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = new SQLiteCommand("SELECT name, type, \"notnull\", dflt_value FROM pragma_table_info('" + table + "')", con))
            using (var rdr = cmd.ExecuteReader())
                while (rdr.Read())
                {
                    string name = rdr.GetString(0);
                    if (name == "Id" || name == "sync_id") continue;
                    string type = (rdr.IsDBNull(1) ? "" : rdr.GetString(1)).ToLowerInvariant();
                    bool text = type.Contains("char") || type.Contains("text") || type.Contains("clob");
                    bool notNull = !rdr.IsDBNull(2) && Convert.ToInt64(rdr.GetValue(2)) != 0;
                    string dflt = rdr.IsDBNull(3) ? null : Convert.ToString(rdr.GetValue(3)).Trim();
                    object empty = text ? (object)string.Empty : notNull ? (object)0L : null;
                    if (!string.IsNullOrEmpty(dflt) && !dflt.StartsWith("(") && !dflt.Equals("NULL", StringComparison.OrdinalIgnoreCase))
                    {
                        if (dflt.Length >= 2 && dflt[0] == '\'' && dflt[dflt.Length - 1] == '\'')
                            empty = dflt.Substring(1, dflt.Length - 2).Replace("''", "'");
                        else if (long.TryParse(dflt, NumberStyles.Integer, CultureInfo.InvariantCulture, out long ln)) empty = ln;
                        else if (double.TryParse(dflt, NumberStyles.Float, CultureInfo.InvariantCulture, out double db)) empty = db;
                    }
                    cols[name] = empty;
                }
            return cols;
        }

        // The row here with this sync id - its own, or another computer's id for it (sync_alias).
        private long? LocalIdOfSync(string table, string syncId, SQLiteTransaction tx)
        {
            if (string.IsNullOrEmpty(syncId)) return null;
            using (var cmd = new SQLiteCommand("SELECT Id FROM " + table + " WHERE sync_id = @s", con, tx))
            {
                cmd.Parameters.AddWithValue("@s", syncId);
                object o = cmd.ExecuteScalar();
                if (o != null && o != DBNull.Value) return Convert.ToInt64(o);
            }
            using (var cmd = new SQLiteCommand(
                "SELECT a.row_id FROM sync_alias a JOIN " + table + " t ON t.Id = a.row_id WHERE a.sync_id = @s AND a.kind = @k", con, tx))
            {
                cmd.Parameters.AddWithValue("@s", syncId);
                cmd.Parameters.AddWithValue("@k", table);
                object o = cmd.ExecuteScalar();
                return o == null || o == DBNull.Value ? (long?)null : Convert.ToInt64(o);
            }
        }

        private string SyncIdOfRow(string table, long id, SQLiteTransaction tx)
        {
            using (var cmd = new SQLiteCommand("SELECT sync_id FROM " + table + " WHERE Id = @i", con, tx))
            {
                cmd.Parameters.AddWithValue("@i", id);
                object o = cmd.ExecuteScalar();
                return o == null || o == DBNull.Value ? null : o.ToString();
            }
        }

        private void AddSyncAlias(string syncId, string table, long rowId, SQLiteTransaction tx)
        {
            using (var cmd = new SQLiteCommand("INSERT OR REPLACE INTO sync_alias (sync_id, kind, row_id) VALUES (@s, @k, @r)", con, tx))
            {
                cmd.Parameters.AddWithValue("@s", syncId);
                cmd.Parameters.AddWithValue("@k", table);
                cmd.Parameters.AddWithValue("@r", rowId);
                cmd.ExecuteNonQuery();
            }
        }

        // A log here with the name the arriving log has: the same log (see ApplySyncLines).
        private long? SameNamedLog(Dictionary<string, object> fields, SQLiteTransaction tx)
        {
            if (!fields.TryGetValue("name", out object n) || n == null) return null;
            string name = Convert.ToString(n).Trim();
            if (name.Length == 0) return null;
            using (var cmd = new SQLiteCommand("SELECT Id FROM logs WHERE trim(name) = @n COLLATE NOCASE ORDER BY Id LIMIT 1", con, tx))
            {
                cmd.Parameters.AddWithValue("@n", name);
                object o = cmd.ExecuteScalar();
                return o == null || o == DBNull.Value ? (long?)null : Convert.ToInt64(o);
            }
        }

        // A QSO in the same log here that the duplicate rule calls the same as the arriving one, and that
        // is not already the match for another computer's QSO; null if none.
        //
        // BY THE CALLSIGN, NOT THROUGH THE WHOLE LOG (2026-12-24). It read every QSO of the log for each
        // arriving one: 1,000 QSOs took 4 minutes on a laptop, and longer with every one that came in.
        // idx_qso_dx_trim and idx_sync_alias_row answer it at once, with the same rows in the same order.
        // The + keeps SQLite from choosing the index on log_id, which is the slow way.
        // Not a constant, so that the test can put the old search back and compare (SyncSearchTests).
        internal static string SameQsoSql =
            "SELECT Id, dx_callsign, date, time, band, mode, my_callsign, submode FROM qso WHERE +log_id = @l AND trim(dx_callsign) = @c COLLATE NOCASE " +
            "AND NOT EXISTS (SELECT 1 FROM sync_alias a WHERE a.kind = 'qso' AND a.row_id = qso.Id) ORDER BY Id";

        private long? SameQsoHere(Dictionary<string, object> fields, SQLiteTransaction tx)
        {
            long? lid = fields.TryGetValue("log", out object ls) ? LocalIdOfSync("logs", Convert.ToString(ls), tx) : null;
            if (!lid.HasValue) return null;
            Func<string, string> F = k => fields.TryGetValue(k, out object v) && v != null ? Convert.ToString(v) : "";
            var arriving = new QSO { DXCall = F("dx_callsign"), Date = F("date"), Time = F("time"), Band = F("band"), Mode = F("mode"), SUBMode = F("submode"), MyCall = F("my_callsign") };
            string want = MatchKey(arriving);
            if (want == null) return null;
            var same = new List<QSO>();
            using (var cmd = new SQLiteCommand(SameQsoSql, con, tx))
            {
                cmd.Parameters.AddWithValue("@l", lid.Value);
                cmd.Parameters.AddWithValue("@c", F("dx_callsign").Trim());
                using (var rdr = cmd.ExecuteReader())
                    while (rdr.Read())
                    {
                        Func<int, string> T = i => rdr.IsDBNull(i) ? "" : Convert.ToString(rdr.GetValue(i));
                        var q = new QSO { id = rdr.GetInt32(0), DXCall = T(1), Date = T(2), Time = T(3), Band = T(4), Mode = T(5), MyCall = T(6), SUBMode = T(7) };
                        if (MatchKey(q) == want) same.Add(q);
                    }
            }
            return QSO.SameContact(arriving, same)?.id;
        }

        private Dictionary<string, object> RowValues(string table, long id, SQLiteTransaction tx)
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = new SQLiteCommand("SELECT * FROM " + table + " WHERE Id = @i", con, tx))
            {
                cmd.Parameters.AddWithValue("@i", id);
                using (var rdr = cmd.ExecuteReader())
                    if (rdr.Read())
                        for (int i = 0; i < rdr.FieldCount; i++) d[rdr.GetName(i)] = rdr.IsDBNull(i) ? null
                            : rdr.GetName(i) == "extra_adif" ? UnpackCarriedAdif(CarriedValue(rdr, i)) : rdr.GetValue(i);
            }
            return d;
        }

        private static bool IsEmptySyncValue(object v)
        {
            return v == null || v == DBNull.Value || (v is string s && s.Trim().Length == 0);
        }

        private static bool SameSyncValue(object a, object b)
        {
            if (IsEmptySyncValue(a) && IsEmptySyncValue(b)) return true;
            if (IsEmptySyncValue(a) || IsEmptySyncValue(b)) return false;
            return Convert.ToString(a, System.Globalization.CultureInfo.InvariantCulture)
                == Convert.ToString(b, System.Globalization.CultureInfo.InvariantCulture);
        }

        private long LogIdOfQso(long qsoId, SQLiteTransaction tx)
        {
            using (var cmd = new SQLiteCommand("SELECT log_id FROM qso WHERE Id = @i", con, tx))
            {
                cmd.Parameters.AddWithValue("@i", qsoId);
                object o = cmd.ExecuteScalar();
                return o == null || o == DBNull.Value ? 0 : Convert.ToInt64(o);
            }
        }

        // The last change this computer knows of for the row: one noted in sync_row_at, or one made here
        // and still waiting in the journal for the diary. null = none known.
        private string LocalSyncTime(string kind, string syncId, long? localId, long seqBefore, SQLiteTransaction tx)
        {
            string at = null;
            using (var cmd = new SQLiteCommand("SELECT at_utc FROM sync_row_at WHERE sync_id = @s", con, tx))
            {
                cmd.Parameters.AddWithValue("@s", syncId);
                object o = cmd.ExecuteScalar();
                if (o != null && o != DBNull.Value) at = o.ToString();
            }
            using (var cmd = new SQLiteCommand(
                "SELECT max(at_utc) FROM sync_journal WHERE seq <= @q AND kind = @k AND (row_id = @r OR sync_id = @s)", con, tx))
            {
                cmd.Parameters.AddWithValue("@q", seqBefore);
                cmd.Parameters.AddWithValue("@k", kind);
                cmd.Parameters.AddWithValue("@r", localId.HasValue ? (object)localId.Value : DBNull.Value);
                cmd.Parameters.AddWithValue("@s", syncId);
                object o = cmd.ExecuteScalar();
                if (o != null && o != DBNull.Value && (at == null || string.CompareOrdinal(o.ToString(), at) > 0)) at = o.ToString();
            }
            return at;
        }

        // A name no OTHER log here has: the one given, or "<name> (<computer>)", then "... 2", "... 3".
        private string FreeLogName(string name, string syncId, string fromMachine, SQLiteTransaction tx)
        {
            string tryName = name;
            for (int n = 1; n < 100; n++)
            {
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM logs WHERE name = @n COLLATE NOCASE AND sync_id IS NOT @s", con, tx))
                {
                    cmd.Parameters.AddWithValue("@n", tryName);
                    cmd.Parameters.AddWithValue("@s", syncId);
                    if (Convert.ToInt64(cmd.ExecuteScalar()) == 0) return tryName;
                }
                tryName = name + " (" + fromMachine + (n > 1 ? " " + n : "") + ")";
            }
            return name + " " + syncId;
        }

        // DeleteLog's work, inside the caller's transaction.
        private void DeleteLogRows(long id, SQLiteTransaction tx)
        {
            Exec("UPDATE logs SET copy_target_log_id = NULL WHERE copy_target_log_id = @id", tx, id);
            Exec("DELETE FROM [qso_fix] WHERE [qso_id] IN (SELECT Id FROM qso WHERE log_id = @id)", tx, id);
            Exec("DELETE FROM qso WHERE log_id = @id", tx, id);
            Exec("DELETE FROM logs WHERE Id = @id", tx, id);
        }

        private void Exec(string sql, SQLiteTransaction tx, long id)
        {
            using (var cmd = new SQLiteCommand(sql, con, tx))
            {
                cmd.Parameters.AddWithValue("@id", id);
                cmd.ExecuteNonQuery();
            }
        }

        private void EnsureLogIdIndex()
        {
            try
            {
                using (var cmd = new SQLiteCommand("CREATE INDEX IF NOT EXISTS idx_qso_log_id ON qso(log_id)", con))
                    cmd.ExecuteNonQuery();

                // THE COPY-TO-LOG LINK, and the reason the Log Fixer appeared to hang. Update() asks
                // "which rows are copies of this one?" for EVERY QSO it writes, and without an index
                // that question is a full scan of the qso table. Measured on this operator's 37,837-QSO
                // database: 100 of those lookups took 13 seconds, so fixing 3,292 QSOs spent about
                // SEVEN MINUTES in that one query before a single row was written. With the index the
                // same 3,292 lookups take 0.72 seconds, and building it costs 165 ms, once.
                using (var cmd = new SQLiteCommand(
                    "CREATE INDEX IF NOT EXISTS idx_qso_source_qso_id ON qso(source_qso_id)", con))
                    cmd.ExecuteNonQuery();

                // WHICH CALLSIGNS EACH LOG HOLDS - the question behind "may this log hold a QSO made as
                // 4X6ZZ?", asked by the Log Manager for every log at once, by the callsign guard on the
                // main window, and by the copy-target lists. Without it every one of those is a scan of
                // the whole qso table (and the Log Manager's DISTINCT builds a temporary tree on top of
                // it) - the operator opened the Log Manager and waited. The index covers both columns,
                // so the answer is read from the index alone and the table is never touched.
                using (var cmd = new SQLiteCommand(
                    "CREATE INDEX IF NOT EXISTS idx_qso_log_mycall ON qso(log_id, my_callsign)", con))
                    cmd.ExecuteNonQuery();

                // ── THE THREE QUESTIONS THIS PROGRAM ASKS MOST ────────────────────────────────
                //
                // Measured on this operator's 37,984-QSO database, before and after, with
                // EXPLAIN QUERY PLAN read for each:
                //
                //   open the log (28,454 QSOs)   1043 ms -> 444 ms   the sort disappears
                //   every QSO with one callsign    96 ms ->   0 ms   was a full table scan
                //   count confirmed by a service   95 ms ->   2 ms   was a full table scan
                //
                // Building all of them costs 925 ms, once. A thousand inserts inside a transaction
                // still take 17 ms with them in place, so the write side is not measurably worse.
                //
                // 1. The log is ALWAYS read as "this log, newest first". log_id alone finds the rows
                //    but leaves SQLite to sort them - "USE TEMP B-TREE FOR ORDER BY", the whole sort
                //    built in memory on every log open. With the date and time in the index the rows
                //    come out already in order.
                using (var cmd = new SQLiteCommand(
                    "CREATE INDEX IF NOT EXISTS idx_qso_log_date ON qso(log_id, date DESC, time DESC)", con))
                    cmd.ExecuteNonQuery();

                // 2. "What else have I worked this station on?" - the dup check, the unmatched-
                //    confirmations report, the callsign history. COLLATE NOCASE must be on the INDEX
                //    too: the queries compare that way, and an index with a different collation is
                //    simply not used.
                using (var cmd = new SQLiteCommand(
                    "CREATE INDEX IF NOT EXISTS idx_qso_dx_callsign ON qso(dx_callsign COLLATE NOCASE)", con))
                    cmd.ExecuteNonQuery();

                //    The same for a sync, which compares without the spaces around the callsign (SameQsoSql).
                using (var cmd = new SQLiteCommand(
                    "CREATE INDEX IF NOT EXISTS idx_qso_dx_trim ON qso(trim(dx_callsign) COLLATE NOCASE)", con))
                    cmd.ExecuteNonQuery();

                // 3. "How many are confirmed?" - asked once per service every time Statistics opens or
                //    a check finishes. PARTIAL indexes (WHERE ... = 1): they hold only the confirmed
                //    rows, so five of them together are far smaller than one ordinary index, and each
                //    is used only by the query whose WHERE clause matches its own - which is exactly
                //    the query it exists for.
                foreach (string service in new[] { "lotw", "qrz", "eqsl", "clublog", "paper" })
                    using (var cmd = new SQLiteCommand(
                        "CREATE INDEX IF NOT EXISTS idx_qso_" + service + "_rcvd ON qso(log_id) "
                        + "WHERE " + service + "_qsl_rcvd = 1", con))
                        cmd.ExecuteNonQuery();

                // 4. "Is there a QSO left without an entity number?" - asked at EVERY startup by
                //    BackfillEntityCodes, and until this index existed the answer cost a read of every
                //    QSO in the database. Measured on the operator's own machine: 4,711 ms to find
                //    NOTHING, on every start, while holding the database lock - so the window's next
                //    question (the log name for the title bar) waited that long too. It was a quarter
                //    of a twenty-second startup, spent proving there was no work to do.
                //
                //    PARTIAL, like the five above: it holds only the rows that still need a number,
                //    which after the first fill is none at all - an empty index, instantly answered,
                //    and it still catches any new QSO that arrives without one.
                using (var cmd = new SQLiteCommand(
                    "CREATE INDEX IF NOT EXISTS idx_qso_dxcc_missing ON qso(Id) WHERE dxcc IS NULL", con))
                    cmd.ExecuteNonQuery();

                // 5. "How many are waiting to upload, and which?" - asked NINE times for every QSO saved
                //    with F1, to refresh the Tools menu counts and the upload states in memory
                //    (GetPending*Count, GetQsoIdsByUploadStatus). The old one-column status indexes
                //    are not used for it: SQLite picks log_id and then reads every row of the log.
                //    Measured on the operator's 28,580-QSO log: 115 ms per question, about 1 s per
                //    save; with (log_id, status) 0.1 ms. Built once - about 6 s on his 400 MB file.
                //    Each in its own try: a database from before one of these columns existed must
                //    not stop the others being built.
                foreach (string service in new[] { "lotw", "qrz", "eqsl", "clublog" })
                {
                    try
                    {
                        using (var cmd = new SQLiteCommand(
                            "CREATE INDEX IF NOT EXISTS idx_qso_log_" + service + "_status ON qso(log_id, "
                            + service + "_status)", con))
                            cmd.ExecuteNonQuery();
                    }
                    catch (Exception ex) { Log.Swallow(ex); }
                }
            }
            catch (Exception ex) { Log.Swallow(ex); }   // an index is an optimization only; never block startup on it
        }

        // Adds the lotw_status column the first time the user runs a build that has the LoTW upload
        // feature. Existing rows are back-filled to 1 ("already handled") so upgrading does NOT
        // suddenly queue the user's whole historical log for upload to LoTW.
        private void AddLotwColumns()
        {
            string check = "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'lotw_status'";
            using (var cmd = new SQLiteCommand(check, con))
            {
                int colCount = Convert.ToInt32(cmd.ExecuteScalar());
                if (colCount == 0)
                {
                    using (var alter = new SQLiteCommand("ALTER TABLE qso ADD COLUMN [lotw_status] INTEGER NOT NULL DEFAULT 0", con))
                        alter.ExecuteNonQuery();
                    using (var backfill = new SQLiteCommand("UPDATE qso SET lotw_status = 1", con))
                        backfill.ExecuteNonQuery();
                    SchemaHasChanged = true;
                }
            }
        }

        // LoTW CONFIRMATION columns, separate from lotw_status.
        //
        // lotw_status says whether WE uploaded the QSO; these say whether the other station confirmed
        // it. A QSO can sit uploaded for years and never be confirmed, so the two cannot share a field.
        // New rows default to 0 = unconfirmed, and stay that way until a LoTW download says otherwise -
        // no back-fill, because "we don't know yet" is the honest starting state here.
        private void AddLotwConfirmationColumns()
        {
            try
            {
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'lotw_qsl_rcvd'", con))
                {
                    if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                    {
                        using (var alter = new SQLiteCommand(
                            "ALTER TABLE qso ADD COLUMN [lotw_qsl_rcvd] INTEGER NOT NULL DEFAULT 0", con))
                            alter.ExecuteNonQuery();
                        SchemaHasChanged = true;
                    }
                }
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'lotw_qsl_rdate'", con))
                {
                    if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                    {
                        using (var alter = new SQLiteCommand(
                            "ALTER TABLE qso ADD COLUMN [lotw_qsl_rdate] nvarchar(20) NULL", con))
                            alter.ExecuteNonQuery();
                        SchemaHasChanged = true;
                    }
                }
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'lotw_deleted_entity'", con))
                {
                    if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                    {
                        using (var alter = new SQLiteCommand(
                            "ALTER TABLE qso ADD COLUMN [lotw_deleted_entity] INTEGER NOT NULL DEFAULT 0", con))
                            alter.ExecuteNonQuery();
                        SchemaHasChanged = true;
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The QRZ.com confirmation columns, parallel to the LoTW ones. Kept separate because QRZ's
        // "confirmed" is a different, broader set than LoTW's, so a QSO can carry one tick and not the
        // other. Idempotent - each ALTER runs only if the column is missing.
        private void AddQrzConfirmationColumns()
        {
            try
            {
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'qrz_qsl_rcvd'", con))
                {
                    if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                    {
                        using (var alter = new SQLiteCommand(
                            "ALTER TABLE qso ADD COLUMN [qrz_qsl_rcvd] INTEGER NOT NULL DEFAULT 0", con))
                            alter.ExecuteNonQuery();
                        SchemaHasChanged = true;
                    }
                }
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'qrz_qsl_rdate'", con))
                {
                    if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                    {
                        using (var alter = new SQLiteCommand(
                            "ALTER TABLE qso ADD COLUMN [qrz_qsl_rdate] nvarchar(20) NULL", con))
                            alter.ExecuteNonQuery();
                        SchemaHasChanged = true;
                    }
                }
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'qrz_deleted_entity'", con))
                {
                    if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                    {
                        using (var alter = new SQLiteCommand(
                            "ALTER TABLE qso ADD COLUMN [qrz_deleted_entity] INTEGER NOT NULL DEFAULT 0", con))
                            alter.ExecuteNonQuery();
                        SchemaHasChanged = true;
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The eQSL confirmation columns, parallel to the LoTW/QRZ ones. eQSL is a third, independent
        // confirmation universe, so a QSO can carry any combination of the three ticks. Idempotent.
        private void AddEqslConfirmationColumns()
        {
            try
            {
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'eqsl_qsl_rcvd'", con))
                {
                    if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                    {
                        using (var alter = new SQLiteCommand(
                            "ALTER TABLE qso ADD COLUMN [eqsl_qsl_rcvd] INTEGER NOT NULL DEFAULT 0", con))
                            alter.ExecuteNonQuery();
                        SchemaHasChanged = true;
                    }
                }
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'eqsl_qsl_rdate'", con))
                {
                    if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                    {
                        using (var alter = new SQLiteCommand(
                            "ALTER TABLE qso ADD COLUMN [eqsl_qsl_rdate] nvarchar(20) NULL", con))
                            alter.ExecuteNonQuery();
                        SchemaHasChanged = true;
                    }
                }
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'eqsl_deleted_entity'", con))
                {
                    if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                    {
                        using (var alter = new SQLiteCommand(
                            "ALTER TABLE qso ADD COLUMN [eqsl_deleted_entity] INTEGER NOT NULL DEFAULT 0", con))
                            alter.ExecuteNonQuery();
                        SchemaHasChanged = true;
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The Club Log confirmation columns, parallel to the LoTW/QRZ/eQSL ones. Club Log is a fourth,
        // independent confirmation universe (getadif.php QSL_RCVD = Y/V), so a QSO can carry any
        // combination of the four ticks. Idempotent.
        private void AddClublogConfirmationColumns()
        {
            try
            {
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'clublog_qsl_rcvd'", con))
                {
                    if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                    {
                        using (var alter = new SQLiteCommand(
                            "ALTER TABLE qso ADD COLUMN [clublog_qsl_rcvd] INTEGER NOT NULL DEFAULT 0", con))
                            alter.ExecuteNonQuery();
                        SchemaHasChanged = true;
                    }
                }
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'clublog_qsl_rdate'", con))
                {
                    if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                    {
                        using (var alter = new SQLiteCommand(
                            "ALTER TABLE qso ADD COLUMN [clublog_qsl_rdate] nvarchar(20) NULL", con))
                            alter.ExecuteNonQuery();
                        SchemaHasChanged = true;
                    }
                }
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'clublog_deleted_entity'", con))
                {
                    if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                    {
                        using (var alter = new SQLiteCommand(
                            "ALTER TABLE qso ADD COLUMN [clublog_deleted_entity] INTEGER NOT NULL DEFAULT 0", con))
                            alter.ExecuteNonQuery();
                        SchemaHasChanged = true;
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The Paper QSL confirmation column - a single manual flag (1 = the operator received this QSO's
        // paper card by post). No date / deleted-entity columns: it is hand-marked, not downloaded, so
        // there is no service-supplied confirmation date or DXCC code to store. Idempotent.
        private void AddPaperConfirmationColumn()
        {
            try
            {
                using (var cmd = new SQLiteCommand(
                    "SELECT count(*) FROM pragma_table_info('qso') WHERE name = 'paper_qsl_rcvd'", con))
                {
                    if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                    {
                        using (var alter = new SQLiteCommand(
                            "ALTER TABLE qso ADD COLUMN [paper_qsl_rcvd] INTEGER NOT NULL DEFAULT 0", con))
                            alter.ExecuteNonQuery();
                        SchemaHasChanged = true;
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ── importing a file the log already holds ────────────────────────
        //
        // Splits a freshly parsed ADIF against the QSOs a log already has: records that match a QSO in the
        // log COMPLETE it (filling only what is empty), and the ones that match nothing are handed back to
        // be inserted as new QSOs.
        //
        // This is what makes re-importing the same file safe, and it is the whole answer to a problem
        // HolyLogger created for itself. Until 8.8.4 the importer kept about a third of an ADIF file and
        // dropped the rest - on a real 28,366-QSO Log4OM export, 64% of the bytes, including the ARRL award
        // credits and the counties a USA-CA chase is built on. Those QSOs are already in people's logs, and
        // the only copy of the missing fields is the operator's original file. Asking them to import it
        // again used to mean doubling their log; now it simply completes it.
        //
        // It also protects the operator who imported once and has been logging here ever since: their newer
        // QSOs are not in the file, so nothing in this pass can touch them.
        //
        // Matching is on the four things that identify a contact - callsign, date, band, mode - with the
        // time used only to choose between several contacts with the same station on the same band and mode
        // that day. Measured against a real 28,366-QSO log: 28,197 records identify a QSO outright, 169
        // share a key with another, and none of those were inseparable by time.
        // WHAT A MERGE DID TO ONE QSO THE LOG ALREADY HELD.
        //
        // The completion pass writes into empty columns of contacts that are already stored, and
        // afterwards those contacts look exactly as though they always held the values. Nothing else in
        // the program can tell that a QSL date, a county or a contest name arrived from a file half an
        // hour ago - which makes a bad file quietly editing good QSOs impossible to notice, let alone
        // undo. So the merge says what it touched, field by field.
        // EVERYTHING ONE IMPORT CHANGED, kept so it can be put back.
        //
        // An import does two things to a log that already holds QSOs: it ADDS rows, and it FILLS empty
        // fields on rows that were already there. Both are undoable exactly, and neither needs the old
        // values kept:
        //
        //   added rows  - the Id of each one, noted by InsertBatch. "Everything above the high-water mark" is
        //                 NOT it (2026-12-27): a QSO logged, or synced from the other computer, while the
        //                 import ran is up there too, and Stop deleted it. The mark is only for Replace: what
        //                 is at or below it are the log's old QSOs.
        //   filled fields - the merge only ever writes into a field that is EMPTY. So putting one back
        //                 means emptying it again; the old value was nothing, and nothing needs storing.
        //
        // Which fields were filled is kept as one BIT PER COLUMN rather than a list of names: a big
        // merge touches tens of thousands of QSOs, and this program has run out of memory on an import
        // before now. Twelve bytes a QSO, whatever it filled.
        public sealed class ImportUndo
        {
            public long LogId;
            // The largest QSO Id the log held BEFORE the import.
            public long HighWaterQsoId = -1;
            internal readonly List<long> AddedIds = new List<long>();
            public int AddedQsoCount { get { return AddedIds.Count; } }

            internal readonly List<long> FilledIds = new List<long>();
            internal readonly List<int> FilledColumns = new List<int>();

            public int FilledQsoCount { get { return FilledIds.Count; } }

            internal void NoteFill(long id, int columnBits)
            {
                if (columnBits == 0) return;
                FilledIds.Add(id);
                FilledColumns.Add(columnBits);
            }

            // COMMENTS THE IMPORT CHANGED on QSOs the log already held - the one field it may write over
            // rather than only fill, because the operator chose it. So the OLD text is kept, to put back.
            internal readonly List<long> CommentIds = new List<long>();
            internal readonly List<string> OldComments = new List<string>();

            public void NoteComment(long id, string oldComment)
            {
                CommentIds.Add(id);
                OldComments.Add(oldComment ?? string.Empty);
            }
        }

        // The columns the merge can fill, in the bit order ImportUndo records them in. The UPDATE in
        // CompleteExistingQsos writes these and only these - the two lists have to stay in step, and
        // they sit a few lines apart for that reason.
        private static readonly string[] MergeFillColumns =
        {
            "extra_adif", "state", "iota", "sota_ref", "pota_ref", "wwff_ref", "sig", "sig_info",
            "credit_granted", "cnty", "qsl_via", "qsl_rdate", "qsl_sent", "contest_id", "time_off",
            // notes is LAST, and new columns go after it: the bit a column sits on is its place in this
            // list, and an undo record written before today names the old places. Appending leaves every
            // one of them where it was; inserting would make an old undo clear the wrong column.
            "date_off", "qth", "notes",
            // MY_WWFF_REF, after notes as the rule above says.
            "my_wwff_ref",
            // MY_POTA_REF, after my_wwff_ref for the same reason.
            "my_pota_ref"
        };

        private static readonly string[] ConfirmationServices = { "lotw", "eqsl", "qrz", "clublog" };

        // TWO COPIES BECOME ONE: "keep" takes the comment chosen for the group and every detail it does not
        // have from the copies that are about to be deleted. The caller deletes them after this, and must NOT
        // delete them when this throws: they still hold what was not moved.
        public void JoinDuplicates(DupGroup group, IEnumerable<QSO> leaving)
        {
            QSO keep = group.Keep;
            var copies = leaving.Where(q => q != null && !ReferenceEquals(q, keep)).ToList();

            string comment = (group.ChosenComment ?? string.Empty).Trim();
            if (comment.Length > 0) keep.Comment = comment;
            foreach (QSO copy in copies) DuplicateJoin.Fill(keep, copy);

            // Row to row, for the columns Update does not write - the carried ADIF is not even in memory.
            string from = "(SELECT c.{0} FROM qso c WHERE c.Id = @from)";
            var set = MergeFillColumns.Concat(ConfirmationServices.Select(s => s + "_qsl_rdate")).Concat(new[] { "qrz_logid" })
                .Select(c => c + " = CASE WHEN " + (c == "extra_adif" ? NoCarriedAdifSql : "(" + c + " IS NULL OR " + c + " = '')")
                             + " THEN " + string.Format(from, c) + " ELSE " + c + " END").ToList();
            foreach (string s in ConfirmationServices)
            {
                string confirmed = string.Format(from, s + "_qsl_rcvd") + " = 1", status = string.Format(from, s + "_status");
                set.Add(s + "_deleted_entity = CASE WHEN " + s + "_qsl_rcvd <> 1 AND " + confirmed + " THEN "
                        + string.Format(from, s + "_deleted_entity") + " ELSE " + s + "_deleted_entity END");
                set.Add(s + "_qsl_rcvd = CASE WHEN " + confirmed + " THEN 1 ELSE " + s + "_qsl_rcvd END");
                // as DuplicateJoin.UploadStatus: sent wins, then waiting
                set.Add(s + "_status = CASE WHEN " + s + "_status = 1 OR " + status + " = 1 THEN 1 WHEN " + status + " = 0 THEN 0 ELSE " + s + "_status END");
            }
            set.Add("paper_qsl_rcvd = CASE WHEN " + string.Format(from, "paper_qsl_rcvd") + " = 1 THEN 1 ELSE paper_qsl_rcvd END");

            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open)
                    throw new InvalidOperationException("The database is closed.");
                Update(keep);
                using (var cmd = new SQLiteCommand("UPDATE qso SET " + string.Join(", ", set) + " WHERE Id = @keep", con))
                    foreach (QSO copy in copies)
                    {
                        cmd.Parameters.Clear();
                        cmd.Parameters.Add(new SQLiteParameter("@from", (long)copy.id));
                        cmd.Parameters.Add(new SQLiteParameter("@keep", (long)keep.id));
                        cmd.ExecuteNonQuery();
                    }
            }
        }

        // THE KM SCORE OF A CONTEST LOG (Sukkot): the sum of every QSO's distance, each station counted
        // once per band. A duplicate is still logged, it just adds nothing - the first contact with
        // that station on that band is the one that counts. The callsign is compared WHOLE, stroke
        // and all: 4Z5SL/1 and 4Z5SL/2 are two stations (his rule), so CallsignIdentity is NOT used
        // here. A QSO with no distance (a grid was missing) adds nothing.
        public long ContestDistanceScore(long logId)
        {
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return 0;
                long total = 0;
                var counted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var cmd = new SQLiteCommand(
                    "SELECT dx_callsign, band, distance FROM qso WHERE log_id = ? ORDER BY date ASC, time ASC, Id ASC", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, logId));
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                        {
                            string key = Convert.ToString(rdr.GetValue(0)).Trim() + "|"
                                       + Convert.ToString(rdr.GetValue(1)).Trim();
                            if (!counted.Add(key)) continue;   // a duplicate: logged, not scored
                            if (rdr.IsDBNull(2)) continue;
                            long km;
                            if (long.TryParse(Convert.ToString(rdr.GetValue(2)), out km)) total += km;
                        }
                }
                return total;
            }
        }

        // The biggest QSO Id in a log, or 0 for a log with no QSOs. Taken before an import so a stopped
        // one can tell its own rows from the ones that were already there.
        public long MaxQsoId(long logId)
        {
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return -1;
                using (var cmd = new SQLiteCommand("SELECT IFNULL(MAX(Id), 0) FROM qso WHERE log_id = ?", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter(null, logId));
                    object o = cmd.ExecuteScalar();
                    return o == null || o == DBNull.Value ? -1 : Convert.ToInt64(o);
                }
            }
        }

        // PUTS THE LOG BACK AS IT WAS. One transaction: either the whole import is undone or none of it
        // is, which is the only promise worth making to somebody who pressed Stop.
        //
        // Returns the number of QSOs deleted. Throws nothing the caller has to handle - a failure leaves
        // the transaction unrolled and is reported, because telling an operator his log is untouched
        // when it is not would be worse than the import he stopped.
        public int UndoImport(ImportUndo undo, out int fieldsPutBack)
        {
            fieldsPutBack = 0;
            if (undo == null || undo.HighWaterQsoId < 0) return 0;

            BumpContentVersion();
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return 0;

                int deleted = 0;
                using (SQLiteTransaction tx = con.BeginTransaction())
                {
                    using (var del = new SQLiteCommand(
                        "DELETE FROM qso WHERE log_id = @log AND Id = @id", con, tx))
                    {
                        del.Parameters.Add(new SQLiteParameter("@log", undo.LogId));
                        del.Parameters.Add(new SQLiteParameter("@id"));
                        foreach (long id in undo.AddedIds)
                        {
                            del.Parameters["@id"].Value = id;
                            deleted += del.ExecuteNonQuery();
                        }
                    }

                    // ONE PREPARED STATEMENT PER COMBINATION OF COLUMNS, not per QSO. A file fills the
                    // same handful of fields on record after record, so a few statements serve tens of
                    // thousands of rows.
                    var byMask = new Dictionary<int, SQLiteCommand>();
                    try
                    {
                        for (int i = 0; i < undo.FilledIds.Count; i++)
                        {
                            int mask = undo.FilledColumns[i];
                            SQLiteCommand cmd;
                            if (!byMask.TryGetValue(mask, out cmd))
                            {
                                var sets = new List<string>();
                                for (int b = 0; b < MergeFillColumns.Length; b++)
                                    if ((mask & (1 << b)) != 0) sets.Add(MergeFillColumns[b] + " = ''");
                                if (sets.Count == 0) continue;
                                cmd = new SQLiteCommand(
                                    "UPDATE qso SET " + string.Join(", ", sets) + " WHERE Id = @id", con, tx);
                                cmd.Parameters.Add(new SQLiteParameter("@id"));
                                byMask[mask] = cmd;
                            }
                            cmd.Parameters["@id"].Value = undo.FilledIds[i];
                            if (cmd.ExecuteNonQuery() > 0) fieldsPutBack++;
                        }
                    }
                    finally
                    {
                        foreach (var c in byMask.Values) c.Dispose();
                    }

                    // The comments put back to what they said before, on the QSO and on any linked copy
                    // of it in another log - Update wrote both, so both are undone.
                    if (undo.CommentIds.Count > 0)
                    {
                        using (var cc = new SQLiteCommand(
                            "UPDATE qso SET comment = @c WHERE Id = @id OR source_qso_id = @id " +
                            "OR Id = (SELECT source_qso_id FROM qso WHERE Id = @id)", con, tx))
                        {
                            cc.Parameters.Add(new SQLiteParameter("@c"));
                            cc.Parameters.Add(new SQLiteParameter("@id"));
                            // Backwards, so a QSO changed twice ends on its first old text.
                            for (int i = undo.CommentIds.Count - 1; i >= 0; i--)
                            {
                                cc.Parameters["@c"].Value = undo.OldComments[i];
                                cc.Parameters["@id"].Value = undo.CommentIds[i];
                                if (cc.ExecuteNonQuery() > 0) fieldsPutBack++;
                            }
                        }
                    }

                    tx.Commit();
                }
                return deleted;
            }
        }

        // THE SECOND HALF OF A REPLACE, done at the END instead of the beginning.
        //
        // Replace used to empty the log the moment the operator chose it, before one record had been
        // read - so a file that turned out to be unreadable, an import that ran out of memory, or a
        // press of Stop left him with an empty log and an ADIF backup to re-import by hand.
        //
        // Now the new QSOs are added ALONGSIDE the old ones, and when the file is safely in, the old
        // ones - everything at or below the high-water mark - go in one statement. Until that moment
        // the log still holds every QSO it started with, so anything going wrong costs nothing.
        //
        // Returns how many old QSOs were removed.
        public int FinishReplace(long logId, long highWaterQsoId)
        {
            if (highWaterQsoId < 0) return 0;

            BumpContentVersion();
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return 0;
                using (SQLiteTransaction tx = con.BeginTransaction())
                using (var cmd = new SQLiteCommand(
                    "DELETE FROM qso WHERE log_id = @log AND Id <= @hw", con, tx))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@log", logId));
                    cmd.Parameters.Add(new SQLiteParameter("@hw", highWaterQsoId));
                    int gone = cmd.ExecuteNonQuery();
                    tx.Commit();
                    return gone;
                }
            }
        }

        // HOW A REPLACE ENDS (2026-12-26). When any part of the import failed, only a piece of the file is
        // in the log - so that piece is taken out again and the old QSOs stay. It used to go on and delete
        // them. Returns how many old QSOs were removed; throws if the log could not be settled either way.
        public int SettleReplace(ImportUndo undo, bool somethingFailed)
        {
            // Both halves below answer 0 for "could not", which here would pass for "done".
            if (undo == null || undo.HighWaterQsoId < 0)
                throw new InvalidOperationException("Where the log stood before the import is not known.");
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open)
                    throw new InvalidOperationException("The database is closed.");
                if (!somethingFailed) return FinishReplace(undo.LogId, undo.HighWaterQsoId);
                UndoImport(undo, out _);
                return 0;
            }
        }

        public class MergeNote
        {
            public string Call { get; set; }
            public string Date { get; set; }
            public string Time { get; set; }
            public string Band { get; set; }
            public string Mode { get; set; }
            // field name -> what was put in it. Empty for a record that matched two QSOs, where nothing
            // was written at all.
            public List<KeyValuePair<string, string>> Fields = new List<KeyValuePair<string, string>>();
        }

        // Above this many notes the merge stops collecting them. A re-import of a large log can complete
        // tens of thousands of QSOs, and a list of those is held in memory in a 32-bit process that has
        // run out of room on a big import before now. The COUNTS are never capped.
        private const int MaxMergeNotes = 20000;

        public List<QSO> CompleteExistingQsos(List<QSO> parsed, long logId, out int completed, out int ambiguous,
                                              Action<int> progress = null,
                                              List<MergeNote> filledNotes = null,
                                              List<MergeNote> ambiguousNotes = null,
                                              ImportUndo undo = null,
                                              List<KeyValuePair<QSO, QSO>> matched = null)
        {
            // matched: every record that turned out to be a QSO this log already holds, as (the QSO in
            // the log, the record from the file). The comment is not filled here - the importer compares
            // the two and asks the operator when they say different things.
            completed = 0; ambiguous = 0;
            var unmatched = new List<QSO>();
            if (parsed == null || parsed.Count == 0) return unmatched;

            ObservableCollection<QSO> existing = GetQSOsForLog(logId);
            if (existing == null || existing.Count == 0)
            {
                // Nothing to match against - an empty or brand-new log. Every record is new.
                unmatched.AddRange(parsed);
                return unmatched;
            }

            // call|date|band|mode -> the QSOs in the log that match it.
            var index = new Dictionary<string, List<QSO>>(StringComparer.OrdinalIgnoreCase);
            foreach (QSO q in existing)
            {
                if (q == null) continue;
                string k = MatchKey(q);
                if (k == null) continue;
                List<QSO> bucket;
                if (!index.TryGetValue(k, out bucket)) index[k] = bucket = new List<QSO>();
                bucket.Add(q);
            }

            int done = 0;
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open)
                {
                    unmatched.AddRange(parsed);
                    return unmatched;
                }

                // WHICH QSOs IN THIS LOG HAVE NO CARRIED ADIF OF THEIR OWN, asked of the database
                // rather than of the QSOs in memory.
                //
                // Every other field below is judged by IsEmpty(target.<field>), and for every other
                // field that is right. extra_adif is the exception: GetQSOsForLog deliberately does not
                // read it - it is the biggest column in the file and the log table never shows it - so
                // target.ExtraAdif is null on EVERY QSO here, and "was it empty before?" answered from
                // memory always says yes. The UPDATE itself is unharmed, because its CASE asks the
                // database the same question. The UNDO is not: it clears the columns the fill mask
                // names, so a QSO that already had carried ADIF was recorded as having been given it,
                // and undoing the import would have emptied the carried ADIF it came with.
                //
                // One query, ids only, taken BEFORE the transaction - which is exactly the state an
                // undo has to put back.
                // Asked whenever an undo OR the report needs it - both read the same answer, and the
                // report is collected on imports that record no undo.
                var emptyExtra = new HashSet<long>();
                if (undo != null || filledNotes != null)
                {
                    try
                    {
                        using (var ee = new SQLiteCommand(
                            "SELECT Id FROM qso WHERE log_id = @lid AND " + NoCarriedAdifSql, con))
                        {
                            ee.Parameters.AddWithValue("@lid", logId);
                            using (var rdr = ee.ExecuteReader())
                                while (rdr.Read()) emptyExtra.Add(Convert.ToInt64(rdr["Id"]));
                        }
                    }
                    // Best-effort, and it fails SAFE: an empty set means no QSO is recorded as having
                    // been given carried ADIF, so an undo puts back less than it might have - never
                    // more. Emptying a column that was full is the failure worth avoiding.
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }

                // Only ever writes into a column that is currently EMPTY, so anything the operator has
                // typed, corrected or downloaded since the first import survives untouched.
                const string sql =
                    "UPDATE qso SET " +
                    "extra_adif     = CASE WHEN " + NoCarriedAdifSql + " THEN @extra ELSE extra_adif END, " +
                    "state          = CASE WHEN state          IS NULL OR state          = '' THEN @state ELSE state          END, " +
                    "iota           = CASE WHEN iota           IS NULL OR iota           = '' THEN @iota  ELSE iota           END, " +
                    "sota_ref       = CASE WHEN sota_ref       IS NULL OR sota_ref       = '' THEN @sota  ELSE sota_ref       END, " +
                    "pota_ref       = CASE WHEN pota_ref       IS NULL OR pota_ref       = '' THEN @pota  ELSE pota_ref       END, " +
                    "wwff_ref       = CASE WHEN wwff_ref       IS NULL OR wwff_ref       = '' THEN @wwff  ELSE wwff_ref       END, " +
                    "sig            = CASE WHEN sig            IS NULL OR sig            = '' THEN @sig   ELSE sig            END, " +
                    "sig_info       = CASE WHEN sig_info       IS NULL OR sig_info       = '' THEN @siginfo ELSE sig_info     END, " +
                    "credit_granted = CASE WHEN credit_granted IS NULL OR credit_granted = '' THEN @cg    ELSE credit_granted END, " +
                    "cnty           = CASE WHEN cnty           IS NULL OR cnty           = '' THEN @cnty  ELSE cnty           END, " +
                    "qsl_via        = CASE WHEN qsl_via        IS NULL OR qsl_via        = '' THEN @qvia  ELSE qsl_via        END, " +
                    "qsl_rdate      = CASE WHEN qsl_rdate      IS NULL OR qsl_rdate      = '' THEN @qslrd ELSE qsl_rdate      END, " +
                    "qsl_sent       = CASE WHEN qsl_sent       IS NULL OR qsl_sent       = '' THEN @qsent ELSE qsl_sent       END, " +
                    "contest_id     = CASE WHEN contest_id     IS NULL OR contest_id     = '' THEN @cid   ELSE contest_id     END, " +
                    "time_off       = CASE WHEN time_off       IS NULL OR time_off       = '' THEN @toff  ELSE time_off       END, " +
                    "date_off       = CASE WHEN date_off       IS NULL OR date_off       = '' THEN @doff  ELSE date_off       END, " +
                    "qth            = CASE WHEN qth            IS NULL OR qth            = '' THEN @qth   ELSE qth            END, " +
                    "notes          = CASE WHEN notes          IS NULL OR notes          = '' THEN @notes ELSE notes          END, " +
                    "my_wwff_ref    = CASE WHEN my_wwff_ref    IS NULL OR my_wwff_ref    = '' THEN @mywwff ELSE my_wwff_ref   END, " +
                    "my_pota_ref    = CASE WHEN my_pota_ref    IS NULL OR my_pota_ref    = '' THEN @mypota ELSE my_pota_ref   END " +
                    "WHERE Id = @id";

                using (SQLiteTransaction tx = con.BeginTransaction())
                using (var cmd = new SQLiteCommand(sql, con, tx))
                {
                    foreach (string p in new[] { "@extra", "@state", "@iota", "@sota", "@pota", "@wwff", "@sig",
                                                 "@siginfo", "@cg", "@cnty", "@qvia", "@qslrd", "@qsent", "@cid",
                                                 "@toff", "@doff", "@qth", "@notes", "@id", "@mywwff", "@mypota" })
                        cmd.Parameters.Add(new SQLiteParameter(p));

                    foreach (QSO p in parsed)
                    {
                        done++;
                        if (progress != null && (done % 500 == 0 || done == parsed.Count)) progress(done);

                        string k = p == null ? null : MatchKey(p);
                        List<QSO> bucket, candidates = null;
                        if (k != null && index.TryGetValue(k, out bucket))
                        {
                            candidates = QSO.SameContacts(p, bucket);
                        }
                        else bucket = null;
                        if (candidates == null || candidates.Count == 0)
                        {
                            if (p != null) unmatched.Add(p);   // a QSO this log does not have yet
                            continue;
                        }

                        // ONE FOR ONE. The matched QSO is taken OUT of the bucket, so a second record
                        // that looks the same cannot pair with it as well - it finds the bucket empty and
                        // is added, as a second contact should be. Without this, one QSO in the log
                        // absorbed any number of records from the file and the extras vanished: the whole
                        // reason a 17,430-record file merged into a log and added nothing at all.
                        //
                        // With the minute now in the key a bucket rarely holds more than one, but it
                        // still can - the same station, same minute, twice - and the rule has to hold
                        // there too.
                        QSO target = candidates[0];
                        if (candidates.Count > 1)
                        {
                            // Several records for that minute: the one logged nearest the same second is
                            // the one this record belongs to. If two are equally close there is no honest
                            // way to choose - and since the log clearly HAS this contact, the record is
                            // skipped rather than added as a duplicate.
                            bool tie;
                            target = ClosestByTime(candidates, p.Time, out tie);
                            if (tie || target == null)
                            {
                                ambiguous++;
                                if (ambiguousNotes != null && ambiguousNotes.Count < MaxMergeNotes)
                                    ambiguousNotes.Add(NoteFor(p));
                                continue;
                            }
                        }
                        bucket.Remove(target);
                        if (matched != null) matched.Add(new KeyValuePair<QSO, QSO>(target, p));

                        // A record that has nothing to give still counts as "already in this log" - it
                        // simply needs no write. Skipping those keeps a re-import of a plain file (a
                        // WSJT-X log, say, whose records hold nothing beyond what we already model) from
                        // paying for tens of thousands of pointless UPDATEs and the page writes behind
                        // them.
                        if (!CarriesAnything(p)) { completed++; continue; }

                        SetCarried(cmd.Parameters[0], p.ExtraAdif);
                        cmd.Parameters[1].Value = Blank(p.State);
                        cmd.Parameters[2].Value = Blank(p.Iota);
                        cmd.Parameters[3].Value = Blank(p.SotaRef);
                        cmd.Parameters[4].Value = Blank(p.PotaRef);
                        cmd.Parameters[5].Value = Blank(p.WwffRef);
                        cmd.Parameters[6].Value = Blank(p.Sig);
                        cmd.Parameters[7].Value = Blank(p.SigInfo);
                        cmd.Parameters[8].Value = Blank(p.CreditGranted);
                        cmd.Parameters[9].Value = Blank(p.Cnty);
                        cmd.Parameters[10].Value = Blank(p.QslVia);
                        cmd.Parameters[11].Value = Blank(p.QslRDate);
                        cmd.Parameters[12].Value = Blank(p.QslSent);
                        cmd.Parameters[13].Value = Blank(p.ContestId);
                        cmd.Parameters[14].Value = Blank(p.TimeOff);
                        cmd.Parameters[15].Value = Blank(p.DateOff);
                        cmd.Parameters[16].Value = Blank(p.Qth);
                        cmd.Parameters[17].Value = Blank(p.Notes);
                        cmd.Parameters[18].Value = target.id;
                        cmd.Parameters[19].Value = Blank(p.MyWwffRef);
                        cmd.Parameters[20].Value = Blank(p.MyPotaRef);

                        // WORKED OUT BEFORE THE WRITE, because afterwards there is no way to tell what
                        // was empty. The same test the SQL uses - empty here, something in the record -
                        // so the list says exactly what the UPDATE is about to put in.
                        // WHICH COLUMNS THIS WRITE IS ABOUT TO FILL, worked out with the same test the
                        // SQL uses: empty here, something in the record. Kept whether or not the notes
                        // are still being collected - the notes are capped at MaxMergeNotes because a
                        // report nobody can read is no use, but an undo that stops halfway through is
                        // not an undo.
                        int fillMask = 0;
                        if (undo != null)
                        {
                            if (emptyExtra.Contains(target.id) && !IsEmpty(p.ExtraAdif))    fillMask |= 1 << 0;
                            if (IsEmpty(target.State)          && !IsEmpty(p.State))          fillMask |= 1 << 1;
                            if (IsEmpty(target.Iota)           && !IsEmpty(p.Iota))           fillMask |= 1 << 2;
                            if (IsEmpty(target.SotaRef)        && !IsEmpty(p.SotaRef))        fillMask |= 1 << 3;
                            if (IsEmpty(target.PotaRef)        && !IsEmpty(p.PotaRef))        fillMask |= 1 << 4;
                            if (IsEmpty(target.WwffRef)        && !IsEmpty(p.WwffRef))        fillMask |= 1 << 5;
                            if (IsEmpty(target.Sig)            && !IsEmpty(p.Sig))            fillMask |= 1 << 6;
                            if (IsEmpty(target.SigInfo)        && !IsEmpty(p.SigInfo))        fillMask |= 1 << 7;
                            if (IsEmpty(target.CreditGranted)  && !IsEmpty(p.CreditGranted))  fillMask |= 1 << 8;
                            if (IsEmpty(target.Cnty)           && !IsEmpty(p.Cnty))           fillMask |= 1 << 9;
                            if (IsEmpty(target.QslVia)         && !IsEmpty(p.QslVia))         fillMask |= 1 << 10;
                            if (IsEmpty(target.QslRDate)       && !IsEmpty(p.QslRDate))       fillMask |= 1 << 11;
                            if (IsEmpty(target.QslSent)        && !IsEmpty(p.QslSent))        fillMask |= 1 << 12;
                            if (IsEmpty(target.ContestId)      && !IsEmpty(p.ContestId))      fillMask |= 1 << 13;
                            if (IsEmpty(target.TimeOff)        && !IsEmpty(p.TimeOff))        fillMask |= 1 << 14;
                            if (IsEmpty(target.DateOff)        && !IsEmpty(p.DateOff))        fillMask |= 1 << 15;
                            if (IsEmpty(target.Qth)            && !IsEmpty(p.Qth))            fillMask |= 1 << 16;
                            if (IsEmpty(target.Notes)          && !IsEmpty(p.Notes))          fillMask |= 1 << 17;
                            if (IsEmpty(target.MyWwffRef)      && !IsEmpty(p.MyWwffRef))      fillMask |= 1 << 18;
                            if (IsEmpty(target.MyPotaRef)      && !IsEmpty(p.MyPotaRef))      fillMask |= 1 << 19;
                        }

                        MergeNote note = null;
                        if (filledNotes != null && filledNotes.Count < MaxMergeNotes)
                        {
                            note = NoteFor(p);
                            AddFill(note, "STATE", target.State, p.State);
                            AddFill(note, "IOTA", target.Iota, p.Iota);
                            AddFill(note, "SOTA_REF", target.SotaRef, p.SotaRef);
                            AddFill(note, "POTA_REF", target.PotaRef, p.PotaRef);
                            AddFill(note, "WWFF_REF", target.WwffRef, p.WwffRef);
                            AddFill(note, "SIG", target.Sig, p.Sig);
                            AddFill(note, "SIG_INFO", target.SigInfo, p.SigInfo);
                            AddFill(note, "CREDIT_GRANTED", target.CreditGranted, p.CreditGranted);
                            AddFill(note, "CNTY", target.Cnty, p.Cnty);
                            AddFill(note, "QSL_VIA", target.QslVia, p.QslVia);
                            AddFill(note, "QSLRDATE", target.QslRDate, p.QslRDate);
                            AddFill(note, "QSL_SENT", target.QslSent, p.QslSent);
                            AddFill(note, "CONTEST_ID", target.ContestId, p.ContestId);
                            AddFill(note, "TIME_OFF", target.TimeOff, p.TimeOff);
                            AddFill(note, "DATE_OFF", target.DateOff, p.DateOff);
                            AddFill(note, "QTH", target.Qth, p.Qth);
                            AddFill(note, "NOTES", target.Notes, p.Notes);
                            AddFill(note, "MY_WWFF_REF", target.MyWwffRef, p.MyWwffRef);
                            AddFill(note, "MY_POTA_REF", target.MyPotaRef, p.MyPotaRef);
                            // Not printed value-by-value: it is every ADIF field this program has no
                            // column of its own for, and on a Log4OM record that is hundreds of bytes.
                            // The same question, asked the same way - a report that says carried
                            // ADIF was kept from the file, for a QSO that already had its own, is
                            // telling the operator something that did not happen.
                            if (emptyExtra.Contains(target.id) && !IsEmpty(p.ExtraAdif))
                                note.Fields.Add(new KeyValuePair<string, string>(
                                    "other ADIF fields", "kept from the file"));
                        }

                        try
                        {
                            if (cmd.ExecuteNonQuery() > 0)
                            {
                                completed++;
                                if (note != null && note.Fields.Count > 0) filledNotes.Add(note);
                                if (undo != null) undo.NoteFill(target.id, fillMask);
                            }
                        }
                        catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }

                    tx.Commit();
                }
            }
            return unmatched;
        }

        private static bool IsEmpty(string s) { return string.IsNullOrWhiteSpace(s); }

        // Which QSO a note is about, in the same five things every other report names it by.
        private static MergeNote NoteFor(QSO p)
        {
            return new MergeNote
            {
                Call = (p.DXCall ?? string.Empty).Trim(),
                Date = (p.Date ?? string.Empty).Trim(),
                Time = (p.Time ?? string.Empty).Trim(),
                Band = (p.Band ?? string.Empty).Trim(),
                Mode = (p.Mode ?? string.Empty).Trim(),
            };
        }

        // Records one field the merge is about to fill - empty in the log, present in the file. Anything
        // the log already holds is left alone and is not a change, so it is not listed.
        private static void AddFill(MergeNote note, string field, string current, string incoming)
        {
            if (note == null) return;
            if (!IsEmpty(current)) return;
            if (IsEmpty(incoming)) return;
            note.Fields.Add(new KeyValuePair<string, string>(field, incoming.Trim()));
        }

        // Whether a parsed record holds anything the completion pass could actually write.
        private static bool CarriesAnything(QSO p)
        {
            return !string.IsNullOrWhiteSpace(p.ExtraAdif)
                || !string.IsNullOrWhiteSpace(p.State) || !string.IsNullOrWhiteSpace(p.Iota)
                || !string.IsNullOrWhiteSpace(p.SotaRef) || !string.IsNullOrWhiteSpace(p.PotaRef)
                || !string.IsNullOrWhiteSpace(p.WwffRef) || !string.IsNullOrWhiteSpace(p.Sig)
                || !string.IsNullOrWhiteSpace(p.SigInfo) || !string.IsNullOrWhiteSpace(p.CreditGranted)
                || !string.IsNullOrWhiteSpace(p.Cnty) || !string.IsNullOrWhiteSpace(p.QslVia)
                || !string.IsNullOrWhiteSpace(p.QslRDate) || !string.IsNullOrWhiteSpace(p.QslSent)
                || !string.IsNullOrWhiteSpace(p.ContestId) || !string.IsNullOrWhiteSpace(p.TimeOff)
                || !string.IsNullOrWhiteSpace(p.DateOff) || !string.IsNullOrWhiteSpace(p.Qth)
                || !string.IsNullOrWhiteSpace(p.MyWwffRef) || !string.IsNullOrWhiteSpace(p.MyPotaRef)
                || !string.IsNullOrWhiteSpace(p.Notes);
        }

        // WHAT MAKES TWO RECORDS THE SAME CONTACT, for the whole program: callsign, date, band, mode and
        // the MINUTE. Null when the record is too incomplete to identify, which is safer than matching it
        // to the wrong QSO.
        //
        // The minute used to be missing here, and that cost QSOs. A station worked twice on the same day,
        // same band and same mode - an hour apart, or five - was one key, so on an import every record
        // after the first was counted as "already in this log" and thrown away. Measured on one
        // operator's file: 17,430 records, 16,192 keys without the minute; 984 of the collapsed records
        // were contacts at genuinely different times, 88 of them more than an hour apart.
        //
        // To the minute rather than the second, and rather than a tolerance in either direction, because
        // Tools > Remove Duplicates has always judged it that way and one definition serving both is
        // worth more than a cleverer one used in only half the program. Where the minute errs it errs
        // by KEEPING data: two records at 17:24:59 and 17:25:16 are different keys, so the second is
        // added rather than silently dropped, and losing a contact is the failure that matters.
        //
        // NOT the frequency or the operator - deliberately. A file exported by
        // another program rounds the frequency and often carries no operator at all, so demanding those
        // would make every re-import look new and DOUBLE the log, which is a worse fault than the one
        // this fixes. Our own callsign is the second half of the rule: QSO.SameStation (2027-01-01).
        // THE RULE ITSELF NOW LIVES ON QSO, in HolyParser, so that the parser can answer to it too - its
        // "Import Duplicates" option had a second definition of its own and the two disagreed. This
        // stays as the name the rest of this program calls it by; there is only one implementation.
        internal static string MatchKey(QSO q) { return QSO.MatchKey(q); }

        // The QSO in the bucket logged closest to that time. tie = two are equally close, so the caller
        // leaves them alone rather than guessing.
        private static QSO ClosestByTime(List<QSO> bucket, string time, out bool tie)
        {
            tie = false;
            int want = TimeToSeconds(time);
            if (want < 0) { tie = true; return null; }

            QSO best = null;
            int bestGap = int.MaxValue;
            foreach (QSO q in bucket)
            {
                int t = TimeToSeconds(q.Time);
                if (t < 0) continue;
                int gap = Math.Abs(t - want);
                if (gap < bestGap) { bestGap = gap; best = q; tie = false; }
                else if (gap == bestGap) tie = true;
            }
            return best;
        }

        // "HHmmss" or "HHmm" -> seconds past midnight; -1 when it is neither.
        private static int TimeToSeconds(string time)
        {
            string t = (time ?? string.Empty).Trim();
            int space = t.IndexOf(' ');
            if (space >= 0) t = t.Substring(space + 1);
            t = t.Replace(":", "");
            if (t.Length < 4) return -1;
            int hh, mm, ss = 0;
            if (!int.TryParse(t.Substring(0, 2), out hh)) return -1;
            if (!int.TryParse(t.Substring(2, 2), out mm)) return -1;
            if (t.Length >= 6) int.TryParse(t.Substring(4, 2), out ss);
            return hh * 3600 + mm * 60 + ss;
        }

        // Sets (or clears) the manual Paper QSL flag on one QSO and persists it immediately - called when
        // the operator ticks/unticks the Paper QSL checkbox in the log grid.
        public void SetPaperQslConfirmed(long qsoId, bool confirmed)
        {
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return;
                using (var cmd = new SQLiteCommand("UPDATE qso SET paper_qsl_rcvd = @v WHERE Id = @id", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@v", confirmed ? 1 : 0));
                    cmd.Parameters.Add(new SQLiteParameter("@id", qsoId));
                    cmd.ExecuteNonQuery();
                }
            }
        }

        // WHAT THE LOG FIXER HAS SETTLED ABOUT THESE CONTACTS: 1 corrected, 2 left as they were.
        //
        // Written for a whole batch in one statement, because that is how the Fixer works - a man goes
        // through a table of eighty rows and answers all of them at once, and eighty round trips to say
        // so would be eighty commits for one decision.
        //
        // The QSO objects the caller is holding are NOT touched here; the caller sets ReviewState on
        // them itself, so the window it is showing agrees with the database without re-reading the log.
        public void SetReviewState(IEnumerable<int> qsoIds, int state)
        {
            if (qsoIds == null) return;
            var ids = qsoIds.Where(id => id > 0).Distinct().ToList();
            if (ids.Count == 0) return;

            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return;

                // IN BATCHES, AND IN ONE TRANSACTION. "Everything the scan found nothing wrong with" is
                // 28,400 contacts on this log, and one statement carrying 28,400 numbers is a quarter of
                // a megabyte of SQL for SQLite to parse before it writes a byte. Nine hundred at a time
                // parses in no time; the transaction round the lot keeps it to one commit, which is the
                // part that actually costs.
                using (var work = con.BeginTransaction())
                {
                    for (int at = 0; at < ids.Count; at += 900)
                    {
                        string batch = string.Join(",", ids.Skip(at).Take(900));
                        using (var cmd = new SQLiteCommand(
                            "UPDATE qso SET review_state = @s WHERE Id IN (" + batch + ")", con, work))
                        {
                            cmd.Parameters.Add(new SQLiteParameter("@s", state));
                            cmd.ExecuteNonQuery();
                        }
                    }
                    work.Commit();
                }
            }
        }

        // The answers for each kind of problem (FixerMarks). QSOs with the same text are written together, in
        // batches and in one transaction, like SetReviewState above. The caller changes its own QSO objects.
        public void SetFixerMarks(IEnumerable<KeyValuePair<int, string>> marks)
        {
            if (marks == null) return;
            var groups = marks.Where(m => m.Key > 0).GroupBy(m => m.Value ?? "", m => m.Key).ToList();
            if (groups.Count == 0) return;

            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return;
                using (var work = con.BeginTransaction())
                {
                    foreach (var g in groups)
                    {
                        var ids = g.Distinct().ToList();
                        for (int at = 0; at < ids.Count; at += 900)
                            using (var cmd = new SQLiteCommand("UPDATE qso SET fixer_marks = @m WHERE Id IN ("
                                                               + string.Join(",", ids.Skip(at).Take(900)) + ")", con, work))
                            {
                                cmd.Parameters.Add(new SQLiteParameter("@m", g.Key.Length == 0 ? null : g.Key));
                                cmd.ExecuteNonQuery();
                            }
                    }
                    work.Commit();
                }
            }
        }

        // The log a QSO belongs to (captured just before a delete so an undo can restore it to the SAME
        // log - the Search window can be searching a log that is not the active one). -1 if not found.
        public long GetQsoLogId(int id)
        {
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return -1;
                using (var cmd = new SQLiteCommand("SELECT log_id FROM qso WHERE Id = @id", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@id", id));
                    var o = cmd.ExecuteScalar();
                    return (o == null || o == DBNull.Value) ? -1 : Convert.ToInt64(o);
                }
            }
        }

        // SEVERAL QSOs DELETED AS ONE STEP - all of them, or none (2027-01-01). One at a time, a failure in the middle
        // left part of them deleted, with no Undo for that part and a message that they were all still there.
        // Returns the log each one came from, for RestoreQsos.
        public List<long> DeleteQsos(IList<QSO> qsos)
        {
            var logIds = new List<long>(qsos.Count);
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open)
                    throw new InvalidOperationException("The database is not open.");
                RunInTransaction(() =>
                {
                    // all of them first: deleting a QSO takes its linked copy along, and that may be the next one here
                    foreach (QSO q in qsos) logIds.Add(GetQsoLogId(q.id));
                    foreach (QSO q in qsos) Delete(q.id, forUndo: true);
                });
            }
            return logIds;
        }

        // ── WHAT A DELETE TOOK AWAY, KEPT FOR UNDO ────────────────────────────────────────────────────
        //
        // THE ROWS THEMSELVES, NOT THE QSO IN MEMORY (2027-01-01). Undo used to write the QSO back from the
        // object on screen, and that one does not hold everything: the details HolyLogger has no column for
        // (extra_adif) are left out when a log is read, and the QRZ number and the Log Fixer's marks were not
        // on the list. They were lost for good. So were the QSO's linked copies in other logs, which a delete
        // takes with it. Copied by the database from table to table, nothing can be forgotten - a column added
        // tomorrow is kept too.
        //
        // In temporary tables: they belong to this connection, are never in the log's file or its backups,
        // and are gone when HolyLogger closes, as Undo is.
        private void KeepForUndo(long asked, List<long> ids)
        {
            string list = string.Join(",", ids);
            Run("CREATE TEMP TABLE IF NOT EXISTS undo_qso AS SELECT *, 0 AS undo_of FROM main.qso WHERE 0;"
                + "CREATE INDEX IF NOT EXISTS temp.idx_undo_qso ON undo_qso(undo_of);"
                + "CREATE TEMP TABLE IF NOT EXISTS undo_fix AS SELECT * FROM main.qso_fix WHERE 0;"
                + "CREATE INDEX IF NOT EXISTS temp.idx_undo_fix ON undo_fix(qso_id);"
                + "INSERT INTO temp.undo_qso SELECT *, " + asked + " FROM main.qso WHERE Id IN (" + list + ");"
                + "INSERT INTO temp.undo_fix SELECT * FROM main.qso_fix WHERE qso_id IN (" + list + ")");
        }

        // One deleted QSO back into the log, with its linked copies and its Log Fixer history. 0: it was not
        // kept. back: every row put back in this step. A selection can hold a QSO and its own copy; the delete
        // of the first took both, so the second is already here when its turn comes.
        private int RestoreKept(QSO qso, Dictionary<long, long> back)
        {
            if (qso == null) return 0;
            long asked = qso.id, now;
            if (back.TryGetValue(asked, out now)) return (int)now;
            using (var any = new SQLiteCommand("SELECT count(*) FROM sqlite_temp_master WHERE name = 'undo_qso'", con))
                if (Convert.ToInt32(any.ExecuteScalar()) == 0) return 0;

            // The original before its copies, so that they can point at it. A copy whose log is gone stays out.
            var rows = new List<KeyValuePair<long, long>>();
            using (var cmd = new SQLiteCommand("SELECT Id, IFNULL(source_qso_id, 0) FROM temp.undo_qso WHERE undo_of = " + asked
                       + " AND (Id = " + asked + " OR log_id IN (SELECT Id FROM main.logs)) ORDER BY source_qso_id IS NOT NULL, Id", con))
            using (var rdr = cmd.ExecuteReader())
                while (rdr.Read()) rows.Add(new KeyValuePair<long, long>(Convert.ToInt64(rdr[0]), Convert.ToInt64(rdr[1])));
            if (!rows.Any(r => r.Key == asked)) return 0;

            BumpContentVersion();
            // A new Id and a new sync_id: the other computers were told that the old one is deleted.
            string columns = ColumnsBut("qso", "Id", "sync_id", "source_qso_id"), fixColumns = ColumnsBut("qso_fix", "Id", "qso_id");
            foreach (var r in rows)
            {
                long source;
                string from = back.TryGetValue(r.Value, out source) ? source.ToString(CultureInfo.InvariantCulture) : "NULL";
                Run("INSERT INTO main.qso (" + columns + ", source_qso_id) SELECT " + columns + ", " + from
                    + " FROM temp.undo_qso WHERE undo_of = " + asked + " AND Id = " + r.Key);
                using (var idc = new SQLiteCommand("SELECT last_insert_rowid()", con)) now = Convert.ToInt64(idc.ExecuteScalar());
                back[r.Key] = now;
                Run("INSERT INTO main.qso_fix (" + fixColumns + ", qso_id) SELECT " + fixColumns + ", " + now
                    + " FROM temp.undo_fix WHERE qso_id = " + r.Key + "; DELETE FROM temp.undo_fix WHERE qso_id = " + r.Key);
            }
            Run("DELETE FROM temp.undo_qso WHERE undo_of = " + asked);
            return (int)back[asked];
        }

        private void Run(string sql)
        {
            using (var cmd = new SQLiteCommand(sql, con)) cmd.ExecuteNonQuery();
        }

        private string ColumnsBut(string table, params string[] not)
        {
            var names = new List<string>();
            using (var cmd = new SQLiteCommand("SELECT name FROM pragma_table_info('" + table + "')", con))
            using (var rdr = cmd.ExecuteReader())
                while (rdr.Read())
                    if (!not.Contains(rdr.GetString(0), StringComparer.OrdinalIgnoreCase)) names.Add("[" + rdr.GetString(0) + "]");
            return string.Join(", ", names);
        }

        // SEVERAL DELETED QSOs PUT BACK AS ONE STEP - all of them, or none.
        //
        // Undo of a delete used to call RestoreQso once for each QSO. Every call was a commit of its own,
        // so a large delete came back slowly - and when one of them failed half-way, part of the delete
        // was undone and the rest was not, with the Undo step already used up: those QSOs could not be
        // brought back at all.
        //
        // Returns the new row ids, in the order the QSOs were given (a row gets a new id when it is put
        // back). Throws when any one of them cannot be written; the log then holds none of them, and the
        // caller keeps its Undo step.
        public int[] RestoreQsos(IList<QSO> qsos, IList<long> logIds)
        {
            if (qsos == null || logIds == null || qsos.Count != logIds.Count)
                throw new ArgumentException("The deleted QSOs and the logs they came from do not match.");

            var ids = new int[qsos.Count];
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open)
                    throw new InvalidOperationException("The database is not open.");

                var back = new Dictionary<long, long>();   // the id it had -> the id it has now
                RunInTransaction(() =>
                {
                    for (int i = 0; i < qsos.Count; i++)
                    {
                        int id = RestoreKept(qsos[i], back);
                        if (id <= 0) id = RestoreQso(qsos[i], logIds[i]);   // not kept: as much as the QSO in memory holds
                        if (id <= 0)
                            throw new InvalidOperationException(
                                "QSO " + (i + 1) + " of " + qsos.Count + " could not be put back.");
                        ids[i] = id;
                    }
                });
            }
            return ids;
        }

        // Writes a QSO into the given log as a new row: its data, confirmation flags and per-service upload
        // status. Returns the new row Id. For copying to another log; Undo goes through RestoreQsos above.
        public int RestoreQso(QSO qso, long logId)
        {
            BumpContentVersion();   // this write can change who is in the log or what they are called
            if (qso == null) return 0;
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return 0;
                const string sql = "INSERT INTO qso (my_callsign,operator,my_square,my_locator,dx_locator,frequency,band,dx_callsign,rst_rcvd,rst_sent,date,time,mode,submode,exchange,comment,name,country,continent,cq_zone,itu_zone,state,qth,distance,dxcc,prop_mode,sat_name,soapbox,eqsl_status,qrz_status,lotw_status,clublog_status,lotw_qsl_rcvd,lotw_qsl_rdate,lotw_deleted_entity,qrz_qsl_rcvd,qrz_qsl_rdate,qrz_deleted_entity,eqsl_qsl_rcvd,eqsl_qsl_rdate,eqsl_deleted_entity,clublog_qsl_rcvd,clublog_qsl_rdate,clublog_deleted_entity,paper_qsl_rcvd,iota,sota_ref,pota_ref,wwff_ref,sig,sig_info,my_wwff_ref,my_pota_ref," + CarriedColumns + ",log_id) " +
                    "VALUES (@my,@op,@mysq,@myloc,@dxloc,@freq,@band,@dx,@rr,@rs,@date,@time,@mode,@sub,@exch,@com,@name,@country,@cont,@cqz,@ituz,@state,@qth,@distance,@dxcc,@prop,@sat,@soap,@es,@qs,@ls,@cs,@lr,@lrd,@lde,@qr,@qrd,@qde,@er,@erd,@ede,@cr,@crd,@cde,@paper,@iota,@sota_ref,@pota_ref,@wwff_ref,@sig,@sig_info,@my_wwff_ref,@my_pota_ref," + CarriedValues + ",@log)";
                using (var cmd = new SQLiteCommand(sql, con))
                {
                    cmd.Parameters.AddWithValue("@my", (object)qso.MyCall ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@op", (object)qso.Operator ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@mysq", (object)qso.STX ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@myloc", (object)qso.MyLocator ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@dxloc", (object)qso.DXLocator ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@freq", (object)qso.Freq ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@band", (object)qso.Band ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@dx", (object)qso.DXCall ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@rr", (object)qso.RST_RCVD ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@rs", (object)qso.RST_SENT ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@date", (object)qso.Date ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@time", (object)qso.Time ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@mode", (object)qso.Mode ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@sub", (object)qso.SUBMode ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@exch", (object)qso.SRX ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@com", (object)qso.Comment ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@name", (object)qso.Name ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@country", (object)qso.Country ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@cont", (object)qso.Continent ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@cqz", (object)qso.CQZone ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@ituz", (object)qso.ITUZone ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@state", (object)qso.State ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@qth", (object)qso.Qth ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@distance", (object)qso.Distance ?? DBNull.Value);

                    cmd.Parameters.AddWithValue("@dxcc", qso.DxccCode > 0 ? (object)qso.DxccCode : DBNull.Value);
                    cmd.Parameters.AddWithValue("@prop", (object)qso.PROP_MODE ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@sat", (object)qso.SAT_NAME ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@soap", (object)qso.SOAPBOX ?? DBNull.Value);
                    AddActivityParams(cmd, qso, "@");
                    // Undoing a delete must give back the QSO the operator had, not a stripped copy of it.
                    AddCarriedParams(cmd, qso);
                    cmd.Parameters.AddWithValue("@es", qso.EqslStatus);
                    cmd.Parameters.AddWithValue("@qs", qso.QrzStatus);
                    cmd.Parameters.AddWithValue("@ls", qso.LotwStatus);
                    cmd.Parameters.AddWithValue("@cs", qso.ClublogStatus);
                    cmd.Parameters.AddWithValue("@lr", qso.LotwQslRcvd);
                    cmd.Parameters.AddWithValue("@lrd", (object)qso.LotwQslRDate ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@lde", qso.LotwDeletedEntity);
                    cmd.Parameters.AddWithValue("@qr", qso.QrzQslRcvd);
                    cmd.Parameters.AddWithValue("@qrd", (object)qso.QrzQslRDate ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@qde", qso.QrzDeletedEntity);
                    cmd.Parameters.AddWithValue("@er", qso.EqslQslRcvd);
                    cmd.Parameters.AddWithValue("@erd", (object)qso.EqslQslRDate ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@ede", qso.EqslDeletedEntity);
                    cmd.Parameters.AddWithValue("@cr", qso.ClublogQslRcvd);
                    cmd.Parameters.AddWithValue("@crd", (object)qso.ClublogQslRDate ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@cde", qso.ClublogDeletedEntity);
                    cmd.Parameters.AddWithValue("@paper", qso.PaperQslRcvd);
                    cmd.Parameters.AddWithValue("@log", logId);
                    cmd.ExecuteNonQuery();
                }
                using (var idc = new SQLiteCommand("SELECT last_insert_rowid()", con))
                    return Convert.ToInt32(idc.ExecuteScalar());
            }
        }

        // Persists the five per-source confirmation flags for one QSO - used by the QSO editor's
        // "Confirmed" checkboxes. Kept separate from Update() (which writes only the QSO's data fields), so
        // a normal edit never disturbs confirmation state unless the operator changed it here.
        public void UpdateConfirmations(QSO qso)
        {
            if (qso == null) return;
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return;
                using (var cmd = new SQLiteCommand(
                    "UPDATE qso SET lotw_qsl_rcvd=@l, qrz_qsl_rcvd=@q, eqsl_qsl_rcvd=@e, clublog_qsl_rcvd=@c, paper_qsl_rcvd=@p WHERE Id=@id", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@l", qso.LotwQslRcvd));
                    cmd.Parameters.Add(new SQLiteParameter("@q", qso.QrzQslRcvd));
                    cmd.Parameters.Add(new SQLiteParameter("@e", qso.EqslQslRcvd));
                    cmd.Parameters.Add(new SQLiteParameter("@c", qso.ClublogQslRcvd));
                    cmd.Parameters.Add(new SQLiteParameter("@p", qso.PaperQslRcvd));
                    cmd.Parameters.Add(new SQLiteParameter("@id", (long)qso.id));
                    cmd.ExecuteNonQuery();
                }
            }
        }

        // Writes the ADIF CREDIT_GRANTED list onto QSOs, by local Id - used by "Get All ARRL Granted DXCC".
        // Stored on the QSO itself, like every other confirmation mark, so it reaches the other computers
        // through Google Drive Sync with the rest of the QSO. Returns how many rows changed.
        public int SetCreditGranted(IDictionary<long, string> values)
        {
            if (values == null || values.Count == 0) return 0;
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return 0;
                int changed = 0;
                using (var tx = con.BeginTransaction())
                using (var cmd = new SQLiteCommand("UPDATE qso SET credit_granted = @v WHERE Id = @id", con, tx))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@v"));
                    cmd.Parameters.Add(new SQLiteParameter("@id"));
                    foreach (var p in values)
                    {
                        cmd.Parameters["@v"].Value = p.Value;
                        cmd.Parameters["@id"].Value = p.Key;
                        changed += cmd.ExecuteNonQuery();
                    }
                    tx.Commit();
                }
                return changed;
            }
        }

        // One confirmation as LoTW - or QRZ, or eQSL - reported it. A service-neutral carrier: each source
        // gives the same handful of fields and is matched to the log the same way, so the same type feeds
        // MarkLotwConfirmed / MarkQrzConfirmed / MarkEqslConfirmed.
        public class LotwConfirmation
        {
            public string Call { get; set; }
            public string Band { get; set; }
            public string Mode { get; set; }
            public string QsoDate { get; set; }        // yyyyMMdd
            public string StationCallsign { get; set; } // ours, when the report carries it
            public string QslRDate { get; set; }        // yyyyMMdd, when the report carries it
            public int DxccCode { get; set; }           // LoTW's worked-entity code (date-correct)

            // KEPT FOR THE QSOS THAT ARE NOT IN THE LOG AT ALL. Matching never needed these - LoTW is
            // matched on call, band, mode and date - but a confirmation for a contact the log has lost
            // can be turned back INTO that contact, and then the time and the grid are worth having.
            // LoTW holds nothing else of a QSO: no RST, no name, no QTH, no comment.
            public string TimeOn { get; set; }          // HHMM or HHMMSS, as the report writes it
            public string Grid { get; set; }            // the worked station's square
            public string Country { get; set; }         // LoTW's own name for the entity
            public string Continent { get; set; }
            public string CqZone { get; set; }
            public string ItuZone { get; set; }

            // THE WORKED STATION'S STATE (ADIF STATE), as its owner told LoTW. This one IS written into
            // the matched QSO: the ARRL counts Worked All States by it, and most logs never held it.
            // Empty when the service did not send one - then the QSO's own state is left as it is.
            public string State { get; set; }

            // eQSL SENDS THESE AND LOTW DOES NOT. An eQSL card carries the two signal reports, and the
            // submode and propagation mode when they are not blank - so a contact restored from eQSL
            // comes back with more of itself than one restored from LoTW. Empty for LoTW, which has
            // never held them, and empty is the honest answer: see ToQso, where nothing is invented.
            public string RstSent { get; set; }
            public string RstRcvd { get; set; }
            public string SubMode { get; set; }
            public string PropMode { get; set; }
        }

        // Marks the QSOs that LoTW says are confirmed. Returns how many rows changed.
        //
        // Matched on the same four things LoTW itself matches a contact on - worked callsign, band,
        // mode and date - plus OUR station callsign when the report names it, which matters to anyone
        // who operates under more than one call. Time is deliberately not compared: LoTW records the
        // other station's logged time, which routinely differs from ours by a minute or two.
        public int MarkLotwConfirmed(IList<LotwConfirmation> confirmations)
            => MarkLotwConfirmed(confirmations, out _);

        // The PSK family: LoTW reports the exact sub-mode, the log almost always stores plain "PSK".
        // Measured from a real 5,935-confirmation download, these were the ONLY digital modes where a
        // confirmation matched a QSO on call+band+date but was rejected on mode. Kept narrow on purpose
        // - broadening further (e.g. folding all data modes together) would risk a wrong match.
        private static readonly string[] PskFamily =
            { "PSK", "PSK31", "PSK63", "PSK125", "BPSK", "BPSK31", "BPSK63", "QPSK", "QPSK31", "QPSK63", "DATA" };

        private static readonly string PskFamilyInList =
            string.Join(",", PskFamily.Select(m => "'" + m + "'"));

        private static bool IsPskFamily(string mode)
        {
            string m = (mode ?? string.Empty).Trim();
            foreach (string f in PskFamily)
                if (string.Equals(m, f, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public int MarkLotwConfirmed(IList<LotwConfirmation> confirmations, out List<LotwConfirmation> unmatched)
            => MarkLotwConfirmed(confirmations, false, null, out unmatched);

        public int MarkLotwConfirmed(IList<LotwConfirmation> confirmations, bool fullReset, out List<LotwConfirmation> unmatched)
            => MarkLotwConfirmed(confirmations, fullReset, null, out unmatched);

        // unmatched receives every confirmation that found no QSO, for diagnosis.
        //
        // fullReset clears every existing confirmation mark before re-applying. Passed on a FULL
        // download, which is authoritative: it both rebuilds cleanly and undoes any earlier bad marks
        // (an older build, before station-callsign scoping, ticked QSOs in the wrong operator's log).
        //
        // onProgress, when given, is called with the running count as confirmations are processed - this
        // is the slow part on a big download, so the caller can keep a counter moving. UI-agnostic: it
        // is just an int, and the caller marshals it to the screen.
        public int MarkLotwConfirmed(IList<LotwConfirmation> confirmations, bool fullReset,
                                     Action<int> onProgress, out List<LotwConfirmation> unmatched)
            => MarkConfirmedCore("lotw_qsl_rcvd", "lotw_qsl_rdate", "lotw_deleted_entity",
                                 confirmations, fullReset, onProgress, System.Threading.CancellationToken.None, out unmatched);

        public int MarkLotwConfirmed(IList<LotwConfirmation> confirmations, bool fullReset,
                                     Action<int> onProgress, System.Threading.CancellationToken ct, out List<LotwConfirmation> unmatched)
            => MarkConfirmedCore("lotw_qsl_rcvd", "lotw_qsl_rdate", "lotw_deleted_entity",
                                 confirmations, fullReset, onProgress, ct, out unmatched);

        // QRZ counterparts of the MarkLotwConfirmed overloads. Identical matching (QRZ FETCH gives the
        // same call/band/mode/date/station fields LoTW does), only the target columns differ.
        public int MarkQrzConfirmed(IList<LotwConfirmation> confirmations, out List<LotwConfirmation> unmatched)
            => MarkQrzConfirmed(confirmations, false, null, out unmatched);

        public int MarkQrzConfirmed(IList<LotwConfirmation> confirmations, bool fullReset, out List<LotwConfirmation> unmatched)
            => MarkQrzConfirmed(confirmations, fullReset, null, out unmatched);

        public int MarkQrzConfirmed(IList<LotwConfirmation> confirmations, bool fullReset,
                                    Action<int> onProgress, out List<LotwConfirmation> unmatched)
            => MarkConfirmedCore("qrz_qsl_rcvd", "qrz_qsl_rdate", "qrz_deleted_entity",
                                 confirmations, fullReset, onProgress, System.Threading.CancellationToken.None, out unmatched);

        public int MarkQrzConfirmed(IList<LotwConfirmation> confirmations, bool fullReset,
                                    Action<int> onProgress, System.Threading.CancellationToken ct, out List<LotwConfirmation> unmatched)
            => MarkConfirmedCore("qrz_qsl_rcvd", "qrz_qsl_rdate", "qrz_deleted_entity",
                                 confirmations, fullReset, onProgress, ct, out unmatched);

        // eQSL counterparts. Same matching engine, eQSL columns.
        public int MarkEqslConfirmed(IList<LotwConfirmation> confirmations, out List<LotwConfirmation> unmatched)
            => MarkEqslConfirmed(confirmations, false, null, out unmatched);

        public int MarkEqslConfirmed(IList<LotwConfirmation> confirmations, bool fullReset, out List<LotwConfirmation> unmatched)
            => MarkEqslConfirmed(confirmations, fullReset, null, out unmatched);

        public int MarkEqslConfirmed(IList<LotwConfirmation> confirmations, bool fullReset,
                                     Action<int> onProgress, out List<LotwConfirmation> unmatched)
            => MarkConfirmedCore("eqsl_qsl_rcvd", "eqsl_qsl_rdate", "eqsl_deleted_entity",
                                 confirmations, fullReset, onProgress, System.Threading.CancellationToken.None, out unmatched);

        public int MarkEqslConfirmed(IList<LotwConfirmation> confirmations, bool fullReset,
                                     Action<int> onProgress, System.Threading.CancellationToken ct, out List<LotwConfirmation> unmatched)
            => MarkConfirmedCore("eqsl_qsl_rcvd", "eqsl_qsl_rdate", "eqsl_deleted_entity",
                                 confirmations, fullReset, onProgress, ct, out unmatched);

        // Club Log counterparts. Same matching engine, Club Log columns.
        public int MarkClublogConfirmed(IList<LotwConfirmation> confirmations, out List<LotwConfirmation> unmatched)
            => MarkClublogConfirmed(confirmations, false, null, out unmatched);

        public int MarkClublogConfirmed(IList<LotwConfirmation> confirmations, bool fullReset, out List<LotwConfirmation> unmatched)
            => MarkClublogConfirmed(confirmations, fullReset, null, out unmatched);

        public int MarkClublogConfirmed(IList<LotwConfirmation> confirmations, bool fullReset,
                                        Action<int> onProgress, out List<LotwConfirmation> unmatched)
            => MarkConfirmedCore("clublog_qsl_rcvd", "clublog_qsl_rdate", "clublog_deleted_entity",
                                 confirmations, fullReset, onProgress, System.Threading.CancellationToken.None, out unmatched);

        public int MarkClublogConfirmed(IList<LotwConfirmation> confirmations, bool fullReset,
                                        Action<int> onProgress, System.Threading.CancellationToken ct, out List<LotwConfirmation> unmatched)
            => MarkConfirmedCore("clublog_qsl_rcvd", "clublog_qsl_rdate", "clublog_deleted_entity",
                                 confirmations, fullReset, onProgress, ct, out unmatched);

        // Shared engine behind MarkLotwConfirmed / MarkQrzConfirmed. The three column names name the
        // rcvd flag, the confirmation-date, and the deleted-entity flag to write; they are internal
        // constants (never user input), so interpolating them into the SQL is safe.
        private int MarkConfirmedCore(string rcvdCol, string rdateCol, string deletedCol,
                                      IList<LotwConfirmation> confirmations, bool fullReset,
                                      Action<int> onProgress, System.Threading.CancellationToken ct,
                                      out List<LotwConfirmation> unmatched)
        {
            unmatched = new List<LotwConfirmation>();
            if (confirmations == null || confirmations.Count == 0) return 0;

            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return 0;

                // EVERY statement below is confined to the log being checked.
                //
                // A download is now asked for ONE log's station callsign, so it can only speak for that
                // log. The clear-and-rebuild used to wipe the flag across the whole table: a full check
                // on one log erased every other log's confirmations and could not put them back, because
                // the confirmations that would have restored them were never downloaded. A 1,771-QSO
                // special-event log lost all 809 of its LoTW ticks that way, silently.
                string logScope = " AND log_id = " + ActiveLogId + " ";

                int changed = 0;
                using (var tx = con.BeginTransaction())
                {
                    // THE CLEAR TOUCHES ONLY THE STATION CALLSIGNS THIS DOWNLOAD SPOKE FOR. A log is often
                    // one operator's whole history - 4X1ZQ now, 4X6ZQ for twenty years before - and each
                    // service can only be asked about the callsigns it holds an account or a certificate
                    // for. Clearing the whole log and re-applying what came back wiped every tick of the
                    // callsigns that could not be asked about: a friend's eQSL check took 80 m from 103
                    // confirmed QSOs in 41 countries down to 15 in 10, because 89 of them were 4X6ZQ's and
                    // only 4X1ZQ's In Box was downloaded. A callsign with not one confirmation in the
                    // download is a callsign the download cannot speak for, so its ticks stay as they were.
                    // Matched by identity exactly as the marking below matches (4X6ZQ covers 4X6ZQ/P).
                    //
                    // THE CLEAR COMES LAST, AND ONLY FOR WHAT THE DOWNLOAD NO LONGER CONFIRMS (2026-12-08).
                    // It used to come first: every tick went to 0 and the marking put it back to 1, so each
                    // confirmed QSO changed twice and ended as it was - yet each such change is a line in
                    // the sync diary, sent to Google Drive. A friend's eQSL and Club Log checks wrote 46,509
                    // lines in two minutes for 5,600 real changes, and his diary grew to 561 MB. Now the
                    // marking runs first and notes every QSO it matched (confirm_matched); afterwards only
                    // the ticked QSOs it did NOT match are cleared. The log ends exactly as before, and a
                    // QSO whose tick did not change is not touched at all.
                    if (fullReset)
                        using (var mk = new SQLiteCommand(
                            "DROP TABLE IF EXISTS temp.confirm_matched; CREATE TEMP TABLE confirm_matched (Id INTEGER PRIMARY KEY)", con, tx))
                            mk.ExecuteNonQuery();

                    // The station callsign is REQUIRED to match. A confirmation whose station is empty
                    // matches nothing here (my_callsign is never blank), which is the safe direction -
                    // better to leave a QSO unticked than to tick a QSO some OTHER operator made that
                    // merely shares the call+band+mode+date. That is what stops confirmations leaking
                    // across logs.
                    //
                    // But it matches by IDENTITY, not letter for letter: 4Z5SL and 4Z5SL/6 are one
                    // station, and the awards treat them as one, so a confirmation reported under either
                    // has to find the QSO logged under the other. Compared as "the base callsign, or the
                    // base callsign followed by a stroke", which is precisely the set of spellings
                    // CallsignIdentity.Base collapses to that base - a leading stroke (4X/OK1DL) is a
                    // DIFFERENT station and is left out, because Base keeps it.
                    // THE STATE COMES WITH THE CONFIRMATION. A confirmation that names the worked
                    // station's state writes it into the QSO, over whatever the log held: the ARRL gives
                    // Worked All States credit by the state LoTW holds, so that is the one to count by.
                    // A confirmation with no state leaves the QSO's state alone.
                    const string setState = ", state = CASE WHEN @state = '' THEN state ELSE @state END ";
                    string exactWhere =
                        "WHERE dx_callsign = @call COLLATE NOCASE " +
                        "  AND band  = @band COLLATE NOCASE " +
                        "  AND " + SameModeSql +
                        "  AND date  = @date " +
                        "  AND (my_callsign = @mycall COLLATE NOCASE " +
                        "       OR my_callsign LIKE @mycallStroke COLLATE NOCASE)" + logScope;
                    // Fallback for the digital sub-modes. The report gives the exact sub-mode (PSK31,
                    // PSK63, DATA...) while the log stores the family (PSK), so the exact query above
                    // misses them. This one drops the mode test to "the log's mode is in the SAME
                    // family", and is tried ONLY when the reported mode has a known family and the exact
                    // match already failed - so an ordinary SSB/CW/FT8 QSO is never broadened.
                    string familyWhere =
                        "WHERE dx_callsign = @call COLLATE NOCASE " +
                        "  AND band  = @band COLLATE NOCASE " +
                        "  AND date  = @date " +
                        "  AND (my_callsign = @mycall COLLATE NOCASE " +
                        "       OR my_callsign LIKE @mycallStroke COLLATE NOCASE) " +
                        "  AND UPPER(TRIM(mode)) IN (" + PskFamilyInList + ")" + logScope;
                    string mark = $"UPDATE qso SET {rcvdCol} = 1, {rdateCol} = @rdate, {deletedCol} = @deleted " + setState;
                    const string note = "INSERT OR IGNORE INTO temp.confirm_matched (Id) SELECT Id FROM qso ";
                    using (var exact = new SQLiteCommand(mark + exactWhere, con, tx))
                    using (var family = new SQLiteCommand(mark + familyWhere, con, tx))
                    using (var exactSeen = new SQLiteCommand(note + exactWhere, con, tx))
                    using (var familySeen = new SQLiteCommand(note + familyWhere, con, tx))
                    {
                        foreach (var cmd in new[] { exact, family })
                        {
                            cmd.Parameters.Add(new SQLiteParameter("@rdate"));
                            cmd.Parameters.Add(new SQLiteParameter("@deleted"));
                            cmd.Parameters.Add(new SQLiteParameter("@state"));
                        }
                        foreach (var cmd in new[] { exact, family, exactSeen, familySeen })
                        {
                            cmd.Parameters.Add(new SQLiteParameter("@call"));
                            cmd.Parameters.Add(new SQLiteParameter("@band"));
                            cmd.Parameters.Add(new SQLiteParameter("@date"));
                            cmd.Parameters.Add(new SQLiteParameter("@mycall"));
                            cmd.Parameters.Add(new SQLiteParameter("@mycallStroke"));
                        }
                        SetSameMode(exact, null, null);
                        SetSameMode(exactSeen, null, null);

                        // what a matching command matched, kept for the clear at the end (full check only)
                        Action<SQLiteCommand, SQLiteCommand> noteMatched = (marker, seen) =>
                        {
                            if (!fullReset) return;
                            foreach (string p in new[] { "@call", "@band", "@date", "@mycall", "@mycallStroke", "@mode", "@subname", "@family" })
                                if (seen.Parameters.Contains(p)) seen.Parameters[p].Value = marker.Parameters[p].Value;
                            seen.ExecuteNonQuery();
                        };

                        int processed = 0;
                        foreach (var c in confirmations)
                        {
                            // Stop requested: throw so the using(tx) below disposes WITHOUT committing -
                            // the fullReset clear and any marks so far roll back, leaving the DB unchanged.
                            ct.ThrowIfCancellationRequested();

                            if (string.IsNullOrWhiteSpace(c?.Call) || string.IsNullOrWhiteSpace(c.QsoDate)) continue;
                            // Cannot attribute a confirmation with no station callsign to any operator,
                            // so it is left unmatched rather than guessed at across logs.
                            if (string.IsNullOrWhiteSpace(c.StationCallsign)) { unmatched.Add(c); continue; }

                            int deletedFlag = DXCCManager.DeletedEntities.IsDeleted(c.DxccCode) ? 1 : 0;
                            exact.Parameters["@deleted"].Value = deletedFlag;
                            family.Parameters["@deleted"].Value = deletedFlag;
                            string state = (c.State ?? string.Empty).Trim().ToUpperInvariant();
                            exact.Parameters["@state"].Value = state;
                            family.Parameters["@state"].Value = state;

                            string rdate  = c.QslRDate ?? string.Empty;
                            string call   = c.Call.Trim();
                            string band   = (c.Band ?? string.Empty).Trim();
                            string date   = c.QsoDate.Trim();
                            // The station's IDENTITY, so a confirmation reported under 4Z5SL finds the
                            // QSO logged as 4Z5SL/6 and the other way round. Base() drops a trailing
                            // stroke modifier and keeps a leading one, so 4X/OK1DL stays its own station.
                            string mycall = CallsignIdentity.Base((c.StationCallsign ?? string.Empty).Trim());
                            string mycallStroke = mycall + "/%";

                            exact.Parameters["@rdate"].Value = rdate;
                            exact.Parameters["@call"].Value = call;
                            exact.Parameters["@band"].Value = band;
                            exact.Parameters["@date"].Value = date;
                            exact.Parameters["@mycall"].Value = mycall;
                            exact.Parameters["@mycallStroke"].Value = mycallStroke;
                            // The PSK family is left to its own query below, which takes every PSK name: met here,
                            // PSK31 would tick PSK/PSK31 and never reach the contact logged as plain PSK.
                            SetSameMode(exact, c.Mode, c.SubMode);
                            if (IsPskFamily(c.Mode)) exact.Parameters["@subname"].Value = DBNull.Value;

                            int rows = exact.ExecuteNonQuery();
                            if (rows > 0) noteMatched(exact, exactSeen);

                            // Only fall back when the exact match failed AND the LoTW mode is a digital
                            // sub-mode we widen to its family. Everything else is a genuine non-match.
                            if (rows == 0 && IsPskFamily(c.Mode))
                            {
                                family.Parameters["@rdate"].Value = rdate;
                                family.Parameters["@call"].Value = call;
                                family.Parameters["@band"].Value = band;
                                family.Parameters["@date"].Value = date;
                                family.Parameters["@mycall"].Value = mycall;
                                family.Parameters["@mycallStroke"].Value = mycallStroke;
                                rows = family.ExecuteNonQuery();
                                if (rows > 0) noteMatched(family, familySeen);
                            }

                            if (rows > 0) changed += rows; else unmatched.Add(c);

                            if (onProgress != null && (++processed % 200) == 0) onProgress(processed);
                        }
                    }

                    // The clear (see above): a ticked QSO of a station this download spoke for, that no
                    // confirmation in it matched.
                    if (fullReset)
                    {
                        using (var clear = new SQLiteCommand(
                            $"UPDATE qso SET {rcvdCol} = 0, {rdateCol} = NULL, {deletedCol} = 0 " +
                            $"WHERE {rcvdCol} = 1" +
                            "  AND (my_callsign = @mycall COLLATE NOCASE " +
                            "       OR my_callsign LIKE @mycallStroke COLLATE NOCASE)" + logScope +
                            "  AND Id NOT IN (SELECT Id FROM temp.confirm_matched)", con, tx))
                        {
                            clear.Parameters.Add(new SQLiteParameter("@mycall"));
                            clear.Parameters.Add(new SQLiteParameter("@mycallStroke"));
                            foreach (string station in StationsSpokenFor(confirmations))
                            {
                                clear.Parameters["@mycall"].Value = station;
                                clear.Parameters["@mycallStroke"].Value = station + "/%";
                                clear.ExecuteNonQuery();
                            }
                        }
                        using (var drop = new SQLiteCommand("DROP TABLE IF EXISTS temp.confirm_matched", con, tx))
                            drop.ExecuteNonQuery();
                    }
                    tx.Commit();
                }
                return changed;
            }
        }

        // The station callsigns (identity bases) a download holds at least one confirmation for - the
        // only callsigns a full check may clear. See the note in MarkConfirmedCore.
        // A confirmation with no station callsign speaks for nobody.
        public static List<string> StationsSpokenFor(IEnumerable<LotwConfirmation> confirmations)
        {
            var bases = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (confirmations == null) return bases;
            foreach (var c in confirmations)
            {
                string b = CallsignIdentity.Base((c?.StationCallsign ?? string.Empty).Trim());
                if (b.Length > 0 && seen.Add(b)) bases.Add(b);
            }
            return bases;
        }

        // Every QSO logged with this callsign, as "band mode date mycall" lines. Used by the unmatched
        // report to show what the log actually holds beside what LoTW sent, which is what reveals
        // whether the mismatch is the band, the mode, the date or the station callsign.
        public List<string> DescribeQsosForCallsign(string dxCallsign, int limit = 6)
        {
            var found = new List<string>();
            if (string.IsNullOrWhiteSpace(dxCallsign)) return found;

            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return found;
                using (var cmd = new SQLiteCommand(
                    "SELECT band, mode, date, my_callsign FROM qso " +
                    "WHERE dx_callsign = @call COLLATE NOCASE ORDER BY date LIMIT @lim", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@call", dxCallsign.Trim()));
                    cmd.Parameters.Add(new SQLiteParameter("@lim", limit));
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                            found.Add($"{rdr["band"],-6} {rdr["mode"],-6} {rdr["date"],-10} {rdr["my_callsign"]}");
                }
            }
            return found;
        }


        // EVERY CALLSIGN THIS LOG HAS WORKED **AND THE DAY IT WORKED IT**, in one query.
        //
        // The callsign alone was too blunt a test. Sorting the unmatched confirmations by callsign only,
        // a card from 2014 for a station also worked in 2021 was called an "almost match" and sent to
        // the Log Fixer as a disagreement about a QSO - when the log holds no contact with that station
        // on that day at all. The operator checked the list and found every one of them years apart.
        //
        // So the pile a card falls into is decided by callsign AND date:
        //   the log HAS that station that day - band, mode or time disagree, a question for the Fixer;
        //   it does NOT                      - the contact is absent, and can be put back.
        //
        // The date is the one field both services agree on to the day. Time is deliberately left out:
        // each side records its own operator's clock, and they routinely differ by a minute or two.
        //
        // Keyed "BASECALL|yyyyMMdd" with the identity base form, so a QSO logged as DL1ABC/P answers for
        // a card from DL1ABC - the same rule the callsign-only set used.
        public HashSet<string> WorkedCallsignDatesInLog(long logId)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return set;
                using (var cmd = new SQLiteCommand(
                    "SELECT DISTINCT dx_callsign, date FROM qso WHERE log_id = @lid AND dx_callsign IS NOT NULL", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@lid", logId));
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read())
                        {
                            string call = rdr[0] as string;
                            if (string.IsNullOrWhiteSpace(call)) continue;
                            string date = rdr.IsDBNull(1) ? string.Empty : (rdr.GetValue(1) ?? string.Empty).ToString().Trim();
                            set.Add(CallsignIdentity.Base(call.Trim()) + "|" + date);
                        }
                }
            }
            return set;
        }

        // The key WorkedCallsignDatesInLog stores, built from a confirmation. One place, so the two
        // sides of the comparison can never drift apart.
        public static string CallDateKey(string callsign, string qsoDate)
        {
            return CallsignIdentity.Base((callsign ?? string.Empty).Trim())
                 + "|" + (qsoDate ?? string.Empty).Trim();
        }

        // How many QSOs are currently marked confirmed by LoTW.
        public int GetLotwConfirmedCount()
        {
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return 0;
                using (var cmd = new SQLiteCommand("SELECT COUNT(*) FROM qso WHERE lotw_qsl_rcvd = 1", con))
                    return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        // Confirmed-QSO count per log, most first, so a completion message can SHOW that the marking
        // reached every log (not only the active one) - a LoTW confirmation belongs to a contact, so a
        // matching QSO in any log is marked.
        public List<KeyValuePair<string, int>> GetLotwConfirmedCountsByLog()
        {
            var rows = new List<KeyValuePair<string, int>>();
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return rows;
                using (var cmd = new SQLiteCommand(
                    "SELECT l.name, COUNT(q.Id) AS n " +
                    "FROM qso q JOIN logs l ON l.Id = q.log_id " +
                    "WHERE q.lotw_qsl_rcvd = 1 GROUP BY l.name HAVING n > 0 ORDER BY n DESC", con))
                using (var rdr = cmd.ExecuteReader())
                    while (rdr.Read())
                        rows.Add(new KeyValuePair<string, int>(
                            rdr["name"]?.ToString() ?? "(unnamed)", Convert.ToInt32(rdr["n"])));
            }
            return rows;
        }

        // How many QSOs in ONE log are marked confirmed by LoTW. The confirmation marks span the whole
        // database (a LoTW confirmation belongs to a contact, not a log), so a per-log figure is what
        // answers "how many in the log I'm looking at".
        public int GetLotwConfirmedCount(long logId)
        {
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return 0;
                using (var cmd = new SQLiteCommand(
                    "SELECT COUNT(*) FROM qso WHERE lotw_qsl_rcvd = 1 AND log_id = @log", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@log", logId));
                    return Convert.ToInt32(cmd.ExecuteScalar());
                }
            }
        }

        // QRZ counterparts of the three LoTW count helpers above.
        public int GetQrzConfirmedCount()
        {
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return 0;
                using (var cmd = new SQLiteCommand("SELECT COUNT(*) FROM qso WHERE qrz_qsl_rcvd = 1", con))
                    return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        public List<KeyValuePair<string, int>> GetQrzConfirmedCountsByLog()
        {
            var rows = new List<KeyValuePair<string, int>>();
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return rows;
                using (var cmd = new SQLiteCommand(
                    "SELECT l.name, COUNT(q.Id) AS n " +
                    "FROM qso q JOIN logs l ON l.Id = q.log_id " +
                    "WHERE q.qrz_qsl_rcvd = 1 GROUP BY l.name HAVING n > 0 ORDER BY n DESC", con))
                using (var rdr = cmd.ExecuteReader())
                    while (rdr.Read())
                        rows.Add(new KeyValuePair<string, int>(
                            rdr["name"]?.ToString() ?? "(unnamed)", Convert.ToInt32(rdr["n"])));
            }
            return rows;
        }

        public int GetQrzConfirmedCount(long logId)
        {
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return 0;
                using (var cmd = new SQLiteCommand(
                    "SELECT COUNT(*) FROM qso WHERE qrz_qsl_rcvd = 1 AND log_id = @log", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@log", logId));
                    return Convert.ToInt32(cmd.ExecuteScalar());
                }
            }
        }

        // eQSL counterparts of the three count helpers.
        public int GetEqslConfirmedCount()
        {
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return 0;
                using (var cmd = new SQLiteCommand("SELECT COUNT(*) FROM qso WHERE eqsl_qsl_rcvd = 1", con))
                    return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        public List<KeyValuePair<string, int>> GetEqslConfirmedCountsByLog()
        {
            var rows = new List<KeyValuePair<string, int>>();
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return rows;
                using (var cmd = new SQLiteCommand(
                    "SELECT l.name, COUNT(q.Id) AS n " +
                    "FROM qso q JOIN logs l ON l.Id = q.log_id " +
                    "WHERE q.eqsl_qsl_rcvd = 1 GROUP BY l.name HAVING n > 0 ORDER BY n DESC", con))
                using (var rdr = cmd.ExecuteReader())
                    while (rdr.Read())
                        rows.Add(new KeyValuePair<string, int>(
                            rdr["name"]?.ToString() ?? "(unnamed)", Convert.ToInt32(rdr["n"])));
            }
            return rows;
        }

        public int GetEqslConfirmedCount(long logId)
        {
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return 0;
                using (var cmd = new SQLiteCommand(
                    "SELECT COUNT(*) FROM qso WHERE eqsl_qsl_rcvd = 1 AND log_id = @log", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@log", logId));
                    return Convert.ToInt32(cmd.ExecuteScalar());
                }
            }
        }

        // Club Log counterparts of the three count helpers.
        public int GetClublogConfirmedCount()
        {
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return 0;
                using (var cmd = new SQLiteCommand("SELECT COUNT(*) FROM qso WHERE clublog_qsl_rcvd = 1", con))
                    return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        public List<KeyValuePair<string, int>> GetClublogConfirmedCountsByLog()
        {
            var rows = new List<KeyValuePair<string, int>>();
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return rows;
                using (var cmd = new SQLiteCommand(
                    "SELECT l.name, COUNT(q.Id) AS n " +
                    "FROM qso q JOIN logs l ON l.Id = q.log_id " +
                    "WHERE q.clublog_qsl_rcvd = 1 GROUP BY l.name HAVING n > 0 ORDER BY n DESC", con))
                using (var rdr = cmd.ExecuteReader())
                    while (rdr.Read())
                        rows.Add(new KeyValuePair<string, int>(
                            rdr["name"]?.ToString() ?? "(unnamed)", Convert.ToInt32(rdr["n"])));
            }
            return rows;
        }

        public int GetClublogConfirmedCount(long logId)
        {
            lock (_dbLock)
            {
                if (con == null || con.State != System.Data.ConnectionState.Open) return 0;
                using (var cmd = new SQLiteCommand(
                    "SELECT COUNT(*) FROM qso WHERE clublog_qsl_rcvd = 1 AND log_id = @log", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@log", logId));
                    return Convert.ToInt32(cmd.ExecuteScalar());
                }
            }
        }

        // Index that backs the LoTW pending-queue lookups (filter on lotw_status). Idempotent.
        private void EnsureLotwIndex()
        {
            try
            {
                using (var cmd = new SQLiteCommand("CREATE INDEX IF NOT EXISTS idx_qso_lotw_status ON qso(lotw_status)", con))
                    cmd.ExecuteNonQuery();
            }
            catch (Exception ex) { Log.Swallow(ex); }   // optimization only
        }

        // EVERY QUEUE IN THIS FILE IS THE ACTIVE LOG'S QUEUE. A queue counted across all logs told the
        // operator he had 304 QSOs waiting while he was looking at a log that had none of them - they
        // belonged to a log he had not opened for months, and could not be signed from where he stood.
        // Pending lists, counts, clearing, dismissing and re-queueing all follow the log on screen.
        //
        // Returns the QSOs still waiting to be uploaded to LoTW (status 0), oldest first.
        public List<QSO> GetPendingLotwQsos()
        {
            lock (_dbLock)
            {
            var list = new List<QSO>();
            if (con == null || con.State != ConnectionState.Open) return list;
            string stm = "SELECT *, (SELECT name FROM logs WHERE logs.Id = qso.log_id) AS log_name FROM qso WHERE lotw_status = 0 AND log_id = " + ActiveLogId + " ORDER BY date ASC, time ASC, Id ASC";
            using (SQLiteCommand cmd = new SQLiteCommand(stm, con))
            using (SQLiteDataReader rdr = cmd.ExecuteReader())
            {
                while (rdr.Read())
                {
                    QSO q = new QSO();
                    if (rdr["Id"] != null) q.id = int.Parse(rdr["Id"].ToString());
                    if (rdr["comment"] != null) q.Comment = rdr["comment"].ToString();
                    if (rdr["dx_callsign"] != null) q.DXCall = rdr["dx_callsign"].ToString();
                    if (rdr["mode"] != null) q.Mode = rdr["mode"].ToString();
                    if (rdr["submode"] != null) q.SUBMode = rdr["submode"].ToString();
                    if (rdr["exchange"] != null) q.SRX = rdr["exchange"].ToString();
                    if (rdr["frequency"] != null) q.Freq = rdr["frequency"].ToString();
                    if (rdr["band"] != null) q.Band = rdr["band"].ToString();
                    if (rdr["my_callsign"] != null) q.MyCall = rdr["my_callsign"].ToString();
                    if (rdr["operator"] != null) q.Operator = rdr["operator"].ToString();
                    if (rdr["my_square"] != null) q.STX = rdr["my_square"].ToString();
                    if (rdr["my_locator"] != null) q.MyLocator = rdr["my_locator"].ToString();
                    if (rdr["dx_locator"] != null) q.DXLocator = rdr["dx_locator"].ToString();
                    if (rdr["rst_rcvd"] != null) q.RST_RCVD = rdr["rst_rcvd"].ToString();
                    if (rdr["rst_sent"] != null) q.RST_SENT = rdr["rst_sent"].ToString();
                    if (rdr["name"] != null) q.Name = rdr["name"].ToString();
                    if (rdr["country"] != null) q.Country = rdr["country"].ToString();
                    if (rdr["continent"] != null) q.Continent = rdr["continent"].ToString();
                    if (rdr["cq_zone"] != null) q.CQZone = rdr["cq_zone"].ToString();
                    if (rdr["itu_zone"] != null) q.ITUZone = rdr["itu_zone"].ToString();
                    if (rdr["state"] != null) q.State = rdr["state"].ToString();
                    if (rdr["time"] != null) q.Time = rdr["time"].ToString();
                    if (rdr["date"] != null) q.Date = rdr["date"].ToString();
                    if (rdr["prop_mode"] != null) q.PROP_MODE = rdr["prop_mode"].ToString();
                    if (rdr["sat_name"] != null) q.SAT_NAME = rdr["sat_name"].ToString();
                    if (rdr["soapbox"] != null) q.SOAPBOX = rdr["soapbox"].ToString();
                    ReadActivityFields(rdr, q);
                    if (rdr["log_name"] != DBNull.Value) q.LogName = rdr["log_name"].ToString();
                    q.LotwStatus = 0;
                    list.Add(q);
                }
            }
            return list;
            }
        }

        // Number of QSOs with date >= fromDate (yyyyMMdd). Used to preview queue size before reset.
        public int GetQsoCountFromDate(string fromDate)
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            using (var cmd = new SQLiteCommand("SELECT count(Id) FROM qso WHERE date >= @d AND log_id = " + ActiveLogId, con))
            {
                cmd.Parameters.Add(new SQLiteParameter("@d", fromDate));
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
            }
        }

        // Puts many QSOs into one upload state in a SINGLE transaction. One UPDATE per QSO, each
        // committed on its own, is what made queueing 1,908 QSOs from the Log Workshop take long enough
        // to look stuck: SQLite pays for a commit every time. Returns how many rows were written.
        public int SetUploadStatusForMany(IEnumerable<int> ids, string service, int status)
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open || ids == null) return 0;

            // The column is chosen here, from a fixed list, and never taken from the caller as text that
            // reaches SQL.
            string column;
            switch ((service ?? string.Empty).ToLowerInvariant())
            {
                case "lotw": column = "lotw_status"; break;
                case "qrz": column = "qrz_status"; break;
                case "eqsl": column = "eqsl_status"; break;
                case "clublog": column = "clublog_status"; break;
                default: return 0;
            }

            int written = 0;
            try
            {
                using (var transaction = con.BeginTransaction())
                using (var cmd = new SQLiteCommand("UPDATE qso SET " + column + " = @s WHERE Id = @id", con, transaction))
                {
                    var idParam = new SQLiteParameter("@id", 0);
                    cmd.Parameters.Add(new SQLiteParameter("@s", status));
                    cmd.Parameters.Add(idParam);
                    foreach (int id in ids)
                    {
                        idParam.Value = id;
                        written += cmd.ExecuteNonQuery();
                    }
                    transaction.Commit();
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return written;
            }
        }

        // The ids of every QSO in a given upload state for one service - 0 waiting, 1 sent, 2 taken out
        // of the queue. Each of the four state columns is indexed, so this reads the index and never the
        // QSO rows themselves: the whole point is that it can be called after every queue change without
        // costing what re-reading a 28,000-QSO log costs.
        public HashSet<int> GetQsoIdsByUploadStatus(string service, int status)
        {
            lock (_dbLock)
            {
            var ids = new HashSet<int>();
            if (con == null || con.State != ConnectionState.Open) return ids;

            // The column name is chosen here, from a fixed list, and never taken from the caller as text
            // that reaches SQL.
            string column;
            switch ((service ?? string.Empty).ToLowerInvariant())
            {
                case "lotw": column = "lotw_status"; break;
                case "qrz": column = "qrz_status"; break;
                case "eqsl": column = "eqsl_status"; break;
                case "clublog": column = "clublog_status"; break;
                default: return ids;
            }

            try
            {
                using (var cmd = new SQLiteCommand("SELECT Id FROM qso WHERE " + column + " = @s AND log_id = " + ActiveLogId, con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@s", status));
                    using (var rdr = cmd.ExecuteReader())
                        while (rdr.Read()) ids.Add(Convert.ToInt32(rdr.GetValue(0)));
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return ids;
            }
        }

        // Number of QSOs still waiting to be uploaded to LoTW.
        public int GetPendingLotwCount()
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            using (SQLiteCommand cmd = new SQLiteCommand("SELECT count(Id) FROM qso WHERE lotw_status = 0 AND log_id = " + ActiveLogId, con))
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        // Updates the LoTW upload state of a single QSO (0 pending, 1 uploaded, 2 rejected).
        public void SetLotwStatus(int id, int status)
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return;
            using (SQLiteCommand cmd = new SQLiteCommand("UPDATE qso SET lotw_status = @s WHERE Id = @id", con))
            {
                cmd.Parameters.Add(new SQLiteParameter("@s", status));
                cmd.Parameters.Add(new SQLiteParameter("@id", id));
                cmd.ExecuteNonQuery();
            }
            }
        }

        // Resets lotw_status to 0 (pending) for all QSOs on or after the given date string
        // (format "YYYY-MM-DD"). Returns the number of rows affected.
        public int ResetLotwStatusFromDate(string fromDate)
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            using (SQLiteCommand cmd = new SQLiteCommand("UPDATE qso SET lotw_status = 0 WHERE date >= @d AND log_id = " + ActiveLogId, con))
            {
                cmd.Parameters.Add(new SQLiteParameter("@d", fromDate));
                return cmd.ExecuteNonQuery();
            }
            }
        }

        // Dismisses all pending QSOs from the LoTW upload queue (lotw_status 0→2). Uses status 2
        // ("dismissed / will not upload") rather than 1 ("confirmed sent") so cleared QSOs are never
        // falsely counted as having been uploaded. Returns the number dismissed.
        public int ClearLotwQueue()
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            using (SQLiteCommand cmd = new SQLiteCommand("UPDATE qso SET lotw_status = 2 WHERE lotw_status = 0 AND log_id = " + ActiveLogId, con))
                return cmd.ExecuteNonQuery();
            }
        }

        // Removes all pending eQSL QSOs from the upload queue (only those whose callsign has an eQSL
        // account configured, matching the count shown in the Tools menu). Uses status 2 ("dismissed")
        // rather than 1 ("confirmed sent"). Returns how many were cleared.
        public int ClearEqslQueue()
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            using (SQLiteCommand cmd = new SQLiteCommand(
                "UPDATE qso SET eqsl_status = 2 WHERE eqsl_status = 0 AND log_id = " + ActiveLogId + " AND my_callsign IN (SELECT callsign FROM eqsl_accounts)", con))
                return cmd.ExecuteNonQuery();
            }
        }

        // Removes all pending QRZ Logbook QSOs from the upload queue. Uses status 2 ("dismissed")
        // rather than 1 ("confirmed sent"). Returns how many were cleared.
        public int ClearQrzQueue()
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            using (SQLiteCommand cmd = new SQLiteCommand("UPDATE qso SET qrz_status = 2 WHERE qrz_status = 0 AND log_id = " + ActiveLogId, con))
                return cmd.ExecuteNonQuery();
            }
        }

        // Removes all pending Club Log QSOs from the upload queue. Uses status 2 ("dismissed") rather
        // than 1 ("confirmed sent"). Returns how many were cleared.
        public int ClearClublogQueue()
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            using (SQLiteCommand cmd = new SQLiteCommand("UPDATE qso SET clublog_status = 2 WHERE clublog_status = 0 AND log_id = " + ActiveLogId, con))
                return cmd.ExecuteNonQuery();
            }
        }

        // Returns QSOs dismissed from the Club Log queue (clublog_status = 2) — cleared or rejected,
        // not uploaded. Mirrors GetDismissedQrzQsos.
        public List<QSO> GetDismissedClublogQsos()
        {
            lock (_dbLock)
            {
            var list = new List<QSO>();
            if (con == null || con.State != ConnectionState.Open) return list;
            string stm = "SELECT Id, date, time, dx_callsign, band, mode, frequency, (SELECT name FROM logs WHERE logs.Id = qso.log_id) AS log_name FROM qso WHERE clublog_status = 2 AND log_id = " + ActiveLogId + " ORDER BY date DESC, time DESC, Id DESC";
            using (var cmd = new SQLiteCommand(stm, con))
            using (var rdr = cmd.ExecuteReader())
            {
                while (rdr.Read())
                {
                    var q = new QSO();
                    q.id = Convert.ToInt32(rdr["Id"]);
                    q.Date = rdr["date"]?.ToString() ?? string.Empty;
                    q.Time = rdr["time"]?.ToString() ?? string.Empty;
                    q.DXCall = rdr["dx_callsign"]?.ToString() ?? string.Empty;
                    q.Band = rdr["band"]?.ToString() ?? string.Empty;
                    q.Mode = rdr["mode"]?.ToString() ?? string.Empty;
                    q.Freq = rdr["frequency"]?.ToString() ?? string.Empty;
                    q.LogName = rdr["log_name"] == DBNull.Value ? string.Empty : rdr["log_name"].ToString();
                    q.ClublogStatus = 2;
                    list.Add(q);
                }
            }
            return list;
            }
        }

        // Puts every dismissed Club Log QSO (clublog_status = 2) back into the pending queue (0).
        public int RequeueAllClublogDismissed()
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            using (var cmd = new SQLiteCommand("UPDATE qso SET clublog_status = 0 WHERE clublog_status = 2 AND log_id = " + ActiveLogId, con))
                return cmd.ExecuteNonQuery();
            }
        }

        // Returns QSOs dismissed from the LoTW queue (lotw_status = 2) — sent to the queue at some
        // point but explicitly cleared without being uploaded.
        public List<QSO> GetDismissedLotwQsos()
        {
            lock (_dbLock)
            {
            var list = new List<QSO>();
            if (con == null || con.State != ConnectionState.Open) return list;
            string stm = "SELECT Id, date, time, dx_callsign, band, mode, frequency, (SELECT name FROM logs WHERE logs.Id = qso.log_id) AS log_name FROM qso WHERE lotw_status = 2 AND log_id = " + ActiveLogId + " ORDER BY date DESC, time DESC, Id DESC";
            using (var cmd = new SQLiteCommand(stm, con))
            using (var rdr = cmd.ExecuteReader())
            {
                while (rdr.Read())
                {
                    var q = new QSO();
                    q.id = Convert.ToInt32(rdr["Id"]);
                    q.Date = rdr["date"]?.ToString() ?? string.Empty;
                    q.Time = rdr["time"]?.ToString() ?? string.Empty;
                    q.DXCall = rdr["dx_callsign"]?.ToString() ?? string.Empty;
                    q.Band = rdr["band"]?.ToString() ?? string.Empty;
                    q.Mode = rdr["mode"]?.ToString() ?? string.Empty;
                    q.Freq = rdr["frequency"]?.ToString() ?? string.Empty;
                    q.LogName = rdr["log_name"] == DBNull.Value ? string.Empty : rdr["log_name"].ToString();
                    q.LotwStatus = 2;
                    list.Add(q);
                }
            }
            return list;
            }
        }

        public int RequeueAllLotwDismissed()
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            using (var cmd = new SQLiteCommand("UPDATE qso SET lotw_status = 0 WHERE lotw_status = 2 AND log_id = " + ActiveLogId, con))
                return cmd.ExecuteNonQuery();
            }
        }

        public List<QSO> GetDismissedEqslQsos()
        {
            lock (_dbLock)
            {
            var list = new List<QSO>();
            if (con == null || con.State != ConnectionState.Open) return list;
            string stm = "SELECT Id, date, time, dx_callsign, band, mode, frequency, (SELECT name FROM logs WHERE logs.Id = qso.log_id) AS log_name FROM qso WHERE eqsl_status = 2 AND log_id = " + ActiveLogId + " AND my_callsign IN (SELECT callsign FROM eqsl_accounts) ORDER BY date DESC, time DESC, Id DESC";
            using (var cmd = new SQLiteCommand(stm, con))
            using (var rdr = cmd.ExecuteReader())
            {
                while (rdr.Read())
                {
                    var q = new QSO();
                    q.id = Convert.ToInt32(rdr["Id"]);
                    q.Date = rdr["date"]?.ToString() ?? string.Empty;
                    q.Time = rdr["time"]?.ToString() ?? string.Empty;
                    q.DXCall = rdr["dx_callsign"]?.ToString() ?? string.Empty;
                    q.Band = rdr["band"]?.ToString() ?? string.Empty;
                    q.Mode = rdr["mode"]?.ToString() ?? string.Empty;
                    q.Freq = rdr["frequency"]?.ToString() ?? string.Empty;
                    q.LogName = rdr["log_name"] == DBNull.Value ? string.Empty : rdr["log_name"].ToString();
                    q.EqslStatus = 2;
                    list.Add(q);
                }
            }
            return list;
            }
        }

        public int RequeueAllEqslDismissed()
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            using (var cmd = new SQLiteCommand("UPDATE qso SET eqsl_status = 0 WHERE eqsl_status = 2 AND log_id = " + ActiveLogId, con))
                return cmd.ExecuteNonQuery();
            }
        }

        public List<QSO> GetDismissedQrzQsos()
        {
            lock (_dbLock)
            {
            var list = new List<QSO>();
            if (con == null || con.State != ConnectionState.Open) return list;
            string stm = "SELECT Id, date, time, dx_callsign, band, mode, frequency, (SELECT name FROM logs WHERE logs.Id = qso.log_id) AS log_name FROM qso WHERE qrz_status = 2 AND log_id = " + ActiveLogId + " ORDER BY date DESC, time DESC, Id DESC";
            using (var cmd = new SQLiteCommand(stm, con))
            using (var rdr = cmd.ExecuteReader())
            {
                while (rdr.Read())
                {
                    var q = new QSO();
                    q.id = Convert.ToInt32(rdr["Id"]);
                    q.Date = rdr["date"]?.ToString() ?? string.Empty;
                    q.Time = rdr["time"]?.ToString() ?? string.Empty;
                    q.DXCall = rdr["dx_callsign"]?.ToString() ?? string.Empty;
                    q.Band = rdr["band"]?.ToString() ?? string.Empty;
                    q.Mode = rdr["mode"]?.ToString() ?? string.Empty;
                    q.Freq = rdr["frequency"]?.ToString() ?? string.Empty;
                    q.LogName = rdr["log_name"] == DBNull.Value ? string.Empty : rdr["log_name"].ToString();
                    q.QrzStatus = 2;
                    list.Add(q);
                }
            }
            return list;
            }
        }

        public int RequeueAllQrzDismissed()
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            using (var cmd = new SQLiteCommand("UPDATE qso SET qrz_status = 0 WHERE qrz_status = 2 AND log_id = " + ActiveLogId, con))
                return cmd.ExecuteNonQuery();
            }
        }

        // Creates the eqsl_accounts table the first time. The table is managed entirely by hand in
        // Options -> eQSL Service; nothing is ever added automatically.
        private void EnsureEqslAccountsTable()
        {
            if (TableExists("eqsl_accounts")) return;

            string sql = @"
            CREATE TABLE [eqsl_accounts] (
                [Id] INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL
            , [callsign] nvarchar(100) NOT NULL UNIQUE COLLATE NOCASE
            , [username] nvarchar(100) NULL COLLATE NOCASE
            , [password] nvarchar(255) NULL
            );";
            using (var cmd = new SQLiteCommand(sql, con))
                cmd.ExecuteNonQuery();
        }

        // TRY AGAIN: the stations the operator meant to come back to. Filled from the cluster's
        // right-click menu, worked off in the Try Again window. Its own table, not part of a log,
        // because it is not log data - it is a note to self, and it outlives the log that was open
        // when the spot was seen. CREATE TABLE IF NOT EXISTS, never DROP: the list the operator
        // built up must survive every future schema change.
        private void EnsureTryAgainTable()
        {
            try
            {
                using (var cmd = new SQLiteCommand(
                    "CREATE TABLE IF NOT EXISTS [try_again] (" +
                    "[Id] INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL, " +
                    "[dx_callsign] nvarchar(50) NOT NULL COLLATE NOCASE, " +
                    // The stroke-suffix-free identity (4Z5SL/M -> 4Z5SL), stored rather than computed
                    // so "he is in the log now, drop him from the list" is one DELETE instead of a
                    // read-every-row-and-compare.
                    "[call_base] nvarchar(50) NOT NULL COLLATE NOCASE, " +
                    "[freq_text] nvarchar(30) NULL, " +
                    "[mode] nvarchar(20) NULL, " +
                    // The band NAME as the cluster itself worked it out ("20M", "40M"). Stored rather
                    // than derived back out of the frequency, so the colour this row is painted is the
                    // colour that very spot wore in the cluster - no second opinion, no rounding at a
                    // band edge, and no question of whether the frequency was written in kHz or MHz.
                    "[band] nvarchar(20) NULL, " +
                    "[added_utc] nvarchar(20) NULL)", con))
                    cmd.ExecuteNonQuery();

                // For a list created before the band was kept. Those rows simply have no band and are
                // painted in the ordinary text colour, which is what GetBandBrush does with a blank.
                AddColToTable("try_again", "band", "nvarchar(20) NULL");
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        // Every station waiting to be tried, NEWEST FIRST - the last spot sent over is the one the
        // operator is most likely to want, so it is the one at the top.
        // added_utc is stored as "yyyyMMdd HHmmss", which sorts correctly as plain text. Id breaks the
        // tie for two entries added inside the same second.
        public List<TryAgainEntry> GetTryAgainList()
        {
            lock (_dbLock)
            {
            var list = new List<TryAgainEntry>();
            if (con == null || con.State != ConnectionState.Open) return list;
            try
            {
                using (var cmd = new SQLiteCommand(
                    "SELECT Id, dx_callsign, freq_text, mode, band, added_utc FROM try_again " +
                    "ORDER BY added_utc DESC, Id DESC", con))
                using (var rdr = cmd.ExecuteReader())
                {
                    while (rdr.Read())
                    {
                        list.Add(new TryAgainEntry
                        {
                            Id = rdr["Id"] == DBNull.Value ? 0 : Convert.ToInt64(rdr["Id"]),
                            DXCallsign = rdr["dx_callsign"] == DBNull.Value ? string.Empty : rdr["dx_callsign"].ToString(),
                            FreqText = rdr["freq_text"] == DBNull.Value ? string.Empty : rdr["freq_text"].ToString(),
                            Mode = rdr["mode"] == DBNull.Value ? string.Empty : rdr["mode"].ToString(),
                            Band = rdr["band"] == DBNull.Value ? string.Empty : rdr["band"].ToString(),
                            AddedUtc = rdr["added_utc"] == DBNull.Value ? string.Empty : rdr["added_utc"].ToString()
                        });
                    }
                }
            }
            catch (Exception ex) { Log.Swallow(ex); }
            return list;
            }
        }

        // Adds a station to the Try Again list. The SAME station on the SAME frequency in the SAME
        // mode is one entry however many times the operator sends it over - a spot re-posted every
        // few minutes would otherwise fill the list with copies of one station. The same station on
        // another band IS a separate entry: it is a different thing to try.
        // Returns false when the entry was already there.
        public bool AddTryAgain(string callsign, string freqText, string mode, string band)
        {
            lock (_dbLock)
            {
            string call = (callsign ?? string.Empty).Trim().ToUpperInvariant();
            string freq = (freqText ?? string.Empty).Trim();
            string md = (mode ?? string.Empty).Trim().ToUpperInvariant();

            // A FREQUENCY WITH NO CALLSIGN IS A REAL ENTRY. It comes from right-clicking the
            // frequency box in the main window: the operator has heard somebody worth coming back
            // to and cannot read who it is yet, which is the ordinary case on a weak signal or a
            // pile-up. The frequency alone is enough to find him again.
            //
            // So what an entry must have is a frequency OR a callsign, not a callsign. The empty
            // string still satisfies the column's NOT NULL, and everything downstream already
            // copes: no flag, no country, and a blank DX box when Try is pressed - which is
            // correct, because we genuinely do not know who he is.
            //
            // The empty call_base that goes with it is what keeps these rows safe from
            // RemoveTryAgainForCallsign - no callsign can ever be logged as blank, so the sweep
            // that clears a station when he is worked can never match one of these.
            if (con == null || con.State != ConnectionState.Open) return false;
            if (call.Length == 0 && freq.Length == 0) return false;
            try
            {
                using (var dup = new SQLiteCommand(
                    "SELECT count(*) FROM try_again WHERE dx_callsign = @c COLLATE NOCASE " +
                    "AND IFNULL(freq_text,'') = @f AND IFNULL(mode,'') = @m COLLATE NOCASE", con))
                {
                    dup.Parameters.Add(new SQLiteParameter("@c", call));
                    dup.Parameters.Add(new SQLiteParameter("@f", freq));
                    dup.Parameters.Add(new SQLiteParameter("@m", md));
                    if (Convert.ToInt32(dup.ExecuteScalar()) > 0) return false;
                }

                using (var cmd = new SQLiteCommand(
                    "INSERT INTO try_again (dx_callsign, call_base, freq_text, mode, band, added_utc) " +
                    "VALUES (@c, @b, @f, @m, @bd, @t)", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@c", call));
                    cmd.Parameters.Add(new SQLiteParameter("@b", CallsignIdentity.Base(call).ToUpperInvariant()));
                    cmd.Parameters.Add(new SQLiteParameter("@f", freq));
                    cmd.Parameters.Add(new SQLiteParameter("@m", md));
                    cmd.Parameters.Add(new SQLiteParameter("@bd", (band ?? string.Empty).Trim()));
                    cmd.Parameters.Add(new SQLiteParameter("@t", DateTime.UtcNow.ToString("yyyyMMdd HHmmss")));
                    cmd.ExecuteNonQuery();
                }
                return true;
            }
            catch (Exception ex) { Log.Swallow(ex); return false; }
            }
        }

        // Removes one entry, by the row the operator right-clicked.
        public void RemoveTryAgain(long id)
        {
            lock (_dbLock)
            {
            if (id <= 0 || con == null || con.State != ConnectionState.Open) return;
            try
            {
                using (var cmd = new SQLiteCommand("DELETE FROM try_again WHERE Id = @id", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@id", id));
                    cmd.ExecuteNonQuery();
                }
            }
            catch (Exception ex) { Log.Swallow(ex); }
            }
        }

        // Drops a station from the list because he is now in the log. Matched on the stroke-free
        // identity, so logging 4Z5SL/M clears an entry that says 4Z5SL. EVERY entry for that station
        // goes, on whatever band or mode - the operator asked for the row to leave when the callsign
        // is worked, not when that exact frequency is worked.
        // Returns how many entries were removed, so the caller knows whether to refresh the window.
        public int RemoveTryAgainForCallsign(string callsign)
        {
            lock (_dbLock)
            {
            string b = CallsignIdentity.Base((callsign ?? string.Empty).Trim()).ToUpperInvariant();
            if (b.Length == 0 || con == null || con.State != ConnectionState.Open) return 0;
            try
            {
                using (var cmd = new SQLiteCommand("DELETE FROM try_again WHERE call_base = @b COLLATE NOCASE", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@b", b));
                    return cmd.ExecuteNonQuery();
                }
            }
            catch (Exception ex) { Log.Swallow(ex); return 0; }
            }
        }

        // How many stations are waiting. The main window's Try Again button is hidden while this is 0.
        public int GetTryAgainCount()
        {
            lock (_dbLock)
            {
            if (con == null || con.State != ConnectionState.Open) return 0;
            try
            {
                using (var cmd = new SQLiteCommand("SELECT count(Id) FROM try_again", con))
                    return Convert.ToInt32(cmd.ExecuteScalar());
            }
            catch (Exception ex) { Log.Swallow(ex); return 0; }
            }
        }

        private static EqslAccount ReadEqslAccount(SQLiteDataReader rdr)
        {
            return new EqslAccount
            {
                Id = rdr["Id"] == DBNull.Value ? 0 : Convert.ToInt32(rdr["Id"]),
                Callsign = rdr["callsign"] == DBNull.Value ? string.Empty : rdr["callsign"].ToString(),
                Username = rdr["username"] == DBNull.Value ? string.Empty : rdr["username"].ToString(),
                Password = rdr["password"] == DBNull.Value ? string.Empty : rdr["password"].ToString()
            };
        }

        // Returns all eQSL accounts (one row per station callsign), callsign ascending.
        public List<EqslAccount> GetEqslAccounts()
        {
            lock (_dbLock)
            {
            var list = new List<EqslAccount>();
            if (con == null || con.State != ConnectionState.Open) return list;
            using (var cmd = new SQLiteCommand("SELECT Id, callsign, username, password FROM eqsl_accounts ORDER BY callsign ASC", con))
            using (var rdr = cmd.ExecuteReader())
            {
                while (rdr.Read())
                    list.Add(ReadEqslAccount(rdr));
            }
            return list;
            }
        }

        // Returns the eQSL account for a station callsign, or null if there is no row for it.
        public EqslAccount GetEqslAccount(string callsign)
        {
            lock (_dbLock)
            {
            if (string.IsNullOrWhiteSpace(callsign) || con == null || con.State != ConnectionState.Open) return null;
            using (var cmd = new SQLiteCommand("SELECT Id, callsign, username, password FROM eqsl_accounts WHERE callsign = @c COLLATE NOCASE LIMIT 1", con))
            {
                cmd.Parameters.Add(new SQLiteParameter("@c", callsign.Trim()));
                using (var rdr = cmd.ExecuteReader())
                {
                    if (rdr.Read()) return ReadEqslAccount(rdr);
                }
            }
            return null;
            }
        }

        // Inserts (Id == 0) or updates (by Id) an eQSL account row. The row is keyed by its Id so the
        // callsign itself can be edited. Returns false (with an error message) if the callsign is
        // blank or already used by a different row. On a successful insert, account.Id is filled in.
        public bool SaveEqslAccount(EqslAccount account, out string error)
        {
            lock (_dbLock)
            {
            error = null;
            if (account == null) { error = "No account."; return false; }
            if (con == null || con.State != ConnectionState.Open) { error = "Database not available."; return false; }

            string callsign = (account.Callsign ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(callsign)) { error = "Station callsign cannot be empty."; return false; }

            // Reject a callsign already used by another row.
            using (var dup = new SQLiteCommand("SELECT count(*) FROM eqsl_accounts WHERE callsign = @c COLLATE NOCASE AND Id <> @id", con))
            {
                dup.Parameters.Add(new SQLiteParameter("@c", callsign));
                dup.Parameters.Add(new SQLiteParameter("@id", account.Id));
                if (Convert.ToInt32(dup.ExecuteScalar()) > 0)
                {
                    error = "The callsign " + callsign + " is already in the table.";
                    return false;
                }
            }

            if (account.Id == 0)
            {
                using (var cmd = new SQLiteCommand("INSERT INTO eqsl_accounts (callsign, username, password) VALUES (@c,@u,@p)", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@c", callsign));
                    cmd.Parameters.Add(new SQLiteParameter("@u", (object)(account.Username ?? string.Empty)));
                    cmd.Parameters.Add(new SQLiteParameter("@p", (object)(account.Password ?? string.Empty)));
                    cmd.ExecuteNonQuery();
                }
                using (var idCmd = new SQLiteCommand("SELECT last_insert_rowid()", con))
                    account.Id = Convert.ToInt32(idCmd.ExecuteScalar());
            }
            else
            {
                using (var cmd = new SQLiteCommand("UPDATE eqsl_accounts SET callsign = @c, username = @u, password = @p WHERE Id = @id", con))
                {
                    cmd.Parameters.Add(new SQLiteParameter("@c", callsign));
                    cmd.Parameters.Add(new SQLiteParameter("@u", (object)(account.Username ?? string.Empty)));
                    cmd.Parameters.Add(new SQLiteParameter("@p", (object)(account.Password ?? string.Empty)));
                    cmd.Parameters.Add(new SQLiteParameter("@id", account.Id));
                    cmd.ExecuteNonQuery();
                }
            }
            account.Callsign = callsign;
            return true;
            }
        }

        // Removes an eQSL account row by its Id (used by the "Remove" button).
        public void DeleteEqslAccount(int id)
        {
            lock (_dbLock)
            {
            if (id <= 0 || con == null || con.State != ConnectionState.Open) return;
            using (var cmd = new SQLiteCommand("DELETE FROM eqsl_accounts WHERE Id = @id", con))
            {
                cmd.Parameters.Add(new SQLiteParameter("@id", id));
                cmd.ExecuteNonQuery();
            }
            }
        }

        // Function to check if a table exists in the database
        bool TableExists(string tableName)
        {
            using (var command = new SQLiteCommand($"SELECT name FROM sqlite_master WHERE type='table' AND name='{tableName}'", con))
            {
                using (var reader = command.ExecuteReader())
                {
                    return reader.HasRows;
                }
            }
        }

        // Bands where a stored number of 1000 or more can only be kHz, never MHz. 13CM is deliberately
        // absent: 2400 is a plausible reading BOTH as kHz and as MHz (2.4 GHz), so those rows are left
        // alone rather than silently reinterpreted. Same for anything above 70CM.
        private static readonly HashSet<string> UnambiguousKhzBands =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "160M", "80M", "60M", "40M", "30M", "20M", "17M", "15M", "12M", "10M", "6M", "4M", "2M", "70CM" };

        // One QSO whose frequency looks like kHz, and what it would become in MHz.
        public class FreqFix
        {
            public long Id { get; set; }
            public string Callsign { get; set; }
            public string Date { get; set; }
            public string Time { get; set; }
            public string Band { get; set; }
            public string OldFreq { get; set; }
            public string NewFreq { get; set; }
        }

        // Finds QSOs whose frequency was stored in kHz ("14200") and should read MHz ("14.200000").
        // Finds only - nothing is written. The caller shows the operator what would change and applies
        // it with ApplyFrequencyFixes only if they agree.
        //
        // convertBandToFreq used to hand back kHz while the rest of the program speaks MHz, so every
        // QSO logged with a band but no frequency got a value a thousand times too high. It shows in
        // the log grid next to proper MHz values, and went out in ADIF uploads as a frequency thousands
        // of MHz outside its own band.
        //
        // Deliberately timid, because this is the operator's logged data:
        //   * the QSO must already carry a band, and that band must be one where kHz is unambiguous;
        //   * dividing by 1000 must land the QSO inside that same band.
        // Anything else - a band-less row, an odd value, a microwave contact - is never offered.
        // READ EACH QSO ONCE IN THE LIFE OF THE LOG, NOT ONCE EVERY MORNING.
        //
        // "CAST(frequency AS REAL) >= 1000" is a condition no index can answer, so SQLite reads every
        // QSO in the file - and it was doing that at every single start, on the thread that draws the
        // window. Measured on this operator's 400 MB log: seven to eight seconds in which the window
        // could not answer at all, caught in the act by a sampler outside the program - the thread was
        // inside SQLite, inside ReadFile, waiting on the disk, for the whole of it. It looked like a
        // freeze that came and went, because a start soon after the last one found the file still in
        // Windows's memory and cost nothing.
        //
        // So the caller remembers the highest QSO number already read, and only QSOs newer than that
        // are looked at: "Id > @since" IS a condition the primary key answers - SQLite says
        // "SEARCH qso USING INTEGER PRIMARY KEY (rowid>?)" instead of "SCAN qso". New and imported
        // QSOs are still checked; the old ones are never read again.
        //
        // 'alsoTheseIds' brings back the handful the operator was already asked about and said "not
        // now" to, so declining is not the same as never being asked again. They are fetched by
        // number, which is instant however large the log.
        public List<FreqFix> FindKhzFrequencyFixes(long sinceId, IList<long> alsoTheseIds, out long highestIdRead)
        {
            var fixes = new List<FreqFix>();
            highestIdRead = sinceId;

            try
            {
                // How far this reading gets. Taken BEFORE the search, so a QSO logged while it runs is
                // left for next time rather than being counted as read without having been.
                using (var top = new SQLiteCommand("SELECT MAX(Id) FROM qso", con))
                {
                    object v = top.ExecuteScalar();
                    if (v != null && v != DBNull.Value) highestIdRead = Convert.ToInt64(v);
                }
                if (highestIdRead < sinceId) highestIdRead = sinceId;

                using (var read = new SQLiteCommand(
                    "SELECT Id, dx_callsign, date, time, band, frequency FROM qso " +
                    "WHERE Id > @since AND CAST(frequency AS REAL) >= 1000", con))
                {
                    read.Parameters.AddWithValue("@since", sinceId);
                    CollectKhzFrequencyFixes(read, fixes);
                }

                if (alsoTheseIds != null && alsoTheseIds.Count > 0)
                {
                    var numbers = new List<string>();
                    foreach (long id in alsoTheseIds)
                        if (id > 0 && id <= sinceId) numbers.Add(id.ToString(CultureInfo.InvariantCulture));

                    // Built from numbers this method turned into text itself, never from anything typed.
                    if (numbers.Count > 0)
                        using (var again = new SQLiteCommand(
                            "SELECT Id, dx_callsign, date, time, band, frequency FROM qso " +
                            "WHERE Id IN (" + string.Join(",", numbers.ToArray()) + ")", con))
                            CollectKhzFrequencyFixes(again, fixes);
                }

                // The ORDER BY was in the query and is done here instead: the list is a handful of rows,
                // and asking SQLite to sort it meant a temporary index built over the whole search.
                fixes.Sort((a, b) =>
                {
                    int byDate = string.CompareOrdinal(a.Date ?? string.Empty, b.Date ?? string.Empty);
                    if (byDate != 0) return byDate;
                    return string.CompareOrdinal(a.Time ?? string.Empty, b.Time ?? string.Empty);
                });
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return fixes;
        }

        // The timid part, shared by both searches: which of the rows that came back are really a
        // frequency written in kHz, and what it would become.
        private void CollectKhzFrequencyFixes(SQLiteCommand read, List<FreqFix> fixes)
        {
            using (var rdr = read.ExecuteReader())
            {
                while (rdr.Read())
                {
                    string band = rdr["band"]?.ToString()?.Trim();
                    string freq = rdr["frequency"]?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(band) || string.IsNullOrWhiteSpace(freq)) continue;
                    if (!UnambiguousKhzBands.Contains(band)) continue;

                    string mhz = HolyParser.HolyLogParser.NormalizeFreqToMhz(freq);
                    if (string.IsNullOrWhiteSpace(mhz)) continue;

                    // The rewritten value has to agree with the band the operator logged.
                    if (!string.Equals(HolyParser.HolyLogParser.convertFreqToBand(mhz), band,
                                       StringComparison.OrdinalIgnoreCase)) continue;

                    // Stored with six decimals ("14.200000") to match how frequencies already look
                    // in the log, so a repaired row is indistinguishable from an untouched one in
                    // the grid. The trimmed form the normaliser returns is only for ADIF output.
                    double value;
                    if (!double.TryParse(mhz, System.Globalization.NumberStyles.Float,
                                         System.Globalization.CultureInfo.InvariantCulture, out value))
                        continue;

                    long id = Convert.ToInt64(rdr["Id"]);

                    // The two searches can overlap - a declined QSO that is also newer than the mark.
                    bool already = false;
                    for (int i = 0; i < fixes.Count; i++)
                        if (fixes[i].Id == id) { already = true; break; }
                    if (already) continue;

                    fixes.Add(new FreqFix
                    {
                        Id = id,
                        Callsign = rdr["dx_callsign"]?.ToString() ?? string.Empty,
                        Date = rdr["date"]?.ToString() ?? string.Empty,
                        Time = rdr["time"]?.ToString() ?? string.Empty,
                        Band = band,
                        OldFreq = freq,
                        NewFreq = value.ToString("0.000000",
                                                 System.Globalization.CultureInfo.InvariantCulture)
                    });
                }
            }
        }

        // Writes the frequencies found by FindKhzFrequencyFixes. Returns how many rows were changed.
        public int ApplyFrequencyFixes(IList<FreqFix> fixes)
        {
            if (fixes == null || fixes.Count == 0) return 0;
            // Under the lock like every other write (2026-12-27): beside them, a QSO saved at that moment
            // could become part of this repair's save, and be undone with it.
            lock (_dbLock)
            try
            {
                using (var tx = con.BeginTransaction())
                {
                    using (var upd = new SQLiteCommand("UPDATE qso SET frequency = @f WHERE Id = @id", con, tx))
                    {
                        upd.Parameters.Add(new SQLiteParameter("@f"));
                        upd.Parameters.Add(new SQLiteParameter("@id"));
                        foreach (var fix in fixes)
                        {
                            upd.Parameters["@f"].Value = fix.NewFreq;
                            upd.Parameters["@id"].Value = fix.Id;
                            upd.ExecuteNonQuery();
                        }
                    }
                    tx.Commit();
                }
                Log.Warn($"Frequency repair: {fixes.Count} QSO(s) stored in kHz were rewritten as MHz.");
                return fixes.Count;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return 0; }
        }

        // THE TABLE CHECK RUNS AS ONE SAVE (2026-11-25). It makes about a hundred small writes at every
        // start - six fixed tables rebuilt, triggers dropped and made again, columns and indexes checked -
        // and each one used to be its own save, waiting for the disk every time: 562 ms of an 835 ms open
        // on his PC. Measured on a copy of his log, the six fixed tables alone: 210 ms one by one, 45 ms
        // as one save. None of the steps below starts a save of its own (checked: no BeginTransaction
        // anywhere under UpdateSchemaSteps), so nothing nests. If a step throws, the whole check is undone
        // and the open fails exactly as it did before - the file is left as it was, never half-changed,
        // and the sync triggers are never left dropped on disk.
        private void UpdateSchema()
        {
            using (var tx = con.BeginTransaction())
            {
                UpdateSchemaSteps();
                tx.Commit();
            }
        }

        private void UpdateSchemaSteps()
        {
            // The upgrades below may rewrite many QSOs, and every computer runs them for itself - they are
            // not changes the operator made, so they must not land in the diary. The journal's triggers
            // are put back at the end (EnsureSyncJournal).
            DropSyncJournalTriggers();
            string createTable_qso = @"
            CREATE TABLE [qso] (
                [Id] INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL
            , [my_callsign] nvarchar(100) NOT NULL COLLATE NOCASE
            , [operator] nvarchar(100) NULL COLLATE NOCASE
            , [my_square] nvarchar(100) NULL COLLATE NOCASE
            , [my_locator] nvarchar(100) NULL COLLATE NOCASE
            , [dx_locator] nvarchar(100) NULL COLLATE NOCASE
            , [frequency] nvarchar(100) NULL COLLATE NOCASE
            , [band] nvarchar(100) NOT NULL COLLATE NOCASE
            , [dx_callsign] nvarchar(100) NOT NULL COLLATE NOCASE
            , [rst_rcvd] nvarchar(100) NULL COLLATE NOCASE
            , [rst_sent] nvarchar(100) NULL COLLATE NOCASE
            , [date] nvarchar(100) NOT NULL COLLATE NOCASE
            , [time] nvarchar(100) NOT NULL COLLATE NOCASE
            , [mode] nvarchar(100) NOT NULL COLLATE NOCASE
            , [submode] nvarchar(100) NULL COLLATE NOCASE
            , [exchange] nvarchar(100) NULL COLLATE NOCASE
            , [comment] nvarchar(500) NULL COLLATE NOCASE
            , [name] nvarchar(500) NULL COLLATE NOCASE
            , [country] nvarchar(100) NULL COLLATE NOCASE
            , [continent] nvarchar(100) NULL COLLATE NOCASE
            , [cq_zone] nvarchar(10) NULL COLLATE NOCASE
            , [itu_zone] nvarchar(10) NULL COLLATE NOCASE
            , [state] nvarchar(20) NULL COLLATE NOCASE
            , [qth] nvarchar(100) NULL COLLATE NOCASE
            , [dxcc] INTEGER NULL
            , [prop_mode] nvarchar(100) NULL COLLATE NOCASE
            , [sat_name] nvarchar(100) NULL COLLATE NOCASE
            , [soapbox] nvarchar(100) NULL COLLATE NOCASE
            , [iota] nvarchar(20) NULL COLLATE NOCASE
            , [sota_ref] nvarchar(30) NULL COLLATE NOCASE
            , [pota_ref] nvarchar(100) NULL COLLATE NOCASE
            , [wwff_ref] nvarchar(30) NULL COLLATE NOCASE
            , [sig] nvarchar(50) NULL COLLATE NOCASE
            , [sig_info] nvarchar(100) NULL COLLATE NOCASE
            , [my_wwff_ref] nvarchar(30) NULL COLLATE NOCASE
            , [my_pota_ref] nvarchar(60) NULL COLLATE NOCASE
            , [credit_granted] nvarchar(200) NULL COLLATE NOCASE
            , [cnty] nvarchar(100) NULL COLLATE NOCASE
            , [qsl_via] nvarchar(100) NULL COLLATE NOCASE
            , [qsl_rdate] nvarchar(20) NULL COLLATE NOCASE
            , [qsl_sent] nvarchar(10) NULL COLLATE NOCASE
            , [contest_id] nvarchar(50) NULL COLLATE NOCASE
            , [time_off] nvarchar(20) NULL COLLATE NOCASE
            , [date_off] nvarchar(20) NULL COLLATE NOCASE
            , [extra_adif] text NULL
            , [eqsl_status] INTEGER NOT NULL DEFAULT 0
            , [qrz_status] INTEGER NOT NULL DEFAULT 0
            , [qrz_logid] nvarchar(50) NULL
            , [lotw_status] INTEGER NOT NULL DEFAULT 0
            , [clublog_status] INTEGER NOT NULL DEFAULT 0
            );";

            string createTable_categories = @"
            DROP TABLE IF EXISTS[categories];
            CREATE TABLE [categories] (
                [Id] INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL
            , [name] nvarchar(100) NOT NULL COLLATE NOCASE
            , [description] nvarchar(100) NOT NULL COLLATE NOCASE
            , [event_id] bigint NOT NULL
            );
            INSERT INTO [categories] ([Id],[name],[description],[event_id]) VALUES (
            1,'','NONE',1);
            INSERT INTO [categories] ([Id],[name],[description],[event_id]) VALUES (
            2,'POR','Portable (1 Square)',1);
            INSERT INTO [categories] ([Id],[name],[description],[event_id]) VALUES (
            3,'M5','Mobile 5 (5 Squares)',1);
            INSERT INTO [categories] ([Id],[name],[description],[event_id]) VALUES (
            4,'M10','Mobile 10 (10 Squares)',1);
            INSERT INTO [categories] ([Id],[name],[description],[event_id]) VALUES (
            5,'YN','YN (Under 20 / License < 3 Years)',1);";

            string createTable_radio_events = @"
            DROP TABLE IF EXISTS[radio_events];
            CREATE TABLE [radio_events] (
                [Id] INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL
            , [name] nvarchar(100) NOT NULL COLLATE NOCASE
            , [description] nvarchar(100) NOT NULL COLLATE NOCASE
            , [is_categories] INTEGER NOT NULL COLLATE NOCASE
            );
            INSERT INTO [radio_events] ([Id],[name],[description],[is_categories]) VALUES (
            1,'holyland','Holyland Contest',1);
            INSERT INTO [radio_events] ([Id],[name],[description],[is_categories]) VALUES (
            2,'sukot','Sukot',1);
            INSERT INTO [radio_events] ([Id],[name],[description],[is_categories]) VALUES (
            3,'iarc','IARC Event',1);";

            string createTable_bands = @"DROP TABLE IF EXISTS[bands];
            CREATE TABLE [bands] (
                [Id] INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL
            , [name] nvarchar(100) NOT NULL COLLATE NOCASE
            , [description] nvarchar(100) NOT NULL COLLATE NOCASE
            , [event_id] bigint NOT NULL
            );
            INSERT INTO [bands] ([Id],[name],[description],[event_id]) VALUES (
            1,'ALL','ALL',1);
            INSERT INTO [bands] ([Id],[name],[description],[event_id]) VALUES (
            2,'10','10M',1);
            INSERT INTO [bands] ([Id],[name],[description],[event_id]) VALUES (
            3,'15','15M',1);
            INSERT INTO [bands] ([Id],[name],[description],[event_id]) VALUES (
            4,'20','20M',1);
            INSERT INTO [bands] ([Id],[name],[description],[event_id]) VALUES (
            5,'40','40M',1);
            INSERT INTO [bands] ([Id],[name],[description],[event_id]) VALUES (
            6,'80','80M',1);";

            string createTable_operators = @"DROP TABLE IF EXISTS[operators];
            CREATE TABLE [operators] (
                [Id] INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL
            , [name] nvarchar(100) NOT NULL COLLATE NOCASE
            , [description] nvarchar(100) NOT NULL COLLATE NOCASE
            , [event_id] bigint NOT NULL
            );
            INSERT INTO [operators] ([Id],[name],[description],[event_id]) VALUES (
            1,'SINGLE-OP','SINGLE-OP',1);
            INSERT INTO [operators] ([Id],[name],[description],[event_id]) VALUES (
            2,'MULTI-OP','MULTI-OP',1);
            INSERT INTO [operators] ([Id],[name],[description],[event_id]) VALUES (
            3,'CHECKLOG','CHECKLOG',1);
            INSERT INTO [operators] ([Id],[name],[description],[event_id]) VALUES (
            4,'SWL','SWL',1);";

            string createTable_power = @"DROP TABLE IF EXISTS[power];
            CREATE TABLE [power] (
                [Id] INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL
            , [name] nvarchar(100) NOT NULL COLLATE NOCASE
            , [description] nvarchar(100) NOT NULL COLLATE NOCASE
            , [event_id] bigint NOT NULL
            );
            INSERT INTO [power] ([Id],[name],[description],[event_id]) VALUES (
            1,'HIGH','High (>100W)',1);
            INSERT INTO [power] ([Id],[name],[description],[event_id]) VALUES (
            2,'LOW','Low (<100W)',1);
            INSERT INTO [power] ([Id],[name],[description],[event_id]) VALUES (
            3,'QRP','QRP(<10W)',1);";

            string createTable_modes = @"DROP TABLE IF EXISTS[modes];
            CREATE TABLE [modes] (
                [Id] INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL
            , [name] nvarchar(100) NOT NULL COLLATE NOCASE
            , [description] nvarchar(100) NOT NULL COLLATE NOCASE
            , [event_id] bigint NOT NULL
            );
            INSERT INTO [modes] ([Id],[name],[description],[event_id]) VALUES (
            1,'MIX','MIX',1);
            INSERT INTO [modes] ([Id],[name],[description],[event_id]) VALUES (
            2,'SSB','SSB',1);
            INSERT INTO [modes] ([Id],[name],[description],[event_id]) VALUES (
            3,'CW','CW',1);
            INSERT INTO [modes] ([Id],[name],[description],[event_id]) VALUES (
            4,'VHF/UHF','VHF/UHF',2);
            INSERT INTO [modes] ([Id],[name],[description],[event_id]) VALUES (
            5,'VHF','VHF',2);
            INSERT INTO [modes] ([Id],[name],[description],[event_id]) VALUES (
            6,'UHF','UHF',2);
            INSERT INTO [modes] ([Id],[name],[description],[event_id]) VALUES (
            7,'MIX','MIX',3);";

            if (!TableExists("qso"))
            {
                using (var command = new SQLiteCommand(createTable_qso, con))
                {
                    command.ExecuteNonQuery();
                }
            }
            else
            {
                AddColToTable("qso", "my_callsign", "nvarchar(100) NOT NULL");
                AddColToTable("qso", "operator", "nvarchar(100) NULL");
                AddColToTable("qso", "my_square", "nvarchar(100) NULL");
                AddColToTable("qso", "my_locator", "nvarchar(100) NULL");
                AddColToTable("qso", "dx_locator", "nvarchar(100) NULL");
                AddColToTable("qso", "dx_callsign", "nvarchar(100) NOT NULL");
                AddColToTable("qso", "prop_mode", "nvarchar(100) NULL");
                AddColToTable("qso", "sat_name", "nvarchar(100) NULL");
                AddColToTable("qso", "soapbox", "nvarchar(100) NULL");
                AddColToTable("qso", "cq_zone", "nvarchar(10) NULL");
                AddColToTable("qso", "itu_zone", "nvarchar(10) NULL");
            }
            AddColToTable("qso", "state", "nvarchar(20) NULL");   // ADIF STATE (worked station's subdivision)
            AddColToTable("qso", "qth", "nvarchar(100) NULL");    // ADIF QTH (the worked station's town)
            AddColToTable("qso", "distance", "INTEGER NULL");     // ADIF DISTANCE (km), filled on save
            // THE ADIF DXCC ENTITY NUMBER. The country's identity, as opposed to its name - fixed,
            // unique, never reused, and what an award is counted on. The log held only the name.
            AddColToTable("qso", "dxcc", "INTEGER NULL");
            // Activity-program references. POTA is the wide one on purpose: ADIF allows a comma-
            // separated LIST there, because a contact can be inside two overlapping parks at once.
            AddColToTable("qso", "iota", "nvarchar(20) NULL");
            AddColToTable("qso", "sota_ref", "nvarchar(30) NULL");
            AddColToTable("qso", "pota_ref", "nvarchar(100) NULL");
            AddColToTable("qso", "wwff_ref", "nvarchar(30) NULL");
            AddColToTable("qso", "sig", "nvarchar(50) NULL");
            AddColToTable("qso", "sig_info", "nvarchar(100) NULL");
            // MY park while activating one (ADIF MY_WWFF_REF), from the box beside Activity = WWFF.
            AddColToTable("qso", "my_wwff_ref", "nvarchar(30) NULL");
            // MY POTA park while activating one (ADIF MY_POTA_REF), from the box beside Activity = POTA.
            AddColToTable("qso", "my_pota_ref", "nvarchar(60) NULL");
            // The operator's AWARD and QSL record, imported from whatever program they used before.
            // credit_granted is the ARRL's own list of awards granted for a QSO, and is the only thing in
            // a log that can answer "what have I actually been credited with" - a different question from
            // "what is confirmed". cnty is what USA-CA counts. The rest complete the QSL story: who the
            // card goes via, when it arrived, whether one was sent, and which contest the QSO belongs to.
            AddColToTable("qso", "credit_granted", "nvarchar(200) NULL");
            AddColToTable("qso", "cnty", "nvarchar(100) NULL");
            AddColToTable("qso", "qsl_via", "nvarchar(100) NULL");
            AddColToTable("qso", "qsl_rdate", "nvarchar(20) NULL");
            AddColToTable("qso", "qsl_sent", "nvarchar(10) NULL");
            AddColToTable("qso", "contest_id", "nvarchar(50) NULL");
            AddColToTable("qso", "time_off", "nvarchar(20) NULL");
            AddColToTable("qso", "date_off", "nvarchar(20) NULL");
            // ADIF NOTES: free text about the contact, imported from whatever program logged it before -
            // an award granted, a QSL note, whatever the operator himself wrote down. It used to be
            // dropped into extra_adif with everything else HolyLogger has no column for, unreadable
            // without opening the raw export; it is a column of its own now, the same promotion the
            // fields above it were given. No length limit, for the same reason extra_adif has none.
            AddColToTable("qso", "notes", "text NULL");
            // LOSSLESS IMPORT: every ADIF field of an imported record that HolyLogger has no column of
            // its own for, kept verbatim and written back out on export. Untyped text with no length
            // limit on purpose - it holds whatever the operator's previous program wrote, which is not
            // ours to truncate. Measured on a real 28,366-QSO Log4OM log: ~900 bytes per QSO.
            AddColToTable("qso", "extra_adif", "text NULL");
            AddEqslStatusColumn();
            AddQrzColumns();
            AddLotwColumns();
            AddLotwConfirmationColumns();
            AddQrzConfirmationColumns();
            AddEqslConfirmationColumns();
            AddClublogConfirmationColumns();
            AddPaperConfirmationColumn();
            AddClublogColumn();
            // WHAT THE LOG FIXER HAS ALREADY BEEN TOLD ABOUT THIS CONTACT:
            //   0  never checked - it has not been through a run that was answered
            //   1  checked and corrected
            //   2  a problem was shown, and he approved the log's own value on his own judgement
            //   3  checked and nothing was wrong with it
            //   4  the same approval as 2, given after an AI had read the contact and backed the log
            // 3 is what makes "never checked" mean "new since the last time I pressed Fix". Without it
            // a clean contact stayed at 0 for ever, and the never-checked count never fell below the
            // size of the log. Every existing QSO starts at 0, which is right - nothing in an old
            // database has been through the Fixer's question yet.
            AddColToTable("qso", "review_state", "INTEGER NOT NULL DEFAULT 0");
            // The answer for each kind of problem by itself (FixerMarks, 2026-12-31).
            AddColToTable("qso", "fixer_marks", "TEXT NULL");
            AddColToTable("qso", "log_id", "INTEGER NULL");  // each QSO belongs to a named Log
            EnsureLogsTable();
            EnsureLogStateTable();
            EnsureDbStateTable();
            EnsureFixHistoryTable();

            // ── THE 2s THAT NEVER MEANT ANYTHING ────────────────────────────────────────────────
            //
            // review_state 2 is "he looked at this contact and left it as it was". An early build wrote
            // it on the way OUT of the Fixer, from a question nobody had asked for, and marked 4,522
            // contacts that way in one evening. That question was removed and the scan was taught to
            // read only 1, so those 2s have sat in the file meaning nothing ever since.
            //
            // Now 2 is written deliberately - the rows he was looking at and did not tick when he
            // pressed Fix - and the chooser counts them. The old ones would be counted as decisions he
            // never made, so they are cleared once, to 0, which is what they always were. Once, not on
            // every start: after this, every 2 in the file is his.
            try
            {
                if (GetDbState("review_state_2_cleared") != "1")
                {
                    using (var clearOldTwos = new SQLiteCommand(
                        "UPDATE qso SET review_state = 0 WHERE review_state = 2", con))
                        clearOldTwos.ExecuteNonQuery();
                    SetDbState("review_state_2_cleared", "1");
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            // Real-time copy-to-log feature: a log may copy its new QSOs into another log.
            AddColToTable("logs", "copy_target_log_id", "INTEGER NULL");   // where this log's new QSOs are copied (NULL = off)
            AddColToTable("logs", "log_callsign", "nvarchar(50) NULL");    // this log's station-callsign identity
            AddColToTable("logs", "log_operator", "nvarchar(50) NULL");    // this log's operator identity
            AddColToTable("qso", "source_qso_id", "INTEGER NULL");         // on a copied QSO: Id of the original it came from
            // A contest log must never be a copy TARGET; clear any setting that points at one.
            try
            {
                using (var fixCopy = new SQLiteCommand(
                    "UPDATE logs SET copy_target_log_id = NULL WHERE copy_target_log_id IN (SELECT Id FROM logs WHERE event_type IS NOT NULL AND event_type <> '')", con))
                    fixCopy.ExecuteNonQuery();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            // A copy-target on a log that has no identity is meaningless (you can't even log into an
            // identity-less log). Clear those so the Log Manager never shows "copies to X" without an identity.
            try
            {
                using (var fixNoId = new SQLiteCommand(
                    "UPDATE logs SET copy_target_log_id = NULL WHERE copy_target_log_id IS NOT NULL AND " +
                    "(log_callsign IS NULL OR trim(log_callsign) = '')", con))
                    fixNoId.ExecuteNonQuery();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            // A copied QSO (source_qso_id set) must never be uploaded on its own -- the original handles it.
            // Earlier builds inherited the source's pending status, so copies of live QSOs sat in the upload
            // queues alongside their originals (the SAME contact queued twice). Mark every still-pending copy
            // "already handled" (1) so each contact is offered to each service exactly once (from the original).
            try
            {
                using (var fixCopies = new SQLiteCommand(
                    "UPDATE qso SET eqsl_status = 1, qrz_status = 1, lotw_status = 1, clublog_status = 1 " +
                    "WHERE source_qso_id IS NOT NULL AND " +
                    "(eqsl_status = 0 OR qrz_status = 0 OR lotw_status = 0 OR clublog_status = 0)", con))
                    fixCopies.ExecuteNonQuery();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            EnsureArrlGrantedTable();   // before AddSyncIds: it is a synced table
            AddSyncIds();
            EnsureEqslAccountsTable();
            EnsureTryAgainTable();
            EnsureEqslIndexes();
            EnsureQrzIndexes();
            EnsureLotwIndex();
            EnsureClublogIndex();
            EnsureLogIdIndex();
            using (var command = new SQLiteCommand(createTable_categories, con))
            {
                command.ExecuteNonQuery();
            }
            using (var command = new SQLiteCommand(createTable_radio_events, con))
            {
                command.ExecuteNonQuery();
            }
            using (var command = new SQLiteCommand(createTable_bands, con))
            {
                command.ExecuteNonQuery();
            }
            using (var command = new SQLiteCommand(createTable_operators, con))
            {
                command.ExecuteNonQuery();
            }
            using (var command = new SQLiteCommand(createTable_power, con))
            {
                command.ExecuteNonQuery();
            }
            using (var command = new SQLiteCommand(createTable_modes, con))
            {
                command.ExecuteNonQuery();
            }
            EnsureSyncJournal();   // last: its triggers name every column the steps above may have added
        }
    }

    // One eQSL account, keyed by the station callsign it is used for. The username is the eQSL
    // login (normally the callsign itself, but kept separate so it can differ).
    public class EqslAccount
    {
        public int Id { get; set; }   // 0 = not yet saved (a new row)
        public string Callsign { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }
    }

    // A named Log and its computed stats, for the View Logs window.
    public class LogInfo
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public string EventType { get; set; }   // contest name, or "" for a normal day-by-day log
        public int QsoCount { get; set; }
        public string StartDate { get; set; }   // first QSO date in the log (min)
        public string EndDate { get; set; }     // last QSO date in the log (max)
        public long? CopyTargetLogId { get; set; }  // this log copies its new QSOs into this log (null = off)
        public string Callsign { get; set; }        // this log's station-callsign identity
        public string Operator { get; set; }        // this log's operator identity
    }

    // One station callsign a log holds QSOs under (or its current one), with how many QSOs use it.
    // A log is allowed to hold more than one over the years: an operator whose callsign changes keeps
    // the same log rather than splitting his life's work in two.
    public class LogCallsignUse
    {
        public string Callsign { get; set; }
        public int Count { get; set; }
        public bool IsCurrent { get; set; }
        public string Display => Callsign + "   (" + Count.ToString("N0") + " QSOs)" + (IsCurrent ? "   — current" : "");
    }

    // A (station callsign, operator) pair found in a log's QSOs, with how many use it — used to pre-fill
    // and offer choices when assigning a log's permanent identity.
    public class LogIdentityCandidate
    {
        public string Callsign { get; set; }
        public string Operator { get; set; }
        public int Count { get; set; }
        public string Display => Callsign + " / " + Operator + "   (" + Count.ToString("N0") + " QSOs)";
    }

    // Station-callsign comparison for log identity. A stroke ADDED AFTER the call does not change the
    // station's identity: 4Z5SL, 4Z5SL/M, 4Z5SL/2 and 4Z5SL/P are all the same station. A stroke BEFORE
    // the call is a different station: 4X/OK1DL is OK1DL operating from Israel, not the same station
    // callsign as OK1DL at home — so a leading country prefix stays part of the identity.
    // (Not the same as Services.getBareCallsign, which strips the leading prefix too.)
    // One station on the Try Again list: who, where, and in what mode. A plain record - the window
    // shows it, the Try button hands it to the radio, and that is all it has to do. It is NOT a QSO
    // and is deliberately not one: nothing here has been worked yet.
    public class TryAgainEntry : System.ComponentModel.INotifyPropertyChanged
    {
        public long Id { get; set; }
        public string DXCallsign { get; set; }
        // Kept exactly as the cluster spotted it, so the Try button tunes to the same place the spot
        // said. TuneToClusterSpot already accepts either kHz or MHz and works out which.
        public string FreqText { get; set; }
        public string Mode { get; set; }
        // The band name the cluster gave this spot ("20M"). Kept only so the frequency can be painted
        // the band's colour, exactly as the cluster paints it.
        public string Band { get; set; }
        // Stored as "yyyyMMdd HHmmss" UTC - sortable as plain text, which is what the list is ordered on.
        public string AddedUtc { get; set; }

        // WHAT TO CALL A ROW THAT HAS NO CALLSIGN. An entry made by right-clicking the frequency box
        // has only a frequency: the operator heard somebody worth returning to and could not read
        // who. A blank in the callsign column would look like a fault, and "Delete " with nothing
        // after it reads like one, so both use this instead.
        //
        // A QUESTION MARK, not "Unknown" or "No callsign". It is the shortest true thing, it does
        // not stretch the column, and it is what an operator writes on paper in exactly this
        // situation.
        public string DisplayCall
        {
            get
            {
                string call = (DXCallsign ?? string.Empty).Trim();
                return call.Length > 0 ? call : "?";
            }
        }

        // The country's flag and its name, for the callsign column. NOT columns in the try_again table
        // and deliberately so: they are worked out from the callsign each time the list is read, so a
        // later country-file update corrects an entry that was already sitting on the list, and a
        // database written on one machine does not carry another machine's image paths around with it.
        // Filled in by the Try Again window - resolving a callsign to a country is not the database's job.
        public string FlagPath { get; set; }
        public string Country { get; set; }

        // The band's colour, for the frequency text. Filled in by the window from the same
        // MainWindow.GetBandBrush the cluster's own frequency column uses, so the two agree; a brush is
        // a screen thing and has no business being worked out down here.
        public System.Windows.Media.Brush FreqBrush { get; set; }

        // THE ROW THE RIGHT-CLICK MENU IS ABOUT, and the only thing that paints a row in the Try Again
        // window. It is deliberately NOT the DataGrid's own selection: the grid selects on a left click
        // too, and a left click must leave the list looking exactly as it found it. Trying to undo the
        // grid's selection instead of replacing it meant the row was painted and then unpainted a moment
        // later, which is worse than either.
        private bool _isMarked;
        public bool IsMarked
        {
            get { return _isMarked; }
            set
            {
                if (_isMarked == value) return;
                _isMarked = value;
                var handler = PropertyChanged;
                if (handler != null) handler(this, new System.ComponentModel.PropertyChangedEventArgs("IsMarked"));
            }
        }

        // HOW LONG HE HAS BEEN WAITING, so nobody has to work it out. This replaced a column that
        // printed the clock time the station was copied in: reading "22:14" and subtracting it from the
        // wall clock is exactly the arithmetic the operator should not be doing.
        //
        // Rounded down, deliberately. "6 min" turning into "7 min" a moment early would be wrong in the
        // one direction that matters here: a spot is never fresher than it is said to be.
        //
        // ONE UNIT ONLY - minutes - and everything past the hour is "60+". Hours and days were spelled
        // out at first ("1 h 05", "2 days") and that was more precision than the answer is worth: past
        // an hour the station has gone, and how long ago he went changes nothing about what to do next.
        // A single unit also means no two rows have to be compared across units to see which is fresher.
        // "now" is the one exception, for under a minute, because "0 min" reads like a fault.
        // SPLIT IN TWO so the column can print the number in bold and the unit beside it in plain text.
        // The number is the thing being read - "39" - and "min" is the same three letters on every row,
        // which is exactly the sort of text that should stay out of the way of what changes.
        public string AgoNumber
        {
            get
            {
                TimeSpan since;
                if (!TryElapsed(out since)) return string.Empty;
                if (since.TotalMinutes < 1) return "now";
                if (since.TotalMinutes < 60) return ((int)since.TotalMinutes).ToString(CultureInfo.InvariantCulture);
                return "60+";
            }
        }

        // Blank for "now" and for "60+": neither is a count of anything, so neither takes a unit.
        public string AgoUnit
        {
            get
            {
                TimeSpan since;
                if (!TryElapsed(out since)) return string.Empty;
                return (since.TotalMinutes >= 1 && since.TotalMinutes < 60) ? " min" : string.Empty;
            }
        }

        private bool TryElapsed(out TimeSpan since)
        {
            since = TimeSpan.Zero;
            DateTime added;
            if (!DateTime.TryParseExact((AddedUtc ?? string.Empty).Trim(), "yyyyMMdd HHmmss",
                                        CultureInfo.InvariantCulture,
                                        System.Globalization.DateTimeStyles.None, out added))
                return false;

            since = DateTime.UtcNow - added;
            if (since < TimeSpan.Zero) since = TimeSpan.Zero;   // a clock that went backwards
            return true;
        }

        // Time passes whether or not anything in the database changes, so the window's clock tick calls
        // this on every row to make the Ago column re-read itself. Nothing else about the row moves.
        public void NotifyAgoChanged()
        {
            var handler = PropertyChanged;
            if (handler == null) return;
            handler(this, new System.ComponentModel.PropertyChangedEventArgs("AgoNumber"));
            handler(this, new System.ComponentModel.PropertyChangedEventArgs("AgoUnit"));
        }

        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
    }

    public static class CallsignIdentity
    {
        // A complete amateur callsign (prefix letters/digits + digit + suffix ending in a letter),
        // as opposed to a stroke modifier (M, P, QRP, 2, ...) or a bare country prefix (4X, OK, ...).
        static readonly System.Text.RegularExpressions.Regex FullCall =
            new System.Text.RegularExpressions.Regex("^[A-Za-z0-9]{1,3}[0-9][A-Za-z0-9]{0,3}[A-Za-z]$",
                System.Text.RegularExpressions.RegexOptions.Compiled);

        // The identity base form: everything up to and including the first full-callsign segment;
        // whatever follows is a stroke modifier and is dropped. "4Z5SL/M" -> "4Z5SL",
        // "4X/OK1DL/P" -> "4X/OK1DL", "OK1DL" -> "OK1DL". Shapes with no recognizable full
        // callsign compare as typed.
        public static string Base(string callsign)
        {
            string s = (callsign ?? string.Empty).Trim();
            if (s.IndexOf('/') < 0) return s;
            string[] parts = s.Split('/');
            for (int i = 0; i < parts.Length; i++)
                if (FullCall.IsMatch(parts[i]))
                    return string.Join("/", parts, 0, i + 1);
            return s;
        }

        // True when two station callsigns are the same log identity.
        public static bool Same(string a, string b)
            => string.Equals(Base(a), Base(b), StringComparison.OrdinalIgnoreCase);

        // THE STATION CALLSIGNS A LOG ANSWERS TO: its own, and every callsign its QSOs were made under.
        // A log is often one operator's whole history - 4X6ZQ for twenty years, 4X1ZQ since - and a
        // confirmation for either belongs to it. Returned as identity bases (see Base), compared
        // without regard to letter case.
        public static HashSet<string> StationsOfLog(string logCall, IEnumerable<string> qsoStationCalls)
        {
            var bases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string own = Base(logCall);
            if (own.Length > 0) bases.Add(own);
            if (qsoStationCalls != null)
                foreach (string c in qsoStationCalls)
                {
                    string b = Base(c);
                    if (b.Length > 0) bases.Add(b);
                }
            return bases;
        }

        // True when a confirmation's station callsign is one of those (4X6ZQ/P counts as 4X6ZQ).
        public static bool IsStationOfLog(string station, HashSet<string> stationsOfLog)
            => stationsOfLog != null && stationsOfLog.Contains(Base(station));

        // True when a string is shaped like an amateur callsign. Used where something that MAY be a
        // callsign has to be told apart from something that is not - a LoTW website username, for
        // instance, which the operator is free to choose and which is often not a callsign at all.
        public static bool LooksLikeCallsign(string s)
        {
            string b = Base(s);
            if (b.Length == 0) return false;
            foreach (string part in b.Split('/'))
                if (FullCall.IsMatch(part)) return true;
            return false;
        }

        // A callsign may legitimately hold letters, digits and strokes - anything else is damage:
        // brackets, spaces, or the rubbish bytes an import sometimes puts in front of a call. This is
        // the Log Fixer's rule, and it lives here so the Fixer and the entry form ask the same question.
        static readonly System.Text.RegularExpressions.Regex CallChars =
            new System.Text.RegularExpressions.Regex("^[A-Z0-9/]+$",
                System.Text.RegularExpressions.RegexOptions.Compiled);

        public static bool HasOnlyCallsignCharacters(string s)
        {
            string t = (s ?? string.Empty).Trim().ToUpperInvariant();
            return t.Length > 0 && CallChars.IsMatch(t);
        }

        // The weakest thing that is true of EVERY amateur callsign: it has at least one letter and at
        // least one digit. Deliberately not FullCall, which is the shape of an ORDINARY callsign and
        // rejects the long special-event ones - LZ1771SDG, OE2008OHO, DL40RRDXA are all real, and
        // warning about them would be the program crying wolf at every one of them. A word typed into
        // the callsign box has no digit in it, and that is what this catches.
        public static bool HasCallsignShape(string s)
        {
            string t = (s ?? string.Empty).Trim().ToUpperInvariant();
            bool letter = false, digit = false;
            foreach (char c in t)
            {
                if (c >= 'A' && c <= 'Z') letter = true;
                else if (c >= '0' && c <= '9') digit = true;
            }
            return letter && digit;
        }

        // Splits a callsign into its prefix and suffix halves, cutting at the LAST digit of the base
        // callsign - the digit belongs to the prefix, being part of what identifies the country/area:
        //
        //   4Z5SL      -> "4Z5"     + "SL"
        //   4Z5SL/M    -> "4Z5"     + "SL/M"      a trailing stroke stays with the suffix
        //   4X/OK1DL   -> "4X/OK1"  + "DL"        a leading stroke stays with the prefix
        //   4X/OK1DL/P -> "4X/OK1"  + "DL/P"
        //
        // A shape with no recognisable callsign in it (a bare country prefix like "4X", or junk) is
        // returned entirely as the prefix, so nothing is invented for it.
        public static void Split(string callsign, out string prefix, out string suffix)
        {
            prefix = (callsign ?? string.Empty).Trim();
            suffix = string.Empty;
            if (prefix.Length == 0) return;

            string[] parts = prefix.Split('/');
            int baseIndex = -1;
            for (int i = 0; i < parts.Length; i++)
                if (FullCall.IsMatch(parts[i])) { baseIndex = i; break; }

            // Nothing matched the ordinary callsign shape. That is mostly special-event calls, which
            // are longer than FullCall allows (LZ1771SDG, DL40RRDXA, OE2008OHO). Falling back to the
            // last segment applies the same last-digit rule by a looser route, so those still split
            // into a usable prefix and suffix instead of landing whole in the prefix box. A segment
            // with no digit at all still drops out below and is searched exactly as typed.
            bool loose = baseIndex < 0;
            if (loose) baseIndex = parts.Length - 1;

            string lead = baseIndex > 0 ? string.Join("/", parts, 0, baseIndex) + "/" : string.Empty;
            string baseCall = parts[baseIndex];
            string tail = baseIndex < parts.Length - 1
                ? "/" + string.Join("/", parts, baseIndex + 1, parts.Length - baseIndex - 1)
                : string.Empty;

            int lastDigit = -1;
            for (int i = 0; i < baseCall.Length; i++)
                if (char.IsDigit(baseCall[i])) lastDigit = i;
            if (lastDigit < 0) return;

            // On the loose path only, insist there is a letter BEFORE the digit. Without this a bare
            // country prefix such as "4X" - which someone may well type or log - would be torn into
            // "4" + "X". FullCall matches have already proved their shape and need no such check.
            if (loose)
            {
                bool letterBefore = false;
                for (int i = 0; i < lastDigit; i++)
                    if (char.IsLetter(baseCall[i])) { letterBefore = true; break; }
                if (!letterBefore) return;
            }

            prefix = lead + baseCall.Substring(0, lastDigit + 1);
            suffix = baseCall.Substring(lastDigit + 1) + tail;
        }
    }
}




