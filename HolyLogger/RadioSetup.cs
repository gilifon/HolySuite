using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace HolyLogger
{
    // RADIO SETUP: THE SETTINGS OF THE RADIO, READ AND SET FROM THE COMPUTER (his request, 2026-12-25).
    //
    // This file knows how to talk; what each radio understands is in RadioSetupModels.cs, taken from the makers' own
    // command books. A command is written as text: Yaesu as it is ("PC050;"), Icom as the bytes between the address
    // and the closing FD ("14 0A 01 28"). An Icom question also says how many bytes of value come back ("14 0A|2"),
    // because OmniRig has to be told how long the answer is.

    internal enum SetupKind { Slider, Switch, Choice }

    /// <summary>One setting of the radio: how it is asked, understood, set and shown.</summary>
    /// <summary>One line on a meter: the radio's value, its place (0 to 1) and what is written there, if anything.</summary>
    internal sealed class MeterMark
    {
        public readonly int Value; public readonly double Place; public readonly string Label;
        public MeterMark(int value, double place, string label) { Value = value; Place = place; Label = label; }
    }

    internal sealed class MeterScale
    {
        public MeterMark[] Marks;
        public double RedFrom = 1;

        public double PlaceOf(int value)
        {
            if (value <= Marks[0].Value) return Marks[0].Place;
            for (int i = 1; i < Marks.Length; i++)
                if (value <= Marks[i].Value)
                    return Marks[i - 1].Place + (Marks[i].Place - Marks[i - 1].Place) * (value - Marks[i - 1].Value) / (Marks[i].Value - Marks[i - 1].Value);
            return Marks[Marks.Length - 1].Place;
        }
    }

    internal sealed class SetupItem
    {
        public string Key, Name, Tip;
        public SetupKind Kind;
        public string Ask;
        public Func<string, SetupState, int?> Read;       // the answer without its ";"
        public Func<int, SetupState, string[]> Write;
        public int Min, Max;
        public int OlderMax;                              // another edition of the book gives a wider range
        public int Step = 1;
        public int Near;                                  // the radio rounds: this far off is still what was asked for
        public string[] Choices;                          // Choice: the names, from Min up
        public Func<string, int[]> ChoiceValues;          // Choice whose list depends on the mode (the filter width)
        public Func<int, string> Show = v => v.ToString(CultureInfo.CurrentCulture);
        public Func<string, bool> When = m => true;       // the modes it means something in
        public bool InProfile = true;                     // false: belongs to one QSO, not to a way of working
        public bool Polled = true;                        // false: read only when needed (the equalizer)
        public Func<SetupState, bool> Possible;           // null: always. Else the radio is asked and set only while this holds: it refuses with an error tone
        public Func<SetupState, string> AskNow;           // in place of Ask, when the question depends on the mode or the version
        public string SwitchedBy;                         // Slider: the switch it works under. Its button stands over the bar, in place of the name
        public int Top { get { return Math.Max(Max, OlderMax); } }
    }

    /// <summary>A button that sends something once.</summary>
    internal sealed class SetupAction
    {
        public string Text, Tip;
        public string[] Send;                             // commands, or
        public Dictionary<string, int> Sets;              // settings to put to a value
        public bool Transmits;
        public Func<SetupState, bool> When = s => true;
    }

    // WHAT A BAR WORKS UNDER: its handle is blue while that is on, and grey while it is off and the bar does nothing (his
    // request, 2026-12-26). A bar that is not here works always.
    internal static class SetupBars
    {
        static readonly Dictionary<string, string[]> Under = new Dictionary<string, string[]>
        {
            ["BlankerLevel"] = new[] { "Blanker" }, ["BlankerDepth"] = new[] { "Blanker" }, ["BlankerWidth"] = new[] { "Blanker" },
            ["ReductionLevel"] = new[] { "Reduction" }, ["DigiSelShift"] = new[] { "DigiSel" },
            ["NotchFreq"] = new[] { "Notch" }, ["NotchPlace"] = new[] { "Notch" }, ["ContourFreq"] = new[] { "Contour" }, ["PeakFreq"] = new[] { "Peak" },
            ["ProcessorLevel"] = new[] { "Processor" }, ["ProcessorOut"] = new[] { "Processor" }, ["MonitorLevel"] = new[] { "Monitor" },
            ["VoxGain"] = new[] { "Vox" }, ["AntiVox"] = new[] { "Vox" }, ["VoxDelay"] = new[] { "Vox" },
            ["BreakInDelay"] = new[] { "BreakIn" }, ["ClarifierHz"] = new[] { "Clarifier", "TxClarifier" }
        };

        public static bool Works(string bar, SetupState s)
        {
            string[] switches;
            if (!Under.TryGetValue(bar, out switches)) return true;
            // The TS-590 has one choice for all its notches: from 2 up it is the one with a place.
            if (bar == "NotchFreq" && s.Get("NotchKind").HasValue) return s.Get("NotchKind") >= 2;
            // An Icom's full break-in (2) has no delay.
            if (bar == "BreakInDelay") return s.Get("BreakIn") == 1;
            return switches.Any(k => s.Get(k) > 0) || (bar == "ClarifierHz" && s.TxClarifier);
        }
    }

    internal sealed class SetupGroup
    {
        public string Title;
        public int Column;
        public object[] Parts;                            // SetupItem or SetupAction
    }

    internal sealed class SetupState
    {
        public readonly Dictionary<string, int> Values = new Dictionary<string, int>();
        public string Mode = "";
        public long FrequencyHz;
        public bool Transmitting;
        public int Meter;                                 // S-meter on receive, SWR on transmit, 0-255
        public bool ShortWidth, ShortShift;               // FT-891: the radio answers in the older edition's form
        public bool TxClarifier;                          // FT-710: sent together with the receive clarifier
        public string Dimmer;                             // FT-710: the whole DA answer; only one part of it is changed
        public string Variant;                            // TS-590: "ID021" the S, "ID023" the SG
        public bool WidthSsb, WidthData = true;           // TS-590: the filter knobs are width and shift, not high and low cut
        public char Vfo;                                  // TS-590: '0' A, '1' B, '2' memory
        public string Processor;                          // TS-590: the whole PL answer; one of its two levels is changed
        public int Turn;

        public int? Get(string key) { int v; return Values.TryGetValue(key, out v) ? v : (int?)null; }
    }

    internal sealed class SetupModel
    {
        public string Name;                               // "IC-7610"
        public string Key;                                // the start of RadioName.VoiceModelKey's name for it
        public string OtherKey;                           // OmniRig has the ID-5100 also as IC-5100A
        public string Maker = "Yaesu";
        public bool Icom { get { return Maker == "Icom"; } set { Maker = value ? "Icom" : "Yaesu"; } }
        public bool SpeedOnRadio;                         // no safe command for the speed: it is changed on the radio, as on every Icom
        public bool ChangesSpeed { get { return !Icom && !SpeedOnRadio; } }
        public string IdAsk;
        public Func<string, bool> IdGood;

        // Find my radio (RadioFinder.cs).
        public static readonly int[] YaesuSpeeds = { 4800, 9600, 19200, 38400, 115200 };   // in the order of the radios' own menu numbers
        public int[] Speeds;                              // what the radio can have
        public int[] FindSpeeds;                          // the same, the likely ones first
        public string[] SpeedMenus;                       // Yaesu: the menu that holds the speed; the FT-710 has one for each port
        public string CivAddress;                         // Icom: as it leaves the factory
        // How the computer reaches it, for the texts of Find my radio. The names are Icom's own, from the IC-7610 and the IC-7300. {0}: the speed.
        public string Cable = "USB cable", CivMenu = "MENU, SET, Connectors, CI-V";
        public string SpeedSteps = "1. On the radio press MENU, then touch SET, Connectors, CI-V.\n2. CI-V USB Port must be: Unlink from [REMOTE].\n"
                                 + "3. Set CI-V USB Baud Rate to Auto, or to {0}.\n4. Then press Look again here.";
        public string[] Modes;
        public Func<string, SetupState, string[]> WriteMode;
        public Func<Func<string, Task<string>>, SetupState, Task> ReadInfo;
        public Func<int, string> Signal;
        public MeterScale SignalScale, SwrScale;          // SwrScale: the meter on transmit, named by the next
        public string TransmitMeter = "SWR";
        public SetupGroup[] Groups;
        public SetupItem[] Items;                         // every setting, in the order a profile is sent
        public SetupItem[] Equalizer = new SetupItem[0];

        public int VoiceMessages;
        public Func<string, bool> VoiceWhen;
        public string VoiceModesText;
        public Func<int, string> PlayVoice;
        public string[] StopVoice;
        public Func<string, bool?> VoicePlaying = a => a.Length == 4 ? a[3] != '0' : (bool?)null;   // from the answer; null: not an answer
        public string VoiceAsk;                           // is one playing? null: only the transmitter tells
        public Func<int, string> RecordVoice;             // null: the radio has no command for it
        public string StopRecord;
        public string VoiceSilentHint;

        // S0 to S9 on the left half, then S9+60 dB, as on a radio's own meter. value: what the radio
        // answers at S0..S9 and at +10..+60 dB.
        public static MeterScale SMeterScale(int[] s, int[] over)
        {
            var marks = new List<MeterMark>();
            for (int i = 0; i < s.Length; i++) marks.Add(new MeterMark(s[i], i / 18.0, i % 2 == 1 ? i.ToString() : null));
            for (int i = 0; i < over.Length; i++) marks.Add(new MeterMark(over[i], 0.5 + (i + 1) / 12.0, i % 2 == 1 ? "+" + (i + 1) * 10 : null));
            return new MeterScale { Marks = marks.ToArray(), RedFrom = 0.5 };
        }

        public SetupItem Find(string key) { return Items.FirstOrDefault(i => i.Key == key); }

        /// <summary>The equalizer's own frequencies: three parts, 100 Hz steps, 0 is OFF.</summary>
        public static int EqHz(int part, int step) { return step == 0 ? 0 : new[] { 0, 600, 1400 }[part] + step * 100; }
        public static string EqKey(int set, int part) { return (set == 0 ? "Eq" : "ProcEq") + (part + 1); }
    }

    /// <summary>What came back from the radio, as the models read it.</summary>
    internal static class SetupAnswers
    {
        /// <summary>
        /// "14 01 01 28" from the bytes that came, echo and all: FE FE E0 radio ... FD. E0 in the TO place tells the
        /// answer from the echo. "?" when the radio said no (FA). Null when our answer is not in it.
        /// </summary>
        public static string Icom(byte[] came, byte[] sent)
        {
            for (int i = 0; i + 5 < came.Length; i++)
            {
                if (came[i] != 0xFE || came[i + 1] != 0xFE || came[i + 2] != 0xE0 || came[i + 3] != sent[2]) continue;
                int end = Array.IndexOf(came, (byte)0xFD, i + 4);
                if (end < 0) return null;
                if (end == i + 5 && came[i + 4] == 0xFA) return "?";
                int command = sent.Length - 5;            // without FE FE to from ... FD
                if (end - i - 4 > command && Enumerable.Range(0, command).All(k => came[i + 4 + k] == sent[4 + k]))
                    return string.Join(" ", came.Skip(i + 4).Take(end - i - 4).Select(b => b.ToString("X2")));
            }
            return null;
        }

        /// <summary>The answer without its ";". "?" is taken only when it is known to be to our question.</summary>
        public static string Yaesu(byte[] came, string start, bool ours)
        {
            string a = System.Text.Encoding.ASCII.GetString(came).TrimEnd(';');
            return a.StartsWith(start, StringComparison.Ordinal) || (ours && a == "?") ? a : null;
        }
    }

    // ── A SETUP PROFILE: one file with every setting (his request, 2026-12-25), in a folder of its own for each radio ──
    internal sealed class SetupProfile
    {
        public string Radio { get; set; }
        public string Mode { get; set; }
        public Dictionary<string, int> Settings { get; set; } = new Dictionary<string, int>();
    }

    internal sealed class SetupProfiles
    {
        readonly SetupModel _model;
        internal static string FolderForTests;
        public SetupProfiles(SetupModel model) { _model = model; }

        public string Folder
        {
            get
            {
                string all = FolderForTests ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                                            "4Z1KD", "HolyLogger", "Setup Profiles");
                return Path.Combine(all, _model.Name);
            }
        }

        /// <summary>The name as a file can have it, or null when nothing is left of it.</summary>
        public static string CleanName(string name)
        {
            var bad = Path.GetInvalidFileNameChars();
            string n = new string((name ?? "").Where(c => !bad.Contains(c)).ToArray()).Trim().TrimEnd('.');
            if (n.Length > 60) n = n.Substring(0, 60).Trim();
            // Names Windows keeps for itself (CON, COM1 ...).
            if (System.Text.RegularExpressions.Regex.IsMatch(n, @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\..*)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return null;
            return n.Length == 0 ? null : n;
        }

        string PathOf(string name) { return Path.Combine(Folder, name + ".json"); }
        public bool Exists(string name) { return File.Exists(PathOf(name)); }

        public List<string> Names()
        {
            if (!Directory.Exists(Folder)) return new List<string>();
            return Directory.GetFiles(Folder, "*.json").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public void Save(string name, SetupProfile p)
        {
            Directory.CreateDirectory(Folder);
            // Written beside it first, so a computer that stops in the middle leaves the old file whole.
            string path = PathOf(name), fresh = path + ".new";
            File.WriteAllText(fresh, JsonConvert.SerializeObject(p, Formatting.Indented));
            if (File.Exists(path)) File.Replace(fresh, path, null); else File.Move(fresh, path);
        }

        /// <summary>The profile, or null when the file is not one of this radio. Only known settings, each inside its limits.</summary>
        public SetupProfile Load(string name)
        {
            SetupProfile p;
            try { p = JsonConvert.DeserializeObject<SetupProfile>(File.ReadAllText(PathOf(name))); }
            catch (Exception ex) when (ex is JsonException || ex is IOException || ex is UnauthorizedAccessException) { Log.Swallow(ex); return null; }
            if (p == null || p.Settings == null || p.Radio != _model.Name || !_model.Modes.Contains(p.Mode)) return null;
            var good = new Dictionary<string, int>();
            foreach (var s in p.Settings)
            {
                var item = _model.Find(s.Key);
                if (item != null && item.InProfile && s.Value >= item.Min && s.Value <= item.Top) good[s.Key] = s.Value;
            }
            p.Settings = good;
            return good.Count == 0 ? null : p;
        }

        public void Delete(string name) { File.Delete(PathOf(name)); }

        // THE LAST ONE SENT TO THE RADIO OR SAVED FROM IT, for each radio (his request, 2026-12-26): chosen when the window opens.
        // Not one that was only picked in the list, for the radio was never set to it.
        string LastPath { get { return Path.Combine(Folder, "last.txt"); } }

        /// <summary>Its name, or null when there is none or it was deleted.</summary>
        public string Last
        {
            get
            {
                try
                {
                    // Nothing written yet: profiles saved before 2026-12-26 08:35 had no last.txt. The newest one was the last saved.
                    if (!File.Exists(LastPath)) return Names().OrderByDescending(n => File.GetLastWriteTimeUtc(PathOf(n))).FirstOrDefault();
                    string name = File.ReadAllText(LastPath).Trim();
                    return Names().FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Log.Swallow(ex); return null; }
            }
            set
            {
                try { Directory.CreateDirectory(Folder); File.WriteAllText(LastPath, value); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Log.Swallow(ex); }
            }
        }
    }

    // ── TALKING TO THE RADIO ───────────────────────────────────────────────────────────────────────────
    //
    // One question at a time, over OmniRig (it holds the COM port), so HolyLogger's own questions to the radio
    // are never kept waiting behind a row of ours. What he sets goes before the reading. No radio here is trusted to
    // have taken a setting: each one is read back after it is sent.
    internal sealed class RadioSetupLink
    {
        readonly Func<string, Task<string>> _ask;      // sends a question; the answer without ";", "?" or null
        readonly Func<string, bool> _send;
        readonly Func<string> _notReady;               // why the radio cannot be asked now, or null
        readonly Func<bool> _busy;                     // HolyLogger is using the radio for something of its own
        readonly Dictionary<string, int> _pending = new Dictionary<string, int>();
        readonly List<string> _pendingOrder = new List<string>();
        readonly Queue<Func<Task>> _jobs = new Queue<Func<Task>>();
        // SETTINGS THE RADIO WOULD NOT TELL IN THIS MODE. An unanswered question makes OmniRig wait out its time and
        // can show the radio as lost for a moment, so it is not asked again until the mode changes or the window opens anew.
        readonly HashSet<string> _silentItems = new HashSet<string>();
        readonly HashSet<string> _answered = new HashSet<string>();
        bool _running, _stop;
        int _next, _missed, _stops;

        public readonly SetupModel Model;
        public readonly SetupState State = new SetupState();
        public bool Connected { get; private set; }
        public string Problem { get; private set; }
        public int GapMs = 60;                          // from a setting to reading it back

        public event Action Changed;
        public event Action<string> Said;

        public RadioSetupLink(SetupModel model, Func<string, Task<string>> ask, Func<string, bool> send, Func<string> notReady, Func<bool> busy)
        {
            Model = model; _ask = ask; _send = send; _notReady = notReady; _busy = busy;
        }

        void Tell(string text) { var h = Said; if (h != null) h(text); }
        void Show() { var h = Changed; if (h != null) h(); }

        // What he has just moved is shown at once, and is not overwritten by an older answer.
        public bool IsPending(string key) { return _pending.ContainsKey(key); }

        public void Set(string key, int value)
        {
            if (!Connected || Model.Find(key) == null) return;
            if (!_pending.ContainsKey(key)) _pendingOrder.Add(key);
            _pending[key] = value;
            State.Values[key] = value;
        }

        public void Do(Func<Task> job) { if (Connected) _jobs.Enqueue(job); }

        public void Run(SetupAction action)
        {
            if (action.Sets != null) { foreach (var s in action.Sets) Set(s.Key, s.Value); return; }
            int stops = _stops;                 // STOP pressed while this waited: it is not sent any more
            Do(async () =>
            {
                if (stops != _stops) return;
                foreach (string c in action.Send) _send(c);
                await Task.Delay(GapMs);
                await ReadInfo();
            });
        }

        public void Stop() { _stop = true; EndVoice(); }

        public async Task Run()
        {
            if (_running) return;
            _running = true;
            try
            {
                while (!_stop)
                {
                    try { await Turn(); }
                    catch (Exception ex) { Log.Swallow(ex); await Task.Delay(1000); }
                    if (!_stop) await Task.Delay(Connected ? 40 : 1000);
                }
            }
            finally { _running = false; }
        }

        internal async Task Turn()
        {
            string why = _notReady();
            // OmniRig shows the radio as lost for a moment after a question it did not answer: a short wait first.
            for (int i = 0; why != null && Connected && i < 10; i++) { await Task.Delay(GapMs * 4); why = _notReady(); }
            if (why != null) { Lost(why); return; }
            // A Stop that could not leave (OmniRig showed the radio as lost just then) goes now, before anything else.
            if (_stopOwed)
            {
                _stopOwed = false;
                if (DateTime.UtcNow - _stoppedAt < TimeSpan.FromSeconds(10)) SendStop("again");
            }
            if (_busy()) { await Task.Delay(300); return; }

            if (!Connected)
            {
                string id = await _ask(Model.IdAsk);
                if (id == null || !Model.IdGood(id)) { Problem = "The " + Model.Name + " does not answer."; Show(); return; }
                Connected = true; Problem = null; _missed = 0; _next = 0;
                await ReadInfo();
                Show();
            }

            if (_pendingOrder.Count > 0)
            {
                string key = _pendingOrder[0];
                int value = _pending[key];
                var item = Model.Find(key);
                bool ok = await Write(item, value);
                // Moved again meanwhile: the newer value goes on the next turn.
                int now;
                if (_pending.TryGetValue(key, out now) && now == value)
                {
                    _pending.Remove(key); _pendingOrder.Remove(key);
                    if (!ok)
                    {
                        await Read(item);                 // back to what the radio really has
                        Tell("The radio did not take: " + item.Name + ".");
                    }
                }
                Show();
                return;
            }
            if (_jobs.Count > 0) { await _jobs.Dequeue()(); Show(); return; }

            await ReadInfo();
            FollowStop();
            await FollowVoice();
            if (!State.Transmitting)
                for (int i = 0; i < 2 && _pendingOrder.Count == 0; i++)
                {
                    var item = NextToRead();
                    if (item != null) await Read(item);
                }
            if (_missed >= 6) { Lost("The " + Model.Name + " does not answer."); return; }
            Show();
        }

        bool Possible(SetupItem item) { return item.Possible == null || item.Possible(State); }

        SetupItem NextToRead()
        {
            for (int i = 0; i < Model.Items.Length; i++)
            {
                var item = Model.Items[_next++ % Model.Items.Length];
                if (item.Polled && item.When(State.Mode) && Possible(item) && !_silentItems.Contains(item.Key + "/" + State.Mode)) return item;
            }
            return null;
        }

        void Lost(string why)
        {
            bool was = Connected || Problem != why;
            if (Playing) Log.Warn("RADIO VOICE  message " + Voice + ": the radio was lost while it played: " + why);
            Connected = false; Problem = why;
            _pending.Clear(); _pendingOrder.Clear(); _jobs.Clear();
            Voice = 0; Repeating = _asked = false; Recording = 0;
            if (was) Show();
        }

        async Task WaitForRadio() { for (int i = 0; i < 10 && _notReady() != null; i++) await Task.Delay(GapMs * 4); }

        async Task<string> Ask(string question)
        {
            await WaitForRadio();
            string a = await _ask(question);
            if (a == null) { _missed++; return null; }
            _missed = 0;
            return a == "?" ? null : a;
        }

        Task ReadInfo() { State.Turn++; return Model.ReadInfo(Ask, State); }

        internal async Task<int?> Read(SetupItem item)
        {
            string mode = State.Mode;
            if (!Possible(item)) return null;
            string a = await Ask(item.AskNow == null ? item.Ask : item.AskNow(State));
            int? v = a == null ? null : item.Read(a, State);
            // One that depends on a switch may be refused only because the switch was turned a moment ago.
            if (a == null && item.Possible == null) _silentItems.Add(item.Key + "/" + mode);
            else _silentItems.Remove(item.Key + "/" + mode);
            if (v.HasValue) _answered.Add(item.Key);
            if (!IsPending(item.Key))
            {
                if (v.HasValue) State.Values[item.Key] = v.Value;
                else State.Values.Remove(item.Key);       // not known is shown as not known
            }
            return v;
        }

        internal async Task<bool> Write(SetupItem item, int value)
        {
            // Never set before it was read once: the answer shows which form of the command this radio uses (FT-891
            // width and shift), and what else goes out in the same command (FT-710 lights).
            if (!_answered.Contains(item.Key)) await Read(item);
            if (!Possible(item)) return false;
            await WaitForRadio();
            foreach (string c in item.Write(value, State)) if (!_send(c)) return false;
            for (int i = 0; i < 3; i++)
            {
                await Task.Delay(i == 0 ? GapMs : GapMs * 3);
                // FT-891: what a width number means depends on NARROW, which the width itself may have changed.
                if (item.Key == "Width" && Model.Find("Narrow") != null && await Read(Model.Find("Narrow")) == null) continue;
                int? now = await Read(item);
                if (now.HasValue && Math.Abs(now.Value - value) <= item.Near)
                {
                    if (!IsPending(item.Key)) State.Values[item.Key] = now.Value;
                    return true;
                }
            }
            return false;
        }

        // ── Setup Profiles ──

        /// <summary>Every setting read from the radio now. Null when it could not be read.</summary>
        public async Task<SetupProfile> Collect(List<string> unread)
        {
            State.Turn = -1;                              // the mode too, now
            await ReadInfo();
            if (!Model.Modes.Contains(State.Mode)) return null;
            var p = new SetupProfile { Radio = Model.Name, Mode = State.Mode };
            foreach (var item in Model.Items)
            {
                if (!item.InProfile || !item.When(State.Mode) || !Possible(item)) continue;
                int? v = await Read(item) ?? await Read(item);
                if (v.HasValue) p.Settings[item.Key] = v.Value;
                else if (!unread.Contains(item.Name)) unread.Add(item.Name);
            }
            return p.Settings.Count == 0 ? null : p;
        }

        /// <summary>Sends a profile. Returns what the radio did not take; null when nothing was sent.</summary>
        public async Task<List<string>> Apply(SetupProfile p)
        {
            State.Turn = -1;
            await ReadInfo();
            if (State.Transmitting) return null;          // never under a transmission

            var refused = new List<string>();
            if (State.Mode != p.Mode)
            {
                foreach (string c in Model.WriteMode(p.Mode, State)) _send(c);
                for (int i = 0; i < 5 && State.Mode != p.Mode; i++) { await Task.Delay(GapMs * 2); State.Turn = -1; await ReadInfo(); }
                // The filters belong to the mode: in the wrong one they would be set wrongly.
                if (State.Mode != p.Mode) return new List<string> { "Mode" };
            }
            foreach (var item in Model.Items)
            {
                int want;
                if (!item.InProfile || !p.Settings.TryGetValue(item.Key, out want) || !item.When(p.Mode) || !Possible(item)) continue;
                // Only what is different is sent.
                if (await Read(item) == want) continue;
                if (!await Write(item, want) && !refused.Contains(item.Name)) refused.Add(item.Name);
            }
            return refused;
        }

        /// <summary>The sideband used on a frequency: LSB below 10 MHz, but USB on 60 m.</summary>
        internal static string SsbFor(long hz) { return hz > 0 && hz < 10000000 && !(hz >= 5000000 && hz < 5500000) ? "LSB" : "USB"; }

        /// <summary>The button beside "The radio is in CW" (his request, 2026-12-30). It stays in SSB afterwards.</summary>
        public void ChangeToSsb()
        {
            Do(async () =>
            {
                if (State.Transmitting) { Tell("The radio is transmitting now."); return; }
                string want = SsbFor(State.FrequencyHz);
                foreach (string c in Model.WriteMode(want, State)) _send(c);
                for (int i = 0; i < 5 && State.Mode != want; i++) { await Task.Delay(GapMs * 2); State.Turn = -1; await ReadInfo(); }
                if (State.Mode != want) Tell("The radio did not change to SSB.");
            });
        }

        // ── The radio's own voice messages ──

        int _pauseSec, _silent, _quiet; bool _heard, _onAir; DateTime _since, _again;
        public int Voice { get; private set; }
        /// <summary>A message plays, waits for its next time, or was asked for a moment ago: the button that started it stops it.</summary>
        public bool Playing { get { return Voice != 0 || _asked; } }
        bool _asked;                                    // Play was pressed, and its turn has not come yet
        public bool Repeating { get; private set; }
        public int Recording { get; private set; }

        public void PlayVoice(int n, bool repeat, int pauseSec)
        {
            if (!Connected || Playing) return;
            int stops = _stops;
            _asked = true; Repeating = repeat;          // at once, so that a quick second press stops it
            Do(() =>
            {
                if (stops != _stops) return Task.CompletedTask;
                _asked = Repeating = false;
                if (!Model.VoiceWhen(State.Mode)) { Tell("Voice messages play only in " + Model.VoiceModesText + "."); return Task.CompletedTask; }
                if (State.Transmitting) { Tell("The radio is transmitting now."); return Task.CompletedTask; }
                Voice = n; Repeating = repeat; _pauseSec = pauseSec;
                StartVoice();
                return Task.CompletedTask;
            });
        }

        void StartVoice()
        {
            _heard = _onAir = false; _silent = _quiet = 0; _since = DateTime.UtcNow; _again = DateTime.MinValue;
            bool sent = _send(Model.PlayVoice(Voice));
            Log.Warn("RADIO VOICE  message " + Voice + (Repeating ? ", repeated" : "") + " on the " + Model.Name + ", " + State.Mode + (sent ? ": sent" : ": NOT sent"));
            if (!sent) { Voice = 0; Repeating = false; }
        }

        // Is the message still going, did it go on the air, and is it time for the next one?
        async Task FollowVoice()
        {
            if (Voice == 0) return;
            if (!Model.VoiceWhen(State.Mode)) { EndVoice(); return; }
            if (_again != DateTime.MinValue)
            {
                // Somebody is transmitting: the pause starts again after it.
                if (State.Transmitting) _again = DateTime.UtcNow.AddSeconds(_pauseSec);
                else if (DateTime.UtcNow >= _again) StartVoice();
                return;
            }
            if (State.Transmitting) _onAir = true;
            if (Model.VoiceAsk == null)
            {
                // Icom has no question for it: the transmitter going on and off is the message.
                _heard = _onAir;
                if (State.Transmitting) { _quiet = 0; return; }
                if (_heard && ++_quiet < 2) return;
            }
            else
            {
                string a = await Ask(Model.VoiceAsk);
                if (Voice == 0) return;                   // stopped while we waited
                bool? playing = a == null ? null : Model.VoicePlaying(a);
                if (playing == null) { if (++_silent >= 5) EndVoice(); return; }
                _silent = 0;
                if (playing == true) { _heard = true; return; }
            }
            if (!_heard && DateTime.UtcNow - _since < TimeSpan.FromSeconds(2)) return;

            if (!_heard) { Tell("Message " + Voice + " did not play. Is it recorded?"); Voice = 0; Repeating = false; }
            else if (!_onAir) { Tell(Model.VoiceSilentHint); Voice = 0; Repeating = false; }
            else if (Repeating) _again = DateTime.UtcNow.AddSeconds(_pauseSec);
            else Voice = 0;
        }

        void EndRecording() { if (Recording != 0) { Recording = 0; _send(Model.StopRecord); } }

        // Only what this window started.
        void EndVoice()
        {
            bool was = Voice != 0;
            Voice = 0; Repeating = false;
            EndRecording();
            if (was) foreach (string c in Model.StopVoice) _send(c);
        }

        /// <summary>The Stop button: the radio back to receive, at once, whatever this window started.</summary>
        public void StopTransmit()
        {
            _stops++;
            Voice = 0; Repeating = _asked = false;
            EndRecording();
            _stoppedAt = DateTime.UtcNow; _stopWatched = true;
            SendStop("");
        }

        // 4X1BQ, 2026-12-29: his IC-7300 went on transmitting after Play and he could not stop it, and the log held nothing about it.
        // So the log now says whether Stop left for the radio, and whether the radio went back to receive.
        DateTime _stoppedAt; bool _stopOwed, _stopWatched;

        void SendStop(string again)
        {
            bool sent = true;
            foreach (string c in Model.StopVoice) sent &= _send(c);
            _stopOwed = !sent;
            Log.Warn("RADIO VOICE  Stop " + again + " on the " + Model.Name + (sent ? ": sent" : ": NOT sent, " + (_notReady() ?? "the radio did not take it")) + " | transmitting=" + State.Transmitting);
        }

        void FollowStop()
        {
            if (!_stopWatched) return;
            double ms = (DateTime.UtcNow - _stoppedAt).TotalMilliseconds;
            if (State.Transmitting && ms < 3000) return;
            _stopWatched = false;
            Log.Warn("RADIO VOICE  after Stop the " + Model.Name + (State.Transmitting ? " is STILL transmitting" : " is on receive") + ", " + (int)ms + " ms");
        }

        public void Record(int n)
        {
            int stops = _stops;
            Do(() =>
            {
                if (stops != _stops) return Task.CompletedTask;
                if (!Model.VoiceWhen(State.Mode)) { Tell("Recording works only in " + Model.VoiceModesText + "."); return Task.CompletedTask; }
                if (_send(Model.RecordVoice(n))) { Recording = n; Tell("Press PTT on the mic once, and speak. Then press Stop rec."); }
                return Task.CompletedTask;
            });
        }

        public void StopRecording()
        {
            if (Recording == 0) return;
            EndRecording();
            Tell("Recording stopped.");
            Show();
        }
    }
}
