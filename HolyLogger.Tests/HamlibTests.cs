using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace HolyLogger.Tests
{
    // The radio through Hamlib. The last tests run the real rigctld against a pretend IC-7300 on this computer's own network;
    // no COM port is opened.
    public static class HamlibTests
    {
        // ── what Hamlib writes ──

        [Test] public static void Hamlib_the_list_of_radios_is_read_and_has_only_radios()
        {
            var all = Hamlib.Models();
            Check.True(all != null && all.Count > 200, "a long list");
            Check.Equal("Icom IC-7300", all.First(m => m.Number == 3073).ToString());
            Check.Equal("Yaesu FT-891", all.First(m => m.Number == 1036).ToString());
            var another = all.Single(m => m.Number == HamlibRadioSetup.AnotherProgram);
            Check.Equal("Hamlib NET rigctl", another.ToString());
            Check.Equal(string.Join(",", all.Select(m => m.Maker).OrderBy(m => m, System.StringComparer.OrdinalIgnoreCase)), string.Join(",", all.Select(m => m.Maker)), "A to Z, NET rigctl too");
            Check.Equal(1, all.Count(m => m.Number < 1000), "no pretend radios");
            Check.Equal("127.0.0.1:4532", another.NewSetup().Port); Check.Equal("", all[0].NewSetup().Port);
        }

        [Test] public static void Hamlib_the_usual_values_of_a_radio_are_read()
        {
            var ic = Hamlib.Info(3073);
            Check.True(ic.ComPort, "IC-7300 on a COM port");
            Check.Equal("94", ic.CivAddress); Check.Equal(115200, ic.Speed); Check.Equal(1, ic.StopBits); Check.Equal("None", ic.Parity);
            Check.False(ic.Handshake, "IC-7300 handshake");
            Check.Equal("4800,9600,19200,38400,57600,115200", string.Join(",", ic.Speeds));
            var ft = Hamlib.Info(1036);
            Check.False(ft.Icom, "FT-891 has no Icom address"); Check.Equal(38400, ft.Speed); Check.Equal(2, ft.StopBits); Check.True(ft.Handshake, "FT-891 handshake");
        }

        // ── what is remembered ──

        [Test] public static void Hamlib_a_radio_is_remembered_whole()
        {
            var s = new HamlibRadioSetup { Model = 3073, Name = "IC-7300", Port = "COM9", Speed = 19200, DataBits = 7, Parity = "Even", StopBits = 2, Rts = "On", Dtr = "Off", CivAddress = "88", AskMs = 200, WaitMs = 700 };
            Check.Equal(s.Write(), HamlibRadioSetup.Read(s.Write()).Write());
            Check.False(HamlibRadioSetup.Read("").Chosen, "nothing yet");
            Check.False(HamlibRadioSetup.Read("{broken").Chosen, "a broken one is as none");
            Check.False(HamlibRadioSetup.Read("{\"Model\":3073,\"Port\":null}").Ready, "no port yet");
        }

        [Test] public static void Hamlib_the_radio_settings_stay_on_their_computer()
        {
            foreach (string n in new[] { "CatVia", "HamlibRig", "HamlibRadio1", "HamlibRadio2", "HamlibRadio3" })
            {
                Check.True(ProfileManager.ComputerOnly.Contains(n), n);
                Check.True(Properties.Settings.Default.Properties[n] != null, n + " is a setting");
            }
        }

        [Test] public static void Hamlib_omnirig_stays_the_way_until_hamlib_is_chosen()
        {
            Check.Equal("OmniRig", (string)Properties.Settings.Default.Properties["CatVia"].DefaultValue);
            Check.False(Hamlib.InUse, "Hamlib in use");
        }

        // ── the command line ──

        static HamlibRadioSetup Ic(string port) { return new HamlibRadioSetup { Model = 3073, Name = "IC-7300", Port = port, Speed = 19200 }; }

        [Test] public static void Hamlib_the_command_line()
        {
            var ic = Hamlib.Info(3073); var ft = Hamlib.Info(1036);
            Check.Equal("-m 3073 -r COM9 -s 19200 -C rts_state=OFF,dtr_state=OFF", Hamlib.Arguments(Ic("COM9"), ic), "both lines low: one may be the PTT");
            var s = Ic("COM9"); s.CivAddress = "88"; s.StopBits = 2; s.Parity = "Even"; s.DataBits = 7; s.WaitMs = 900; s.Dtr = "On";
            Check.Equal("-m 3073 -r COM9 -s 19200 -c 136 -C data_bits=7,stop_bits=2,serial_parity=Even,rts_state=OFF,dtr_state=ON,timeout=900", Hamlib.Arguments(s, ic));
            var f = new HamlibRadioSetup { Model = 1036, Port = "COM5" };
            Check.Equal("-m 1036 -r COM5 -s 38400 -C dtr_state=OFF", Hamlib.Arguments(f, ft), "the radio uses RTS itself");
            f.Rts = "Off";
            Check.Equal("-m 1036 -r COM5 -s 38400 -C serial_handshake=None,rts_state=OFF,dtr_state=OFF", Hamlib.Arguments(f, ft));
            foreach (string bad in new[] { "", "COM9 -x", "a\"b", "\\\\.\\x" }) Check.True(Hamlib.Arguments(Ic(bad), ic) == null, "refused: " + bad);
        }

        // ── modes ──

        [Test] public static void Hamlib_every_mode_goes_out_and_comes_back_the_same()
        {
            foreach (bool icom in new[] { true, false })
                foreach (int mode in new[] { Hamlib.CwU, Hamlib.CwL, Hamlib.SsbU, Hamlib.SsbL, Hamlib.DigU, Hamlib.DigL, Hamlib.Am, Hamlib.Fm })
                    Check.Equal(mode, Hamlib.ModeFrom(Hamlib.ModeWords(mode, icom)[0], icom), (icom ? "Icom " : "") + mode.ToString("X"));
            Check.Equal(Hamlib.CwL, Hamlib.ModeFrom("CW", true), "an Icom's normal CW is the lower side");
            Check.Equal(Hamlib.CwU, Hamlib.ModeFrom("CW", false), "the others' is the upper one");
            Check.Equal(1, Hamlib.ModeFrom("SOMETHING", true), "unknown");
        }

        [Test] public static void Hamlib_an_answer_is_read_to_its_last_line()
        {
            var a = new HamlibLink.Answer();
            Check.False(HamlibLink.TakeLine(a, "get_mode:"), "first"); Check.False(HamlibLink.TakeLine(a, "Mode: USB"), "second");
            Check.True(HamlibLink.TakeLine(a, "RPRT -5"), "last");
            Check.Equal(-5, a.Code); Check.Equal("USB", a.Value("Mode")); Check.Equal("", a.Value("Passband"));
        }

        // ── Find my radio ──

        sealed class Cable : ICatPort
        {
            readonly string _answer; public Cable(string answer) { _answer = answer; }
            public byte[] Ask(byte[] q, int waitMs, Func<byte[], bool> enough) { return System.Text.Encoding.ASCII.GetBytes(_answer); }
            public void Dispose() { }
        }

        static FoundRadio Find(HamlibFinder f, params string[] ports)
        {
            return f.Find(ports.Select(p => new CatPortInfo { Name = p }).ToList(), (p, s) => { }, CancellationToken.None);
        }

        [Test] public static void Hamlib_find_my_radio()
        {
            var ts = new HamlibRadioSetup { Model = 2037, Name = "TS-590SG" };
            var info = new HamlibModelInfo { ComPort = true, Speed = 9600, SlowestSpeed = 4800, FastestSpeed = 115200, Handshake = true };
            Func<HamlibRadioSetup, Func<bool>, bool> never = (s, c) => { throw new CheckFailed("Hamlib must not be asked"); };

            var quick = Find(new HamlibFinder(ts, info, (p, s, rts) => { Check.False(rts, "RTS stays low: it may be the PTT"); return new Cable(p == "COM4" && s == 19200 ? "ID023;" : ""); }, never), "COM3", "COM4");
            Check.Equal("COM4 19200", quick.Port.Name + " " + quick.Speed, "by its own answer");

            // An old radio that does not say who it is: Hamlib tries by itself, and never on a port another program has.
            var asked = new List<string>();
            var f = new HamlibFinder(ts, info, (p, s, rts) => { if (p == "COM3") throw new UnauthorizedAccessException(); return new Cable(""); },
                                     (s, c) => { asked.Add(s.Port); Check.Equal("Off", s.Rts); return s.Port == "COM5" && s.Speed == 4800; });
            var slow = Find(f, "COM3", "COM5");
            Check.Equal("COM5 4800", slow.Port.Name + " " + slow.Speed, "by Hamlib");
            Check.False(asked.Contains("COM3"), "not on a busy port"); Check.Equal("COM3", string.Join(",", f.Busy));

            // A Yaesu's four digits are not a Kenwood's three.
            Check.True(Find(new HamlibFinder(new HamlibRadioSetup { Model = 1036, Name = "FT-891" }, info, (p, s, rts) => new Cable("ID023;"), never), "COM4") == null, "a Kenwood is no FT-891");
        }

        // ── the real Hamlib, with a pretend IC-7300 ──

        sealed class PretendIcom : IDisposable
        {
            readonly TcpListener _listen = new TcpListener(IPAddress.Loopback, 0);
            readonly List<TcpClient> _open = new List<TcpClient>();
            public volatile int Hz = 14074000; public volatile byte Mode = 1; public volatile bool Off, Sending;
            public string Address { get { return "127.0.0.1:" + ((IPEndPoint)_listen.LocalEndpoint).Port; } }

            public PretendIcom()
            {
                _listen.Start();
                new Thread(() => { try { while (true) { var c = _listen.AcceptTcpClient(); lock (_open) _open.Add(c); new Thread(() => Serve(c)) { IsBackground = true }.Start(); } } catch { } }) { IsBackground = true }.Start();
            }

            static byte[] Bcd(int n) { string s = n.ToString("0000000000"); return new[] { 8, 6, 4, 2, 0 }.Select(i => Convert.ToByte(s.Substring(i, 2), 16)).ToArray(); }

            void Serve(TcpClient c)
            {
                try
                {
                    var s = c.GetStream(); var m = new List<byte>();
                    for (int b; (b = s.ReadByte()) >= 0;)
                    {
                        m.Add((byte)b);
                        if (b != 0xFD) continue;
                        while (m.Count > 1 && !(m[0] == 0xFE && m[1] == 0xFE)) m.RemoveAt(0);
                        var q = m.Skip(4).Take(m.Count - 5).ToArray(); m.Clear();
                        if (q.Length == 0 || Off) continue;
                        byte[] a = { 0xFB };
                        if (q[0] == 0x03) a = new byte[] { 0x03 }.Concat(Bcd(Hz)).ToArray();
                        else if (q[0] == 0x25 && q.Length == 2) a = q.Concat(Bcd(Hz)).ToArray();
                        else if (q[0] == 0x04) a = new byte[] { 0x04, Mode, 1 };
                        else if (q[0] == 0x26 && q.Length == 2) a = new byte[] { 0x26, q[1], Mode, 0, 1 };
                        else if (q[0] == 0x1C && q.Length == 2) a = new byte[] { 0x1C, q[1], (byte)(Sending ? 1 : 0) };
                        else if (q[0] == 0x05 || q[0] == 0x25) Hz = int.Parse(string.Concat(q.Skip(q[0] == 5 ? 1 : 2).Reverse().Select(x => x.ToString("X2"))));
                        else if (q[0] == 0x06) Mode = q[1];
                        else if (q[0] == 0x26) Mode = q[2];
                        else if (q.Length <= 2) a = new byte[] { 0xFA };
                        var whole = new byte[] { 0xFE, 0xFE, 0xE0, 0x94 }.Concat(a).Concat(new byte[] { 0xFD }).ToArray();
                        s.Write(whole, 0, whole.Length);
                    }
                }
                catch { }
            }

            public void Dispose() { _listen.Stop(); lock (_open) foreach (var c in _open) c.Close(); }
        }

        static void Wait(string what, int ms, Func<bool> done)
        {
            var clock = Stopwatch.StartNew();
            while (!done()) { if (clock.ElapsedMilliseconds > ms) throw new CheckFailed("after " + ms + " ms: " + what); Thread.Sleep(20); }
        }

        static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }

        [Test] public static void Hamlib_the_radio_is_read_and_set_and_shared()
        {
            using (var radio = new PretendIcom())
            {
                int statuses = 0, turns = 0, port = FreePort();
                var setup = Ic(radio.Address); setup.AskMs = 200;
                var engine = new HamlibEngine(setup, a => a(), port);
                engine.StatusChange += n => Interlocked.Increment(ref statuses);
                engine.ParamsChange += (n, p) => Interlocked.Increment(ref turns);
                OmniRig.RigX rig = engine.Rig1;
                Check.True(rig.Status != OmniRig.RigStatusX.ST_ONLINE, "not there yet");
                engine.Start();
                try
                {
                    Wait("the radio is there", 15000, () => rig.Status == OmniRig.RigStatusX.ST_ONLINE);
                    Check.Equal(14074000, rig.Freq); Check.Equal(14074000, rig.GetRxFrequency()); Check.Equal(Hamlib.SsbU, (int)rig.Mode); Check.Equal("IC-7300", rig.RigType);
                    Check.Equal(1, statuses, "it came once"); Check.True(turns > 0, "and its frequency was told");

                    radio.Hz = 7012340; Wait("the dial was turned", 5000, () => rig.Freq == 7012340);
                    radio.Sending = true; Wait("it transmits", 5000, () => (int)rig.Tx == 0x00400000);
                    radio.Sending = false; Wait("it receives", 5000, () => (int)rig.Tx == 0x00200000);

                    // As TryTuneRigFrequencyAsync does it: the mode, then the frequency. And the wheel: many, fast.
                    rig.Mode = (OmniRig.RigParamX)Hamlib.CwL; rig.Freq = 21025500;
                    Wait("CW on 21025.5", 5000, () => rig.Freq == 21025500 && (int)rig.Mode == Hamlib.CwL);
                    Check.Equal(3, (int)radio.Mode, "the Icom's normal CW"); Check.Equal(21025500, radio.Hz);
                    var clock = Stopwatch.StartNew();
                    for (int i = 1; i <= 50; i++) rig.Freq = 21025500 + i * 10;
                    Check.True(clock.ElapsedMilliseconds < 200, "setting does not wait for the radio: " + clock.ElapsedMilliseconds + " ms");
                    Wait("the last one of the wheel", 5000, () => radio.Hz == 21026000 && rig.Freq == 21026000);

                    // Another program, at the same time.
                    using (var other = new TcpClient("127.0.0.1", engine.Link.SharedPort))
                    {
                        var s = other.GetStream(); s.ReadTimeout = 5000;
                        s.Write(new byte[] { (byte)'f', (byte)'\n' }, 0, 2);
                        Check.Equal("21026000", new System.IO.StreamReader(s).ReadLine(), "another program reads the radio too");
                    }
                    Check.Equal(port, engine.Link.SharedPort);

                    radio.Off = true;
                    Wait("the radio was switched off", 12000, () => rig.Status != OmniRig.RigStatusX.ST_ONLINE);
                    rig.Freq = 3500000;
                    radio.Off = false;
                    Wait("and on again", 40000, () => rig.Status == OmniRig.RigStatusX.ST_ONLINE);
                    Thread.Sleep(500);
                    Check.Equal(21026000, radio.Hz, "an order given while it was off is not sent later");
                }
                finally { var clock = Stopwatch.StartNew(); engine.Dispose(); Check.True(clock.ElapsedMilliseconds < 3500, "ends quickly: " + clock.ElapsedMilliseconds); }
                bool closed = false; try { new TcpClient("127.0.0.1", port).Close(); } catch (SocketException) { closed = true; }
                Check.True(closed, "Hamlib's program ended too");
            }
        }

        // 4Z1ZV, 2027-01-01: TRXdeck holds the radio. Here a second Hamlib holds the pretend radio, and HolyLogger goes to it.
        [Test] public static void Hamlib_the_radio_of_another_program_is_read_and_set()
        {
            using (var radio = new PretendIcom())
            {
                int port = FreePort(), usual = FreePort();
                var theirs = new HamlibLink(Ic(radio.Address), port);
                var setup = new HamlibRadioSetup { Model = HamlibRadioSetup.AnotherProgram, Name = "NET rigctl", Port = "127.0.0.1:" + port, AskMs = 200 };
                var ours = new HamlibEngine(setup, a => a(), usual);
                OmniRig.RigX rig = ours.Rig1;
                ours.Start();
                try
                {
                    Wait("said that nobody is there", 15000, () => ours.Link.Trouble != null);
                    Check.Equal(setup.SilentText, ours.Link.Trouble);
                    Check.Equal(0L, Hamlib.AskOnce(setup, Hamlib.Info(setup.Model), 15000, null), "Test, nobody there");
                    theirs.Start();
                    Wait("the radio is there", 40000, () => rig.Status == OmniRig.RigStatusX.ST_ONLINE);
                    Check.Equal(14074000, rig.Freq); Check.Equal(Hamlib.SsbU, (int)rig.Mode);
                    Check.Equal(14074000L, Hamlib.AskOnce(setup, Hamlib.Info(setup.Model), 15000, null), "Test");
                    Check.True(ours.Link.SharedPort != usual, "the usual port stays free for the other program");
                    radio.Hz = 7012340; Wait("the dial was turned", 8000, () => rig.Freq == 7012340);
                    radio.Sending = true; Wait("it transmits", 8000, () => (int)rig.Tx == 0x00400000);
                    radio.Sending = false; Wait("it receives", 8000, () => (int)rig.Tx == 0x00200000);
                    rig.Mode = (OmniRig.RigParamX)Hamlib.SsbL; rig.Freq = 3755000;
                    Wait("LSB on 3755", 8000, () => radio.Hz == 3755000 && radio.Mode == 0 && rig.Freq == 3755000 && (int)rig.Mode == Hamlib.SsbL);
                }
                finally { ours.Dispose(); theirs.Dispose(); }
            }
        }

        [Test] public static void Hamlib_a_port_in_use_by_another_hamlib_is_left_alone()
        {
            using (var radio = new PretendIcom())
            {
                var taken = new TcpListener(IPAddress.Loopback, 0); taken.Start();
                int port = ((IPEndPoint)taken.LocalEndpoint).Port;
                var link = new HamlibLink(Ic(radio.Address), port);
                link.Start();
                try { Wait("the radio is there", 15000, () => link.Online); Check.True(link.SharedPort != port, "another port was taken"); }
                finally { link.Dispose(); taken.Stop(); }
            }
        }

        [Test] public static void Hamlib_a_missing_port_is_said_in_plain_words()
        {
            Check.Equal("There is no COM250 now. Is the radio's cable connected?", HamlibLink.PortTrouble("COM250"));
            var link = new HamlibLink(Ic("COM250"), FreePort());
            link.Start();
            try { Wait("said", 15000, () => link.Trouble != null); Check.Equal("There is no COM250 now. Is the radio's cable connected?", link.Trouble); Check.False(link.Online, "online"); }
            finally { link.Dispose(); }
        }

        [Test] public static void Hamlib_says_connecting_for_a_limited_time_and_then_what_to_do()
        {
            Check.True(HamlibLink.IsConnecting(false, 29000), "still connecting");
            Check.False(HamlibLink.IsConnecting(false, HamlibLink.ConnectingMs), "the limit");
            Check.False(HamlibLink.IsConnecting(true, 1000), "a radio that was there and went");
            var cable = new HamlibRadioSetup { Model = 3078, Name = "IC-7610", Port = "COM9" };
            Check.Equal("COM9 is used by OmniRig. Click Find my radio.", HamlibLink.TroubleText("COM9 is used by OmniRig.", cable, true));
            Check.Equal("The radio does not answer. Click Find my radio.", HamlibLink.TroubleText(null, cable, true));
            Check.Equal("The radio does not answer.", HamlibLink.TroubleText(null, cable, false));
            Check.Equal(HamlibLink.CannotStart, HamlibLink.TroubleText(HamlibLink.CannotStart, cable, true));
            var link = new HamlibLink(Ic("COM250"), FreePort());
            link.Start();
            try { Wait("it failed", 15000, () => link.Trouble != null); Check.True(link.Connecting, "it failed once, and goes on trying"); }
            finally { link.Dispose(); }
            using (var radio = new PretendIcom())
            {
                link = new HamlibLink(Ic(radio.Address), FreePort());
                link.Start();
                try
                {
                    Wait("the radio is there", 15000, () => link.Online);
                    Check.False(link.Connecting, "connected"); Check.False(link.NeverAnswered, "it answered");
                    radio.Off = true;
                    Wait("the radio went", 40000, () => !link.Online);
                    Check.False(link.Connecting, "it went: said at once, no spinner");
                }
                finally { link.Dispose(); }
            }
        }

        [Test] public static void Hamlib_the_test_button_asks_once()
        {
            using (var radio = new PretendIcom())
            {
                Check.Equal(14074000L, Hamlib.AskOnce(Ic(radio.Address), Hamlib.Info(3073), 15000, null));
                radio.Off = true;
                Check.Equal(0L, Hamlib.AskOnce(Ic(radio.Address), Hamlib.Info(3073), 3000, null), "a silent radio");
            }
        }
    }
}
