using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace HolyLogger
{
    // WHAT EACH RADIO UNDERSTANDS. Every command below was read in the maker's own book (copies in his
    // Downloads\Radio Manuals), the tables on the page itself and not in the text copy, whose columns slip:
    //   FT-891      CAT Operation Reference Book 1909-C and the older 1609-A0
    //   FT-710      CAT Operation Reference, the Japanese edition 2212-B
    //   FTDX10      CAT Operation Reference Manual 2204-D
    //   FTDX101D/MP CAT Operation Reference Manual 1912-D
    //   FT-991A     CAT Operation Reference Book
    //   TS-590S/SG  PC Control Command Reference Guide B5A-0316-00
    //   ID-5100A/E  Full Manual, section 13
    //   IC-7300     Full Manual IC-7300_ENG_FM_12b, section 19
    //   IC-7300MK2  CI-V Reference Guide
    //   IC-7610     CI-V Reference Guide A7380-7EX-4
    // Nothing is copied from another program. None of it has been tried on a real radio yet.
    //
    // The same setting has a different number in each Icom's 1A 05 list, and the Yaesus differ in small things that
    // look the same: starting the tuner is AC002 on the FT-891 and AC003 on the FT-710; the processor is 0/1 on one
    // and 1/2 on the other. So a radio is never "like" another here - each has its own table.
    //
    // NEVER HERE: anything that could cut the link to the computer (CAT speed, CI-V address, echo), switch the radio
    // off, or reset it.
    internal static class RadioSetupModels
    {
        static SetupModel[] _all;
        public static SetupModel[] All { get { return _all ?? (_all = new[] { Ft891(), Ft710(), Ftdx101(), Ftdx10(), Ft991(true), Ft991(false), Ic7300mk2(), Ic7300(), Ic7610(), Id5100(), Ts590() }); } }

        /// <summary>The model for OmniRig's name of a radio, or null. The longer name stands first where two begin the same way: IC7300MK2, FTDX101, FT991A.</summary>
        public static SetupModel For(string rigType)
        {
            string key = RadioName.VoiceModelKey(rigType);
            return All.FirstOrDefault(m => key.StartsWith(m.Key, StringComparison.Ordinal) || (m.OtherKey != null && key.StartsWith(m.OtherKey, StringComparison.Ordinal)));
        }

        // ── modes, by their names ──
        internal static bool IsSsb(string m) { return m == "LSB" || m == "USB"; }
        internal static bool IsSsbOrData(string m) { return m.StartsWith("LSB") || m.StartsWith("USB"); }
        internal static bool IsCw(string m) { return m.StartsWith("CW"); }
        static bool IsAm(string m) { return m == "AM" || m == "AM-N"; }
        static bool IsFm(string m) { return m == "FM" || m == "FM-N"; }

        // ── showing ──
        static string Hz(int v) { return v + " Hz"; }
        static string SignedHz(int v) { return (v > 0 ? "+" : "") + v + " Hz"; }
        static string Percent(int v) { return v + " %"; }
        static string Signed(int v) { return (v > 0 ? "+" : "") + v; }

        static bool Digits(string t) { return t.Length > 0 && t.All(c => c >= '0' && c <= '9'); }

        static SetupItem With(this SetupItem i, Action<SetupItem> change) { change(i); return i; }
        static SetupItem Only(this SetupItem i, Func<string, bool> when) { i.When = when; return i; }
        static SetupItem Tip(this SetupItem i, string tip) { i.Tip = tip; return i; }
        static SetupItem NotSaved(this SetupItem i) { i.InProfile = false; return i; }

        static SetupItem[] Collect(SetupGroup[] groups, SetupItem[] equalizer, params string[] last)
        {
            var all = groups.SelectMany(g => g.Parts).OfType<SetupItem>().Concat(equalizer).ToList();
            // A LEVEL BEFORE ITS SWITCH, so nothing is switched on at the wrong level; and what has to do with the
            // transmitter going on, last.
            int Rank(SetupItem i) { return Array.IndexOf(last, i.Key) + 1; }
            return all.OrderBy(Rank).ToArray();
        }

        // ═══ YAESU ═════════════════════════════════════════════════════════════════════════════════════

        // A command that is letters and a fixed number of digits. add: what the radio writes for our 0.
        static SetupItem Y(SetupKind kind, string key, string name, string head, int digits, int min, int max, int add = 0, string ask = null)
        {
            return new SetupItem
            {
                Key = key, Name = name, Kind = kind, Ask = ask ?? head + ";", Min = min, Max = max,
                Read = (a, s) => a.StartsWith(head, StringComparison.Ordinal) && a.Length == head.Length + digits && Digits(a.Substring(head.Length))
                                 ? int.Parse(a.Substring(head.Length), CultureInfo.InvariantCulture) - add : (int?)null,
                Write = (v, s) => new[] { head + (v + add).ToString(new string('0', digits), CultureInfo.InvariantCulture) + ";" }
            };
        }
        static SetupItem YSlide(string key, string name, string head, int digits, int min, int max) { return Y(SetupKind.Slider, key, name, head, digits, min, max); }
        static SetupItem YSwitch(string key, string name, string head, int digits = 1, int add = 0) { return Y(SetupKind.Switch, key, name, head, digits, 0, 1, add); }
        static SetupItem YChoice(string key, string name, string head, int digits, params string[] choices)
        {
            return Y(SetupKind.Choice, key, name, head, digits, 0, choices.Length - 1).With(i => i.Choices = choices);
        }

        // A menu item with a sign and two digits.
        static SetupItem YSigned(string key, string name, string head, int min, int max)
        {
            return new SetupItem
            {
                Key = key, Name = name, Ask = head + ";", Min = min, Max = max,
                Read = (a, s) => a.StartsWith(head, StringComparison.Ordinal) && a.Length == head.Length + 3 && Digits(a.Substring(head.Length + 1))
                                 ? int.Parse(a.Substring(head.Length + 1), CultureInfo.InvariantCulture) * (a[head.Length] == '-' ? -1 : 1) : (int?)null,
                Write = (v, s) => new[] { head + (v < 0 ? "-" : "+") + Math.Abs(v).ToString("00") + ";" }
            };
        }

        static SetupItem YAgc()
        {
            var i = YChoice("Agc", "AGC", "GT0", 1, "Off", "Fast", "Mid", "Slow", "Auto");
            var read = i.Read;
            i.Read = (a, s) => { int? v = read(a, s); return v > 4 ? 4 : v; };   // 4, 5 and 6 are all AUTO
            return i;
        }

        static SetupItem YTuner()
        {
            var i = YSwitch("Tuner", "Tuner", "AC00");
            i.Ask = "AC;";
            var read = i.Read;
            i.Read = (a, s) => { int? v = read(a, s); return v > 1 ? 1 : v; };   // tuning at this moment
            return i;
        }

        static readonly Dictionary<char, string> YaesuModes = new Dictionary<char, string>
        {
            ['1'] = "LSB", ['2'] = "USB", ['3'] = "CW-U", ['4'] = "FM", ['5'] = "AM", ['6'] = "RTTY-L", ['7'] = "CW-L",
            ['8'] = "DATA-L", ['9'] = "RTTY-U", ['A'] = "DATA-FM", ['B'] = "FM-N", ['C'] = "DATA-U", ['D'] = "AM-N"
        };
        static char YaesuModeCode(Dictionary<char, string> modes, string name) { return modes.First(m => m.Value == name).Key; }

        /// <summary>IF: frequency, clarifier and mode in one answer - the same places on the FT-891 and the FT-710.</summary>
        internal static bool ReadYaesuInfo(string a, SetupState s, Dictionary<char, string> modes)
        {
            if (a == null || a.Length != 27 || !a.StartsWith("IF", StringComparison.Ordinal)) return false;
            long hz; int offset; string mode;
            if (!long.TryParse(a.Substring(5, 9), NumberStyles.None, CultureInfo.InvariantCulture, out hz)) return false;
            if (!int.TryParse(a.Substring(15, 4), NumberStyles.None, CultureInfo.InvariantCulture, out offset)) return false;
            s.FrequencyHz = hz;
            s.TxClarifier = a[20] == '1';
            s.Mode = modes.TryGetValue(a[21], out mode) ? mode : "";
            return true;
        }

        static async Task YaesuInfo(Func<string, Task<string>> ask, SetupState s, Dictionary<char, string> modes)
        {
            ReadYaesuInfo(await ask("IF;"), s, modes);
            string tx = await ask("TX;");
            if (tx != null && tx.Length == 3) s.Transmitting = tx[2] != '0';
            // The FT-710's answer to RM has three more digits after the value.
            string meter = await ask(s.Transmitting ? "RM6;" : "SM0;");
            int v;
            if (meter != null && meter.Length >= 6 && int.TryParse(meter.Substring(3, 3), out v)) s.Meter = v;
        }

        // Yaesu's books give the range only (0 to 255), not where S9 is: these places are close, not exact.
        static readonly int[] YaesuS = { 0, 12, 27, 40, 55, 65, 80, 95, 112, 130 }, YaesuOver = { 150, 172, 190, 220, 240, 255 };
        static string YaesuSignal(int meter)
        {
            int plus = YaesuOver.Count(v => meter >= v) * 10;
            return plus > 0 ? "S9+" + plus : "S" + (YaesuS.Count(v => meter >= v) - 1);
        }
        static MeterScale YaesuSwr() { return new MeterScale { Marks = new[] { new MeterMark(0, 0, "low"), new MeterMark(255, 1, "high") } }; }

        // The clarifier's switch and offset, read from IF on both.
        static SetupItem YClarifier(Func<int, SetupState, string[]> write)
        {
            return new SetupItem
            {
                Key = "Clarifier", Name = "Clarifier", Kind = SetupKind.Switch, Ask = "IF;", Min = 0, Max = 1, InProfile = false, Write = write,
                Read = (a, s) => a.Length == 27 && a.StartsWith("IF", StringComparison.Ordinal) ? (a[19] == '1' ? 1 : 0) : (int?)null
            }.Tip("Moves only the receiver");
        }
        static SetupItem YClarifierHz(Func<int, SetupState, string[]> write)
        {
            return new SetupItem
            {
                Key = "ClarifierHz", Name = "Clarifier", Ask = "IF;", Min = -1200, Max = 1200, OlderMax = 9999, Step = 10, Show = SignedHz, InProfile = false, Write = write,
                Read = (a, s) =>
                {
                    int v;
                    if (a.Length != 27 || !a.StartsWith("IF", StringComparison.Ordinal) || !int.TryParse(a.Substring(15, 4), NumberStyles.None, CultureInfo.InvariantCulture, out v)) return null;
                    return a[14] == '-' ? -v : v;
                }
            };
        }

        // THE MIC EQUALIZER: three parts used without the processor, three more with it. number: the menu item's
        // command for the n-th of the eighteen.
        static SetupItem[] YEqualizer(Func<int, string> number, int minWidth, int minLevel = -20)
        {
            var l = new List<SetupItem>();
            int[] top = { 7, 9, 18 };
            for (int set = 0; set < 2; set++)
                for (int part = 0; part < 3; part++)
                {
                    int n = set * 9 + part * 3, p = part;
                    string key = SetupModel.EqKey(set, part);
                    l.Add(YSlide(key + "Freq", "Equalizer", number(n), 2, 0, top[part]).With(i => i.Show = v => v == 0 ? "Off" : Hz(SetupModel.EqHz(p, v))));
                    l.Add(YSigned(key + "Level", "Equalizer", number(n + 1), minLevel, 10).With(i => i.Show = v => Signed(v) + " dB"));
                    l.Add(YSlide(key + "Width", "Equalizer", number(n + 2), 2, minWidth, 10));
                }
            foreach (var i in l) i.Polled = false;
            return l.ToArray();
        }

        static void YaesuVoice(SetupModel m, Func<string, bool> when, string modes)
        {
            m.VoiceMessages = 5; m.VoiceWhen = when; m.VoiceModesText = modes;
            m.PlayVoice = n => "PB0" + n + ";"; m.VoiceAsk = "PB0;"; m.StopVoice = new[] { "PB00;", "TX0;" };
            m.RecordVoice = n => "LM0" + n + ";"; m.StopRecord = "LM00;";
        }

        // ── FT-891 ─────────────────────────────────────────────────────────────────────────────────────
        //
        // THE TWO EDITIONS OF ITS BOOK DISAGREE on three commands, so the radio's own answer decides which is used:
        //   SH width     1609: SH0 nn;       1909: SH0 on/off nn;
        //   IS shift     1609: IS0 +nnnn;    1909: IS0 on/off +nnnn;
        //   RG RF gain   1609: 000-100       1909: 000-030

        // The SH table: the place in the list is the number the command uses. 0 is "the mode's own width".
        static readonly int[] Ft891Ssb = { 0, 200, 400, 600, 850, 1100, 1350, 1500, 1650, 1800, 1950, 2100, 2200, 2300, 2400, 2500, 2600, 2700, 2800, 2900, 3000, 3200 };
        static readonly int[] Ft891Other = { 0, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500, 800, 1200, 1400, 1700, 2000, 2400, 3000 };
        static int[] Ft891Widths(string mode)
        {
            if (IsSsb(mode)) return Ft891Ssb;
            return IsCw(mode) || mode.StartsWith("RTTY") || mode == "DATA-L" || mode == "DATA-U" ? Ft891Other : new int[0];
        }
        static bool Ft891HasWidth(string m) { return Ft891Widths(m).Length > 0; }

        static int? Ft891WidthOf(int code, string mode, bool narrow)
        {
            var table = Ft891Widths(mode);
            if (table.Length == 0) return null;
            if (code > 0 && code < table.Length) return table[code];
            if (IsSsb(mode)) return narrow ? 1500 : 2400;
            if (IsCw(mode)) return narrow ? 500 : 2400;
            return narrow ? 300 : 500;
        }

        static int Nearest(int[] table, int hz, int from = 1) { return Enumerable.Range(from, table.Length - from).OrderBy(i => Math.Abs(table[i] - hz)).First(); }

        static string[] Ft891WriteWidth(int hz, SetupState s)
        {
            var table = Ft891Widths(s.Mode);
            if (table.Length == 0) return new string[0];
            int code = Nearest(table, hz);
            // NARROW decides which half of the table is open, so it goes first. The last narrow width is in
            // both halves: there NARROW stays as it is.
            int both = IsSsb(s.Mode) ? 1800 : 500;
            var send = new List<string>();
            if (table[code] < both) send.Add("NA01;");
            else if (table[code] > both) send.Add("NA00;");
            send.Add("SH0" + (s.ShortWidth ? "" : "1") + code.ToString("00") + ";");
            return send.ToArray();
        }

        // The FT-991 uses the same two, in the shorter form of the older FT-891 book.
        static SetupItem Ft891Width()
        {
            return new SetupItem
            {
                Key = "Width", Name = "Width, Hz", Kind = SetupKind.Choice, Ask = "SH0;", Min = 50, Max = 3200, When = Ft891HasWidth,
                ChoiceValues = x => Ft891Widths(x).Skip(1).ToArray(), Write = Ft891WriteWidth,
                Read = (a, s) =>
                {
                    if (!a.StartsWith("SH0", StringComparison.Ordinal) || !Digits(a.Substring(3))) return null;
                    string r = a.Substring(3);
                    if (r.Length == 3) { s.ShortWidth = false; if (r[0] == '0') r = "000"; r = r.Substring(1); }
                    else if (r.Length == 2) s.ShortWidth = true;
                    else return null;
                    return Ft891WidthOf(int.Parse(r, CultureInfo.InvariantCulture), s.Mode, s.Get("Narrow") == 1);
                }
            };
        }

        static SetupItem Ft891Shift()
        {
            return new SetupItem
            {
                Key = "Shift", Name = "Shift", Ask = "IS0;", Min = -1200, Max = 1200, Step = 20, Show = SignedHz, When = Ft891HasWidth,
                Read = (a, s) =>
                {
                    if (!a.StartsWith("IS0", StringComparison.Ordinal)) return null;
                    string r = a.Substring(3);
                    bool off = false;
                    if (r.Length == 6) { s.ShortShift = false; off = r[0] == '0'; r = r.Substring(1); }
                    else if (r.Length == 5) s.ShortShift = true;
                    else return null;
                    if (!Digits(r.Substring(1))) return null;
                    return off ? 0 : int.Parse(r.Substring(1), CultureInfo.InvariantCulture) * (r[0] == '-' ? -1 : 1);
                },
                Write = (v, s) =>
                {
                    int hz = (int)Math.Round(v / 20.0) * 20;
                    return new[] { "IS0" + (s.ShortShift ? "" : hz == 0 ? "0" : "1") + (hz < 0 ? "-" : "+") + Math.Abs(hz).ToString("0000") + ";" };
                }
            };
        }

        static SetupModel Ft891()
        {
            SetupItem width = Ft891Width(), shift = Ft891Shift();
            var split = YSwitch("Split", "Split", "ST").NotSaved().Tip("Transmit on the other VFO");
            split.Read = (a, s) => a.Length == 3 && a.StartsWith("ST", StringComparison.Ordinal) && Digits(a.Substring(2)) ? (a[2] == '0' ? 0 : 1) : (int?)null;
            var tunerKind = Y(SetupKind.Slider, "TunerKind", "Tuner", "EX1615", 1, 0, 3).NotSaved();
            // No tuner chosen in the radio's own menu (TUNER SELECT: 0 off, 3 lamp): nothing to tune.
            Func<SetupState, bool> hasTuner = s => s.Get("TunerKind") != 0 && s.Get("TunerKind") != 3 && !s.Transmitting;

            var m = new SetupModel
            {
                Name = "FT-891", Key = "FT891", IdAsk = "ID;", IdGood = a => a == "ID0650",
                Speeds = new[] { 4800, 9600, 19200, 38400 }, FindSpeeds = new[] { 38400, 4800, 19200, 9600 }, SpeedMenus = new[] { "EX0506" },
                Modes = YaesuModes.Values.ToArray(), Signal = YaesuSignal, SignalScale = SetupModel.SMeterScale(YaesuS, YaesuOver), SwrScale = YaesuSwr(),
                ReadInfo = (ask, s) => YaesuInfo(ask, s, YaesuModes),
                WriteMode = (mode, s) => new[] { "MD0" + YaesuModeCode(YaesuModes, mode) + ";" },
                VoiceSilentHint = "The message was not transmitted. On the radio: F, REC SETTING, turn PB on.",
                Equalizer = YEqualizer(n => "EX" + (1501 + n), 1),
                Groups = new[]
                {
                    new SetupGroup { Title = "Receive", Column = 2, Parts = new object[] {
                        YSlide("Volume", "Volume", "AG0", 3, 0, 255).With(i => { i.Step = 5; i.Near = 4; i.Show = v => Percent((int)Math.Round(v * 100 / 255.0)); }),
                        YSlide("RfGain", "RF gain", "RG0", 3, 0, 30).With(i => i.OlderMax = 100),
                        YAgc(),
                        YSwitch("Preamp", "Preamp", "PA0").Tip("Off is better on noisy low bands"),
                        YSwitch("Attenuator", "Attenuator", "RA0").Tip("For very strong signals"),
                        YSlide("BlankerLevel", "Blanker level", "NL0", 3, 0, 10).With(i => i.SwitchedBy = "Blanker"),
                        YSlide("ReductionLevel", "Noise reduction level", "RL0", 2, 1, 15).With(i => i.SwitchedBy = "Reduction"),
                        YSwitch("Blanker", "Noise blanker", "NB0").Tip("For clicks and ignition noise"),
                        YSwitch("Reduction", "Noise reduction", "NR0").Tip("For steady hiss") } },
                    new SetupGroup { Title = "Radio", Column = 1, Parts = new object[] {
                        YClarifierHz((v, s) => v == 0 ? new[] { "RC;" } : new[] { "RC;", (v < 0 ? "RD" : "RU") + Math.Abs(v).ToString("0000") + ";" }),
                        YClarifier((v, s) => new[] { "CF0" + v + "0;" }),
                        new SetupAction { Text = "Clarifier to 0", Send = new[] { "RC;" }, Tip = "Sets the clarifier back to 0" },
                        split,
                        new SetupAction { Text = "Quick split", Send = new[] { "QS;" }, Tip = "Split, by the step set in the radio's menu" },
                        YSwitch("TxListen", "Listen on TX", "TS").NotSaved().Tip("Listen on the transmit frequency while in split"),
                        new SetupAction { Text = "Swap A / B", Send = new[] { "SV;" }, Tip = "Changes between the two VFOs" },
                        new SetupAction { Text = "Quick save", Send = new[] { "QI;" }, Tip = "Keeps this frequency in the radio's quick memory" },
                        new SetupAction { Text = "Quick recall", Send = new[] { "QR;" }, Tip = "Goes to the radio's quick memory" },
                        YSwitch("Lock", "Lock the dial", "LK").NotSaved().Tip("The radio's dial does nothing while this is on"),
                        YSlide("Light", "Radio light", "EX0202", 2, 1, 15) } },
                    new SetupGroup { Title = "Filters", Column = 1, Parts = new object[] {
                        YSwitch("Narrow", "Narrow", "NA0").Only(Ft891HasWidth).Tip("The radio's narrow filter"),
                        new SetupAction { Text = "Shift to 0", Sets = new Dictionary<string, int> { ["Shift"] = 0 }, Tip = "Shift off" },
                        width, shift,
                        YSlide("NotchFreq", "Notch frequency", "BP01", 3, 1, 320).With(i => i.Show = v => Hz(v * 10)),
                        YSlide("ContourFreq", "Contour frequency", "CO01", 4, 10, 3200).With(i => { i.Step = 10; i.Show = Hz; }),
                        YSwitch("AutoNotch", "Auto notch", "BC0").Tip("Takes out whistles by itself"),
                        YSwitch("Notch", "Notch", "BP00", 3).Tip("Takes out one tone, at the frequency above"),
                        YSwitch("Contour", "Contour", "CO00", 4).Tip("Softens or lifts one part of the sound") } },
                    new SetupGroup { Title = "CW", Column = 3, Parts = new object[] {
                        YSlide("CwSpeed", "Speed", "KS", 3, 4, 60).With(i => i.Show = v => v + " WPM"),
                        YSlide("CwPitch", "Pitch", "KP", 2, 0, 75).With(i => i.Show = v => Hz(300 + v * 10)),
                        YSlide("PeakFreq", "Peak filter tone", "CO03", 4, 0, 50).Only(IsCw).With(i => i.Show = v => SignedHz(v * 10 - 250)),
                        YSwitch("Keyer", "Keyer", "KR").Tip("The radio's own keyer"),
                        YSwitch("BreakIn", "Break-in", "BI").Tip("Must be on for CW to go out"),
                        YSwitch("Peak", "Peak filter", "CO02", 4).Only(IsCw).Tip("Lifts one tone. CW only"),
                        new SetupAction { Text = "Zero in", Send = new[] { "ZI;" }, Tip = "Tunes the station to your pitch. CW only", When = s => IsCw(s.Mode) } } },
                    new SetupGroup { Title = "Transmit", Column = 0, Parts = new object[] {
                        YSlide("Power", "Power", "PC", 3, 5, 100).With(i => i.Show = v => v + " W"),
                        YSlide("MicGain", "Mic gain", "MG", 3, 0, 100).Only(x => !IsCw(x)),
                        YSlide("ProcessorLevel", "Processor level", "PL", 3, 0, 100).Only(IsSsb),
                        YSwitch("Processor", "Processor", "PR0").Only(IsSsb).Tip("Speech processor. SSB only"),
                        YSwitch("Equalizer", "Equalizer", "PR1").Only(x => IsSsb(x) || IsAm(x)).Tip("The mic equalizer"),
                        YChoice("TxWidth", "SSB TX width, Hz", "EX1109", 1, "100 - 3000", "100 - 2900", "200 - 2800", "300 - 2700", "400 - 2600"),
                        YSlide("MonitorLevel", "Monitor level", "ML1", 3, 0, 100),
                        YSwitch("Monitor", "Monitor", "ML0", 3).Tip("Hear your own transmission"),
                        YSlide("VoxGain", "VOX gain", "VG", 3, 0, 100),
                        YSwitch("Vox", "VOX", "VX").Tip("The radio transmits when you speak"),
                        YTuner().Tip("An outside antenna tuner"),
                        new SetupAction { Text = "Tune now", Send = new[] { "AC002;" }, Transmits = true, When = hasTuner,
                                          Tip = "TRANSMITS. Starts an outside antenna tuner, such as the FC-50" } } },
                }
            };
            m.Items = Collect(m.Groups, m.Equalizer, "Power", "Tuner", "Vox").Concat(new[] { tunerKind }).ToArray();
            YaesuVoice(m, x => IsSsb(x) || IsAm(x), "SSB or AM");
            return m;
        }

        // ── FT-710 ─────────────────────────────────────────────────────────────────────────────────────

        static readonly Dictionary<char, string> Ft710Modes = new Dictionary<char, string>(YaesuModes) { ['E'] = "PSK", ['F'] = "DATA-FM-N" };
        static readonly int[] Ft710Ssb = { 0, 300, 400, 600, 850, 1100, 1200, 1500, 1650, 1800, 1950, 2100, 2250, 2400, 2450, 2500, 2600, 2700, 2800, 2900, 3000, 3200, 3500, 4000 };
        static readonly int[] Ft710Other = { 0, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600, 800, 1200, 1400, 1700, 2000, 2400, 3000, 3200, 3500, 4000 };
        static int[] Ft710Widths(string mode)
        {
            if (IsSsb(mode)) return Ft710Ssb;
            return IsCw(mode) || mode.StartsWith("RTTY") || mode == "DATA-L" || mode == "DATA-U" || mode == "PSK" ? Ft710Other : new int[0];
        }
        static bool Ft710HasWidth(string m) { return Ft710Widths(m).Length > 0; }

        // The delays of VOX and break-in: 30, 50, 100 ... 300 in 50s, then up to 3000 ms in 100s.
        static string Ft710Delay(int v) { return (v == 0 ? 30 : v < 6 ? v * 50 : (v - 3) * 100) + " ms"; }

        static SetupModel Ft710()
        {
            var width = new SetupItem
            {
                Key = "Width", Name = "Width, Hz", Kind = SetupKind.Choice, Ask = "SH0;", Min = 50, Max = 4000, When = Ft710HasWidth,
                ChoiceValues = x => Ft710Widths(x).Skip(1).ToArray(),
                Read = (a, s) =>
                {
                    int code; var table = Ft710Widths(s.Mode);
                    return a.Length == 6 && a.StartsWith("SH0", StringComparison.Ordinal) && int.TryParse(a.Substring(4), out code) && code > 0 && code < table.Length ? table[code] : (int?)null;
                },
                Write = (v, s) => Ft710HasWidth(s.Mode) ? new[] { "SH00" + Nearest(Ft710Widths(s.Mode), v).ToString("00") + ";" } : new string[0]
            };
            var shift = new SetupItem
            {
                Key = "Shift", Name = "Shift", Ask = "IS0;", Min = -1200, Max = 1200, Step = 20, Show = SignedHz, When = Ft710HasWidth,
                Read = (a, s) => a.Length == 9 && a.StartsWith("IS0", StringComparison.Ordinal) && Digits(a.Substring(5)) ? int.Parse(a.Substring(5), CultureInfo.InvariantCulture) * (a[4] == '-' ? -1 : 1) : (int?)null,
                Write = (v, s) => { int hz = (int)Math.Round(v / 20.0) * 20; return new[] { "IS00" + (hz < 0 ? "-" : "+") + Math.Abs(hz).ToString("0000") + ";" }; }
            };
            // DA: contrast, brightness and LED go out together, so the other two are sent back as they were.
            var light = new SetupItem
            {
                Key = "Light", Name = "Radio light", Ask = "DA;", Min = 0, Max = 20,
                Read = (a, s) => { if (a.Length != 10 || !a.StartsWith("DA", StringComparison.Ordinal) || !Digits(a.Substring(2))) return null; s.Dimmer = a; return int.Parse(a.Substring(6, 2), CultureInfo.InvariantCulture); },
                Write = (v, s) => s.Dimmer == null ? new string[0] : new[] { s.Dimmer.Substring(0, 6) + v.ToString("00") + s.Dimmer.Substring(8) + ";" }
            };

            var m = new SetupModel
            {
                Name = "FT-710", Key = "FT710", IdAsk = "ID;", IdGood = a => a == "ID0800",
                Speeds = SetupModel.YaesuSpeeds, FindSpeeds = new[] { 38400, 115200, 4800, 19200, 9600 }, SpeedMenus = new[] { "EX030105", "EX030108", "EX030110" },
                Modes = Ft710Modes.Values.ToArray(), Signal = YaesuSignal, SignalScale = SetupModel.SMeterScale(YaesuS, YaesuOver), SwrScale = YaesuSwr(),
                ReadInfo = (ask, s) => YaesuInfo(ask, s, Ft710Modes),
                WriteMode = (mode, s) => new[] { "MD0" + YaesuModeCode(Ft710Modes, mode) + ";" },
                VoiceSilentHint = "The message played but was not transmitted.",
                Equalizer = YEqualizer(n => "EX0303" + (2 + n).ToString("00"), 0),
                Groups = new[]
                {
                    new SetupGroup { Title = "Receive", Column = 2, Parts = new object[] {
                        YSlide("Volume", "Volume", "AG0", 3, 0, 255).With(i => { i.Step = 5; i.Near = 4; i.Show = v => Percent((int)Math.Round(v * 100 / 255.0)); }),
                        YSlide("RfGain", "RF gain", "RG0", 3, 0, 255).With(i => { i.Step = 5; i.Near = 4; i.Show = v => Percent((int)Math.Round(v * 100 / 255.0)); }),
                        YAgc(),
                        YChoice("Preamp", "Preamp", "PA0", 1, "Off", "1", "2").Tip("Off is better on noisy low bands"),
                        YChoice("Attenuator", "Attenuator, dB", "RA0", 1, "Off", "6", "12", "18").Tip("For very strong signals"),
                        YSlide("BlankerLevel", "Blanker level", "NL0", 3, 0, 10).With(i => i.SwitchedBy = "Blanker"),
                        YSlide("ReductionLevel", "Noise reduction level", "RL0", 2, 1, 15).With(i => i.SwitchedBy = "Reduction"),
                        YSwitch("Blanker", "Noise blanker", "NB0").Tip("For clicks and ignition noise"),
                        YSwitch("Reduction", "Noise reduction", "NR0").Tip("For steady hiss") } },
                    new SetupGroup { Title = "Radio", Column = 1, Parts = new object[] {
                        YClarifierHz((v, s) => new[] { "CF001" + (v < 0 ? "-" : "+") + Math.Abs(v).ToString("0000") + ";" }),
                        YClarifier((v, s) => new[] { "CF000" + v + (s.TxClarifier ? "1" : "0") + "000;" }),
                        new SetupAction { Text = "Clarifier to 0", Sets = new Dictionary<string, int> { ["ClarifierHz"] = 0 }, Tip = "Sets the clarifier back to 0" },
                        YSwitch("Split", "Split", "ST").NotSaved().Tip("Transmit on the other VFO"),
                        new SetupAction { Text = "Swap A / B", Send = new[] { "SV;" }, Tip = "Changes between the two VFOs" },
                        YSwitch("TxListen", "Listen on TX", "TS").NotSaved().Tip("Listen on the transmit frequency while in split"),
                        YSwitch("Lock", "Lock the dial", "LK").NotSaved().Tip("The radio's dial does nothing while this is on"),
                        new SetupAction { Text = "Quick save", Send = new[] { "QI;" }, Tip = "Keeps this frequency in the radio's quick memory" },
                        new SetupAction { Text = "Quick recall", Send = new[] { "QR;" }, Tip = "Goes to the radio's quick memory" },
                        light } },
                    new SetupGroup { Title = "Filters", Column = 1, Parts = new object[] {
                        YSwitch("Narrow", "Narrow", "NA0").Only(Ft710HasWidth).Tip("The radio's narrow filter"),
                        new SetupAction { Text = "Shift to 0", Sets = new Dictionary<string, int> { ["Shift"] = 0 }, Tip = "Shift off" },
                        width, shift,
                        YSlide("NotchFreq", "Notch frequency", "BP01", 3, 1, 320).With(i => i.Show = v => Hz(v * 10)),
                        YSlide("ContourFreq", "Contour frequency", "CO01", 4, 10, 3200).With(i => { i.Step = 10; i.Show = Hz; }),
                        YSwitch("AutoNotch", "Auto notch", "BC0").Tip("Takes out whistles by itself"),
                        YSwitch("Notch", "Notch", "BP00", 3).Tip("Takes out one tone, at the frequency above"),
                        YSwitch("Contour", "Contour", "CO00", 4).Tip("Softens or lifts one part of the sound") } },
                    new SetupGroup { Title = "CW", Column = 3, Parts = new object[] {
                        YSlide("CwSpeed", "Speed", "KS", 3, 4, 60).With(i => i.Show = v => v + " WPM"),
                        YSlide("CwPitch", "Pitch", "KP", 2, 0, 75).With(i => i.Show = v => Hz(300 + v * 10)),
                        YSlide("BreakInDelay", "Break-in delay", "SD", 2, 0, 33).With(i => i.Show = Ft710Delay),
                        YSlide("PeakFreq", "Peak filter tone", "CO03", 4, 0, 50).Only(IsCw).With(i => i.Show = v => SignedHz(v * 10 - 250)),
                        YSwitch("Keyer", "Keyer", "KR").Tip("The radio's own keyer"),
                        YSwitch("BreakIn", "Break-in", "BI").Tip("Must be on for CW to go out"),
                        YSwitch("Peak", "Peak filter", "CO02", 4).Only(IsCw).Tip("Lifts one tone. CW only"),
                        new SetupAction { Text = "Zero in", Send = new[] { "ZI0;" }, Tip = "Tunes the station to your pitch. CW only", When = s => IsCw(s.Mode) } } },
                    new SetupGroup { Title = "Transmit", Column = 0, Parts = new object[] {
                        YSlide("Power", "Power", "PC", 3, 5, 100).With(i => i.Show = v => v + " W"),
                        YSlide("MicGain", "Mic gain", "MG", 3, 0, 100).Only(x => !IsCw(x)),
                        YSlide("AmcLevel", "AMC level", "AO", 3, 1, 100).Only(x => !IsCw(x)),
                        YSlide("ProcessorLevel", "Processor level", "PL", 3, 1, 100).Only(IsSsb),
                        YSwitch("Processor", "Processor", "PR0", 1, 1).Only(IsSsb).Tip("Speech processor. SSB only"),
                        YSwitch("Equalizer", "Equalizer", "PR1", 1, 1).Only(x => IsSsb(x) || IsAm(x)).Tip("The mic equalizer"),
                        YChoice("TxWidth", "SSB TX width, Hz", "EX010113", 1, "50 - 3050", "100 - 2900", "200 - 2800", "300 - 2700", "400 - 2600"),
                        YSlide("MonitorLevel", "Monitor level", "ML1", 3, 0, 100),
                        YSwitch("Monitor", "Monitor", "ML0", 3).Tip("Hear your own transmission"),
                        YSlide("VoxGain", "VOX gain", "VG", 3, 0, 100),
                        YSlide("VoxDelay", "VOX delay", "VD", 2, 0, 33).With(i => i.Show = Ft710Delay),
                        YSwitch("Vox", "VOX", "VX").Tip("The radio transmits when you speak"),
                        YTuner().Tip("The antenna tuner"),
                        new SetupAction { Text = "Tune now", Send = new[] { "AC003;" }, Transmits = true, When = s => !s.Transmitting, Tip = "TRANSMITS. Starts the antenna tuner" } } },
                }
            };
            m.Items = Collect(m.Groups, m.Equalizer, "Power", "Tuner", "Vox");
            YaesuVoice(m, x => IsSsb(x) || IsAm(x) || IsFm(x), "SSB, AM or FM");
            return m;
        }

        // ── FTDX10, FTDX101, FT-991 ───────────────────────────────────────────────────────────────────
        //
        // Much is the same on the three; what is different is in YaesuBook, and each value was read in that radio's own book.
        // VOX DELAY IS LEFT OUT ON THE TWO FTDX: their books draw four digits for VD and list two-digit values, so what
        // would be sent is not known.

        sealed class YaesuBook
        {
            public string Name, Key; public string[] Ids, SpeedMenus = new string[0];
            public Dictionary<char, string> Modes;
            public SetupItem Width, Shift, Light, Roofing, Attenuator, Squelch, Split, TxListen, Lock, BreakInDelay, AmcLevel, AntiVox, VoxDelay, TxWidth;
            public SetupItem[] Equalizer = new SetupItem[0];
            public Func<int, SetupState, string[]> ClarifierHz, Clarifier;
            public string ZeroIn = "ZI;", Swap = "Swap A / B", SwapTip = "Changes between the two VFOs";
            public int MorePower;                         // a stronger version of the same radio
        }

        // FTDX101 and FT-991: cleared, then moved from 0; the switch is a command of its own.
        static string[] YOldClarifierHz(int v, SetupState s) { return v == 0 ? new[] { "RC;" } : new[] { "RC;", (v < 0 ? "RD" : "RU") + Math.Abs(v).ToString("0000") + ";" }; }
        static string[] YOldClarifier(int v, SetupState s) { return new[] { "RT" + v + ";" }; }

        // SH0 0 nn, by each radio's own table.
        static SetupItem YWidth(int[] ssb, int[] other)
        {
            Func<string, int[]> table = m => IsSsb(m) ? ssb : Ft710HasWidth(m) ? other : new int[0];
            return new SetupItem
            {
                Key = "Width", Name = "Width, Hz", Kind = SetupKind.Choice, Ask = "SH0;", Min = 50, Max = ssb.Last(), When = Ft710HasWidth,
                ChoiceValues = x => table(x).Skip(1).ToArray(),
                // 00 is the default of the roofing filter in use: its width is not told.
                Read = (a, s) =>
                {
                    int code; var t = table(s.Mode);
                    return a.Length == 6 && a.StartsWith("SH0", StringComparison.Ordinal) && int.TryParse(a.Substring(4), out code) && code > 0 && code < t.Length ? t[code] : (int?)null;
                },
                Write = (v, s) => Ft710HasWidth(s.Mode) ? new[] { "SH00" + Nearest(table(s.Mode), v).ToString("00") + ";" } : new string[0]
            };
        }
        static readonly int[] FtdxOther = { 0, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600, 800, 1200, 1400, 1700, 2000, 2400, 3000 };
        static readonly int[] Ftdx101Ssb = { 0, 300, 400, 600, 850, 1100, 1200, 1500, 1650, 1800, 1950, 2100, 2200, 2300, 2400, 2500, 2600, 2700, 2800, 2900, 3000, 3200 };

        static SetupItem YShift()
        {
            return new SetupItem
            {
                Key = "Shift", Name = "Shift", Ask = "IS0;", Min = -1200, Max = 1200, Step = 20, Show = SignedHz, When = Ft710HasWidth,
                Read = (a, s) => a.Length == 9 && a.StartsWith("IS0", StringComparison.Ordinal) && Digits(a.Substring(5)) ? int.Parse(a.Substring(5), CultureInfo.InvariantCulture) * (a[4] == '-' ? -1 : 1) : (int?)null,
                Write = (v, s) => { int hz = (int)Math.Round(v / 20.0) * 20; return new[] { "IS00" + (hz < 0 ? "-" : "+") + Math.Abs(hz).ToString("0000") + ";" }; }
            };
        }

        // DA: the screen's light goes out together with the lamps', so the rest is sent back as it was.
        static SetupItem YLight(int digits, int max)
        {
            return new SetupItem
            {
                Key = "Light", Name = "Radio light", Ask = "DA;", Min = 0, Max = max,
                Read = (a, s) => { if (a.Length != 2 + digits || !a.StartsWith("DA", StringComparison.Ordinal) || !Digits(a.Substring(2))) return null; s.Dimmer = a; return int.Parse(a.Substring(6, 2), CultureInfo.InvariantCulture); },
                Write = (v, s) => s.Dimmer == null ? new string[0] : new[] { s.Dimmer.Substring(0, 6) + v.ToString("00") + s.Dimmer.Substring(8) + ";" }
            };
        }

        // RF: set with 1 to 5, answered with 6 to A. codes: the numbers this radio has.
        static SetupItem YRoofing(string codes, params string[] names)
        {
            return new SetupItem
            {
                Key = "Roofing", Name = "Roofing filter", Kind = SetupKind.Choice, Choices = names, Ask = "RF0;", Min = 0, Max = names.Length - 1, When = Ft710HasWidth,
                Tip = "The filter before the receiver. Some are options, and may not be in your radio",
                Read = (a, s) =>
                {
                    int i = a.Length == 4 && a.StartsWith("RF0", StringComparison.Ordinal) ? "6789A".IndexOf(a[3]) : -1;
                    i = i < 0 ? -1 : codes.IndexOf((char)('1' + i));
                    return i < 0 ? (int?)null : i;
                },
                Write = (v, s) => new[] { "RF0" + codes[v] + ";" }
            };
        }

        static SetupItem YSplit(string ask, Func<int, string> write)
        {
            return new SetupItem
            {
                Key = "Split", Name = "Split", Kind = SetupKind.Switch, Ask = ask + ";", Min = 0, Max = 1, InProfile = false, Tip = "Transmit on the other VFO",
                Read = (a, s) => a.Length == 3 && a.StartsWith(ask, StringComparison.Ordinal) && Digits(a.Substring(2)) ? (a[2] == '0' ? 0 : 1) : (int?)null,
                Write = (v, s) => new[] { write(v) }
            };
        }

        static SetupItem YMs(string key, string name, string head) { return YSlide(key, name, head, 4, 30, 3000).With(i => { i.Step = 10; i.Show = v => v + " ms"; }); }

        static SetupModel YaesuModel(YaesuBook b)
        {
            Func<object[], object[]> have = parts => parts.Where(p => p != null).ToArray();
            var m = new SetupModel
            {
                Name = b.Name, Key = b.Key, IdAsk = "ID;", IdGood = a => b.Ids.Contains(a),
                Speeds = new[] { 4800, 9600, 19200, 38400 }, FindSpeeds = new[] { 38400, 4800, 19200, 9600 }, SpeedMenus = b.SpeedMenus,
                Modes = b.Modes.Values.ToArray(), Signal = YaesuSignal, SignalScale = SetupModel.SMeterScale(YaesuS, YaesuOver), SwrScale = YaesuSwr(),
                ReadInfo = (ask, s) => YaesuInfo(ask, s, b.Modes),
                WriteMode = (mode, s) => new[] { "MD0" + YaesuModeCode(b.Modes, mode) + ";" },
                VoiceSilentHint = "The message played but was not transmitted.",
                Equalizer = b.Equalizer,
                Groups = new[]
                {
                    new SetupGroup { Title = "Receive", Column = 2, Parts = have(new object[] {
                        YSlide("Volume", "Volume", "AG0", 3, 0, 255).With(i => { i.Step = 5; i.Near = 4; i.Show = v => Percent((int)Math.Round(v * 100 / 255.0)); }),
                        YSlide("RfGain", "RF gain", "RG0", 3, 0, 255).With(i => { i.Step = 5; i.Near = 4; i.Show = v => Percent((int)Math.Round(v * 100 / 255.0)); }),
                        b.Squelch,
                        YAgc(),
                        YChoice("Preamp", "Preamp", "PA0", 1, "Off", "1", "2").Tip("Off is better on noisy low bands"),
                        b.Attenuator,
                        YSlide("BlankerLevel", "Blanker level", "NL0", 3, 0, 10).With(i => i.SwitchedBy = "Blanker"),
                        YSlide("ReductionLevel", "Noise reduction level", "RL0", 2, 1, 15).With(i => i.SwitchedBy = "Reduction"),
                        YSwitch("Blanker", "Noise blanker", "NB0").Tip("For clicks and ignition noise"),
                        YSwitch("Reduction", "Noise reduction", "NR0").Tip("For steady hiss") }) },
                    new SetupGroup { Title = "Radio", Column = 1, Parts = have(new object[] {
                        YClarifierHz(b.ClarifierHz), YClarifier(b.Clarifier),
                        new SetupAction { Text = "Clarifier to 0", Send = new[] { "RC;" }, Tip = "Sets the clarifier back to 0" },
                        b.Split,
                        new SetupAction { Text = "Quick split", Send = new[] { "QS;" }, Tip = "Split, by the step set in the radio's menu" },
                        new SetupAction { Text = b.Swap, Send = new[] { "SV;" }, Tip = b.SwapTip },
                        b.TxListen, b.Lock,
                        new SetupAction { Text = "Quick save", Send = new[] { "QI;" }, Tip = "Keeps this frequency in the radio's quick memory" },
                        new SetupAction { Text = "Quick recall", Send = new[] { "QR;" }, Tip = "Goes to the radio's quick memory" },
                        b.Light }) },
                    new SetupGroup { Title = "Filters", Column = 1, Parts = have(new object[] {
                        YSwitch("Narrow", "Narrow", "NA0").Only(Ft710HasWidth).Tip("The radio's narrow filter"),
                        new SetupAction { Text = "Shift to 0", Sets = new Dictionary<string, int> { ["Shift"] = 0 }, Tip = "Shift off" },
                        b.Roofing, b.Width, b.Shift,
                        YSlide("NotchFreq", "Notch frequency", "BP01", 3, 1, 320).With(i => i.Show = v => Hz(v * 10)),
                        YSlide("ContourFreq", "Contour frequency", "CO01", 4, 10, 3200).With(i => { i.Step = 10; i.Show = Hz; }),
                        YSwitch("AutoNotch", "Auto notch", "BC0").Tip("Takes out whistles by itself"),
                        YSwitch("Notch", "Notch", "BP00", 3).Tip("Takes out one tone, at the frequency above"),
                        YSwitch("Contour", "Contour", "CO00", 4).Tip("Softens or lifts one part of the sound") }) },
                    new SetupGroup { Title = "CW", Column = 3, Parts = have(new object[] {
                        YSlide("CwSpeed", "Speed", "KS", 3, 4, 60).With(i => i.Show = v => v + " WPM"),
                        YSlide("CwPitch", "Pitch", "KP", 2, 0, 75).With(i => i.Show = v => Hz(300 + v * 10)),
                        b.BreakInDelay,
                        YSlide("PeakFreq", "Peak filter tone", "CO03", 4, 0, 50).Only(IsCw).With(i => i.Show = v => SignedHz(v * 10 - 250)),
                        YSwitch("Keyer", "Keyer", "KR").Tip("The radio's own keyer"),
                        YSwitch("BreakIn", "Break-in", "BI").Tip("Must be on for CW to go out"),
                        YSwitch("Peak", "Peak filter", "CO02", 4).Only(IsCw).Tip("Lifts one tone. CW only"),
                        new SetupAction { Text = "Zero in", Send = new[] { b.ZeroIn }, Tip = "Tunes the station to your pitch. CW only", When = s => IsCw(s.Mode) } }) },
                    new SetupGroup { Title = "Transmit", Column = 0, Parts = have(new object[] {
                        YSlide("Power", "Power", "PC", 3, 5, 100).With(i => { i.OlderMax = b.MorePower; i.Show = v => v + " W"; }),
                        YSlide("MicGain", "Mic gain", "MG", 3, 0, 100).Only(x => !IsCw(x)),
                        b.AmcLevel,
                        YSlide("ProcessorLevel", "Processor level", "PL", 3, 0, 100).Only(IsSsb),
                        YSwitch("Processor", "Processor", "PR0", 1, 1).Only(IsSsb).Tip("Speech processor. SSB only"),
                        YSwitch("Equalizer", "Equalizer", "PR1", 1, 1).Only(x => IsSsb(x) || IsAm(x)).Tip("The mic equalizer"),
                        b.TxWidth,
                        YSlide("MonitorLevel", "Monitor level", "ML1", 3, 0, 100),
                        YSwitch("Monitor", "Monitor", "ML0", 3).Tip("Hear your own transmission"),
                        YSlide("VoxGain", "VOX gain", "VG", 3, 0, 100), b.AntiVox, b.VoxDelay,
                        YSwitch("Vox", "VOX", "VX").Tip("The radio transmits when you speak"),
                        YTuner().Tip("The antenna tuner"),
                        new SetupAction { Text = "Tune now", Send = new[] { "AC002;" }, Transmits = true, When = s => !s.Transmitting, Tip = "TRANSMITS. Starts the antenna tuner" } }) },
                }
            };
            m.Items = Collect(m.Groups, m.Equalizer, "Power", "Tuner", "Vox");
            YaesuVoice(m, x => IsSsb(x) || IsAm(x) || IsFm(x), "SSB, AM or FM");
            return m;
        }

        static SetupItem YAttenuator3() { return YChoice("Attenuator", "Attenuator, dB", "RA0", 1, "Off", "6", "12", "18").Tip("For very strong signals"); }
        static SetupItem YLock() { return YSwitch("Lock", "Lock the dial", "LK").NotSaved().Tip("The radio's dial does nothing while this is on"); }
        static SetupItem YTxListen() { return YSwitch("TxListen", "Listen on TX", "TS").NotSaved().Tip("Listen on the transmit frequency while in split"); }

        static SetupModel Ftdx10()
        {
            return YaesuModel(new YaesuBook
            {
                Name = "FTDX10", Key = "FTDX10", Ids = new[] { "ID0761" }, SpeedMenus = new[] { "EX030108", "EX030106" }, Modes = Ft710Modes,   // CAT RATE (USB), 232C RATE
                Width = YWidth(Ft710Ssb, FtdxOther), Shift = YShift(), Light = YLight(8, 20), Attenuator = YAttenuator3(),
                Roofing = YRoofing("1245", "12 kHz", "3 kHz", "500 Hz", "300 Hz"),
                Split = YSplit("ST", v => "ST" + v + ";"), TxListen = YTxListen(), Lock = YLock(), ZeroIn = "ZI0;",
                ClarifierHz = (v, s) => new[] { "CF001" + (v < 0 ? "-" : "+") + Math.Abs(v).ToString("0000") + ";" },
                Clarifier = (v, s) => new[] { "CF000" + v + (s.TxClarifier ? "1" : "0") + "000;" },
                BreakInDelay = YSlide("BreakInDelay", "Break-in delay", "SD", 2, 0, 33).With(i => i.Show = Ft710Delay),
                AmcLevel = YSlide("AmcLevel", "AMC level", "AO", 3, 1, 100).Only(x => !IsCw(x)),
                AntiVox = YSlide("AntiVox", "Anti VOX", "AV", 3, 1, 100),
                TxWidth = YChoice("TxWidth", "SSB TX width, Hz", "EX010112", 1, "50 - 3050", "100 - 2900", "200 - 2800", "300 - 2700", "400 - 2600"),
                Equalizer = YEqualizer(n => "EX0303" + (2 + n).ToString("00"), 1)
            });
        }

        // TWO RECEIVERS. Everything here is of the MAIN one (0 after the command), whose frequency and mode are shown.
        // Its book has no TS (listen on TX) and no command for the anti VOX.
        static SetupModel Ftdx101()
        {
            var dial = YLock();
            // 0/1 the MAIN dial alone, 2/3 the SUB one, 4 to 7 both: MAIN is locked at 5 and 7.
            dial.Read = (a, s) => a.Length == 3 && a.StartsWith("LK", StringComparison.Ordinal) && "014567".IndexOf(a[2]) >= 0 ? (a[2] - '0') % 2 : (int?)null;
            return YaesuModel(new YaesuBook
            {
                Name = "FTDX101", Key = "FTDX101", Ids = new[] { "ID0681", "ID0682" }, SpeedMenus = new[] { "EX030111", "EX030109" }, Modes = Ft710Modes,
                MorePower = 200,                          // the MP. OmniRig has one name for both, and only an MP answers more than 100
                Width = YWidth(Ftdx101Ssb, FtdxOther), Shift = YShift(), Light = YLight(8, 20), Attenuator = YAttenuator3(),
                Roofing = YRoofing("12345", "12 kHz", "3 kHz", "1.2 kHz", "600 Hz", "300 Hz"),
                Split = YSplit("ST", v => "ST" + v + ";"), Lock = dial, Swap = "Swap MAIN / SUB", SwapTip = "Changes between the two receivers",
                ClarifierHz = YOldClarifierHz, Clarifier = YOldClarifier,
                BreakInDelay = YMs("BreakInDelay", "Break-in delay", "SD"),
                AmcLevel = YSlide("AmcLevel", "AMC level", "AO", 3, 1, 100).Only(x => !IsCw(x)),
                TxWidth = YChoice("TxWidth", "SSB TX width, Hz", "EX010110", 1, "50 - 3050", "100 - 2900", "200 - 2800", "300 - 2700", "400 - 2600"),
                Equalizer = YEqualizer(n => "EX0303" + (3 + n).ToString("00"), 1, -10)
            });
        }

        // THE FT-991A, AND THE OLDER FT-991. Only the A's book was found, and menu numbers move between versions, so the
        // FT-991 gets nothing that lives in a numbered menu (EX). OmniRig and Hamlib call an A also "FT-991": that name takes both.
        static readonly Dictionary<char, string> Ft991Modes = new Dictionary<char, string>(YaesuModes) { ['E'] = "C4FM" };
        static SetupModel Ft991(bool a)
        {
            var b = new YaesuBook
            {
                Name = a ? "FT-991A" : "FT-991", Key = a ? "FT991A" : "FT991", Ids = a ? new[] { "ID0670" } : new[] { "ID0570", "ID0670" }, Modes = Ft991Modes,
                Width = Ft891Width(), Shift = Ft891Shift(), Light = YLight(6, 15),
                Attenuator = YSwitch("Attenuator", "Attenuator", "RA0").Tip("For very strong signals"),
                Squelch = YSlide("Squelch", "Squelch", "SQ0", 3, 0, 100),
                Split = YSplit("FT", v => v == 0 ? "FT2;" : "FT3;"), TxListen = YTxListen(), Lock = YLock(),   // FT: which VFO transmits. Set 2/3, answered 0/1
                ClarifierHz = YOldClarifierHz, Clarifier = YOldClarifier,
                BreakInDelay = YMs("BreakInDelay", "Break-in delay", "SD"), VoxDelay = YMs("VoxDelay", "VOX delay", "VD")
            };
            if (a)
            {
                b.SpeedMenus = new[] { "EX031", "EX029" };
                b.AntiVox = YSlide("AntiVox", "Anti VOX", "EX145", 3, 0, 100);
                b.TxWidth = YChoice("TxWidth", "SSB TX width, Hz", "EX110", 1, "50 - 3000", "100 - 2900", "200 - 2800", "300 - 2700", "400 - 2600");
                b.Equalizer = YEqualizer(n => "EX" + (119 + n), 1);
            }
            var m = YaesuModel(b);
            if (!a) { m.SpeedOnRadio = true; m.SpeedSteps = "1. In the radio's menu find CAT RATE.\n2. Set it to {0}.\n3. Then press Look again here."; }
            return m;
        }

        // ═══ ICOM ══════════════════════════════════════════════════════════════════════════════════════
        //
        // An answer repeats the command and adds the value: "14 01 01 28". Numbers are written digit by digit (BCD),
        // so 128 is 01 28 and ten is 10.

        static int? Bcd(string answer, string cmd, int bytes)
        {
            string head = cmd + " ";
            if (!answer.StartsWith(head, StringComparison.Ordinal)) return null;
            string digits = answer.Substring(head.Length).Replace(" ", "");
            return digits.Length == bytes * 2 && Digits(digits) ? int.Parse(digits, CultureInfo.InvariantCulture) : (int?)null;
        }
        static string ToBcd(int v, int bytes)
        {
            string d = v.ToString(new string('0', bytes * 2), CultureInfo.InvariantCulture);
            return string.Join(" ", Enumerable.Range(0, bytes).Select(i => d.Substring(i * 2, 2)));
        }

        static SetupItem I(SetupKind kind, string key, string name, string cmd, int bytes, int min, int max, Func<int, int> toRadio = null, Func<int, int> fromRadio = null)
        {
            return new SetupItem
            {
                Key = key, Name = name, Kind = kind, Ask = cmd + "|" + bytes, Min = min, Max = max,
                Read = (a, s) => { int? v = Bcd(a, cmd, bytes); return v.HasValue && fromRadio != null ? fromRadio(v.Value) : v; },
                Write = (v, s) => new[] { cmd + " " + ToBcd(toRadio == null ? v : toRadio(v), bytes) }
            };
        }

        // A LEVEL, 0-255 in the radio, shown as 0 ... top. The radio may keep it in coarser steps of its own (its knobs
        // do), so near is how far off the answer may be.
        static SetupItem ILevel(string key, string name, string sub, int top = 100, int near = 4)
        {
            return I(SetupKind.Slider, key, name, "14 " + sub, 2, 0, top, v => (int)Math.Round(v * 255.0 / top), v => (int)Math.Round(v * (double)top / 255))
                .With(i => { i.Near = near; if (top == 100) i.Show = Percent; });
        }
        static SetupItem ISwitch(string key, string name, string cmd) { return I(SetupKind.Switch, key, name, cmd, 1, 0, 1); }
        static SetupItem IChoice(string key, string name, string cmd, int min, params string[] choices)
        {
            return I(SetupKind.Choice, key, name, cmd, 1, min, min + choices.Length - 1).With(i => i.Choices = choices);
        }
        static SetupItem ITone(string key, string name, string number) { return I(SetupKind.Slider, key, name, "1A 05 " + number, 1, -5, 5, v => v + 5, v => v - 5).With(i => i.Show = Signed); }
        // A position with its middle at 128.
        static SetupItem IMiddle(string key, string name, string sub, Func<int, string> show)
        {
            return I(SetupKind.Slider, key, name, "14 " + sub, 2, -128, 127, v => v + 128, v => v - 128).With(i => { i.Near = 6; i.Show = show; });
        }

        static readonly Dictionary<int, string> IcomModes = new Dictionary<int, string>
        {
            [0] = "LSB", [1] = "USB", [2] = "AM", [3] = "CW", [4] = "RTTY", [5] = "FM", [7] = "CW-R", [8] = "RTTY-R", [12] = "PSK", [13] = "PSK-R"
        };
        static bool IcomHasData(string m) { return m == "LSB" || m == "USB" || m == "AM" || m == "FM"; }
        static string BaseMode(string m) { int i = m.IndexOf("-D", StringComparison.Ordinal); return i < 0 ? m : m.Substring(0, i); }

        // The IF filter's width table, 1A 03: 50-500 Hz by 50, then by 100; AM by 200 from 200 Hz. FM has none.
        static int[] IcomWidths(string mode)
        {
            mode = BaseMode(mode);
            if (mode == "AM") return Enumerable.Range(0, 50).Select(i => 200 + i * 200).ToArray();
            if (mode == "FM" || mode.Length == 0) return new int[0];
            int last = mode.StartsWith("RTTY") ? 31 : 40;
            return Enumerable.Range(0, last + 1).Select(i => i < 10 ? 50 + i * 50 : 600 + (i - 10) * 100).ToArray();
        }

        // The numbers that are different in each Icom's own 1A 05 list.
        sealed class IcomNumbers
        {
            public string RxBass = "00 02", RxTreble = "00 03", TxBass, TxTreble, NbDepth, NbWidth, VoxDelay, SideTone, KeyType, Transceive;
        }

        static SetupModel IcomModel(string name, string key, IcomNumbers n, bool psk, int dataModes, object[] frontEnd, object[] radio, bool peak, object[] transmit)
        {
            var modes = new List<string>();
            foreach (var x in IcomModes.Values.Where(x => psk || !x.StartsWith("PSK")))
            {
                modes.Add(x);
                if (IcomHasData(x)) for (int d = 1; d <= dataModes; d++) modes.Add(x + "-D" + (dataModes > 1 ? d.ToString() : ""));
            }
            Func<string, int> dataOf = m => { int i = m.IndexOf("-D", StringComparison.Ordinal); return i < 0 ? 0 : i + 2 < m.Length ? m[i + 2] - '0' : 1; };
            // The mode and its data part are two commands; the book says 00 for the filter when data goes off.
            Func<string, int, string[]> setMode = (mode, filter) =>
            {
                string code = ToBcd(IcomModes.First(x => x.Value == BaseMode(mode)).Key, 1), f = ToBcd(filter, 1);
                int data = dataOf(mode);
                var send = new List<string> { "06 " + code + " " + f };
                if (IcomHasData(BaseMode(mode))) send.Add(data == 0 ? "1A 06 00 00" : "1A 06 " + ToBcd(data, 1) + " " + f);
                return send.ToArray();
            };
            Func<string, bool> hasWidth = m => IcomWidths(m).Length > 0;
            Func<string, bool> voice = m => m == "LSB" || m == "USB" || m == "AM" || m == "FM";
            Func<string, bool> notchMode = m => IsSsbOrData(m) || BaseMode(m) == "AM";

            var filterItem = new SetupItem
            {
                Key = "Filter", Name = "Filter", Kind = SetupKind.Choice, Choices = new[] { "FIL1", "FIL2", "FIL3" }, Min = 1, Max = 3, Ask = "04|2",
                Read = (a, s) => { int? v = Bcd(a, "04", 2); return v.HasValue && v % 100 >= 1 && v % 100 <= 3 ? v % 100 : null; },
                Write = (v, s) => s.Mode.Length == 0 ? new string[0] : setMode(s.Mode, v), Tip = "The radio's three filters. Width and shift belong to the filter chosen here"
            };
            var width = new SetupItem
            {
                Key = "Width", Name = "Width, Hz", Kind = SetupKind.Choice, Ask = "1A 03|1", Min = 50, Max = 10000, When = hasWidth,
                ChoiceValues = IcomWidths,
                Read = (a, s) => { int? v = Bcd(a, "1A 03", 1); var t = IcomWidths(s.Mode); return v.HasValue && v < t.Length ? t[v.Value] : (int?)null; },
                Write = (v, s) =>
                {
                    var t = IcomWidths(s.Mode);
                    if (t.Length == 0) return new string[0];
                    return new[] { "1A 03 " + ToBcd(Enumerable.Range(0, t.Length).OrderBy(i => Math.Abs(t[i] - v)).First(), 1) };
                }
            };
            var rit = new SetupItem
            {
                // 21 00: 10 Hz and 1 Hz digits, 1 kHz and 100 Hz digits, then 00 plus / 01 minus.
                Key = "ClarifierHz", Name = "RIT", Ask = "21 00|3", Min = -1200, Max = 1200, OlderMax = 9999, Step = 10, Show = SignedHz, InProfile = false,
                Read = (a, s) =>
                {
                    string[] b = a.Split(' ');
                    if (b.Length != 5 || !a.StartsWith("21 00 ", StringComparison.Ordinal) || !Digits(b[2] + b[3])) return null;
                    return int.Parse(b[3] + b[2], CultureInfo.InvariantCulture) * (b[4] == "01" ? -1 : 1);
                },
                Write = (v, s) => { string d = Math.Abs(v).ToString("0000"); return new[] { "21 00 " + d.Substring(2) + " " + d.Substring(0, 2) + (v < 0 ? " 01" : " 00") }; }
            };
            var split = ISwitch("Split", "Split", "0F").NotSaved().Tip("Transmit on the other VFO");
            split.Read = (a, s) => { int? v = Bcd(a, "0F", 1); return v.HasValue ? (v == 0 ? 0 : 1) : (int?)null; };
            var tuner = ISwitch("Tuner", "Tuner", "1C 01").Tip("The antenna tuner");
            tuner.Read = (a, s) => { int? v = Bcd(a, "1C 01", 1); return v > 1 ? 1 : v; };   // 02: tuning at this moment

            var cw = new List<object>
            {
                ILevel("CwSpeed", "Speed", "0C").With(i => { i.Min = 6; i.Max = 48; i.Near = 0; i.Show = v => v + " WPM";
                    i.Read = (a, s) => { int? v = Bcd(a, "14 0C", 2); return v.HasValue ? 6 + (int)Math.Round(v.Value * 42 / 255.0) : (int?)null; };
                    i.Write = (v, s) => new[] { "14 0C " + ToBcd((int)Math.Round((v - 6) * 255 / 42.0), 2) }; }),
                ILevel("CwPitch", "Pitch", "09", 120, 1).With(i => i.Show = v => Hz(300 + v * 5)),
                ILevel("BreakInDelay", "Break-in delay", "0F", 110, 2).With(i => i.Show = v => (2 + v / 10.0).ToString("0.0", CultureInfo.InvariantCulture) + " dots"),
                I(SetupKind.Slider, "SideTone", "Side tone level", "1A 05 " + n.SideTone, 2, 0, 100, v => (int)Math.Round(v * 2.55), v => (int)Math.Round(v / 2.55)).With(i => { i.Near = 4; i.Show = Percent; }),
                IChoice("BreakIn", "Break-in", "16 47", 0, "Off", "Semi", "Full").Tip("Must be on for CW to go out"),
                IChoice("KeyType", "Key", "1A 05 " + n.KeyType, 0, "Straight", "Bug", "Paddle"),
            };
            if (peak)
            {
                cw.Add(IMiddle("PeakFreq", "Peak filter tone", "05", v => SignedHz((int)Math.Round(v * 55 / 128.0) * 10)).Only(IsCw));
                cw.Add(IChoice("Peak", "Peak filter", "16 32", 0, "Off", "Wide", "Mid", "Nar").Only(IsCw).Tip("Lifts one tone. CW only"));
            }

            var m2 = new SetupModel
            {
                Name = name, Key = key, Icom = true, IdAsk = "19 00|1", IdGood = a => a.StartsWith("19 00 ", StringComparison.Ordinal),
                Speeds = new[] { 4800, 9600, 19200, 38400, 57600, 115200 }, FindSpeeds = new[] { 19200, 115200, 9600, 38400, 57600, 4800 },
                CivAddress = key == "IC7610" ? "98" : key == "IC7300MK2" ? "B6" : "94",
                Modes = modes.ToArray(), WriteMode = (mode, s) => setMode(mode, 1),
                // 0 = S0, 120 = S9, 241 = S9+60 dB, on all three.
                Signal = v => v < 124 ? "S" + Math.Min(9, (int)Math.Round(v / 13.33)) : "S9+" + Math.Min(60, (int)Math.Round((v - 120) / 121.0 * 60)),
                SignalScale = SetupModel.SMeterScale(Enumerable.Range(0, 10).Select(i => (int)Math.Round(i * 120 / 9.0)).ToArray(), Enumerable.Range(1, 6).Select(i => (int)Math.Round(120 + i * 121 / 6.0)).ToArray()),
                SwrScale = new MeterScale { RedFrom = 0.75, Marks = new[] { new MeterMark(0, 0, "1"), new MeterMark(48, 0.3, "1.5"), new MeterMark(80, 0.5, "2"), new MeterMark(120, 0.75, "3"), new MeterMark(255, 1, null) } },
                ReadInfo = async (ask, s) =>
                {
                    string[] b = (await ask("1C 00|1") ?? "").Split(' ');
                    if (b.Length == 3) s.Transmitting = b[2] == "01";
                    int? v = Bcd(await ask(s.Transmitting ? "15 12|2" : "15 02|2") ?? "", s.Transmitting ? "15 12" : "15 02", 2);
                    if (v.HasValue) s.Meter = v.Value;
                    b = (await ask("03|5") ?? "").Split(' ');
                    long hz;
                    if (b.Length == 6 && long.TryParse(string.Concat(b.Skip(1).Reverse()), NumberStyles.None, CultureInfo.InvariantCulture, out hz)) s.FrequencyHz = hz;
                    // The mode every third turn: two questions, and it changes seldom.
                    if (s.Turn % 3 != 0 && s.Mode.Length > 0) return;
                    int? mode = Bcd(await ask("04|2") ?? "", "04", 2);
                    string plain;
                    if (mode == null || !IcomModes.TryGetValue(mode.Value / 100, out plain)) return;
                    if (IcomHasData(plain))
                    {
                        int? data = Bcd(await ask("1A 06|2") ?? "", "1A 06", 2);
                        if (data == null) return;
                        int d = data.Value / 100;
                        if (d > 0) plain += "-D" + (dataModes > 1 ? d.ToString() : "");
                    }
                    s.Mode = plain;
                },
                VoiceMessages = 8, VoiceWhen = voice, VoiceModesText = "SSB, AM or FM",
                // The same command the Msg keys use (VoiceRadio.cs). Recording has none: it is done on the radio.
                PlayVoice = x => "28 00 " + ToBcd(x, 1), StopVoice = new[] { "28 00 00", "1C 00 00" },
                VoiceSilentHint = "The message was not transmitted.",
                Groups = new[]
                {
                    new SetupGroup { Title = "Receive", Column = 2, Parts = new object[] {
                        ILevel("Volume", "Volume", "01").Tip("Turning the radio's own knob takes over again"),
                        ILevel("RfGain", "RF gain", "02"),
                        ILevel("Squelch", "Squelch", "03"),
                        IChoice("Agc", "AGC", "16 12", 1, "Fast", "Mid", "Slow").Only(m => BaseMode(m) != "FM") }
                        .Concat(frontEnd).Concat(new object[] {
                        ILevel("BlankerLevel", "Blanker level", "12").With(i => i.SwitchedBy = "Blanker"),
                        I(SetupKind.Slider, "BlankerDepth", "Blanker depth", "1A 05 " + n.NbDepth, 1, 1, 10, v => v - 1, v => v + 1),
                        I(SetupKind.Slider, "BlankerWidth", "Blanker width", "1A 05 " + n.NbWidth, 2, 1, 100, v => (int)Math.Round((v - 1) * 255 / 99.0), v => 1 + (int)Math.Round(v * 99 / 255.0)).With(i => i.Near = 1),
                        ILevel("ReductionLevel", "Noise reduction level", "06", 100, 7).With(i => i.SwitchedBy = "Reduction"),
                        ISwitch("Blanker", "Noise blanker", "16 22").Only(m => BaseMode(m) != "FM").Tip("For clicks and ignition noise"),
                        ISwitch("Reduction", "Noise reduction", "16 40").Tip("For steady hiss"),
                        ITone("RxBass", "SSB sound: bass", n.RxBass), ITone("RxTreble", "SSB sound: treble", n.RxTreble) }).ToArray() },
                    new SetupGroup { Title = "Filters", Column = 1, Parts = new object[] {
                        filterItem, width,
                        IChoice("FilterShape", "Filter shape", "16 56", 0, "Sharp", "Soft").Only(hasWidth),
                        IMiddle("PbtInner", "Shift 1 (inside knob)", "07", Signed).Only(hasWidth),
                        IMiddle("PbtOuter", "Shift 2 (outside knob)", "08", Signed).Only(hasWidth),
                        new SetupAction { Text = "Shift to 0", Sets = new Dictionary<string, int> { ["PbtInner"] = 0, ["PbtOuter"] = 0 }, Tip = "Both shifts back to the middle", When = s => hasWidth(s.Mode) },
                        IMiddle("NotchPlace", "Notch place", "0D", Signed),
                        ISwitch("AutoNotch", "Auto notch", "16 41").Only(m => notchMode(m) || BaseMode(m) == "FM").Tip("Takes out whistles by itself"),
                        ISwitch("Notch", "Notch", "16 48").Only(m => BaseMode(m) != "FM").Tip("Takes out one tone, at the place above"),
                        IChoice("NotchWidth", "Notch width", "16 57", 0, "Wide", "Mid", "Nar") } },
                    new SetupGroup { Title = "CW", Column = 3, Parts = cw.ToArray() },
                    new SetupGroup { Title = "Transmit", Column = 0, Parts = new object[] {
                        ILevel("Power", "Power", "0A"),
                        ILevel("MicGain", "Mic gain", "0B") }.Concat(transmit).Concat(new object[] {
                        ILevel("ProcessorLevel", "Compressor level", "0E", 10, 0),
                        ILevel("MonitorLevel", "Monitor level", "15"),
                        ISwitch("Processor", "Compressor", "16 44").Only(IsSsbOrData).Tip("Speech compressor. SSB only"),
                        ISwitch("Monitor", "Monitor", "16 45").Tip("Hear your own transmission"),
                        IChoice("TxWidth", "SSB TX width", "16 58", 0, "Wide", "Mid", "Nar").Only(IsSsb),
                        ITone("TxBass", "SSB transmit: bass", n.TxBass), ITone("TxTreble", "SSB transmit: treble", n.TxTreble),
                        ILevel("VoxGain", "VOX gain", "16"), ILevel("AntiVox", "Anti VOX", "17"),
                        I(SetupKind.Slider, "VoxDelay", "VOX delay", "1A 05 " + n.VoxDelay, 1, 0, 20).With(i => i.Show = v => (v / 10.0).ToString("0.0", CultureInfo.InvariantCulture) + " s"),
                        ISwitch("Vox", "VOX", "16 46").Tip("The radio transmits when you speak"),
                        tuner,
                        new SetupAction { Text = "Tune now", Send = new[] { "1C 01 02" }, Transmits = true, When = s => !s.Transmitting, Tip = "TRANSMITS. Starts the antenna tuner" } }).ToArray() },
                    new SetupGroup { Title = "Radio", Column = 1, Parts = new object[] {
                        rit,
                        ISwitch("Clarifier", "RIT", "21 01").NotSaved().Tip("Moves only the receiver"),
                        new SetupAction { Text = "RIT to 0", Sets = new Dictionary<string, int> { ["ClarifierHz"] = 0 }, Tip = "Sets the RIT back to 0" },
                        ISwitch("TxClarifier", "\u0394TX", "21 02").NotSaved().Tip("Moves only the transmitter"),
                        split }.Concat(radio).Concat(new object[] {
                        ISwitch("TxListen", "Listen on TX", "1C 02").NotSaved().Tip("Listen on the transmit frequency while in split"),
                        ISwitch("Lock", "Lock the dial", "16 50").NotSaved().Tip("The radio's dial does nothing while this is on"),
                        // Part of a Setup Profile, on or off (his decision, 2026-12-25).
                        ISwitch("Transceive", "CI-V Transceive", "1A 05 " + n.Transceive).Tip("The radio reports its own changes to other devices, like an amplifier"),
                        ILevel("Light", "Radio light", "19") }).ToArray() },
                }
            };
            m2.Items = Collect(m2.Groups, m2.Equalizer, "Power", "Tuner", "Vox");
            return m2;
        }

        static SetupAction SwapVfo() { return new SetupAction { Text = "Swap A / B", Send = new[] { "07 B0" }, Tip = "Changes between the two VFOs" }; }
        static SetupItem IPreamp() { return IChoice("Preamp", "Preamp", "16 02", 0, "Off", "1", "2").Tip("Off is better on noisy low bands"); }
        // The one attenuator of the IC-7300s: 20 dB, written 20.
        static SetupItem IAttenuator20() { return I(SetupKind.Switch, "Attenuator", "Attenuator", "11", 1, 0, 1, v => v * 20, v => v == 0 ? 0 : 1).Tip("20 dB, for very strong signals"); }

        static SetupModel Ic7300()
        {
            return IcomModel("IC-7300", "IC7300",
                new IcomNumbers { TxBass = "00 12", TxTreble = "00 13", NbDepth = "01 89", NbWidth = "01 90", VoxDelay = "01 91", SideTone = "01 58", KeyType = "01 64", Transceive = "00 71" },
                false, 1, new object[] { IPreamp(), IAttenuator20(), ISwitch("IpPlus", "IP+", "1A 07").Tip("Helps when many strong stations are near") },
                new object[] { SwapVfo() }, false, new object[0]);
        }

        static SetupModel Ic7300mk2()
        {
            return IcomModel("IC-7300MK2", "IC7300MK2",
                new IcomNumbers { TxBass = "00 12", TxTreble = "00 13", NbDepth = "02 65", NbWidth = "02 66", VoxDelay = "02 67", SideTone = "02 18", KeyType = "02 24", Transceive = "00 89" },
                false, 1, new object[] { IPreamp(), IAttenuator20(), ISwitch("IpPlus", "IP+", "16 65").Tip("Helps when many strong stations are near") },
                new object[] { SwapVfo() }, true, new object[0]);
        }

        // THE IC-7610 HAS TWO RECEIVERS. Without command 29 a setting goes to the one chosen on the radio (MAIN or SUB),
        // which is also the one whose frequency and mode are shown here.
        static SetupModel Ic7610()
        {
            return IcomModel("IC-7610", "IC7610",
                new IcomNumbers { TxBass = "00 13", TxTreble = "00 14", NbDepth = "02 90", NbWidth = "02 91", VoxDelay = "02 92", SideTone = "02 25", KeyType = "02 31", Transceive = "01 12" },
                true, 3, new object[] {
                    IPreamp(),
                    I(SetupKind.Slider, "Attenuator", "Attenuator", "11", 1, 0, 15, v => v * 3, v => v / 3).With(i => i.Show = v => v * 3 + " dB").Tip("For very strong signals"),
                    ILevel("DigiSelShift", "DIGI-SEL shift", "13"),
                    ISwitch("DigiSel", "DIGI-SEL", "16 4E").Tip("A narrow filter before the receiver"),
                    ISwitch("IpPlus", "IP+", "16 65").Tip("Helps when many strong stations are near") },
                new object[] {
                    new SetupAction { Text = "Swap MAIN / SUB", Send = new[] { "07 B0" }, Tip = "Changes between the two receivers" },
                    ISwitch("DualWatch", "Dual watch", "07 C2").NotSaved().Tip("Hear both receivers") },
                true, new object[] { ILevel("Drive", "Drive gain", "14") });
        }

        // ── ID-5100 ───────────────────────────────────────────────────────────────────────────────────
        //
        // A VHF/UHF radio for FM, AM and DV: its CI-V table (full manual, pages 13-17 to 13-19) is short, and has no filters,
        // no CW, no voice messages and no menu settings. Everything here is of the MAIN band, A or B.
        // The book tells S9 (170) and the top of the meter (255), but not how many dB the top is: "S9+" is all that is said.
        // The duplex and the tones belong to the repeater, as the frequency does, so they are not part of a Setup Profile.
        static readonly int[] Tones =
        {
            670, 693, 719, 744, 770, 797, 825, 854, 885, 915, 948, 974, 1000, 1035, 1072, 1109, 1148, 1188, 1230, 1273, 1318, 1365, 1413, 1462, 1514,
            1567, 1598, 1622, 1655, 1679, 1713, 1738, 1773, 1799, 1835, 1862, 1899, 1928, 1966, 1995, 2035, 2065, 2107, 2181, 2257, 2291, 2336, 2418, 2503, 2541
        };
        static readonly Dictionary<int, string> Id5100Modes = new Dictionary<int, string> { [201] = "AM", [202] = "AM-N", [501] = "FM", [502] = "FM-N", [1701] = "DV" };

        static SetupItem IToneHz(string key, string name, string cmd)
        {
            return new SetupItem
            {
                Key = key, Name = name, Kind = SetupKind.Choice, Ask = cmd + "|3", Min = 0, Max = Tones.Length - 1, When = IsFm, InProfile = false,
                Choices = Tones.Select(t => (t / 10.0).ToString("0.0", CultureInfo.InvariantCulture)).ToArray(),
                Read = (a, s) => { int? v = Bcd(a, cmd, 3); int i = v.HasValue ? Array.IndexOf(Tones, v.Value) : -1; return i < 0 ? (int?)null : i; },
                Write = (v, s) => new[] { cmd + " " + ToBcd(Tones[v], 3) }
            };
        }

        // A level the radio keeps in a few steps. from: the first number of each step; set: what is sent, well inside it.
        static SetupItem ISteps(SetupItem i, string sub, int[] from, int[] set)
        {
            i.Ask = "14 " + sub + "|2";
            i.Read = (a, s) => { int? v = Bcd(a, "14 " + sub, 2); return v.HasValue && v <= 255 ? i.Min + from.Count(f => f <= v) - 1 : (int?)null; };
            i.Write = (v, s) => new[] { "14 " + sub + " " + ToBcd(set[v - i.Min], 2) };
            return i;
        }

        static SetupModel Id5100()
        {
            Func<string, bool> dv = x => x == "DV";
            var m = new SetupModel
            {
                Name = "ID-5100", Key = "ID5100", OtherKey = "IC5100", Icom = true, IdAsk = "19 00|1", IdGood = a => a.StartsWith("19 00 ", StringComparison.Ordinal),
                Speeds = new[] { 4800, 9600, 19200 }, FindSpeeds = new[] { 19200, 9600, 4800 }, CivAddress = "8C",
                Cable = "CI-V cable", CivMenu = "MENU, Function, CI-V",
                SpeedSteps = "1. On the radio press MENU, then touch Function, CI-V.\n2. Set CI-V Baud Rate to Auto, or to {0}.\n3. Then press Look again here.",
                Modes = Id5100Modes.Values.ToArray(),
                WriteMode = (mode, s) => new[] { "06 " + ToBcd(Id5100Modes.First(x => x.Value == mode).Key, 2) },
                Signal = v => v <= 170 ? "S" + (int)Math.Round(v * 9 / 170.0) : "S9+",
                SignalScale = new MeterScale { RedFrom = 0.5, Marks = Enumerable.Range(0, 10).Select(i => new MeterMark((int)Math.Round(i * 170 / 9.0), i / 18.0, i % 2 == 1 ? i.ToString() : null))
                                                                          .Concat(new[] { new MeterMark(255, 1, null) }).ToArray() },
                // No SWR over CI-V: the power it sends.
                TransmitMeter = "Power",
                SwrScale = new MeterScale { Marks = new[] { new MeterMark(0, 0, null), new MeterMark(26, 0.33, "Low"), new MeterMark(77, 0.66, "Mid"), new MeterMark(255, 1, "High") } },
                ReadInfo = async (ask, s) =>
                {
                    string[] b = (await ask("1C 00|1") ?? "").Split(' ');
                    if (b.Length == 3) s.Transmitting = b[2] == "01";
                    string meter = s.Transmitting ? "15 11" : "15 02";
                    int? v = Bcd(await ask(meter + "|2") ?? "", meter, 2);
                    if (v.HasValue) s.Meter = v.Value;
                    b = (await ask("03|5") ?? "").Split(' ');
                    long hz;
                    if (b.Length == 6 && long.TryParse(string.Concat(b.Skip(1).Reverse()), NumberStyles.None, CultureInfo.InvariantCulture, out hz)) s.FrequencyHz = hz;
                    if (s.Turn % 3 != 0 && s.Mode.Length > 0) return;
                    v = Bcd(await ask("04|2") ?? "", "04", 2);
                    string mode;
                    if (v.HasValue && Id5100Modes.TryGetValue(v.Value, out mode)) s.Mode = mode;
                },
                VoiceWhen = x => false, StopVoice = new[] { "1C 00 00" },
                Groups = new[]
                {
                    new SetupGroup { Title = "Receive", Column = 2, Parts = new object[] {
                        ILevel("Volume", "Volume", "01", 100, 7).Tip("Turning the radio's own knob takes over again"),
                        ILevel("Squelch", "Squelch", "03", 100, 7),
                        I(SetupKind.Switch, "DualWatch", "Dual watch", "16 59", 1, 0, 1).NotSaved().Tip("Hear both bands"),
                        IChoice("DvSquelch", "DV squelch", "16 5B", 0, "Off", "DSQL", "CSQL").Only(dv).NotSaved().Tip("DV only. DSQL opens for your call sign, CSQL for the code below"),
                        I(SetupKind.Slider, "DvCode", "CSQL code", "1B 07", 1, 0, 99).Only(dv).NotSaved() } },
                    new SetupGroup { Title = "Radio", Column = 1, Parts = new object[] {
                        new SetupAction { Text = "Main: A band", Send = new[] { "07 D0" }, Tip = "Makes the A band the main one" },
                        new SetupAction { Text = "Main: B band", Send = new[] { "07 D1" }, Tip = "Makes the B band the main one" },
                        new SetupAction { Text = "VFO mode", Send = new[] { "07" }, Tip = "Leaves the memory channels" },
                        IChoice("Duplex", "Duplex", "0F", 10, "Off", "DUP-", "DUP+").NotSaved().Tip("For a repeater: transmit lower or higher than you receive"),
                        IChoice("ToneUse", "Tone", "16 5D", 0, "Off", "TONE", "TSQL", "DTCS", "TSQL-R", "DTCS-R", "DTCS (T)", "TONE / DTCS", "DTCS / TSQL", "TONE / TSQL").Only(IsFm).NotSaved()
                            .Tip("TONE is sent to open a repeater. TSQL also keeps your squelch closed for others. With two names, the first is for transmit"),
                        IToneHz("ToneHz", "Repeater tone, Hz", "1B 00").Tip("Used with TONE"),
                        IToneHz("TsqlHz", "Tone squelch, Hz", "1B 01").Tip("Used with TSQL") } },
                    new SetupGroup { Title = "Transmit", Column = 0, Parts = new object[] {
                        ISteps(IChoice("Power", "Power", "14 0A", 0, "Low", "Mid", "High"), "0A", new[] { 0, 27, 128 }, new[] { 0, 77, 255 }),
                        ISteps(I(SetupKind.Slider, "MicGain", "Mic gain", "14 0B", 2, 1, 4), "0B", new[] { 0, 64, 128, 192 }, new[] { 32, 96, 160, 224 }),
                        ISteps(I(SetupKind.Slider, "VoxGain", "VOX gain", "14 16", 2, 0, 10).With(i => i.Show = v => v == 0 ? "Off" : v.ToString()), "16",
                               new[] { 0, 23, 47, 70, 93, 116, 140, 163, 186, 209, 233 }, new[] { 0, 35, 58, 81, 104, 128, 151, 174, 197, 220, 255 }).Tip("Works only with a Bluetooth headset"),
                        ISwitch("Vox", "VOX", "16 46").Tip("The radio transmits when you speak. Only with a Bluetooth headset") } },
                }
            };
            m.Items = Collect(m.Groups, m.Equalizer, "Power", "Vox");
            return m;
        }

        // ═══ KENWOOD ═══════════════════════════════════════════════════════════════════════════════════
        //
        // THE TS-590S AND THE TS-590SG, one model: OmniRig has one name for both. ID tells them apart (021, 023), and
        // THE MENU NUMBERS OF THE TWO SWAP MEANINGS (062 is the USB speed on one, message repeat on the other), so no
        // menu number is asked or sent before the radio has said which it is.
        //
        // Some levels are refused, with an error tone from the radio, while their switch is off: they are not even asked
        // then (Possible), and in a Setup Profile the switches go before the levels.

        const string KenwoodS = "ID021", KenwoodSg = "ID023";

        // tail: digits the answer has after the value; sent: what goes after the value when it is set.
        static SetupItem K(SetupKind kind, string key, string name, string head, int digits, int min, int max, int tail = 0, string sent = "")
        {
            return new SetupItem
            {
                Key = key, Name = name, Kind = kind, Ask = head + ";", Min = min, Max = max,
                Read = (a, s) => a.Length == head.Length + digits + tail && a.StartsWith(head, StringComparison.Ordinal) && Digits(a.Substring(head.Length))
                                 ? int.Parse(a.Substring(head.Length, digits), CultureInfo.InvariantCulture) : (int?)null,
                Write = (v, s) => new[] { head + v.ToString(new string('0', digits), CultureInfo.InvariantCulture) + sent + ";" }
            };
        }

        static SetupItem OnlyIf(this SetupItem i, Func<SetupState, bool> possible) { i.Possible = possible; return i; }

        // A menu item: its number on the S and on the SG. The value has as many digits as it needs.
        static SetupItem KMenu(SetupKind kind, string key, string name, Func<SetupState, string> number, int min, int max, Func<int, SetupState, int> toRadio = null, Func<int, SetupState, int> fromRadio = null)
        {
            Func<SetupState, string> head = s => "EX" + number(s) + "0000";
            return new SetupItem
            {
                Key = key, Name = name, Kind = kind, Min = min, Max = max, Possible = s => s.Variant != null, AskNow = s => head(s) + ";",
                Read = (a, s) =>
                {
                    if (s.Variant == null || !a.StartsWith(head(s), StringComparison.Ordinal) || !Digits(a.Substring(9)) || a.Length > 12) return null;
                    int v = int.Parse(a.Substring(9), CultureInfo.InvariantCulture);
                    return fromRadio == null ? v : fromRadio(v, s);
                },
                Write = (v, s) => s.Variant == null ? new string[0] : new[] { head(s) + (toRadio == null ? v : toRadio(v, s)).ToString(CultureInfo.InvariantCulture) + ";" }
            };
        }

        static readonly Dictionary<char, string> KenwoodModes = new Dictionary<char, string>
        {
            ['1'] = "LSB", ['2'] = "USB", ['3'] = "CW", ['4'] = "FM", ['5'] = "AM", ['6'] = "FSK", ['7'] = "CW-R", ['9'] = "FSK-R"
        };

        // The filter's tables, by their number in SH, SL.
        static readonly int[] KHigh = { 1000, 1200, 1400, 1600, 1800, 2000, 2200, 2400, 2600, 2800, 3000, 3400, 4000, 5000 }, KLow = { 0, 50, 100, 200, 300, 400, 500, 600, 700, 800, 900, 1000 },
            KHighAm = { 2500, 3000, 4000, 5000 }, KLowAm = { 0, 100, 200, 300 },
            KWidthCw = { 50, 80, 100, 150, 200, 250, 300, 400, 500, 600, 1000, 1500, 2000, 2500 }, KWidthFsk = { 250, 500, 1000, 1500 },
            KShiftS = { 1000, 1100, 1200, 1300, 1400, 1500, 1600, 1700, 1800, 1900, 2000, 2100, 2210 }, KShiftSg = { 1000, 1100, 1200, 1300, 1400, 1500, 1600, 1700, 1750, 1800, 1900, 2000, 2100, 2210 },
            KShiftCw = Enumerable.Range(0, 15).Select(i => 300 + i * 50).ToArray();

        static bool IsFsk(string m) { return m.StartsWith("FSK"); }
        // In SSB the same two knobs are high and low cut, or shift and width, as the radio's menu says.
        static bool KWide(SetupState s) { return IsSsb(s.Mode) ? s.WidthSsb : IsSsbOrData(s.Mode) && s.WidthData; }

        static SetupItem KFilter(string key, string name, string head, Func<string, int[]> offered, Func<SetupState, int[]> table)
        {
            return new SetupItem
            {
                Key = key, Name = name, Kind = SetupKind.Choice, Ask = head + ";", Min = 0, Max = 5000, ChoiceValues = offered, When = m => offered(m).Length > 0,
                Read = (a, s) => { var t = table(s); int v; return a.Length == 4 && a.StartsWith(head, StringComparison.Ordinal) && int.TryParse(a.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out v) && v < t.Length ? t[v] : (int?)null; },
                Write = (v, s) => { var t = table(s); return t.Length == 0 ? new string[0] : new[] { head + Nearest(t, v, 0).ToString("00") + ";" }; }
            };
        }

        // The width of CW and FSK, and the shift of CW, are written in Hz (FW, IS); those of SSB by number (SL, SH).
        static SetupItem KHzOrNumber(SetupItem byNumber, Func<string, bool> inHz, string head, Func<string, int[]> hz)
        {
            var read = byNumber.Read; var write = byNumber.Write; string ask = byNumber.Ask;
            byNumber.AskNow = s => inHz(s.Mode) ? head.TrimEnd() + ";" : ask;
            byNumber.Read = (a, s) =>
            {
                int v;
                if (!inHz(s.Mode)) return read(a, s);
                return a.Length == head.Length + 4 && a.StartsWith(head, StringComparison.Ordinal) && int.TryParse(a.Substring(head.Length), NumberStyles.None, CultureInfo.InvariantCulture, out v) ? v : (int?)null;
            };
            byNumber.Write = (v, s) => { if (!inHz(s.Mode)) return write(v, s); var t = hz(s.Mode); return new[] { head + t[Nearest(t, v, 0)].ToString("0000") + ";" }; };
            byNumber.Possible = s => inHz(s.Mode) || KWide(s);
            return byNumber;
        }

        /// <summary>IF: 37 characters, on both radios.</summary>
        internal static bool GoodKenwoodIf(string a) { return a != null && a.Length == 37 && a.StartsWith("IF", StringComparison.Ordinal) && Digits(a.Substring(2, 11)); }

        static async Task KenwoodInfo(Func<string, Task<string>> ask, SetupState s)
        {
            if (s.Variant == null) { string id = await ask("ID;"); if (id == KenwoodS || id == KenwoodSg) s.Variant = id; }
            string a = await ask("IF;"), mode;
            if (GoodKenwoodIf(a) && KenwoodModes.TryGetValue(a[29], out mode))
            {
                s.FrequencyHz = long.Parse(a.Substring(2, 11), CultureInfo.InvariantCulture);
                s.Transmitting = a[28] == '1';
                // IF does not tell the data mode, and asking for it in CW or FSK is an error. It changes seldom: every third turn.
                if (BaseMode(s.Mode) != mode || s.Turn % 3 == 0)
                {
                    if (IcomHasData(mode) && await ask("DA;") == "DA1") mode += "-D";
                    // The TS-590S has no such menu: high and low cut in SSB, width and shift in its data mode.
                    if (s.Variant == KenwoodS) { s.WidthSsb = false; s.WidthData = true; }
                    else if (s.Variant == KenwoodSg && IsSsbOrData(mode))
                    {
                        string menu = IsSsb(mode) ? "EX0280000" : "EX0290000", w = await ask(menu + ";");
                        if (w != null && w.Length == 10 && w.StartsWith(menu, StringComparison.Ordinal)) { if (IsSsb(mode)) s.WidthSsb = w[9] == '1'; else s.WidthData = w[9] == '1'; }
                    }
                    s.Mode = mode;
                }
            }
            // Dots on the radio's own meter, 0 to 30: the signal, and on transmit the power.
            a = await ask("SM0;");
            int v;
            if (a != null && a.Length == 7 && a.StartsWith("SM0", StringComparison.Ordinal) && int.TryParse(a.Substring(3), NumberStyles.None, CultureInfo.InvariantCulture, out v)) s.Meter = v;
        }

        static SetupModel Ts590()
        {
            // S9 is the 15th dot, and the last one S9+60 dB, as in the Hamlib library.
            int[] sDots = { 0, 2, 3, 5, 7, 8, 10, 12, 13, 15 }, overDots = { 18, 20, 23, 25, 28, 30 };
            Func<string, bool> notFm = x => BaseMode(x) != "FM", cwOrFsk = x => IsCw(x) || IsFsk(x), voice = x => IsSsb(x) || IsAm(x) || IsFm(x);
            Func<string, int[]> none = x => new int[0], high = x => IsSsbOrData(x) || BaseMode(x) == "FM" ? KHigh : BaseMode(x) == "AM" ? KHighAm : new int[0],
                low = x => IsSsbOrData(x) || BaseMode(x) == "FM" ? KLow : BaseMode(x) == "AM" ? KLowAm : new int[0],
                width = x => IsFsk(x) ? KWidthFsk : IsCw(x) || IsSsbOrData(x) ? KWidthCw : new int[0],
                shift = x => IsCw(x) ? KShiftCw : IsSsbOrData(x) ? KShiftS : new int[0];     // the SG has also 1750: shown, not offered
            Func<string, string, Func<SetupState, string>> menu = (onS, onSg) => s => s.Variant == KenwoodS ? onS : onSg;
            // The S has 9 steps where the SG has 20: shown in percent.
            Func<SetupState, double> steps = s => s.Variant == KenwoodS ? 9 : 20;
            Func<int, SetupState, int> toSteps = (v, s) => (int)Math.Round(v * steps(s) / 100), toPercent = (v, s) => (int)Math.Round(v * 100 / steps(s));

            var monitor = YSlide("MonitorVolume", "Monitor level", "ML", 3, 0, 100).With(i =>
            {
                var read = i.Read; var write = i.Write;
                i.Near = 6; i.Show = v => v == 0 ? "Off" : Percent(v); i.Possible = s => s.Variant != null;
                i.Read = (a, s) => { int? v = read(a, s); return v.HasValue ? toPercent(v.Value, s) : v; };
                i.Write = (v, s) => write(toSteps(v, s), s);
            }).Tip("Hear your own transmission");
            // The second kind of noise reduction has 0 to 9 for its ten steps, the first 1 to 10.
            var reduction = YSlide("ReductionLevel", "Noise reduction level", "RL", 2, 1, 10).OnlyIf(s => s.Get("Reduction") > 0);
            reduction.Read = (a, s) => a.Length == 4 && a.StartsWith("RL", StringComparison.Ordinal) && Digits(a.Substring(2)) ? int.Parse(a.Substring(2), CultureInfo.InvariantCulture) + (s.Get("Reduction") == 2 ? 1 : 0) : (int?)null;
            reduction.Write = (v, s) => new[] { "RL" + (s.Get("Reduction") == 2 ? v - 1 : v).ToString("00") + ";" };
            // One command holds the notch's kind and its width: off, auto, manual, manual wide.
            var notch = YChoice("NotchKind", "Notch", "NT", 2, "Off", "Auto", "Man", "Wide").Only(notFm).Tip("Auto takes out whistles by itself. Man and Wide take out one tone, at the place below");
            notch.Read = (a, s) => a.Length == 4 && a.StartsWith("NT", StringComparison.Ordinal) && a[2] >= '0' && a[2] <= '2' ? (a[2] == '2' && a[3] == '1' ? 3 : a[2] - '0') : (int?)null;
            notch.Write = (v, s) => new[] { new[] { "NT00;", "NT10;", "NT20;", "NT21;" }[v] };
            // Both levels of the processor go in one command.
            Func<string, string, int, SetupItem> processor = (key, name, at) => new SetupItem
            {
                Key = key, Name = name, Ask = "PL;", Min = 0, Max = 100, When = x => IsSsbOrData(x) || BaseMode(x) == "AM",
                Read = (a, s) => { if (a.Length != 8 || !a.StartsWith("PL", StringComparison.Ordinal) || !Digits(a.Substring(2))) return null; s.Processor = a; return int.Parse(a.Substring(at, 3), CultureInfo.InvariantCulture); },
                Write = (v, s) => s.Processor == null ? new string[0] : new[] { "PL" + (at == 2 ? v.ToString("000") + s.Processor.Substring(5) : s.Processor.Substring(2, 3) + v.ToString("000")) + ";" }
            };
            var tuner = new SetupItem
            {
                Key = "Tuner", Name = "Tuner", Kind = SetupKind.Switch, Ask = "AC;", Min = 0, Max = 1, Tip = "The antenna tuner",
                Read = (a, s) => a.Length == 5 && a.StartsWith("AC", StringComparison.Ordinal) && Digits(a.Substring(2)) ? a[3] - '0' : (int?)null,
                Write = (v, s) => new[] { "AC" + v + v + "0;" }          // the last 0: no tuning
            };
            // FT to the other VFO is split; FR to the one in use ends it.
            var split = new SetupItem
            {
                Key = "Split", Name = "Split", Kind = SetupKind.Switch, Ask = "IF;", Min = 0, Max = 1, InProfile = false, Tip = "Transmit on the other VFO",
                Read = (a, s) => { if (!GoodKenwoodIf(a)) return null; s.Vfo = a[30]; return a[32] == '1' ? 1 : 0; },
                Write = (v, s) => s.Vfo != '0' && s.Vfo != '1' ? new string[0] : new[] { v == 0 ? "FR" + s.Vfo + ";" : s.Vfo == '0' ? "FT1;" : "FT0;" }
            };
            // RU and RD move it from where it is, so it is cleared first. Clearing is an error while RIT and XIT are off.
            Func<SetupState, bool> ritOrXit = s => s.Get("Clarifier") > 0 || s.Get("TxClarifier") > 0;
            var rit = new SetupItem
            {
                Key = "ClarifierHz", Name = "RIT / XIT", Ask = "IF;", Min = -1200, Max = 1200, OlderMax = 9999, Step = 10, Show = SignedHz, InProfile = false, Possible = ritOrXit,
                Read = (a, s) => GoodKenwoodIf(a) && Digits(a.Substring(19, 4)) ? int.Parse(a.Substring(19, 4), CultureInfo.InvariantCulture) * (a[18] == '-' ? -1 : 1) : (int?)null,
                Write = (v, s) => v == 0 ? new[] { "RC;" } : new[] { "RC;", (v < 0 ? "RD" : "RU") + Math.Abs(v).ToString("00000") + ";" }
            };
            var antenna = new SetupItem
            {
                Key = "Antenna", Name = "Antenna", Kind = SetupKind.Choice, Choices = new[] { "1", "2" }, Ask = "AN;", Min = 0, Max = 1, InProfile = false,
                Read = (a, s) => a.Length == 5 && a.StartsWith("AN", StringComparison.Ordinal) && (a[2] == '0' || a[2] == '1') ? a[2] - '0' : (int?)null,
                Write = (v, s) => new[] { "AN" + v + "99;" }             // 9: the rest stays
            };
            var rxAntenna = new SetupItem
            {
                Key = "RxAntenna", Name = "RX antenna", Kind = SetupKind.Switch, Ask = "AN;", Min = 0, Max = 1, InProfile = false, Tip = "Receive on the antenna for receiving only",
                Read = (a, s) => a.Length == 5 && a.StartsWith("AN", StringComparison.Ordinal) && (a[3] == '0' || a[3] == '1') ? a[3] - '0' : (int?)null,
                Write = (v, s) => new[] { "AN9" + v + "9;" }
            };
            string[] equal = { "Off", "High boost 1", "High boost 2", "Formant pass", "Bass boost 1", "Bass boost 2", "Conventional", "User" };
            Func<int, string> by255 = v => Percent((int)Math.Round(v * 100 / 255.0));

            var modes = new List<string>();
            foreach (string x in KenwoodModes.Values) { modes.Add(x); if (IcomHasData(x)) modes.Add(x + "-D"); }

            var m = new SetupModel
            {
                Name = "TS-590", Key = "TS590", Maker = "Kenwood", IdAsk = "ID;", IdGood = a => a == KenwoodS || a == KenwoodSg,
                Speeds = new[] { 4800, 9600, 19200, 38400, 57600, 115200 }, FindSpeeds = new[] { 115200, 9600, 38400, 57600, 19200, 4800 }, SpeedMenus = new string[0],
                SpeedOnRadio = true,
                SpeedSteps = "1. On the radio press MENU.\n2. For the USB cable go to menu 62 on the TS-590S, or 68 on the TS-590SG.\n    For the COM connector: 61, or 67.\n3. Set it to {0}.\n4. Then press Look again here.",
                Modes = modes.ToArray(),
                WriteMode = (mode, s) =>
                {
                    string plain = BaseMode(mode), md = "MD" + KenwoodModes.First(x => x.Value == plain).Key + ";";
                    return IcomHasData(plain) ? new[] { md, plain == mode ? "DA0;" : "DA1;" } : new[] { md };
                },
                Signal = v => { int plus = overDots.Count(d => v >= d) * 10; return plus > 0 ? "S9+" + plus : "S" + (sDots.Count(d => v >= d) - 1); },
                SignalScale = SetupModel.SMeterScale(sDots, overDots),
                TransmitMeter = "Power", SwrScale = new MeterScale { Marks = new[] { new MeterMark(0, 0, "low"), new MeterMark(30, 1, "high") } },
                ReadInfo = KenwoodInfo,
                // The messages need Kenwood's VGS-1 unit in the radio, and go on the air only with VOX on.
                VoiceMessages = 4, VoiceWhen = voice, VoiceModesText = "SSB, AM or FM", PlayVoice = n => "PB" + n + ";", VoiceAsk = "PB;", StopVoice = new[] { "PB0;", "RX;" },
                VoicePlaying = a => a.Length == 6 ? a[2] != '0' : (bool?)null,
                VoiceSilentHint = "The message played but was not transmitted. Turn VOX on, then play it again.",
                Groups = new[]
                {
                    new SetupGroup { Title = "Receive", Column = 2, Parts = new object[] {
                        YSlide("Volume", "Volume", "AG0", 3, 0, 255).With(i => { i.Step = 5; i.Near = 4; i.Show = by255; }),
                        YSlide("RfGain", "RF gain", "RG", 3, 0, 255).With(i => { i.Step = 5; i.Near = 4; i.Show = by255; }),
                        YSlide("Squelch", "Squelch", "SQ0", 3, 0, 255).With(i => { i.Step = 5; i.Near = 4; i.Show = by255; }),
                        YChoice("Agc", "AGC", "GC", 1, "Off", "Slow", "Fast").Only(notFm),
                        YSlide("AgcTime", "AGC time", "GT", 2, 1, 20).Only(notFm).OnlyIf(s => s.Get("Agc") > 0),
                        YChoice("Blanker", "Noise blanker", "NB", 1, "Off", "1", "2").Only(notFm).Tip("For clicks and ignition noise"),
                        YSlide("BlankerLevel", "Blanker level", "NL", 3, 1, 10).Only(notFm).OnlyIf(s => s.Get("Blanker") > 0),
                        YChoice("Reduction", "Noise red.", "NR", 1, "Off", "1", "2").Tip("Noise reduction, for steady hiss. 2 is for CW"),
                        reduction,
                        YChoice("RxEqualizer", "SSB sound", "EQ10", 1, equal.Select(x => x == "Conventional" ? "Flat" : x).ToArray()).Only(IsSsb),
                        K(SetupKind.Switch, "Preamp", "Preamp", "PA", 1, 0, 1, 1).Tip("Off is better on noisy low bands"),
                        K(SetupKind.Switch, "Attenuator", "Attenuator", "RA", 2, 0, 1, 2).Tip("For very strong signals") } },
                    new SetupGroup { Title = "Filters", Column = 1, Parts = new object[] {
                        Y(SetupKind.Choice, "Filter", "IF filter", "FL", 1, 1, 2).With(i => i.Choices = new[] { "A", "B" }),
                        KFilter("HighCut", "High cut, Hz", "SH", high, s => high(s.Mode)).OnlyIf(s => !KWide(s)),
                        KFilter("LowCut", "Low cut, Hz", "SL", low, s => low(s.Mode)).OnlyIf(s => !KWide(s)),
                        KHzOrNumber(KFilter("Width", "Width, Hz", "SL", width, s => width(s.Mode)), cwOrFsk, "FW", width),
                        KHzOrNumber(KFilter("Shift", "Shift, Hz", "SH", shift, s => s.Variant == KenwoodS ? KShiftS : KShiftSg), IsCw, "IS ", shift),
                        YSwitch("FmNarrow", "FM narrow", "FW", 4).Only(x => BaseMode(x) == "FM"),
                        notch,
                        YSlide("NotchFreq", "Notch place", "BP", 3, 0, 127).Only(notFm),
                        YChoice("BeatCancel", "Beat cancel", "BC", 1, "Off", "1", "2").Only(x => IsSsbOrData(x) || BaseMode(x) == "AM").Tip("Takes out several whistles by itself") } },
                    new SetupGroup { Title = "CW", Column = 3, Parts = new object[] {
                        YSlide("CwSpeed", "Speed", "KS", 3, 4, 60).With(i => i.Show = v => v + " WPM"),
                        KMenu(SetupKind.Slider, "CwPitch", "Pitch", menu("034", "040"), 0, 14).With(i => i.Show = v => Hz(300 + v * 50)),
                        YSlide("BreakInDelay", "Break-in delay", "SD", 4, 0, 1000).With(i => { i.Step = 50; i.Show = v => v == 0 ? "Full" : v + " ms"; }),
                        KMenu(SetupKind.Slider, "SideTone", "Side tone level", menu("004", "006"), 0, 100, toSteps, toPercent).With(i => { i.Near = 6; i.Show = Percent; }),
                        YSwitch("BreakIn", "Break-in", "VX").Only(IsCw).Tip("Must be on for CW to go out"),
                        new SetupAction { Text = "Zero in", Send = new[] { "CA1;" }, Tip = "Tunes the station to your pitch. CW only", When = s => IsCw(s.Mode) } } },
                    new SetupGroup { Title = "Transmit", Column = 0, Parts = new object[] {
                        // Without the radio's Power fine menu it goes in steps of 5 W, downwards.
                        YSlide("Power", "Power", "PC", 3, 5, 100).Only(x => BaseMode(x) != "AM").With(i => { i.Near = 4; i.Show = v => v + " W"; }),
                        YSlide("PowerAm", "Power, AM", "PC", 3, 5, 25).Only(x => BaseMode(x) == "AM").With(i => { i.Near = 4; i.Show = v => v + " W"; }),
                        YSlide("MicGain", "Mic gain", "MG", 3, 0, 100).Only(x => !cwOrFsk(x)),
                        YSlide("Carrier", "Carrier level", "CG", 3, 0, 100).Only(x => !IsSsbOrData(x)),
                        processor("ProcessorLevel", "Processor in", 2), processor("ProcessorOut", "Processor out", 5),
                        YSwitch("Processor", "Processor", "PR").Only(x => IsSsbOrData(x) || BaseMode(x) == "AM").Tip("Speech processor"),
                        YChoice("TxEqualizer", "SSB TX sound", "EQ00", 1, equal).Only(IsSsb).Tip("The mic equalizer"),
                        KMenu(SetupKind.Choice, "TxLow", "TX low cut, Hz", s => IsSsbOrData(s.Mode) && !IsSsb(s.Mode) ? menu("027", "033")(s) : menu("025", "031")(s), 0, 5)
                            .Only(x => IsSsbOrData(x) || x == "AM").With(i => i.Choices = new[] { "10", "100", "200", "300", "400", "500" }),
                        KMenu(SetupKind.Choice, "TxHigh", "TX high cut, Hz", s => IsSsbOrData(s.Mode) && !IsSsb(s.Mode) ? menu("028", "034")(s) : menu("026", "032")(s), 0, 5)
                            .Only(x => IsSsbOrData(x) || x == "AM").With(i => i.Choices = new[] { "2500", "2600", "2700", "2800", "2900", "3000" }),
                        monitor,
                        YSlide("VoxGain", "VOX gain", "VG", 3, 0, 9),
                        YSlide("VoxDelay", "VOX delay", "VD", 4, 0, 3000).With(i => { i.Step = 150; i.Show = v => v + " ms"; }),
                        YSwitch("Vox", "VOX", "VX").Only(x => !IsCw(x)).Tip("The radio transmits when you speak"),
                        tuner,
                        new SetupAction { Text = "Tune now", Send = new[] { "AC111;" }, Transmits = true, When = s => !s.Transmitting, Tip = "TRANSMITS. Starts the antenna tuner" } } },
                    new SetupGroup { Title = "Radio", Column = 1, Parts = new object[] {
                        rit,
                        YSwitch("Clarifier", "RIT", "RT").NotSaved().Tip("Moves only the receiver"),
                        YSwitch("TxClarifier", "XIT", "XT").NotSaved().Tip("Moves only the transmitter"),
                        new SetupAction { Text = "RIT / XIT to 0", Send = new[] { "RC;" }, Tip = "Sets both back to 0", When = ritOrXit },
                        split,
                        new SetupAction { Text = "A = B", Send = new[] { "VV;" }, Tip = "Copies this VFO to the other one" },
                        YSwitch("TxListen", "Listen on TX", "TS").NotSaved().Tip("Listen on the transmit frequency while in split"),
                        antenna, rxAntenna,
                        K(SetupKind.Switch, "Lock", "Lock the dial", "LK", 1, 0, 1, 1, "0").NotSaved().Tip("The radio's dial does nothing while this is on"),
                        new SetupAction { Text = "Quick save", Send = new[] { "QI;" }, Tip = "Keeps this frequency in the radio's quick memory" },
                        KMenu(SetupKind.Slider, "Light", "Radio light", menu("000", "002"), 0, 6) } },
                }
            };
            var first = new[] { "Agc", "Blanker", "Reduction" };        // before the levels that are refused without them
            m.Items = Collect(m.Groups, m.Equalizer, "Power", "PowerAm", "Tuner", "Vox").OrderBy(i => first.Contains(i.Key) ? 0 : 1).ToArray();
            return m;
        }
    }
}
