using System;
using System.Linq;
using System.Text;

namespace HolyLogger.Tests
{
    // READING WHAT A RADIO ANSWERS, the cluster's own line that confirms a spot, and the names of
    // bands as the cluster window uses them.
    public static class RadioAnswersTests
    {
        [Test] public static void One_menu_value_is_read_out_of_an_Icom_answer()
        {
            var read = RadioAnswers.IcomValueOf("00 66");
            // FE FE E0 <radio> 1A 05 00 66 <value> FD
            Check.Equal(0x03, read(new byte[] { 0xFE, 0xFE, 0xE0, 0x98, 0x1A, 0x05, 0x00, 0x66, 0x03, 0xFD }));
            Check.Equal(0x01, read(new byte[] { 0x11, 0x22, 0xFE, 0xFE, 0xE0, 0x98, 0x1A, 0x05, 0x00, 0x66, 0x01, 0xFD, 0x33 }), "other bytes around it");
            Check.Equal(-1, read(new byte[] { 0xFE, 0xFE, 0xE0, 0x98, 0x1A, 0x05, 0x00, 0x67, 0x03, 0xFD }), "another menu item");
            Check.Equal(-1, read(new byte[] { 0xFE, 0xFE, 0x98, 0xE0, 0x1A, 0x05, 0x00, 0x66, 0x03, 0xFD }), "our own command coming back is not an answer");
            Check.Equal(-1, read(new byte[] { 0xFE, 0xFE, 0xE0, 0x98, 0x1A, 0x05, 0x00, 0x66, 0x03 }), "cut off");
            Check.Equal(-1, read(new byte[0]), "nothing");
        }

        [Test] public static void A_value_is_read_after_any_Icom_command()
        {
            var read = RadioAnswers.IcomValueAfter("1A 05 01 15");
            Check.Equal(0x02, read(new byte[] { 0xFE, 0xFE, 0xE0, 0x94, 0x1A, 0x05, 0x01, 0x15, 0x02, 0xFD }));
            Check.Equal(-1, read(new byte[] { 0xFE, 0xFE, 0xE0, 0x94, 0x1A, 0x05, 0x01, 0x16, 0x02, 0xFD }), "another item");
            Check.Equal(-1, read(new byte[] { 0xFE, 0xFE, 0xE0, 0x94, 0x1A, 0x05, 0x01, 0x15, 0x02, 0x00, 0xFD }), "two value bytes are not one value");

            var shortCommand = RadioAnswers.IcomValueAfter("16  47");      // spaces between do not matter
            Check.Equal(0x01, shortCommand(new byte[] { 0xFE, 0xFE, 0xE0, 0x94, 0x16, 0x47, 0x01, 0xFD }));
            Check.Equal(-1, shortCommand(new byte[0]), "nothing");
        }

        [Test] public static void The_number_in_a_Kenwood_or_Yaesu_answer()
        {
            var read = RadioAnswers.AsciiNumberAfter("KS");
            Check.Equal(25, read(Encoding.ASCII.GetBytes("KS025;")));
            Check.Equal(25, read(Encoding.ASCII.GetBytes("FA00014025000;KS025;MD3;")), "among other answers");
            Check.Equal(-1, read(Encoding.ASCII.GetBytes("KS;")), "no number");
            Check.Equal(-1, read(Encoding.ASCII.GetBytes("KS025")), "not finished");
            Check.Equal(-1, read(new byte[0]), "nothing");

            var menu = RadioAnswers.AsciiNumberAfter("EX0.12 ");     // a dot in the name is a dot, not any sign
            Check.Equal(3, menu(Encoding.ASCII.GetBytes("EX0.12 3;")));
            Check.Equal(-1, menu(Encoding.ASCII.GetBytes("EX0X12 3;")), "the dot must be a dot");
        }

