using System;
using System.Collections.Generic;
using System.Linq;

namespace HolyParser
{
    // THE OFFICIAL MODE NAMES: the Mode and Submode lists of ADIF 3.1.8 (adif.org, 2026-10-12), exactly.
    // PSK31 is a real mode on the air, but its official form is MODE=PSK with SUBMODE=PSK31; as a mode by
    // itself a program may still read it, and may not write it. ModeResolver, beside this, is for reading.
    public static class AdifModes
    {
        // "MODE:SUBMODE,SUBMODE..."
        private static readonly string[] Official =
        {
            "AM",
            "ARDOP",
            "ATV",
            "CHIP:CHIP64,CHIP128",
            "CLO",
            "CONTESTI",
            "CW:PCW",
            "DIGITALVOICE:C4FM,DMR,DSTAR,FREEDV,M17",
            "DOMINO:DOM-M,DOM4,DOM5,DOM8,DOM11,DOM16,DOM22,DOM44,DOM88,DOMINOEX,DOMINOF",
            "DYNAMIC:FREEDATA,VARA HF,VARA SATELLITE,VARA FM 1200,VARA FM 9600",
            "FAX",
            "FM",
            "FSK441",
            "FSK:SCAMP_FAST,SCAMP_SLOW,SCAMP_VSLOW",
            "FT8",
            "HELL:FMHELL,FSKH105,FSKH245,FSKHELL,HELL80,HELLX5,HELLX9,HFSK,PSKHELL,SLOWHELL",
            "ISCAT:ISCAT-A,ISCAT-B",
            "JT4:JT4A,JT4B,JT4C,JT4D,JT4E,JT4F,JT4G",
            "JT6M",
            "JT9:JT9-1,JT9-2,JT9-5,JT9-10,JT9-30,JT9A,JT9B,JT9C,JT9D,JT9E,JT9E FAST,JT9F,JT9F FAST,JT9G,JT9G FAST,JT9H,JT9H FAST",
            "JT44",
            "JT65:JT65A,JT65B,JT65B2,JT65C,JT65C2",
            "MFSK:FSQCALL,FST4,FST4W,FT2,FT4,JS8,JTMS,JTTY,MFSK4,MFSK8,MFSK11,MFSK16,MFSK22,MFSK31,MFSK32,MFSK64,MFSK64L,MFSK128,MFSK128L,Q65",
            "MSK144",
            "MTONE:SCAMP_OO,SCAMP_OO_SLW",
            "MT63",
            "OFDM:RIBBIT_PIX,RIBBIT_SMS",
            "OLIVIA:OLIVIA 4/125,OLIVIA 4/250,OLIVIA 8/250,OLIVIA 8/500,OLIVIA 16/500,OLIVIA 16/1000,OLIVIA 32/1000",
            "OPERA:OPERA-BEACON,OPERA-QSO",
            "PAC:PAC2,PAC3,PAC4",
            "PAX:PAX2",
            "PKT",
            "PSK:8PSK125,8PSK125F,8PSK125FL,8PSK250,8PSK250F,8PSK250FL,8PSK500,8PSK500F,8PSK1000,8PSK1000F,8PSK1200F,FSK31,PSK10,PSK31,PSK63,PSK63F,PSK63RC10,PSK63RC20,PSK63RC32,PSK63RC4,PSK63RC5,PSK125,PSK125RC10,PSK125RC12,PSK125RC16,PSK125RC4,PSK125RC5,PSK250,PSK250RC2,PSK250RC3,PSK250RC5,PSK250RC6,PSK250RC7,PSK500,PSK500RC2,PSK500RC3,PSK500RC4,PSK800RC2,PSK1000,PSK1000RC2,PSKAM10,PSKAM31,PSKAM50,PSKFEC31,QPSK31,QPSK63,QPSK125,QPSK250,QPSK500,SIM31",
            "PSK2K",
            "Q15",
            "QRA64:QRA64A,QRA64B,QRA64C,QRA64D,QRA64E",
            "ROS:ROS-EME,ROS-HF,ROS-MF",
            "RTTY:ASCI",
            "RTTYM",
            "SSB:LSB,USB",
            "SSTV",
            "T10",
            "THOR:THOR-M,THOR4,THOR5,THOR8,THOR11,THOR16,THOR22,THOR25X4,THOR50X1,THOR50X2,THOR100",
            "THRB:THRBX,THRBX1,THRBX2,THRBX4,THROB1,THROB2,THROB4",
            "TOR:AMTORFEC,GTOR,NAVTEX,SITORB",
            "V4",
            "VOI",
            "WINMOR",
            "WSPR"
        };

        private static readonly Dictionary<string, string> Modes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string[]> Submodes = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);   // name -> { mode, submode }

        static AdifModes()
        {
            foreach (string line in Official)
            {
                string[] p = line.Split(':');
                Modes[p[0]] = p[0];
                if (p.Length > 1) foreach (string s in p[1].Split(',')) Submodes[s] = new[] { p[0], s };
            }
        }

        public static bool IsMode(string name) => Modes.ContainsKey((name ?? "").Trim());

