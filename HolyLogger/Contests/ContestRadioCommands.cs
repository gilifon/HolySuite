using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace HolyLogger.Contests
{
    // The commands that put one radio model into the state a simplex FM contest (Sukkot) is worked in:
    // VFO mode, simplex, no tone, no tone squelch. OmniRig does frequency and mode for every radio, but
    // not these, so each radio needs its own raw CAT commands - sent as OmniRig custom commands.
    //
    // Radio is OmniRig's own name for the radio (its RigType, the .ini file name: "ID-5100A"), because
    // that is what the connected rig is matched against. A command is written the way the Channels and
    // CW code already send them: hex bytes with spaces for Icom ("FE FE 8C E0 07 FD"), plain text for
    // the others ("VX0;"). An empty command is simply not sent.
    //
    // No Tone and No TSQL are kept apart even though on the ID-5100 they are one command: another radio
    // may need two. When the two are the same it is sent once.
    public class RadioCommandSet
    {
        [JsonProperty("radio")] public string Radio { get; set; } = "";
        [JsonProperty("vfo")] public string Vfo { get; set; } = "";
        [JsonProperty("simplex")] public string Simplex { get; set; } = "";
        [JsonProperty("no_tone")] public string NoTone { get; set; } = "";
        [JsonProperty("no_tsql")] public string NoTsql { get; set; } = "";
        // Wide FM, not FM-N: a narrow radio hears a wide station badly, and both are "FM" to OmniRig.
        [JsonProperty("fm_wide")] public string FmWide { get; set; } = "";
        // Auto Repeater puts a duplex shift back on by itself on the repeater part of the band, which
        // undoes Simplex - so it is switched off before the shift is cleared.
        [JsonProperty("no_auto_repeater")] public string NoAutoRepeater { get; set; } = "";

        // THE OPERATOR'S OWN COMMANDS for this radio (his request, 2026-12-03): any command he names
        // himself - "Preamp on", "Wide filter" - for any contest, HF too. Sent after the six above.
        [JsonProperty("own")] public List<RadioOwnCommand> Own { get; set; } = new List<RadioOwnCommand>();

        // The keys a contest's ticks are kept under (ContestRadioCommands.SelectionKey). Stable: never shown.
        public const string KeyVfo = "VFO", KeyFmWide = "FM-WIDE", KeyNoAutoRepeater = "NO-AUTO-REPEATER",
                            KeySimplex = "SIMPLEX", KeyNoTone = "NO-TONE", KeyNoTsql = "NO-TSQL";
        public const string OwnPrefix = "OWN:";
        public static string OwnKey(string name) => OwnPrefix + (name ?? "").Trim().ToUpperInvariant();

        [JsonIgnore]
        public bool IsEmpty => string.IsNullOrWhiteSpace(Radio) && string.IsNullOrWhiteSpace(Vfo)
                               && string.IsNullOrWhiteSpace(Simplex) && string.IsNullOrWhiteSpace(NoTone)
                               && string.IsNullOrWhiteSpace(NoTsql) && string.IsNullOrWhiteSpace(FmWide)
                               && string.IsNullOrWhiteSpace(NoAutoRepeater) && !HasOwn;

        [JsonIgnore]
        public bool HasOwn => Own != null && Own.Any(o => !string.IsNullOrWhiteSpace(o?.Command));

        // The commands a contest has ticked, in the order they go out: the six in their fixed order
        // (No TSQL dropped when it is No Tone's very command and that is going too), then his own.
        public List<string> CommandsToSend(Func<string, bool> picked)
        {
            var list = new List<string>();
            if (picked == null) return list;
            foreach (var kv in new[] { (KeyVfo, Vfo), (KeyFmWide, FmWide), (KeyNoAutoRepeater, NoAutoRepeater),
                                       (KeySimplex, Simplex), (KeyNoTone, NoTone) })
                if (picked(kv.Item1) && !string.IsNullOrWhiteSpace(kv.Item2)) list.Add(kv.Item2.Trim());
            if (picked(KeyNoTsql) && !string.IsNullOrWhiteSpace(NoTsql)
                && !(picked(KeyNoTone) && SameCommand(NoTsql, NoTone)))
                list.Add(NoTsql.Trim());
            foreach (var o in Own ?? new List<RadioOwnCommand>())
                if (o != null && !string.IsNullOrWhiteSpace(o.Command) && picked(OwnKey(o.Name))) list.Add(o.Command.Trim());
            return list;
        }

        // The commands to send, in order, with the empty ones left out and No TSQL dropped when it is the
        // same command as No Tone. Auto Repeater off comes before Simplex, or it would shift the radio
        // again straight after.
        public List<string> CommandsToSend()
        {
            var list = new List<string>();
            foreach (string c in new[] { Vfo, FmWide, NoAutoRepeater, Simplex, NoTone })
                if (!string.IsNullOrWhiteSpace(c)) list.Add(c.Trim());
            if (!string.IsNullOrWhiteSpace(NoTsql) && !SameCommand(NoTsql, NoTone)) list.Add(NoTsql.Trim());
            return list;
        }

        private static bool SameCommand(string a, string b)
            => string.Equals(Squash(a), Squash(b), StringComparison.OrdinalIgnoreCase);

        private static string Squash(string s) => new string((s ?? "").Where(ch => !char.IsWhiteSpace(ch)).ToArray());
    }

    // ── THE COMMAND LIBRARY (his request, 2026-12-03) ─────────────────────────────────────────────
    // "Most HolyLogger users will not be able to write a CAT command": Add Command offers ready-made
    // commands for the radio instead. Stage 1 reads them out of the radio's own OmniRig file - the very
    // commands OmniRig itself sends - so every radio OmniRig knows gets them at once. Stage 2 adds
    // commands from the makers' manuals, radio by radio (MakerRadios below); never a guessed one.
    public class LibraryCommand
    {
        public string Name { get; set; }       // what the operator picks, e.g. "Split off"
        public string Command { get; set; }    // as typed in the window: "FE FE 98 E0 0F 00 FD" or "RT0;"
        public string Source { get; set; }     // where it comes from, said beside it
        public string Group { get; set; }      // the sub-list it sits in: "Preamp", "AGC"…
    }

    public static class RadioCommandLibrary
    {
        // The OmniRig settings worth setting when a contest log opens, with plain names. Only fixed
        // commands - a section that takes a value (a frequency, an offset) is not offered.
        private static readonly (string Section, string Name)[] OmniRigOffered =
        {
            ("pmSplitOff", "Split off"), ("pmSplitOn", "Split on"),
            ("pmVfoA", "VFO A"), ("pmVfoB", "VFO B"), ("pmVfoEqual", "VFO A = B"),
            ("pmRitOff", "RIT off"), ("pmRit0", "Clear RIT"), ("pmXitOff", "XIT off"),
        };

        public static List<LibraryCommand> For(string radio)
        {
            var list = new List<LibraryCommand>();
            string name = (radio ?? "").Trim();
            if (name.Length == 0) return list;
            try
            {
                string folder = ContestRadioCommands.OmniRigRigsFolder();
                string file = folder == null ? null : Path.Combine(folder, name + ".ini");
                // Without OmniRig (Hamlib in use) there is no file; the maker's commands below are there all the same.
                var sections = file != null && File.Exists(file) ? ReadIni(file) : new Dictionary<string, Dictionary<string, string>>();
                foreach (var (section, label) in OmniRigOffered)
                {
                    if (!sections.TryGetValue(section, out var keys)) continue;
                    if (keys.ContainsKey("Value")) continue;   // takes a value: not a fixed command
                    if (!keys.TryGetValue("Command", out string raw)) continue;
                    string cmd = FromOmniRig(raw);
                    if (cmd == null) continue;
                    list.Add(new LibraryCommand { Name = label, Command = cmd, Source = "from OmniRig", Group = "Split, VFO, RIT" });
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            list.AddRange(FromMakerManual(name));
            return list;
        }

        // ── STAGE 2: COMMANDS FROM THE MAKER'S OWN MANUAL ───────────────────────────────────────────
        // Things OmniRig cannot set (preamp, attenuator, AGC, filter, noise blanker…), copied byte for
        // byte from the maker's CI-V / CAT reference - never guessed. Each radio names the manual its
        // list came from (all in the Radio Manuals folder). A command a manual does not give plainly is
        // left out rather than guessed. Shown as "from Icom's manual" etc. - no "not yet checked" (his
        // call, 2026-12-03: "checking all these commands will take years").
        //
        // A radio covers its OmniRig files: each name in Names, and that name with "-…" after it
        // ("IC-7610" also covers "IC-7610-DATA" and "IC-7610-DATA-FIL1").
        private class MakerRadio
        {
            public string[] Names;       // OmniRig file names (and the start of their variants)
            public string Prefix = "";   // bytes before the command, e.g. "FE FE 98 E0"; "" for text commands
            public string Suffix = "";   // bytes after it, e.g. "FD"
            public string Source;        // said beside the commands in the list
            public (string Group, string Name, string Body)[] Commands;
        }

        private static (string, string, string)[] Join(params (string, string, string)[][] parts)
            => parts.SelectMany(p => p).ToArray();

        private static (string, string, string)[] OffOn(string group, string what, string off, string on)
            => new[] { (group, what + " off", off), (group, what + " on", on) };

        // ── Icom CI-V pieces, each checked in every manual that uses it ──
        //   16 02 preamp, 11 attenuator (dB in BCD), 16 12 AGC, 06 mode+filter (mode 00 LSB, 01 USB,
        //   03 CW; filter 01-03), 16 22 NB, 16 40 NR, 16 41 auto notch, 16 44 compressor,
        //   16 47 break-in (00 off, 01 semi, 02 full), 16 4E DIGI-SEL, 16 55 roofing filter.
        private static readonly (string, string, string)[] IcomPreamp12 =
        {
            ("Preamp", "Preamp off", "16 02 00"), ("Preamp", "Preamp 1 on", "16 02 01"), ("Preamp", "Preamp 2 on", "16 02 02"),
        };

        private static (string, string, string)[] IcomAtt(params int[] dbSteps)
            => dbSteps.Select(db => ("Attenuator", db == 0 ? "Attenuator off" : "Attenuator " + db + " dB",
                                     "11 " + db.ToString("00"))).ToArray();

        private static (string, string, string)[] IcomAgc(string fast, string mid, string slow)
        {
            var l = new List<(string, string, string)> { ("AGC", "AGC fast", "16 12 " + fast) };
            if (mid != null) l.Add(("AGC", "AGC mid", "16 12 " + mid));
            l.Add(("AGC", "AGC slow", "16 12 " + slow));
            return l.ToArray();
        }

        private static readonly (string, string, string)[] IcomFilters =
            new[] { ("LSB", "00"), ("USB", "01"), ("CW", "03") }
                .SelectMany(m => new[] { "01", "02", "03" }
                    .Select(f => ("Filter", m.Item1 + " filter " + int.Parse(f), "06 " + m.Item2 + " " + f)))
                .ToArray();

        private static readonly (string, string, string)[] IcomNoise = Join(
            OffOn("Noise", "Noise blanker", "16 22 00", "16 22 01"),
            OffOn("Noise", "Noise reduction", "16 40 00", "16 40 01"),
            OffOn("Noise", "Auto notch", "16 41 00", "16 41 01"));

        private static readonly (string, string, string)[] IcomTx =
        {
            ("Transmit", "Speech compressor off", "16 44 00"), ("Transmit", "Speech compressor on", "16 44 01"),
            ("Transmit", "Break-in off", "16 47 00"), ("Transmit", "Semi break-in", "16 47 01"),
            ("Transmit", "Full break-in", "16 47 02"),
        };

        private static readonly (string, string, string)[] IcomDigiSel = OffOn("Receiver", "DIGI-SEL", "16 4E 00", "16 4E 01");
        private static readonly (string, string, string)[] IcomIpPlus = OffOn("Receiver", "IP+", "16 65 00", "16 65 01");

        private static (string, string, string)[] IcomRoofing(params (string Khz, string Data)[] r)
            => r.Select(x => ("Receiver", "Roofing filter " + x.Khz + " kHz", "16 55 " + x.Data)).ToArray();

        // ── Yaesu CAT pieces (P1 = 0: the main receiver) ──
        //   PA0n preamp (0 IPO, 1 AMP1, 2 AMP2), RA0n attenuator, GT0n AGC (1 fast, 2 mid, 3 slow,
        //   4 auto), NB0n, NR0n, BC0n auto notch, BIn break-in. PR (speech processor) differs per radio.
        private static readonly (string, string, string)[] YaesuAgc =
        {
            ("AGC", "AGC fast", "GT01;"), ("AGC", "AGC mid", "GT02;"), ("AGC", "AGC slow", "GT03;"), ("AGC", "AGC auto", "GT04;"),
        };

        private static readonly (string, string, string)[] YaesuNoise = Join(
            OffOn("Noise", "Noise blanker", "NB00;", "NB01;"),
            OffOn("Noise", "Noise reduction", "NR00;", "NR01;"),
            OffOn("Noise", "Auto notch", "BC00;", "BC01;"));

        private static readonly (string, string, string)[] YaesuPreamp12 =
        {
            ("Preamp", "Preamp off (IPO)", "PA00;"), ("Preamp", "AMP 1 on", "PA01;"), ("Preamp", "AMP 2 on", "PA02;"),
        };

        private static readonly (string, string, string)[] YaesuAtt6_12_18 =
        {
            ("Attenuator", "Attenuator off", "RA00;"), ("Attenuator", "Attenuator 6 dB", "RA01;"),
            ("Attenuator", "Attenuator 12 dB", "RA02;"), ("Attenuator", "Attenuator 18 dB", "RA03;"),
        };

        // Speech processor: "PR0" + off/on value - 1/2 on most, 0/1 on the FT-891 (its manual).
        private static (string, string, string)[] YaesuTx(string procOff, string procOn) => Join(
            OffOn("Transmit", "Speech processor", "PR0" + procOff + ";", "PR0" + procOn + ";"),
            OffOn("Transmit", "Break-in", "BI0;", "BI1;"));

        private const string IcomManual = "from Icom's manual";
        private const string YaesuManual = "from Yaesu's manual";

        private static readonly MakerRadio[] MakerRadios =
        {
            // ── ICOM ── address = the manual's default, the same as OmniRig's file.
            // IC-7610: "IC-7610 CI-V Reference" p. 2-4, 10. Attenuator 3-45 dB in 3 dB steps.
            new MakerRadio { Names = new[] { "IC-7610" }, Prefix = "FE FE 98 E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(IcomPreamp12, IcomAtt(0, 3, 6, 9, 12, 15, 18, 21, 24, 27, 30, 33, 36, 39, 42, 45),
                                IcomAgc("01", "02", "03"), IcomFilters, IcomNoise, IcomDigiSel, IcomIpPlus, IcomTx) },
            // IC-7760: "IC-7760 CI-V Reference" p. 3-5, 17 - same command set as the IC-7610.
            new MakerRadio { Names = new[] { "IC-7760" }, Prefix = "FE FE B2 E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(IcomPreamp12, IcomAtt(0, 3, 6, 9, 12, 15, 18, 21, 24, 27, 30, 33, 36, 39, 42, 45),
                                IcomAgc("01", "02", "03"), IcomFilters, IcomNoise, IcomDigiSel, IcomIpPlus, IcomTx) },
            // IC-7300 (first model): "IC-7300 Full Manual" ch. 19. IP+ is 1A 07 here (not 16 65).
            // "IC-7300" covers "IC-7300-DATA", not "IC-7300MK2".
            new MakerRadio { Names = new[] { "IC-7300" }, Prefix = "FE FE 94 E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(IcomPreamp12, IcomAtt(0, 20), IcomAgc("01", "02", "03"), IcomFilters, IcomNoise,
                                OffOn("Receiver", "IP+", "1A 07 00", "1A 07 01"), IcomTx) },
            // IC-7300MK2: "IC-7300MK2 CI-V Reference" p. 3-6, 16.
            new MakerRadio { Names = new[] { "IC-7300MK2" }, Prefix = "FE FE B6 E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(IcomPreamp12, IcomAtt(0, 20), IcomAgc("01", "02", "03"), IcomFilters, IcomNoise, IcomIpPlus, IcomTx) },
            // IC-705: "IC-705 CI-V Reference" p. 3-4, 16. On 2m/70cm the preamp is only off/on (01).
            new MakerRadio { Names = new[] { "IC-705" }, Prefix = "FE FE A4 E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(IcomPreamp12, IcomAtt(0, 20), IcomAgc("01", "02", "03"), IcomFilters, IcomNoise, IcomTx) },
            // IC-9700: "IC-9700 CI-V" p. 3-5, 13. 16 02 = preamp and external preamp together; 10 dB ATT.
            new MakerRadio { Names = new[] { "IC-9700" }, Prefix = "FE FE A2 E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(new[]
                {
                    ("Preamp", "Preamp off", "16 02 00"), ("Preamp", "Preamp on", "16 02 01"),
                    ("Preamp", "External preamp on", "16 02 02"), ("Preamp", "Preamp and external preamp on", "16 02 03"),
                }, IcomAtt(0, 10), IcomAgc("01", "02", "03"), IcomFilters, IcomNoise, IcomIpPlus, IcomTx) },
            // IC-7100: "IC-7100 Full Manual" p. 20-3, 20-4, 20-11. 12 dB ATT. Preamp 1 = "Preamp on" on 2m/70cm.
            new MakerRadio { Names = new[] { "IC-7100", "IC-7100e4" }, Prefix = "FE FE 88 E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(IcomPreamp12, IcomAtt(0, 12), IcomAgc("01", "02", "03"), IcomFilters, IcomNoise, IcomTx) },
            // IC-7200: "IC-7200 Advanced Instructions" p. 11-3. One preamp; AGC 01 fast, 02 slow (no mid);
            // its manual gives no filter byte for command 06, so no Filter list.
            new MakerRadio { Names = new[] { "IC-7200", "IC-7200v2", "IC-7200v2_2" }, Prefix = "FE FE 76 E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(OffOn("Preamp", "Preamp", "16 02 00", "16 02 01"), IcomAtt(0, 20),
                                IcomAgc("01", null, "02"), IcomNoise, IcomTx) },
            // IC-7410: "IC-7410 Instruction Manual" p. 102-103, 106. Roofing 00=15, 01=6, 02=3 kHz.
            new MakerRadio { Names = new[] { "IC-7410", "IC-7410 (1)", "IC-7410v2" }, Prefix = "FE FE 80 E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(IcomPreamp12, IcomAtt(0, 20), IcomAgc("01", "02", "03"), IcomFilters, IcomNoise,
                                IcomRoofing(("15", "00"), ("6", "01"), ("3", "02")), IcomTx) },
            // IC-7600: "IC-7600 Instruction Manual" p. 160-161. AGC 00 fast, 01 mid, 02 slow (one lower
            // than the others); ATT 6/12/18; roofing 00=15, 01=6, 02=3 kHz.
            new MakerRadio { Names = new[] { "IC-7600", "IC-7600v2" }, Prefix = "FE FE 7A E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(IcomPreamp12, IcomAtt(0, 6, 12, 18), IcomAgc("00", "01", "02"), IcomFilters, IcomNoise,
                                IcomRoofing(("15", "00"), ("6", "01"), ("3", "02")), IcomTx) },
            // IC-7850/7851: "IC-7850-7851 Instruction Manual" p. 18-3, 18-4. ATT 3-21 dB; roofing adds 1.2 kHz.
            new MakerRadio { Names = new[] { "IC-7850", "IC-7851" }, Prefix = "FE FE 8E E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(IcomPreamp12, IcomAtt(0, 3, 6, 9, 12, 15, 18, 21), IcomAgc("01", "02", "03"), IcomFilters, IcomNoise,
                                IcomDigiSel, IcomRoofing(("15", "00"), ("6", "01"), ("3", "02"), ("1.2", "03")), IcomTx) },
            // IC-9100: "IC-9100 Instruction Manual" p. 184-185. Roofing the other way round: 00=3, 01=6, 02=15 kHz.
            new MakerRadio { Names = new[] { "IC-9100", "IC-9100v2" }, Prefix = "FE FE 7C E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(IcomPreamp12, IcomAtt(0, 20), IcomAgc("01", "02", "03"), IcomFilters, IcomNoise,
                                IcomRoofing(("3", "00"), ("6", "01"), ("15", "02")), IcomTx) },
            // The next four from Icom's own download page (icomjapan.com, 2026-12-03). None of their
            // manuals gives a filter byte for command 06, so no Filter list.
            // IC-7000: "IC-7000 Instruction Manual" p. 143. One preamp; 12 dB ATT.
            new MakerRadio { Names = new[] { "IC-7000", "IC-7000v2" }, Prefix = "FE FE 70 E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(OffOn("Preamp", "Preamp", "16 02 00", "16 02 01"), IcomAtt(0, 12),
                                IcomAgc("01", "02", "03"), IcomNoise, IcomTx) },
            // IC-756PROIII: "IC-756PROIII Instruction Manual" p. 111-112. ATT 6/12/18.
            new MakerRadio { Names = new[] { "IC-756 Pro III" }, Prefix = "FE FE 6E E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(IcomPreamp12, IcomAtt(0, 6, 12, 18), IcomAgc("01", "02", "03"), IcomNoise, IcomTx) },
            // IC-756PROII: "IC-756PROII Instruction Manual" p. 79-80. Same set as the PRO III.
            new MakerRadio { Names = new[] { "IC-756 Pro II", "IC-756 Pro II_LSB" }, Prefix = "FE FE 64 E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(IcomPreamp12, IcomAtt(0, 6, 12, 18), IcomAgc("01", "02", "03"), IcomNoise, IcomTx) },
            // IC-756PRO: "IC-756PRO Instruction Manual" p. 79. Its break-in is only off/on (16 47 00/01).
            new MakerRadio { Names = new[] { "IC-756 Pro" }, Prefix = "FE FE 5C E0", Suffix = "FD", Source = IcomManual,
                Commands = Join(IcomPreamp12, IcomAtt(0, 6, 12, 18), IcomAgc("01", "02", "03"), IcomNoise,
                                OffOn("Transmit", "Speech compressor", "16 44 00", "16 44 01"),
                                OffOn("Transmit", "Break-in", "16 47 00", "16 47 01")) },

            // ── YAESU ── text commands.
            // FT-991A: "FT-991A CAT Reference". ATT is on/off; processor PR01 off, PR02 on. Only "FT-991A"
            // - the manual is for the A model (ID 0670); the FT-991 files are not covered.
            new MakerRadio { Names = new[] { "FT-991A" }, Source = YaesuManual,
                Commands = Join(YaesuPreamp12, OffOn("Attenuator", "Attenuator", "RA00;", "RA01;"), YaesuAgc, YaesuNoise, YaesuTx("1", "2")) },
            // FT-891: "FT-891 CAT Reference". One preamp (AMP); processor PR00 off, PR01 on.
            new MakerRadio { Names = new[] { "FT-891", "FT-891 - WA2FZW" }, Source = YaesuManual,
                Commands = Join(new[] { ("Preamp", "Preamp off (IPO)", "PA00;"), ("Preamp", "Preamp on (AMP)", "PA01;") },
                                OffOn("Attenuator", "Attenuator", "RA00;", "RA01;"), YaesuAgc, YaesuNoise, YaesuTx("0", "1")) },
            // FTDX10: "FTDX10 CAT Reference". ATT 6/12/18 dB.
            new MakerRadio { Names = new[] { "FTDX10" }, Source = YaesuManual,
                Commands = Join(YaesuPreamp12, YaesuAtt6_12_18, YaesuAgc, YaesuNoise, YaesuTx("1", "2")) },
            // FTDX101D/MP: "FTDX101 CAT Reference". P1 0 = MAIN band.
            new MakerRadio { Names = new[] { "FTDX101D" }, Source = YaesuManual,
                Commands = Join(YaesuPreamp12, YaesuAtt6_12_18, YaesuAgc, YaesuNoise, YaesuTx("1", "2")) },
            // FT-710: "FT-710 CAT Reference (Japanese)" - command tables in English, read from the page.
            new MakerRadio { Names = new[] { "FT-710" }, Source = YaesuManual,
                Commands = Join(YaesuPreamp12, YaesuAtt6_12_18, YaesuAgc, YaesuNoise, YaesuTx("1", "2")) },

            // ── KENWOOD ── TS-590S / TS-590SG: "TS-590S-SG PC Command Reference". NT set is "NT P1 P2;".
            // No AGC here: its GT command is a time-constant number, not fast/slow.
            new MakerRadio { Names = new[] { "TS-590" }, Source = "from Kenwood's manual",
                Commands = Join(OffOn("Preamp", "Preamp", "PA0;", "PA1;"), OffOn("Attenuator", "Attenuator", "RA00;", "RA01;"),
                                new[]
                                {
                                    ("Noise", "Noise blanker off", "NB0;"), ("Noise", "Noise blanker 1 on", "NB1;"), ("Noise", "Noise blanker 2 on", "NB2;"),
                                    ("Noise", "Noise reduction off", "NR0;"), ("Noise", "Noise reduction 1 on", "NR1;"), ("Noise", "Noise reduction 2 on", "NR2;"),
                                    ("Noise", "Notch off", "NT00;"), ("Noise", "Auto notch on", "NT10;"),
                                    ("Noise", "Beat cancel off", "BC0;"), ("Noise", "Beat cancel 1 on", "BC1;"), ("Noise", "Beat cancel 2 on", "BC2;"),
                                },
                                OffOn("Transmit", "Speech processor", "PR0;", "PR1;")) },

            // TS-480HX / TS-480SAT: "PC Control Command Reference for the TS-480HX/SAT" (2003/11/28,
            // Kenwood Europe's support page). GT 000 off / 001 fast / 002 slow (not in FM). No notch command.
            new MakerRadio { Names = new[] { "TS-480" }, Source = "from Kenwood's manual",
                Commands = Join(OffOn("Preamp", "Preamp", "PA0;", "PA1;"), OffOn("Attenuator", "Attenuator", "RA00;", "RA01;"),
                                new[]
                                {
                                    ("AGC", "AGC off", "GT000;"), ("AGC", "AGC fast", "GT001;"), ("AGC", "AGC slow", "GT002;"),
                                    ("Noise", "Noise blanker off", "NB0;"), ("Noise", "Noise blanker on", "NB1;"),
                                    ("Noise", "Noise reduction off", "NR0;"), ("Noise", "Noise reduction 1 on", "NR1;"), ("Noise", "Noise reduction 2 on", "NR2;"),
                                    ("Noise", "Beat cancel off", "BC0;"), ("Noise", "Beat cancel 1 on", "BC1;"), ("Noise", "Beat cancel 2 on", "BC2;"),
                                },
                                OffOn("Transmit", "Speech processor", "PR0;", "PR1;")) },

            // TS-2000 / TS-2000X: Instruction Manual B62-1221-50, "21 APPENDIX" PC commands (Kenwood
            // Europe's support page). No AGC here: its GT is a time-constant number (001-020), not
            // fast/slow. BC 1 = auto, 2 = manual. PA/RA act on the main transceiver.
            new MakerRadio { Names = new[] { "TS-2000" }, Source = "from Kenwood's manual",
                Commands = Join(OffOn("Preamp", "Preamp", "PA0;", "PA1;"), OffOn("Attenuator", "Attenuator", "RA00;", "RA01;"),
                                new[]
                                {
                                    ("Noise", "Noise blanker off", "NB0;"), ("Noise", "Noise blanker on", "NB1;"),
                                    ("Noise", "Noise reduction off", "NR0;"), ("Noise", "Noise reduction 1 on", "NR1;"), ("Noise", "Noise reduction 2 on", "NR2;"),
                                    ("Noise", "Auto notch off", "NT0;"), ("Noise", "Auto notch on", "NT1;"),
                                    ("Noise", "Beat cancel off", "BC0;"), ("Noise", "Beat cancel auto on", "BC1;"), ("Noise", "Beat cancel manual on", "BC2;"),
                                },
                                OffOn("Transmit", "Speech processor", "PR0;", "PR1;")) },

            // ── ELECRAFT ── K3 / K3S / KX3 / KX2: "K3S-K3-KX3-KX2 Programmer's Reference G5".
            // Preamp 2 (KXV3B) left out: it needs an option and a per-band menu setting.
            new MakerRadio { Names = new[] { "Elecraft K3", "Elecraft KX3", "Elecraft KX2" }, Source = "from Elecraft's manual",
                Commands = Join(OffOn("Preamp", "Preamp", "PA0;", "PA1;"), OffOn("Attenuator", "Attenuator", "RA00;", "RA01;"),
                                new[] { ("AGC", "AGC fast", "GT002;"), ("AGC", "AGC slow", "GT004;") },
                                OffOn("Noise", "Noise blanker", "NB0;", "NB1;")) },
        };

        // How many radio models have maker commands - for the record, and for the "how many" question.
        public static int MakerRadioCount => MakerRadios.Length;

        private static IEnumerable<LibraryCommand> FromMakerManual(string radio)
        {
            foreach (var m in MakerRadios)
            {
                bool match = m.Names.Any(n => string.Equals(radio, n, StringComparison.OrdinalIgnoreCase)
                                              || radio.StartsWith(n + "-", StringComparison.OrdinalIgnoreCase));
                if (!match) continue;
                foreach (var (group, label, body) in m.Commands)
                    yield return new LibraryCommand
                    {
                        Name = label,
                        Command = string.Join(" ", new[] { m.Prefix, body, m.Suffix }.Where(s => !string.IsNullOrEmpty(s))),
                        Source = m.Source,
                        Group = group
                    };
                yield break;
            }
        }

        // OmniRig writes a text command in brackets - "(RT0;)" - and bytes as hex with dots between
        // groups - "FEFE98E0.0F00.FD". The window writes them "RT0;" and "FE FE 98 E0 0F 00 FD".
        private static string FromOmniRig(string raw)
        {
            string s = (raw ?? "").Trim();
            if (s.Length == 0) return null;
            if (s.StartsWith("(") && s.EndsWith(")"))
            {
                string text = s.Substring(1, s.Length - 2);
                return text.Length > 0 && text.All(ch => char.IsLetterOrDigit(ch) || ch == ';' || ch == ' ') ? text : null;
            }
            string hex = s.Replace(".", "").Replace(" ", "");
            if (hex.Length == 0 || hex.Length % 2 != 0 || !hex.All(Uri.IsHexDigit)) return null;
            var bytes = new List<string>();
            for (int i = 0; i < hex.Length; i += 2) bytes.Add(hex.Substring(i, 2).ToUpperInvariant());
            return string.Join(" ", bytes);
        }

        // [section] -> key -> value. A section written twice (some files have [pmRit0] twice): the
        // first one counts. Lines starting with ';' are comments ("not supported").
        private static Dictionary<string, Dictionary<string, string>> ReadIni(string file)
        {
            var all = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> cur = null;
            foreach (string line in File.ReadAllLines(file))
            {
                string t = line.Trim();
                if (t.Length == 0 || t.StartsWith(";")) continue;
                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    string sec = t.Substring(1, t.Length - 2);
                    if (all.ContainsKey(sec)) { cur = null; continue; }
                    cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    all[sec] = cur;
                    continue;
                }
                int eq = t.IndexOf('=');
                if (cur != null && eq > 0) cur[t.Substring(0, eq).Trim()] = t.Substring(eq + 1).Trim();
            }
            return all;
        }
    }

    // One of the operator's own commands: his name for it, and the command (same form as the six).
    public class RadioOwnCommand
    {
        [JsonProperty("name")] public string Name { get; set; } = "";
        [JsonProperty("command")] public string Command { get; set; } = "";
    }

    // What the file holds: the contest the commands are for, and the radios' commands.
    public class ContestRadioSetup
    {
        [JsonProperty("contest_id")] public string ContestId { get; set; }
        // The radio shown when the window was last closed, so it opens on that radio again rather than
        // whichever one happens to be first in the file.
        [JsonProperty("last_radio")] public string LastRadio { get; set; }
        [JsonProperty("radios")] public List<RadioCommandSet> Radios { get; set; } = new List<RadioCommandSet>();
    }

    public static class ContestRadioCommands
    {
        // Its own file rather than a setting: it is a list of radios, not a preference. The radios and
        // their commands go with a profile since 2026-12-14 (his decision; see ProfileParts).
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "HolyLogger", "contest_radio_commands.json");

        // The radios offered in Contest Radio Setup: the OmniRig radio files (their exact names, spaces
        // and all) of transceivers that transmit on 2m, 70cm or both. OmniRig's files do not say which
        // bands a radio has, so the list is fixed here. Every OmniRig file is a radio OmniRig controls
        // by CAT. Left out: receivers (IC-R8500, AR8600...), HF-only radios, and the uncertain
        // (Elecraft K3 with a 2m module, SDR programs). Agreed with the operator 2026-09-19.
        //
        // Also left out (2026-09-29, his rule: no radio on the list without commands from its maker):
        // IC-970D and IC-275H - their Icom manuals have no command table at all, only "see the CT-17
        // manual" - and TH-F6A / TH-F7E - Kenwood's instruction manual has no PC commands, and the only
        // command list found is a ham's own (K9DCI), not Kenwood's.
        public static readonly IReadOnlyList<string> VhfUhfRadios = new[]
        {
            "IC- 820", "IC- 821", "IC-821PST",
            "IC-7000", "IC-7000v2", "IC-705", "IC-705-DATA",
            "IC-706", "IC-706 MKII", "IC-706 MKIIG",
            "IC-7100", "IC-7100-DATA-FIL1", "IC-7100e4", "IC-7100e4-DATA",
            "IC-910", "IC-9100", "IC-9100v2", "IC-9700", "IC-9700-DATA", "IC-9700-SAT",
            "ID-5100A",
            "FT-100 D", "FT-817", "FT-847", "FT-857", "FT-897", "FT-991", "FT-991-DATA", "FT-991A",
            "TS-2000",
        };

        // Where OmniRig keeps its .ini files, if that folder actually exists on this machine - so a
        // message can tell the operator exactly where to put a new one instead of saying "OmniRig's
        // Rigs folder" and leaving him to hunt for it.
        public static string OmniRigRigsFolder()
        {
            foreach (string pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                                          Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
            {
                try
                {
                    string dir = Path.Combine(pf, "Afreet", "OmniRig", "Rigs");
                    if (Directory.Exists(dir)) return dir;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            return null;
        }

        // The radio files really in OmniRig right now (names without .ini), read fresh on each call, so a
        // file the operator renamed or deleted in OmniRig is seen at once. Null when no OmniRig folder is
        // found - then nothing can be checked.
        public static HashSet<string> OmniRigRigFiles()
        {
            // With Hamlib in use: Hamlib's own list of radios, by the names used here.
            if (Hamlib.InUse)
            {
                var models = Hamlib.Models();
                return models == null ? null : new HashSet<string>(models.Select(m => Hamlib.RadioName(m.Name)), StringComparer.OrdinalIgnoreCase);
            }
            HashSet<string> files = null;
            foreach (string pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                                          Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
            {
                try
                {
                    string dir = Path.Combine(pf, "Afreet", "OmniRig", "Rigs");
                    if (!Directory.Exists(dir)) continue;
                    if (files == null) files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string f in Directory.GetFiles(dir, "*.ini"))
                        files.Add(Path.GetFileNameWithoutExtension(f));
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            return files;
        }

        // What a first run starts with. The models are the ID-5100A/E and the ID-5100D - there is no
        // plain "ID-5100" - so OmniRig's ID-5100.ini is not offered. CI-V address 8C.
        private static List<RadioCommandSet> Defaults() => new List<RadioCommandSet>
        {
            Id5100("ID-5100A"),
            Ic7100("IC-7100"),
            Ic7100("IC-7100-DATA-FIL1"),
            Ic7100("IC-7100e4"),
            Ic7100("IC-7100e4-DATA"),
            Ft991("FT-991"),
            Ft991("FT-991-DATA"),
            Ft991("FT-991A"),
            Ft857("FT-857"),
            Ft897("FT-897"),
            Ic910("IC-910"),
            Ts2000("TS-2000"),
            Ic9700("IC-9700"),
            Ic9700("IC-9700-DATA"),
            Ic9700("IC-9700-SAT"),
            Ic7000("IC-7000"),
            Ic7000("IC-7000v2"),
            Ic705("IC-705"),
            Ic705("IC-705-DATA"),
            Ic820("IC- 820"),
            Ic821("IC- 821"),
            Ic821("IC-821PST"),
            Ic706("IC-706"),
            Ic706Mk2("IC-706 MKII", "4E"),
            Ic706Mk2("IC-706 MKIIG", "58"),
            Ic9100("IC-9100"),
            Ic9100("IC-9100v2"),
            Ft817("FT-817"),
            Ft847("FT-847"),
            Ft100("FT-100 D"),
        };

        // IC-820H, CI-V address 42. From Icom's own IC-820H INSTRUCTION MANUAL, "Remote jack (CI-V)
        // information" COMMAND TABLE (scanned manual, read off the page image):
        //   07 alone = VFO mode.   06 05 = FM (the table's mode list has no narrow-FM code at all).
        //   0F 10 = Simplex selection.
        // The table has NO tone, tone squelch or menu command (no 16, no 1A), so No Tone, No TSQL and
        // No Auto Repeater stay EMPTY - they cannot be reached over CAT. NOT YET CHECKED ON A RADIO.
        private static RadioCommandSet Ic820(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "FE FE 42 E0 07 FD",
            FmWide = "FE FE 42 E0 06 05 FD",
            NoAutoRepeater = "",
            Simplex = "FE FE 42 E0 0F 10 FD",
            NoTone = "",
            NoTsql = "",
        };

        // IC-821H, CI-V address 4C. From Icom's own IC-821H INSTRUCTION MANUAL, COMMAND TABLE - the same
        // commands as the IC-820H: 07 = VFO mode, 06 05 = FM (no narrow code), 0F 10 = simplex; no tone,
        // tone squelch or menu command, so those three stay EMPTY. OmniRig's IC-821PST file is the same
        // IC-821 (made for PstRotator), so it gets the same commands. NOT YET CHECKED ON A RADIO.
        private static RadioCommandSet Ic821(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "FE FE 4C E0 07 FD",
            FmWide = "FE FE 4C E0 06 05 FD",
            NoAutoRepeater = "",
            Simplex = "FE FE 4C E0 0F 10 FD",
            NoTone = "",
            NoTsql = "",
        };

        // IC-706 (the first model), CI-V address 48. From Icom's own IC-706 INSTRUCTION MANUAL,
        // COMMAND TABLE: 07 = VFO mode; 06 05 = FM - the table says "Add 02 to select narrow IF
        // filters", so 06 05 without it is the normal (not narrow) filter. Its 0F command has only
        // Split OFF/ON - NO simplex/duplex codes - and there is no tone or menu command, so Simplex,
        // No Tone, No TSQL and No Auto Repeater stay EMPTY. NOT YET CHECKED ON A RADIO.
        private static RadioCommandSet Ic706(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "FE FE 48 E0 07 FD",
            FmWide = "FE FE 48 E0 06 05 FD",
            NoAutoRepeater = "",
            Simplex = "",
            NoTone = "",
            NoTsql = "",
        };

        // IC-706MKII (CI-V 4E) and IC-706MKIIG (CI-V 58), each from its OWN Icom instruction manual.
        //   Address: each manual's set-mode item "CI-V ADDRESS" shows the default - 4EH (MKII) and 58H
        //     (MKIIG). The MKII manual's data-format drawing still prints 48 (the old IC-706's), and the
        //     MKIIG's text still says 4EH; the set-mode default is what the radio really starts with.
        //   07 alone = VFO mode (MKII "VFO mode", MKIIG "Set to VFO").
        //   06 05 00 = FM, normal filter. Both manuals' footnote: "when normal or narrow operation is
        //     available, add 00 for normal operation or 01 for narrow"; and both filter tables list FM
        //     as Normal / Narrow only - so 00 is the wider of the two.
        // MKIIG only: 0F 10 = Simplex mode; 16 42 / 16 43 = TONE / TSQL setting. The MKIIG table does
        // NOT print the data value that means OFF for 16 42 / 16 43, so No Tone and No TSQL are left
        // EMPTY rather than assuming 00. The MKII's 0F has only Split OFF/ON and it has no 16 command,
        // so its Simplex is EMPTY too. Neither table has a menu (1A) command, so No Auto Repeater is
        // EMPTY on both. NOT YET CHECKED ON A RADIO.
        private static RadioCommandSet Ic706Mk2(string name, string civ) => new RadioCommandSet
        {
            Radio = name,
            Vfo = $"FE FE {civ} E0 07 FD",
            FmWide = $"FE FE {civ} E0 06 05 00 FD",
            NoAutoRepeater = "",
            Simplex = civ == "58" ? "FE FE 58 E0 0F 10 FD" : "",
            NoTone = "",
            NoTsql = "",
        };

        // IC-9100, CI-V address 7C. From Icom's own IC-9100 INSTRUCTION MANUAL, "18 CONTROL COMMAND":
        //   07 = Select VFO mode (listed as a command of its own, above 07 00 VFO A).
        //   0F 10 = Set simplex operation.
        //   16 42 00 / 16 43 00 = Repeater tone OFF / Tone squelch OFF.
        //   1A 05 0019 00 = Auto Repeater OFF.
        // FM wide is left EMPTY, as on the IC-9700: the mode command takes FIL1/FIL2/FIL3, and the
        // manual never says which one is wide for FM. NOT YET CHECKED ON A RADIO.
        private static RadioCommandSet Ic9100(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "FE FE 7C E0 07 FD",
            FmWide = "",
            NoAutoRepeater = "FE FE 7C E0 1A 05 00 19 00 FD",
            Simplex = "FE FE 7C E0 0F 10 FD",
            NoTone = "FE FE 7C E0 16 42 00 FD",
            NoTsql = "FE FE 7C E0 16 43 00 FD",
        };

        // FT-817. Five raw bytes, opcode LAST, P1 first (the same order as the FT-857). From Yaesu's own
        // FT-817 OPERATING MANUAL, "Opcode Command Chart":
        //   07, P1 = 08 : FM (the chart lists no FM-N code)      -> "08 00 00 00 07"
        //   09, P1 = 89 : SIMPLEX                                 -> "89 00 00 00 09"
        //   0A, P1 = 8A : CTCSS/DCS OFF (tone and decoder both)   -> "8A 00 00 00 0A"
        // VFO and No Auto Repeater EMPTY: the only VFO opcode is "VFO-A/B 81 Toggle", and there is no
        // command that writes a menu item, so ARS cannot be reached. NOT YET CHECKED ON A RADIO.
        private static RadioCommandSet Ft817(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "",
            FmWide = "08 00 00 00 07",
            NoAutoRepeater = "",
            Simplex = "89 00 00 00 09",
            NoTone = "8A 00 00 00 0A",
            NoTsql = "8A 00 00 00 0A",
        };

        // FT-847. Five raw bytes, D1 first, opcode (P1) last. From Yaesu's own FT-847 OPERATING MANUAL,
        // "Opcode Command Chart"; each command's P1 picks MAIN / SAT RX / SAT TX VFO, and MAIN is used:
        //   Operating Mode, D1 = 08 : FM (88 = FM(N)), P1 = 07 : MAIN VFO   -> "08 00 00 00 07"
        //   Repeater Shift, D1 = 89 : Simplex, opcode 09                    -> "89 00 00 00 09"
        //   CTCSS/DCS Mode, D1 = 8A : CTCSS/DCS OFF, P1 = 0A : MAIN VFO     -> "8A 00 00 00 0A"
        // The FT-847 answers CAT only after "CAT ON" (00 00 00 00 00); OmniRig's FT-847 file already
        // sends that when it starts. VFO and No Auto Repeater EMPTY: the chart has no VFO/memory command
        // and no menu command. NOT YET CHECKED ON A RADIO.
        private static RadioCommandSet Ft847(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "",
            FmWide = "08 00 00 00 07",
            NoAutoRepeater = "",
            Simplex = "89 00 00 00 09",
            NoTone = "8A 00 00 00 0A",
            NoTsql = "8A 00 00 00 0A",
        };

        // FT-100 / FT-100D. Five raw bytes, opcode last - but UNLIKE the FT-817/857/847, P1 is the FOURTH
        // byte (the manual's own example: Split ON = 00 00 00 01 01). From Yaesu's own FT-100 OPERATING
        // MANUAL, "Opcode Command Chart" (13 opcodes):
        //   05, P1 = 00 : VFO Mode, VFO-A (a real select, not a toggle)  -> "00 00 00 00 05"
        //   0C, P1 = 06 : FM (07 is W-FM)                                 -> "00 00 00 06 0C"
        //   84, P1 = 00 : Repeater Shift, Simplex                         -> "00 00 00 00 84"
        //   92, P1 = 00 : CTCSS/DCS OFF (tone and decoder both)           -> "00 00 00 00 92"
        // No Auto Repeater EMPTY: ARS is menu 44/45 and the chart has no menu command.
        // NOT YET CHECKED ON A RADIO.
        private static RadioCommandSet Ft100(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "00 00 00 00 05",
            FmWide = "00 00 00 06 0C",
            NoAutoRepeater = "",
            Simplex = "00 00 00 00 84",
            NoTone = "00 00 00 00 92",
            NoTsql = "00 00 00 00 92",
        };

        // TS-2000. Text commands, each ending in ';', from Kenwood's own TS-2000 INSTRUCTION MANUAL,
        // "21 APPENDIX" command reference: FR0;FT0; = select VFO A as both the RX and TX source (i.e.
        // leave Memory/Call mode); MD4; = FM, sent together with the filter width command so FM is
        // already on before the simplex command runs (OS is "valid only in FM mode"); FW0001; = DSP
        // receive filter WIDE (0000=Narrow); OS0; = simplex; TO0; = TONE (encode) OFF; CT0; = CTCSS
        // (the TSQL function on this radio) OFF - kept apart from TO, unlike the Icoms' single command.
        // NOT YET CHECKED ON A RADIO.
        //
        // No Auto Repeater is left EMPTY. Menu 43 ("Auto repeater offset") does exist (page 34), but the
        // manual gives no example of the EX command's string for that menu, only the command's general
        // format and a worked example for menu 00 - a guessed EX string was rejected by the operator.
        private static RadioCommandSet Ts2000(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "FR0;FT0;",
            FmWide = "MD4;FW0001;",
            NoAutoRepeater = "",
            Simplex = "OS0;",
            NoTone = "TO0;",
            NoTsql = "CT0;",
        };

        // IC-9700, CI-V address A2. From Icom's IC-9700 CI-V REFERENCE GUIDE command table:
        //   07 00 = Select the VFO mode, VFO A - UNLIKE the ID-5100/IC-7100/IC-910, this radio's "07"
        //     is a group header with no command of its own; "00" (Select VFO A) is what is actually sent.
        //   0F 10 = Set the simplex operation.
        //   16 42 00 / 16 43 00 = Repeater tone OFF / Tone squelch OFF.
        //   1A 05 0047 00 = Auto Repeater OFF (menu "SET > Function > Auto Repeater", 00=OFF, counted
        //     off the guide's own sequential menu-number list, since the two-column PDF put the numbers
        //     and their descriptions in different columns).
        // FM wide is left EMPTY: mode 06 05 takes an FIL1/FIL2/FIL3 filter byte, but the guide never
        // says which of the three is "wide" for FM (unlike the IC-7100's guide, which does). NOT YET
        // CHECKED ON A RADIO.
        private static RadioCommandSet Ic9700(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "FE FE A2 E0 07 00 FD",
            FmWide = "",
            NoAutoRepeater = "FE FE A2 E0 1A 05 00 47 00 FD",
            Simplex = "FE FE A2 E0 0F 10 FD",
            NoTone = "FE FE A2 E0 16 42 00 FD",
            NoTsql = "FE FE A2 E0 16 43 00 FD",
        };

        // IC-7000, CI-V default address 70h. From Icom's own IC-7000 INSTRUCTION MANUAL, "17 CONTROL
        // COMMAND" section (its own command table, not borrowed from another radio):
        //   07 alone = Select VFO mode (same bare command as the ID-5100/IC-7100/IC-910).
        //   0F 10 = Select simplex operation.
        //   16 42 00 / 16 43 00 = Repeater tone OFF / Tone squelch OFF.
        //   1A 05 0060 00 = "auto repeater set", 0=OFF (the table's own name for the setting).
        // FM wide is left EMPTY: command 06 (mode select) lists no filter-width sub-byte for FM at all,
        // and the only wide/narrow SSB-bandwidth commands found (1A 05 0003 etc.) are for SSB, not FM.
        // NOT YET CHECKED ON A RADIO.
        private static RadioCommandSet Ic7000(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "FE FE 70 E0 07 FD",
            FmWide = "",
            NoAutoRepeater = "FE FE 70 E0 1A 05 00 60 00 FD",
            Simplex = "FE FE 70 E0 0F 10 FD",
            NoTone = "FE FE 70 E0 16 42 00 FD",
            NoTsql = "FE FE 70 E0 16 43 00 FD",
        };

        // IC-705, CI-V address A4. From Icom's IC-705 CI-V REFERENCE GUIDE command table:
        //   07 00 = Select the VFO mode, VFO A (same group-header/sub-command split as the IC-9700).
        //   0F 10 = Set the simplex operation.
        //   16 42 00 / 16 43 00 = Repeater tone OFF / Tone squelch OFF.
        //   1A 05 0049 00 = Auto Repeater OFF ("Send/read the Auto Repeater setting", 00=OFF; menu
        //     number counted off the guide's own sequential list, same method as the IC-9700's).
        // FM wide is left EMPTY, for the same reason as the IC-9700: no FIL1/2/3 filter is documented
        // as "wide" for FM, and the radio's separate WFM mode (06) is FM broadcast reception, not a
        // wider voice filter. NOT YET CHECKED ON A RADIO.
        private static RadioCommandSet Ic705(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "FE FE A4 E0 07 00 FD",
            FmWide = "",
            NoAutoRepeater = "FE FE A4 E0 1A 05 00 49 00 FD",
            Simplex = "FE FE A4 E0 0F 10 FD",
            NoTone = "FE FE A4 E0 16 42 00 FD",
            NoTsql = "FE FE A4 E0 16 43 00 FD",
        };

        // IC-7100, CI-V address 88. Every command below is from Icom's IC-7100 ADVANCED INSTRUCTIONS,
        // section 20 (Control command): 07 = select the VFO mode; 06 + 05 01 = FM with FIL1 (the wide
        // filter; FIL2 is the narrow one); 0F 10 = set simplex; 16 42 00 = repeater tone OFF;
        // 16 43 00 = tone squelch OFF. NOT YET CHECKED ON A RADIO.
        //
        // Auto Repeater IS in the IC-7100's command table, unlike the ID-5100's: 1A 05 0020, "0=OFF,
        // 1=ON(DUP), 2=ON(DUP,TONE)". The manual calls the function U.S.A./Korea only, but the setting
        // is addressed all the same, and a radio that does not have it simply ignores the command.
        private static RadioCommandSet Ic7100(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "FE FE 88 E0 07 FD",
            FmWide = "FE FE 88 E0 06 05 01 FD",
            NoAutoRepeater = "FE FE 88 E0 1A 05 00 20 00 FD",
            Simplex = "FE FE 88 E0 0F 10 FD",
            NoTone = "FE FE 88 E0 16 42 00 FD",
            NoTsql = "FE FE 88 E0 16 43 00 FD",
        };

        // FT-991 / FT-991A. Text commands, each ending in ';', from Yaesu's FT-991 CAT OPERATION
        // REFERENCE MANUAL: MD0 + 4 = FM (B would be FM-N); OS0 + 0 = simplex, which the manual says
        // works in FM only - so it is sent after the mode; CT0 + 0 = CTCSS OFF, which is both the tone
        // and the tone squelch on this radio, so the same command stands in both boxes.
        //
        // Auto Repeater is Yaesu's ARS, and it is two menu items - 084 for 144 MHz and 085 for 430 MHz
        // - so the box holds both commands one after the other. NOT YET CHECKED ON A RADIO.
        //
        // VFO is left empty ON PURPOSE: the FT-991's only V/M command (VM;) is the front-panel key,
        // which TOGGLES between VFO and memory - sending it could put the radio INTO memory mode.
        private static RadioCommandSet Ft991(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "",
            FmWide = "MD04;",
            NoAutoRepeater = "EX0840;EX0850;",
            Simplex = "OS00;",
            NoTone = "CT00;",
            NoTsql = "CT00;",
        };

        // FT-857 / FT-857D. A DIFFERENT, OLDER protocol from the FT-991's: five raw bytes per command,
        // hex, with no ';' and no opcode letters - the last byte is the opcode, the other four are its
        // parameters (unused ones are 00). From Yaesu's own FT-857D OPERATING MANUAL, "CAT OPERATION"
        // appendix, the 16-row opcode chart:
        //   07 = Operating Mode, P1 in byte 1: 08 = FM, 88 = FM-N  -> FM wide = "08 00 00 00 07"
        //   09 = Repeater Offset, P1 = 89 for SIMPLEX               -> Simplex = "89 00 00 00 09"
        //        (F9 is Repeater Offset FREQUENCY - the manual's own example is "05, 43, 21, 00, [F9] =
        //        5.4321 MHz" - so the old "89 00 00 00 F9" set a 89.000000 MHz shift instead of simplex.)
        //   0A = CTCSS/DCS Mode, P1 = 8A for OFF - the ONE command that turns off both the tone encoder
        //        and the tone/DCS decoder, so No Tone and No TSQL are the same command here, as on the
        //        ID-5100 -> "8A 00 00 00 0A"
        // NOT YET CHECKED ON A RADIO.
        //
        // VFO and No Auto Repeater are left EMPTY. The FT-857 does have ARS (menu items 002/003), but
        // its whole CAT protocol is these 16 fixed opcodes - there is no "write a menu item" command
        // like the FT-991's EX, so ARS cannot be reached over CAT at all. And its only VFO-related
        // opcode (81) toggles between VFO-A and VFO-B; it says nothing about leaving memory mode, so
        // sending it is as likely to move the wrong way as the right one (same reasoning as the FT-991).
        // IC-910(H), CI-V address 60. From Icom's own IC-910H INSTRUCTION MANUAL, "Control command"
        // section (command table read column by column, each command's number vertically centered
        // over its own sub-commands - reconstructed from the PDF's text coordinates, not guessed):
        //   07 alone = Select the VFO mode (same bare command as the ID-5100 and IC-7100).
        //   06 05 01 = Set FM, normal (wide) filter. THE MANUAL IS WRONG HERE: its table prints 04=FM,
        //     and 06 04 left his IC-910 out of FM (2026-10-01). The radio's FM is 05 like every other
        //     Icom - Hamlib's IC-910 driver sends 05 with filter 01=normal / 02=narrow, and OmniRig's
        //     own IC-910 file reads FM back from the radio as 05.
        //   0F 10 = Set simplex operation (same as the ID-5100).
        //   16 42 00 / 16 43 00 = subaudible tone OFF / tone squelch OFF - two separate commands here,
        //     unlike the ID-5100's single 16 5D.
        // NOT YET CHECKED ON A RADIO.
        //
        // No Auto Repeater: EMPTY. The IC-910H is a fixed base station, and its command table has
        // nothing resembling the auto-repeater-shift feature the handheld/mobile Icoms have - repeater
        // duplex is set by hand (commands 0C/0D/0F), never automatically.
        private static RadioCommandSet Ic910(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "FE FE 60 E0 07 FD",
            FmWide = "FE FE 60 E0 06 05 01 FD",
            NoAutoRepeater = "",
            Simplex = "FE FE 60 E0 0F 10 FD",
            NoTone = "FE FE 60 E0 16 42 00 FD",
            NoTsql = "FE FE 60 E0 16 43 00 FD",
        };

        private static RadioCommandSet Ft857(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "",
            FmWide = "08 00 00 00 07",
            NoAutoRepeater = "",
            Simplex = "89 00 00 00 09",
            NoTone = "8A 00 00 00 0A",
            NoTsql = "8A 00 00 00 0A",
        };

        // FT-897 / FT-897D. The same five-raw-bytes protocol as the FT-857, but the values below were read
        // from the FT-897's OWN manual (page 62, "Opcode Command Chart", 17 opcodes), not copied from it:
        //   07 = Operating Mode, "P1 = 08 : FM", "P1 = 88 : FMN"   -> FM wide = "08 00 00 00 07"
        //   09 = Repeater Offset, "P1 = 89 : SIMPLEX"              -> Simplex = "89 00 00 00 09"
        //        (F9 is a DIFFERENT opcode, Repeater Offset FREQUENCY, whose P1~P4 are frequency digits.)
        //   0A = CTCSS/DCS Mode, "P1 = 8A : OFF" - the one command that turns off both the tone and the
        //        tone/DCS decoder, so No Tone and No TSQL are the same command -> "8A 00 00 00 0A"
        // NOT YET CHECKED ON A RADIO.
        //
        // VFO and No Auto Repeater are EMPTY, for the same reasons as the FT-857: the chart's only VFO
        // entry is "VFO-A/B 81 Toggle" - a toggle says nothing about leaving memory mode - and there is
        // no command that writes a menu item, so ARS cannot be reached over CAT at all.
        private static RadioCommandSet Ft897(string name) => new RadioCommandSet
        {
            Radio = name,
            Vfo = "",
            FmWide = "08 00 00 00 07",
            NoAutoRepeater = "",
            Simplex = "89 00 00 00 09",
            NoTone = "8A 00 00 00 0A",
            NoTsql = "8A 00 00 00 0A",
        };

        private static RadioCommandSet Id5100(string name) => new RadioCommandSet
        {
            Radio = name,
            // 07 alone = "Select the VFO mode" (Icom's ID-50 CI-V guide; no ID-5100 guide was found).
            // 07 00 - VFO A on the HF radios - was tried first and left the ID-5100 in memory mode.
            // 07 alone was checked on his ID-5100A on 2026-09-19.
            Vfo = "FE FE 8C E0 07 FD",
            Simplex = "FE FE 8C E0 0F 10 FD",
            NoTone = "FE FE 8C E0 16 5D 00 FD",
            NoTsql = "FE FE 8C E0 16 5D 00 FD",
            // 06 = send operating mode, then the mode and the filter: FM is 05 01, FM-N is 05 02
            // (ID-5100A/E full manual, section 13, "Operating mode"). Not checked on the radio yet.
            FmWide = "FE FE 8C E0 06 05 01 FD",
            // AUTO REPEATER IS LEFT EMPTY ON PURPOSE. The ID-5100's CI-V table has no 1A command at
            // all, so the setting cannot be changed over CAT; and the menu item itself exists only in
            // the U.S.A. and Korean versions - the European ID-5100E, which he has, has no such
            // setting. The column stays for a radio that can do it.
            NoAutoRepeater = "",
        };

        // The contest the operator picked in the window: the commands go out when a log of THIS contest
        // is opened, and for no other. Sukkot until he picks another - it is the contest this was built for.
        public const string DefaultContestId = "SUKKOT";

        // The contests offered in the window's Contest box: those with 2m or 70cm among their bands, since
        // every radio here is a VHF/UHF one.
        public static List<Contest> VhfUhfContests()
            => ContestService.All
                   .Where(c => c.Bands != null && c.Bands.Any(b => string.Equals(b, "2m", StringComparison.OrdinalIgnoreCase)
                                                                || string.Equals(b, "70cm", StringComparison.OrdinalIgnoreCase)))
                   .ToList();

        public static ContestRadioSetup Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                    return new ContestRadioSetup { ContestId = DefaultContestId, Radios = Defaults() };

                string json = File.ReadAllText(FilePath).TrimStart();
                // The first version of the file held the radios alone, with no contest.
                if (json.StartsWith("[", StringComparison.Ordinal))
                    return new ContestRadioSetup
                    {
                        ContestId = DefaultContestId,
                        Radios = JsonConvert.DeserializeObject<List<RadioCommandSet>>(json) ?? new List<RadioCommandSet>()
                    };

                var setup = JsonConvert.DeserializeObject<ContestRadioSetup>(json) ?? new ContestRadioSetup();
                if (setup.Radios == null) setup.Radios = new List<RadioCommandSet>();
                FillNewCommandsFromDefaults(setup.Radios);
                return setup;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                return new ContestRadioSetup { ContestId = DefaultContestId, Radios = Defaults() };
            }
        }

        // The commands HolyLogger ships for a radio, or null when it ships none. Used when the operator
        // picks a radio his file has nothing for: a setup made before that radio was added still gets
        // them, without old rows he deleted coming back.
        public static RadioCommandSet DefaultFor(string radio)
        {
            string name = (radio ?? "").Trim();
            if (name.Length == 0) return null;
            return Defaults().FirstOrDefault(d => string.Equals((d.Radio ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        // EVERY box a saved radio leaves empty is filled from the list HolyLogger ships for it. A file
        // written before FM wide existed gets that one; a row that is only a name - picked in the window
        // and never typed into - gets the lot, instead of showing five empty boxes and one filled in.
        // Anything the operator typed himself is left exactly as it is.
        private static void FillNewCommandsFromDefaults(List<RadioCommandSet> radios)
        {
            foreach (var saved in radios)
            {
                var d = Defaults().FirstOrDefault(x => string.Equals((x.Radio ?? "").Trim(), (saved.Radio ?? "").Trim(),
                                                                     StringComparison.OrdinalIgnoreCase));
                if (d == null) continue;
                // A command HolyLogger once shipped and found wrong is replaced, even though it is not
                // empty - the operator did not type it, HolyLogger did.
                if (string.Equals((saved.Radio ?? "").Trim(), "IC-910", StringComparison.OrdinalIgnoreCase)
                    && string.Equals((saved.FmWide ?? "").Trim(), "FE FE 60 E0 06 04 FD", StringComparison.OrdinalIgnoreCase))
                    saved.FmWide = d.FmWide;
                if (string.IsNullOrWhiteSpace(saved.Vfo)) saved.Vfo = d.Vfo;
                if (string.IsNullOrWhiteSpace(saved.FmWide)) saved.FmWide = d.FmWide;
                if (string.IsNullOrWhiteSpace(saved.NoAutoRepeater)) saved.NoAutoRepeater = d.NoAutoRepeater;
                if (string.IsNullOrWhiteSpace(saved.Simplex)) saved.Simplex = d.Simplex;
                if (string.IsNullOrWhiteSpace(saved.NoTone)) saved.NoTone = d.NoTone;
                if (string.IsNullOrWhiteSpace(saved.NoTsql)) saved.NoTsql = d.NoTsql;
            }
        }

        // The file as it is, for a profile exported to carry to another computer (see ProfileManager's
        // move kit). Null when there is no file - the defaults are then what the other computer gets too.
        internal static string ReadFileText()
        {
            try { return File.Exists(FilePath) ? File.ReadAllText(FilePath) : null; }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // And the other end: the file from the main computer put in place on this one.
        internal static void WriteFileText(string text)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, text);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        public static void Save(string contestId, string lastRadio, IEnumerable<RadioCommandSet> sets)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var setup = new ContestRadioSetup
                {
                    ContestId = contestId,
                    LastRadio = string.IsNullOrWhiteSpace(lastRadio) ? null : lastRadio.Trim(),
                    // A row with a name and no commands is not worth keeping: it only shadows the
                    // commands HolyLogger ships for that radio the next time the window opens.
                    Radios = sets.Where(s => s != null && !s.IsEmpty && (s.CommandsToSend().Count > 0 || s.HasOwn)).ToList()
                };
                File.WriteAllText(FilePath, JsonConvert.SerializeObject(setup, Formatting.Indented));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ── WHICH COMMANDS EACH CONTEST SENDS (his request, 2026-12-03) ──────────────────────────────
        // Kept with the contest's settings (ContestSettingsStore, key SelectionSetting), one line per
        // ticked command: "RADIO|KEY" - per radio, since each radio has its own commands.
        public const string SelectionSetting = "RADIO-SEND";

        public static string SelectionKey(string radio, string key)
            => (radio ?? "").Trim().ToUpperInvariant() + "|" + (key ?? "").Trim().ToUpperInvariant();

        public static bool TryLoadSelection(string contestId, out HashSet<string> selection)
        {
            selection = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!ContestSettingsStore.TryGetSaved(contestId, SelectionSetting, out string v)) return false;
            foreach (string line in (v ?? "").Split('\n'))
                if (line.Trim().Length > 0) selection.Add(line.Trim());
            return true;
        }

        public static void SaveSelection(string contestId, IEnumerable<string> selection)
        {
            if (string.IsNullOrWhiteSpace(contestId)) return;
            ContestSettingsStore.Save(contestId, new Dictionary<string, string>
            {
                { SelectionSetting, string.Join("\n", (selection ?? Enumerable.Empty<string>()).OrderBy(s => s)) }
            });
        }

        // Whether the contest sends this command of this radio. Never ticked for this contest: a
        // 2m/70cm contest sends the six as it always did (Sukkot), any other contest nothing.
        public static Func<string, bool> PickedFor(Contest c, string radio)
        {
            if (c == null) return k => false;
            if (TryLoadSelection(c.Id, out var sel)) return k => sel.Contains(SelectionKey(radio, k));
            if (VhfUhfContests().Contains(c))
                return k => !(k ?? "").StartsWith(RadioCommandSet.OwnPrefix, StringComparison.OrdinalIgnoreCase);
            return k => false;
        }

        // The commands for the radio OmniRig says is connected, or null when there are none.
        public static RadioCommandSet FindFor(ContestRadioSetup setup, string rigType)
        {
            if (setup?.Radios == null || string.IsNullOrWhiteSpace(rigType)) return null;
            return setup.Radios.FirstOrDefault(s => string.Equals((s.Radio ?? "").Trim(), rigType.Trim(),
                                                                  StringComparison.OrdinalIgnoreCase));
        }

        // A command made only of hex digits and spaces is meant as bytes, and every byte needs two
        // digits: "FE FE 8C E0 7 00 FD" would otherwise go out as the TEXT "FE FE 8C...", since that is
        // how a command that is not all two-digit bytes is sent. Returns false for such a typo.
        public static bool LooksValid(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return true;
            string t = command.Trim();
            if (!t.All(ch => Uri.IsHexDigit(ch) || ch == ' ')) return true;   // text command (Kenwood/Yaesu)
            string[] parts = t.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 1 && parts.All(p => p.Length == 2);
        }
    }
}
