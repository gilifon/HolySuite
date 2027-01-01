using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json;

namespace HolyLogger
{
    // THE RADIO THROUGH HAMLIB (his request, 2026-12-26): the second way to the radio, beside OmniRig.
    //
    // Options > General: "Enable CAT with Omni-Rig / Hamlib". Hamlib has THREE radios (OmniRig has two), each remembered
    // with its own port, speed and the rest. This file: what is remembered, the list of radios, and the words of Hamlib.
    // The link itself is HamlibRig.cs.

    /// <summary>One of the three radios, as it is saved. 0 or "": the usual value for this radio, which Hamlib knows.</summary>
    internal sealed class HamlibRadioSetup
    {
        public const int UsualAskMs = 500;

        public int Model;                    // Hamlib's number, 0: none chosen
        public string Name = "";             // "IC-7300"
        public string Port = "";             // "COM9"
        public int Speed;
        public int DataBits;
        public string Parity = "";           // None, Even, Odd
        public int StopBits;
        public string Rts = "", Dtr = "";    // On, Off
        public string CivAddress = "";       // Icom, hex: "94"
        public int AskMs = UsualAskMs;
        public int WaitMs;

        // ANOTHER PROGRAM HOLDS THE RADIO (4Z1ZV, 2027-01-01): TRXdeck and others share it as Hamlib's NET rigctl, and only
        // one program can have the cable. Port is then the address of that program.
        public const int AnotherProgram = 2;
        [JsonIgnore] public bool IsAnotherProgram { get { return Model == AnotherProgram; } }
        [JsonIgnore] public string SilentText { get { return IsAnotherProgram ? "The other program does not answer. Is it running, and is the port the same there?" : "The radio does not answer."; } }

        [JsonIgnore] public bool Chosen { get { return Model > 0; } }
        [JsonIgnore] public bool Ready { get { return Chosen && !string.IsNullOrWhiteSpace(Port); } }

        public HamlibRadioSetup Copy() { return (HamlibRadioSetup)MemberwiseClone(); }

