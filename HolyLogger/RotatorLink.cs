using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace HolyLogger
{
    // WHERE THE ANTENNA LOOKS NOW. READS ONLY - nothing in here ever turns an antenna or stops one.
    //
    // His idea, 2026-12-23: a line on the Polar map, from home in the direction of the rotator, always
    // there. This is the half that knows the direction; MapUserControl.ShowRotorLine draws it.
    //
    // The direction comes from Hamlib's rotctld over TCP (its manual, 4.7.2): the command "p" is
    // answered by two lines, azimuth and elevation, or by "RPRT -n" when the rotator did not answer.
    // rotctld is either started here from HolyLogger's own Hamlib folder, or is the one the operator
    // already runs for another program (Options > Antenna Rotator).
    //
    // All of it runs on one background thread. The settings are looked at again every round, so a
    // change in Options needs no restart.
    internal static class RotatorLink
    {
        private const int AskEveryMs = 1000;        // a rotator turns a few degrees a second
        private const int RetryMs = 5000;           // after a failure
        private const int AnswerMs = 5000;          // longest wait for one answer
        private const int MissesAllowed = 3;        // failures in a row before the line is taken away

        private static readonly object Gate = new object();
        private static Thread _thread;
        private static ManualResetEvent _stop;
        private static double? _azimuth;

        // 0-360, or null while the direction is not known (no rotator, or it does not answer).
        public static double? Azimuth { get { lock (Gate) return _azimuth; } }

        // One plain sentence for the Options page. Empty when no rotator is set up.
        public static string Status { get; private set; } = "";
        // Not answering, as far as the last try knows. With an Azimuth: it works. Neither: still trying.
        public static bool Failed { get; private set; }

        // THE TEST BUTTON in Options (his request, 2026-12-23): the settings are taken as they are now, with
        // no waiting, everything is connected afresh and the rotator is asked. The answer to test number n is
        // in Status once TestsDone reaches n.
        private static readonly AutoResetEvent Wake = new AutoResetEvent(false);
        private static int _testsAsked;
        private static volatile int _testsDone;
        public static int TestsDone { get { return _testsDone; } }
        public static int TestNow()
        {
            int n = Interlocked.Increment(ref _testsAsked);
            Wake.Set();
            return n;
        }

        // LIMITED AZIMUTH (his request, 2026-12-23): the direction the antenna must never pass, from either side -
        // going round and round would tear the cables. One full turn lies between its two sides, with the
        // middle opposite. A rotator that can turn more than a full turn (450 degrees) is held to one turn too.
        public static int Limit { get { return Whole(Properties.Settings.Default.RotatorLimit); } }
        public static int Whole(int degrees) { return (degrees % 360 + 360) % 360; }
        public static void LimitChanged()
        {
            try { Changed?.Invoke(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE PRETEND ROTATOR CAN BE TURNED BY HAND (his request, 2026-12-23: "only for simulation, later on
        // it will really control the controllers"). When the rotctld on this computer says it is Hamlib's
        // "Dummy rotator", the yellow circle on the Polar map can be dragged and the antenna is shown where it
        // was let go. NOTHING IS SENT, to anything; with a real rotator there is no dragging at all.
        private static volatile bool _pretend;
        private static double? _draggedTo;
        public static bool Pretend { get { return _pretend; } }
        public static void DragPretend(double azimuth)
        {
            if (!_pretend) return;
            azimuth = (azimuth % 360 + 360) % 360;
            lock (Gate) _draggedTo = azimuth;
            Publish(azimuth, null);
        }

        // Asked on a line of its own, closed at once: whatever a real one answers cannot disturb the reading.
        private static bool IsPretend(Setup s)
        {
            if (s.Own || s.Address != "127.0.0.1") return false;
            try
            {
                using (var ask = Open(s.Address, s.Port, 2000))
                {
                    var st = ask.GetStream();
                    st.Write(new[] { (byte)'_', (byte)'\n' }, 0, 2);
                    return ReadLine(st).StartsWith("Dummy rotator", StringComparison.Ordinal);
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        private static double Direction(TcpClient link)
        {
            double azimuth = AskDirection(link);
            lock (Gate) return _pretend && _draggedTo.HasValue ? _draggedTo.Value : azimuth;
        }

        // A failure whose words are for the operator.
        private sealed class Trouble : IOException { public Trouble(string text) : base(text) { } }

        // Raised on the background thread, only when the direction shown would change.
        public static event Action Changed;

        public static void Start()
        {
            if (_thread != null) return;
            _stop = new ManualResetEvent(false);
            _thread = new Thread(Run) { IsBackground = true, Name = "Rotator" };
            _thread.Start();
        }

        // Called while HolyLogger closes. Does not wait long: rotctld is tied to this process and
        // Windows ends it with us in any case (see KeepWithUs).
        public static void Stop()
        {
            var t = _thread;
            if (t == null) return;
            _stop.Set();
            t.Join(1500);
            _thread = null;
        }

        // ANOTHER PROGRAM ALREADY RUNS HAMLIB FOR A ROTATOR ON THIS COMPUTER: a rotctld that is not ours,
        // and somebody listening on Hamlib's usual port. One on another
        // port is not found; its owner chose that port and can type it in Options.
        public const int UsualPort = 4533;
        private static volatile int _ourHamlib;

        public static bool OtherHamlibRuns()
        {
            try
            {
                bool other = false;
                foreach (var p in Process.GetProcessesByName("rotctld"))
                    using (p) if (p.Id != _ourHamlib) other = true;
                if (!other) return false;
                foreach (var at in System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
                    if (at.Port == UsualPort) return true;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return false;
        }

        // ...and it really has a rotator: it gives a direction. Asked only; nothing is turned.
        public static bool OtherHamlibAnswers()
        {
            if (!OtherHamlibRuns()) return false;
            try { using (var link = Open("127.0.0.1", UsualPort, 2000)) { AskDirection(link); return true; } }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        // ------------------------------------------------------------------ what is set up

        private sealed class Setup
        {
            public bool Own;
            public int Model, Speed, Port;
            public string Device = "", Address = "";
            public string Key { get { return Own + "|" + Model + "|" + Device + "|" + Speed + "|" + Address + "|" + Port; } }
        }

        // Null when there is no rotator, or not everything is filled in yet.
        private static Setup ReadSetup()
        {
            var st = Properties.Settings.Default;
            if (!st.RotatorEnabled) return null;
            if (!st.RotatorStartsHamlib)
                return string.IsNullOrWhiteSpace(st.RotatorHamlibAddress) ? null
                    : new Setup { Address = st.RotatorHamlibAddress.Trim(), Port = st.RotatorHamlibPort };
            string device = (st.RotatorPort ?? "").Trim();
            if (st.RotatorModel <= 0 || device.Length == 0 || device.IndexOf('"') >= 0) return null;
            return new Setup { Own = true, Model = st.RotatorModel, Device = device, Speed = st.RotatorSpeed };
        }

        // ------------------------------------------------------------------ the thread

        private static void Run()
        {
            Setup now = null;
            string waiting = null;                  // a new setup, seen once
            Process hamlib = null;
            TcpClient link = null;
            int misses = 0;

            while (true)
            {
                int wait = AskEveryMs;
                int test = Volatile.Read(ref _testsAsked);
                bool testing = test != _testsDone;
                try
                {
                    Setup want = ReadSetup();
                    string wantKey = want == null ? "" : want.Key, nowKey = now == null ? "" : now.Key;
                    if (testing)
                    {
                        Drop(ref link, ref hamlib);
                        misses = 0;
                        waiting = null;
                        now = want;
                        if (now == null) Publish(null, "Choose your rotator and its port first.", true);
                        else { link = Connect(now, ref hamlib); Publish(Direction(link), null); }
                    }
                    else if (wantKey != nowKey)
                    {
                        Drop(ref link, ref hamlib);
                        Publish(null, want == null ? "" : "Connecting to the rotator...");
                        misses = 0;
                        now = null;
                        // TAKEN ONLY WHEN IT HAS STOPPED CHANGING: the Options page saves at every
                        // choice, and passing over a wrong COM port in the list must not open it -
                        // it may be the radio's.
                        if (waiting != wantKey) { waiting = wantKey; wait = 3000; }
                        else { now = want; wait = 0; }
                    }
                    else
                    {
                        waiting = null;
                        if (now != null)
                        {
                            if (link == null) link = Connect(now, ref hamlib);
                            Publish(Direction(link), null);
                            misses = 0;
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (++misses == 1) Log.Warn("ROTATOR: " + ex.Message);
                    Drop(ref link, ref hamlib);
                    // One lost answer is not a lost rotator: the line stays for a few tries.
                    if (testing || misses >= MissesAllowed || _azimuth == null)
                        Publish(null, ex is Trouble ? ex.Message : now != null && !now.Own
                            ? "The other program does not answer. Most likely it is not running, or the computer or port here is wrong."
                            : "The rotator does not answer. Most likely its control box is off, or the rotator, port or speed chosen here is wrong.", true);
                    wait = RetryMs;
                }
                if (testing) _testsDone = test;
                if (WaitHandle.WaitAny(new WaitHandle[] { _stop, Wake }, wait) == 0) break;
            }
            Drop(ref link, ref hamlib);
        }

        private static void Publish(double? azimuth, string status, bool failed = false)
        {
            bool changed;
            lock (Gate)
            {
                changed = azimuth.HasValue != _azimuth.HasValue
                    || (azimuth.HasValue && Math.Abs(azimuth.Value - _azimuth.Value) >= 0.5);
                if (changed) _azimuth = azimuth;
            }
            Failed = failed;
            Status = status ?? "It works. Your antenna looks to " + Math.Round(azimuth ?? 0) % 360 + "\u00B0 now.";
            if (!changed) return;
            try { Changed?.Invoke(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static void Drop(ref TcpClient link, ref Process hamlib)
        {
            _pretend = false;
            if (link != null) { try { link.Close(); } catch (Exception swallowed) { Log.Swallow(swallowed); } link = null; }
            if (hamlib != null)
            {
                try { if (!hamlib.HasExited) { hamlib.Kill(); hamlib.WaitForExit(1000); } } catch (Exception swallowed) { Log.Swallow(swallowed); }
                _ourHamlib = 0;
                hamlib.Dispose();
                hamlib = null;
            }
        }

        // ------------------------------------------------------------------ Hamlib

        private static TcpClient Connect(Setup s, ref Process hamlib)
        {
            _pretend = IsPretend(s);
            if (!_pretend) lock (Gate) _draggedTo = null;
            if (!s.Own) return Open(s.Address, s.Port, 3000);

            // A free port, not Hamlib's usual 4533: another program's rotctld may sit there.
            var free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            int port = ((IPEndPoint)free.LocalEndpoint).Port;
            free.Stop();

            string folder = OptionsUserControls.RotatorSettingsControl.HamlibFolder;
            string args = "-m " + s.Model + " -r \"" + s.Device + "\"" + (s.Speed > 0 ? " -s " + s.Speed : "")
                        + " -T 127.0.0.1 -t " + port;      // 127.0.0.1: rotctld has no password
            hamlib = Process.Start(new ProcessStartInfo(Path.Combine(folder, "rotctld.exe"), args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = folder,
            });
            _ourHamlib = hamlib.Id;
            KeepWithUs(hamlib);

            // It listens a moment after it starts, or ends at once when the rotator's port cannot be opened.
            for (int i = 0; ; i++)
            {
                if (_stop.WaitOne(250)) throw new OperationCanceledException("closing");
                if (hamlib.HasExited) throw WhyNotOpen(s.Device);
                try { return Open("127.0.0.1", port, 1000); }
                catch (Exception) when (i < 20) { }
            }
        }

        // WHY THE ROTATOR'S PORT DID NOT OPEN. Hamlib only ends; Windows is asked for the reason: no such
        // port, or taken by another program. A free port means it was the rotator that kept silent.
        private static Exception WhyNotOpen(string device)
        {
            if (!device.StartsWith("COM", StringComparison.OrdinalIgnoreCase))
                return new Trouble(device + " could not be reached. Most likely the address is wrong, or nothing runs there.");
            if (Array.FindIndex(System.IO.Ports.SerialPort.GetPortNames(), p => string.Equals(p, device, StringComparison.OrdinalIgnoreCase)) < 0)
                return new Trouble("There is no " + device + " on this computer now. Most likely the cable is not connected, or it is another port.");
            try { using (var port = new System.IO.Ports.SerialPort(device)) port.Open(); }
            catch (UnauthorizedAccessException) { return new Trouble(device + " is used by another program. Most likely it is not the rotator's port, or the other program must be closed."); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return new IOException("Hamlib could not open the rotator on " + device + ".");
        }

        private static TcpClient Open(string address, int port, int ms)
        {
            var c = new TcpClient();
            try
            {
                var r = c.BeginConnect(address, port, null, null);
                if (!r.AsyncWaitHandle.WaitOne(ms)) throw new IOException("No answer from " + address + ":" + port + ".");
                c.EndConnect(r);
                c.ReceiveTimeout = AnswerMs;
                c.SendTimeout = AnswerMs;
                return c;
            }
            catch { c.Close(); throw; }
        }

        private static double AskDirection(TcpClient link)
        {
            var s = link.GetStream();
            s.Write(new[] { (byte)'p', (byte)'\n' }, 0, 2);
            string first = ReadLine(s);
            double azimuth;
            if (!TryAzimuth(first, out azimuth)) throw new IOException("Hamlib answered \"" + first + "\".");
            ReadLine(s);                                            // the elevation, not used
            return azimuth;
        }

        private static string ReadLine(NetworkStream s)
        {
            var line = new StringBuilder();
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0) throw new IOException("Hamlib closed the connection.");
                if (b == '\n') return line.ToString().Trim();
                if (line.Length > 200) throw new IOException("Hamlib's answer is not a direction.");
                line.Append((char)b);
            }
        }

        // "135.000000" -> 135. Some rotators count on past north (to 450) or below it (-180 to 180);
        // on a map those are the same directions.
        internal static bool TryAzimuth(string line, out double azimuth)
        {
            if (!double.TryParse(line, NumberStyles.Float, CultureInfo.InvariantCulture, out azimuth)
                || double.IsNaN(azimuth) || double.IsInfinity(azimuth)) return false;
            azimuth = ((azimuth % 360) + 360) % 360;
            return true;
        }

        // ------------------------------------------------------------------ rotctld ends with HolyLogger

        // However HolyLogger ends - even a crash - Windows closes this job and rotctld with it. Left
        // running, it would hold the rotator's COM port and the next start could not open it.
        private static IntPtr _job;

        private static void KeepWithUs(Process p)
        {
            try
            {
                if (_job == IntPtr.Zero)
                {
                    IntPtr job = CreateJobObject(IntPtr.Zero, null);
                    var info = new JobLimits { LimitFlags = 0x2000 };     // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                    SetInformationJobObject(job, 9, ref info, (uint)Marshal.SizeOf(typeof(JobLimits)));
                    _job = job;
                }
                AssignProcessToJobObject(_job, p.Handle);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        [StructLayout(LayoutKind.Sequential)]
        private struct JobLimits
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
            public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateJobObject(IntPtr security, string name);
        [DllImport("kernel32.dll")]
        private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JobLimits info, uint size);
        [DllImport("kernel32.dll")]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    }
}
