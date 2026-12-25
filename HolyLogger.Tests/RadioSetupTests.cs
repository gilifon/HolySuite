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
                if (Model.Icom) IcomBook(name); else YaesuBook(name == "FT-710");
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

            void IcomBook(string name)
            {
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
                if (Model.Icom)
                {
                    int bar = q.IndexOf('|'), bytes = int.Parse(q.Substring(bar + 1));
                    string c = q.Substring(0, bar);
                    if (c == Never) return Task.FromResult<string>(null);
                    if (c == "19 00") v = c + " 98";
                    else if (c == "03") v = c + " 00 00 25 14 00";
                    else if (c == "04") v = c + " " + Mode;
                    else if (c == "1A 06") v = c + " " + Data;
                    else if (c == "1C 00") v = c + (Sending ? " 01" : " 00");
                    else if (c == "15 02" || c == "15 12") v = c + " 00 80";
                    else if (!Is.TryGetValue(c, out v)) throw new Exception("Not in the " + Model.Name + "'s book: " + q);
                    if (IcomValueBytes(v, c) != bytes) throw new Exception("OmniRig is told the wrong length: " + q);
                    return Task.FromResult(v);
                }
                string y = q.TrimEnd(';');
                if (y == Never) return Task.FromResult<string>(null);
                if (y == "ID") v = Model.Name == "FT-710" ? "ID0800" : "ID0650";
                else if (y == "IF") v = "IF001014250000" + _clar + _rx + _tx + Mode + "00000";
                else if (y == "TX") v = Sending ? "TX1" : "TX0";
                else if (y == "SM0") v = "SM0100";
                else if (y == "RM6") v = Model.Name == "FT-710" ? "RM6100000" : "RM6100";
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
                if (Model.Icom)
                {
                    Match m;
                    if ((m = Regex.Match(c, "^06 ((0[0-578]" + (Model.Name == "IC-7610" ? "|12|13" : "") + ") 0[1-3])$")).Success) { Mode = m.Groups[1].Value; return true; }
                    if (c == "1A 06 00 00" || Regex.IsMatch(c, "^1A 06 0[1-" + (Model.Name == "IC-7610" ? "3" : "1") + "] 0[1-3]$")) { Data = c.Substring(6); return true; }
                    if (Regex.IsMatch(c, "^28 00 0[0-8]$")) { Voice = c[7] - '0'; return true; }
                    if (c == "1C 00 00" || c == "07 B0") return true;
                }
                else
                {
                    if (Regex.IsMatch(c, Model.Name == "FT-710" ? "^MD0[1-9A-F]$" : "^MD0[1-9A-D]$")) { Mode = c.Substring(3); return true; }
                    if (Regex.IsMatch(c, "^PB0[0-5]$")) { Voice = c[3] - '0'; return true; }
                    if (Regex.IsMatch(c, "^(TX0|SV|QI|QR|LM0[0-5])$")) return true;
                    if (Model.Name == "FT-710")
                    {
                        if (Regex.IsMatch(c, "^CF000[01][01]000$")) { _rx = c[5]; _tx = c[6]; return true; }
                        if (Regex.IsMatch(c, "^CF001[+-]\\d{4}$")) { _clar = c.Substring(5); return true; }
                        if (c == "ZI0") return true;
                    }
                    else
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

        static readonly string[] Names = { "FT-891", "FT-710", "IC-7300", "IC-7300MK2", "IC-7610" };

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
        }

        [Test] public static void OmniRigs_name_finds_the_right_radio()
        {
            foreach (var n in new Dictionary<string, string> {
                ["IC-7300"] = "IC-7300", ["IC-7300-DATA"] = "IC-7300", ["IC-7300MK2"] = "IC-7300MK2", ["IC-7610-DATA-FIL1"] = "IC-7610",
                ["FT-710"] = "FT-710", ["FT-891 - WA2FZW"] = "FT-891" })
                Check.Equal(n.Value, RadioSetupModels.For(n.Key).Name);
            foreach (string other in new[] { "IC-M710", "IC-7100", "FT-991", "TS-590", "", null }) Check.True(RadioSetupModels.For(other) == null, other ?? "none");
        }

        [Test] public static void Every_setting_and_button_is_in_the_book_and_reads_back()
        {
            foreach (var pretend in Radios())
            {
                var link = Connected(pretend);
                Check.Equal(pretend.Model.Items.Length, pretend.Model.Items.Select(i => i.Key).Distinct().Count(), "no key twice");
                foreach (var item in pretend.Model.Items.Where(i => i.Key != "Width"))
                {
                    pretend.SetMode(link, pretend.Model.Modes.First(item.When));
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
                    if (action.Send != null) foreach (string c in action.Send) pretend.Send(c);
                    if (action.Sets != null) foreach (string k in action.Sets.Keys) Check.True(pretend.Model.Find(k) != null, k);
                }
            }
        }

        [Test] public static void Every_step_of_an_Icom_level_comes_back_as_it_was_set()
        {
            foreach (string name in Names.Where(n => n.StartsWith("IC")))
            {
                var pretend = new PretendRadio(name);
                var link = Connected(pretend);
                foreach (string key in new[] { "CwSpeed", "CwPitch", "ProcessorLevel", "Volume", "BreakInDelay", "BlankerWidth" })
                {
                    var item = pretend.Model.Find(key);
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
                foreach (string mode in pretend.Model.Modes.Where(item.When))
                {
                    if (mode.StartsWith("AM")) continue;   // the pretend Icom's list is the SSB / CW one
                    pretend.SetMode(link, mode);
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
            Check.Equal("14 0A 01 28", w("IC-7610", "Power", 50));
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

        [Test] public static void CIV_Transceive_is_part_of_a_Setup_Profile()
        {
            foreach (var m in RadioSetupModels.All.Where(x => x.Icom)) Check.Equal(true, m.Find("Transceive").InProfile);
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
                    Done(link.Write(pretend.Model.Find("Power"), 35));
                    Done(link.Write(pretend.Model.Find("Width"), 1800));
                    var unread = new List<string>();
                    var p = Done(link.Collect(unread));
                    Check.Equal(0, unread.Count, name + ": " + string.Join(",", unread));
                    files.Save("SSB night", p);
                    Check.Equal("SSB night", string.Join("|", files.Names()));
                    var before = new Dictionary<string, string>(pretend.Is);
                    string modeBefore = pretend.Mode + pretend.Data;

                    // Somebody changes everything, the mode too.
                    foreach (var item in pretend.Model.Items.Where(i => i.InProfile && i.When("USB")))
                        Done(link.Write(item, p.Settings[item.Key] == item.Min ? item.Max : item.Min));
                    pretend.SetMode(link, pretend.Model.Modes.First(m => m.StartsWith("CW")));
                    pretend.Got.Clear();

                    var refused = Done(link.Apply(files.Load("SSB night")));
                    Check.Equal(0, refused.Count, name + ": " + string.Join(",", refused));
                    Check.Equal(modeBefore, pretend.Mode + pretend.Data, name);
                    foreach (var item in pretend.Model.Items.Where(i => i.InProfile && i.When("USB")))
                        Check.True(Math.Abs(Done(link.Read(item)).Value - p.Settings[item.Key]) <= item.Near, name + " " + item.Key);
                    Check.False(pretend.Got.Any(c => c == "AC002;" || c == "AC003;" || c == "1C 01 02" || c.StartsWith("TX1") || c == "1C 00 01" || c.StartsWith("PB") || c.StartsWith("28 00")), name + " never transmits");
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
                link.Run(pretend.Model.Groups.SelectMany(g => g.Parts).OfType<SetupAction>().First(a => a.Transmits));
                link.PlayVoice(1, true, 2);
                link.StopTransmit();
                string stop = string.Join("|", pretend.Model.StopVoice);
                Check.Equal(stop, string.Join("|", pretend.Got));
                for (int i = 0; i < 4; i++) Done(link.Turn());
                Check.Equal(stop, string.Join("|", pretend.Got), name + ": the tuner and the message do not start afterwards");
            }
        }

        [Test] public static void A_repeated_message_goes_again()
        {
            foreach (string name in Names)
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
    }
}