        [Test] public static void Two_decimal_digits_in_one_byte()
        {
            Check.Equal(0, RadioAnswers.Bcd(0x00));
            Check.Equal(25, RadioAnswers.Bcd(0x25));
            Check.Equal(99, RadioAnswers.Bcd(0x99));
            Check.Equal(-1, RadioAnswers.Bcd(0x2A), "A is not a digit");
            Check.Equal(-1, RadioAnswers.Bcd(0xA2), "A is not a digit");
        }

        [Test] public static void Radio_families_that_tell_their_CW_filter_in_text()
        {
            Check.Equal("TS590", RadioAnswers.AsciiFilterFamily("TS-590SG"));
            Check.Equal("TS890", RadioAnswers.AsciiFilterFamily("TS-890"));
            Check.Equal("TS990", RadioAnswers.AsciiFilterFamily("ts-990s"));
            Check.Equal("FTDX", RadioAnswers.AsciiFilterFamily("FTDX10"));
            Check.Equal("FTDX", RadioAnswers.AsciiFilterFamily("FTdx-101D"));
            Check.Equal("FT991", RadioAnswers.AsciiFilterFamily("FT-991A"));
            Check.Equal("FT991", RadioAnswers.AsciiFilterFamily("FT-891"));
            Check.Equal(null, RadioAnswers.AsciiFilterFamily("IC-7610"));
            Check.Equal(null, RadioAnswers.AsciiFilterFamily("TS-2000"));
            Check.Equal(null, RadioAnswers.AsciiFilterFamily(null));
        }

        [Test] public static void Kenwood_sound_input_values_in_words()
        {
            Check.Equal("front Microphone, rear USB Audio", RadioAnswers.Ts890Ms(12));
            Check.Equal("front OFF, rear OFF", RadioAnswers.Ts890Ms(0));
            Check.Equal("front Microphone, rear LAN", RadioAnswers.Ts890Ms(13));
            Check.Equal("front OFF, rear 7", RadioAnswers.Ts890Ms(7), "an unknown number is shown as it is");

            Check.Equal("(none)", RadioAnswers.Ts990Ms(0));
            Check.Equal("Microphone", RadioAnswers.Ts990Ms(1000));
            Check.Equal("Microphone + USB Audio", RadioAnswers.Ts990Ms(1010));
            Check.Equal("ACC2 + Optical", RadioAnswers.Ts990Ms(101));
        }

        [Test] public static void The_mode_byte_of_an_Icom_mode_command()
        {
            Check.Equal(3, RadioAnswers.CivModeByte("FEFE94E0.06.03.FD"), "command 06: CW");
            Check.Equal(7, RadioAnswers.CivModeByte("FE FE 94 E0 06 07 FD"), "command 06 with spaces: CW-R");
            Check.Equal(3, RadioAnswers.CivModeByte("fefe94e0.26.00.03.00.01.fd"), "command 26: the mode comes after the VFO byte");
            Check.Equal(-1, RadioAnswers.CivModeByte("FEFE94E0.07.00.FD"), "not a mode command");
            Check.Equal(-1, RadioAnswers.CivModeByte("FEFE94E0.06"), "cut off");
            Check.Equal(-1, RadioAnswers.CivModeByte("MD3;"), "not an Icom command");
            Check.Equal(-1, RadioAnswers.CivModeByte(""), "empty");
            Check.Equal(-1, RadioAnswers.CivModeByte(null), "nothing");
        }

        [Test] public static void One_command_is_read_out_of_a_rig_file()
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HolyLoggerTests-" + Guid.NewGuid().ToString("N") + ".ini");
            System.IO.File.WriteAllLines(path, new[]
            {
                "; a made-up rig file for the test",
                "[INIT1]",
                "Command=FEFE94E0.1A050071.00.FD",
                "",
                "[pmCW_U]",
                "; upper side",
                "Command = FEFE94E0.06.03.FD",
                "ReplyLength=13",
                "[pmCW_L]",
                "ReplyLength=13",
                "[pmSSB_U]",
                "Command=FEFE94E0.06.01.FD"
            });
            try
            {
                Check.Equal("FEFE94E0.06.03.FD", RadioAnswers.ReadIniCommand(path, "pmCW_U"));
                Check.Equal("FEFE94E0.06.03.FD", RadioAnswers.ReadIniCommand(path, "PMCW_u"), "the section name in any letter case");
                Check.Equal(null, RadioAnswers.ReadIniCommand(path, "pmCW_L"), "a section with no command does not take the next section's");
                Check.Equal("FEFE94E0.06.01.FD", RadioAnswers.ReadIniCommand(path, "pmSSB_U"), "the last section");
                Check.Equal(null, RadioAnswers.ReadIniCommand(path, "pmFM"), "a section that is not there");
            }
            finally { try { System.IO.File.Delete(path); } catch { } }
        }

