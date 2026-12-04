using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading.Tasks;
using HolyParser;

namespace HolyLogger
{
    // WHAT THE START HAS TO WAIT FOR ANYWAY IS BEGUN AT ONCE, ON ANOTHER THREAD.
    //
    // Opening the database and reading the log took about a second of the start, and the window's
    // own thread did nothing else while it waited - although most of that second is the disk and the
    // database engine, not the window. So both are started the moment the program knows it is the
    // only copy running, and they go on while the window is being built. When the window reaches the
    // place where it used to open the database and read the log, the work is done or nearly done.
    //
    // NOTHING IS TAKEN ON TRUST. The log read here is used only if it is still the right one: the
    // same log the window chose, nothing written to the database since, and the same number of QSOs
    // as the database holds now. In any other case the window reads the log itself, as it always did.
    internal static class EarlyStart
    {
        private sealed class EarlyLog
        {
            public long LogId;
            public long ContentVersion;
            public ObservableCollection<QSO> Qsos;
        }

        private static Task<EarlyLog> _log;

        // logIdInSettings: the log that was open when the program was last closed. Read by the
        // caller, on the window's thread - the settings are not this thread's to read.
        public static void Begin(long logIdInSettings)
        {
            Begin(DataAccess.GetInstance, logIdInSettings);
        }

        // The same, with the way the database is opened handed in - so the tests can run this on a
        // throwaway database and never touch the operator's own.
        internal static void Begin(Func<DataAccess> openDatabase, long logIdInSettings)
        {
            if (_log != null) return;
            _log = Task.Run(() =>
            {
                try
                {
                    var clock = Stopwatch.StartNew();
                    DataAccess dal = openDatabase();
                    long openedMs = clock.ElapsedMilliseconds;
                    if (logIdInSettings == DataAccess.NoLogId) return null;

                    long version = DataAccess.ContentVersion;
                    ObservableCollection<QSO> qsos = dal.GetQSOsForLog(logIdInSettings);
                    Log.Warn("STARTUP " + Log.SinceLaunch() + "  early, beside the window: database ready after "
                             + openedMs + " ms, " + qsos.Count + " QSOs read in "
                             + (clock.ElapsedMilliseconds - openedMs) + " ms");
                    return new EarlyLog { LogId = logIdInSettings, ContentVersion = version, Qsos = qsos };
                }
                catch (Exception swallowed)
                {
                    // The window opens the database itself a moment later and shows what went wrong.
                    Log.Swallow(swallowed);
                    return null;
                }
            });
        }

        // Forgets an early read that was never taken. For the tests.
        internal static void Forget()
        {
            Task<EarlyLog> task = _log;
            _log = null;
            if (task != null) { try { task.Wait(); } catch (Exception swallowed) { Log.Swallow(swallowed); } }
        }

        // Waits until the early read has finished, and keeps it. For the tests.
        internal static void WaitUntilRead()
        {
            Task<EarlyLog> task = _log;
            if (task != null) { try { task.Wait(); } catch (Exception swallowed) { Log.Swallow(swallowed); } }
        }

        // The log as read early - or null, and then the caller reads it the ordinary way.
        // Waits if the early read is still going: the caller would have to read it anyway.
        public static ObservableCollection<QSO> TakeLog(DataAccess dal)
        {
            Task<EarlyLog> task = _log;
            _log = null;
            if (task == null || dal == null) return null;
            try
            {
                EarlyLog early = task.Result;
                if (early == null || early.Qsos == null) return null;
                if (early.LogId != dal.ActiveLogId) return null;
                if (early.ContentVersion != DataAccess.ContentVersion) return null;
                if (dal.GetQsoCountForLog(early.LogId) != early.Qsos.Count) return null;
                return early.Qsos;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                return null;
            }
        }
    }
}
