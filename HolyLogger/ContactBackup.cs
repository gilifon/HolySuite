using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using HolyParser;

namespace HolyLogger
{
    // EVERY QSO IS BACKED UP AS IT IS LOGGED (his request, 2026-12-26).
    //
    // The whole database is copied once a day, at the first start. A computer that breaks in the evening
    // took the day's QSOs with it. Copying the database for every QSO is far too much (69 MB on his), so
    // each new QSO is added to a small ADIF file, one for each day and log:
    //
    //   Backups\QSOs-2026-12-26-My log.adi
    //
    // and that file is kept the same in the extra backup folders. A restore puts back a whole backup and
    // then adds the QSOs saved after it (DataAccess.AddSavedContacts). Later edits and deletes are not
    // here: they are in the next whole backup.
    //
    // SURE THAT IT WAS SAVED (his request). The file beside the log is written first and is the master.
    // Each extra folder has a thread of its own, so a drive that is away never holds up the program or the
    // other folder. After every write the file is read back and compared. What could not be saved is
    // tried again every half minute, also after the next start, and meanwhile Failing() lights the
    // settings sign in the title bar.
    //
    // Before each QSO stands a line "Saved 2026-12-26 20:15:03". ADIF lets text stand between the
    // fields, so any logger reads the file, and no private field is needed.
    internal static class ContactBackup
    {
        internal const string Pattern = "QSOs-????-??-??-*.adi";
        private const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

        private static readonly object FileGate = new object();
        private static readonly ConcurrentDictionary<string, bool> Failed =
            new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        // The length each file had when it was last read back and found the same: not read again until it grows.
        private static readonly ConcurrentDictionary<string, long> Verified =
            new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        private static string _backups;
        private static AutoResetEvent[] _wake;

        // The folder chosen could not be written to at the last try.
        internal static bool Failing(string root)
        {
            return !string.IsNullOrWhiteSpace(root) && Failed.ContainsKey(root.Trim());
        }

        // Once, when the main window is up.
        internal static void Start(string backupsFolder)
        {
            if (_wake != null || string.IsNullOrEmpty(backupsFolder)) return;
            _backups = backupsFolder;
            _wake = new[] { new AutoResetEvent(true), new AutoResetEvent(true) };
            for (int i = 0; i < 2; i++)
            {
                int slot = i;
                new Thread(() => KeepFolder(slot)) { IsBackground = true, Name = "Backup folder " + (slot + 1) }.Start();
            }
        }

        // Look at the folders now: a QSO was saved, or another folder was chosen.
        internal static void Wake()
        {
            if (_wake != null) foreach (AutoResetEvent w in _wake) w.Set();
        }