        public static HamlibRadioSetup Read(string json)
        {
            if (!string.IsNullOrWhiteSpace(json))
                try
                {
                    var s = JsonConvert.DeserializeObject<HamlibRadioSetup>(json);
                    if (s != null)
                    {
                        s.Name = s.Name ?? ""; s.Port = s.Port ?? ""; s.Parity = s.Parity ?? "";
                        s.Rts = s.Rts ?? ""; s.Dtr = s.Dtr ?? ""; s.CivAddress = s.CivAddress ?? "";
                        s.AskMs = Math.Max(200, Math.Min(5000, s.AskMs));
                        return s;
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            return new HamlibRadioSetup();
        }

        public string Write() { return JsonConvert.SerializeObject(this); }
    }

    internal sealed class HamlibModel
    {
        public int Number;
        public string Maker, Name;
        public override string ToString() { return Number == HamlibRadioSetup.AnotherProgram ? "Program (" + Name + ")" : Maker + " " + Name; }

        /// <summary>A radio just chosen in the list. Another program has a usual place, so it connects at once.</summary>
        public HamlibRadioSetup NewSetup()
        {
            return new HamlibRadioSetup { Model = Number, Name = Name, Port = Number == HamlibRadioSetup.AnotherProgram ? "127.0.0.1:" + Hamlib.UsualPort : "" };
        }
    }

    /// <summary>What Hamlib says about one model: its usual values.</summary>
    internal sealed class HamlibModelInfo
    {
        public bool ComPort;                 // false: a network or USB radio, with no COM port
        public int Speed, SlowestSpeed, FastestSpeed, DataBits = 8, StopBits = 1, WaitMs;
        public string Parity = "None";
        public bool Handshake;               // the radio itself uses RTS and CTS
        public bool CanTransmit;             // Hamlib can switch it to transmit
        public bool CanSplit;                // and set split, and the other VFO's frequency without changing the VFO
        public bool CanCopyVfo;              // A=B
        public string CivAddress = "";       // hex; only an Icom (or a radio that speaks like one) has it
        public bool Icom { get { return CivAddress.Length > 0; } }

        static readonly int[] AllSpeeds = { 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200 };

        public int[] Speeds
        {
            get
            {
                var s = AllSpeeds.Where(x => (SlowestSpeed == 0 || x >= SlowestSpeed) && (FastestSpeed == 0 || x <= FastestSpeed)).ToArray();
                return s.Length > 0 ? s : AllSpeeds;
            }
        }
    }

    internal static class Hamlib
    {
        public const int Radios = 3;
        public const int UsualPort = 4532;   // where every program looks for a shared Hamlib radio

        // ── what is chosen ──

        public static bool InUse
        {
            get { return string.Equals(Properties.Settings.Default.CatVia, "Hamlib", StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>1, 2 or 3.</summary>
        public static int Selected
        {
            get { return Math.Max(1, Math.Min(Radios, Properties.Settings.Default.HamlibRig)); }
        }

        public static HamlibRadioSetup Radio(int number)
        {
            var st = Properties.Settings.Default;
            return HamlibRadioSetup.Read(number == 1 ? st.HamlibRadio1 : number == 2 ? st.HamlibRadio2 : st.HamlibRadio3);
        }

        public static HamlibRadioSetup Radio() { return Radio(Selected); }

        public static void Save(int number, HamlibRadioSetup setup)
        {
            var st = Properties.Settings.Default;
            string json = setup.Write();
            if (number == 1) st.HamlibRadio1 = json; else if (number == 2) st.HamlibRadio2 = json; else st.HamlibRadio3 = json;
            st.Save();
        }

        // ── the list of radios: Hamlib's own ──

        static List<HamlibModel> _models;
        static readonly object _infoGate = new object();     // held for a moment only; the list of radios has its own, held for seconds
        static readonly Dictionary<int, HamlibModelInfo> _info = new Dictionary<int, HamlibModelInfo>();

        // Not radios: Hamlib's pretend ones, and programs with a language of their own. NET rigctl is the one that is taken.
        const int FirstRealModel = 1000;

        /// <summary>Takes a fraction of a second the first time. Null when Hamlib did not answer.</summary>
        public static List<HamlibModel> Models()
        {
            lock (_info)
            {
                if (_models == null)
                {
                    var list = ParseModels(Run("rigctl.exe", "-l", 8000, null));
                    if (list.Count > 0) _models = list;
                }
                return _models;
            }
        }

        // Fixed-width columns under a header; they are cut where the header's words start.
        internal static List<HamlibModel> ParseModels(string text)
        {
            var list = new List<HamlibModel>();
            var lines = (text ?? "").Replace("\r", "").Split('\n');
            string header = lines.FirstOrDefault(l => l.Contains("Rig #") && l.Contains("Mfg") && l.Contains("Version"));
            if (header == null) return list;
            int maker = header.IndexOf("Mfg", StringComparison.Ordinal), name = header.IndexOf("Model", StringComparison.Ordinal), version = header.IndexOf("Version", StringComparison.Ordinal);
            if (name <= maker || version <= name) return list;
            foreach (string line in lines)
            {
                int number;
                if (line.Length < version || !int.TryParse(line.Substring(0, maker).Trim(), out number) || (number < FirstRealModel && number != HamlibRadioSetup.AnotherProgram)) continue;
                list.Add(new HamlibModel { Number = number, Maker = line.Substring(maker, name - maker).Trim(), Name = line.Substring(name, version - name).Trim() });
            }
            return list.OrderBy(m => m.Number == HamlibRadioSetup.AnotherProgram ? 0 : 1).ThenBy(m => m.Maker, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // ── the radio's name and address, for the rest of the program ──
        //
        // HolyLogger's own lists (contest commands, CW, voice, audio, S meter) know the radios by OmniRig's names. Most of
        // Hamlib's names are the same, or differ only in a dash or a space, which the lists skip. These differ in more.
        static readonly Dictionary<string, string> OurNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "IC-706MkII", "IC-706 MKII" }, { "IC-706MkIIG", "IC-706 MKIIG" }, { "IC-746PRO", "IC-746 Pro" },
            { "IC-756PRO", "IC-756 Pro" }, { "IC-756PROII", "IC-756 Pro II" }, { "IC-756PROIII", "IC-756 Pro III" },
            { "IC-820H", "IC- 820" }, { "IC-821H", "IC- 821" }, { "IC-7850/7851", "IC-7851" }, { "ID-5100", "ID-5100A" },
            { "FT-100", "FT-100 D" }, { "FTDX-10", "FTDX10" }, { "FTDX-101D", "FTDX101D" }, { "FTDX-101MP", "FTDX101D" },
            { "FT-818", "FT-817" }, { "FT-897D", "FT-897" }, { "FT-1000MP", "FT-1000 MP" }, { "X6200", "X-6200" },
            { "TS-590S", "TS-590" }, { "TS-590SG", "TS-590" },
            { "K2", "Elecraft K2" }, { "K3", "Elecraft K3" }, { "K3S", "Elecraft K3" }, { "K4", "Elecraft K4" }, { "KX2", "Elecraft KX2" }, { "KX3", "Elecraft KX3" },
        };

        /// <summary>The name HolyLogger's lists know this radio by.</summary>
        internal static string RadioName(string hamlibs)
        {
            string ours;
            return OurNames.TryGetValue((hamlibs ?? "").Trim(), out ours) ? ours : (hamlibs ?? "").Trim();
        }

        /// <summary>The CI-V address of the radio in use, "98"; null: it has none, or it is another radio. Never waits for Hamlib.</summary>
        internal static string AddressOf(string rigType)
        {
            var radio = Radio();
            if (!radio.Chosen || !string.Equals(RadioName(radio.Name), (rigType ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return null;
            if (radio.CivAddress.Length > 0) return radio.CivAddress.ToUpperInvariant();
            HamlibModelInfo info;
            lock (_infoGate) _info.TryGetValue(radio.Model, out info);
            return info != null && info.Icom ? info.CivAddress : null;
        }

        /// <summary>The usual values of a model. Null when Hamlib did not answer.</summary>
        public static HamlibModelInfo Info(int model)
        {
            // Asked about NET rigctl, Hamlib goes to the program on the usual port and answers for the radio there - or not
            // at all. What the program really can do shows when it is asked.
            if (model == HamlibRadioSetup.AnotherProgram) return new HamlibModelInfo { CanTransmit = true, CanSplit = true, WaitMs = 10000 };
            lock (_infoGate)
            {
                HamlibModelInfo known;
                if (_info.TryGetValue(model, out known)) return known;
            }
            // -L ends by trying to open the radio, so it gets the name of a port that cannot exist: no real port is touched
            // (the same as for the rotator, see RotatorSettingsControl).
            var info = ParseInfo(Run("rigctl.exe", "-m " + model + " -r NUL-HOLYLOGGER -L", 10000, null), Run("rigctl.exe", "-m " + model + " -u", 8000, null));
            if (info != null) lock (_infoGate) _info[model] = info;
            return info;
        }

        internal static HamlibModelInfo ParseInfo(string conf, string caps)
        {
            if (string.IsNullOrEmpty(conf) || !conf.Contains("rig_pathname")) return null;
            Func<string, string> value = key =>
            {
                var m = Regex.Match(conf, @"(?m)^" + key + @":[^\n]*\n\s*Default:[^\n]*?, Value: *([^\r\n]*)");
                return m.Success ? m.Groups[1].Value.Trim() : "";
            };
            Func<string, int, int> number = (key, otherwise) => { int n; return int.TryParse(value(key), out n) ? n : otherwise; };
            var info = new HamlibModelInfo
            {
                ComPort = value("serial_speed").Length > 0,
                Speed = number("serial_speed", 0),
                DataBits = number("data_bits", 8),
                StopBits = number("stop_bits", 1),
                Parity = value("serial_parity").Length > 0 ? value("serial_parity") : "None",
                Handshake = value("serial_handshake").Equals("Hardware", StringComparison.OrdinalIgnoreCase),
                WaitMs = number("timeout", 0),
            };
            int address = number("civaddr", 0);
            if (address > 0 && address < 256) info.CivAddress = address.ToString("X2");
            var range = Regex.Match(caps ?? "", @"Serial speed:\s*(\d+)\.\.(\d+)");
            Func<string, string> cap = key => { var m = Regex.Match(caps ?? "", @"(?m)^" + key + @":[ \t]*([^\r\n]*)"); return m.Success ? m.Groups[1].Value.Trim() : ""; };
            info.CanTransmit = cap("Can set PTT") == "Y";
            info.CanSplit = cap("Can set Split VFO") == "Y" && cap("Targetable features").Contains("FREQ");
            info.CanCopyVfo = Regex.IsMatch(cap("VFO Ops"), @"\bCPY\b");
            if (range.Success) { info.SlowestSpeed = int.Parse(range.Groups[1].Value); info.FastestSpeed = int.Parse(range.Groups[2].Value); }
            return info;
        }

        // ── the command line ──

        /// <summary>-m, -r, -s, -c and -C for rigctl and rigctld. Null: something in it is not allowed.</summary>
        internal static string Arguments(HamlibRadioSetup s, HamlibModelInfo info)
        {
            string port = (s.Port ?? "").Trim();
            if (!s.Chosen || port.Length == 0 || port.IndexOfAny(new[] { '"', '\\', ' ' }) >= 0) return null;
            string args = "-m " + s.Model + " -r " + port;
            if (info != null && !info.ComPort) return args;
            int speed = s.Speed > 0 ? s.Speed : info != null ? info.Speed : 0;
            if (speed > 0) args += " -s " + speed;

            int address;
            if (s.CivAddress.Length > 0 && int.TryParse(s.CivAddress, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address) && address > 0 && address < 256)
                args += " -c " + address;                       // Hamlib wants it decimal

            var conf = new List<string>();
            if (s.DataBits > 0) conf.Add("data_bits=" + s.DataBits);
            if (s.StopBits > 0) conf.Add("stop_bits=" + s.StopBits);
            if (s.Parity == "None" || s.Parity == "Even" || s.Parity == "Odd") conf.Add("serial_parity=" + s.Parity);
            // RTS AND DTR ARE LEFT LOW unless he says otherwise: on some cables they are the PTT. A radio that uses RTS itself
            // (handshake) keeps it; when he sets RTS by hand the handshake goes, or Hamlib refuses.
            bool handshake = info != null && info.Handshake;
            if (s.Rts.Length > 0 && handshake) conf.Add("serial_handshake=None");
            if (s.Rts.Length > 0 || !handshake) conf.Add("rts_state=" + (s.Rts == "On" ? "ON" : "OFF"));
            conf.Add("dtr_state=" + (s.Dtr == "On" ? "ON" : "OFF"));
            if (s.WaitMs > 0) conf.Add("timeout=" + s.WaitMs);
            return args + " -C " + string.Join(",", conf);
        }

        // ── modes ──
        //
        // OmniRig's CW_U and CW_L are the upper and lower side; Hamlib has CW (normal) and CWR. An Icom's normal CW is the
        // lower side, on the others the upper - the same rule as CwUpperIsNormal in MainWindow.RigCwMode.cs.
        // OmniRig's DIG_L is the RTTY slot, DIG_U data (FT8).

        internal const int CwU = 0x00800000, CwL = 0x01000000, SsbU = 0x02000000, SsbL = 0x04000000, DigU = 0x08000000, DigL = 0x10000000, Am = 0x20000000, Fm = 0x40000000;
        internal const int AllModes = CwU | CwL | SsbU | SsbL | DigU | DigL | Am | Fm;

        /// <summary>OmniRig's number for Hamlib's mode, 1 (unknown) when it has none.</summary>
        internal static int ModeFrom(string hamlib, bool icom)
        {
            switch ((hamlib ?? "").ToUpperInvariant())
            {
                case "USB": case "ECSSUSB": return SsbU;
                case "LSB": case "ECSSLSB": return SsbL;
                case "CW": case "CWN": return icom ? CwL : CwU;
                case "CWR": return icom ? CwU : CwL;
                case "RTTY": case "PKTLSB": case "PSKR": return DigL;
                case "RTTYR": case "PKTUSB": case "PSK": case "FT8": case "FT4": return DigU;
                case "AM": case "AMS": case "AMN": case "SAM": case "PKTAM": return Am;
                case "FM": case "FMN": case "WFM": case "PKTFM": case "PKTFMN": case "C4FM": return Fm;
                default: return 1;
            }
        }

        /// <summary>Hamlib's words for OmniRig's mode, the best first: not every radio has a data mode.</summary>
        internal static string[] ModeWords(int mode, bool icom)
        {
            switch (mode)
            {
                case SsbU: return new[] { "USB" };
                case SsbL: return new[] { "LSB" };
                case CwU: return new[] { icom ? "CWR" : "CW" };
                case CwL: return new[] { icom ? "CW" : "CWR" };
                case DigU: return new[] { "PKTUSB", "USB" };
                case DigL: return new[] { "RTTY", "PKTLSB", "LSB" };
                case Am: return new[] { "AM" };
                case Fm: return new[] { "FM" };
                default: return new string[0];
            }
        }

        // ── running its programs ──

        public static string Folder { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Hamlib"); } }

        internal static ProcessStartInfo Program(string exe, string args)
        {
            return new ProcessStartInfo(Path.Combine(Folder, exe), args)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Folder,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            };
        }

        /// <summary>What the program wrote, or null: it did not start, or did not end in time (or was cancelled).</summary>
        internal static string Run(string exe, string args, int waitMs, Func<bool> cancelled)
        {
            try
            {
                using (var p = Process.Start(Program(exe, args)))
                {
                    RotatorLink.KeepWithUs(p);
                    p.StandardInput.Close();
                    var err = p.StandardError.ReadToEndAsync();        // always read: a full pipe would stop it
                    var text = p.StandardOutput.ReadToEndAsync();
                    var clock = Stopwatch.StartNew();
                    while (!p.WaitForExit(50))
                        if (clock.ElapsedMilliseconds > waitMs || (cancelled != null && cancelled()))
                        {
                            try { p.Kill(); p.WaitForExit(1000); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                            return null;
                        }
                    return text.Result;
                }
            }
            catch (Exception ex) { Log.Warn("HAMLIB: " + exe + " did not run: " + ex.Message); return null; }
        }

        /// <summary>Asks the radio for its frequency, once, with nobody else on its port. 0: no answer. Nothing is changed in the radio.</summary>
        public static long AskOnce(HamlibRadioSetup s, HamlibModelInfo info, int waitMs, Func<bool> cancelled)
        {
            string args = Arguments(s, info);
            return args == null ? 0 : FrequencyIn(Run("rigctl.exe", args + " f", waitMs, cancelled));
        }

        internal static long FrequencyIn(string text)
        {
            foreach (string line in (text ?? "").Split('\n'))
            {
                double f;
                if (double.TryParse(line.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out f) && f >= 10000 && f < 1e12) return (long)f;
            }
            return 0;
        }
    }

    // FIND MY RADIO, FOR EVERY RADIO HAMLIB KNOWS. First the quick question, "who are you?" (RadioFinder: a tenth of a second at
    // each speed). An old radio does not know it, so then Hamlib itself tries, which takes seconds. Nothing in the radio is changed.
    internal sealed class HamlibFinder
    {
        const int HamlibMs = 4000;
        static readonly int[] Likely = { 38400, 19200, 9600, 115200, 4800, 57600, 2400, 1200 };

        readonly HamlibRadioSetup _setup;
        readonly HamlibModelInfo _info;
        readonly Func<string, int, bool, ICatPort> _open;
        readonly Func<HamlibRadioSetup, Func<bool>, bool> _ask;
        public readonly List<string> Busy = new List<string>();

        public HamlibFinder(HamlibRadioSetup setup, HamlibModelInfo info, Func<string, int, bool, ICatPort> open = null, Func<HamlibRadioSetup, Func<bool>, bool> ask = null)
        {
            _setup = setup; _info = info; _open = open;
            _ask = ask ?? ((s, cancelled) => Hamlib.AskOnce(s, _info, HamlibMs, cancelled) > 0);
        }

        // Yaesu: ID and four digits. Kenwood, Elecraft and the many that speak like a Kenwood: three.
        static bool IsYaesu(int model) { return model >= 1000 && model < 2000; }

        public FoundRadio Find(IList<CatPortInfo> ports, Action<string, int> trying, CancellationToken cancel)
        {
            Busy.Clear();
            var known = RadioSetupModels.For(_setup.Name);
            var speeds = new[] { _setup.Speed, _info.Speed }.Concat(Likely).Where(s => _info.Speeds.Contains(s)).Distinct().ToArray();
            string address = _setup.CivAddress.Length > 0 ? _setup.CivAddress : _info.CivAddress;
            var quick = new RadioFinder(new SetupModel
            {
                Name = _setup.Name, Maker = _info.Icom ? "Icom" : known != null ? known.Maker : "Yaesu", CivAddress = address, Speeds = speeds, FindSpeeds = speeds,
                IdGood = known != null && known.IdGood != null ? known.IdGood : id => true
            }, address, _open) { IdDigits = IsYaesu(_setup.Model) ? 4 : 3 };
            var found = quick.Find(ports, speeds[0], trying, cancel);
            Busy.AddRange(quick.Busy);
            // The radios we know well always answer the quick question. Not a Kenwood on its COM connector: it is silent while
            // RTS is low, and Hamlib asks with the RTS chosen in Open Hamlib.
            if (found != null || (known != null && known.Maker != "Kenwood") || cancel.IsCancellationRequested) return found;

            foreach (var port in ports.Where(p => !Busy.Contains(p.Name)))
                foreach (int speed in speeds)
                {
                    if (cancel.IsCancellationRequested) return null;
                    trying(port.Name, speed);
                    var s = _setup.Copy();
                    s.Port = port.Name; s.Speed = speed;
                    // RTS stays low: on a port that is not the radio's CAT it can be the PTT.
                    if (s.Rts.Length == 0 && port.Device.IndexOf("Enhanced", StringComparison.OrdinalIgnoreCase) < 0) s.Rts = "Off";
                    if (_ask(s, () => cancel.IsCancellationRequested))
                    {
                        Log.Warn("Find my radio: " + _setup.Name + " on " + port.Name + " at " + speed + " (Hamlib)");
                        return new FoundRadio { Port = port, Speed = speed };
                    }
                }
            return null;
        }
    }
}
