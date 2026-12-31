using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using HolyParser;

namespace HolyLogger
{
    // A WHOLE DATABASE OUT TO ADIF, ONE FILE PER LOG (his request, 2026-12-31).
    //
    // Always read from a temporary COPY, the open database too. A backup must stay exactly as it was
    // made, and an old one needs its tables brought up to date before it can be read. The open one goes
    // on being logged into meanwhile, and the copy is one moment in time for all the logs.
    internal static class DatabaseToAdif
    {
        public const string NoLogName = "QSOs without a log";

        public class Result
        {
            public string Folder;        // the new folder holding the files; null = nothing was written
            public int Files;
            public int Qsos;
            public int EmptyLogs;        // logs with no QSOs get no file
            public bool Cancelled;
            public string Error;
        }

        // Slow: never call it on the window's thread.
        // copyTo: writes the chosen database to the path it is given. stem: the new folder's name.
        public static Result Run(Action<string> copyTo, string parentFolder, string stem,
                                 Action<string> progress, CancellationToken cancel)
        {
            var result = new Result();
            var written = new List<string>();
            string folder = null;
            string temp = Path.Combine(Path.GetTempPath(), "HolyLogger-extract-" + Guid.NewGuid().ToString("N") + ".db");
            DataAccess db = null;
            try
            {
                progress?.Invoke("Reading the database…");
                copyTo(temp);
                cancel.ThrowIfCancellationRequested();

                db = DataAccess.OpenTemporaryCopy(temp);
                db.PutStrayQsosInALog(NoLogName);

                List<LogInfo> logs = db.GetLogs();
                List<LogInfo> full = logs.Where(l => l.QsoCount > 0).ToList();
                result.EmptyLogs = logs.Count - full.Count;
                if (full.Count == 0) return result;

                folder = NewFolder(parentFolder, stem);
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < full.Count; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    LogInfo log = full[i];
                    progress?.Invoke("Log " + (i + 1) + " of " + full.Count + ": " + log.Name);

                    var qsos = db.GetQSOsForLog(log.Id);
                    db.FillCarriedAdif(qsos);     // the full export, as File > Export ADIF writes it
                    string contest = Contests.ContestService.FindById(log.EventType)?.CabrilloName;

                    string path = Path.Combine(folder, FileName(log.Name, used));
                    written.Add(path);
                    File.WriteAllText(path, Services.GenerateAdif(qsos, contest, includeImportedFields: true));
                    result.Files++;
                    result.Qsos += qsos.Count;
                }
                result.Folder = folder;
                Log.Warn("DATABASE TO ADIF: " + result.Files + " logs, " + result.Qsos + " QSOs, to " + folder);
            }
            catch (OperationCanceledException) { result.Cancelled = true; }
            catch (Exception ex) { Log.Swallow(ex); result.Error = ex.Message; }
            finally
            {
                try { db?.CloseTemporaryCopy(); } catch (Exception ex) { Log.Swallow(ex); }
                foreach (string f in new[] { temp, temp + "-journal", temp + "-wal", temp + "-shm" })
                    try { if (File.Exists(f)) { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); } }
                    catch (Exception ex) { Log.Swallow(ex); }

                // Half the logs in a folder look like all of them. Only the files made here are removed.
                if (result.Folder == null && folder != null)
                {
                    result.Files = result.Qsos = 0;
                    foreach (string f in written)
                        try { File.Delete(f); } catch (Exception ex) { Log.Swallow(ex); }
                    try { Directory.Delete(folder); } catch (Exception ex) { Log.Swallow(ex); }
                }
            }
            return result;
        }

        // Always a new folder, so no file of an earlier time is ever written over.
        private static string NewFolder(string parent, string stem)
        {
            string path = Path.Combine(parent, stem);
            for (int n = 2; Directory.Exists(path) || File.Exists(path); n++)
                path = Path.Combine(parent, stem + " (" + n + ")");
            Directory.CreateDirectory(path);
            return path;
        }

        // Two names can become the same file name ("A/B" and "A:B"), so a number is added.
        internal static string FileName(string logName, HashSet<string> used)
        {
            // Windows takes neither a dot at the end nor the old device names (CON, NUL, COM1...).
            string stem = DeletedLogsArchive.SafeName(logName).TrimEnd('.', ' ');
            if (stem.Length == 0) stem = "log";
            if (System.Text.RegularExpressions.Regex.IsMatch(stem, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase)) stem = "_" + stem;

            string name = stem;
            for (int n = 2; !used.Add(name); n++) name = stem + " (" + n + ")";
            return name + ".adi";
        }
    }
}