        [Test] public static void The_clusters_line_that_confirms_our_spot()
        {
            const string line = "DX de 4X1AA:     14025.0  K1ABC        CQ                             1234Z";
            Check.True(SpotText.IsSpotConfirmationLine(line, "4X1AA", "K1ABC", 14025.0), "our spot");
            Check.True(SpotText.IsSpotConfirmationLine(line.ToLowerInvariant(), "4x1aa", "k1abc", 14025.9), "letter case does not matter, and 1 kHz off is still ours");
            Check.False(SpotText.IsSpotConfirmationLine(line, "4X1AA", "K1ABC", 14027.0), "another frequency");
            Check.False(SpotText.IsSpotConfirmationLine(line, "4Z5SL", "K1ABC", 14025.0), "another spotter");
            Check.False(SpotText.IsSpotConfirmationLine(line, "4X1AA", "K1AB", 14025.0), "another DX station");
            Check.False(SpotText.IsSpotConfirmationLine("4X1AA de K1ABC 14025.0", "4X1AA", "K1ABC", 14025.0), "not a spot line");
            Check.False(SpotText.IsSpotConfirmationLine("", "4X1AA", "K1ABC", 14025.0), "empty");
            Check.False(SpotText.IsSpotConfirmationLine(null, "4X1AA", "K1ABC", 14025.0), "nothing");
        }

        // A cluster that takes the spot, is silent, and answers only when it is asked: all of it must be in the log line.
        [Test] public static void What_the_cluster_said_about_a_spot_is_recorded()
        {
            var listen = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listen.Start();
            try
            {
                using (var client = new System.Net.Sockets.TcpClient())
                {
                    client.Connect((System.Net.IPEndPoint)listen.LocalEndpoint);
                    using (var server = listen.AcceptTcpClient())
                    using (var reader = new System.IO.StreamReader(client.GetStream()))
                    using (var writer = new System.IO.StreamWriter(client.GetStream()) { NewLine = "\n", AutoFlush = true })
                    {
                        var node = System.Threading.Tasks.Task.Run(() =>
                        {
                            var r = new System.IO.StreamReader(server.GetStream());
                            var w = new System.IO.StreamWriter(server.GetStream()) { AutoFlush = true };
                            string q = r.ReadLine();
                            w.WriteLine("14025.0 K1ABC 1234Z <4X1AA>\a\a");
                            return q;
                        });
                        var record = new SpotRecord();
                        var lines = new ClusterLines(reader, record);
                        bool silent = false;
                        try { lines.ReadAsync(200).GetAwaiter().GetResult(); } catch (TimeoutException) { silent = true; }
                        Check.True(silent, "the cluster is silent");
                        lines.AskAsync(writer, "SH/DX K1ABC").GetAwaiter().GetResult();
                        Check.Equal("SH/DX K1ABC", node.Result, "the question arrived");
                        string text = record.Text("FAILED: not confirmed", "4X1AA", "DX 14025.0 K1ABC CQ");
                        Check.True(text.StartsWith("SPOT FAILED: not confirmed | by 4X1AA | DX 14025.0 K1ABC CQ | +"), text);
                        Check.True(text.Contains("s > SH/DX K1ABC | +"), text);
                        Check.True(text.EndsWith("s < 14025.0 K1ABC 1234Z <4X1AA>"), text);
                    }
                }
            }
            finally { listen.Stop(); }
        }

