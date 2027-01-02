using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace HolyLogger
{
    // THE LINK TO THE RADIO THROUGH HAMLIB (his request, 2026-12-26).
    //
    // rigctld (Hamlib's own program, in HolyLogger's Hamlib folder) holds the COM port. HolyLogger talks to it over TCP on
    // this computer, and so can any other program: that is how several programs share one radio. It ends with HolyLogger.
    //
    // THE REST OF THE PROGRAM DOES NOT KNOW IT. It knows OmniRig's two objects, the engine and the rig, and the two classes
    // at the end of this file are those objects with Hamlib behind them. EVERYTHING THE PROGRAM SENDS AND HEARS GOES THROUGH
    // (his decision, 2026-12-26): frequency, mode, split, transmit - and SendCustomCommand, by which CW, voice messages,
    // contest commands, Radio Setup, the S meter and all the others speak the radio's own language.
    internal sealed class HamlibLink : IDisposable
    {
        const int AnswerMs = 20000;                 // Hamlib tries a silent radio again by itself; a Yaesu takes 14 s
        const int SilentMs = 4000;                  // no good answer for so long: the radio is not there
        const int RetryMs = 4000;
        const int MissesAllowed = 3;

        readonly HamlibRadioSetup _setup;
        readonly int _wantedPort;
        readonly ManualResetEvent _stop = new ManualResetEvent(false);
        readonly AutoResetEvent _wake = new AutoResetEvent(false);
        readonly Thread _thread;
        readonly Timer _watch;
        readonly Stopwatch _clock = Stopwatch.StartNew();

        long _freq, _lastGood = -1;
        volatile string _mode;
        volatile int _tx = -1;                      // 1 transmits, 0 receives, -1 not known
        volatile string _trouble;
        volatile int _sharedPort;
        volatile bool _icom, _echo, _wasOnline;
        volatile bool _canSplit, _other25;          // _other25: an Icom with command 25, the frequency of the other VFO
        volatile int _split = -1;                   // 1 on, 0 off, -1 not known
        volatile HamlibModelInfo _info;
        long _freqB;

        /// <summary>true: the radio came or went; false: something of it changed. On a background thread.</summary>
        public event Action<bool> Changed;

        public HamlibRadioSetup Setup { get { return _setup; } }
        public long Frequency { get { return Interlocked.Read(ref _freq); } }
        public string ModeName { get { return _mode; } }
        public int Tx { get { return _tx; } }
        public bool Icom { get { return _icom; } }
        /// <summary>This Icom sends every command back before it answers.</summary>
        public bool Echo { get { return _echo; } }
        volatile string _realName;
        /// <summary>As HolyLogger's own lists name it.</summary>
        public string RadioName { get { return _realName ?? Hamlib.RadioName(_setup.Name); } }
        public int Split { get { return _split; } }
        /// <summary>The other VFO, where the radio transmits while split is on. 0: not known.</summary>
        public long FrequencyB { get { return Interlocked.Read(ref _freqB); } }
        public bool CanSplit { get { return _canSplit; } }
        public bool CanTransmit { get { var i = _info; return i != null && i.CanTransmit; } }
        public bool CanCopyVfo { get { var i = _info; return _canSplit && i != null && i.CanCopyVfo; } }

        /// <summary>A command in the radio's own language, and what came back. On the background thread.</summary>
        public event Action<byte[], byte[]> Replied;
        public int SharedPort { get { return _sharedPort; } }
        /// <summary>Why there is no radio, in plain words; null while nothing is wrong or it is still trying.</summary>
        public string Trouble { get { return _trouble; } }

        // THE FIRST TRIES CAN FAIL AND THE NEXT ONE WORK (his log, 2027-01-02): Smart Knob had OmniRig running, which held the
        // port, and Hamlib got it after 4 to 61 seconds. Until the limit the page says that it is connecting, not what is wrong.
        internal const int ConnectingMs = 30000;
        volatile bool _everGood;
        /// <summary>The radio has not answered yet since this link was made, and the time for it is not over.</summary>
        public bool Connecting { get { return IsConnecting(_everGood, _clock.ElapsedMilliseconds); } }
        internal static bool IsConnecting(bool everGood, long ms) { return !everGood && ms < ConnectingMs; }
        /// <summary>It never answered: Find my radio may help. A radio that was there and went is most likely switched off.</summary>
        public bool NeverAnswered { get { return !_everGood; } }

        public bool Online
        {
            get { long at = Interlocked.Read(ref _lastGood); return at >= 0 && _clock.ElapsedMilliseconds - at < SilentMs + _setup.AskMs; }
        }

        public HamlibLink(HamlibRadioSetup setup, int port = Hamlib.UsualPort)
        {
            _setup = setup.Copy(); _wantedPort = port;
            _thread = new Thread(Run) { IsBackground = true, Name = "Hamlib radio" };
            _watch = new Timer(o => TellIfCameOrWent(), null, 500, 500);
        }

        public void Start() { _thread.Start(); }

        // ── orders ──

        enum What { Frequency, FrequencyB, Mode, Transmit, Split, CopyVfo, Raw }
        sealed class Order { public What What; public long Hz; public string[] Mode; public bool On; public byte[] Raw; public int Length; public byte? End; }
        readonly List<Order> _orders = new List<Order>();

        // All of them return at once, and go to the radio in the order they were given.
        public void SetFrequency(long hz) { Give(new Order { What = What.Frequency, Hz = hz }); }
        public void SetFrequencyB(long hz) { Give(new Order { What = What.FrequencyB, Hz = hz }); }
        public void SetMode(string[] words) { Give(new Order { What = What.Mode, Mode = words }); }
        public void SetTransmit(bool on)
        {
            if (on) { Give(new Order { What = What.Transmit, On = true }); return; }
            // RECEIVE IS NEVER THROWN AWAY (2026-12-26). As every order it was dropped while the radio did not answer, and
            // nothing said it again: a radio that went quiet while it transmitted was left transmitting.
            _mustReceive = true;
            lock (_orders)
            {
                _orders.RemoveAll(o => o.What == What.Transmit);
                _orders.Add(new Order { What = What.Transmit, On = false });
            }
            _wake.Set();
        }

        /// <summary>Back to receive, and waits for it. From any thread; the window is not needed.</summary>
        public void ReceiveNow(int ms)
        {
            SetTransmit(false);
            long until = _clock.ElapsedMilliseconds + ms;
            while (_mustReceive && _clock.ElapsedMilliseconds < until) Thread.Sleep(20);
        }
        public void SetSplit(bool on) { Give(new Order { What = What.Split, On = on }); }
        public void CopyVfo() { Give(new Order { What = What.CopyVfo }); }

        /// <summary>Bytes for the radio as they are. The answer (Replied) is length bytes, or ends with end; 0 and null: none is waited for.</summary>
        public void Send(byte[] raw, int length, byte? end)
        {
            if (raw == null || raw.Length == 0 || raw.Length > LongestRaw) throw new ArgumentException("A command of " + (raw == null ? 0 : raw.Length) + " bytes.");
            if (!Online) throw new InvalidOperationException("The radio is not there.");
            Give(new Order { What = What.Raw, Raw = (byte[])raw.Clone(), Length = length, End = end });
        }

        const int LongestRaw = 100;                 // Hamlib reads 511 characters, and a byte is five of them

        void Give(Order order)
        {
            if (!Online) return;                    // an old order must not move the radio when it comes back
            lock (_orders)
            {
                // Turning the wheel gives many: only the last one is sent.
                if (order.What == What.Frequency || order.What == What.FrequencyB || order.What == What.Mode) _orders.RemoveAll(o => o.What == order.What);
                _orders.Add(order);
            }
            _wake.Set();
        }

        // ── the thread ──

        void Run()
        {
            Process hamlib = null;
            TcpClient link = null;
            int misses = 0;
            bool asksTx = true, asksSplit = true, told = false;
            long nextLook = 0;
            while (!_stop.WaitOne(0))
            {
                int wait;
                try
                {
                    if (link == null)
                    {
                        link = Connect(ref hamlib);
                        misses = 0; asksTx = asksSplit = true; nextLook = 0;
                    }
                    // Questions in the radio's own language come five a second (the S meter): the radio is not asked
                    // everything again after each of them.
                    if (SendOrders(link)) nextLook = 0;
                    if (_mustReceive) Transmit(link, false);     // not taken before, or the radio was away
                    long left = nextLook - _clock.ElapsedMilliseconds;
                    if (left > 0) { WaitHandle.WaitAny(new WaitHandle[] { _stop, _wake }, (int)left); continue; }
                    nextLook = _clock.ElapsedMilliseconds + _setup.AskMs;

                    var f = Ask(link, "f");
                    long hz = 0;
                    if (f.Code == 0) hz = Hamlib.FrequencyIn(f.Value("Frequency"));
                    if (hz <= 0) throw new NoAnswer("no frequency, Hamlib says " + f.Code);
                    SendOrders(link);               // stopping CW must not wait for the rest of the questions
                    var m = Ask(link, "m");
                    // A radio that cannot tell whether it transmits is asked once.
                    int tx = -1;
                    if (asksTx)
                    {
                        SendOrders(link);
                        var t = Ask(link, "t");
                        int ptt;
                        if (t.Code == 0 && int.TryParse(t.Value("PTT"), out ptt)) tx = ptt > 0 ? 1 : 0;
                        else if (t.Code != 0) asksTx = false;
                    }
                    int split = -1; long other = 0;
                    if (_canSplit && asksSplit)
                    {
                        SendOrders(link);
                        asksSplit = AskSplit(link, out split, out other);
                        if (!asksSplit && _setup.IsAnotherProgram) _canSplit = false;
                    }
                    misses = 0;
                    _trouble = null;
                    if (!told) Log.Warn("HAMLIB: " + _setup.Name + " answers on " + _setup.Port + ", " + hz + " Hz, mode " + m.Value("Mode"));
                    told = true;
                    Take(hz, m.Code == 0 ? m.Value("Mode") : _mode, tx, split, other);
                    // An order may have come after the last question.
                    wait = (int)Math.Max(1, nextLook - _clock.ElapsedMilliseconds);
                }
                catch (Exception ex)
                {
                    if (_stop.WaitOne(0)) break;
                    misses++;
                    wait = _setup.AskMs; nextLook = 0;
                    bool gone = !(ex is NoAnswer) || misses >= MissesAllowed;
                    if (gone)
                    {
                        string why = ex is TroubleException ? ex.Message : _setup.SilentText;
                        if (why != _trouble) Log.Warn("HAMLIB: " + _setup.Name + " on " + _setup.Port + ": " + ex.Message);
                        _trouble = why;
                        told = false;
                        Drop(ref link, ref hamlib);
                        lock (_orders) _orders.Clear();
                        wait = RetryMs;
                    }
                }
                WaitHandle.WaitAny(new WaitHandle[] { _stop, _wake }, wait);
            }
            // What was given just before the end still goes out, "back to receive" above all.
            if (link != null)
                try { link.ReceiveTimeout = 1000; SendOrders(link, 3000); if (_keyed || _mustReceive) Transmit(link, false); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            Drop(ref link, ref hamlib);
        }

        volatile bool _keyed;                                // we switched the radio to transmit
        bool _refusalTold;
        volatile bool _mustReceive;                          // it is to receive, and has not said yet that it does

        // A contest's commands, or a whole Setup Profile: a Yaesu takes seconds for them. Between them the radio is looked at
        // all the same, or it would seem to be gone.
        const int OrdersMs = 1000;

        /// <summary>True: look at the radio now. Something was set that shows there, or it is time and more orders wait.</summary>
        bool SendOrders(TcpClient link, int most = OrdersMs)
        {
            bool set = false;
            long until = _clock.ElapsedMilliseconds + most;
            while (true)
            {
                Order order;
                lock (_orders)
                {
                    if (_orders.Count == 0) return set;
                    if (_clock.ElapsedMilliseconds > until) return true;
                    order = _orders[0];
                    _orders.RemoveAt(0);
                }
                set |= order.What != What.Raw;
                switch (order.What)
                {
                    case What.Raw: SendRaw(link, order); break;
                    case What.Frequency: Tell(Ask(link, "F " + Text(order.Hz)).Code, order.Hz + " Hz"); break;
                    case What.FrequencyB:
                        if (Tell(_other25 ? Tell25(link, "25 01 " + Bcd(order.Hz)) : Ask(link, "I " + Text(order.Hz)).Code, order.Hz + " Hz on the other VFO"))
                            Interlocked.Exchange(ref _freqB, order.Hz);
                        break;
                    case What.Split:
                        if (Tell(_other25 ? Tell25(link, order.On ? "0F 01" : "0F 00") : Ask(link, order.On ? "S 1 VFOB" : "S 0 VFOA").Code, "split " + (order.On ? "on" : "off")))
                            _split = order.On ? 1 : 0;
                        break;
                    case What.CopyVfo: Tell(_other25 ? Tell25(link, MainAndSub ? "07 B1" : "07 A0") : Ask(link, "G CPY").Code, "A=B"); break;
                    case What.Transmit: Transmit(link, order.On); break;
                    case What.Mode:
                        // -1: the width of the radio's filter stays as it is.
                        bool taken = false;
                        foreach (string word in order.Mode)
                            if (Ask(link, "M " + word + " -1").Code == 0) { taken = true; break; }
                        Tell(taken ? 0 : -9, "the mode " + string.Join(" / ", order.Mode));
                        break;
                }
            }
        }

        static string Text(long n) { return n.ToString(CultureInfo.InvariantCulture); }

        static bool Tell(int code, string what)
        {
            if (code != 0) Log.Warn("HAMLIB: the radio did not take " + what + " (" + code + ")");
            return code == 0;
        }

        // A radio left transmitting is the worst that can happen, so "receive" is said again when it was not taken.
        void Transmit(TcpClient link, bool on)
        {
            // Said before the radio is asked: when it does not answer, the question ends in an exception.
            _mustReceive = !on;
            if (on) _keyed = true;
            int code = -1;
            for (int i = 0; i < (on ? 1 : 3) && code != 0; i++) code = Ask(link, on ? "T 1" : "T 0").Code;
            // A radio that refuses "receive" is told again at every look at it, and the log hears of it once.
            if (!on && code != 0) { if (!_refusalTold) Tell(code, "receive"); _refusalTold = true; return; }
            _refusalTold = false;
            if (Tell(code, on ? "transmit" : "receive")) { if (!on) _keyed = _mustReceive = false; _tx = on ? 1 : 0; }
        }

        // ── the radio's own language ──
        //
        // Hamlib's W sends bytes and gives back what the radio said: until a byte ("\0xfd", ";") or a number of bytes. It clears
        // what was left on the line first. When the answer does not come it says so without closing the radio, which send_raw
        // does - so send_raw is used only where no answer is waited for, and for the old Yaesus' single byte.
        //
        // An Icom answers every command, so its answer is always waited for (CI-V is one wire: see TrySendOmniRigCustomCommand).
        // One that echoes sends the command itself back first, and there the length tells where the answer ends.

        static bool IsCiv(byte[] raw) { return raw.Length >= 6 && raw[0] == 0xFE && raw[1] == 0xFE && raw[raw.Length - 1] == 0xFD; }

        void SendRaw(TcpClient link, Order order)
        {
            var reply = Exchange(link, order.Raw, order.Length, order.End);
            if (reply == null) return;
            try { var r = Replied; if (r != null) r(order.Raw, reply); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        /// <summary>What came back, or null.</summary>
        byte[] Exchange(TcpClient link, byte[] raw, int length, byte? end)
        {
            bool civ = IsCiv(raw);
            if (!civ && length <= 0 && end == null)
            {
                Ask(link, "\\send_raw 0 " + Hex(raw, "0x", ";"));
                return null;
            }
            // A number of bytes, any bytes (an old Yaesu's S meter): W writes them as letters and stops at a zero; this does not.
            if (!civ && length > 0)
            {
                var told = System.Text.RegularExpressions.Regex.Matches(Ask(link, "\\send_raw " + length + " " + Hex(raw, "0x", ";")).Value("Send raw answer"), "0x([0-9A-Fa-f]{2})");
                var plain = new byte[told.Count];
                for (int i = 0; i < plain.Length; i++) plain[i] = Convert.ToByte(told[i].Groups[1].Value, 16);
                return plain.Length > 0 ? plain : null;
            }
            string until = civ && !_echo ? "\\0xfd"
                         : civ && length <= 0 && end == null ? Text(raw.Length + 6)
                         : length > 0 ? Text(length)
                         : end == (byte)';' ? ";" : "\\0x" + end.Value.ToString("x2");
            string command = "W " + Hex(raw, "\\0x", "") + " " + until;
            // The radio may say something by itself just then ("CI-V Transceive": his hand is on the dial). That is no answer.
            for (int i = 0; i < 3; i++)
            {
                var reply = Bytes(Ask(link, command).Value("Reply"));
                if (reply == null || reply.Length == 0) return null;
                if (!civ || reply.Length < 4 || reply[2] != 0x00) return reply;
                if (length > 6 || (length <= 0 && end != null)) continue;   // a question: asked again
                return null;                                            // an order: it was sent, and is not sent twice
            }
            return null;
        }

        static string Hex(byte[] raw, string before, string between)
        {
            var s = new StringBuilder();
            foreach (byte b in raw) { if (s.Length > 0) s.Append(between); s.Append(before).Append(b.ToString("x2")); }
            return s.ToString();
        }

        /// <summary>"\0xFE\0xFE 8" or "KS020;", as Hamlib writes what the radio said.</summary>
        internal static byte[] Bytes(string reply)
        {
            if (string.IsNullOrEmpty(reply)) return null;
            if (!reply.StartsWith("\\0x", StringComparison.Ordinal)) return Encoding.ASCII.GetBytes(reply.TrimEnd('\0'));
            var bytes = new List<byte>();
            byte b;
            for (int i = 0; i + 4 < reply.Length && reply[i] == '\\'; i += 5)
                if (byte.TryParse(reply.Substring(i + 3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b)) bytes.Add(b); else return null;
            return bytes.ToArray();
        }

        // ── split on an Icom ──
        //
        // In the radio's own language, the very commands OmniRig sends: Hamlib's own split changes Main and Sub over on an
        // IC-7610, and moves the VFO on the radios without command 25. Those have no split here, as with OmniRig.

        // Main and Sub, not A and B: from OmniRig's files of these radios. (IC-756 all, 7800, 7600, 7850, 7610, 7760.)
        bool MainAndSub { get { return Array.IndexOf(new[] { 3026, 3027, 3047, 3057, 3056, 3063, 3075, 3078, 3092 }, _setup.Model) >= 0; } }

        byte _civ;                                  // the radio's address

        /// <summary>The data of the radio's answer without the command, or null: none, or it refused.</summary>
        byte[] Ask25(TcpClient link, string command, int data)
        {
            var c = Frame(command);
            var a = Exchange(link, c, c.Length + data + (_echo ? c.Length : 0), 0xFD);
            if (a == null) return null;
            int at = _echo ? c.Length : 0, body = c.Length - 5;
            if (a.Length != at + c.Length + data || a[at + 2] != 0xE0) return null;
            for (int i = 0; i < body; i++) if (a[at + 4 + i] != c[4 + i]) return null;
            var d = new byte[data];
            Array.Copy(a, at + 4 + body, d, 0, data);
            return d;
        }

        /// <summary>0: the radio said OK.</summary>
        int Tell25(TcpClient link, string command)
        {
            var c = Frame(command);
            var a = Exchange(link, c, 0, null);
            return a != null && a.Length >= 6 && a[a.Length - 2] == 0xFB ? 0 : -9;
        }

        byte[] Frame(string command)
        {
            var c = new List<byte> { 0xFE, 0xFE, _civ, 0xE0 };
            foreach (string two in command.Split(' ')) c.Add(Convert.ToByte(two, 16));
            c.Add(0xFD);
            return c.ToArray();
        }

        /// <summary>14034000: "00 40 03 14 00".</summary>
        internal static string Bcd(long hz)
        {
            string s = hz.ToString("0000000000", CultureInfo.InvariantCulture);
            return s.Substring(8, 2) + " " + s.Substring(6, 2) + " " + s.Substring(4, 2) + " " + s.Substring(2, 2) + " " + s.Substring(0, 2);
        }

        internal static long FromBcd(byte[] five)
        {
            long hz = 0;
            for (int i = 4; i >= 0; i--) hz = hz * 100 + (five[i] >> 4) * 10 + (five[i] & 15);
            return hz;
        }

        /// <summary>False: this radio cannot tell, and is not asked again.</summary>
        bool AskSplit(TcpClient link, out int split, out long other)
        {
            split = -1; other = 0;
            if (_other25)
            {
                var d = Ask25(link, "0F", 1);
                if (d == null) return true;                 // a lost answer: asked again the next time
                split = d[0] == 1 ? 1 : 0;                  // 10 to 12 are the repeater shifts
                if (split == 1) { var b = Ask25(link, "25 01", 5); if (b != null) other = FromBcd(b); }
                return true;
            }
            var s = Ask(link, "s");
            if (s.Code != 0) return false;
            split = s.Value("Split") == "1" ? 1 : 0;
            if (split == 1) { var i = Ask(link, "i"); if (i.Code == 0) other = Hamlib.FrequencyIn(i.Value("TX Frequency")); }
            return true;
        }

        // What this radio can do, asked once after Hamlib has opened it.
        void GetToKnow(TcpClient link)
        {
            _echo = _other25 = false; _split = -1; Interlocked.Exchange(ref _freqB, 0);
            _canSplit = _info != null && _info.CanSplit;
            _realName = null;
            // Hamlib has one FT-991 for both; the menus of the FT-991A are its own. The radio says which it is.
            if (_setup.Model == 1035 && Encoding.ASCII.GetString(Exchange(link, Encoding.ASCII.GetBytes("ID;"), 0, (byte)';') ?? new byte[0]) == "ID0670;") _realName = "FT-991A";
            string address = _setup.CivAddress.Length > 0 ? _setup.CivAddress : _info != null ? _info.CivAddress : "";
            if (!_icom || !byte.TryParse(address, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _civ)) return;
            var first = Exchange(link, Frame("25 01"), 0, 0xFD);
            if (first == null) first = Exchange(link, Frame("25 01"), 0, 0xFD);
            _echo = first != null && first.Length > 3 && first[2] == _civ;
            _canSplit = _other25 = Ask25(link, "25 01", 5) != null;
            Log.Warn("HAMLIB: " + _setup.Name + (_echo ? " echoes" : " does not echo") + ", split " + (_canSplit ? "yes" : "no"));
        }

        void Take(long hz, string mode, int tx, int split, long other)
        {
            if (other > 0) Interlocked.Exchange(ref _freqB, other);
            bool different = hz != Frequency || mode != _mode || tx != _tx || split != _split || (split == 1 && other != _toldB);
            _split = split; _toldB = other;
            Interlocked.Exchange(ref _freq, hz);
            _mode = mode;
            _tx = tx;
            Interlocked.Exchange(ref _lastGood, _clock.ElapsedMilliseconds);
            _everGood = true;
            TellIfCameOrWent();
            if (different) Tell(false);
        }

        long _toldB;

        readonly object _tellGate = new object();
        void TellIfCameOrWent()
        {
            if (_stop.WaitOne(0)) return;
            lock (_tellGate)
            {
                bool online = Online;
                if (online == _wasOnline) return;
                _wasOnline = online;
            }
            Tell(true);
        }

        void Tell(bool cameOrWent)
        {
            try { var c = Changed; if (c != null) c(cameOrWent); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        void Drop(ref TcpClient link, ref Process hamlib)
        {
            Interlocked.Exchange(ref _lastGood, -1);
            TellIfCameOrWent();
            _sharedPort = 0;
            if (_keyed) _mustReceive = true;        // it was transmitting: receive is the first thing it hears when it is back
            _keyed = false;
            if (link != null) { try { link.Close(); } catch (Exception swallowed) { Log.Swallow(swallowed); } link = null; }
            if (hamlib == null) return;
            // Its COM port is free only when it has ended.
            try { if (!hamlib.HasExited) { hamlib.Kill(); hamlib.WaitForExit(2000); } }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            hamlib.Dispose();
            hamlib = null;
        }

        /// <summary>Returns when the COM port is free again.</summary>
        public void Dispose()
        {
            if (_stop.WaitOne(0)) return;
            _stop.Set();
            _watch.Dispose();
            if (!_thread.IsAlive || _thread.Join(_keyed || _mustReceive ? 3500 : 1500)) return;     // longer when it must first switch the radio to receive
            var c = _open;                          // it waits for an answer that does not come: that ends it
            if (c != null) { try { c.Close(); } catch (Exception swallowed) { Log.Swallow(swallowed); } }
            _thread.Join(3000);
        }

        // ── Hamlib ──

        sealed class NoAnswer : IOException { public NoAnswer(string text) : base(text) { } }
        /// <summary>A failure whose words are for the operator.</summary>
        sealed class TroubleException : IOException { public TroubleException(string text) : base(text) { } }

        volatile TcpClient _open;

        TcpClient Connect(ref Process hamlib)
        {
            var info = _info = Hamlib.Info(_setup.Model);
            _icom = info != null && info.Icom;
            string why = PlaceTrouble(_setup);
            if (why != null) throw new TroubleException(why);
            string args = Hamlib.Arguments(_setup, info);
            if (args == null) throw new TroubleException("Choose your radio and its COM port.");

            // The usual port, so other programs find the radio with nothing to type. Another program's Hamlib may sit there.
            // With another program holding the radio, that place is the other program's: ours would be in its way, or ask itself.
            int port = !_setup.IsAnotherProgram && Free(_wantedPort) ? _wantedPort : AnyFreePort();
            // Only this computer: rigctld has no password. The cache answers the other programs without asking the radio again.
            args += ",cache_timeout=" + Math.Min(500, _setup.AskMs / 2) + " -T 127.0.0.1 -t " + port;
            if (info != null && !info.ComPort) args = args.Replace(",cache_timeout=", " -C cache_timeout=");
            Log.Warn("HAMLIB: rigctld " + args);
            try { hamlib = Process.Start(Hamlib.Program("rigctld.exe", args)); }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Log.Warn("HAMLIB: rigctld.exe did not start: " + ex.Message);
                throw new TroubleException(CannotStart);
            }
            RotatorLink.KeepWithUs(hamlib);
            hamlib.OutputDataReceived += (s, e) => { };     // always read: a full pipe would stop Hamlib
            hamlib.ErrorDataReceived += (s, e) => { };
            hamlib.BeginOutputReadLine();
            hamlib.BeginErrorReadLine();

            for (int i = 0; ; i++)
            {
                if (_stop.WaitOne(150)) throw new OperationCanceledException("closing");
                if (hamlib.HasExited) throw new IOException("Hamlib ended by itself.");
                var c = new TcpClient();
                try
                {
                    c.Connect(IPAddress.Loopback, port);
                    c.NoDelay = true;
                    c.ReceiveTimeout = c.SendTimeout = AnswerMs;
                }
                catch (SocketException) { c.Close(); if (i >= 40) throw; continue; }
                _open = c;
                _sharedPort = port;
                // A silent radio is found by the questions that follow, not here.
                try { GetToKnow(c); }
                catch { c.Close(); throw; }
                return c;
            }
        }

        /// <summary>Why the radio's place cannot be reached, or null.</summary>
        internal static string PlaceTrouble(HamlibRadioSetup setup)
        {
            if (!setup.IsAnotherProgram) return PortTrouble(setup.Port);
            // Hamlib itself needs 14 seconds to find that nobody is there, and does not say it.
            int colon = setup.Port.LastIndexOf(':'), port;
            if (colon < 1 || !int.TryParse(setup.Port.Substring(colon + 1), out port)) return setup.SilentText;
            try
            {
                using (var c = new TcpClient())
                    return c.ConnectAsync(setup.Port.Substring(0, colon), port).Wait(KnockMs) ? null : setup.SilentText;
            }
            catch (AggregateException) { return setup.SilentText; }     // refused; it is asked every few seconds, so the log stays quiet
        }

        const int KnockMs = 4000;

        /// <summary>Why the COM port cannot be opened, or null. Asked of Windows, for Hamlib does not say.</summary>
        internal static string PortTrouble(string port)
        {
            if (!port.StartsWith("COM", StringComparison.OrdinalIgnoreCase)) return null;       // a network address
            if (Array.FindIndex(System.IO.Ports.SerialPort.GetPortNames(), p => string.Equals(p, port, StringComparison.OrdinalIgnoreCase)) < 0)
                return "There is no " + port + " now. Is the radio's cable connected?";
            try { using (var com = new System.IO.Ports.SerialPort(port) { DtrEnable = false, RtsEnable = false }) com.Open(); }
            catch (UnauthorizedAccessException) { return port + (OmniRigStart.Look().Running && OmniRigUses(port) ? UsedByOmniRig : " is used by another program. Close that program."); }
            catch (IOException) { return "Windows cannot open " + port + ". Unplug the radio's USB cable and plug it in again."; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return null;
        }

        internal const string CannotStart = "Hamlib could not start. An antivirus program may block it.";

        /// <summary>What the page says of a radio that is not there, after the limit.</summary>
        internal static string TroubleText(string trouble, HamlibRadioSetup setup, bool neverAnswered)
        {
            if (trouble == null) trouble = setup.SilentText;
            // An address is typed, not found; and no search helps a Hamlib that does not start.
            return neverAnswered && !setup.IsAnotherProgram && trouble != CannotStart ? trouble + " Click Find my radio." : trouble;
        }

        /// <summary>The end of that sentence when it is OmniRig: Find my radio can close it.</summary>
        internal const string UsedByOmniRig = " is used by OmniRig.";

        // OmniRig opens the ports of both its radios.
        static bool OmniRigUses(string port)
        {
            foreach (bool rig2 in new[] { false, true })
            {
                string its; int speed; bool rts;
                OmniRigFile.Place(OmniRigFile.DefaultPath, rig2, out its, out speed, out rts);
                if (string.Equals(its, port, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        static bool Free(int port)
        {
            // Somebody may listen on all addresses: Windows would let us in beside him, and other programs would not know whom they reach.
            foreach (var at in System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
                if (at.Port == port) return false;
            return true;
        }

        static int AnyFreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        internal sealed class Answer
        {
            public int Code;
            public readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public string Value(string key) { string v; return Values.TryGetValue(key, out v) ? v : ""; }
        }

        // "+f" is answered by "get_freq:", "Frequency: 14074000" and, always last, "RPRT 0" (0: done, else what went wrong).
        static Answer Ask(TcpClient link, string command)
        {
            var s = link.GetStream();
            var bytes = Encoding.ASCII.GetBytes("+" + command + "\n");
            s.Write(bytes, 0, bytes.Length);
            var a = new Answer();
            for (int lines = 0; lines < 50; lines++)
                if (TakeLine(a, ReadLine(s))) return a;
            throw new IOException("Hamlib's answer has no end.");
        }

        /// <summary>True at the last line of an answer.</summary>
        internal static bool TakeLine(Answer a, string line)
        {
            // After a W with no answer it stands on the same line: "Reply: RPRT 0".
            if (line.StartsWith("Reply: RPRT ", StringComparison.Ordinal)) line = line.Substring(7);
            if (line.StartsWith("RPRT ", StringComparison.Ordinal))
            {
                if (!int.TryParse(line.Substring(5).Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out a.Code)) a.Code = -1;
                return true;
            }
            int colon = line.IndexOf(':');
            if (colon > 0) a.Values[line.Substring(0, colon).Trim()] = line.Substring(colon + 1).Trim();
            return false;
        }

        static string ReadLine(NetworkStream s)
        {
            var line = new StringBuilder();
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0) throw new IOException("Hamlib closed the connection.");
                if (b == '\n') return line.ToString().Trim();
                if (line.Length > 4000) throw new IOException("Hamlib's answer is too long.");
                line.Append((char)b);
            }
        }
    }

    // ── OMNIRIG'S OBJECTS, WITH HAMLIB BEHIND THEM ──

    // THE RADIO'S FREQUENCY AS A long. OmniRig's own numbers end at 2147 MHz. SDR Console listening to the
    // QO-100 satellite stands on 10489.5 MHz; with Hamlib that came out as "not known", and the main window
    // kept showing the last frequency there was (4Z1ZV, 2026-12-26). Everything that shows, logs or tunes the
    // main frequency goes through here. Split does not: above 2147 MHz it finds no frequency and does nothing.
    internal static class RigHz
    {
        public static long RxHz(this OmniRig.RigX rig)
        {
            var h = rig as HamlibRig;
            return h != null ? h.Link.Frequency : rig.GetRxFrequency();
        }

        public static long TxHz(this OmniRig.RigX rig)
        {
            var h = rig as HamlibRig;
            if (h == null) return rig.GetTxFrequency();
            long b = h.Link.FrequencyB;
            return h.Link.Split == 1 && b > 0 ? b : h.Link.Frequency;
        }

        /// <summary>viaFreq: OmniRig's Freq, else its FreqA. Throws when OmniRig cannot carry the number: cut to
        /// its size it would be a wrong frequency.</summary>
        public static void SetHz(this OmniRig.RigX rig, bool viaFreq, long hz)
        {
            var h = rig as HamlibRig;
            if (h != null) h.Link.SetFrequency(hz);
            else if (hz > int.MaxValue) throw new NotSupportedException("OmniRig ends at 2147 MHz: " + hz + " Hz was not sent.");
            else if (viaFreq) rig.Freq = (int)hz;
            else rig.FreqA = (int)hz;
        }
    }

    internal sealed class HamlibRig : OmniRig.RigX
    {
        // OmniRig's numbers.
        const int Unknown = 1, FreqBit = 2, FreqABit = 4, FreqBBit = 8, VfoEqual = 0x2000, SplitOn = 0x8000, SplitOff = 0x10000, Rx = 0x00200000, TxOn = 0x00400000;
        readonly HamlibLink _link;
        public HamlibRig(HamlibLink link) { _link = link; }
        public HamlibLink Link { get { return _link; } }

        // Nothing in HolyLogger uses these.
        static Exception NotUsed() { return new NotSupportedException("Not used by HolyLogger."); }

        public string RigType { get { return _link.RadioName; } }
        public int WriteableParams
        {
            get
            {
                return FreqBit | FreqABit | Hamlib.AllModes | (_link.CanTransmit ? Rx | TxOn : 0)
                     | (_link.CanSplit ? FreqBBit | SplitOn | SplitOff : 0) | (_link.CanCopyVfo ? VfoEqual : 0);
            }
        }
        public int ReadableParams { get { return FreqBit | FreqABit | Hamlib.AllModes | Rx | TxOn | (_link.CanSplit ? FreqBBit | SplitOn | SplitOff : 0); } }
        public bool IsParamReadable(OmniRig.RigParamX p) { return (ReadableParams & (int)p) != 0; }
        public bool IsParamWriteable(OmniRig.RigParamX p) { return (WriteableParams & (int)p) != 0; }
        public OmniRig.RigStatusX Status { get { return _link.Online ? OmniRig.RigStatusX.ST_ONLINE : OmniRig.RigStatusX.ST_NOTRESPONDING; } }
        public string StatusStr { get { return _link.Online ? "On-line" : "Radio is not responding"; } }

        // OmniRig's frequencies end at 2147 MHz; 0 means "not known" everywhere in the program. The whole
        // number, for a radio above that, is read and set with RigHz.
        static int Int(long f) { return f > int.MaxValue ? 0 : (int)f; }
        int Hz { get { return Int(_link.Frequency); } }
        // A is the VFO he listens on, B the other one - whatever the radio's own keys have made of them.
        public int Freq { get { return Hz; } set { _link.SetFrequency(value); } }
        public int FreqA { get { return Hz; } set { _link.SetFrequency(value); } }
        public int FreqB { get { return Int(_link.FrequencyB); } set { if (!_link.CanSplit) throw NotUsed(); _link.SetFrequencyB(value); } }
        public int GetRxFrequency() { return Hz; }
        public int GetTxFrequency() { int b = FreqB; return _link.Split == 1 && b > 0 ? b : Hz; }

        public OmniRig.RigParamX Mode
        {
            get { return (OmniRig.RigParamX)Hamlib.ModeFrom(_link.ModeName, _link.Icom); }
            set
            {
                var words = Hamlib.ModeWords((int)value, _link.Icom);
                if (words.Length == 0) throw NotUsed();
                _link.SetMode(words);
            }
        }

        public OmniRig.RigParamX Tx
        {
            get { int t = _link.Tx; return (OmniRig.RigParamX)(t < 0 ? Unknown : t > 0 ? TxOn : Rx); }
            set { if (!_link.CanTransmit) throw new NotSupportedException("Hamlib cannot switch this radio to transmit."); _link.SetTransmit((int)value == TxOn); }
        }

        public OmniRig.RigParamX Vfo
        {
            get { return (OmniRig.RigParamX)Unknown; }
            set { if ((int)value != VfoEqual || !_link.CanCopyVfo) throw NotUsed(); _link.CopyVfo(); }
        }
        public OmniRig.RigParamX Split
        {
            get { int s = _link.Split; return (OmniRig.RigParamX)(s < 0 ? Unknown : s > 0 ? SplitOn : SplitOff); }
            set { if (!_link.CanSplit || ((int)value != SplitOn && (int)value != SplitOff)) throw NotUsed(); _link.SetSplit((int)value == SplitOn); }
        }

        /// <summary>As OmniRig's: bytes, then how long the answer is or what ends it. The answer comes in CustomReply.</summary>
        public void SendCustomCommand(object command, int replyLength, object replyEnd)
        {
            string text = replyEnd as string;
            byte[] end = text != null ? Encoding.ASCII.GetBytes(text) : replyEnd as byte[];
            _link.Send(CwRadio.ReplyBytes(command), replyLength, end != null && end.Length > 0 ? end[end.Length - 1] : (byte?)null);
        }

        public OmniRig.RigParamX Rit { get { return (OmniRig.RigParamX)Unknown; } set { throw NotUsed(); } }
        public OmniRig.RigParamX Xit { get { return (OmniRig.RigParamX)Unknown; } set { throw NotUsed(); } }
        public int RitOffset { get { return 0; } set { throw NotUsed(); } }
        public int Pitch { get { return 0; } set { throw NotUsed(); } }
        public void ClearRit() { throw NotUsed(); }
        public void SetSimplexMode(int freq) { throw NotUsed(); }
        public void SetSplitMode(int rx, int tx) { throw NotUsed(); }
        public int FrequencyOfTone(int tone) { return Hz; }
        public OmniRig.PortBits PortBits { get { return null; } }
    }

    internal sealed class HamlibEngine : OmniRig.OmniRigX, IDisposable
    {
        readonly HamlibRig _rig;
        readonly HamlibLink _link;
        readonly Action<Action> _onWindow;
        volatile bool _closed;

        /// <summary>onWindow: runs something on the window's thread, where OmniRig's events arrive too.</summary>
        public HamlibEngine(HamlibRadioSetup setup, Action<Action> onWindow, int port = Hamlib.UsualPort)
        {
            _onWindow = onWindow;
            _link = new HamlibLink(setup, port);
            _rig = new HamlibRig(_link);
            _link.Changed += cameOrWent => _onWindow(() =>
            {
                if (_closed) return;
                if (cameOrWent) { var s = StatusChange; if (s != null) s(1); }
                else { var p = ParamsChange; if (p != null) p(1, _rig.ReadableParams); }
            });
            _link.Replied += (command, reply) => _onWindow(() => { var r = CustomReply; if (!_closed && r != null) r(1, command, reply); });
        }

        public void Start() { _link.Start(); }
        public HamlibLink Link { get { return _link; } }

        public int InterfaceVersion { get { return 0x101; } }
        public int SoftwareVersion { get { return 0; } }
        public OmniRig.RigX Rig1 { get { return _rig; } }
        public OmniRig.RigX Rig2 { get { return _rig; } }
        public bool DialogVisible { get { return false; } set { } }

        public event OmniRig.IOmniRigXEvents_StatusChangeEventHandler StatusChange;
        public event OmniRig.IOmniRigXEvents_ParamsChangeEventHandler ParamsChange;
        public event OmniRig.IOmniRigXEvents_CustomReplyEventHandler CustomReply;
        // Never raised: Hamlib has no window of its own and its radio does not change behind our back.
        public event OmniRig.IOmniRigXEvents_VisibleChangeEventHandler VisibleChange { add { } remove { } }
        public event OmniRig.IOmniRigXEvents_RigTypeChangeEventHandler RigTypeChange { add { } remove { } }

        public void Dispose() { _closed = true; _link.Dispose(); }
    }
}
