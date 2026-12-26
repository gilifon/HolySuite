using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading;

namespace HolyLogger
{
    // FIND MY RADIO (his request, 2026-12-25): for the user who does not know the COM port or the speed (baud rate) of his
    // radio. Every port is asked, at every speed the radio can have, a harmless question: "who are you?".
    //
    // Nothing is set by the search. The user chooses: keep the speed the radio was found at, or another one for the radio
    // and OmniRig together. A new speed goes into OmniRig only after the radio has answered at it.
    //
    // OmniRig owns the port, so it must be closed meanwhile - see MainWindow.RadioSetup.cs.

    /// <summary>One open COM port, at one speed.</summary>
    internal interface ICatPort : IDisposable
    {
        /// <summary>Sends, and returns what came until enough says so or the time is over.</summary>
        byte[] Ask(byte[] question, int waitMs, Func<byte[], bool> enough);
    }

    internal sealed class CatPortInfo
    {
        public string Name;                               // "COM9"
        public string Device = "";                        // as in Device Manager
        public bool RtsHigh;                              // OmniRig holds RTS high on it now
        public bool OtherRig;                             // the port of OmniRig's other radio
    }

    internal sealed class FoundRadio
    {
        public CatPortInfo Port;
        public int Speed;
        public bool RtsHigh;
        public int[] Speeds;                              // the speeds he may choose, the one it was found at included
        public string Other;                              // not our radio: "address 88" of an Icom, or another Yaesu's ID
    }

    internal enum SpeedChange { Done, Stayed, Lost }

    internal sealed class RadioFinder
    {
        /// <summary>An answer comes within a few hundredths of a second; at 4800 a little later.</summary>
        public int WaitMs = 200;
        public int SettleMs = 300;                        // the radio changing its speed

        /// <summary>A Yaesu says who it is with four digits, a Kenwood, or a radio that speaks like one, with three.</summary>
        public int IdDigits = 4;

        readonly SetupModel _model;
        readonly string _address;                         // Icom: the CI-V address OmniRig uses, "98"
        readonly Func<string, int, bool, ICatPort> _open;

        public string Address { get { return _address; } }

        /// <summary>Ports another program holds: found by the last search.</summary>
        public readonly List<string> Busy = new List<string>();

        public RadioFinder(SetupModel model, string address, Func<string, int, bool, ICatPort> open)
        {
            _model = model; if (model.Maker == "Kenwood") IdDigits = 3;
            _address = (address ?? model.CivAddress ?? "").ToUpperInvariant(); _open = open ?? ((p, s, rts) => new RealPort(p, s, rts));
        }

        /// <summary>The radio, or an unknown one of the same maker (Other is set), or null.</summary>
        public FoundRadio Find(IList<CatPortInfo> ports, int speedNow, Action<string, int> trying, CancellationToken cancel)
        {
            Busy.Clear();
            FoundRadio other = null;
            foreach (var port in ports)
                foreach (int speed in new[] { speedNow }.Concat(_model.FindSpeeds).Where(s => _model.Speeds.Contains(s)).Distinct())
                {
                    if (cancel.IsCancellationRequested) return null;
                    trying(port.Name, speed);
                    var found = new FoundRadio { Port = port, Speed = speed, RtsHigh = NeedsRts(port) };
                    try
                    {
                        using (var com = _open(port.Name, speed, found.RtsHigh))
                        {
                            string who = Who(com, 1);
                            if (who == "") { Log.Warn("Find my radio: " + _model.Name + " on " + port.Name + " at " + speed); return found; }
                            // The other radio of the same OmniRig is no surprise.
                            if (who != null && other == null && !port.OtherRig) { found.Other = who; other = found; }
                        }
                    }
                    catch (UnauthorizedAccessException) { Busy.Add(port.Name); break; }
                    catch (Exception ex) { Log.Warn("Find my radio: " + port.Name + ": " + ex.Message); break; }
                }
            return cancel.IsCancellationRequested ? null : other;
        }

        /// <summary>The radio OmniRig is talking to now: known without a search. Null when its port is not among ports.</summary>
        public FoundRadio AsConnected(IList<CatPortInfo> ports, string port, int speed)
        {
            var p = ports.FirstOrDefault(x => string.Equals(x.Name, port, StringComparison.OrdinalIgnoreCase));
            if (p == null || !_model.Speeds.Contains(speed)) return null;
            return new FoundRadio { Port = p, Speed = speed, RtsHigh = NeedsRts(p), Speeds = _model.ChangesSpeed ? _model.Speeds : new[] { speed } };
        }

