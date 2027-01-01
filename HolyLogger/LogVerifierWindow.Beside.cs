using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using HolyParser;

namespace HolyLogger
{
    // THE LOG FIXER STANDS BESIDE THE OTHER WINDOWS (4X1ZQ, 2027-01-01). It used to lock them all, and the Full internet
    // check of his 17,145 callsigns took 68 minutes in which he could not log a QSO. Now everything else goes on, so this
    // file holds what that needs: one Log Fixer at a time, a Stop button and the time left, word to the main window when it
    // is finished, and - the important one - nothing old is ever written over a QSO that was changed meanwhile.
    public partial class LogVerifierWindow
    {
        // ── OPENING ─────────────────────────────────────────────────────────────────────────────────

        // Raised after this window changed the log, for the window that opened it.
        internal event Action LogChanged;

        private void TellLogChanged()
        {
            try { LogChanged?.Invoke(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static IEnumerable<LogVerifierWindow> OpenOnes()
        {
            return Application.Current == null ? Enumerable.Empty<LogVerifierWindow>()
                 : Application.Current.Windows.OfType<LogVerifierWindow>().Where(w => w.IsLoaded).ToList();
        }

        internal static bool IsWriting { get { return OpenOnes().Any(w => w._writing); } }
        internal static bool IsCheckingInternet { get { return OpenOnes().Any(w => w._asking); } }

        // Only one at a time checks a log. True: go on and open it.
        internal static bool MayOpen(Window owner)
        {
            LogVerifierWindow open = OpenOnes().FirstOrDefault(w => w._listHeadline == null && w._prepared == null);
            if (open == null) return true;
            if (open._asking || open._fixing || open._writing)
            {
                open.BringForward();
                return false;
            }
            int answer = HolyMessageBox.ShowChoice("The Log Fixer is already open.\n\nOpen a new one? The open one is closed.",
                                                   "Log Fixer", HolyMsgType.Info, owner, "Open a new one", "Show the open one", "Cancel");
            if (answer == 1) { open.Close(); return true; }
            if (answer == 2) open.BringForward();
            return false;
        }

        // Opens it beside the other windows; they go on working. Where a window that locks the others is open already, this one
        // could not be reached, so there it waits like before. changed: run after every change of the log, and at the end.
        internal void OpenBeside(Window owner, Action changed = null)
        {
            if (owner != null && System.Windows.Interop.ComponentDispatcher.IsThreadModal)
            {
                Owner = owner;
                ShowDialog();
                changed?.Invoke();
                return;
            }
            if (changed != null)
            {
                LogChanged += changed;
                Closed += (s, e) => TellLogChanged();
            }
            Show();
        }

        internal void BringForward()
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        // ── CLOSING ─────────────────────────────────────────────────────────────────────────────────

        private bool _writing;      // the log is being written: this window stays, and the others wait
        private bool _fixing;       // Fix was pressed and is not finished
        private bool _closed;

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            bool programCloses = App.IsWindowsSessionEnding || Application.Current == null || !Application.Current.Windows.OfType<MainWindow>().Any();
            if (e.Cancel || programCloses) return;
            if (_writing) { e.Cancel = true; return; }
            if (_asking && !HolyMessageBox.ShowConfirm("The internet check is still running.\n\nIf you close now, what it found so far is lost.\n\nClose the Log Fixer?",
                                                       CheckTitle, HolyMsgType.Warning, this)) e.Cancel = true;
        }

        protected override void OnClosed(EventArgs e)
        {
            _closed = true;
            StopAsking();             // it went on asking for an hour for a window that was gone
            base.OnClosed(e);
        }

        // ONLY WHILE THE LOG IS WRITTEN, some seconds: nobody changes a QSO between the last look at it and the writing. The
        // same lock a message puts on them, so the cursor stays where it was.
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool EnableWindow(IntPtr window, bool on);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr window);
        private readonly List<IntPtr> _held = new List<IntPtr>();

        private void HoldOthers()
        {
            _writing = true;
            if (_held.Count > 0 || Application.Current == null) return;
            foreach (Window w in Application.Current.Windows)
            {
                if (w == this || w.Owner == this) continue;
                IntPtr handle = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                if (handle != IntPtr.Zero && IsWindowEnabled(handle)) { EnableWindow(handle, false); _held.Add(handle); }
            }
        }

        private void LetOthersGo()
        {
            foreach (IntPtr handle in _held) EnableWindow(handle, true);
            _held.Clear();
            _writing = false;
        }

        // ── THE INTERNET CHECK: HOW FAR, HOW LONG, STOP ─────────────────────────────────────────────

        private bool _asking, _stopAsked;
        private LocatorWatch _watch;
        private int _askedSoFar, _askTotal;
        private Pace _pace;
        private System.Diagnostics.Stopwatch _askClock;

        // Said before the check and while it runs (his request, 2027-01-01): nobody guesses that he need not wait.
        private const string Meanwhile = "You can minimize the Log Fixer and go on working, also log QSOs. The check goes on in the background.";
        private string MeanwhileLine { get { return Owner == null ? "\n\n" + Meanwhile : ""; } }

        private void ShowCheckOverlay(int total, string title, LocatorWatch watch = null)
        {
            _watch = watch;
            _askTotal = total;
            _askedSoFar = 0;
            _pace = new Pace();
            _askClock = System.Diagnostics.Stopwatch.StartNew();
            _asking = true;
            _stopAsked = false;
            if (_closed) StopAsking();
            ShowFixOverlay(total, title, "callsigns");
            TB_FixNote.Text = Owner == null ? Meanwhile : "Please wait.";
            TB_TimeLeft.Visibility = Visibility.Visible;
            Btn_StopCheck.Visibility = Visibility.Visible;
            Btn_StopCheck.IsEnabled = true;
            Btn_StopCheck.Content = "Stop";
        }

        private void StepCheck()
        {
            if (_stopAsked || _closed || _watch != null && _watch.Stop != LocatorStop.None) return;
            UpdateFixOverlay(++_askedSoFar, _askTotal);
            double at = _askClock.Elapsed.TotalSeconds;
            _pace.Add(at, _askedSoFar);
            double? left = _pace.SecondsLeft(_askTotal);
            TB_TimeLeft.Text = left == null ? "" : TimeLeft(left.Value);
            if (at < 2) return;
            string percent = (100 * _askedSoFar / _askTotal) + "%";
            Main()?.ShowFixerNotice(this, (double)_askedSoFar / _askTotal, left == null ? "Internet check: " + percent : "Internet check: " + TimeLeft(left.Value).ToLowerInvariant(),
                                    "Internet check: " + percent,
                                    "Internet check\n" + percent + (left == null ? "" : ", " + ShortTime(left.Value)), "Internet\ncheck " + percent);
        }

        private void HideCheckOverlay()
        {
            if (_askedSoFar >= 50) _measured = _askClock.Elapsed.TotalSeconds / _askedSoFar;
            _asking = false;
            _watch = null;
            HideFixOverlay();
            if (IsLookedAt || _askClock.Elapsed.TotalSeconds < 5) Main()?.HideFixerNotice(null, null);
            else TellMainWindow(Finished);
        }

        private void Btn_StopCheck_Click(object sender, RoutedEventArgs e)
        {
            Btn_StopCheck.IsEnabled = false;
            Btn_StopCheck.Content = "Stopping…";
            StopAsking();
        }

        private void StopAsking()
        {
            _stopAsked = true;
            _watch?.StopNow();
        }

        // THE SPEED OF THE LAST TWO MINUTES, so a slow start or a slow quarter of an hour does not stay in the answer.
        internal sealed class Pace
        {
            private readonly Queue<KeyValuePair<double, int>> _marks = new Queue<KeyValuePair<double, int>>();
            private double _at;
            private int _done;

            public void Add(double seconds, int done)
            {
                _at = seconds;
                _done = done;
                if (_marks.Count == 0 || seconds - _marks.Last().Key >= 1) _marks.Enqueue(new KeyValuePair<double, int>(seconds, done));
                while (_marks.Count > 1 && seconds - _marks.Peek().Key > 120) _marks.Dequeue();
            }

            // Null while it is too early to say.
            public double? SecondsLeft(int total)
            {
                if (_marks.Count == 0) return null;
                KeyValuePair<double, int> from = _marks.Peek();
                double took = _at - from.Key;
                int did = _done - from.Value;
                if (took < 5 || did < 10) return null;
                return Math.Max(0, total - _done) * took / did;
            }
        }

        internal static string TimeLeft(double seconds)
        {
            if (seconds < 60) return "Less than a minute left";
            string t = Minutes(seconds);
            return "About " + t + " left";
        }

        internal static string ShortTime(double seconds)
        {
            int m = (int)Math.Ceiling(seconds / 60);
            return m < 100 ? m + " min left" : m / 60 + " h " + m % 60 + " min left";
        }

        private static string Minutes(double seconds)
        {
            int m = (int)Math.Ceiling(seconds / 60);
            if (m < 120) return m + (m == 1 ? " minute" : " minutes");
            return m / 60 + " hours" + (m % 60 == 0 ? "" : " and " + m % 60 + (m % 60 == 1 ? " minute" : " minutes"));
        }

        // BEFORE THE START. QRZ alone: 41 ms a callsign, measured on his PC (2026-12-17). Where HamQTH is asked after QRZ: 0.24 s,
        // the 68 minutes of 4X1ZQ, when this window had promised 13. After a check in this session: its own speed.
        private static double? _measured;
        internal static double SecondsPerCall { get { return _measured ?? (HamQthService.Ready ? 0.24 : 0.045); } }

        internal static string HowLong(int calls)
        {
            double s = calls * SecondsPerCall;
            return s < 60 ? "under a minute" : "about " + Minutes(s);
        }

        // ── A WORD IN THE MAIN WINDOW ───────────────────────────────────────────────────────────────

        internal bool IsLookedAt { get { return IsActive && WindowState != WindowState.Minimized; } }

        private const string Finished = "Internet check finished. Click to see it.", Question = "The Log Fixer has a question. Click to see it.";

        private static MainWindow Main() { return Application.Current == null ? null : Application.Current.Windows.OfType<MainWindow>().FirstOrDefault(); }

        private void TellMainWindow(string text)
        {
            if (IsLookedAt || _closed) return;
            Main()?.ShowFixerNotice(this, null, text, text.Substring(0, text.IndexOf('.')), text == Finished ? "Internet check\nfinished" : "Log Fixer:\na question");
        }

        // A MESSAGE OF THIS WINDOW LOCKS THE WHOLE PROGRAM, so none comes while he works in another window, perhaps in the
        // middle of a QSO. It waits until he looks here. False: the window was closed instead.
        private async Task<bool> UntilSeen(string notice)
        {
            if (_closed) return false;
            if (IsLookedAt) return true;
            var seen = new TaskCompletionSource<bool>();
            EventHandler here = (s, e) => { if (WindowState != WindowState.Minimized) seen.TrySetResult(true); }, gone = (s, e) => seen.TrySetResult(false);
            Activated += here;
            StateChanged += here;
            Closed += gone;
            try
            {
                TellMainWindow(notice);
                return await seen.Task && !_closed;
            }
            finally { Activated -= here; StateChanged -= here; Closed -= gone; }
        }

        // ── NOTHING OLD IS WRITTEN ──────────────────────────────────────────────────────────────────
        //
        // A QSO is written whole. While this window stands open he may change a QSO in the log table, or delete it, and Fix
        // with the values read an hour ago would put the old ones back. So before anything is written the QSOs are read again:
        // each takes what the database holds now, and one that is not as it was when it was checked is checked again first.

        // What DataAccess.Update writes: the contents of a QSO.
        private static readonly PropertyInfo[] Contents = Props("MyCall", "Operator", "STX", "MyLocator", "DXLocator", "Freq", "Band", "DXCall",
            "RST_RCVD", "RST_SENT", "Date", "Time", "Mode", "SUBMode", "SRX", "Comment", "Name", "Country", "Continent", "CQZone", "ITUZone", "State", "Qth",
            "DxccCode", "PROP_MODE", "SAT_NAME", "SOAPBOX", "Iota", "SotaRef", "PotaRef", "WwffRef", "Sig", "SigInfo", "MyWwffRef", "MyPotaRef", "Notes",
            "ContestId", "Cnty", "CreditGranted", "QslSent");

        // And what is known about it: uploads, confirmations, what the Log Fixer was told.
        private static readonly PropertyInfo[] Known2 = Props("Distance", "EqslStatus", "LotwStatus", "QrzStatus", "ClublogStatus", "LotwQslRcvd", "LotwQslRDate",
            "LotwDeletedEntity", "QrzQslRcvd", "QrzQslRDate", "QrzDeletedEntity", "EqslQslRcvd", "EqslQslRDate", "EqslDeletedEntity", "ClublogQslRcvd",
            "ClublogQslRDate", "ClublogDeletedEntity", "PaperQslRcvd", "ReviewState", "FixerMarks", "QslVia", "QslRDate", "TimeOff", "DateOff");

        private static PropertyInfo[] Props(params string[] names)
        {
            return names.Select(n => typeof(QSO).GetProperty(n) ?? throw new MissingMemberException("QSO." + n)).ToArray();
        }

        private static string Plain(object value) { return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty; }

        internal static void TakeValues(QSO from, QSO to)
        {
            foreach (PropertyInfo p in Contents.Concat(Known2))
            {
                object now = p.GetValue(from);
                if (Plain(now) != Plain(p.GetValue(to))) p.SetValue(to, now);      // null and "" are the same: nothing
            }
        }

        // One number for the contents, to see later whether anything moved.
        internal static long Stamp(QSO q)
        {
            unchecked
            {
                long h = 1469598103934665603;
                foreach (PropertyInfo p in Contents)
                {
                    foreach (char c in Plain(p.GetValue(q))) h = (h ^ c) * 1099511628211;
                    h = (h ^ 0x1F) * 1099511628211;
                }
                return h;
            }
        }

        private long _seenVersion = -1;                                   // the log as it was when last read here
        private Dictionary<QSO, long> _stamps = new Dictionary<QSO, long>();   // each QSO as it was checked
        private readonly HashSet<QSO> _outdated = new HashSet<QSO>();     // changed or deleted since

        // A test puts its own database here.
        internal static Func<ICollection<int>, Dictionary<int, QSO>> ReadAgain = ids => DataAccess.GetInstance().ReadAgain(ids);

        // False: the log could not be read.
        private async Task<bool> CatchUp()
        {
            // Again when a QSO was changed while they were read. He cannot do it five times in a row.
            for (int round = 0; round < 5 && _seenVersion != DataAccess.ContentVersion; round++)
                if (!await ReadOnce(DataAccess.ContentVersion)) return false;
            return true;
        }

        private async Task<bool> ReadOnce(long version)
        {
            List<QSO> mine = _qsos.Where(q => q.id > 0).ToList();
            if (mine.Count > 0)
            {
                Dictionary<int, QSO> now;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                try { now = await Task.Run(() => ReadAgain(new HashSet<int>(mine.Select(q => q.id)))); }
                catch (Exception ex) { Log.Swallow(ex); return false; }

                var gone = new HashSet<QSO>();
                foreach (QSO q in mine)
                {
                    QSO fresh;
                    if (!now.TryGetValue(q.id, out fresh)) { gone.Add(q); _outdated.Add(q); continue; }
                    if (fresh != null) TakeValues(fresh, q);
                    long was;
                    if (_stamps.TryGetValue(q, out was) && was != Stamp(q)) _outdated.Add(q);
                }
                if (gone.Count > 0) _qsos.RemoveAll(gone.Contains);
                Log.Warn("Log Fixer: read " + mine.Count + " QSOs again in " + clock.ElapsedMilliseconds + " ms, " + gone.Count + " gone, "
                         + (_outdated.Count - gone.Count) + " changed since they were checked");
            }
            _seenVersion = version;
            return true;
        }

        // Asked right before writing. False: nothing may be written; he was told, and the list is made again.
        private async Task<bool> StillAsChecked(IEnumerable<QSO> these)
        {
            List<QSO> all = these.Where(q => q != null).ToList();
            if (!await CatchUp())
            {
                HolyMessageBox.ShowWarning("The log could not be read, so nothing was written.\n\nTry again.", "Log Fixer", this);
                return false;
            }
            if (!all.Any(_outdated.Contains)) return true;
            LetOthersGo();
            HolyMessageBox.Show("Some of these QSOs were changed or deleted in another window.\n\nNothing was written. The Log Fixer checks the log again now.",
                                "Log Fixer", HolyMsgType.Info, this);
            await RunCheck();
            return false;
        }

        // For the list of what was fixed: the other values of a QSO may have moved, and that is no reason not to revert.
        private async Task<bool> RevertCatchesUp(List<FixRow> rows)
        {
            if (await CatchUp() && rows.All(r => r.Qso.id <= 0 || _qsos.Contains(r.Qso))) return true;
            LetOthersGo();
            HolyMessageBox.ShowWarning("Nothing was written. Some of these QSOs are not in the log any more, or the log could not be read."
                                       + "\n\nClose this window and open it again.", "Log Fixer", this);
            return false;
        }

        private static IEnumerable<QSO> EveryQsoOf(IEnumerable<FixRow> rows)
        {
            foreach (FixRow r in rows)
            {
                yield return r.Qso;
                foreach (DupGroup g in r.Findings.Where(f => f.Group != null).Select(f => f.Group))
                {
                    yield return g.Keep;
                    foreach (QSO q in g.Extras) yield return q;
                }
            }
        }
    }
}
