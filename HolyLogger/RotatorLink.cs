using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace HolyLogger
{
    // WHERE THE ANTENNA LOOKS NOW, AND THE ORDERS TO TURN IT (turning: since 2026-12-24).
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
        // HOW OFTEN THE DIRECTION IS ASKED (his decision, 2026-12-24): 1 to 5 seconds, set in Options, also while the
        // antenna turns. Never faster than once a second: an old controller can get confused. Not slower than 5: an
        // antenna that turns the wrong way would be noticed too late.
        public const int FastestAsk = 1, SlowestAsk = 5;
        public static int AskSeconds { get { return Math.Max(FastestAsk, Math.Min(SlowestAsk, Properties.Settings.Default.RotatorAskSeconds)); } }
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

        // ------------------------------------------------------------------ turning the antenna
        //
        // TWO THINGS ON THE MAP (his words, 2026-12-24): the yellow LINE is where the antenna looks now, the yellow
        // CIRCLE is where the operator wants it. Moving the circle is the order to turn. After STOP, or when the
        // antenna is turned by its own control box, the circle goes back to the antenna: nothing is wanted then.
        //
        // Asked for on any thread; done by the one that talks to the rotator. How it goes there without passing
        // the limited azimuth: RotatorTurn.
        private static double? _goal;               // where the circle is; null: at the antenna
        private static double? _order;              // not given to the rotator yet
        private static volatile bool _stopAsked;
        private static double _restsAt;             // where the antenna stood when it had arrived
        private static double _elevation;           // of an antenna that also goes up: sent back as it was read
        private static RotatorTurn _turn = new RotatorTurn(0);
        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        public static double? Goal { get { lock (Gate) return _goal; } }

        // STOP IS ON THE MAP ONLY WHILE THE ANTENNA TURNS (his request, 2026-12-24): ordered from here, or seen to
        // move - at least 2 degrees from one reading to the next or the one after, so a reading that trembles is not a turn.
        private static volatile bool _turning;
        private static double _movedTo = double.NaN, _movedAt;
        public static bool Turning { get { return _turning; } }

        // there: it shows the direction it was sent to. STOP goes away with that very reading (his request, 2026-12-24);
        // it used to wait two or three seconds more, until the antenna was seen to stand still.
        private static void SeeTurning(double azimuth, double now, bool there)
        {
            bool moving = _turning && now - _movedAt <= AskSeconds + 1;
            if (double.IsNaN(_movedTo) || Math.Abs(RotatorTurn.Short(azimuth - _movedTo)) >= 2)
            {
                moving = !double.IsNaN(_movedTo) && now - _movedAt <= AskSeconds + 2;
                _movedTo = azimuth;
                _movedAt = now;
            }
            if (there) { _movedTo = azimuth; _movedAt = now; }
            bool turning = !there && (moving || _turn.Turning);
            lock (Gate) turning |= _order.HasValue;
            if (turning == _turning) return;
            _turning = turning;
            Tell();
        }

        // One plain sentence when a turn went wrong, for the map; the number grows with every new one.
        public static string Trouble { get; private set; } = "";
        public static int Troubles { get; private set; }

        // How many times the operator himself moved the circle or pressed STOP.
        public static int ByHand { get; private set; }

        public static void TurnTo(double azimuth, bool byHand)
        {
            if (byHand) ByHand++;
            lock (Gate)
            {
                if (_azimuth == null) return;
                _goal = _order = RotatorTurn.Allowed(azimuth, Limit);
                _stopAsked = false;
                _turning = true;
            }
            Log.Warn("ROTATOR: turn to " + Text(azimuth) + (byHand ? ", the circle was moved" : ", for the callsign") + "; the antenna looks to " + Text(Azimuth ?? 0));
            Wake.Set();
            Tell();
        }

        public static void StopTurning()
        {
            ByHand++;
            lock (Gate) { _order = null; _goal = null; _stopAsked = true; }
            Log.Warn("ROTATOR: STOP pressed");
            Wake.Set();
            Tell();
        }

        private static string Text(double degrees) { return degrees.ToString("0.#", CultureInfo.InvariantCulture); }

        private static void Tell()
        {
            try { Changed?.Invoke(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static double Direction(TcpClient link, Setup s)
        {
            return s.Own ? AskOwn(link, s) : AskDirection(link);
        }

        // One round with a rotator that answers: STOP first, then where it looks, then the next order.
        private static void Round(TcpClient link, Setup s)
        {
            if (_turn.Limit != Limit)
            {
                if (_turn.Turning) { _stopAsked = true; lock (Gate) if (_order == null) _goal = null; }
                _turn = new RotatorTurn(Limit);
            }
            if (_stopAsked)
            {
                _turn.Cancel();
                SendStop(link);
                _stopAsked = false;
            }
            double azimuth = Direction(link, s), now = Clock.Elapsed.TotalSeconds, go;
            _turn.Read(azimuth);

            double? order;
            lock (Gate) { order = _order; _order = null; }
            if (order.HasValue) _turn.Order(order.Value, now);

            bool turning = _turn.Turning;
            var act = _turn.Next(now, out go);
            switch (act)
            {
                case RotatorTurn.Act.Go:
                    if (!SendTurn(link, go))
                        GiveUp(link, "The rotator did not take the order to turn. Most likely another rotator must be chosen in Options.", false);
                    break;
                case RotatorTurn.Act.Arrived:
                    Log.Warn("ROTATOR: arrived, the antenna looks to " + Text(azimuth));
                    _restsAt = azimuth;
                    break;
                case RotatorTurn.Act.DoesNotMove:
                    GiveUp(link, "The antenna does not turn. Most likely the control box is off, or something blocks the antenna.", true);
                    break;
                case RotatorTurn.Act.WrongWay:
                    GiveUp(link, "The antenna turned the wrong way and was stopped. Most likely the Limited azimuth in Options is not right for your rotator.", true);
                    break;
                case RotatorTurn.Act.Nothing:
                    // At rest, and it moves all the same: somebody turns it at its control box. The circle goes along.
                    if (!turning) lock (Gate) if (_order == null && _goal.HasValue && Math.Abs(RotatorTurn.Short(azimuth - _restsAt)) > 5) _goal = null;
                    break;
            }
            Publish(azimuth, null);
            SeeTurning(azimuth, now, _turn.There || act == RotatorTurn.Act.Arrived);
        }

        private static void GiveUp(TcpClient link, string trouble, bool stop)
        {
            _turn.Cancel();
            lock (Gate) if (_order == null) _goal = null;
            Log.Warn("ROTATOR: " + trouble);
            LogTalk();
            Trouble = trouble;
            Troubles++;
            if (stop) SendStop(link);
            Tell();
        }

        // Hamlib's "P <azimuth> <elevation>". A rotator that counts -180 to 180 refuses 200 (RPRT -1) and takes -160.
        // One that knows only azimuth has no such order: it gets the GS-232's own "M200".
        private static bool SendTurn(TcpClient link, double azimuth)
        {
            int whole = (int)Math.Round(azimuth) % 360;
            if (_asksC)
            {
                SendRaw(link, "M" + whole.ToString("000", CultureInfo.InvariantCulture), 500);
                return true;
            }
            int answer = Order(link, "P " + whole + " " + _elevation.ToString("0.0", CultureInfo.InvariantCulture));
            if (answer == -1 && whole >= 180) answer = Order(link, "P " + (whole - 360) + " " + _elevation.ToString("0.0", CultureInfo.InvariantCulture));
            // Refused, or not known to this rotator. Anything else (no reply to the order) shows itself: it turns or not.
            return answer != -1 && answer != -4 && answer != -11;
        }

        private static void SendStop(TcpClient link)
        {
            if (_asksC) { SendRaw(link, "S", 500); return; }
            int answer = Order(link, "S");
            double? here = Azimuth;
            if ((answer == -4 || answer == -11) && here.HasValue) SendTurn(link, here.Value);   // no stop: "stay here"
        }

        // Returns the number of Hamlib's "RPRT n": 0 is done.
        private static int Order(TcpClient link, string order)
        {
            var s = link.GetStream();
            var bytes = Encoding.ASCII.GetBytes(order + "\n");
            s.Write(bytes, 0, bytes.Length);
            string line = ReadLine(s);
            int n;
            if (!line.StartsWith("RPRT ", StringComparison.Ordinal) || !int.TryParse(line.Substring(5), out n))
                throw new IOException("Hamlib answered \"" + line + "\" to \"" + order + "\".");
            Log.Warn("ROTATOR: " + order + " -> " + line);
            return n;
        }

        // THE ROTATOR HOLYLOGGER ITSELF IS CONNECTED TO (2026-12-23, a friend's GS-232A did not connect).
        //
        // PATIENT AT FIRST: opening the port restarts many home-made controllers (an Arduino), and they are
        // silent for some seconds. Giving up at once and opening the port again would restart them forever.
        //
        // ONLY AZIMUTH: Hamlib asks every GS-232 for azimuth AND elevation ("C2") and refuses an answer with
        // azimuth alone - its "azimuth" models too (tried with Hamlib 4.7.2, 2026-12-23). So when that does
        // not work, the azimuth alone is asked ("C"), through the same rotctld. Both only read.
        private static bool _known;                 // this connection has given a direction
        private static bool _asksC;                 // ...and it was the answer to "C"

        private static double AskOwn(TcpClient link, Setup s)
        {
            for (int round = 1; ; round++)
            {
                try
                {
                    double azimuth;
                    if (_asksC) return AskAzimuthOnly(link);
                    try { azimuth = AskDirection(link); }
                    catch (NoDirection) when (SpeaksGs232(s.Model))
                    {
                        azimuth = AskAzimuthOnly(link);
                        _asksC = true;
                    }
                    // "GS-232 Generic" makes 0 of an answer with azimuth alone: 0 is checked once.
                    if (s.Model == 602 && azimuth == 0 && !_known && !_asksC)
                        try { azimuth = AskAzimuthOnly(link); _asksC = true; } catch (NoDirection) { }
                    if (!_known)
                    {
                        _known = true;
                        Log.Warn("ROTATOR: it works, first direction " + azimuth.ToString("0.#", CultureInfo.InvariantCulture)
                            + (_asksC ? ", asked for azimuth only (C)" : ""));
                        LogTalk();
                    }
                    return azimuth;
                }
                catch (NoDirection) when (!_known && round < 3)
                {
                    if (_stop.WaitOne(1000)) throw;
                }
            }
        }

        // The GS-232 family in Hamlib's list, without its elevation-only ones.
        private static bool SpeaksGs232(int model)
        {
            return model == 601 || model == 602 || model == 603 || model == 606 || model == 609 || model == 611;
        }

        // "w C": Hamlib sends C and gives back whatever comes, with line ends of its own or none.
        private static string SendRaw(TcpClient link, string command, int longest)
        {
            var s = link.GetStream();
            var bytes = Encoding.ASCII.GetBytes("w " + command + "\n");
            s.Write(bytes, 0, bytes.Length);
            var got = new StringBuilder();
            var clock = Stopwatch.StartNew();
            long last = 0;
            while (clock.ElapsedMilliseconds < longest && (got.Length == 0 || clock.ElapsedMilliseconds - last < 300))
            {
                if (!s.DataAvailable) { if (_stop.WaitOne(20)) break; continue; }
                int b = s.ReadByte();
                if (b < 0) throw new IOException("Hamlib closed the connection.");
                if (got.Length < 200) got.Append((char)b);
                last = clock.ElapsedMilliseconds;
            }
            return got.ToString();
        }

        private static double AskAzimuthOnly(TcpClient link)
        {
            string got = SendRaw(link, "C", 4000);
            double azimuth;
            if (!TryAzimuthOnly(got, out azimuth))
                throw new NoDirection("asked for azimuth only (C), answered \"" + got.Trim() + "\"");
            return azimuth;
        }

        // "+0123" (GS-232A) or "AZ=123" (GS-232B). Nothing else is taken for a direction.
        internal static bool TryAzimuthOnly(string answer, out double azimuth)
        {
            azimuth = 0;
            var m = Regex.Match(answer ?? "", @"(?:^|[\r\n])\s*(?:\+0|AZ=)(\d{3})(?!\d)");
            if (!m.Success) return false;
            int degrees = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (degrees > 450) return false;
            azimuth = degrees % 360;
            return true;
        }

        // The rotator is there or not, but it gave no direction.
        private sealed class NoDirection : IOException { public NoDirection(string text) : base(text) { } }

        // ------------------------------------------------------------------ for the log
        //
        // WHAT WAS SAID ON THE CABLE (his request, 2026-12-23): Hamlib tells every byte it sends and gets.
        // The last lines are kept, and written to holylogger.log when it first works and when it fails - not
        // for ever: a rotator that is switched off fails every few seconds.
        private static readonly Queue<string> Talk = new Queue<string>();
        private const int TalkLines = 70;
        private const int TalksPerRun = 25;
        private static int _talks;
        private static int _talkFails;              // failures written since the last new setup or test

        private static void Hear(object sender, DataReceivedEventArgs e)
        {
            string line = e.Data == null ? "" : e.Data.TrimEnd();
            if (line.Length == 0 || line.StartsWith("rot_register") || line.StartsWith("Report bugs")) return;
            lock (Talk)
            {
                Talk.Enqueue(line.Length > 200 ? line.Substring(0, 200) : line);
                if (Talk.Count > TalkLines) Talk.Dequeue();
            }
        }

        private static void LogTalk()
        {
            if (_talks >= TalksPerRun) return;
            Thread.Sleep(150);                      // its last lines are still on their way
            string all;
            lock (Talk) { all = string.Join(Environment.NewLine + "      ", Talk); Talk.Clear(); }
            if (all.Length == 0) return;
            _talks++;
            Log.Warn("ROTATOR: Hamlib says:" + Environment.NewLine + "      " + all + Environment.NewLine + "     ");
        }

        private static void LogSetup(Setup s)
        {
            try
            {
                if (s == null)
                {
                    var st = Properties.Settings.Default;
                    Log.Warn("ROTATOR: not all is chosen: rotator " + st.RotatorModel + ", port \"" + st.RotatorPort + "\", ticked: " + st.RotatorEnabled);
                    return;
                }
                if (!s.Own) { Log.Warn("ROTATOR: connecting to another program's Hamlib at " + s.Address + ":" + s.Port); return; }
                var names = OptionsUserControls.GeneralSettingsControl.FriendlyPortNames();
                var ports = new List<string>();
                foreach (string p in System.IO.Ports.SerialPort.GetPortNames())
                {
                    string name;
                    ports.Add(p + (names.TryGetValue(p, out name) ? " " + name : ""));
                }
                Log.Warn("ROTATOR: connecting, Hamlib model " + s.Model + ", port " + s.Device + ", speed " + s.Speed
                    + ". Ports on this computer: " + (ports.Count == 0 ? "none" : string.Join(", ", ports)));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // A failure whose words are for the operator.
        private sealed class TroubleException : IOException { public TroubleException(string text) : base(text) { } }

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

        // Hamlib's number 1 is its own pretend rotator; here it stands for ours - see VirtualRotator.
        public const int VirtualModel = 1;
        private static VirtualRotator _virtual;

        // Null when there is no rotator, or not everything is filled in yet.
        private static Setup ReadSetup()
        {
            var st = Properties.Settings.Default;
            if (!st.RotatorEnabled) return null;
            if (!st.RotatorStartsHamlib)
                return string.IsNullOrWhiteSpace(st.RotatorHamlibAddress) ? null
                    : new Setup { Address = st.RotatorHamlibAddress.Trim(), Port = st.RotatorHamlibPort };
            if (st.RotatorModel == VirtualModel) return new Setup { Own = true, Model = VirtualModel };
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
                int wait = AskSeconds * 1000;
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
                        _talkFails = 0;
                        LogSetup(now);
                        if (now == null) Publish(null, "Choose your rotator and its port first.", true);
                        else { link = Connect(now, ref hamlib); Round(link, now); }
                    }
                    else if (wantKey != nowKey)
                    {
                        Drop(ref link, ref hamlib);
                        Publish(null, want == null ? "" : "Connecting to the rotator...");
                        misses = 0;
                        now = null;
                        _turn = new RotatorTurn(Limit);
                        _stopAsked = false;
                        // TAKEN ONLY WHEN IT HAS STOPPED CHANGING: the Options page saves at every
                        // choice, and passing over a wrong COM port in the list must not open it -
                        // it may be the radio's.
                        if (waiting != wantKey) { waiting = wantKey; wait = 3000; }
                        else { now = want; wait = 0; if (now != null) { _talkFails = 0; LogSetup(now); } }
                    }
                    else
                    {
                        waiting = null;
                        if (now != null)
                        {
                            if (link == null) link = Connect(now, ref hamlib);
                            Round(link, now);
                            misses = 0;
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (++misses == 1 || testing) Log.Warn("ROTATOR: " + (testing ? "test failed: " : "") + ex.GetType().Name + ": " + ex.Message);
                    if (_talkFails < 3) { _talkFails++; LogTalk(); }
                    Drop(ref link, ref hamlib);
                    // One lost answer is not a lost rotator: the line stays for a few tries.
                    if (testing || misses >= MissesAllowed || _azimuth == null)
                        Publish(null, ex is TroubleException ? ex.Message : now != null && !now.Own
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
            _turn.Cancel();
            lock (Gate) { _goal = null; _order = null; }
            _movedTo = double.NaN;
            if (_turning) { _turning = false; Tell(); }
            _known = _asksC = false;
            if (link != null) { try { link.Close(); } catch (Exception swallowed) { Log.Swallow(swallowed); } link = null; }
            if (hamlib != null)
            {
                try { if (!hamlib.HasExited) { hamlib.Kill(); hamlib.WaitForExit(1000); } } catch (Exception swallowed) { Log.Swallow(swallowed); }
                _ourHamlib = 0;
                hamlib.Dispose();
                hamlib = null;
            }
            if (_virtual != null) { _virtual.Dispose(); _virtual = null; }
        }

        // ------------------------------------------------------------------ Hamlib

        private static TcpClient Connect(Setup s, ref Process hamlib)
        {
            if (!s.Own) return Open(s.Address, s.Port, 3000);

            // A free port, not Hamlib's usual 4533: another program's rotctld may sit there.
            var free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            int port = ((IPEndPoint)free.LocalEndpoint).Port;
            free.Stop();

            string folder = OptionsUserControls.RotatorSettingsControl.HamlibFolder;
            int model = s.Model;
            string device = s.Device;
            if (model == VirtualModel)
            {
                _virtual = new VirtualRotator();
                model = 603;                        // Hamlib's number for the GS-232B
                device = "127.0.0.1:" + _virtual.Port;
            }
            string args = "-m " + model + " -r \"" + device + "\"" + (s.Speed > 0 ? " -s " + s.Speed : "")
                        + " -T 127.0.0.1 -t " + port + " -vvvvv";      // 127.0.0.1: rotctld has no password
            lock (Talk) Talk.Clear();
            try
            {
                hamlib = Process.Start(new ProcessStartInfo(Path.Combine(folder, "rotctld.exe"), args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = folder,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                });
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Log.Warn("ROTATOR: rotctld.exe did not start: " + ex.Message);
                throw new TroubleException("The part of HolyLogger that talks to the rotator could not start. Most likely an antivirus program blocks it, or HolyLogger must be installed again.");
            }
            _ourHamlib = hamlib.Id;
            KeepWithUs(hamlib);
            hamlib.OutputDataReceived += Hear;      // always read: a full pipe would stop Hamlib
            hamlib.ErrorDataReceived += Hear;
            hamlib.BeginOutputReadLine();
            hamlib.BeginErrorReadLine();

            // It listens a moment after it starts, or ends at once when the rotator's port cannot be opened.
            for (int i = 0; ; i++)
            {
                if (_stop.WaitOne(250)) throw new OperationCanceledException("closing");
                if (hamlib.HasExited) throw WhyNotOpen(device);
                try { return Open("127.0.0.1", port, 1000); }
                catch (Exception) when (i < 20) { }
            }
        }

        // WHY THE ROTATOR'S PORT DID NOT OPEN. Hamlib only ends; Windows is asked for the reason: no such
        // port, or taken by another program. A free port means it was the rotator that kept silent.
        private static Exception WhyNotOpen(string device)
        {
            if (!device.StartsWith("COM", StringComparison.OrdinalIgnoreCase))
                return new TroubleException(device + " could not be reached. Most likely the address is wrong, or nothing runs there.");
            if (Array.FindIndex(System.IO.Ports.SerialPort.GetPortNames(), p => string.Equals(p, device, StringComparison.OrdinalIgnoreCase)) < 0)
                return new TroubleException("There is no " + device + " on this computer now. Most likely the cable is not connected, or it is another port.");
            try { using (var port = new System.IO.Ports.SerialPort(device)) port.Open(); }
            catch (UnauthorizedAccessException) { return new TroubleException(device + " is used by another program. Most likely it is not the rotator's port, or the other program must be closed."); }
            catch (IOException ex)
            {
                // The friend's COM11, 2026-12-23: "A device attached to the system is not functioning", 160 times -
                // and he was told that the control box is off, so he tried one rotator after another.
                Log.Warn("ROTATOR: Windows cannot open " + device + ": " + ex.Message);
                string name;
                OptionsUserControls.GeneralSettingsControl.FriendlyPortNames().TryGetValue(device, out name);
                return new TroubleException(CannotOpen(device, name));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return new IOException("Hamlib could not open the rotator on " + device + ".");
        }

        // THE CH340 CABLE (2026-12-24): his friend's opened only after he went back to an old driver. Arduino users write
        // the same: newer CH340 drivers do not work with many cables, and driver 3.5 of 2019 does.
        internal static string CannotOpen(string device, string cable)
        {
            if (cable != null && cable.IndexOf("CH34", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Windows cannot open " + device + ". Most likely the driver of this USB cable (CH340) is too new for it. "
                    + "Open the Windows Device Manager, Ports, right-click the cable, Properties, Driver, and press Roll Back Driver. "
                    + "If that button is gray, install the older CH340 driver, version 3.5. Then unplug the cable, plug it in again and test again.";
            return "Windows cannot open " + device + ". Most likely the USB cable or its driver has a problem. "
                + "Unplug the USB cable, plug it in again and test again. If it does not help, restart the computer.";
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
            if (!TryAzimuth(first, out azimuth)) throw new NoDirection("Hamlib answered \"" + first + "\".");
            double up;
            _elevation = double.TryParse(ReadLine(s), NumberStyles.Float, CultureInfo.InvariantCulture, out up) && up > 0 && up <= 180 ? up : 0;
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

        internal static void KeepWithUs(Process p)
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