        // 4X1ZQ, 2026-12-27: the cluster took his FT8 spot and never showed it back. The lines are from his log.
        const string InList = " 10136.0  EX7DY       27-Dec-2026 1933Z  FT8                       <4X1ZQ>";
        const string Prompt = "4X1ZQ de AI9T 27-Dec-2026 1937Z   CCC >";

        [Test] public static void Our_spot_in_the_clusters_list()
        {
            DateTime now = SpotText.ClusterTime(Prompt).Value;
            Check.Equal(new DateTime(2026, 12, 27, 19, 37, 0), now, "the cluster's clock");
            Check.True(SpotText.ClusterTime(InList) == null && SpotText.ClusterTime(null) == null, "not a prompt");
            Check.True(SpotText.IsOurSpotInList(InList, "4X1ZQ", "EX7DY", 10136.0, now), "ours, sent again after 4 minutes");
            Check.False(SpotText.IsOurSpotInList(InList, "4X1ZQ", "EX7DY", 10136.0, now.AddMinutes(20)), "an old one");
            Check.False(SpotText.IsOurSpotInList(InList, "4X1ZQ", "EX7DY", 10136.0, now.AddDays(1)), "yesterday's");
            Check.False(SpotText.IsOurSpotInList(InList, "4Z5SL", "EX7DY", 10136.0, now), "another spotter");
            Check.False(SpotText.IsOurSpotInList(InList, "4X1ZQ", "EX7D", 10136.0, now), "another station");
            Check.False(SpotText.IsOurSpotInList(InList, "4X1ZQ", "EX7DY", 14074.0, now), "another band");
            Check.False(SpotText.IsOurSpotInList(null, "4X1ZQ", "EX7DY", 10136.0, now), "nothing");
        }

        // A made-up cluster that shows nothing back, and answers each SH/DX with the next of the given answers.
        static string Confirm(string first, params string[] answers)
        {
            var listen = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listen.Start();
            try
            {
                using (var client = new System.Net.Sockets.TcpClient())
                {
                    client.Connect((System.Net.IPEndPoint)listen.LocalEndpoint);
                    using (var server = listen.AcceptTcpClient())
                    using (var reader = new System.IO.StreamReader(client.GetStream()))
                    using (var writer = new System.IO.StreamWriter(client.GetStream()) { NewLine = "\n", AutoFlush = true })
                    {
                        System.Threading.Tasks.Task.Run(() =>
                        {
                            var r = new System.IO.StreamReader(server.GetStream());
                            var w = new System.IO.StreamWriter(server.GetStream()) { AutoFlush = true };
                            w.WriteLine(first);
                            foreach (string a in answers)
                            {
                                if (r.ReadLine() != "SH/DX EX7DY") return;
                                w.WriteLine(a);
                                w.WriteLine(Prompt);
                            }
                        });
                        var heard = new System.Collections.Generic.List<string>();
                        return MainWindow.ConfirmSpotAsync(new ClusterLines(reader, new SpotRecord()), writer, "4X1ZQ", "EX7DY", 10136.0, heard, 300)
                            .GetAwaiter().GetResult();
                    }
                }
            }
            finally { listen.Stop(); }
        }

        [Test] public static void A_spot_the_cluster_does_not_show_back_is_looked_up_in_its_list()
        {
            const string other = " 10136.0  EX7DY       27-Dec-2026 1930Z  FT8                       <IZ8NVV>";
            Check.Equal("confirmed", Confirm("DX de 4X1ZQ:    10136.0  EX7DY        FT8                            1937Z"), "shown back");
            Check.Equal("confirmed, it is in the cluster's list", Confirm(Prompt, other + "\n" + InList), "in the list");
            Check.Equal("confirmed, it is in the cluster's list", Confirm(Prompt, other, other + "\n" + InList), "in the list only at the second look");

            string failed = null;
            try { Confirm(Prompt, other, other); } catch (SpotNotConfirmedException ex) { failed = ex.Message; }
            Check.Equal("The spot is not in the cluster's list.", failed, "nowhere");
            failed = null;
            try { Confirm("Error - invalid frequency"); } catch (InvalidOperationException ex) { failed = ex.Message; }
            Check.Equal("The cluster rejected the frequency.", failed, "a refusal stays a refusal");
        }