        // RTS IS LEFT LOW: on some cables it is the PTT. The exception is Yaesu's own CAT port ("Enhanced"), where the radio
        // answers only while RTS is high (FT-891 menu 05-08 CAT RTS, on as it comes) - and a port OmniRig holds high already.
        bool NeedsRts(CatPortInfo port)
        {
            // A Kenwood answers only while RTS is high, on its own USB port (Silicon Labs) too. On any other port RTS may be somebody's PTT.
            if (_model.Maker == "Kenwood" && (port.Device.IndexOf("Silicon Labs", StringComparison.OrdinalIgnoreCase) >= 0 || port.Device.IndexOf("CP210", StringComparison.OrdinalIgnoreCase) >= 0)) return true;
            return !_model.Icom && (port.RtsHigh || port.Device.IndexOf("Enhanced", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        // "" our radio, a text for another one of the same maker, null when nobody answers.
        string Who(ICatPort com, int rounds)
        {
            string other = null;
            for (int i = 0; i < rounds; i++)
            {
                if (!_model.Icom)
                {
                    // Twice: the first one also clears what was left in the radio's input.
                    for (int k = 0; k < 2; k++)
                    {
                        string id = YaesuId(com.Ask(Encoding.ASCII.GetBytes(k == 0 ? ";ID;" : "ID;"), WaitMs, a => YaesuId(a, IdDigits) != null), IdDigits);
                        if (id != null) { if (_model.IdGood(id)) return ""; other = id; }
                    }
                    continue;
                }
                // To its own address, to every Icom (address 00), and again: a radio on Auto speed needs a moment to follow.
                foreach (string to in new[] { _address, "00", _address })
                {
                    string from = IcomFrom(com.Ask(Civ(to), WaitMs, a => IcomFrom(a) != null));
                    if (from == _address) return "";
                    if (from != null) other = "address " + from;
                }
            }
            return other;
        }

        static byte[] Civ(string to) { return new byte[] { 0xFE, 0xFE, Convert.ToByte(to, 16), 0xE0, 0x19, 0x00, 0xFD }; }

        /// <summary>The address of the Icom that answered 19 00 to us (E0), behind the echo or not; or null.</summary>
        internal static string IcomFrom(byte[] a)
        {
            for (int i = 0; i + 7 < a.Length; i++)
                if (a[i] == 0xFE && a[i + 1] == 0xFE && a[i + 2] == 0xE0 && a[i + 4] == 0x19 && a[i + 5] == 0x00 && a[i + 7] == 0xFD) return a[i + 3].ToString("X2");
            return null;
        }

        /// <summary>"ID0650" out of what came, or null.</summary>
        internal static string YaesuId(byte[] a, int digits = 4)
        {
            var m = System.Text.RegularExpressions.Regex.Match(Encoding.ASCII.GetString(a), "ID\\d{" + digits + "}(?=;)");
            return m.Success ? m.Value : null;
        }

        // ── another speed ──

        // ONLY SPEEDS THE RADIO CAN REALLY HAVE ARE OFFERED (his request, 2026-12-26). A Yaesu is told its speed, so all of
        // its menu. An Icom cannot be told: every speed is tried, and only those it answers at count - all of them when its
        // menu is on Auto, else the one it was found at.
        public void AskSpeeds(FoundRadio radio, Action<string, int> trying, CancellationToken cancel)
        {
            var good = new List<int>();
            foreach (int speed in _model.Speeds)
            {
                if (cancel.IsCancellationRequested) return;
                if (!_model.ChangesSpeed && speed != radio.Speed)
                {
                    trying(radio.Port.Name, speed);
                    if (!Answers(radio, speed, 2)) continue;
                }
                good.Add(speed);
            }
            radio.Speeds = good.ToArray();
            Log.Warn("Find my radio: the speeds of the " + _model.Name + ": " + string.Join(", ", good));
        }

        /// <summary>Puts the radio on another speed and hears it answer there. OmniRig is not touched here.</summary>
        public SpeedChange Change(FoundRadio radio, int speed)
        {
            var result = ChangeNow(radio, speed);
            Log.Warn("Find my radio: " + _model.Name + " from " + radio.Speed + " to " + speed + ": " + result);
            return result;
        }

        SpeedChange ChangeNow(FoundRadio radio, int speed)
        {
            if (!_model.ChangesSpeed)
            {
                // Icom has no command for it. On Auto, as the radio comes, it follows the computer.
                if (Answers(radio, speed, 6)) return SpeedChange.Done;
                return Answers(radio, radio.Speed, 6) ? SpeedChange.Stayed : SpeedChange.Lost;
            }
            string menu;
            int was = Array.IndexOf(SetupModel.YaesuSpeeds, radio.Speed), to = Array.IndexOf(SetupModel.YaesuSpeeds, speed);
            using (var com = _open(radio.Port.Name, radio.Speed, radio.RtsHigh))
            {
                menu = SpeedMenu(com, radio.Port, was);
                if (menu == null) return SpeedChange.Stayed;
                com.Ask(Encoding.ASCII.GetBytes(menu + to + ";"), SettleMs, a => false);
            }
            if (Answers(radio, speed, 3)) return SpeedChange.Done;
            if (!Answers(radio, radio.Speed, 2)) return SpeedChange.Lost;
            // It took the number but not the speed. The number goes back, so the radio is as it was.
            using (var com = _open(radio.Port.Name, radio.Speed, radio.RtsHigh)) com.Ask(Encoding.ASCII.GetBytes(menu + was + ";"), SettleMs, a => false);
            return SpeedChange.Stayed;
        }

        bool Answers(FoundRadio radio, int speed, int rounds)
        {
            try { using (var com = _open(radio.Port.Name, speed, radio.RtsHigh)) return Who(com, rounds) == ""; }
            catch (Exception ex) { Log.Warn("Find my radio: " + radio.Port.Name + ": " + ex.Message); return false; }
        }

        // The FT-710 has three CAT ports, each with a speed of its own. The right one has the speed we talk at now; when more
        // than one has, the port's name in Windows tells. Not known for sure: nothing is changed.
        string SpeedMenu(ICatPort com, CatPortInfo port, int was)
        {
            var same = new List<string>();
            foreach (string menu in _model.SpeedMenus)
            {
                string answer = Encoding.ASCII.GetString(com.Ask(Encoding.ASCII.GetBytes(menu + ";"), WaitMs * 2, a => a.Contains((byte)';')));
                if (answer.Contains(menu + was + ";")) same.Add(menu);
            }
            if (same.Count < 2) return same.FirstOrDefault();
            int byName = port.Device.IndexOf("Enhanced", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : port.Device.IndexOf("Standard", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : -1;
            return byName >= 0 && same.Contains(_model.SpeedMenus[byName]) ? _model.SpeedMenus[byName] : null;
        }

        // ── the ports of this computer ──

        /// <summary>The ports worth asking, the likely ones first.</summary>
        internal static List<CatPortInfo> Order(IEnumerable<string> names, IDictionary<string, string> devices, string now, bool nowRtsHigh, string otherRig, string notThis)
        {
            Func<string, string, bool> same = (a, b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            var all = new List<CatPortInfo>();
            foreach (string n in names.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string device;
                if (!devices.TryGetValue(n, out device)) device = "";
                // Opening a Bluetooth port calls the other device and can take half a minute; the Intel one is no real port.
                if (same(n, notThis) || device.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) >= 0 || device.IndexOf("Active Management", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                all.Add(new CatPortInfo { Name = n, Device = device, RtsHigh = nowRtsHigh && same(n, now), OtherRig = same(n, otherRig) });
            }
            // Silicon Labs is the USB chip inside these radios.
            return all.OrderBy(p => same(p.Name, now) ? 0 : p.OtherRig ? 3 : p.Device.IndexOf("Silicon Labs", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 2)
                      .ThenBy(p => p.Device.IndexOf("Standard", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0)
                      .ThenBy(p => p.Name.Length).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        sealed class RealPort : ICatPort
        {
            readonly SerialPort _port;
            public RealPort(string name, int speed, bool rtsHigh)
            {
                _port = new SerialPort(name, speed, Parity.None, 8, StopBits.One) { DtrEnable = false, RtsEnable = rtsHigh, Handshake = Handshake.None, WriteTimeout = 500 };
                try { _port.Open(); }
                catch { _port.Dispose(); throw; }
            }

            public byte[] Ask(byte[] question, int waitMs, Func<byte[], bool> enough)
            {
                _port.DiscardInBuffer();
                _port.Write(question, 0, question.Length);
                var came = new List<byte>();
                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < waitMs)
                {
                    int n = _port.BytesToRead;
                    if (n == 0) { Thread.Sleep(5); continue; }
                    var part = new byte[n];
                    n = _port.Read(part, 0, n);
                    came.AddRange(part.Take(n));
                    if (enough(came.ToArray())) break;
                }
                return came.ToArray();
            }

            public void Dispose()
            {
                try { _port.Dispose(); }
                catch (Exception ex) { Log.Swallow(ex); }        // the cable was pulled out
            }
        }
    }

    // OMNIRIG'S OWN SETTINGS FILE. OmniRig reads it only when it starts and writes it only when OK is pressed in its window,
    // so it is changed here only while OmniRig is closed.
    internal static class OmniRigFile
    {
        /// <summary>BaudRate= is a place in this list, not a speed.</summary>
        static readonly int[] Speeds = { 110, 300, 600, 1200, 2400, 4800, 9600, 14400, 19200, 38400, 56000, 57600, 115200, 128000, 256000 };

        public static string DefaultPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Afreet", "Products", "OmniRig", "OmniRig.ini"); }
        }

        // Every byte comes back as it was, whatever language the file is in.
        static readonly Encoding Bytes = Encoding.GetEncoding(28591);

        static string Section(bool rig2) { return rig2 ? "[RIG2]" : "[RIG1]"; }

        internal static string Get(string text, bool rig2, string key)
        {
            return text.Split('\n').Select(l => l.Trim())
                .SkipWhile(l => !l.Equals(Section(rig2), StringComparison.OrdinalIgnoreCase)).Skip(1)
                .TakeWhile(l => !l.StartsWith("[", StringComparison.Ordinal))
                .Where(l => l.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                .Select(l => l.Substring(key.Length + 1).Trim()).FirstOrDefault();
        }

        internal static string Put(string text, bool rig2, IDictionary<string, string> values)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
            while (lines.Count > 0 && lines[lines.Count - 1].Trim() == "") lines.RemoveAt(lines.Count - 1);
            int at = lines.FindIndex(l => l.Trim().Equals(Section(rig2), StringComparison.OrdinalIgnoreCase));
            if (at < 0) { at = lines.Count; lines.Add(Section(rig2)); }
            foreach (var v in values)
            {
                int end = lines.FindIndex(at + 1, l => l.TrimStart().StartsWith("[", StringComparison.Ordinal));
                if (end < 0) end = lines.Count;
                int line = lines.FindIndex(at + 1, end - at - 1, l => l.TrimStart().StartsWith(v.Key + "=", StringComparison.OrdinalIgnoreCase));
                if (line >= 0) lines[line] = v.Key + "=" + v.Value; else lines.Insert(end, v.Key + "=" + v.Value);
            }
            return string.Join("\r\n", lines) + "\r\n";
        }

        static string Read(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path, Bytes) : ""; }
            catch (Exception ex) { Log.Swallow(ex); return ""; }
        }

        /// <summary>"COM9" and 19200, or null and 0.</summary>
        public static void Place(string path, bool rig2, out string port, out int speed, out bool rtsHigh)
        {
            string text = Read(path);
            int n;
            port = int.TryParse(Get(text, rig2, "Port"), out n) && n > 0 ? "COM" + n : null;
            speed = int.TryParse(Get(text, rig2, "BaudRate"), out n) && n >= 0 && n < Speeds.Length ? Speeds[n] : 0;
            rtsHigh = Get(text, rig2, "RtsMode") == "1";
        }

        /// <summary>Port and speed into OmniRig. Null when done, else why not.</summary>
        public static string Save(string path, bool rig2, string port, int speed, bool rtsHigh)
        {
            int number, place = Array.IndexOf(Speeds, speed);
            if (place < 0 || !int.TryParse(port.Substring(3), NumberStyles.None, CultureInfo.InvariantCulture, out number)) return "OmniRig cannot use " + port + " at " + speed + ".";
            if (number > 20) return "OmniRig works only with COM1 to COM20. Give " + port + " a lower number in the Windows Device Manager.";
            try
            {
                // An unreadable file must not be replaced by an almost empty one.
                string text = File.Exists(path) ? File.ReadAllText(path, Bytes) : "";
                // As the radio was heard: 8 bits, no parity, 1 stop bit.
                var values = new Dictionary<string, string> { ["Port"] = number.ToString(), ["BaudRate"] = place.ToString(), ["DataBits"] = "3", ["Parity"] = "0", ["StopBits"] = "0" };
                string rts = Get(text, rig2, "RtsMode");
                if (rtsHigh && (rts == null || rts == "0")) values["RtsMode"] = "1";
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string fresh = path + ".new";
                File.WriteAllText(fresh, Put(text, rig2, values), Bytes);
                if (File.Exists(path)) File.Replace(fresh, path, null); else File.Move(fresh, path);
                return null;
            }
            catch (Exception ex) { Log.Swallow(ex); return "OmniRig's settings could not be saved: " + ex.Message; }
        }
    }
}