        // A QSO just logged. Never throws: the QSO is in the log already.
        internal static void Save(QSO qso, string logName)
        {
            try
            {
                if (qso == null || _backups == null) return;
                AppendTo(_backups, DateTime.Now, logName, qso);
                Wake();
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        private static void KeepFolder(int slot)
        {
            string wasFailing = null;
            int quiet = 0;
            while (true)
            {
                bool asked = _wake[slot].WaitOne(30000);
                var s = Properties.Settings.Default;
                string root = ((slot == 0 ? s.ExtraBackupFolder : s.ExtraBackupFolder2) ?? string.Empty).Trim();

                if (wasFailing != null && !string.Equals(wasFailing, root, StringComparison.OrdinalIgnoreCase))
                {
                    bool gone;
                    Failed.TryRemove(wasFailing, out gone);   // another folder was chosen
                    wasFailing = null;
                }
                if (root.Length == 0) continue;
                // Nothing new and all was well: looked at every five minutes only.
                if (!asked && wasFailing == null && ++quiet < 10) continue;
                quiet = 0;

                try
                {
                    MirrorFolder(_backups, DataAccess.OwnBackupFolder(root));
                    if (wasFailing != null)
                    {
                        bool gone;
                        Failed.TryRemove(root, out gone);
                        wasFailing = null;
                        Log.Warn("Extra backup folder works again, all is saved there: " + root);
                    }
                }
                catch (Exception ex)
                {
                    if (wasFailing == null) Log.Warn("Extra backup folder cannot be saved to, trying again: " + root + " - " + ex.Message);
                    wasFailing = root;
                    Failed[root] = true;
                }
            }
        }

        // The newest daily backup and every small QSO file, the same in this folder. Throws when anything
        // could not be saved.
        internal static void MirrorFolder(string local, string own)
        {
            Directory.CreateDirectory(own);

            string daily = Directory.GetFiles(local, DataAccess.DailyBackupPattern)
                                    .OrderByDescending(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (daily != null && !File.Exists(Path.Combine(own, Path.GetFileName(daily))))
                DataAccess.CopyBackupToFolder(daily, own, DataAccess.DailyBackupPattern, DataAccess.DailyBackupsToKeep);

            foreach (string f in Directory.GetFiles(local, Pattern))
                MirrorFile(f, Path.Combine(own, Path.GetFileName(f)));

            ForgetOld(own);
        }

        internal static void MirrorFile(string file, string dest)
        {
            byte[] mine;
            lock (FileGate) mine = File.ReadAllBytes(file);

            long known;
            if (Verified.TryGetValue(dest, out known) && known == mine.Length
                && File.Exists(dest) && new FileInfo(dest).Length == known) return;

            byte[] there = File.Exists(dest) ? File.ReadAllBytes(dest) : null;
            if (there != null && !StartsWith(mine, there))
            {
                // NOT WHAT THIS FILE WAS: the log folder of this computer was lost and begun again on the
                // same day. The QSOs there may be the only copy, so they are kept under another name,
                // which a restore reads too.
                File.Move(dest, Path.Combine(Path.GetDirectoryName(dest), Path.GetFileNameWithoutExtension(dest)
                    + "-before-" + DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture) + ".adi"));
                there = null;
            }
            int from = there == null ? 0 : there.Length;
            if (from < mine.Length)
                using (var fs = new FileStream(dest, FileMode.Append, FileAccess.Write, FileShare.Read))
                {
                    fs.Write(mine, from, mine.Length - from);
                    fs.Flush(true);
                }

            byte[] back = File.ReadAllBytes(dest);
            if (back.Length != mine.Length || !StartsWith(mine, back)) throw new IOException("The file read back is not the same: " + dest);
            Verified[dest] = mine.Length;
        }

        private static bool StartsWith(byte[] whole, byte[] start)
        {
            if (start.Length > whole.Length) return false;
            for (int i = 0; i < start.Length; i++) if (whole[i] != start[i]) return false;
            return true;
        }

        internal static void AppendTo(string folder, DateTime now, string logName, QSO qso)
        {
            string name = (logName ?? string.Empty).Replace('<', '(').Replace('\r', ' ').Replace('\n', ' ').Trim();
            string adif = Services.GenerateAdif(new List<QSO> { qso }, null, true);
            int eoh = adif.IndexOf("<eoh>", StringComparison.OrdinalIgnoreCase);
            string head = adif.Substring(0, eoh + 5), record = adif.Substring(eoh + 5).Trim();

            lock (FileGate)
            {
                Directory.CreateDirectory(folder);
                string file = Path.Combine(folder, "QSOs-" + now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "-" + SafeName(name) + ".adi");
                var text = new StringBuilder();
                if (!File.Exists(file))
                    text.Append("QSOs saved by HolyLogger as they were logged\r\nLog: ").Append(name).Append("\r\n").Append(head).Append("\r\n");
                text.Append("\r\nSaved ").Append(now.ToString(TimeFormat, CultureInfo.InvariantCulture)).Append("\r\n").Append(record).Append("\r\n");
                File.AppendAllText(file, text.ToString(), new UTF8Encoding(false));
            }
        }

        // Two logs whose names differ only in a letter Windows does not allow must not share a file.
        private static string SafeName(string name)
        {
            char[] bad = Path.GetInvalidFileNameChars();
            string safe = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
            if (safe.Length > 60) safe = safe.Substring(0, 60);
            if (safe == name && safe.Length > 0) return safe;
            uint sum = 17;
            foreach (char c in name) sum = unchecked(sum * 31 + c);
            return safe + "-" + sum.ToString("x8");
        }

        // Older than the oldest daily backup kept there: every backup there has them already.
        internal static void ForgetOld(string folder)
        {
            string oldest = Directory.GetFiles(folder, DataAccess.DailyBackupPattern).Select(Path.GetFileName)
                                     .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (oldest == null) return;
            string day = oldest.Substring(6, 10);
            foreach (string f in Directory.GetFiles(folder, Pattern))
                if (string.CompareOrdinal(Path.GetFileName(f).Substring(5, 10), day) < 0)
                    try { File.Delete(f); } catch (Exception ex) { Log.Swallow(ex); }
        }

        // ── READING THEM BACK ─────────────────────────────────────────────────────────────────────────

        internal class SavedQso
        {
            public string LogName;
            public QSO Qso;
        }

        // The moment a backup was made, from its name: a file's own date changes when a cloud folder
        // brings it to another computer. A daily one has only the day, so the whole day is read and what the
        // backup has already is left out. null = not a name of ours.
        internal static DateTime? MadeAt(string backupPath)
        {
            string name = Path.GetFileName(backupPath) ?? string.Empty;
            Match m = Regex.Match(name, @"^logDB-(\d{4}-\d\d-\d\d(-\d{6})?)\.db$|-(\d{8}-\d{6})\.bak$", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            string text = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[3].Value;
            DateTime at;
            return DateTime.TryParseExact(text, new[] { "yyyy-MM-dd", "yyyy-MM-dd-HHmmss", "yyyyMMdd-HHmmss" },
                CultureInfo.InvariantCulture, DateTimeStyles.None, out at) ? at : (DateTime?)null;
        }

        // The QSOs saved after this backup was made, which it does not have. Read from the small files that
        // lie beside it.
        internal static List<SavedQso> NotIn(string backupPath)
        {
            var result = new List<SavedQso>();
            DateTime? made = MadeAt(backupPath);
            if (made == null) return result;
            DateTime since = made.Value.AddMinutes(-1);

            var saved = new List<SavedQso>();
            foreach (string f in Directory.GetFiles(Path.GetDirectoryName(backupPath), Pattern).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                if (string.CompareOrdinal(Path.GetFileName(f).Substring(5, 10), since.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) < 0) continue;
                saved.AddRange(Read(f, since));
            }
            if (saved.Count == 0) return result;

            Dictionary<string, List<QSO>> have = DataAccess.ContactKeysIn(backupPath);
            foreach (SavedQso s in saved)
            {
                string key = QSO.MatchKey(s.Qso);
                if (key != null && DataAccess.AddIfNew(have, DataAccess.LogAndKey(s.LogName, key), s.Qso)) result.Add(s);
            }
            return result;
        }

        internal static List<SavedQso> Read(string file, DateTime since)
        {
            var list = new List<SavedQso>();
            string text = File.ReadAllText(file, Encoding.UTF8);
            Match log = Regex.Match(text, @"^Log: (.*?)\r?$", RegexOptions.Multiline);
            string logName = log.Success ? log.Groups[1].Value.Trim() : string.Empty;

            foreach (Match m in Regex.Matches(text, @"^Saved (\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\r?\n(.*?)(?=^Saved \d{4}-|\z)",
                                              RegexOptions.Multiline | RegexOptions.Singleline))
            {
                try
                {
                    if (DateTime.ParseExact(m.Groups[1].Value, TimeFormat, CultureInfo.InvariantCulture) < since) continue;
                    if (m.Groups[2].Value.IndexOf("<eor>", StringComparison.OrdinalIgnoreCase) < 0) continue;   // cut off half way
                    QSO q = new HolyLogParser().ParseRawQSO(m.Groups[2].Value);
                    if (q == null || QSO.MatchKey(q) == null) continue;
                    // As the file says; where it does not say, the QSO was still waiting to be sent.
                    q.LotwStatus = q.FileLotwSent ?? 0;
                    q.EqslStatus = q.FileEqslSent ?? 0;
                    q.QrzStatus = q.FileQrzSent ?? 0;
                    q.ClublogStatus = q.FileClublogSent ?? 0;
                    list.Add(new SavedQso { LogName = logName, Qso = q });
                }
                catch (Exception ex) { Log.Swallow(ex); }
            }
            return list;
        }
    }
}
