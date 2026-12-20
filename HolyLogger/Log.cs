using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace HolyLogger
{
    // Minimal always-safe diagnostic log. Exists so the codebase's many intentional
    // "keep running no matter what" catch blocks stop being silent: they still swallow,
    // but every swallowed exception now leaves a trace with its exact source location
    // (via caller-info attributes -- no unique message strings needed at call sites).
    //
    // Writes to %LOCALAPPDATA%\<Company>\<Product>\holylogger.log (same folder as logDB.db)
    // and to the debugger output. Never throws; if the disk write fails the app must not care.
    public static class Log
    {
        private static readonly object _sync = new object();
        private static string _path;   // resolved lazily; null until first use, "" if resolution failed

        private const long MaxBytes = 2 * 1024 * 1024;   // start fresh past 2 MB so it can't grow unbounded

        // Where the log is being written. A message that tells the operator "the details are in the
        // log" and leaves them to find it has told them nothing, so the path is available to be
        // printed - and clicked. Null when logging to disk could not be set up.
        public static string FilePath
        {
            get
            {
                lock (_sync)
                {
                    if (_path == null) _path = ResolvePath();
                    return _path.Length == 0 ? null : _path;
                }
            }
        }

        // For exceptions that are deliberately swallowed (catch-and-continue sites).
        public static void Swallow(Exception ex,
            [CallerMemberName] string member = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            if (ex == null) return;
            Write("SWALLOWED", ex.GetType().Name + ": " + ex.Message, member, file, line);
        }

        // For noteworthy events / handled-but-unexpected failures where a message reads better.
        public static void Warn(string message,
            [CallerMemberName] string member = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            Write("WARN", message, member, file, line);
        }

        // For unhandled-exception hooks (App.xaml.cs): full detail including stack trace.
        public static void Fatal(string source, Exception ex)
        {
            Write("UNHANDLED/" + source, ex == null ? "(no exception object)" : ex.ToString(), "", "", 0);
        }

        private static void Write(string level, string message, string member, string file, int line)
        {
            try
            {
                string site = string.IsNullOrEmpty(file)
                    ? ""
                    : "  [" + Path.GetFileName(file) + ":" + line + " " + member + "]";
                string entry = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + level + "  " + message + site;

                System.Diagnostics.Debug.WriteLine("HolyLogger " + entry);

                lock (_sync)
                {
                    if (_path == null) _path = ResolvePath();
                    if (_path.Length == 0) return;

                    // PAST 2 MB THE FILE IS KEPT AS holylogger.prev.log, no longer deleted. It was deleted,
                    // and on 2026-11-21 that wiped four months of start and freeze lines in one go - the
                    // very lines that answer "it is slow" and "it froze". One older file is kept, so
                    // at most 4 MB in all.
                    var fi = new FileInfo(_path);
                    if (fi.Exists && fi.Length > MaxBytes)
                    {
                        try
                        {
                            string prev = Path.Combine(Path.GetDirectoryName(_path), "holylogger.prev.log");
                            File.Delete(prev);
                            File.Move(_path, prev);
                        }
                        catch { fi.Delete(); }   // could not keep it: start fresh, as before
                    }
                    File.AppendAllText(_path, entry + Environment.NewLine);
                }
            }
            catch
            {
                // Logging must never take the app down or cascade; nothing to do.
            }
        }

        private static string ResolvePath()
        {
            try
            {
                // Same company/product-derived folder DataAccess uses for logDB.db.
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                var fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(asm.Location);
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    fvi.CompanyName, fvi.ProductName);
                Directory.CreateDirectory(dir);
                return Path.Combine(dir, "holylogger.log");
            }
            catch
            {
                return string.Empty;   // remembered: disk logging disabled, Debug output still works
            }
        }

        // HOW FAR INTO THE START WE ARE, in seconds from the moment Windows launched the program -
        // not from some point inside it. "It takes 23 seconds to come up" cannot be answered by
        // reading code; it is answered by a handful of these, one per step, and then reading the log.
        public static string SinceLaunch()
        {
            try
            {
                var started = System.Diagnostics.Process.GetCurrentProcess().StartTime;
                return "+" + (DateTime.Now - started).TotalSeconds.ToString("0.0") + "s";
            }
            catch (Exception) { return "+?s"; }
        }


        // ONE STEP OF THE START, and how long the step before it took.
        //
        // "It takes 23 seconds to come up" is not answerable by reading code - the start is a hundred
        // calls and any of them could be the one. A line per step, each carrying the milliseconds since
        // the last, turns that into a list to read: the big number names the culprit.
        private static DateTime _lastStep = DateTime.MinValue;

        public static void Step(string what)
        {
            try
            {
                DateTime now = DateTime.Now;
                string delta = _lastStep == DateTime.MinValue
                    ? ""
                    : "  (" + (now - _lastStep).TotalMilliseconds.ToString("0") + " ms)";
                _lastStep = now;
                Warn("STARTUP " + SinceLaunch() + "  " + what + delta);
            }
            catch (Exception) { }
        }

    }

    // WHAT WENT ON DURING A STOP (his request, 2026-12-20: the wizard's first General page came 13 s
    // after the click, with a PAUSE of 10.6 s, and the log could not say why). A PAUSE says that every
    // thread stood still, not what held them. So once a second the watch notes what every program on the
    // PC has used so far, and a stop is written with the difference:
    //  - our own processor time near 0 and Visual Studio's high = the debugger held us;
    //  - our own processor time high = it was our work, or a memory cleanup;
    //  - both low, with much reading from the disk = files being loaded; an antivirus shows by name;
    //  - the program parts (.NET assemblies) loaded and the exceptions thrown meanwhile: each of them
    //    makes an attached debugger stop the whole program for a moment.
    internal static class StopClues
    {
        internal struct Use { public string Name; public long Cpu, Read, Faults; }

        internal sealed class Moment
        {
            internal long AtMs;
            internal System.Collections.Generic.Dictionary<long, Use> All;
            internal int Gen0, Gen1, Gen2;
        }

        private struct Seen { public long AtMs; public string What; }
        private static readonly System.Collections.Generic.Queue<Seen> Parts = new System.Collections.Generic.Queue<Seen>();
        private static readonly System.Collections.Generic.Queue<Seen> Thrown = new System.Collections.Generic.Queue<Seen>();
        private const int Keep = 400;
        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        private static int _listening;

        internal static void Listen()
        {
            if (System.Threading.Interlocked.Exchange(ref _listening, 1) != 0) return;
            AppDomain.CurrentDomain.AssemblyLoad += (s, e) =>
            {
                try { Note(Parts, e.LoadedAssembly.GetName().Name); } catch (Exception) { }
            };
            AppDomain.CurrentDomain.FirstChanceException += (s, e) => Note(Thrown, e.Exception.GetType().Name);
        }

        private static void Note(System.Collections.Generic.Queue<Seen> list, string what)
        {
            lock (list)
            {
                list.Enqueue(new Seen { AtMs = Clock.ElapsedMilliseconds, What = what });
                if (list.Count > Keep) list.Dequeue();
            }
        }

        internal static Moment Now()
        {
            return new Moment
            {
                AtMs = Clock.ElapsedMilliseconds,
                All = ReadPrograms(),
                Gen0 = GC.CollectionCount(0), Gen1 = GC.CollectionCount(1), Gen2 = GC.CollectionCount(2),
            };
        }

        // The difference between that moment and now, as the end of a log line.
        internal static string Since(Moment from)
        {
            if (from == null) return "";
            try
            {
                var now = Now();
                var sb = new System.Text.StringBuilder();
                sb.Append("  | in the last ").Append(Sec(now.AtMs - from.AtMs)).Append(" s: ");
                long me = System.Diagnostics.Process.GetCurrentProcess().Id;
                var others = new System.Collections.Generic.List<Use>();
                foreach (var kv in now.All)
                {
                    var b = kv.Value;
                    Use a;
                    from.All.TryGetValue(kv.Key, out a);
                    var d = new Use { Name = b.Name, Cpu = b.Cpu - a.Cpu, Read = b.Read - a.Read, Faults = b.Faults - a.Faults };
                    if (kv.Key == me)
                        sb.Append("HolyLogger used ").Append(Cpu(d.Cpu)).Append(" s of processor, read ").Append(Mb(d.Read))
                          .Append(" MB, ").Append(d.Faults).Append(" page faults");
                    else if (kv.Key != 0 && (d.Cpu >= 3000000 || d.Read >= 20L * 1024 * 1024)) others.Add(d);   // 0.3 s or 20 MB; 0 = idle
                }
                others.Sort((x, y) => y.Cpu.CompareTo(x.Cpu));
                sb.Append(" | other programs: ");
                if (others.Count == 0) sb.Append("none busy");
                for (int i = 0; i < others.Count && i < 6; i++)
                    sb.Append(i > 0 ? ", " : "").Append(others[i].Name).Append(' ').Append(Cpu(others[i].Cpu)).Append(" s")
                      .Append(others[i].Read >= 1024 * 1024 ? " (read " + Mb(others[i].Read) + " MB)" : "");
                sb.Append(" | memory cleanups ").Append(now.Gen0 - from.Gen0).Append('/').Append(now.Gen1 - from.Gen1)
                  .Append('/').Append(now.Gen2 - from.Gen2);
                sb.Append(" | program parts loaded: ").Append(List(Parts, from.AtMs, false));
                sb.Append(" | exceptions: ").Append(List(Thrown, from.AtMs, true));
                return sb.ToString();
            }
            catch (Exception ex) { return "  | (the clues could not be read: " + ex.GetType().Name + ")"; }
        }

        private static string List(System.Collections.Generic.Queue<Seen> list, long fromMs, bool count)
        {
            var names = new System.Collections.Generic.List<string>();
            lock (list) foreach (var x in list) if (x.AtMs >= fromMs) names.Add(x.What);
            if (names.Count == 0) return "none";
            int all = names.Count;
            if (count)
            {
                var n = new System.Collections.Generic.Dictionary<string, int>();
                foreach (string s in names) { int c; n.TryGetValue(s, out c); n[s] = c + 1; }
                names.Clear();
                foreach (var kv in n) names.Add(kv.Key + " x" + kv.Value);
            }
            return all + " (" + string.Join(", ", names) + ")";
        }

        private static string Sec(long ms) => (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        private static string Cpu(long ticks) => (ticks / 10000000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        private static string Mb(long bytes) => (bytes / 1048576.0).ToString("0", System.Globalization.CultureInfo.InvariantCulture);

        [System.Runtime.InteropServices.DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(int what, IntPtr buffer, int size, out int needed);

        // Every program's processor time, page faults and disk reading, in one question to Windows. (.NET's
        // Process class opens each program and throws for the ones it may not open - some hundred
        // exceptions a time, and exceptions are one of the things being looked for here.)
        // The offsets are those of SYSTEM_PROCESS_INFORMATION in a 64-bit program.
        private static System.Collections.Generic.Dictionary<long, Use> ReadPrograms()
        {
            var all = new System.Collections.Generic.Dictionary<long, Use>();
            if (IntPtr.Size != 8) return all;
            int size = 1024 * 1024;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                IntPtr buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);
                try
                {
                    int needed;
                    int answer = NtQuerySystemInformation(5, buffer, size, out needed);
                    if (answer == unchecked((int)0xC0000004)) { size = Math.Max(needed, size) + 256 * 1024; continue; }
                    if (answer != 0) return all;
                    IntPtr p = buffer;
                    while (true)
                    {
                        int chars = (ushort)System.Runtime.InteropServices.Marshal.ReadInt16(p, 0x38) / 2;
                        IntPtr text = System.Runtime.InteropServices.Marshal.ReadIntPtr(p, 0x40);
                        long id = System.Runtime.InteropServices.Marshal.ReadInt64(p, 0x50);
                        all[id] = new Use
                        {
                            Name = text == IntPtr.Zero ? "Idle" : System.Runtime.InteropServices.Marshal.PtrToStringUni(text, chars),
                            Cpu = System.Runtime.InteropServices.Marshal.ReadInt64(p, 0x28) + System.Runtime.InteropServices.Marshal.ReadInt64(p, 0x30),
                            Faults = (uint)System.Runtime.InteropServices.Marshal.ReadInt32(p, 0x80),
                            Read = System.Runtime.InteropServices.Marshal.ReadInt64(p, 0xE8),
                        };
                        int next = System.Runtime.InteropServices.Marshal.ReadInt32(p, 0);
                        if (next == 0) return all;
                        p = IntPtr.Add(p, next);
                    }
                }
                finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer); }
            }
            return all;
        }
    }

    // ── FREEZE WATCH ──────────────────────────────────────────────────────────────────────────────
    //
    // 2026-11-24: users said HolyLogger "freezes from time to time, the spinner turns and you have to
    // wait", and the log could not say when, for how long, or what was running - nothing wrote it down.
    // This watch writes it down, all the time, not only during the start:
    //
    //  - FREEZE: a background thread asks the window's thread a tiny question four times a second, at
    //    Input priority - the same place in the queue a mouse click waits. No answer for 2 s = the
    //    window is frozen for the operator: a line when it starts, every 10 s while it lasts, and when
    //    it ends with how long it was. At 3 s (and again at 15 s) the window's thread is stopped for an
    //    instant and its call stack is read - that names the code that holds it.
    //  - PAUSE: the watch's own thread did not run either. A full memory cleanup (gen 2 collection)
    //    stops EVERY thread, so this is how a cleanup pause shows; the cleanup count says if it was one.
    //  - BUSY: HolyLogger's own busy signs - the busy screen, the round progress spinner, the wait
    //    cursor - each get a line when they go on and off, so "the spinner turned" can be told apart
    //    from "Windows showed its busy cursor over a window that did not answer".
    //
    // Every line also says the memory, what the window's thread was running (the dispatcher work
    // item's name) and which background jobs were busy (Job below - the Google Drive sync uses it).
    // The watch costs one tiny work item every 250 ms; it writes only when something happens.
    public static class FreezeWatch
    {
        private const int TickMs = 250;
        private const long FreezeMs = 2000;
        // The first stack is read the moment a freeze is noticed. It was read at 3 s, and the freezes of
        // 2026-11-24 (1.6-3.9 s) mostly ended before that, so they left no stack and no clue.
        private const long FirstStackMs = FreezeMs;
        private const long SecondStackMs = 15000;
        private const long StillFrozenEveryMs = 10000;
        private const long PauseMs = 2000;
        private const int MaxStacksPerRun = 10;

        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        private static System.Windows.Threading.Dispatcher _ui;
        private static System.Threading.Thread _watch;

        // Longs are not read or written in one step in a 32-bit program, so these go through Interlocked.
        private static long _pingSentMs = -1;    // when the waiting question was posted; -1 = none waiting
        private static long _answeredMs = -1;    // when the window's thread last answered

        // What the window's thread is running right now (set by the dispatcher hooks on that thread).
        private static volatile System.Windows.Threading.DispatcherOperation _runningOp;
        private static readonly System.Collections.Generic.Stack<System.Windows.Threading.DispatcherOperation> _opStack =
            new System.Collections.Generic.Stack<System.Windows.Threading.DispatcherOperation>();

        // HolyLogger's own busy signs. The texts are read by the watch thread (a reference is read in one
        // step; a moment-old text is fine); the times only on the window's. Not volatile: passed by ref.
        private static string _busyScreen, _spinner;
        private static volatile bool _waitCursorOn;
        private static long _busyScreenSinceMs = -1, _spinnerSinceMs = -1, _waitCursorSinceMs = -1;

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, string> _jobs =
            new System.Collections.Concurrent.ConcurrentDictionary<long, string>();
        private static long _jobSeq;
        private static int _stacksTaken;

        private static readonly System.Reflection.FieldInfo OpMethod =
            typeof(System.Windows.Threading.DispatcherOperation).GetField("_method",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        // Called once, on the window's thread, when the main window is up.
        public static void Start(System.Windows.Threading.Dispatcher ui)
        {
            try
            {
                if (_watch != null || ui == null) return;
                _ui = ui;

                var hooks = ui.Hooks;
                hooks.OperationStarted += (s, e) => { _opStack.Push(e.Operation); _runningOp = e.Operation; };
                System.Windows.Threading.DispatcherHookEventHandler ended = (s, e) =>
                {
                    // nested work (a dialog shown from inside other work) ends first, so a stack
                    while (_opStack.Count > 0 && _opStack.Pop() != e.Operation) { }
                    _runningOp = _opStack.Count > 0 ? _opStack.Peek() : null;
                };
                hooks.OperationCompleted += ended;
                hooks.OperationAborted += ended;

                StopClues.Listen();
                _watch = new System.Threading.Thread(Watch)
                {
                    IsBackground = true,
                    Name = "HolyLogger freeze watch",
                    Priority = System.Threading.ThreadPriority.AboveNormal,
                };
                _watch.Start();
                Log.Warn("FREEZE WATCH started (the window is asked every " + TickMs + " ms; no answer for "
                         + (FreezeMs / 1000) + " s is written here as a FREEZE)");
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // A background job, named for the freeze lines while it runs:  using (FreezeWatch.Job("...")) { ... }
        public static IDisposable Job(string what)
        {
            long id = System.Threading.Interlocked.Increment(ref _jobSeq);
            _jobs[id] = what + " (since " + DateTime.Now.ToString("HH:mm:ss") + ")";
            return new JobEnd(id);
        }

        // The background jobs running at this moment, for a log line that wants to say so.
        public static string JobsNow()
        {
            var jobs = new System.Collections.Generic.List<string>(_jobs.Values);
            return jobs.Count == 0 ? "none" : string.Join("; ", jobs);
        }

        private sealed class JobEnd : IDisposable
        {
            private readonly long _id;
            public JobEnd(long id) { _id = id; }
            public void Dispose() { string gone; _jobs.TryRemove(_id, out gone); }
        }

        // The main window's busy screen (the "Loading log..." cover). Window's thread only.
        public static void BusyScreen(bool on, string what)
        {
            try { Sign(on, what, "the busy screen", ref _busyScreen, ref _busyScreenSinceMs); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The main window's round progress spinner (imports, uploads, Remove Duplicates...). Window's thread only.
        public static void Spinner(bool on, string what)
        {
            try { Sign(on, what, "the progress spinner", ref _spinner, ref _spinnerSinceMs); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static void Sign(bool on, string what, string name, ref string text, ref long sinceMs)
        {
            long now = Clock.ElapsedMilliseconds;
            if (on && sinceMs < 0)
            {
                sinceMs = now;
                text = string.IsNullOrWhiteSpace(what) ? "(no text)" : what.Trim();
                Log.Warn("BUSY  " + name + " ON: \"" + text + "\"" + Context(-1));
            }
            else if (!on && sinceMs >= 0)
            {
                Log.Warn("BUSY  " + name + " OFF after " + Sec(now - sinceMs) + " s: \"" + text + "\"");
                sinceMs = -1;
                text = null;
            }
        }

        // The answer to the watch's question - runs on the window's thread. Also looks at the wait
        // cursor, which is set in some seventy places, so it is watched here rather than at each one.
        private static void Answer()
        {
            long now = Clock.ElapsedMilliseconds;
            System.Threading.Interlocked.Exchange(ref _answeredMs, now);
            System.Threading.Interlocked.Exchange(ref _pingSentMs, -1);
            try
            {
                var c = System.Windows.Input.Mouse.OverrideCursor;
                bool wait = c != null && (c == System.Windows.Input.Cursors.Wait || c == System.Windows.Input.Cursors.AppStarting);
                if (wait && _waitCursorSinceMs < 0)
                {
                    _waitCursorSinceMs = now;
                    _waitCursorOn = true;
                }
                else if (!wait && _waitCursorSinceMs >= 0)
                {
                    long ms = now - _waitCursorSinceMs;
                    _waitCursorSinceMs = -1;
                    _waitCursorOn = false;
                    if (ms >= 1000) Log.Warn("BUSY  the wait cursor was on for " + Sec(ms) + " s");
                }
            }
            catch (Exception) { }
        }

        private static void Watch()
        {
            long lastLoop = Clock.ElapsedMilliseconds;
            int lastGen2 = GC.CollectionCount(2);
            bool frozen = false;
            long frozenFrom = 0, nextStack = 0, nextStill = 0;
            int gen2AtFreeze = 0;
            StopClues.Moment lastSecond = StopClues.Now(), beforeFreeze = null;   // what every program had used, a second ago at most
            int loops = 0;

            while (true)
            {
                try
                {
                    System.Threading.Thread.Sleep(TickMs);
                    var ui = _ui;
                    if (ui == null || ui.HasShutdownStarted) return;

                    long now = Clock.ElapsedMilliseconds;
                    int gen2 = GC.CollectionCount(2);

                    // THE WATCH ITSELF STOOD STILL: every thread did, not only the window's.
                    long gap = now - lastLoop - TickMs;
                    if (gap >= PauseMs)
                    {
                        int cleanups = gen2 - lastGen2;
                        Log.Warn("PAUSE  the whole program stood still for " + Sec(gap) + " s  | full memory cleanups"
                                 + " during it: " + cleanups
                                 + (cleanups == 0 && gap > 120000 ? " (none - the PC was probably asleep)" : "")
                                 + Context(-1) + StopClues.Since(lastSecond));
                        // a question that waited through it must not count that time as a window freeze
                        if (!frozen)
                        {
                            long waiting = System.Threading.Interlocked.Read(ref _pingSentMs);
                            if (waiting >= 0) System.Threading.Interlocked.CompareExchange(ref _pingSentMs, now, waiting);
                        }
                    }
                    lastLoop = now;
                    lastGen2 = gen2;
                    var secondAgo = lastSecond;
                    if (++loops % (1000 / TickMs) == 0) lastSecond = StopClues.Now();
                    // the freeze is noticed 2 s in; a question that just began to wait = the last calm moment
                    if (!frozen && System.Threading.Interlocked.Read(ref _pingSentMs) < 0) beforeFreeze = secondAgo;

                    long sent = System.Threading.Interlocked.Read(ref _pingSentMs);
                    if (sent < 0)
                    {
                        // answered
                        if (frozen)
                        {
                            frozen = false;
                            long answered = System.Threading.Interlocked.Read(ref _answeredMs);
                            Log.Warn("FREEZE ended - the window answered again after " + Sec(answered - frozenFrom) + " s"
                                     + Context(gen2AtFreeze) + StopClues.Since(beforeFreeze));
                        }
                        System.Threading.Interlocked.Exchange(ref _pingSentMs, now);
                        ui.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(Answer));
                        continue;
                    }

                    long waited = now - sent;
                    if (!frozen && waited >= FreezeMs)
                    {
                        frozen = true;
                        frozenFrom = sent;
                        gen2AtFreeze = gen2;
                        nextStack = sent + FirstStackMs;
                        nextStill = now + StillFrozenEveryMs;
                        Log.Warn("FREEZE started - the window has not answered for " + Sec(waited) + " s" + Context(-1));
                    }
                    if (!frozen) continue;

                    if (nextStack > 0 && now >= nextStack && _stacksTaken < MaxStacksPerRun)
                    {
                        bool first = nextStack == frozenFrom + FirstStackMs;
                        nextStack = first ? frozenFrom + SecondStackMs : 0;
                        _stacksTaken++;
                        Log.Warn("FREEZE  " + Sec(now - frozenFrom) + " s in, the window's thread is in: " + WindowThreadStack(ui.Thread));
                        if (first) Log.Warn("FREEZE  programs running now: " + RunningPrograms());
                    }
                    if (now >= nextStill)
                    {
                        nextStill = now + StillFrozenEveryMs;
                        Log.Warn("FREEZE still on - " + Sec(now - frozenFrom) + " s so far" + Context(gen2AtFreeze));
                    }
                }
                catch (Exception swallowed)
                {
                    Log.Swallow(swallowed);
                    try { System.Threading.Thread.Sleep(5000); } catch (Exception) { }
                }
            }
        }

        // WHAT HOLDS THE WINDOW. The window's thread is stopped for an instant and its stack read on a
        // helper thread. It is started again within 2 s whatever happens - a helper that got stuck reading
        // the stack can cost those 2 s of an already frozen window, never more. (Thread.Suspend is marked
        // old because it is dangerous as a way of controlling a program; for a stack read it is what the
        // runtime offers, and the resume is guaranteed below.)
        private static string WindowThreadStack(System.Threading.Thread target)
        {
            if (target == null) return "(no thread)";
            string result = "(the stack could not be read)";
            bool suspended = false;
#pragma warning disable 618
            try
            {
                target.Suspend();
                suspended = true;
                string read = null;
                var reader = new System.Threading.Thread(() =>
                {
                    try { read = Frames(new System.Diagnostics.StackTrace(target, false), 30); }
                    catch (Exception ex) { read = "(the stack could not be read: " + ex.GetType().Name + ")"; }
                }) { IsBackground = true, Name = "HolyLogger freeze watch stack" };
                reader.Start();
                if (reader.Join(2000) && read != null) result = read;
                else result = "(reading the stack took over 2 s - given up)";
            }
            catch (Exception ex) { result = "(the stack could not be read: " + ex.GetType().Name + ": " + ex.Message + ")"; }
            finally
            {
                if (suspended) { try { target.Resume(); } catch (Exception) { } }
            }
#pragma warning restore 618
            return result;
        }

        // ownOnly: leave out .NET's and SQLite's own frames, so the list is HolyLogger's code.
        // WHO ELSE IS ON THE PC (2026-11-25). A friend's window froze 45 s inside Windows' accessibility
        // code (UI Automation): another program was reading HolyLogger's screen, and Windows does not say
        // which. The names of the programs running at the freeze (names only, no window titles), each once,
        // with how many copies run, are what can point to it.
        private static string RunningPrograms()
        {
            try
            {
                var counts = new System.Collections.Generic.SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in System.Diagnostics.Process.GetProcesses())
                {
                    try
                    {
                        string name = p.ProcessName;
                        int n;
                        counts.TryGetValue(name, out n);
                        counts[name] = n + 1;
                    }
                    catch (Exception) { }
                    finally { p.Dispose(); }
                }
                var parts = new System.Collections.Generic.List<string>();
                foreach (var kv in counts) parts.Add(kv.Value > 1 ? kv.Key + " x" + kv.Value : kv.Key);
                return counts.Count + " different: " + string.Join(", ", parts);
            }
            catch (Exception ex) { return "(could not be listed: " + ex.GetType().Name + ")"; }
        }

        internal static string Frames(System.Diagnostics.StackTrace st, int max, bool ownOnly = false)
        {
            var parts = new System.Collections.Generic.List<string>();
            foreach (var f in st.GetFrames() ?? new System.Diagnostics.StackFrame[0])
            {
                var m = f.GetMethod();
                if (m == null) continue;
                if (ownOnly)
                {
                    string ns = m.DeclaringType != null ? m.DeclaringType.Namespace ?? "" : "";
                    if (ns == "System" || ns.StartsWith("System.") || ns.StartsWith("MS.")
                        || m.DeclaringType == typeof(BigChangeWatch)) continue;
                }
                parts.Add((m.DeclaringType != null ? m.DeclaringType.Name + "." : "") + m.Name);
                if (parts.Count >= max) { parts.Add("..."); break; }
            }
            return parts.Count == 0 ? "(empty)" : string.Join(" < ", parts);
        }

        private static string Context(int gen2From)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                long privateBytes = 0;
                using (var p = System.Diagnostics.Process.GetCurrentProcess()) privateBytes = p.PrivateMemorySize64;
                sb.Append("  | memory ").Append(GC.GetTotalMemory(false) / (1024 * 1024)).Append(" MB in objects, ")
                  .Append(privateBytes / (1024 * 1024)).Append(" MB in all");
                if (gen2From >= 0) sb.Append(" | full memory cleanups since it started: ").Append(GC.CollectionCount(2) - gen2From);
                sb.Append(" | window's work: ").Append(NameOf(_runningOp));
                string busy = _busyScreen, spin = _spinner;
                if (busy != null) sb.Append(" | busy screen up: \"").Append(busy).Append('"');
                if (spin != null) sb.Append(" | progress spinner on: \"").Append(spin).Append('"');
                if (_waitCursorOn) sb.Append(" | wait cursor on");
                sb.Append(" | background jobs: ").Append(JobsNow());
                if (System.Diagnostics.Debugger.IsAttached) sb.Append(" | debugger attached");
            }
            catch (Exception) { }
            return sb.ToString();
        }

        private static string NameOf(System.Windows.Threading.DispatcherOperation op)
        {
            try
            {
                if (op == null) return "nothing (idle)";
                return NameOfWork(op) + " [" + op.Priority + "]";
            }
            catch (Exception) { return "unknown"; }
        }

        // The name of one piece of work on the window's thread. A timer's work is always WPF's own
        // DispatcherTimer.FireTick, which says nothing - so for a timer the handlers on its Tick are named
        // instead, with its interval. Both names come from private fields; if a future .NET renames them
        // the answer is only less precise, never an error.
        private static readonly System.Reflection.FieldInfo TimerTick =
            typeof(System.Windows.Threading.DispatcherTimer).GetField("Tick",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        internal static string NameOfWork(System.Windows.Threading.DispatcherOperation op)
        {
            try
            {
                var d = OpMethod?.GetValue(op) as Delegate;
                if (d == null) return "unknown";
                var timer = d.Target as System.Windows.Threading.DispatcherTimer;
                if (timer != null)
                {
                    var tick = TimerTick?.GetValue(timer) as Delegate;
                    if (tick == null) return "a timer (" + timer.Interval.TotalMilliseconds + " ms, its handler unknown)";
                    var names = new System.Collections.Generic.List<string>();
                    foreach (var h in tick.GetInvocationList()) names.Add(MethodName(h.Method));
                    return "timer " + string.Join(" + ", names) + " (every " + timer.Interval.TotalMilliseconds + " ms)";
                }
                string owner = d.Target != null ? d.Target.GetType().Name : d.Method.DeclaringType?.Name;
                return owner + "." + d.Method.Name;
            }
            catch (Exception) { return "unknown"; }
        }

        // A lambda lives in a compiler-made class ("<>c__DisplayClass12_0") whose name says nothing, so
        // the class it sits inside is named too: MainWindow.<>c__DisplayClass12_0.<StartX>b__0.
        private static string MethodName(System.Reflection.MethodInfo m)
        {
            var t = m.DeclaringType;
            if (t == null) return m.Name;
            string owner = t.DeclaringType != null ? t.DeclaringType.Name + "." + t.Name : t.Name;
            return owner + "." + m.Name;
        }

        private static string Sec(long ms)
        {
            return (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    // ── BIG CHANGE WATCH ──────────────────────────────────────────────────────────────────────────
    //
    // 2026-11-24: a user's sync diary grew by 36,000 and then 32,000 lines in one minute - every QSO
    // of the log written again - and nothing in the log said what did it. Every change to a QSO, log or
    // ARRL row goes through the one database connection, and SQLite tells it about each changed row;
    // when 1,000 of them come within seconds, the code that is making them (its call stack) is written
    // once. Counting costs nothing worth measuring; the line is written once per burst.
    public static class BigChangeWatch
    {
        private const int Threshold = 1000;
        private const long QuietMs = 5000;   // this long with no change ends a burst

        private static readonly object Gate = new object();
        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        private static long _lastMs = -QuietMs;
        private static int _count;

        public static void Attach(System.Data.SQLite.SQLiteConnection con)
        {
            try { if (con != null) con.Update += OnRowChanged; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static void OnRowChanged(object sender, System.Data.SQLite.UpdateEventArgs e)
        {
            try
            {
                string table = e.Table;
                if (table != "qso" && table != "logs" && table != "arrl_granted") return;
                bool tell;
                lock (Gate)
                {
                    long now = Clock.ElapsedMilliseconds;
                    if (now - _lastMs > QuietMs) _count = 0;
                    _lastMs = now;
                    tell = ++_count == Threshold;
                }
                if (!tell) return;
                var t = System.Threading.Thread.CurrentThread;
                bool window = System.Windows.Application.Current != null
                              && System.Windows.Application.Current.Dispatcher.Thread == t;
                Log.Warn("BIG CHANGE  " + Threshold + " rows of '" + table + "' changed within seconds (" + e.Event + "), on "
                         + (window ? "the window's thread" : "a background thread")
                         + ", made by: " + FreezeWatch.Frames(new System.Diagnostics.StackTrace(1, false), 25, true));
            }
            catch (Exception) { }
        }
    }
}