        [Test] public static void The_details_shown_when_a_spot_did_not_go_through()
        {
            string nl = Environment.NewLine;
            Check.Equal(nl + nl + "Development details:" + nl + "Sent command: (not sent)" + nl + "Cluster reply:" + nl + "(no lines received)" + nl,
                        SpotText.BuildSpotDevelopmentDetails(" ", null));

            var lines = new System.Collections.Generic.List<string>();
            for (int i = 1; i <= 15; i++) lines.Add("line " + i);
            string text = SpotText.BuildSpotDevelopmentDetails("DX 14025.0 K1ABC CQ", lines);
            Check.True(text.Contains("Sent command: DX 14025.0 K1ABC CQ" + nl), "the command");
            Check.False(text.Contains("line 3" + nl), "only the last 12 lines are shown");
            Check.True(text.Contains("Cluster reply:" + nl + "line 4" + nl), "line 4 is the first shown");
            Check.True(text.EndsWith("line 15" + nl), "line 15 is the last");
        }

        [Test] public static void Band_names_as_the_cluster_window_uses_them()
        {
            Check.Equal("20", ClusterBands.NormalizeClusterBandKey(" 20m "));
            Check.Equal("160", ClusterBands.NormalizeClusterBandKey("160M"));
            Check.Equal("20", ClusterBands.NormalizeClusterBandKey("20"));
            Check.Equal("6", ClusterBands.NormalizeClusterBandKey("6M"));
            Check.Equal("4", ClusterBands.NormalizeClusterBandKey("4M"));
            Check.True(MainWindow.ClusterBandOptions.Contains("4"), "4 m is a cluster band");
            Check.Equal("160,80,60,40,30,20,17,15,12,10,6,4,VHF,UHF,SHF",
                MainWindow.AddFourMeters("160,80,60,40,30,20,17,15,12,10,6,VHF,UHF,SHF"), "all ticked: 4 m too");
            Check.Equal("80,40,20", MainWindow.AddFourMeters("80,40,20"), "his own choice stays");
            Check.Equal("VHF", ClusterBands.NormalizeClusterBandKey("2M"));
            Check.Equal("VHF", ClusterBands.NormalizeClusterBandKey("vhf"));
            Check.Equal("UHF", ClusterBands.NormalizeClusterBandKey("70cm"));
            Check.Equal("SHF", ClusterBands.NormalizeClusterBandKey("23CM"));
            Check.Equal("SHF", ClusterBands.NormalizeClusterBandKey("13cm"));
            Check.Equal("", ClusterBands.NormalizeClusterBandKey(null));
            Check.Equal("", ClusterBands.NormalizeClusterBandKey("   "));
            Check.Equal("SAT", ClusterBands.NormalizeClusterBandKey("sat"), "an unknown name stays, in capitals");
        }

        [Test] public static void A_spot_source_is_telnet_unless_it_is_a_program()
        {
            Check.Equal("telnet,pota,sota,wwff", string.Join(",", ClusterBands.ClusterSpotSourceOptions));
            Check.Equal("pota", ClusterBands.NormalizeClusterSpotSource(" POTA "));
            Check.Equal("sota", ClusterBands.NormalizeClusterSpotSource("sota"));
            Check.Equal("wwff", ClusterBands.NormalizeClusterSpotSource("WWFF"));
            Check.Equal("telnet", ClusterBands.NormalizeClusterSpotSource("dxcluster"));
            Check.Equal("telnet", ClusterBands.NormalizeClusterSpotSource(""));
            Check.Equal("telnet", ClusterBands.NormalizeClusterSpotSource(null));
        }
    }
}
