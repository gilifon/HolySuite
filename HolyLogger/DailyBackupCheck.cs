using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace HolyLogger
{
    /// <summary>
    /// THE DAILY BACKUP IS READ BEFORE IT COUNTS AS ONE (he agreed, 2026-12-27). The log was copied every day and the
    /// copies were never looked at: a log that was damaged would, in twelve days, have pushed out every good copy.
    ///
    /// The copy is made at the start as "logDB-2026-12-27.db.new". Everything that looks for a backup looks for ".db",
    /// so it is not a backup yet. When the window is up it is read whole here, off the window's thread, and only a good one gets its
    /// real name - and only then are the oldest ones deleted. A bad copy is made again from the open log; when that
    /// one is bad too it is the log that is damaged, and the operator is told. Nothing here changes the log.
    /// </summary>
    internal static class DailyBackupCheck
    {
        internal const string NewSuffix = ".new";
        const string NewPattern = DataAccess.DailyBackupPattern + NewSuffix;

        internal sealed class Result
        {
            public bool Made;               // a good backup was added
            public string Damage;           // the log is damaged: what was found
            public DateTime? LastGood;      // then: the newest backup that is good. null = there is none
            public string NotMade;          // no backup could be made: why
        }

        /// <summary>atLeast: how many QSOs today's copy must have; -1 = not known. failed: why no copy could be made at the
        /// start, or null. copyAgain: writes the open log to this file. prune: deletes the oldest backups.</summary>
        internal static Result Run(string dir, string today, long atLeast, string failed, Action<string> copyAgain, Action prune)
        {
            var result = new Result();
            string todays = Path.Combine(dir, today), fresh = todays + NewSuffix;

            foreach (string file in Directory.GetFiles(dir, NewPattern).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                string name = file.Substring(0, file.Length - NewSuffix.Length);
                if (string.Equals(name, todays, StringComparison.OrdinalIgnoreCase)) continue;
                // HolyLogger was closed that day before it was read. One that cannot be read now never stops today's.
                try
                {
                    if (!File.Exists(name) && FaultIn(file, 0) == null) { File.Move(file, name); result.Made = true; }
                    else File.Delete(file);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }

            if (!File.Exists(todays) && (failed != null || File.Exists(fresh)))
            {
                string fault = File.Exists(fresh) ? FaultIn(fresh, atLeast) : failed;
                if (fault != null)
                {
                    Log.Warn("DAILY BACKUP: the copy is not good (" + fault + ") - it is made again");
                    File.Delete(fresh);
                    try { copyAgain(fresh); fault = FaultIn(fresh, atLeast); }
                    catch (Exception ex)
                    {
                        if (IsDamage(ex)) fault = ex.Message;
                        else { result.NotMade = ex.Message; fault = null; }
                    }
                }
                if (fault != null)
                {
                    result.Damage = fault;
                    result.LastGood = LastGoodIn(dir);
                }
                if (fault != null || result.NotMade != null) File.Delete(fresh);
                else { File.Move(fresh, todays); result.Made = true; }
            }

            // Only after a good one was added, so the good ones never run out.
            if (result.Made && result.Damage == null) prune();
            return result;
        }

        /// <summary>null: a sound database with at least this many QSOs. Else what is wrong with it. Throws when the file
        /// could not be read for another reason, which says nothing about what is in it.</summary>
        internal static string FaultIn(string file, long atLeast)
        {
            try
            {
                using (var c = new SQLiteConnection("Data Source=" + file + ";Version=3;Read Only=True;Pooling=False"))
                {
                    c.Open();
                    using (var cmd = new SQLiteCommand("PRAGMA quick_check(1000)", c))
                    using (var r = cmd.ExecuteReader())
                        while (r.Read())
                        {
                            string line = Convert.ToString(r.GetValue(0));
                            if (line != "ok" && !OnlyAboutAValue(line)) return line;
                        }
                    using (var cmd = new SQLiteCommand("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'qso'", c))
                        if (Convert.ToInt64(cmd.ExecuteScalar()) == 0) return "there is no log in it";
                    using (var cmd = new SQLiteCommand("SELECT count(*) FROM qso", c))
                    {
                        long n = Convert.ToInt64(cmd.ExecuteScalar());
                        return n < atLeast ? n + " QSOs instead of " + atLeast : null;
                    }
                }
            }
            catch (SQLiteException ex) { if (!IsDamage(ex)) throw; return ex.Message; }
        }

        // SQLite also names an empty or odd value in a column. That is no damage: every QSO can be read.
        internal static bool OnlyAboutAValue(string line)
        {
            return Regex.IsMatch(line, @"^(NULL|NUMERIC|TEXT|INT|REAL|BLOB|non-\w+) value in |^CHECK constraint failed", RegexOptions.IgnoreCase);
        }

        static bool IsDamage(Exception ex)
        {
            var s = ex as SQLiteException;
            if (s == null) return false;
            int code = (int)s.ResultCode & 0xFF;
            return code == (int)SQLiteErrorCode.Corrupt || code == (int)SQLiteErrorCode.NotADb;
        }

        static DateTime? LastGoodIn(string dir)
        {
            IEnumerable<string> all = Directory.GetFiles(dir, DataAccess.DailyBackupPattern).Concat(Directory.GetFiles(dir, DataAccess.BackupNowPattern));
            foreach (string f in all.OrderByDescending(f => ContactBackup.MadeAt(f) ?? DateTime.MinValue))
                try { if (FaultIn(f, 1) == null) return ContactBackup.MadeAt(f); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            return null;
        }

        /// <summary>What the operator is told. null = nothing.</summary>
        internal static string Message(Result r)
        {
            if (r.Damage != null)
                return "HolyLogger found damage in your log file.\n\n"
                     + (r.LastGood == null ? "No good backup was found."
                        : "The last good backup is from " + r.LastGood.Value.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)
                          + ". It is kept.\n\nTo bring it back, choose File > Backups & Restore.");
            if (r.NotMade != null)
                return "Today's backup of your log could not be made.\n\n" + r.NotMade.Trim() + "\n\nHolyLogger will try again at the next start.";
            return null;
        }
    }
}
