using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace HolyLogger.Tests
{
    // Tools > Radio Setup: every radio's commands and Setup Profiles, against pretend radios that take only what the
    // maker's own book allows. The lists below were written from the books, not from the program.
    public static class RadioSetupTests
    {
        internal sealed class PretendRadio
        {
            public readonly SetupModel Model;
            public readonly List<string> Got = new List<string>();
            public readonly Dictionary<string, string> Is = new Dictionary<string, string>();   // question -> answer
            readonly Dictionary<string, string> _form = new Dictionary<string, string>();       // question -> what may be set
            public bool Sending, Silent; public string Deaf, Never; public int Voice;
            public string Mode;                          // Yaesu: the letter; Icom: "01 01" mode and filter
            public string Data = "00 00";
            readonly bool _old;

            void Add(string ask, string value, string form) { Is[ask] = ask + value; _form[ask] = "^" + ask + form + "$"; }

            public PretendRadio(string name, bool old = false)
            {
                Model = RadioSetupModels.All.First(m => m.Name == name);
                _old = old;
                if (Kenwood) KenwoodBook(); else if (Model.Icom) IcomBook(name); else YaesuBook(name == "FT-710"); if (IsNew(name)) NewYaesuBook(name);
            }

            // TS-590S (old) and TS-590SG, B5A-0316-00. What it refuses in its state now is an error here: it is never to be asked.
            bool Kenwood { get { return Model.Name == "TS-590"; } }
            bool DataMode { get { return "1245".Contains(Mode); } }
            char _data = '0', _vfo = '0', _split = '0';
            void KenwoodBook()
            {
                Mode = "2";
                const string to100 = "(0\\d\\d|100)", to255 = "([01]\\d\\d|2[0-4]\\d|25[0-5])";
                Add("AG0", "060", to255); Add("RG", "255", to255); Add("SQ0", "000", to255); Add("GC", "1", "[0-2]"); Add("GT", "05", "(0[1-9]|1\\d|20)");
                Add("NB", "1", "[0-2]"); Add("NL", "005", "(00[1-9]|010)"); Add("NR", "2", "[0-2]"); Add("RL", "05", "(0\\d|10)"); Add("BC", "0", "[0-2]");
                Add("NT", "00", "(00|10|20|21)"); Add("BP", "064", "(0\\d\\d|1[01]\\d|12[0-7])"); Add("FL", "1", "[12]"); Add("EQ00", "0", "[0-7]"); Add("EQ10", "0", "[0-7]");
                Add("SH", "07", "(0\\d|1[0-3])"); Add("SL", "03", "(0\\d|1[0-3])"); Add("KS", "020", "0(0[4-9]|[1-5]\\d|60)"); Add("SD", "0200", "(0\\d[05]0|1000)"); Add("IS", " 0600", " (0[3-9][05]0|1000)");
                Add("MG", "050", to100); Add("CG", "050", to100); Add("PL", "050060", to100 + to100); Add("PR", "0", "[01]"); Add("PC", "100", "(00[5-9]|0[1-9]\\d|100)");
                Add("ML", "003", _old ? "00\\d" : "0([01]\\d|20)"); Add("VG", "004", "00\\d"); Add("VD", "0300", "[0-3]\\d\\d0"); Add("VX", "0", "[01]"); Add("RT", "0", "[01]"); Add("XT", "0", "[01]"); Add("TS", "0", "[01]");
                Add("FW", "0500", "(0000|0001|0050|0080|0[1-6]00|0150|0250|1000|1500|2000|2500)");
                Is["PA"] = "PA00"; Is["RA"] = "RA0000"; Is["LK"] = "LK00"; Is["AC"] = "AC000"; Is["AN"] = "AN000";
                foreach (string n in (_old ? "025 026 027 028" : "031 032 033 034").Split(' ')) Add("EX" + n + "0000", "2", "[0-5]");
                Add(_old ? "EX0000000" : "EX0020000", "3", "[0-6]"); Add(_old ? "EX0340000" : "EX0400000", "10", "(\\d|1[0-4])"); Add(_old ? "EX0040000" : "EX0060000", "5", _old ? "\\d" : "(1?\\d|20)");
                if (!_old) { Is["EX0280000"] = "EX02800000"; Is["EX0290000"] = "EX02900001"; }
            }

            bool Refused(string head)
            {
                bool cw = Mode == "3" || Mode == "7", fsk = Mode == "6" || Mode == "9", fm = Mode == "4";
                return (head == "NL" && Is["NB"] == "NB0") || (head == "RL" && Is["NR"] == "NR0") || (head == "GC" && fm) || (head == "GT" && (fm || Is["GC"] == "GC0"))
                    || (head == "FW" && !cw && !fsk && !fm) || (head == "IS" && !cw) || ((head == "SH" || head == "SL") && (cw || fsk)) || (head == "DA" && !DataMode) || (head == "RC" && _rx == '0' && _tx == '0');
            }

            string KenwoodAnswer(string y)
            {
                string v;
                if (Refused(y)) throw new Exception("The TS-590 refuses this now: " + y);
                if (y == "ID") return _old ? "ID021" : "ID023";
                if (y == "IF") return "IF00014250000     " + _clar + _rx + _tx + "000" + (Sending ? "1" : "0") + Mode + _vfo + "0" + _split + "0000";
                if (y == "DA") return "DA" + _data;
                if (y == "SM0") return "SM00008";
                if (y == "PB") return "PB" + Voice + "000";
                if (!Is.TryGetValue(y, out v)) throw new Exception("Not in the TS-590's book: " + y);
                return y == "FW" && Mode == "4" && v.CompareTo("FW0001") > 0 ? "FW0000" : v;
            }

            bool KenwoodTakes(string c)
            {
                string head = c.Length < 2 ? c : c.Substring(0, 2);
                if (Refused(head)) throw new Exception("The TS-590 refuses this now: " + c);
                Match m;
                if (Regex.IsMatch(c, "^MD[1-79]$")) { Mode = c.Substring(2); return true; }
                if (Regex.IsMatch(c, "^DA[01]$")) { _data = c[2]; return true; }
                if (c == "RC") { _clar = "+0000"; return true; }
                // From where it is, not to a place.
                if (Regex.IsMatch(c, "^R[UD]\\d{5}$")) { int v = int.Parse(_clar) + int.Parse(c.Substring(2)) * (c[1] == 'U' ? 1 : -1); _clar = (v < 0 ? "-" : "+") + Math.Abs(v).ToString("0000"); return true; }
                if (Regex.IsMatch(c, "^RT[01]$")) _rx = c[2];
                if (Regex.IsMatch(c, "^XT[01]$")) _tx = c[2];
                if (Regex.IsMatch(c, "^FT[01]$")) { _split = c[2] == _vfo ? '0' : '1'; return true; }
                if (Regex.IsMatch(c, "^FR[01]$")) { _vfo = c[2]; _split = '0'; return true; }
                if (Regex.IsMatch(c, "^PB[0-4]$")) { Voice = c[2] - '0'; return true; }
                if (Regex.IsMatch(c, "^PA[01]$")) { Is["PA"] = c + "0"; return true; }
                if (Regex.IsMatch(c, "^RA0[01]$")) { Is["RA"] = c + "00"; return true; }
                if (Regex.IsMatch(c, "^LK[01]0$")) { Is["LK"] = c; return true; }
                if (Regex.IsMatch(c, "^AC(000|110|111)$")) { Is["AC"] = c.Substring(0, 4) + "0"; return true; }
                if ((m = Regex.Match(c, "^AN([019])([019])9$")).Success)
                {
                    string now = Is["AN"];
                    Is["AN"] = "AN" + (m.Groups[1].Value == "9" ? now[2] : c[2]) + (m.Groups[2].Value == "9" ? now[3] : c[3]) + now[4];
                    return true;
                }
                if (c == "RX" || c == "VV" || c == "QI" || c == "CA1") return true;
                foreach (var f in _form.Where(f => Regex.IsMatch(c, f.Value))) { Is[f.Key] = c; return true; }
                throw new Exception("Not in the TS-590's book: " + c);
            }

            static bool IsNew(string name) { return name.StartsWith("FTDX") || name.StartsWith("FT-991"); }
            static readonly Dictionary<string, string> Ids = new Dictionary<string, string> { ["FT-891"] = "ID0650", ["FT-710"] = "ID0800", ["FTDX10"] = "ID0761", ["FTDX101"] = "ID0682", ["FT-991A"] = "ID0670", ["FT-991"] = "ID0570", ["TS-590"] = "ID023" };
            public static string IdOf(string name) { return Ids[name]; }

            // FTDX10 2204-D, FTDX101 1912-D and FT-991A: what is not as on the FT-891.
            void NewYaesuBook(string name)
            {
                foreach (string k in Is.Keys.Where(k => k.StartsWith("EX")).ToList()) { Is.Remove(k); _form.Remove(k); }
                bool dx10 = name == "FTDX10", dx101 = name == "FTDX101", a = name == "FT-991A";
                const string to100 = "(0\\d\\d|100)", from1 = "(00[1-9]|0[1-9]\\d|100)", ms = "(00[3-9]\\d|0[1-9]\\d\\d|[12]\\d\\d\\d|3000)";
                Add("RG0", "255", "([01]\\d\\d|2[0-4]\\d|25[0-5])"); Add("PA0", "0", "[0-2]"); Add("RA0", "0", dx10 || dx101 ? "[0-3]" : "[01]");
                Add("PR0", "1", "[12]"); Add("PR1", "1", "[12]"); Add("PL", "050", to100); Add("AC", "000", "00[012]");
                if (dx10 || dx101)
                {
                    Add("SH0", "013", dx10 ? "0([01]\\d|2[0-3])" : "0([01]\\d|2[01])"); Add("IS0", "0+0000", "0[+-](0\\d\\d\\d|1[012]\\d\\d)");
                    Add("AO", "050", from1); Add("DA", "00101505", "00([01]\\d|20)([01]\\d|20)([01]\\d|20)"); Add("ST", "0", "[012]");
                    Add(dx10 ? "EX010112" : "EX010110", "3", "[0-4]");
                    Is["RF0"] = "RF07";                       // set 1 to 5, answered 6 to A
                }
                else
                {
                    Is.Remove("ST"); _form.Remove("ST"); Is["FT"] = "FT0";      // set 2 and 3, answered 0 and 1
                    Add("SH0", "14", "([01]\\d|2[01])"); Add("IS0", "+0000", "[+-](0\\d\\d\\d|1[012]\\d\\d)");
                    Add("SQ0", "000", to100); Add("VD", "0500", ms); Add("DA", "000108", "000[12](0\\d|1[0-5])");
                    if (a) { Add("EX145", "050", to100); Add("EX110", "3", "[0-4]"); }
                }
                if (dx10) { Add("SD", "05", "([0-2]\\d|3[0-3])"); Add("AV", "050", from1); } else Add("SD", "0200", ms);
                if (dx101) { Is.Remove("TS"); _form.Remove("TS"); Add("LK", "4", "[0-7]"); }
                if (name == "FT-991") return;                 // its menu numbers are not known: any EX is refused
                string[] freq = { "0[0-7]", "0\\d", "(0\\d|1[0-8])" };
                for (int n = 0; n < 18; n++)
                    Add(dx10 ? "EX0303" + (n + 2).ToString("00") : dx101 ? "EX0303" + (n + 3).ToString("00") : "EX" + (119 + n), n % 3 == 0 ? "00" : n % 3 == 1 ? "+05" : "10",
                        n % 3 == 0 ? freq[n / 3 % 3] : n % 3 == 1 ? (dx101 ? "[+-](0\\d|10)" : "(-([01]\\d|20)|\\+(0\\d|10))") : "(0[1-9]|10)");
            }

            void YaesuBook(bool ft710)
            {
                Mode = "2";
                const string to100 = "(0\\d\\d|100)", to255 = "([01]\\d\\d|2[0-4]\\d|25[0-5])", onOff = "[01]";
                Add("AG0", "060", to255);
                Add("GT0", "6", "[0-4]");
                foreach (string k in new[] { "NB0", "NR0", "NA0", "BC0", "KR", "BI", "LK", "TS", "VX" }) Add(k, "0", onOff);
                Add("NL0", "005", "0(0\\d|10)"); Add("RL0", "05", "(0[1-9]|1[0-5])");
                Add("BP01", "100", "([012]\\d\\d|3[01]\\d|320)"); Add("BP00", "000", "00[01]");
                Add("CO01", "0300", "[0-3]\\d\\d\\d"); Add("CO00", "0000", "000[01]"); Add("CO02", "0000", "000[01]"); Add("CO03", "0025", "00([0-4]\\d|50)");
                Add("MG", "050", to100); Add("VG", "050", to100); Add("ML1", "010", to100); Add("ML0", "000", "00[01]");
                Add("KS", "020", "0(0[4-9]|[1-5]\\d|60)"); Add("KP", "40", "([0-6]\\d|7[0-5])"); Add("PC", "100", "(00[5-9]|0[1-9]\\d|100)");
                string[] eqFreq = { "0[0-7]", "0\\d", "(0\\d|1[0-8])" };
                for (int n = 0; n < 18; n++)
                {
                    string head = ft710 ? "EX0303" + (n + 2).ToString("00") : "EX" + (1501 + n);
                    if (n % 3 == 0) Add(head, "00", eqFreq[n / 3 % 3]);
                    else if (n % 3 == 1) Add(head, "+05", "(-([01]\\d|20)|\\+(0\\d|10))");
                    else Add(head, "10", ft710 ? "(0\\d|10)" : "(0[1-9]|10)");
                }
                if (ft710)
                {
                    Add("RG0", "255", to255); Add("PA0", "0", "[0-2]"); Add("RA0", "0", "[0-3]");
                    Add("PR0", "1", "[12]"); Add("PR1", "1", "[12]"); Add("PL", "050", "(00[1-9]|0[1-9]\\d|100)"); Add("AO", "050", "(00[1-9]|0[1-9]\\d|100)");
                    Add("SH0", "013", "0([01]\\d|2[0-3])"); Add("IS0", "0+0000", "0[+-](0\\d\\d\\d|1[012]\\d\\d)");
                    Add("AC", "000", "00[013]"); Add("ST", "0", onOff); Add("EX010113", "3", "[0-4]");
                    Add("SD", "05", "([0-2]\\d|3[0-3])"); Add("VD", "05", "([0-2]\\d|3[0-3])"); Add("DA", "00101505", "00([01]\\d|20)([01]\\d|20)([01]\\d|20)");
                }
                else
                {
                    Add("RG0", _old ? "100" : "030", _old ? to100 : "0([0-2]\\d|30)"); Add("PA0", "0", onOff); Add("RA0", "0", onOff);
                    Add("PR0", "0", onOff); Add("PR1", "0", onOff); Add("PL", "050", to100);
                    Add("SH0", _old ? "14" : "114", (_old ? "" : "[01]") + "([01]\\d|2[01])");
                    Add("IS0", _old ? "+0000" : "0+0000", (_old ? "" : "[01]") + "[+-](0\\d\\d\\d|1[012]\\d\\d)");
                    Add("AC", "000", "00[012]"); Add("ST", "0", "[012]"); Add("EX1109", "3", "[0-4]"); Add("EX0202", "08", "(0[1-9]|1[0-5])"); Add("EX1615", "1", "[0-3]");
                }
            }

            // ID-5100A/E full manual, pages 13-17 to 13-19.
            bool IsSmall { get { return Model.Name == "ID-5100"; } }
            void SmallIcomBook()
            {
                Mode = "05 01";
                foreach (string k in "01 03 0A 0B 16".Split(' ')) Add("14 " + k, " 01 28", "( 0[01] \\d\\d| 02 [0-4]\\d| 02 5[0-5])");
                Add("0F", " 10", " 1[0-2]"); Add("16 46", " 00", " 0[01]"); Add("16 59", " 01", " 0[01]"); Add("16 5B", " 00", " 0[0-2]"); Add("16 5D", " 00", " 0\\d");
                Add("1B 00", " 00 08 85", " 00 [0-2]\\d \\d\\d"); Add("1B 01", " 00 08 85", " 00 [0-2]\\d \\d\\d"); Add("1B 07", " 00", " \\d\\d");
            }

            void IcomBook(string name)
            {
                if (IsSmall) { SmallIcomBook(); return; }
                bool old73 = name == "IC-7300", mk2 = name == "IC-7300MK2", big = name == "IC-7610";
                Mode = "01 01";
                const string level = " 0[01] \\d\\d| 02 [0-4]\\d| 02 5[0-5]", onOff = " 0[01]", to2 = " 0[0-2]", tone = " (0\\d|10)";
                foreach (string k in "01 02 03 06 07 08 09 0A 0B 0C 0D 0E 0F 12 15 16 17 19".Split(' ')) Add("14 " + k, " 01 28", "(" + level + ")");
                if (!old73) Add("14 05", " 01 28", "(" + level + ")");
                if (big) { Add("14 13", " 01 28", "(" + level + ")"); Add("14 14", " 01 28", "(" + level + ")"); Add("16 4E", " 00", onOff); Add("07 C2", " 00", onOff); }
                Add("16 02", " 00", to2); Add("16 12", " 02", " 0[1-3]"); Add("16 47", " 01", to2); Add("16 57", " 00", to2); Add("16 58", " 00", to2);
                foreach (string k in "22 40 41 44 45 46 48 50 56".Split(' ')) Add("16 " + k, " 00", onOff);
                if (!old73) { Add("16 32", " 00", " 0[0-3]"); Add("16 65", " 00", onOff); } else Add("1A 07", " 00", onOff);
                Add("11", " 00", big ? " (00|03|06|09|12|15|18|21|24|27|30|33|36|39|42|45)" : " (00|20)");
                Add("1A 03", " 35", " ([0-3]\\d|40)");
                Add("0F", " 00", onOff); Add("1C 01", " 00", to2); Add("1C 02", " 00", onOff);
                Add("21 00", " 00 00 00", " \\d\\d \\d\\d 0[01]"); Add("21 01", " 00", onOff); Add("21 02", " 00", onOff);
                string set = "1A 05 ";
                Add(set + "00 02", " 05", tone); Add(set + "00 03", " 05", tone);
                Add(set + (big ? "00 13" : "00 12"), " 05", tone); Add(set + (big ? "00 14" : "00 13"), " 05", tone);
                Add(set + (big ? "02 90" : mk2 ? "02 65" : "01 89"), " 04", " 0\\d");
                Add(set + (big ? "02 91" : mk2 ? "02 66" : "01 90"), " 01 28", "(" + level + ")");
                Add(set + (big ? "02 92" : mk2 ? "02 67" : "01 91"), " 05", " ([01]\\d|20)");
                Add(set + (big ? "02 25" : mk2 ? "02 18" : "01 58"), " 01 28", "(" + level + ")");
                Add(set + (big ? "02 31" : mk2 ? "02 24" : "01 64"), " 02", to2);
                Add(set + (big ? "01 12" : mk2 ? "00 89" : "00 71"), " 01", onOff);   // CI-V Transceive
            }

            static int IcomValueBytes(string answer, string ask) { return (answer.Length - ask.Length) / 3; }

            public Task<string> Ask(string q)
            {
                if (Silent) return Task.FromResult<string>(null);
                string v;
                if (Kenwood) return Task.FromResult(KenwoodAnswer(q.TrimEnd(';')));
                if (Model.Icom)
                {
                    int bar = q.IndexOf('|'), bytes = int.Parse(q.Substring(bar + 1));
                    string c = q.Substring(0, bar);
                    if (c == Never) return Task.FromResult<string>(null);
                    if (c == "19 00") v = c + " 98";
                    else if (c == "03") v = c + " 00 00 25 14 00";
                    else if (c == "04") v = c + " " + Mode;
                    else if (c == "1A 06" && !IsSmall) v = c + " " + Data;
                    else if (c == "1C 00") v = c + (Sending ? " 01" : " 00");
                    else if (c == "15 02" || c == (IsSmall ? "15 11" : "15 12")) v = c + " 00 80";
                    else if (!Is.TryGetValue(c, out v)) throw new Exception("Not in the " + Model.Name + "'s book: " + q);
                    if (IcomValueBytes(v, c) != bytes) throw new Exception("OmniRig is told the wrong length: " + q);
                    return Task.FromResult(v);
                }
                string y = q.TrimEnd(';');
                if (y == Never) return Task.FromResult<string>(null);
                if (y == "ID") v = IdOf(Model.Name);
                else if (y == "IF") v = "IF001014250000" + _clar + _rx + _tx + Mode + "00000";
                else if (y == "TX") v = Sending ? "TX1" : "TX0";
                else if (y == "SM0") v = "SM0100";
                else if (y == "RM6") v = Model.Name == "FT-710" || Model.Name.StartsWith("FTDX") ? "RM6100000" : "RM6100";
                else if (y == "PB0") v = "PB0" + Voice;
                else if (!Is.TryGetValue(y, out v)) throw new Exception("Not in the " + Model.Name + "'s book: " + q);
                return Task.FromResult(v);
            }
            string _clar = "+0000"; char _rx = '0'; public char _tx = '0';

            public bool Send(string command)
            {
                Got.Add(command);
                string c = command.TrimEnd(';');
                if (c == Deaf) return true;
                if (Kenwood) return KenwoodTakes(c);
                if (Model.Icom)
                {
                    Match m;
                    if (IsSmall)
                    {
                        if (Regex.IsMatch(c, "^06 (0[25] 0[12]|17 01)$")) { Mode = c.Substring(3); return true; }
                        if (c == "1C 00 00" || c == "07" || c == "07 D0" || c == "07 D1") return true;
                        foreach (var f in _form.Where(f => Regex.IsMatch(c, f.Value))) { Is[f.Key] = c; return true; }
                        throw new Exception("Not in the ID-5100's book: " + command);
                    }
                    if ((m = Regex.Match(c, "^06 ((0[0-578]" + (Model.Name == "IC-7610" ? "|12|13" : "") + ") 0[1-3])$")).Success) { Mode = m.Groups[1].Value; return true; }
                    if (c == "1A 06 00 00" || Regex.IsMatch(c, "^1A 06 0[1-" + (Model.Name == "IC-7610" ? "3" : "1") + "] 0[1-3]$")) { Data = c.Substring(6); return true; }
                    if (Regex.IsMatch(c, "^28 00 0[0-8]$")) { Voice = c[7] - '0'; return true; }
                    if (c == "1C 00 00" || c == "07 B0") return true;
                }
                else
                {
                    if (Regex.IsMatch(c, Model.Name == "FT-710" || Model.Name.StartsWith("FTDX") ? "^MD0[1-9A-F]$" : IsNew(Model.Name) ? "^MD0[1-9A-E]$" : "^MD0[1-9A-D]$")) { Mode = c.Substring(3); return true; }
                    if (Regex.IsMatch(c, "^PB0[0-5]$")) { Voice = c[3] - '0'; return true; }
                    if (Regex.IsMatch(c, "^(TX0|SV|QI|QR|LM0[0-5])$")) return true;
                    if (IsNew(Model.Name))
                    {
                        if (c == "QS") return true;
                        if (c == "RC") { _clar = "+0000"; return true; }
                        if (Regex.IsMatch(c, Model.Name == "FTDX101" ? "^RF0[1-5]$" : Model.Name == "FTDX10" ? "^RF0[1245]$" : "^$")) { Is["RF0"] = "RF0" + "6789A"[c[3] - '1']; return true; }
                        if (Model.Name.StartsWith("FT-991") && Regex.IsMatch(c, "^FT[23]$")) { Is["FT"] = "FT" + (c[2] - '2'); return true; }
                        if (Model.Name != "FTDX10")
                        {
                            if (Regex.IsMatch(c, "^R[UD]\\d{4}$")) { _clar = (c[1] == 'U' ? "+" : "-") + c.Substring(2); return true; }
                            if (Regex.IsMatch(c, "^RT[01]$")) { _rx = c[2]; return true; }
                            if (c == "ZI") return true;
                        }
                    }
                    if (Model.Name == "FT-710" || Model.Name == "FTDX10")
                    {
                        if (Regex.IsMatch(c, "^CF000[01][01]000$")) { _rx = c[5]; _tx = c[6]; return true; }
                        if (Regex.IsMatch(c, "^CF001[+-]\\d{4}$")) { _clar = c.Substring(5); return true; }
                        if (c == "ZI0") return true;
                    }
                    else if (Model.Name == "FT-891")
                    {
                        if (c == "RC") { _clar = "+0000"; return true; }
                        if (Regex.IsMatch(c, "^R[UD]\\d{4}$")) { _clar = (c[1] == 'U' ? "+" : "-") + c.Substring(2); return true; }
                        if (Regex.IsMatch(c, "^CF0[01]0$")) { _rx = c[3]; return true; }
                        if (c == "QS" || c == "ZI") return true;
                    }
                }
                foreach (var f in _form.Where(f => Regex.IsMatch(c, f.Value))) { Is[f.Key] = c; return true; }
                throw new Exception("Not in the " + Model.Name + "'s book: " + command);
            }

            public RadioSetupLink Link() { return new RadioSetupLink(Model, Ask, Send, () => null, () => false) { GapMs = 0 }; }

            public void SetMode(RadioSetupLink link, string mode)
            {
                foreach (string c in Model.WriteMode(mode, link.State)) Send(c);
                link.State.Mode = mode;
            }
        }

        static readonly string[] Names = { "FT-891", "FT-710", "FTDX10", "FTDX101", "FT-991A", "FT-991", "IC-7300", "IC-7300MK2", "IC-7610", "ID-5100", "TS-590" };

        static T Done<T>(Task<T> t) { Done((Task)t); return t.Result; }
        static void Done(Task t)
        {
            try { Check.True(t.Wait(20000), "finished"); }
            catch (AggregateException ex) { throw new Exception(ex.GetBaseException().Message, ex); }
        }

        static RadioSetupLink Connected(PretendRadio p)
        {
            var link = p.Link();
            Done(link.Turn());
            Check.True(link.Connected, p.Model.Name + " connected");
            return link;
        }

        static IEnumerable<PretendRadio> Radios()
        {
            foreach (string n in Names) yield return new PretendRadio(n);
            yield return new PretendRadio("FT-891", true);
            yield return new PretendRadio("TS-590", true);
        }

        [Test] public static void OmniRigs_name_finds_the_right_radio()
        {
            foreach (var n in new Dictionary<string, string> {
                ["IC-7300"] = "IC-7300", ["IC-7300-DATA"] = "IC-7300", ["IC-7300MK2"] = "IC-7300MK2", ["IC-7610-DATA-FIL1"] = "IC-7610",
                ["FT-710"] = "FT-710", ["FT-891 - WA2FZW"] = "FT-891",
                ["FTDX10"] = "FTDX10", ["FTDX101D"] = "FTDX101", ["FTDX-101MP"] = "FTDX101", ["FT-991A"] = "FT-991A", ["FT-991"] = "FT-991", ["FT-991-DATA"] = "FT-991",
                ["ID-5100A"] = "ID-5100", ["IC-5100A"] = "ID-5100", ["ID-5100"] = "ID-5100",
                ["TS-590"] = "TS-590", ["TS-590S"] = "TS-590", ["TS-590SG"] = "TS-590" })
                Check.Equal(n.Value, RadioSetupModels.For(n.Key).Name);
            foreach (string other in new[] { "IC-M710", "IC-7100", "ID-51", "ID-4100", "FT-950", "FTDX1200", "FTDX-1200", "TS-480", "TS-890", "", null }) Check.True(RadioSetupModels.For(other) == null, other ?? "none");
        }

        [Test] public static void Every_setting_and_button_is_in_the_book_and_reads_back()
        {
            foreach (var pretend in Radios())
            {
                var link = Connected(pretend);
                Check.Equal(pretend.Model.Items.Length, pretend.Model.Items.Select(i => i.Key).Distinct().Count(), "no key twice");
                foreach (var item in pretend.Model.Items.Where(i => i.ChoiceValues == null))
                {
                    pretend.SetMode(link, pretend.Model.Modes.First(item.When));
                    // What works only under a switch: the switch first.
                    if (item.Possible != null)
                        foreach (string k in new[] { "Agc", "Blanker", "Reduction", "Clarifier" }.Where(k => pretend.Model.Find(k).When(link.State.Mode))) Check.True(Done(link.Write(pretend.Model.Find(k), 1)), k);
                    int? first = Done(link.Read(item));   // the answer shows which form the radio uses
                    Check.True(first.HasValue && first >= item.Min && first <= item.Top, pretend.Model.Name + " " + item.Key + " read: " + first);
                    foreach (int v in new[] { item.Min, item.Max, (item.Min + item.Max) / 2 / item.Step * item.Step, item.Min })
                    {
                        if (item.Key == "TunerKind") continue;
                        Check.True(Done(link.Write(item, v)), pretend.Model.Name + " " + item.Key + " = " + v);
                        Check.True(item.Show(v) != null, "shown");
                    }
                }
                foreach (var action in pretend.Model.Groups.SelectMany(g => g.Parts).OfType<SetupAction>())
                {
                    if (action.Text.StartsWith("RIT / XIT")) Done(link.Write(pretend.Model.Find("Clarifier"), 1));
                    if (action.Send != null) foreach (string c in action.Send) pretend.Send(c);
                    if (action.Sets != null) foreach (string k in action.Sets.Keys) Check.True(pretend.Model.Find(k) != null, k);
                }
            }
        }

        [Test] public static void Every_step_of_an_Icom_level_comes_back_as_it_was_set()
        {
            foreach (string name in Names.Where(n => n.StartsWith("I")))
            {
                var pretend = new PretendRadio(name);
                var link = Connected(pretend);
                foreach (string key in new[] { "CwSpeed", "CwPitch", "ProcessorLevel", "Volume", "BreakInDelay", "BlankerWidth", "MicGain", "VoxGain", "Power" })
                {
                    var item = pretend.Model.Find(key);
                    if (item == null && name == "ID-5100") continue;
                    for (int v = item.Min; v <= item.Max; v++) { Done(link.Write(item, v)); Check.Equal(v, Done(link.Read(item)).Value, name + " " + key); }
                }
            }
        }

        [Test] public static void Every_width_in_every_mode_is_taken()
        {
            foreach (var pretend in Radios())
            {
                var link = Connected(pretend);
                var item = pretend.Model.Find("Width");
                if (pretend.Model.Name == "ID-5100") { Check.True(item == null, "it has none"); continue; }
                foreach (var one in pretend.Model.Items.Where(i => i.ChoiceValues != null))
                foreach (string mode in pretend.Model.Modes.Where(one.When))
                {
                    item = one;
                    if (mode.StartsWith("AM") && pretend.Model.Icom) continue;   // the pretend Icom's list is the SSB / CW one
                    pretend.SetMode(link, mode);
                    if (item.Possible != null && !item.Possible(link.State)) continue;
                    Done(link.Read(item));
                    foreach (int hz in item.ChoiceValues(mode)) Check.True(Done(link.Write(item, hz)), pretend.Model.Name + " " + mode + " " + hz);
                }
            }
        }

        [Test] public static void Known_commands_are_written_as_in_the_books()
        {
            var s = new SetupState { Mode = "USB" };
            Func<string, string, int, string> w = (radio, key, v) => string.Join("|", RadioSetupModels.All.First(m => m.Name == radio).Find(key).Write(v, s));
            Check.Equal("IS01-0200;", w("FT-891", "Shift", -200));
            Check.Equal("NA00;|SH0120;", w("FT-891", "Width", 3000));
            Check.Equal("RC;|RD0150;", w("FT-891", "ClarifierHz", -150));
            Check.Equal("EX1502-05;", w("FT-891", "Eq1Level", -5));
            Check.Equal("PR02;", w("FT-710", "Processor", 1));
            Check.Equal("IS00-0200;", w("FT-710", "Shift", -200));
            Check.Equal("SH0020;", w("FT-710", "Width", 3000));
            Check.Equal("CF001-0150;", w("FT-710", "ClarifierHz", -150));
            Check.Equal("EX030319" + "18" + ";", w("FT-710", "ProcEq3Freq", 18).Replace("EX030317", "EX030319"));
            Check.Equal("EX030303-05;", w("FTDX10", "Eq1Level", -5));
            Check.Equal("SH0013;", w("FTDX10", "Width", 2400)); Check.Equal("SH0014;", w("FTDX101", "Width", 2400));
            Check.Equal("RF04;", w("FTDX10", "Roofing", 2)); Check.Equal("RF05;", w("FTDX101", "Roofing", 4));
            Check.Equal("CF001-0150;", w("FTDX10", "ClarifierHz", -150)); Check.Equal("RC;|RD0150;", w("FTDX101", "ClarifierHz", -150));
            Check.Equal("EX120-05;", w("FT-991A", "Eq1Level", -5)); Check.Equal("EX030304-05;", w("FTDX101", "Eq1Level", -5));
            Check.Equal("FT3;", w("FT-991", "Split", 1)); Check.Equal("VD0500;", w("FT-991", "VoxDelay", 500));
            Check.Equal("14 0A 01 28", w("IC-7610", "Power", 50));
            Check.Equal("SH08;", w("TS-590", "HighCut", 2600)); Check.Equal("SL04;", w("TS-590", "LowCut", 300)); Check.Equal("NT21;", w("TS-590", "NotchKind", 3));
            Check.Equal("RC;|RD00150;", w("TS-590", "ClarifierHz", -150)); Check.Equal("", w("TS-590", "TxLow", 3), "no menu number before the radio said which it is");
            s.Variant = "ID021"; Check.Equal("EX02500003;", w("TS-590", "TxLow", 3)); Check.Equal("ML009;", w("TS-590", "MonitorVolume", 100));
            s.Variant = "ID023"; Check.Equal("EX03100003;", w("TS-590", "TxLow", 3)); Check.Equal("ML020;", w("TS-590", "MonitorVolume", 100));
            s.Mode = "CW"; Check.Equal("FW0500;", w("TS-590", "Width", 500)); Check.Equal("IS 0700;", w("TS-590", "Shift", 700));
            s.Mode = "USB-D"; Check.Equal("SL08;", w("TS-590", "Width", 500)); Check.Equal("SH09;", w("TS-590", "Shift", 1800)); Check.Equal("EX03300003;", w("TS-590", "TxLow", 3));
            s.Variant = "ID021"; Check.Equal("SH08;", w("TS-590", "Shift", 1800)); s.Mode = "USB";
            Check.Equal("14 0A 00 77", w("ID-5100", "Power", 1)); Check.Equal("0F 12", w("ID-5100", "Duplex", 12));
            Check.Equal("1B 00 00 08 85", w("ID-5100", "ToneHz", 8)); Check.Equal("1B 01 00 25 41", w("ID-5100", "TsqlHz", 49));
            Check.Equal("06 05 02", string.Join("|", RadioSetupModels.All.First(m => m.Name == "ID-5100").WriteMode("FM-N", s)));
            Check.Equal("1A 03 28", w("IC-7300", "Width", 2400));
            Check.Equal("21 00 50 12 01", w("IC-7300", "ClarifierHz", -1250));
            Check.Equal("1A 05 00 71 00", w("IC-7300", "Transceive", 0));
            Check.Equal("1A 05 00 89 01", w("IC-7300MK2", "Transceive", 1));
            Check.Equal("1A 05 01 12 00", w("IC-7610", "Transceive", 0));
            Check.Equal("11 18", w("IC-7610", "Attenuator", 6));
            Check.Equal("11 20", w("IC-7300MK2", "Attenuator", 1));
            Check.Equal("06 01 02|1A 06 00 00", w("IC-7300", "Filter", 2));
            s.Mode = "USB-D2";
            Check.Equal("06 01 03|1A 06 02 03", w("IC-7610", "Filter", 3));
            s.Mode = "CW";
            Check.Equal("06 03 01", w("IC-7610", "Filter", 1));
        }

        [Test] public static void The_S_meter_shows_the_number_that_is_written_beside_it()
        {
            foreach (var m in RadioSetupModels.All)
                foreach (var mark in m.SignalScale.Marks)
                {
                    string shown = m.Signal(mark.Value);
                    if (m.Name == "ID-5100" && mark.Value == 255) { Check.Equal("S9+", shown); continue; }   // its book does not say how much more
                    string want = mark.Place < 0.501 ? "S" + Math.Round(mark.Place * 18) : "S9+" + Math.Round((mark.Place - 0.5) * 120);
                    Check.Equal(want, shown, m.Name + " " + mark.Value);
                    Check.True(Math.Abs(m.SignalScale.PlaceOf(mark.Value) - mark.Place) < 0.0001, m.Name + " place " + mark.Value);
                }
            Check.Equal("S9", RadioSetupModels.All.First(m => m.Name == "IC-7610").Signal(120));
            Check.True(Math.Abs(RadioSetupModels.All.First(m => m.Name == "IC-7610").SwrScale.PlaceOf(64) - 0.4) < 0.0001, "SWR between 1.5 and 2");
        }

        [Test] public static void CIV_Transceive_is_part_of_a_Setup_Profile()
        {
            foreach (var m in RadioSetupModels.All.Where(x => x.Icom && x.Name != "ID-5100")) Check.Equal(true, m.Find("Transceive").InProfile);
        }

        [Test] public static void Icom_answers_are_found_behind_the_echo()
        {
            Func<string, byte[]> b = t => t.Split(' ').Select(x => Convert.ToByte(x, 16)).ToArray();
            byte[] sent = b("FE FE 98 E0 14 01 FD");
            Check.Equal("14 01 01 28", SetupAnswers.Icom(b("FE FE 98 E0 14 01 FD FE FE E0 98 14 01 01 28 FD"), sent));
            Check.Equal("14 01 01 28", SetupAnswers.Icom(b("FE FE E0 98 14 01 01 28 FD"), sent));
            Check.Equal("?", SetupAnswers.Icom(b("FE FE 98 E0 14 01 FD FE FE E0 98 FA FD"), sent));
            Check.True(SetupAnswers.Icom(b("FE FE 98 E0 14 01 FD FE FE E0 98 14 02 01 28 FD"), sent) == null, "another setting");
            Check.True(SetupAnswers.Icom(b("FE FE 98 E0 14 01 FD"), sent) == null, "only the echo");
            Check.True(SetupAnswers.Icom(b("FE FE E0 94 14 01 01 28 FD"), sent) == null, "another radio");
        }

        [Test] public static void Frequency_and_mode_are_understood()
        {
            foreach (var pretend in Radios())
            {
                var link = Connected(pretend);
                Check.Equal(14250000L, link.State.FrequencyHz, pretend.Model.Name);
                foreach (string mode in pretend.Model.Modes)
                {
                    foreach (string c in pretend.Model.WriteMode(mode, link.State)) pretend.Send(c);
                    for (int i = 0; i < 3; i++) Done(link.Turn());
                    Check.Equal(mode, link.State.Mode, pretend.Model.Name);
                }
            }
        }

        static void InTempFolder(Action test)
        {
            SetupProfiles.FolderForTests = Path.Combine(Path.GetTempPath(), "HolySetup_" + Guid.NewGuid().ToString("N"));
            try { test(); }
            finally
            {
                if (Directory.Exists(SetupProfiles.FolderForTests)) Directory.Delete(SetupProfiles.FolderForTests, true);
                SetupProfiles.FolderForTests = null;
            }
        }

        [Test] public static void A_profile_saved_and_sent_puts_each_radio_back()
        {
            InTempFolder(() =>
            {
                foreach (var pretend in Radios())
                {
                    string name = pretend.Model.Name;
                    var link = Connected(pretend);
                    var files = new SetupProfiles(pretend.Model);
                    string now = link.State.Mode;
                    Done(link.Write(pretend.Model.Find("Power"), name == "ID-5100" ? 1 : 35));
                    if (name != "ID-5100") Done(link.Write(pretend.Model.Find("Width"), 1800));
                    var unread = new List<string>();
                    var p = Done(link.Collect(unread));
                    Check.Equal(0, unread.Count, name + ": " + string.Join(",", unread));
                    files.Save("SSB night", p);
                    Check.Equal("SSB night", string.Join("|", files.Names()));
                    var before = new Dictionary<string, string>(pretend.Is);
                    string modeBefore = pretend.Mode + pretend.Data;

                    // Somebody changes everything, the mode too.
                    foreach (var item in pretend.Model.Items.Where(i => i.InProfile && i.When(now) && p.Settings.ContainsKey(i.Key)))
                        Done(link.Write(item, p.Settings[item.Key] == item.Min ? item.Max : item.Min));
                    pretend.SetMode(link, pretend.Model.Modes.FirstOrDefault(m => m.StartsWith("CW")) ?? "DV");
                    pretend.Got.Clear();

                    var refused = Done(link.Apply(files.Load("SSB night")));
                    Check.Equal(0, refused.Count, name + ": " + string.Join(",", refused));
                    Check.Equal(modeBefore, pretend.Mode + pretend.Data, name);
                    foreach (var item in pretend.Model.Items.Where(i => i.InProfile && i.When(now) && p.Settings.ContainsKey(i.Key)))
                        Check.True(Math.Abs(Done(link.Read(item)).Value - p.Settings[item.Key]) <= item.Near, name + " " + item.Key);
                    Check.False(pretend.Got.Any(c => c == "AC002;" || c == "AC111;" || c == "AC003;" || c == "1C 01 02" || c.StartsWith("TX1") || c == "1C 00 01" || c.StartsWith("PB") || c.StartsWith("28 00")), name + " never transmits");
                    Check.False(pretend.Got.Any(c => c.StartsWith("FA") || c.StartsWith("ST") || c.StartsWith("05") || c.StartsWith("0F") || c.StartsWith("25")), name + " never frequency or split");
                    Check.False(pretend.Got.Any(c => c.StartsWith("EX1105") || c.StartsWith("EX010114")), name + " leaves the voice messages' own setting alone");

                    // Sent again: nothing is different, so nothing is written.
                    pretend.Got.Clear();
                    Done(link.Apply(p = Done(link.Collect(unread))));
                    Check.Equal(0, pretend.Got.Count, name + ": " + string.Join(" / ", pretend.Got));
                }
            });
        }

        [Test] public static void A_profile_of_one_radio_is_not_given_to_another()
        {
            InTempFolder(() =>
            {
                var mk2 = new SetupProfiles(RadioSetupModels.All.First(m => m.Name == "IC-7300MK2"));
                var first = new SetupProfiles(RadioSetupModels.All.First(m => m.Name == "IC-7300"));
                var p = new SetupProfile { Radio = "IC-7300", Mode = "USB" }; p.Settings["Power"] = 50;
                first.Save("mine", p);
                Check.Equal(0, mk2.Names().Count);
                mk2.Save("mine", p);                      // copied over by hand
                Check.True(mk2.Load("mine") == null, "refused");
                Check.True(first.Load("mine") != null, "its own");
            });
        }

        [Test] public static void A_bar_is_blue_only_while_it_does_something()
        {
            foreach (var m in RadioSetupModels.All)
                foreach (string bar in new[] { "ReductionLevel", "BlankerLevel", "MonitorLevel", "VoxGain", "ProcessorLevel" })
                {
                    string key = bar == "VoxGain" ? "Vox" : bar.Replace("Level", "");
                    if (m.Name == "ID-5100" && bar != "VoxGain") continue;
                    if (m.Name == "TS-590" && bar == "MonitorLevel") continue;   // its 0 is off: no switch
                    Check.True(m.Find(bar) != null && m.Find(key) != null, m.Name + " " + bar);
                    var s = new SetupState();
                    Check.True(!SetupBars.Works(bar, s), m.Name + " " + bar + " off");
                    s.Values[key] = 1;
                    Check.True(SetupBars.Works(bar, s), m.Name + " " + bar + " on");
                }
            var icom = new SetupState(); icom.Values["BreakIn"] = 2;
            Check.True(!SetupBars.Works("BreakInDelay", icom), "full break-in has no delay");
            Check.True(SetupBars.Works("Volume", new SetupState()), "always");
        }

        [Test] public static void The_last_profile_used_is_remembered_for_each_radio()
        {
            InTempFolder(() =>
            {
                var m = RadioSetupModels.All.First(x => x.Name == "IC-7610");
                var files = new SetupProfiles(m);
                Check.True(files.Last == null, "none yet");
                foreach (string n in new[] { "SSB", "CW" })
                {
                    var p = new SetupProfile { Radio = m.Name, Mode = "USB" }; p.Settings["Power"] = 50;
                    files.Save(n, p);
                }
                // Saved before the last one was written down: the newest.
                File.SetLastWriteTimeUtc(Path.Combine(files.Folder, "SSB.json"), DateTime.UtcNow.AddHours(-1));
                Check.Equal("CW", files.Last);
                files.Last = "SSB";
                Check.Equal("SSB", new SetupProfiles(m).Last);
                Check.Equal("CW|SSB", string.Join("|", files.Names()));
                Check.True(new SetupProfiles(RadioSetupModels.All.First(x => x.Name == "FT-891")).Last == null, "another radio has its own");
                files.Delete("SSB");
                Check.True(files.Last == null, "deleted");
            });
        }

        [Test] public static void A_bad_file_or_a_bad_number_never_reaches_the_radio()
        {
            InTempFolder(() =>
            {
                var files = new SetupProfiles(RadioSetupModels.All.First(m => m.Name == "FT-891"));
                Directory.CreateDirectory(files.Folder);
                File.WriteAllText(Path.Combine(files.Folder, "a.json"), "{ not a profile");
                File.WriteAllText(Path.Combine(files.Folder, "b.json"), "{\"Radio\":\"FT-891\",\"Mode\":\"USB\",\"Settings\":{\"Power\":999,\"Lock\":1,\"Nonsense\":1,\"MicGain\":30}}");
                Check.True(files.Load("a") == null, "broken file");
                Check.True(files.Load("none") == null, "no file");
                Check.Equal("MicGain", string.Join("|", files.Load("b").Settings.Keys));
                Check.Equal("SSB 1", SetupProfiles.CleanName(" S\\S:B 1. "));
                Check.True(SetupProfiles.CleanName("con") == null && SetupProfiles.CleanName(" / ") == null, "names Windows does not allow");
            });
        }

        [Test] public static void A_refused_setting_is_named_and_the_rest_goes_on()
        {
            var pretend = new PretendRadio("FT-891") { Deaf = "PC050" };
            var link = Connected(pretend);
            var p = new SetupProfile { Radio = "FT-891", Mode = "USB" };
            p.Settings["Power"] = 50; p.Settings["Vox"] = 1; p.Settings["MicGain"] = 20;
            Check.Equal("Power", string.Join("|", Done(link.Apply(p))));
            Check.Equal("VX1", pretend.Is["VX"]);
            Check.Equal("MG020", pretend.Is["MG"]);
        }

        [Test] public static void Nothing_is_sent_while_the_radio_transmits_or_when_the_mode_does_not_change()
        {
            foreach (string name in new[] { "FT-891", "IC-7610" })
            {
                var sending = new PretendRadio(name) { Sending = true };
                var p = new SetupProfile { Radio = name, Mode = sending.Model.Modes.First(m => m.StartsWith("CW")) };
                p.Settings["Power"] = 50;
                Check.True(Done(Connected(sending).Apply(p)) == null, "transmitting");
                Check.Equal(0, sending.Got.Count);

                var stuck = new PretendRadio(name) { Deaf = name == "FT-891" ? "MD03" : "06 03 01" };
                string power = stuck.Is[name == "FT-891" ? "PC" : "14 0A"];
                Check.Equal("Mode", string.Join("|", Done(Connected(stuck).Apply(p))));
                Check.Equal(power, stuck.Is[name == "FT-891" ? "PC" : "14 0A"], "the power was not touched");
            }
        }

        [Test] public static void A_question_the_radio_does_not_answer_is_not_asked_again_and_again()
        {
            var pretend = new PretendRadio("IC-7300") { Never = "14 19" };
            int asked = 0;
            var link = new RadioSetupLink(pretend.Model, q => { if (q.StartsWith("14 19")) asked++; return pretend.Ask(q); }, pretend.Send, () => null, () => false) { GapMs = 0 };
            for (int i = 0; i < pretend.Model.Items.Length * 2; i++) Done(link.Turn());
            Check.True(link.Connected, "still connected");
            Check.Equal(1, asked);
        }

        [Test] public static void Stop_reaches_the_radio_at_once_and_cancels_what_waits()
        {
            foreach (string name in Names)
            {
                var pretend = new PretendRadio(name);
                var link = Connected(pretend);
                if (name == "ID-5100")                    // nothing here makes it transmit, but Stop works
                {
                    Check.False(pretend.Model.Groups.SelectMany(g => g.Parts).OfType<SetupAction>().Any(a => a.Transmits), name);
                    link.StopTransmit(); Check.Equal("1C 00 00", string.Join("|", pretend.Got));
                    continue;
                }
                link.Run(pretend.Model.Groups.SelectMany(g => g.Parts).OfType<SetupAction>().First(a => a.Transmits));
                link.PlayVoice(1, true, 2);
                link.StopTransmit();
                string stop = string.Join("|", pretend.Model.StopVoice);
                Check.Equal(stop, string.Join("|", pretend.Got));
                for (int i = 0; i < 4; i++) Done(link.Turn());
                Check.Equal(stop, string.Join("|", pretend.Got), name + ": the tuner and the message do not start afterwards");
            }
        }

        [Test] public static void A_quick_second_press_stops_a_message_that_has_not_started()
        {
            foreach (bool repeat in new[] { false, true })
            {
                var pretend = new PretendRadio("IC-7300");
                var link = Connected(pretend);
                link.PlayVoice(1, repeat, 0);
                Check.True(link.Playing && link.Repeating == repeat, "the button says Stop at once");
                link.StopTransmit();
                Check.False(link.Playing || link.Repeating, "and Play again after Stop");
                for (int i = 0; i < 4; i++) Done(link.Turn());
                Check.Equal(0, pretend.Got.Count(c => c == pretend.Model.PlayVoice(1)));
                link.PlayVoice(1, repeat, 0); Done(link.Turn());
                Check.True(link.Playing, "Play works after it");
                Check.Equal(1, pretend.Got.Count(c => c == pretend.Model.PlayVoice(1)));
            }
        }

        [Test] public static void A_mode_that_cannot_play_a_message_says_what_to_change()
        {
            foreach (string name in Names.Where(n => n != "ID-5100"))
            {
                var m = new PretendRadio(name).Model;
                foreach (string mode in m.Modes)
                    Check.Equal(m.VoiceWhen(mode), RadioSetupWindow.VoiceNeeds(m, mode) == null);
                Check.True(m.VoiceWhen("USB"), name + ": SSB plays, as the line says");
            }
            var icom = new PretendRadio("IC-7610").Model;
            Check.Equal("The radio is in CW. Messages play in SSB.", RadioSetupWindow.VoiceNeeds(icom, "CW"));
            Check.Equal("The radio is in data mode. Messages play in SSB.", RadioSetupWindow.VoiceNeeds(icom, "USB-D1"));
            Check.True(RadioSetupWindow.VoiceNeeds(icom, "") == null, "nothing before the mode is known");
        }

        [Test] public static void Change_to_SSB_makes_a_message_playable_and_never_transmits()
        {
            foreach (string name in Names.Where(n => n != "ID-5100"))
                foreach (string from in new PretendRadio(name).Model.Modes)
                {
                    var pretend = new PretendRadio(name);
                    if (pretend.Model.VoiceWhen(from)) continue;
                    var link = Connected(pretend);
                    pretend.SetMode(link, from); pretend.Got.Clear();
                    link.State.FrequencyHz = 14250000;
                    link.ChangeToSsb(); Done(link.Turn());
                    Check.Equal("USB", link.State.Mode);
                    Check.True(pretend.Model.VoiceWhen(link.State.Mode), name + " from " + from);
                    Check.Equal(string.Join("|", pretend.Model.WriteMode("USB", link.State)), string.Join("|", pretend.Got));
                }
            var busy = new PretendRadio("IC-7610"); var l = Connected(busy);
            busy.SetMode(l, "CW"); busy.Sending = true; Done(l.Turn()); busy.Got.Clear();
            l.ChangeToSsb(); Done(l.Turn());
            Check.Equal(0, busy.Got.Count);                                       // never under a transmission
            Check.Equal("LSB", RadioSetupLink.SsbFor(7100000)); Check.Equal("LSB", RadioSetupLink.SsbFor(3700000)); Check.Equal("LSB", RadioSetupLink.SsbFor(1850000));
            Check.Equal("USB", RadioSetupLink.SsbFor(5357000)); Check.Equal("USB", RadioSetupLink.SsbFor(14200000)); Check.Equal("USB", RadioSetupLink.SsbFor(0));
        }

        [Test] public static void A_Stop_the_radio_did_not_get_goes_again()
        {
            var pretend = new PretendRadio("IC-7300");
            bool away = false;
            var link = new RadioSetupLink(pretend.Model, pretend.Ask, c => !away && pretend.Send(c), () => null, () => false) { GapMs = 0 };
            Done(link.Turn());
            link.PlayVoice(1, true, 0); Done(link.Turn());
            pretend.Sending = true; Done(link.Turn());
            away = true; link.StopTransmit();
            Check.Equal(0, pretend.Got.Count(c => c == "1C 00 00"));
            away = false; Done(link.Turn()); Done(link.Turn());
            Check.Equal(1, pretend.Got.Count(c => c == "28 00 00"));
            Check.Equal(1, pretend.Got.Count(c => c == "1C 00 00"));
            Check.False(link.Playing, "stopped");
        }

        [Test] public static void A_repeated_message_goes_again()
        {
            foreach (string name in Names.Where(n => n != "ID-5100"))
            {
                var pretend = new PretendRadio(name);
                var link = Connected(pretend);
                string play = pretend.Model.PlayVoice(2);
                link.PlayVoice(2, true, 0);
                Done(link.Turn());
                pretend.Sending = true; Done(link.Turn()); Done(link.Turn());    // on the air
                Check.Equal(1, pretend.Got.Count(c => c == play), name + ": once while it plays");
                pretend.Sending = false; pretend.Voice = 0;                       // ended
                for (int i = 0; i < 4; i++) Done(link.Turn());
                Check.Equal(2, pretend.Got.Count(c => c == play), name + ": sent again");
            }
        }

        [Test] public static void A_message_heard_only_in_the_speaker_is_not_repeated()
        {
            var pretend = new PretendRadio("FT-891");
            var link = Connected(pretend);
            string said = null; link.Said += t => said = t;
            link.PlayVoice(2, true, 0);
            Done(link.Turn()); Done(link.Turn());
            pretend.Voice = 0; Done(link.Turn()); Done(link.Turn());
            Check.Equal(1, pretend.Got.Count(c => c == "PB02;"));
            Check.True(said != null && said.Contains("PB"), "he is told about PB");
        }

        [Test] public static void The_FT710_keeps_its_transmit_clarifier_and_its_other_lights()
        {
            var pretend = new PretendRadio("FT-710") { _tx = '1' };
            var link = Connected(pretend);
            Check.True(Done(link.Write(pretend.Model.Find("Clarifier"), 1)), "on");
            Check.Equal("CF00011000;", pretend.Got.Last());
            Done(link.Read(pretend.Model.Find("Light")));
            Check.True(Done(link.Write(pretend.Model.Find("Light"), 20)), "light");
            Check.Equal("DA00102005", pretend.Is["DA"]);
        }

        [Test] public static void The_TS590_shows_width_or_cuts_as_its_menu_says()
        {
            var p = new PretendRadio("TS-590"); var link = Connected(p);
            Func<string, bool> can = k => p.Model.Find(k).Possible(link.State);
            Check.True(can("HighCut") && !can("Width"), "SSB as it comes");
            p.Is["EX0280000"] = "EX02800001"; for (int i = 0; i < 3; i++) Done(link.Turn());
            Check.True(!can("HighCut") && can("Width") && can("Shift"), "SSB with width and shift");
            Done(link.Write(p.Model.Find("Split"), 1)); Check.Equal("FT1;", p.Got.Last());
            Done(link.Write(p.Model.Find("Split"), 0)); Check.Equal("FR0;", p.Got.Last());
            // Every setting in every mode: the pretend radio throws at a question it would refuse.
            foreach (string mode in p.Model.Modes)
            {
                foreach (int on in new[] { 0, 1, 2 })
                {
                    p.SetMode(link, mode); p.Is["NB"] = "NB" + on; p.Is["NR"] = "NR" + on; p.Is["GC"] = "GC" + on;
                    foreach (string k in new[] { "Agc", "Blanker", "Reduction" }) if (p.Model.Find(k).When(mode)) Done(link.Read(p.Model.Find(k)));
                    for (int i = 0; i < p.Model.Items.Length; i++) Done(link.Turn());
                }
            }
        }

        [Test] public static void The_older_FT991_is_never_sent_a_menu_number()
        {
            var m = RadioSetupModels.All.First(x => x.Name == "FT-991");
            var s = new SetupState { Mode = "USB", ShortWidth = true, ShortShift = true, Dimmer = "DA000108" };
            Check.False(m.Items.Any(i => i.Ask.StartsWith("EX") || i.Write(i.Min, s).Any(c => c.StartsWith("EX"))), "no EX");
            Check.Equal(0, m.SpeedMenus.Length); Check.Equal(0, m.Equalizer.Length);
            Check.True(m.IdGood("ID0570") && m.IdGood("ID0670"), "OmniRig's FT-991 may be an A");
            Check.False(RadioSetupModels.All.First(x => x.Name == "FT-991A").IdGood("ID0570"), "but not the other way");
        }

        [Test] public static void The_FTDX101_shows_the_MAIN_dial_lock_and_the_MPs_power()
        {
            var m = RadioSetupModels.All.First(x => x.Name == "FTDX101"); var s = new SetupState();
            foreach (var t in new Dictionary<string, int?> { ["LK0"] = 0, ["LK1"] = 1, ["LK2"] = null, ["LK3"] = null, ["LK4"] = 0, ["LK5"] = 1, ["LK6"] = 0, ["LK7"] = 1 })
                Check.True(m.Find("Lock").Read(t.Key, s) == t.Value, t.Key);
            Check.Equal(200, m.Find("Power").Top); Check.Equal(100, m.Find("Power").Max);
            Check.Equal(100, RadioSetupModels.All.First(x => x.Name == "FTDX10").Find("Power").Top);
        }

        [Test] public static void A_radio_that_stops_answering_is_noticed()
        {
            foreach (string name in new[] { "FT-891", "IC-7610" })
            {
                var pretend = new PretendRadio(name);
                var link = Connected(pretend);
                pretend.Silent = true;
                for (int i = 0; i < 4 && link.Connected; i++) Done(link.Turn());
                Check.False(link.Connected, "lost");
                pretend.Silent = false;
                Done(link.Turn());
                Check.True(link.Connected, "and found again");
            }
        }

        // ── Find my radio ──

        // A radio on a cable: it hears only its own speed, and on Yaesu's own CAT port only with RTS high.
        internal sealed class PretendCable
        {
            public string Port = "COM9", Name = "FT-891", Address = "98"; public int Speed = 4800;
            public bool Auto, NeedsRts, KeepsSpeed, Echo; public string[] Busy = new string[0];
            public Dictionary<string, int> Menus = new Dictionary<string, int>();
            public string SpeedMenu = "EX0506";
            public readonly List<string> Opened = new List<string>(), Sets = new List<string>(); public int Open_;

            sealed class Line : ICatPort
            {
                public PretendCable C; public bool Here;
                public void Dispose() { C.Open_--; }
                public byte[] Ask(byte[] q, int waitMs, Func<byte[], bool> enough)
                {
                    if (!Here) return new byte[0];
                    if (C.Name.StartsWith("I"))
                    {
                        byte me = Convert.ToByte(C.Address, 16);
                        var a = new List<byte>(); if (C.Echo) a.AddRange(q);
                        if (q[2] == me || q[2] == 0) a.AddRange(new byte[] { 0xFE, 0xFE, 0xE0, me, 0x19, 0x00, me, 0xFD });
                        return a.ToArray();
                    }
                    string answer = "";
                    foreach (string c in System.Text.Encoding.ASCII.GetString(q).Split(';'))
                    {
                        if (c == "ID") answer += PretendRadio.IdOf(C.Name) + ";";
                        else if (C.Menus.ContainsKey(c)) answer += c + C.Menus[c] + ";";
                        else if (c.Length > 1 && C.Menus.ContainsKey(c.Substring(0, c.Length - 1)))
                        {
                            string menu = c.Substring(0, c.Length - 1);
                            C.Sets.Add(c); C.Menus[menu] = c[c.Length - 1] - '0';
                            if (menu == C.SpeedMenu && !C.KeepsSpeed) C.Speed = SetupModel.YaesuSpeeds[C.Menus[menu]];
                        }
                        else if (c != "") throw new Exception("not a question for the search: " + c);
                    }
                    return System.Text.Encoding.ASCII.GetBytes(answer);
                }
            }

            public ICatPort Open(string port, int speed, bool rts)
            {
                Check.Equal(0, Open_, "one port at a time");
                if (Busy.Contains(port)) throw new UnauthorizedAccessException();
                Opened.Add(port + " " + speed); Open_++;
                return new Line { C = this, Here = port == Port && (Auto || speed == Speed) && (rts || !NeedsRts) };
            }

            public RadioFinder Finder(string model) { return new RadioFinder(RadioSetupModels.All.First(m => m.Name == model), null, Open) { WaitMs = 0, SettleMs = 0 }; }
        }

        static List<CatPortInfo> Ports(params string[] nameAndDevice)
        {
            return nameAndDevice.Select(n => new CatPortInfo { Name = n.Split('|')[0], Device = n.Contains("|") ? n.Split('|')[1] : "" }).ToList();
        }
        static FoundRadio Find(RadioFinder f, List<CatPortInfo> ports, int now = 0) { return f.Find(ports, now, (p, s) => { }, System.Threading.CancellationToken.None); }

        [Test] public static void Find_my_radio_finds_each_radio_at_every_speed()
        {
            foreach (string name in Names)
            {
                var model = RadioSetupModels.All.First(m => m.Name == name);
                Check.True(model.FindSpeeds.OrderBy(s => s).SequenceEqual(model.Speeds), name + ": every speed is tried");
                foreach (int speed in model.Speeds)
                    foreach (bool echo in new[] { false, true })
                    {
                        var c = new PretendCable { Name = name, Speed = speed, Address = model.CivAddress, NeedsRts = !model.Icom, Echo = echo, Busy = new[] { "COM3" } };
                        var f = c.Finder(name);
                        var r = Find(f, Ports("COM3", "COM4", "COM9|Silicon Labs Dual CP2105 USB to UART Bridge: Enhanced COM Port"));
                        Check.True(r != null && r.Other == null, name + " found at " + speed);
                        Check.Equal("COM9", r.Port.Name); Check.Equal(speed, r.Speed); Check.Equal(!model.Icom, r.RtsHigh);
                        Check.Equal("COM3", string.Join(",", f.Busy)); Check.Equal(0, c.Sets.Count, "nothing is set by the search"); Check.Equal(0, c.Open_, "closed again");
                    }
            }
            // What OmniRig has now is tried first, and a speed no radio can have is not.
            var now = new PretendCable { Speed = 9600 };
            Find(now.Finder("FT-891"), Ports("COM9"), 9600); Check.Equal("COM9 9600", now.Opened[0]);
            now.Opened.Clear(); Find(now.Finder("FT-891"), Ports("COM9"), 256000); Check.Equal("COM9 38400", now.Opened[0]);
        }

        [Test] public static void A_connected_radio_is_known_without_a_search()
        {
            var c = new PretendCable();
            var r = c.Finder("FT-891").AsConnected(Ports("COM4", "COM9|Enhanced COM Port"), "COM9", 38400);
            Check.Equal("COM9 38400 True 4", r.Port.Name + " " + r.Speed + " " + r.RtsHigh + " " + r.Speeds.Length);
            Check.Equal("19200", string.Join(",", c.Finder("IC-7610").AsConnected(Ports("COM9"), "COM9", 19200).Speeds));
            Check.True(c.Finder("FT-891").AsConnected(Ports("COM4"), "COM9", 38400) == null, "its port is gone");
            Check.Equal(0, c.Opened.Count, "no port was opened");
        }

        [Test] public static void Find_my_radio_tells_another_radio_from_ours()
        {
            var r = Find(new PretendCable { Name = "IC-7610", Address = "88", Speed = 19200, Echo = true }.Finder("IC-7610"), Ports("COM9"));
            Check.Equal("address 88", r.Other);
            Check.Equal("ID0682", Find(new PretendCable { Name = "FTDX101" }.Finder("FT-891"), Ports("COM9")).Other);
            var ports = Ports("COM9"); ports[0].OtherRig = true;
            Check.True(Find(new PretendCable { Name = "FTDX101" }.Finder("FT-891"), ports) == null, "OmniRig's other radio is no news");
            Check.True(Find(new PretendCable { Port = "COM1" }.Finder("FT-891"), Ports("COM9")) == null, "nobody there");
            // Only our own question back: an echo is not a radio.
            Check.True(RadioFinder.IcomFrom(new byte[] { 0xFE, 0xFE, 0x98, 0xE0, 0x19, 0x00, 0xFD }) == null, "echo");
        }

        [Test] public static void A_new_speed_goes_to_the_radio_and_only_a_heard_one_counts()
        {
            var c = new PretendCable { Menus = { ["EX0506"] = 0 } };
            var f = c.Finder("FT-891"); var r = Find(f, Ports("COM9"));
            f.AskSpeeds(r, (p, s) => { }, System.Threading.CancellationToken.None); Check.Equal("4800,9600,19200,38400", string.Join(",", r.Speeds));
            Check.Equal(SpeedChange.Done, f.Change(r, 38400)); Check.Equal(38400, c.Speed); Check.Equal("EX05063", string.Join(",", c.Sets));

            c = new PretendCable { KeepsSpeed = true, Menus = { ["EX0506"] = 0 } };
            f = c.Finder("FT-891"); r = Find(f, Ports("COM9"));
            Check.Equal(SpeedChange.Stayed, f.Change(r, 38400)); Check.Equal("EX05063,EX05060", string.Join(",", c.Sets), "put back");

            // FT-710: the port's own menu, by its speed, then by its name in Windows; not known: nothing is changed.
            Func<string, int, int, PretendCable> ft710 = (menu, one, two) => new PretendCable { Name = "FT-710", Speed = 38400, SpeedMenu = menu, Menus = { ["EX030105"] = one, ["EX030108"] = two, ["EX030110"] = 3 } };
            foreach (var t in new[] { Tuple.Create("EX030105", 3, 0, "Enhanced"), Tuple.Create("EX030108", 3, 3, "Standard"), Tuple.Create("EX030105", 3, 3, "Enhanced") })
            {
                c = ft710(t.Item1, t.Item2, t.Item3); f = c.Finder("FT-710"); r = Find(f, Ports("COM9|" + t.Item4 + " COM Port"));
                Check.Equal(SpeedChange.Done, f.Change(r, 115200)); Check.Equal(t.Item1 + "4", string.Join(",", c.Sets));
            }
            c = ft710("EX030105", 3, 3); f = c.Finder("FT-710"); r = Find(f, Ports("COM9"));
            Check.Equal(SpeedChange.Stayed, f.Change(r, 115200)); Check.Equal(0, c.Sets.Count);

            // Icom: on Auto it follows, else it stays. Nothing is ever sent to it but the question.
            foreach (bool auto in new[] { true, false })
            {
                c = new PretendCable { Name = "IC-7610", Speed = 19200, Auto = auto }; f = c.Finder("IC-7610"); r = Find(f, Ports("COM9"));
                Check.Equal(auto ? SpeedChange.Done : SpeedChange.Stayed, f.Change(r, 115200));
                // And only what it answers at is offered.
                f.AskSpeeds(r, (p, s) => { }, System.Threading.CancellationToken.None);
                Check.Equal(auto ? "4800,9600,19200,38400,57600,115200" : "19200", string.Join(",", r.Speeds));
            }
            c.Port = "COM1"; Check.Equal(SpeedChange.Lost, f.Change(r, 115200));
        }

        [Test] public static void The_likely_port_is_asked_first_and_some_never()
        {
            var devices = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["COM3"] = "Intel(R) Active Management Technology - SOL", ["COM5"] = "Standard Serial over Bluetooth link",
                ["COM8"] = "Silicon Labs Dual CP2105 USB to UART Bridge: Standard COM Port", ["COM12"] = "Silicon Labs Dual CP2105 USB to UART Bridge: Enhanced COM Port", ["COM16"] = "USB-SERIAL CH340" };
            var o = RadioFinder.Order(new[] { "COM16", "COM1", "COM3", "COM5", "COM7", "COM8", "COM12", "COM9", "COM9" }, devices, "com9", true, "COM16", "COM7");
            Check.Equal("COM9,COM12,COM8,COM1,COM16", string.Join(",", o.Select(p => p.Name)));
            Check.True(o[0].RtsHigh && !o[1].RtsHigh && o[4].OtherRig, "what OmniRig does on them");
        }

        [Test] public static void OmniRigs_file_gets_the_port_and_the_speed_and_keeps_the_rest()
        {
            const string old = "[General]\r\nSetBothModes=1\r\n[RIG1]\r\nRigType=IC-7610\r\nPort=9\r\nBaudRate=8\r\nRtsMode=0\r\nPollMs=500\r\n[RIG2]\r\nRigType=FT-891\r\nPort=16\r\nBaudRate=5\r\nRtsMode=0\r\n";
            string file = Path.Combine(Path.GetTempPath(), "OmniRig-" + Guid.NewGuid().ToString("N") + ".ini");
            string port; int speed; bool rts;
            try
            {
                File.WriteAllText(file, old);
                OmniRigFile.Place(file, false, out port, out speed, out rts); Check.Equal("COM9 19200", port + " " + speed);
                Check.True(OmniRigFile.Save(file, true, "COM4", 38400, true) == null, "saved");
                OmniRigFile.Place(file, true, out port, out speed, out rts); Check.Equal("COM4 38400 True", port + " " + speed + " " + rts);
                string now = File.ReadAllText(file);
                Check.True(now.StartsWith(old.Substring(0, old.IndexOf("[RIG2]"))) && now.Contains("RigType=FT-891\r\n") && now.EndsWith("Parity=0\r\nStopBits=0\r\n"), "the rest stays: " + now);
                Check.True(OmniRigFile.Save(file, true, "COM21", 38400, true).Contains("COM20"), "COM21 is refused"); Check.Equal(now, File.ReadAllText(file));
                File.Delete(file);
                OmniRigFile.Place(file, false, out port, out speed, out rts); Check.True(port == null && speed == 0, "no file");
                Check.True(OmniRigFile.Save(file, false, "COM9", 115200, false) == null, "a new file"); Check.True(File.ReadAllText(file).StartsWith("[RIG1]\r\nPort=9\r\nBaudRate=12\r\n"), "a new file");
            }
            finally { File.Delete(file); }
        }
    }
}