        // The mode an official submode belongs to; null when it is not an official submode.
        public static string ModeOfSubmode(string name)
        {
            string[] p;
            return Submodes.TryGetValue((name ?? "").Trim(), out p) ? p[0] : null;
        }

        // THE SAME MODE UNDER TWO NAMES. FT4 and MFSK/FT4 are one thing: programs write the first, ADIF and the
        // Log Fixer the second. Whoever asks "is this the same contact?" must not take them for two.

        // The official mode a name belongs to, in capitals: FT4 -> MFSK, USB -> SSB, CW -> CW. A name ADIF does
        // not know stays as it is.
        public static string Family(string mode)
        {
            string m = (mode ?? "").Trim().ToUpperInvariant();
            return IsMode(m) ? m : ModeOfSubmode(m) ?? m;
        }

        // The official submode this pair names, in either field; "" when it names none.
        public static string SubmodeIn(string mode, string submode)
        {
            string m = (mode ?? "").Trim(), s = (submode ?? "").Trim();
            if (!IsMode(m)) return ModeOfSubmode(m) == null ? "" : Submodes[m][1];
            return Same(ModeOfSubmode(s), m) ? Submodes[s][1] : "";
        }

        // The same mode field, as always - or the same submode, written once by itself and once under its mode.
        public static bool SameMode(string mode1, string submode1, string mode2, string submode2)
        {
            if (Same((mode1 ?? "").Trim(), (mode2 ?? "").Trim())) return true;
            string s = SubmodeIn(mode1, submode1);
            return s.Length > 0 && s == SubmodeIn(mode2, submode2);
        }

        public enum Answer { Right, Fix, AskMode, AskSubmode }

        // Names that only say "digital", so they never contradict the submode beside them.
        private static readonly string[] OnlyDigital = { "DATA", "DIGI", "DIGITAL" };

        // Is this pair official? Fix: newMode and newSubmode hold the same thing by its official name, and
        // nothing the log says is lost. AskMode / AskSubmode: that one is not official, and only a person knows.
        // DATA and nothing more: true as far as it goes, and nobody can know which mode it was.
        public static bool IsOnlyDigital(string mode, string submode)
        {
            return string.IsNullOrWhiteSpace(submode) && OnlyDigital.Contains((mode ?? "").Trim(), StringComparer.OrdinalIgnoreCase);
        }

        public static Answer Check(string mode, string submode, out string newMode, out string newSubmode)
        {
            string m = (mode ?? "").Trim(), s = (submode ?? "").Trim();
            newMode = m; newSubmode = s;
            if (m.Length == 0) return Answer.Right;            // "No mode" is another question

            if (!IsMode(m))
            {
                string parent = ModeOfSubmode(m);
                // DATA with submode FT2 (4X1ZQ, 2027-01-01): the submode says what it was, and the rules say its mode.
                // FT8 is a mode by itself, so there it moves to the mode.
                if (parent == null && OnlyDigital.Contains(m, StringComparer.OrdinalIgnoreCase) && Family(s) != "SSB" && Family(s) != "CW")
                {
                    if (ModeOfSubmode(s) != null) { newMode = Submodes[s][0]; newSubmode = Submodes[s][1]; return Answer.Fix; }
                    if (IsMode(s)) { newMode = Modes[s]; newSubmode = ""; return Answer.Fix; }
                }
                if (parent == null) return Answer.AskMode;
                // the submode says something else than the mode: PSK31 with PSK63
                bool free = s.Length == 0 || Same(s, m) || Same(s, parent);
                if (!free) return Answer.AskMode;
                newMode = parent; newSubmode = Submodes[m][1];
                return Answer.Fix;
            }

            if (s.Length == 0) return Answer.Right;
            if (Same(ModeOfSubmode(s), m)) return Answer.Right;
            if (Same(s, m)) { newSubmode = ""; return Answer.Fix; }      // SSB / SSB: it only repeats the mode
            return Answer.AskSubmode;
        }

        // THE SUBMODE AFTER THE MODE WAS CHANGED BY HAND. FT4 stayed behind when MFSK became CW (2027-01-01), and the
        // contact went to LoTW and into ADIF files as both. One that does not fit the new mode goes. It stays when the
        // mode is the same, when the new mode only says "digital", and when ADIF does not know the new mode.
        public static string SubmodeAfter(string oldMode, string newMode, string submode)
        {
            string m = (newMode ?? "").Trim();
            if (string.IsNullOrWhiteSpace(submode) || m.Length == 0 || Same((oldMode ?? "").Trim(), m)) return submode;
            if (!IsMode(m) && ModeOfSubmode(m) == null && !OnlyDigital.Contains(m, StringComparer.OrdinalIgnoreCase)) return submode;
            string mode, sub;
            Answer a = Check(m, submode, out mode, out sub);
            return a == Answer.Right || a == Answer.Fix ? submode : "";
        }

        // The mode of a contact changed by hand, and its submode with it.
        public static void ChangeMode(QSO qso, string newMode)
        {
            qso.SUBMode = SubmodeAfter(qso.Mode, newMode, qso.SUBMode);
            qso.Mode = newMode;
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
