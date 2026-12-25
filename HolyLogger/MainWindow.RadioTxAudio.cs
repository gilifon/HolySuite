using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace HolyLogger
{
    // The radio's sound input for PC messages: which radios can be set by CAT, setting the input to USB
    // for one message and putting it back.
    public partial class MainWindow
    {
        // ── THE RADIO TAKES ONLY THE COMPUTER'S SOUND WHILE A MESSAGE PLAYS (his request, 2026-12-01) ──
        //
        // A friend's IC-7300 went to transmit and sent nothing: in plain USB/LSB the radio takes its
        // transmit sound from the input chosen in its own menu, and the IC-7300's factory setting is
        // MIC,ACC. Until 2026-11-30 HolyLogger only read that setting and told him what to change. And
        // MIC,USB - the right setting for everyday use - puts the shack's noise from the microphone on top
        // of the message.
        //
        // SO NOW, FOR EACH MESSAGE (his rule, 2026-12-01): the radio's SSB input is read, set to USB ALONE
        // just before the transmitter goes on, and put back to exactly what it was when the message ends -
        // so the message goes out free of room noise, and his microphone works as before the moment it
        // is over. Read back after every change, so a radio that did not take it is caught.
        //
        // PUT BACK WHATEVER HAPPENS. The old values are written to Audio Messages' settings BEFORE the
        // radio is changed and cleared only once they are back. A lost CAT link puts them back when the
        // radio answers again (the 5-second tick); a crash puts them back at the next start - but only if
        // the item still reads USB alone, so a change he made by hand in between is left alone.
        //
        // ONLY WHEN THE SOUND GOES IN BY THE RADIO'S OWN USB - the card to the radio is the radio's
        // "USB Audio CODEC". Any other card means an interface box into MIC, ACC or the rear DATA jack,
        // which is right for those radios, and HolyLogger cannot see which, so nothing is touched.
        // The one exception is the FT-891 (AnyCard, below).
        //
        // EACH FROM THE MAKER'S OWN DOCUMENT (copies in his Downloads\Radio Manuals):
        //   IC-7300    Full Manual A7292-4EX-5: 1A 05 0066 "MOD input connector during DATA OFF"
        //              (00=MIC, 01=ACC, 02=MIC/ACC, 03=USB); MENU > SET > Connectors > DATA OFF MOD, p. 12-8,
        //              default MIC,ACC. No MIC+USB choice: on USB the microphone does not work in SSB.
        //              Newer firmware adds 04=MIC/USB (Full Manual IC-7300_ENG_FM_12b, p. 12-10 and the CI-V table
        //              "00 66 00 to 04") - his radio answered 04 on 2026-12-16.
        //   IC-7300MK2 CI-V Reference Guide p. 9: 1A 05 00 84 DATA OFF MOD
        //              (00=MIC, 01=USB, 02=ACC, 03=MIC,USB, 04=MIC,ACC, 05=LAN) - its own order, not the IC-7300's.
        //   IC-7610    CI-V Reference Guide p. 6: 1A 05 00 91 Connectors > MOD Input > DATA OFF MOD, in Set mode
        //              (00=MIC, 01=ACC, 02=MIC,ACC, 03=USB, 04=MIC,USB, 05=LAN).
        //   IC-9700    CI-V Reference Guide p. 8: 1A 05 0115 SET > Connectors > MOD Input > DATA OFF MOD, the
        //              IC-7610's values.
        //   FTDX101    CAT Reference, Table 2, RADIO SETTING > MODE SSB: EX 01 01 11 SSB MOD SOURCE
        //              (0: MIC 1: REAR), EX 01 01 12 REAR SELECT (0: DATA 1: USB).
        //   FTDX10     CAT Reference, Table 2, the same two at EX 01 01 13 and EX 01 01 14.
        //   FT-991A    CAT Reference: menu 106 SSB MIC SELECT (0: MIC 1: REAR), 109 SSB PORT SELECT (0: DATA 1: USB).
        // Added 2026-12-01 (his request: "as many radios as you can"), each from the maker's own document:
        //   IC-705     CI-V Reference Guide (IC-705_ENG_CI-V_6): 1A 05 0118 DATA OFF MOD
        //              (00=MIC, 01=USB, 02=MIC,USB, 03=WLAN).
        //   IC-905     CI-V Reference Guide: 1A 05 0126 DATA OFF MOD (00=MIC, 01=USB, 02=MIC,USB, 03=LAN).
        //   IC-7100    Full Manual (IC-7100_ENG_FM_5) p. 20: 1A 05 0090 "modulation input setting in the DATA
        //              mode OFF" (00=MIC, 01=ACC, 02=MIC,ACC, 03=USB) - the IC-7300's order, no MIC+USB.
        //   IC-7760    CI-V Reference Guide (IC-7760_ENG_CI-V_2): 1A 05 0129 DATA OFF MOD (00=MIC, 01=USB,
        //              02=LINE-IN, 03=ACC, 04=MIC,USB, 05=MIC,LINE-IN, 06=MIC,ACC, 07=MIC,USB,ACC,
        //              08=MIC,LINE-IN,ACC, 09=LAN).
        //   TS-890S    PC Control Command Reference: MS "Transmission Audio Entry Sound Generator Selection",
        //              MS P1 P2 P3; P1 0 = SEND/PTT, P2 front (0 OFF, 1 Microphone), P3 rear (0 OFF, 1 ACC 2,
        //              2 USB Audio, 3 LAN). So MS002; = microphone off, USB Audio on, for SEND/PTT.
        //   TS-990S    PC Control Command Reference: the same MS, MS P1 P2 P3 P4 P5; P2 microphone, P3 ACC2,
        //              P4 USB-Audio, P5 optical, each 0 OFF / 1 ON. So MS00010; = USB Audio alone.
        //   TS-590S/SG PC Control Command Reference: there is no MS. Its TX command chooses instead - TX0; "SEND
        //              (normal transmission using the MIC input)", TX1; "DATA SEND (ACC2/ USB input)" - and menu
        //              063 (TS-590S) / 069 (TS-590SG) "DATA modulation line" (0 ACC2, 1 USB) says which of the
        //              two. So for a message the menu is set to USB and the radio keyed with TX1;.
        //   Kenwood radios are told apart by their ID; answer (same documents): 021 TS-590S, 022 TS-990S,
        //   023 TS-590SG, 024 TS-890S - OmniRig has one file for both TS-590s and none for the TS-890S.
        //   FT-891     CAT Reference (1609-A0), menu table: 1105 SSB MIC SELECT (0: MIC 1: REAR), one digit. REAR is
        //              the DATA jack: its CAT Reference calls its USB a "USB to Dual UART Bridge" (COM ports only),
        //              so the sound comes through an interface box into that jack, whatever the card is called.
        //              Hence AnyCard; and SsbOnly, so CW and data are never touched (his request, 2026-12-24).
        //              Not yet tried on a real FT-891.
        //   IC-7850/7851 Instruction Manual (IC-7850_7851_ENG_IM_3), CI-V command table: 1A 05 0063 "MOD input
        //              connector during DATA OFF" (00=MIC, 01=ACC-A, 02=ACC-B, 03=MIC/ACC-A, 04=MIC/ACC-B,
        //              05=ACC-A/ACC-B, 06=MIC/ACC-A/ACC-B, 07=S/P DIF, 08=USB, 09=LAN, 10=MIC/USB).
        //              10 is written 10 - Icom's data is BCD, so it arrives as the byte 0x10 (see ReadTxAudioItem).
        //   IC-7600    Instruction Manual (IC-7600_ENG_4), CI-V table: 1A 05 0030 "MOD input connector during
        //              DATA OFF" (00=MIC, 01=ACC, 02=MIC+ACC, 03=USB).
        //   IC-7410    Instruction Manual (IC-7410_ENG_01): 1A 05 0038, the same four values.
        //   IC-9100    Instruction Manual (IC-9100_ENG_2a): 1A 05 0056, the same four values.
        //   IC-7200    Advanced Instructions (IC-7200_ENG_CD_0b): 1A 03 23 - its menu items sit under 1A 03, not
        //              1A 05 (0=MIC, 1=ACC, 2=MIC+ACC, 3=USB). Hence IcomCmd.
        //   FT-710     CAT Operation Reference (the Japanese edition, its tables in English): EX 01 01 14
        //              RADIO SETTING > MODE SSB > MOD SOURCE (0: MIC 1: USB 2: REAR (RTTY/DATA) 3: AUTO), one
        //              digit - one item where the FTDX10 has two.
        sealed class TxAudioItem
        {
            public string Path;       // where it is in the radio's menu, in the radio's words
            public string Ask;        // Icom: the item after 1A 05; Yaesu: the whole read command
            public string[] Values;   // what each value means, in the radio's words
            public int[] Good;        // the values that let the USB sound through
            public string SetTo;      // what to choose
            public int UsbOnly;       // the value that takes the USB sound and nothing else - set for a message
            public int Digits = 1;    // Yaesu / Kenwood: how many digits the value is written with
            public Func<int, string> Describe;   // for a value made of several digits (Kenwood MS), instead of Values
        }

        sealed class TxAudioRadio
        {
            public string Key;        // the start of VoiceModelKey's name for it
            public string Name;       // as people write it
            public bool Icom;
            public string Note;       // said under the advice, or null
            public bool Tested;       // tried on a real radio
            public TxAudioItem[] Items;
            public int KenwoodId;     // Kenwood: the radio's ID; answer that picks this entry (0 = not Kenwood)
            public string KeyCommand; // keys the radio with this instead of OmniRig's transmit (TS-590: TX1;)
            public bool AnyCard;      // set whatever the sound card is called: its sound comes by an interface box
            public bool SsbOnly;      // set only while the radio is in SSB
            public string IcomCmd = "1A 05";   // the command its menu items sit under (IC-7200: 1A 03)
        }

        static readonly string[] IcomModInputs = { "MIC", "ACC", "MIC,ACC", "USB", "MIC,USB", "LAN" };

        // Order matters where one name starts another: IC7300MK2 before IC7300, FTDX101 before FTDX10.
        static readonly TxAudioRadio[] TxAudioRadios =
        {
            new TxAudioRadio { Key = "IC7600", Name = "IC-7600", Icom = true, Items = new[] { new TxAudioItem {
                Path = "MENU > SET > ACC > DATA OFF MOD", Ask = "00 30",
                Values = new[] { "MIC", "ACC", "MIC,ACC", "USB" }, Good = new[] { 3 }, SetTo = "USB", UsbOnly = 3 } } },
            new TxAudioRadio { Key = "IC7410", Name = "IC-7410", Icom = true, Items = new[] { new TxAudioItem {
                Path = "MENU > SET > DATA OFF MOD", Ask = "00 38",
                Values = new[] { "MIC", "ACC", "MIC,ACC", "USB" }, Good = new[] { 3 }, SetTo = "USB", UsbOnly = 3 } } },
            new TxAudioRadio { Key = "IC9100", Name = "IC-9100", Icom = true, Items = new[] { new TxAudioItem {
                Path = "MENU > SET > DATA OFF MOD", Ask = "00 56",
                Values = new[] { "MIC", "ACC", "MIC,ACC", "USB" }, Good = new[] { 3 }, SetTo = "USB", UsbOnly = 3 } } },
            new TxAudioRadio { Key = "IC7200", Name = "IC-7200", Icom = true, IcomCmd = "1A 03", Items = new[] { new TxAudioItem {
                Path = "SET > Modulation input (Data OFF)", Ask = "23",
                Values = new[] { "MIC", "ACC", "MIC,ACC", "USB" }, Good = new[] { 3 }, SetTo = "USB", UsbOnly = 3 } } },
            new TxAudioRadio { Key = "IC785", Name = "IC-7850/7851", Icom = true, Items = new[] { new TxAudioItem {
                Path = "MENU > SET > Connectors > MOD Input > DATA OFF MOD", Ask = "00 63",
                Values = new[] { "MIC", "ACC-A", "ACC-B", "MIC,ACC-A", "MIC,ACC-B", "ACC-A,ACC-B", "MIC,ACC-A,ACC-B", "S/P DIF", "USB", "LAN", "MIC,USB" },
                Good = new[] { 8, 10 }, SetTo = "MIC,USB (or USB)", UsbOnly = 8 } } },
            new TxAudioRadio { Key = "FT710", Name = "FT-710", Icom = false, Items = new[] {
                new TxAudioItem { Path = "MENU > RADIO SETTING > MODE SSB > MOD SOURCE", Ask = "EX010114;",
                                  Values = new[] { "MIC", "USB", "REAR", "AUTO" }, Good = new[] { 1 }, SetTo = "USB", UsbOnly = 1 } } },
            new TxAudioRadio { Key = "IC705", Name = "IC-705", Icom = true, Items = new[] { new TxAudioItem {
                Path = "MENU > SET > Connectors > MOD Input > DATA OFF MOD", Ask = "01 18",
                Values = new[] { "MIC", "USB", "MIC,USB", "WLAN" }, Good = new[] { 1, 2 }, SetTo = "MIC,USB (or USB)", UsbOnly = 1 } } },
            new TxAudioRadio { Key = "IC905", Name = "IC-905", Icom = true, Items = new[] { new TxAudioItem {
                Path = "MENU > SET > Connectors > MOD Input > DATA OFF MOD", Ask = "01 26",
                Values = new[] { "MIC", "USB", "MIC,USB", "LAN" }, Good = new[] { 1, 2 }, SetTo = "MIC,USB (or USB)", UsbOnly = 1 } } },
            new TxAudioRadio { Key = "IC7100", Name = "IC-7100", Icom = true, Items = new[] { new TxAudioItem {
                Path = "MENU > SET > Connectors > DATA OFF MOD", Ask = "00 90",
                Values = new[] { "MIC", "ACC", "MIC,ACC", "USB" }, Good = new[] { 3 }, SetTo = "USB", UsbOnly = 3 } } },
            new TxAudioRadio { Key = "IC7760", Name = "IC-7760", Icom = true, Items = new[] { new TxAudioItem {
                Path = "MENU > SET > Connectors > MOD Input > DATA OFF MOD", Ask = "01 29",
                Values = new[] { "MIC", "USB", "LINE-IN", "ACC", "MIC,USB", "MIC,LINE-IN", "MIC,ACC", "MIC,USB,ACC", "MIC,LINE-IN,ACC", "LAN" },
                Good = new[] { 1, 4, 7 }, SetTo = "MIC,USB (or USB)", UsbOnly = 1 } } },
            new TxAudioRadio { Key = "TS", Name = "TS-890S", KenwoodId = 24, Items = new[] { new TxAudioItem {
                Path = "Transmit audio for SEND/PTT (MS)", Ask = "MS0;", Digits = 2, Describe = RadioAnswers.Ts890Ms,
                Good = new[] { 2, 12 }, SetTo = "microphone + USB Audio (or USB Audio)", UsbOnly = 2 } } },
            new TxAudioRadio { Key = "TS", Name = "TS-990S", KenwoodId = 22, Items = new[] { new TxAudioItem {
                Path = "Transmit audio for SEND/PTT (MS)", Ask = "MS0;", Digits = 4, Describe = RadioAnswers.Ts990Ms,
                Good = new[] { 10, 1010 }, SetTo = "microphone + USB Audio (or USB Audio)", UsbOnly = 10 } } },
            new TxAudioRadio { Key = "TS", Name = "TS-590S", KenwoodId = 21, KeyCommand = "TX1;", Items = new[] { new TxAudioItem {
                Path = "MENU 63 DATA modulation line", Ask = "EX0630000;",
                Values = new[] { "ACC2", "USB" }, Good = new[] { 1 }, SetTo = "USB", UsbOnly = 1 } } },
            new TxAudioRadio { Key = "TS", Name = "TS-590SG", KenwoodId = 23, KeyCommand = "TX1;", Items = new[] { new TxAudioItem {
                Path = "MENU 69 DATA modulation line", Ask = "EX0690000;",
                Values = new[] { "ACC2", "USB" }, Good = new[] { 1 }, SetTo = "USB", UsbOnly = 1 } } },
            new TxAudioRadio { Key = "IC7300MK2", Name = "IC-7300MK2", Icom = true, Items = new[] { new TxAudioItem {
                Path = "MENU > SET > Connectors > MOD Input > DATA OFF MOD", Ask = "00 84",
                Values = new[] { "MIC", "USB", "ACC", "MIC,USB", "MIC,ACC", "LAN" }, Good = new[] { 1, 3 },
                SetTo = "MIC,USB (or USB)", UsbOnly = 1 } } },
            new TxAudioRadio { Key = "IC7300", Name = "IC-7300", Icom = true,
                Note = "On the IC-7300 the microphone does not work in SSB while this is USB.",
                Items = new[] { new TxAudioItem {
                Path = "MENU > SET > Connectors > DATA OFF MOD", Ask = "00 66",
                Values = new[] { "MIC", "ACC", "MIC,ACC", "USB", "MIC,USB" }, Good = new[] { 3, 4 }, SetTo = "USB", UsbOnly = 3 } } },
            new TxAudioRadio { Key = "IC7610", Name = "IC-7610", Icom = true, Tested = true /* his, 2026-11-27 */, Items = new[] { new TxAudioItem {
                Path = "MENU > SET > Connectors > MOD Input > DATA OFF MOD", Ask = "00 91",
                Values = IcomModInputs, Good = new[] { 3, 4 }, SetTo = "MIC,USB (or USB)", UsbOnly = 3 } } },
            new TxAudioRadio { Key = "IC9700", Name = "IC-9700", Icom = true, Items = new[] { new TxAudioItem {
                Path = "MENU > SET > Connectors > MOD Input > DATA OFF MOD", Ask = "01 15",
                Values = IcomModInputs, Good = new[] { 3, 4 }, SetTo = "MIC,USB (or USB)", UsbOnly = 3 } } },
            new TxAudioRadio { Key = "FTDX101", Name = "FTDX101", Icom = false,
                Note = "While SSB MOD SOURCE is REAR, the microphone does not work in SSB.",
                Items = new[] {
                new TxAudioItem { Path = "MENU > RADIO SETTING > MODE SSB > SSB MOD SOURCE", Ask = "EX010111;",
                                  Values = new[] { "MIC", "REAR" }, Good = new[] { 1 }, SetTo = "REAR", UsbOnly = 1 },
                new TxAudioItem { Path = "MENU > RADIO SETTING > MODE SSB > REAR SELECT", Ask = "EX010112;",
                                  Values = new[] { "DATA", "USB" }, Good = new[] { 1 }, SetTo = "USB", UsbOnly = 1 } } },
            new TxAudioRadio { Key = "FTDX10", Name = "FTDX10", Icom = false,
                Note = "While SSB MOD SOURCE is REAR, the microphone does not work in SSB.",
                Items = new[] {
                new TxAudioItem { Path = "MENU > RADIO SETTING > MODE SSB > SSB MOD SOURCE", Ask = "EX010113;",
                                  Values = new[] { "MIC", "REAR" }, Good = new[] { 1 }, SetTo = "REAR", UsbOnly = 1 },
                new TxAudioItem { Path = "MENU > RADIO SETTING > MODE SSB > REAR SELECT", Ask = "EX010114;",
                                  Values = new[] { "DATA", "USB" }, Good = new[] { 1 }, SetTo = "USB", UsbOnly = 1 } } },
            new TxAudioRadio { Key = "FT891", Name = "FT-891", Icom = false, AnyCard = true, SsbOnly = true,
                Note = "While SSB MIC SELECT is REAR, the microphone does not work in SSB.",
                Items = new[] {
                new TxAudioItem { Path = "MENU 11-05 SSB MIC SELECT", Ask = "EX1105;",
                                  Values = new[] { "MIC", "REAR" }, Good = new[] { 1 }, SetTo = "REAR", UsbOnly = 1 } } },
            new TxAudioRadio { Key = "FT991A", Name = "FT-991A", Icom = false,
                Note = "While SSB MIC SELECT is REAR, the microphone does not work in SSB.",
                Items = new[] {
                new TxAudioItem { Path = "MENU 106 SSB MIC SELECT", Ask = "EX106;",
                                  Values = new[] { "MIC", "REAR" }, Good = new[] { 1 }, SetTo = "REAR", UsbOnly = 1 },
                new TxAudioItem { Path = "MENU 109 SSB PORT SELECT", Ask = "EX109;",
                                  Values = new[] { "DATA", "USB" }, Good = new[] { 1 }, SetTo = "USB", UsbOnly = 1 } } },
        };

        bool _txAudioChecking;

        // One at a time: setting the radio for a message and putting it back never run together, so a
        // quick second press can never take the USB value HolyLogger set as "the old value".
        readonly System.Threading.SemaphoreSlim _txAudioGate = new System.Threading.SemaphoreSlim(1, 1);

        // From the 5-second timer: the radio went away, so the next press asks again; the radio is here,
        // so anything left to put back from a lost link or a crash is put back now.
        void ForgetRadioTxAudioWhenOffline()
        {
            try
            {
                if (!IsCatLive()) return;
                if (AudioMessages.Settings.PendingRadioRestore != null && _pcMsgNumber == 0 && !_txAudioChecking
                    && _txAudioGate.CurrentCount > 0)
                    PutBackLeftoverRadioInput();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The Kenwood ID each OmniRig radio answered, asked once per radio name.
        readonly System.Collections.Generic.Dictionary<string, int> _kenwoodIds =
            new System.Collections.Generic.Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        TxAudioRadio TxAudioRadioFor(string rigType)
        {
            string key = RadioName.VoiceModelKey(rigType);
            int id;
            _kenwoodIds.TryGetValue(rigType ?? string.Empty, out id);
            foreach (var r in TxAudioRadios)
            {
                if (!key.StartsWith(r.Key, StringComparison.Ordinal)) continue;
                if (r.KenwoodId == 0 || r.KenwoodId == id) return r;
            }
            return null;
        }

        // A Kenwood (OmniRig's name starts TS) is asked its ID; once, so later presses do not wait.
        async System.Threading.Tasks.Task<TxAudioRadio> FindTxAudioRadio(string rigType)
        {
            if (RadioName.VoiceModelKey(rigType).StartsWith("TS", StringComparison.Ordinal) && !_kenwoodIds.ContainsKey(rigType))
            {
                int id = await AskRig(Rig, "ID;", 0, ";", RadioAnswers.AsciiNumberAfter("ID"));
                Log.Warn(VoiceMsgTag + "radio input: " + rigType + " answered ID " + (id < 0 ? "(no answer)" : id.ToString("000")));
                if (id < 0) return null;          // asked again on the next press
                _kenwoodIds[rigType] = id;
            }
            return TxAudioRadioFor(rigType);
        }

        // Set by SetRadioInputForPcSound when this message must be keyed the radio's own way (TS-590: TX1;).
        string _txKeyCommand;

        async System.Threading.Tasks.Task<int> ReadTxAudioItem(TxAudioRadio radio, TxAudioItem item, string address, bool? echo)
        {
            if (!radio.Icom) return await AskRig(Rig, item.Ask, 0, ";", RadioAnswers.AsciiNumberAfter(item.Ask.TrimEnd(';')));

            // ICOM'S DATA IS BCD: the value 10 (IC-7851 "MIC/USB") comes as the byte 0x10, not 0x0A - and is
            // written the same way ("10" in the command is the byte 0x10). Decoded here, so the number is the
            // one in the maker's table on the way in as on the way out.
            string cmd = radio.IcomCmd + " " + item.Ask;
            int asked = cmd.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length + 5;   // FE FE to E0 cmd FD
            int b = await AskRig(Rig, "FE FE " + address + " E0 " + cmd + " FD", (echo == false ? 0 : asked) + asked + 1, string.Empty, RadioAnswers.IcomValueAfter(cmd));
            return b < 0 ? b : (b >> 4) * 10 + (b & 0x0F);
        }

        // The set command is the read command with the value added - the makers' own documents:
        // Icom 1A 05 <item> <value> (each radio's CI-V guide), Yaesu EX<item><value>; with one digit for
        // these items (FTDX101 / FTDX10 CAT Reference "EX P1 P2 P3 P4;", FT-991A "EX P1 P2;").
        // True only when the radio reads back the value that was sent.
        async System.Threading.Tasks.Task<bool> WriteTxAudioItem(TxAudioRadio radio, TxAudioItem item, string address, bool? echo, int value)
        {
            string cmd = radio.Icom
                ? "FE FE " + address + " E0 " + radio.IcomCmd + " " + item.Ask + " " + value.ToString("00") + " FD"
                : item.Ask.TrimEnd(';') + value.ToString(new string('0', Math.Max(1, item.Digits))) + ";";
            if (!SendToRig(Rig, cmd, 0)) return false;
            int now = await ReadTxAudioItem(radio, item, address, echo);
            return now == value;
        }

        static string TxAudioValueName(TxAudioItem item, int v)
        {
            if (item.Describe != null) return v < 0 ? "(" + v + ")" : item.Describe(v);
            return item.Values != null && v >= 0 && v < item.Values.Length ? item.Values[v] : "(" + v + ")";
        }

        // Asked by a Msg press (and Play) before the transmitter goes on. False only when the radio did
        // not take the change or did not answer - then he has been told, and nothing is sent. Anything else (no CAT, a radio
        // not in the list, another sound card) lets the press send as before.
        async System.Threading.Tasks.Task<bool> SetRadioInputForPcSound()
        {
            if (_txAudioChecking) return false;
            _txAudioChecking = true;
            _txKeyCommand = null;
            bool gated = false;
            try
            {
                if (!IsCatLive()) return true;
                string rigType = NormalizeRigType(Rig.RigType);
                // READ ON EVERY PRESS: the old value is always the radio's own for THIS message.

                var radio = await FindTxAudioRadio(rigType);
                if (radio == null)
                {
                    Log.Warn(VoiceMsgTag + "radio input: " + rigType + " is not in the list of radios HolyLogger knows how to set");
                    return true;
                }

                if (radio.SsbOnly && !IsVoiceMessageModeActive())
                {
                    Log.Warn(VoiceMsgTag + "radio input: not touched - the " + radio.Name + " is not in SSB");
                    return true;
                }

                string card = AudioMessages.Settings.RadioDevice ?? string.Empty;
                if (!radio.AnyCard && card.IndexOf("USB Audio CODEC", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    Log.Warn(VoiceMsgTag + "radio input: not touched - the card to the radio (" + (card.Length == 0 ? "none" : card)
                             + ") is not the radio's own USB sound");
                    return true;
                }

                string address = radio.Icom ? CwRadio.GetIcomCivAddress(rigType) : null;
                if (radio.Icom && address == null)
                {
                    Log.Warn(VoiceMsgTag + "radio input: no CI-V address for " + rigType);
                    return true;
                }
                bool? echo = radio.Icom ? IcomEchoesCommands(rigType) : null;

                await _txAudioGate.WaitAsync();
                gated = true;

                // A record still waiting to be put back (the last message ended a moment ago) holds the
                // TRUE old values - the radio reads USB now only because HolyLogger set it.
                var cfg = AudioMessages.Settings;
                var record = cfg.PendingRadioRestore;
                if (record != null && !string.Equals(record.Radio, rigType, StringComparison.OrdinalIgnoreCase)) record = null;
                if (record == null) record = new AudioMessages.RadioInputRestore { Radio = rigType };

                foreach (var item in radio.Items)
                {
                    int v = await ReadTxAudioItem(radio, item, address, echo);
                    Log.Warn(VoiceMsgTag + "radio input: " + radio.Name + " " + item.Path + " = " + (v < 0 ? "(no answer)" : TxAudioValueName(item, v)));
                    if (v < 0)
                    {
                        // NO ANSWER: the radio could not be set to USB, so he is told and nothing is sent
                        // (his rule, 2026-12-16: "if the radio does not report back that it changed its
                        // setting for USB, a message will pop up"). Was: sent anyway, without a word.
                        _txAudioGate.Release();
                        gated = false;
                        await PutBackRadioInput(false);
                        HolyMessageBox.ShowWarning("Your " + radio.Name + " did not answer, so HolyLogger could not set:\n" + item.Path
                            + "\n    to: " + TxAudioValueName(item, item.UsbOnly) + "\n\nNothing was sent.", "Voice Message", this, fitLongestLine: true);
                        return false;
                    }
                    if (v == item.UsbOnly) continue;      // already USB alone

                    // Written down BEFORE the radio is changed (see PendingRadioRestore).
                    if (!record.Asks.Contains(item.Ask)) { record.Asks.Add(item.Ask); record.Values.Add(v); }
                    cfg.PendingRadioRestore = record;
                    AudioMessages.SaveSettings();

                    bool ok = await WriteTxAudioItem(radio, item, address, echo, item.UsbOnly);
                    Log.Warn(VoiceMsgTag + "radio input: " + item.Path + " set to " + TxAudioValueName(item, item.UsbOnly)
                             + " for the message - " + (ok ? "the radio took it" : "THE RADIO DID NOT TAKE IT"));
                    if (!ok)
                    {
                        _txAudioGate.Release();
                        gated = false;
                        await PutBackRadioInput(false);
                        HolyMessageBox.ShowWarning("Your " + radio.Name + " did not take this change:\n" + item.Path
                            + "\n    set it to: " + item.SetTo + "\n\nNothing was sent.", "Voice Message", this, fitLongestLine: true);
                        return false;
                    }
                }

                if (record.Asks.Count == 0 && cfg.PendingRadioRestore != null) { cfg.PendingRadioRestore = null; AudioMessages.SaveSettings(); }

                // KEYED THE RADIO'S OWN WAY where its plain transmit would still take the microphone (TS-590).
                _txKeyCommand = radio.KeyCommand;
                return true;
            }
            catch (Exception ex) { Log.Swallow(ex); return true; }
            finally
            {
                if (gated) _txAudioGate.Release();
                _txAudioChecking = false;
            }
        }

        // When a message ends. A moment first, so the transmitter is back on receive before the menu
        // is touched.
        async void PutBackRadioInputAfterMessage()
        {
            try
            {
                await System.Threading.Tasks.Task.Delay(300);
                await PutBackRadioInput(false);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        async void PutBackLeftoverRadioInput()
        {
            try { await PutBackRadioInput(true); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Puts back what SetRadioInputForPcSound changed. leftover: from a lost link or a crash - then
        // only an item that still reads USB alone is put back (one he changed by hand in between is his).
        async System.Threading.Tasks.Task PutBackRadioInput(bool leftover)
        {
            await _txAudioGate.WaitAsync();
            try
            {
                if (_pcMsgNumber != 0) return;           // another message is going out: its end puts it back
                var cfg = AudioMessages.Settings;
                var record = cfg.PendingRadioRestore;
                if (record == null) return;
                if (!IsCatLive()) return;                // kept, and put back when the radio answers again
                string rigType = NormalizeRigType(Rig.RigType);
                if (!string.Equals(record.Radio, rigType, StringComparison.OrdinalIgnoreCase)) return;   // that radio's, for later

                var radio = TxAudioRadioFor(rigType);
                string address = radio != null && radio.Icom ? CwRadio.GetIcomCivAddress(rigType) : null;
                if (radio == null || (radio.Icom && address == null)) { cfg.PendingRadioRestore = null; AudioMessages.SaveSettings(); return; }
                bool? echo = radio.Icom ? IcomEchoesCommands(rigType) : null;

                var failed = new System.Collections.Generic.List<string>();
                for (int i = 0; i < record.Asks.Count && i < record.Values.Count; i++)
                {
                    TxAudioItem item = null;
                    foreach (var it in radio.Items) if (it.Ask == record.Asks[i]) item = it;
                    if (item == null) continue;
                    int old = record.Values[i];

                    if (leftover)
                    {
                        int now = await ReadTxAudioItem(radio, item, address, echo);
                        if (now < 0) return;             // no answer: keep the record, try again later
                        if (now != item.UsbOnly)
                        {
                            Log.Warn(VoiceMsgTag + "radio input: " + item.Path + " left as it is (" + TxAudioValueName(item, now) + ") - changed since");
                            continue;
                        }
                    }

                    bool ok = await WriteTxAudioItem(radio, item, address, echo, old)
                           || await WriteTxAudioItem(radio, item, address, echo, old);    // once more
                    Log.Warn(VoiceMsgTag + "radio input: " + item.Path + " put back to " + TxAudioValueName(item, old)
                             + (ok ? "" : " - THE RADIO DID NOT TAKE IT"));
                    if (!ok) failed.Add(item.Path + "\n    set it back to: " + TxAudioValueName(item, old));
                }

                cfg.PendingRadioRestore = null;
                AudioMessages.SaveSettings();

                if (failed.Count > 0)
                    HolyMessageBox.ShowWarning("HolyLogger could not put this back on your " + radio.Name + " after the message:\n"
                        + string.Join("\n", failed) + "\n\nUntil it is set back, your microphone may not work in SSB.",
                        "Voice Message", this, fitLongestLine: true);
            }
            finally { _txAudioGate.Release(); }
        }

        // HolyLogger is closing: no time to wait for answers, so the old values are only sent. The record
        // is kept - at the next start the leftover check reads each item and puts back any still on USB.
        void PutBackRadioInputNow()
        {
            try
            {
                var record = AudioMessages.Settings.PendingRadioRestore;
                if (record == null || !IsCatLive()) return;
                string rigType = NormalizeRigType(Rig.RigType);
                if (!string.Equals(record.Radio, rigType, StringComparison.OrdinalIgnoreCase)) return;
                var radio = TxAudioRadioFor(rigType);
                string address = radio != null && radio.Icom ? CwRadio.GetIcomCivAddress(rigType) : null;
                if (radio == null || (radio.Icom && address == null)) return;
                for (int i = 0; i < record.Asks.Count && i < record.Values.Count; i++)
                {
                    foreach (var item in radio.Items)
                        if (item.Ask == record.Asks[i])
                            SendToRig(Rig, radio.Icom
                                ? "FE FE " + address + " E0 " + radio.IcomCmd + " " + item.Ask + " " + record.Values[i].ToString("00") + " FD"
                                : item.Ask.TrimEnd(';') + record.Values[i].ToString(new string('0', Math.Max(1, item.Digits))) + ";", 0);
                }
                Log.Warn(VoiceMsgTag + "radio input: closing - the old values sent back to the radio");
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }
    }
}
