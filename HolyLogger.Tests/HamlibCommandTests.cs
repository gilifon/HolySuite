using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace HolyLogger.Tests
{
    // EVERY COMMAND HOLYLOGGER SENDS TO A RADIO, AND EVERY ANSWER, THROUGH HAMLIB (his request, 2026-12-26: "the critical
    // action before I release this version"). The real rigctld against pretend radios on this computer's own network: what
    // reaches the radio must be the very bytes HolyLogger sent, once and in their order, and the answer must come back whole.
    public static class HamlibCommandTests
    {
        enum Kind { Icom, Yaesu, Kenwood, OldYaesu }

        sealed class Radio : IDisposable
        {
            readonly TcpListener _listen = new TcpListener(IPAddress.Loopback, 0);
            readonly List<TcpClient> _open = new List<TcpClient>();
            readonly Kind _kind;
            public bool Echo, Has25 = true;
            public string Id = "0650";
            public long A = 14034000; public volatile int B = 14200000; public volatile bool Split, Sending, Deaf;
            string _mode = "3";
            public readonly ConcurrentDictionary<string, byte[]> Answers = new ConcurrentDictionary<string, byte[]>();
            public readonly ConcurrentQueue<byte[]> Heard = new ConcurrentQueue<byte[]>();
            public string Address { get { return "127.0.0.1:" + ((IPEndPoint)_listen.LocalEndpoint).Port; } }

            public Radio(Kind kind)
            {
                _kind = kind; _listen.Start();
                new Thread(() => { try { while (true) { var c = _listen.AcceptTcpClient(); c.NoDelay = true; lock (_open) _open.Add(c); new Thread(() => Serve(c)) { IsBackground = true }.Start(); } } catch { } }) { IsBackground = true }.Start();
            }

            void Serve(TcpClient c)
            {
                try
                {
                    var s = c.GetStream(); var m = new List<byte>();
                    for (int b; (b = s.ReadByte()) >= 0;)
                    {
                        m.Add((byte)b);
                        if (_kind == Kind.OldYaesu ? m.Count < 5 : b != (_kind == Kind.Icom ? 0xFD : ';')) continue;
                        byte[] q = m.ToArray(), known; m.Clear();
                        if (Deaf) continue;
                        Heard.Enqueue(q);
                        if (Echo) s.Write(q, 0, q.Length);
                        byte[] a = Answers.TryGetValue(Hex(q), out known) ? known : _kind == Kind.Icom ? Icom(q) : _kind == Kind.OldYaesu ? Old(q) : Text(q);
                        if (a != null) s.Write(a, 0, a.Length);
                    }
                }
                catch { }
            }

            static byte[] Bcd(long n) { return HamlibLink.Bcd(n).Split(' ').Select(x => Convert.ToByte(x, 16)).ToArray(); }
            static int Hz(IEnumerable<byte> b) { return (int)HamlibLink.FromBcd(b.ToArray()); }

            static readonly byte[] No = { 0xFA };
            byte[] Icom(byte[] whole)
            {
                var q = whole.Skip(4).Take(whole.Length - 5).ToArray();
                byte[] a = { 0xFB };
                if (q[0] == 3) a = q.Concat(Bcd(A)).ToArray();
                else if (q[0] == 5) A = Hz(q.Skip(1));
                else if (q[0] == 4) a = new byte[] { 4, 3, 1 };
                else if (q[0] == 0x25 && !Has25) a = No;
                else if (q[0] == 0x25 && q.Length == 2) a = q.Concat(Bcd(q[1] == 0 ? A : B)).ToArray();
                else if (q[0] == 0x25) { if (q[1] == 0) A = Hz(q.Skip(2)); else B = Hz(q.Skip(2)); }
                else if (q[0] == 0x26) a = q.Length == 2 ? new byte[] { 0x26, q[1], 3, 0, 1 } : a;
                else if (q[0] == 0x0F && q.Length == 1) a = new byte[] { 0x0F, (byte)(Split ? 1 : 0) };
                else if (q[0] == 0x0F) Split = q[1] == 1;
                else if (q[0] == 7 && q.Length == 2 && (q[1] == 0xB1 || q[1] == 0xA0)) B = (int)A;
                else if (q[0] == 0x1C && q.Length == 2) a = new byte[] { 0x1C, q[1], (byte)(q[1] == 0 && Sending ? 1 : 0) };
                else if (q[0] == 0x1C && q[1] == 0) Sending = q[2] == 1;
                return new byte[] { 0xFE, 0xFE, 0xE0, whole[2] }.Concat(a).Concat(new byte[] { 0xFD }).ToArray();
            }

            byte[] Old(byte[] q) { return q[4] == 3 ? new byte[] { 0x01, 0x40, 0x34, 0x00, 0x02 } : q[4] == 0xF7 ? new byte[] { 0xFF } : null; }

            byte[] Text(byte[] whole)
            {
                string q = Encoding.ASCII.GetString(whole).TrimEnd(';'), k = q.Length < 2 ? q : q.Substring(0, 2), v = q.Length < 2 ? "" : q.Substring(2), a = null;
                bool y = _kind == Kind.Yaesu; string wide = y ? "000000000" : "00000000000";
                switch (k)
                {
                    case "ID": a = "ID" + Id; break;
                    case "PS": if (v == "") a = "PS1"; break;
                    case "AI": if (v == "") a = "AI0"; break;
                    case "FA": if (v == "") a = "FA" + A.ToString(wide); else A = long.Parse(v); break;
                    case "FB": if (v == "") a = "FB" + B.ToString(wide); else B = int.Parse(v); break;
                    case "MD": if (v.Length == (y ? 1 : 0)) a = "MD" + v + _mode; else _mode = v.Substring(v.Length - 1); break;
                    case "SF": if (v.Length == 1) a = "SF" + v + (v == "0" ? A : B).ToString(wide) + _mode + "0"; break;
                    case "DA": if (v == "") a = "DA0"; break;
                    case "IF": a = y ? "IF001" + A.ToString(wide) + "+000000" + _mode + "00000" : "IF" + A.ToString(wide) + "     +000000000" + (Sending ? 1 : 0) + _mode + "00" + (Split ? 1 : 0) + "0000"; break;
                    case "ST": if (v == "") a = "ST" + (Split ? 1 : 0); else Split = v == "1"; break;
                    case "FT": if (v == "") a = "FT" + (Split ? 1 : 0); else Split = v == "1" || v == "3"; break;
                    case "FR": if (v == "") a = "FR0"; break;
                    case "TX": if (y && v == "") a = "TX" + (Sending ? 1 : 0); else Sending = !y || v != "0"; break;
                    case "RX": Sending = false; break;
                    case "AB": case "VV": B = (int)A; break;
                    case "SH": if (y && v == "0") a = "SH0016"; break;
                    case "NA": if (y && v == "0") a = "NA00"; break;
                }
                return a == null ? null : Encoding.ASCII.GetBytes(a + ";");
            }

            public void Dispose() { _listen.Stop(); lock (_open) foreach (var c in _open) c.Close(); }
        }

        static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", " "); }

        // As MainWindow.ParseCustomCommand reads a command.
        static byte[] Parse(string command)
        {
            var parts = command.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 1 && parts.All(p => p.Length == 2 && p.All(Uri.IsHexDigit)) ? parts.Select(p => Convert.ToByte(p, 16)).ToArray() : Encoding.ASCII.GetBytes(command);
        }

        static void Wait(string what, int ms, Func<bool> done)
        {
            var clock = Stopwatch.StartNew();
            while (!done()) { if (clock.ElapsedMilliseconds > ms) throw new CheckFailed("after " + ms + " ms: " + what); Thread.Sleep(10); }
        }

        static void With(Kind kind, int model, string name, Action<Radio> prepare, Action<Radio, HamlibEngine, OmniRig.RigX> test)
        {
            using (var radio = new Radio(kind))
            {
                prepare?.Invoke(radio);
                var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
                var engine = new HamlibEngine(new HamlibRadioSetup { Model = model, Name = name, Port = radio.Address, AskMs = 300 }, a => a(), port);
                engine.Start();
                try { Wait(name + " is there", 25000, () => engine.Rig1.Status == OmniRig.RigStatusX.ST_ONLINE); test(radio, engine, engine.Rig1); }
                finally { engine.Dispose(); }
            }
        }

        // Sends them all at once, as the program does, and looks at what the radio heard.
        static void AllArrive(Radio radio, HamlibEngine engine, OmniRig.RigX rig, IEnumerable<string> commands)
        {
            var sent = commands.Select(Parse).ToList();
            Check.True(sent.Count > 0, "commands to send");
            foreach (var c in sent)
                rig.SendCustomCommand(c, c[0] == 0xFE ? (engine.Link.Echo ? c.Length : 0) + 6 : 0, "");
            var last = Encoding.ASCII.GetBytes("ZZ;"); if (sent[0][0] == 0xFE) last = sent[0].Take(4).Concat(new byte[] { 0x7E, 0x7E, 0xFD }).ToArray(); else if (sent[0].Length == 5 && sent[0].Last() != ';') last = new byte[] { 9, 9, 9, 9, 9 };
            rig.SendCustomCommand(last, last[0] == 0xFE ? (engine.Link.Echo ? 7 : 0) + 6 : 0, "");
            Wait("the last command arrived", 60000, () => radio.Heard.Any(h => h.SequenceEqual(last)));
            // Between them stand Hamlib's own questions; ours must be there one after the other.
            int at = 0;
            foreach (var h in radio.Heard) if (at < sent.Count && h.SequenceEqual(sent[at])) at++;
            Check.Equal(sent.Count, at, at < sent.Count ? "arrived, in order; missing " + Hex(sent[at]) : "all arrived");
            foreach (var g in sent.GroupBy(Hex).Where(g => g.First().Length > 9))
                Check.Equal(g.Count(), radio.Heard.Count(h => Hex(h) == g.Key), "not sent twice: " + g.Key);
        }

        // Every question gets its own answer back.
        static void AllAnswered(Radio radio, HamlibEngine engine, OmniRig.RigX rig, Dictionary<string, byte[]> questions, Func<byte[], byte[], Tuple<int, string>> how)
        {
            var came = new ConcurrentDictionary<string, byte[]>();
            engine.CustomReply += (n, command, reply) => came[Hex(CwRadio.ReplyBytes(command))] = CwRadio.ReplyBytes(reply);
            foreach (var q in questions) radio.Answers[q.Key] = q.Value;
            foreach (var q in questions)
            {
                var bytes = Parse(q.Key); var h = how(bytes, q.Value);
                rig.SendCustomCommand(bytes, h.Item1, h.Item2);
            }
            Wait("all " + questions.Count + " answers", 60000, () => came.Count >= questions.Count);
            foreach (var q in questions)
                Check.Equal((engine.Link.Echo ? q.Key + " " : "") + Hex(q.Value), Hex(came[q.Key]), "the answer to " + q.Key);
        }

        static IEnumerable<string> SetupWrites(SetupModel model)
        {
            foreach (var item in model.Groups.SelectMany(g => g.Parts).OfType<SetupItem>())
            {
                string[] w = null;
                try { w = item.Write == null ? null : item.Write(item.Min, new SetupState { Mode = "CW", FrequencyHz = 14034000 }); } catch (Exception) { }     // needs what the radio said before
                foreach (string c in w ?? new string[0]) if (!string.IsNullOrWhiteSpace(c)) yield return model.Icom ? "FE FE 98 E0 " + c + " FD" : c;
            }
        }

        static IEnumerable<string> CwAndVoice(string rig)
        {
            yield return CwRadio.BuildCwChunkCommand(rig, "CQ TEST DE 4Z1KD 4Z1KD");
            yield return CwRadio.BuildCwChunkCommand(rig, "A");
            yield return CwRadio.BuildCwSendCommand(rig, "TU 5NN 73");
            yield return CwRadio.BuildCwSpeedCommand(rig, 27);
            yield return CwRadio.BuildCwStopCommand(rig);
            var v = VoiceRadio.VoiceProfileFor(rig);
            foreach (string c in v.MessageCommands.Concat(new[] { v.StopCommand })) yield return c;
        }

        static void Icom7610(bool echo)
        {
            With(Kind.Icom, 3078, "IC-7610", r => r.Echo = echo, (radio, engine, rig) =>
            {
                Check.Equal(echo, engine.Link.Echo, "the echo was noticed");
                const string head = "FE FE 98 E0 ";
                var library = Contests.RadioCommandLibrary.For("IC-7610").Select(c => c.Command).ToList();
                Check.True(library.Count > 20, "contest commands");
                var model = RadioSetupModels.For("IC-7610");
                AllArrive(radio, engine, rig, CwAndVoice("IC-7610").Concat(library).Concat(SetupWrites(model))
                    .Concat(new[] { head + "16 47 01 FD", head + "14 09 01 28 FD", head + "1A 05 00 96 01 FD", head + "17 " + string.Join(" ", Enumerable.Repeat("41", 30)) + " FD" })
                    .Where(c => !c.StartsWith(head + "0F") && !c.StartsWith(head + "1C") && !c.StartsWith(head + "25")));

                // The keyer speed, break-in, the filter, the S meter and all of Radio Setup.
                var asks = new List<string> { "14 0C|2", "16 47|1", "14 09|2", "1A 03|1", "15 02|2", "1A 05 00 96|1", "19 00|1" };
                asks.AddRange(model.Groups.SelectMany(g => g.Parts).OfType<SetupItem>().Where(i => i.Ask != null).Select(i => i.Ask));
                var q = new Dictionary<string, byte[]>(); byte n = 0;
                foreach (string a in asks.Distinct().Where(a => !a.StartsWith("03") && !a.StartsWith("04") && !a.StartsWith("0F") && !a.StartsWith("1C") && !a.StartsWith("25") && !a.StartsWith("26")))
                {
                    var p = a.Split('|'); var body = Parse("00 " + p[0]).Skip(1).ToArray();
                    q[head + p[0] + " FD"] = new byte[] { 0xFE, 0xFE, 0xE0, 0x98 }.Concat(body).Concat(Enumerable.Range(0, int.Parse(p[1])).Select(i => (byte)(n++ % 10))).Concat(new byte[] { 0xFD }).ToArray();
                }
                Check.True(q.Count > 30, "questions: " + q.Count);
                AllAnswered(radio, engine, rig, q, (sent, answer) => Tuple.Create((echo ? sent.Length : 0) + answer.Length, ""));

                // A question the radio refuses: the link stays up, and the next one is answered.
                int statuses = 0; engine.StatusChange += s => statuses++;
                radio.Answers[head + "1A 09 FD"] = Parse("FE FE E0 98 FA FD");
                rig.SendCustomCommand(Parse(head + "1A 09 FD"), (echo ? 7 : 0) + 9, "");
                AllAnswered(radio, engine, rig, q.Take(3).ToDictionary(x => x.Key, x => x.Value), (sent, answer) => Tuple.Create((echo ? sent.Length : 0) + answer.Length, ""));
                Check.Equal(0, statuses, "the radio stayed connected");
            });
        }

        [Test] public static void Hamlib_every_command_and_answer_IC7610() { Icom7610(false); }
        [Test] public static void Hamlib_every_command_and_answer_IC7610_with_echo() { Icom7610(true); }

        [Test] public static void Hamlib_every_command_and_answer_FT891()
        {
            With(Kind.Yaesu, 1036, "FT-891", null, (radio, engine, rig) =>
            {
                var model = RadioSetupModels.For("FT-891");
                var v = VoiceRadio.VoiceProfileFor("FT-891");
                AllArrive(radio, engine, rig, Contests.RadioCommandLibrary.For("FT-891").Select(c => c.Command).Concat(v.MessageCommands).Concat(new[] { v.StopCommand, "BI1;", "EX07122;" }).Concat(SetupWrites(model))
                    .Where(c => !new[] { "ST", "TX", "FA", "FB", "MD", "AB", "MX" }.Contains(c.Substring(0, 2))));
                Text(radio, engine, rig, model.Groups.SelectMany(g => g.Parts).OfType<SetupItem>().Select(i => i.Ask).Concat(new[] { "SM0;", "BI;", "EX0712;" }));
            });
        }

        [Test] public static void Hamlib_every_command_and_answer_TS590()
        {
            With(Kind.Kenwood, 2037, "TS-590SG", r => r.Id = "023", (radio, engine, rig) =>
            {
                Check.Equal("TS-590", rig.RigType);
                AllArrive(radio, engine, rig, CwAndVoice("TS-590").Concat(Contests.RadioCommandLibrary.For("TS-590").Select(c => c.Command)).Concat(new[] { "VX1;", "EX07500001;", "FW0500;" })
                    .Where(c => c != null && !new[] { "FR", "FT", "TX", "RX" }.Contains(c.Substring(0, 2))));
                Text(radio, engine, rig, new[] { "KS;", "VX;", "FW;", "SM0;", "EX0750000;", "PT;" });
            });
        }

        static void Text(Radio radio, HamlibEngine engine, OmniRig.RigX rig, IEnumerable<string> asks)
        {
            var own = new[] { "ST", "TX", "FA", "FB", "MD", "IF", "SH", "NA", "ID", "FT", "FR" };       // Hamlib asks these itself
            int n = 0;
            var q = asks.Where(a => a != null && a.EndsWith(";") && !own.Contains(a.Substring(0, 2))).Distinct()
                        .ToDictionary(a => Hex(Encoding.ASCII.GetBytes(a)), a => Encoding.ASCII.GetBytes(a.TrimEnd(';') + (++n).ToString("000") + ";"));
            AllAnswered(radio, engine, rig, q, (sent, answer) => Tuple.Create(0, ";"));
        }

        // Five bytes, no ";" and no length in the answer: the S meter of an FT-817 is one byte, and any byte.
        [Test] public static void Hamlib_the_one_byte_answers_of_an_old_Yaesu()
        {
            With(Kind.OldYaesu, 1020, "FT-817", null, (radio, engine, rig) =>
            {
                AllAnswered(radio, engine, rig, new Dictionary<string, byte[]> { { "00 00 00 00 E8", new byte[] { 1, 0, 0x41, 0x0A, 0xFF } } }, (s, a) => Tuple.Create(5, ""));
                foreach (byte value in new byte[] { 0x07, 0x00, 0x0A, 0x0D, 0x20, 0x41, 0x5C, 0x8F, 0xFF })
                    AllAnswered(radio, engine, rig, new Dictionary<string, byte[]> { { "00 00 00 00 E7", new[] { value } } }, (s, a) => Tuple.Create(1, ""));
                AllArrive(radio, engine, rig, new[] { "00 00 00 00 85", "11 00 00 00 07" });
            });
        }

        // ── split, the other VFO, transmit ──

        const int On = 0x8000, Off = 0x10000, Equal = 0x2000, FreqB = 8, Tx = 0x00400000, Rx = 0x00200000;

        static void SplitAndTransmit(Kind kind, int model, string name, Action<Radio> prepare)
        {
            With(kind, model, name, prepare, (radio, engine, rig) =>
            {
                foreach (int p in new[] { On, Off, Equal, FreqB, Tx, Rx, 2 }) Check.True((rig.WriteableParams & p) != 0, name + " can " + p.ToString("X"));
                Wait("split off is known", 5000, () => (int)rig.Split == Off);
                rig.Vfo = (OmniRig.RigParamX)Equal; rig.FreqB = 14036500; rig.Split = (OmniRig.RigParamX)On;
                Wait("split", 8000, () => radio.Split && radio.B == 14036500 && (int)rig.Split == On && rig.GetTxFrequency() == 14036500);
                Check.Equal(14034000L, radio.A, "the main VFO did not move"); Check.Equal(14034000, rig.GetRxFrequency());
                if (kind == Kind.Icom) { radio.B = 14038000; Wait("the other VFO was turned by hand", 5000, () => rig.GetTxFrequency() == 14038000); }
                rig.Split = (OmniRig.RigParamX)Off;
                Wait("split off", 8000, () => !radio.Split && (int)rig.Split == Off && rig.GetTxFrequency() == 14034000);

                rig.Tx = (OmniRig.RigParamX)Tx; Wait("transmits", 5000, () => radio.Sending && (int)rig.Tx == Tx);
                rig.Tx = (OmniRig.RigParamX)Rx; Wait("receives", 5000, () => !radio.Sending && (int)rig.Tx == Rx);

                // HolyLogger is closed while the radio transmits.
                rig.Tx = (OmniRig.RigParamX)Tx; Wait("transmits again", 5000, () => radio.Sending);
                engine.Dispose();
                Wait("a closed HolyLogger does not leave the radio transmitting", 500, () => !radio.Sending);
            });
        }

        // The radio stops answering while it transmits (RF in the cable), and the message ends meanwhile: receive used to be
        // thrown away, and the radio was left transmitting when it was back.
        static void AwayWhileSending(Kind kind, int model, string name, Action<Radio> prepare)
        {
            With(kind, model, name, prepare, (radio, engine, rig) =>
            {
                rig.Tx = (OmniRig.RigParamX)Tx; Wait("transmits", 5000, () => radio.Sending);
                radio.Deaf = true;
                Wait("it is seen to be away", 20000, () => rig.Status != OmniRig.RigStatusX.ST_ONLINE);
                rig.Tx = (OmniRig.RigParamX)Rx;
                Thread.Sleep(1500);
                Check.True(radio.Sending, "it could not hear it");
                radio.Deaf = false;
                Wait("back to receive as soon as it hears", 30000, () => !radio.Sending);
                Wait("and it is there again", 30000, () => rig.Status == OmniRig.RigStatusX.ST_ONLINE && (int)rig.Tx == Rx);

                // It can transmit again after that, and is not switched back by itself.
                rig.Tx = (OmniRig.RigParamX)Tx; Wait("transmits again", 5000, () => radio.Sending);
                Thread.Sleep(2000);
                Check.True(radio.Sending, "it goes on transmitting");

                // As at a crash.
                engine.Link.ReceiveNow(3000);
                Check.False(radio.Sending, "back at once");
            });
        }

        [Test] public static void Hamlib_a_radio_away_while_sending_goes_back_to_receive_IC7610() { AwayWhileSending(Kind.Icom, 3078, "IC-7610", null); }
        [Test] public static void Hamlib_a_radio_away_while_sending_goes_back_to_receive_TS590() { AwayWhileSending(Kind.Kenwood, 2037, "TS-590SG", r => r.Id = "023"); }

        [Test] public static void Hamlib_split_and_transmit_IC7610() { SplitAndTransmit(Kind.Icom, 3078, "IC-7610", null); }
        [Test] public static void Hamlib_split_and_transmit_IC7300_with_echo() { SplitAndTransmit(Kind.Icom, 3073, "IC-7300", r => r.Echo = true); }
        [Test] public static void Hamlib_split_and_transmit_FT891() { SplitAndTransmit(Kind.Yaesu, 1036, "FT-891", null); }
        [Test] public static void Hamlib_split_and_transmit_TS590() { SplitAndTransmit(Kind.Kenwood, 2037, "TS-590SG", r => r.Id = "023"); }

        [Test] public static void Hamlib_an_Icom_without_command_25_has_no_split()
        {
            With(Kind.Icom, 3060, "IC-7000", r => r.Has25 = false, (radio, engine, rig) =>
            {
                Check.Equal(0, rig.WriteableParams & (On | Off | FreqB | Equal), "not offered");
                Check.False(radio.Heard.Any(h => h.Length == 7 && h[4] == 7), "its VFO is never changed");
            });
        }

        [Test] public static void Hamlib_the_FT991A_says_who_it_is()
        {
            With(Kind.Yaesu, 1035, "FT-991", r => r.Id = "0670", (radio, engine, rig) => Check.Equal("FT-991A", rig.RigType));
        }

        // SDR Console on the QO-100 satellite: a "TS-2000" above the 2147 MHz where OmniRig's numbers end (4Z1ZV, 2026-12-26).
        [Test] public static void Hamlib_a_radio_above_2147_MHz_is_read_and_set()
        {
            With(Kind.Kenwood, 2014, "TS-2000", r => { r.Id = "019"; r.A = 10489500000; }, (radio, engine, rig) =>
            {
                Check.Equal(10489500000L, rig.RxHz()); Check.Equal(10489500000L, rig.TxHz());
                rig.SetHz(true, 10489612340);
                Wait("the wheel moved it", 8000, () => radio.A == 10489612340 && rig.RxHz() == 10489612340);
                rig.SetHz(true, 14034000);
                Wait("and down to HF", 8000, () => radio.A == 14034000 && rig.RxHz() == 14034000 && rig.GetRxFrequency() == 14034000);
            });
        }

        // Stopping CW goes out at once, also while the radio is being asked.
        [Test] public static void Hamlib_a_command_reaches_the_radio_quickly()
        {
            With(Kind.Icom, 3078, "IC-7610", null, (radio, engine, rig) =>
            {
                long worst = 0;
                for (int i = 0; i < 40; i++)
                {
                    var c = Parse("FE FE 98 E0 14 0C 00 " + i.ToString("00") + " FD");
                    var clock = Stopwatch.StartNew(); rig.SendCustomCommand(c, 6, "");
                    Wait("arrived", 3000, () => radio.Heard.Any(h => h.SequenceEqual(c)));
                    worst = Math.Max(worst, clock.ElapsedMilliseconds); Thread.Sleep(37);
                }
                Check.True(worst < 250, "the slowest took " + worst + " ms");
            });
        }

        // ── the names ──

        // Hamlib's name of a radio must lead to the very same commands as OmniRig's name of it.
        [Test] public static void Hamlib_its_names_lead_to_the_same_commands()
        {
            var all = Hamlib.Models().Select(m => m.Name).ToList();
            foreach (var pair in new[] { "IC-7610=IC-7610", "IC-7300=IC-7300", "IC-7300MK2=IC-7300MK2", "IC-705=IC-705", "IC-9700=IC-9700", "IC-7760=IC-7760", "IC-7100=IC-7100", "IC-7850/7851=IC-7851", "IC-756PROIII=IC-756 Pro III",
                                         "IC-756PROII=IC-756 Pro II", "IC-756PRO=IC-756 Pro", "IC-706MkIIG=IC-706 MKIIG", "IC-706MkII=IC-706 MKII", "IC-746PRO=IC-746 Pro", "IC-820H=IC- 820", "IC-821H=IC- 821", "ID-5100=ID-5100A", "IC-910=IC-910", "IC-9100=IC-9100", "IC-7000=IC-7000",
                                         "FT-891=FT-891", "FT-710=FT-710", "FT-991=FT-991", "FTDX-10=FTDX10", "FTDX-101D=FTDX101D", "FTDX-101MP=FTDX101D", "FT-100=FT-100 D", "FT-817=FT-817", "FT-818=FT-817", "FT-857=FT-857", "FT-897=FT-897", "FT-897D=FT-897", "FT-847=FT-847",
                                         "TS-590S=TS-590", "TS-590SG=TS-590", "TS-480=TS-480", "TS-2000=TS-2000", "K3=Elecraft K3", "K3S=Elecraft K3", "K4=Elecraft K4", "KX2=Elecraft KX2", "KX3=Elecraft KX3" })
            {
                var p = pair.Split('=');
                Check.True(all.Contains(p[0]), "Hamlib has a radio " + p[0]);
                Check.Equal(p[1], Hamlib.RadioName(p[0]));
            }
            foreach (string vhf in Contests.ContestRadioCommands.VhfUhfRadios.Where(r => Contests.ContestRadioCommands.DefaultFor(r) != null))
                if (!new[] { "DATA", "SAT", "PST", "e4", "v2" }.Any(vhf.Contains) && vhf != "FT-991A")
                    Check.True(all.Any(n => Hamlib.RadioName(n) == vhf), "a 2m/70cm radio Hamlib users can have: " + vhf);
        }
    }
}
