using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Win32;
using System.Collections.Specialized;
using System.Threading;
using System.Net;
using System.Xml.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using DXCCManager;
using HolyParser;
using System.Diagnostics;
using System.Net.Cache;
using System.Globalization;
using Blue.Windows;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Windows.Documents;
using System.Net.NetworkInformation;
using System.Windows.Media;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Windows.Controls.Primitives;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using System.Data.SQLite;

namespace HolyLogger
{
    // Which radios can play a recorded voice message by a CAT command, and the commands for it. Nothing
    // here touches the window or the radio.
    internal static class VoiceRadio
    {
        // ── THE RADIOS THAT CAN PLAY A RECORDED VOICE MESSAGE BY CAT ────────────────────────────
        //
        // The four Msg buttons record nothing and send no audio. They tell the radio to play back a
        // message its owner recorded into the radio itself, which is why each one is a single short
        // command - and why it can only work on a radio whose maker provided such a command.
        //
        // EVERY LINE HERE WAS READ OUT OF THE MAKER'S OWN DOCUMENT. Not from a forum, not from
        // another logger's source, and not from memory:
        //
        //   Icom      IC-7300 Full Manual (p. 19-8) and the CI-V Reference Guides for the IC-705,
        //             IC-7300MK2, IC-9700 and IC-7760:
        //             "28 00 - Transmits the Voice TX memory content (01=T1 to 08=T8,
        //             0x00=Cancel TX)".
        //   Yaesu     CAT Operation Reference Manuals for the FTDX10, FTDX101MP/D, FT-891, FT-991,
        //             FT-991A, FT-710 and FTDX3000, which all carry the same command:
        //             "PB PLAY BACK - 0: DVS (Playback Stop), 1 to 5: DVS CH 1 to 5 Playback Start".
        //   Kenwood   PC Control Command Reference Guides for the TS-480 and TS-590S/SG:
        //             "PB - sets and reads the voice and CW message playback status", where 0 stops
        //             and 1 upwards plays a channel. Four channels on a TS-590, three on a TS-480.
        //   Elecraft  K4 Programmer's Reference rev. D5: "PB (DVR Message Playback) - PBn; where n
        //             is message number 1 to 8. PB0; will cancel any dvr action".
        //             K3S/K3/KX3/KX2 Programmer's Reference rev. G5, Table 7: the K3 has no message
        //             command at all. Its messages are played by pressing its own M1 to M4 keys,
        //             which from here means switch emulation - and there is no documented way to
        //             stop one once it is playing.
        //
        // WHY NOT EVERY RADIO OF A MAKE. The command belongs to the radio, not to the maker. An
        // IC-7100 records voice messages and plays them from its own keys, but its CI-V guide has
        // no command 28 and never did - so an IC-7100 is not on this list, and its owner is told so
        // rather than being left pressing a button that does nothing. Same for the older Icoms.
        //
        // WHAT THIS REPLACED. Nine lines typed in by hand with no document behind any of them. The
        // K3's five commands were five unrelated front-panel switches - VFO A/B, REV, A>B, PRE and
        // AGC - so pressing Msg1 on a K3 swapped his VFOs and stopping a message changed his AGC.
        // Three of the nine keys ("K3", "FTDX3000", "FT-891 - DATA") are not names OmniRig ever
        // reports, so those rows could never match a radio at all. Kenwood was missing entirely.

        // The Icom models whose own CI-V guide carries command 28. Compared against the name with
        // its punctuation taken out (see VoiceModelKey), and by the START of that name, because
        // OmniRig lists one radio several times - "IC-7610", "IC-7610-DATA", "IC-7610-DATA-FIL1"
        // are one transceiver, and "IC-7300MK2" is a radio in its own right that begins the same
        // way as the IC-7300 and carries the same command.
        internal static readonly string[] IcomVoiceModels = { "IC705", "IC7300", "IC7610", "IC9700", "IC7760" };

        // The Yaesu models whose CAT manual carries the PB command. Matched the same way, which is
        // what lets "FT-891 - WA2FZW", "FTdx3000" and "FTDX-3000-DATA" - all names in OmniRig's own
        // rig list - reach the radio they name.
        internal static readonly string[] YaesuVoiceModels = { "FT710", "FT891", "FT991", "FTDX10", "FTDX3000" };

        internal static RadioVoiceCommandProfile VoiceProfileFor(string rigType)
        {
            string key = RadioName.VoiceModelKey(rigType);
            if (key.Length == 0) return null;

            // ICOM. One command for every model that has it, and only the address changes. The
            // address is asked of OmniRig's own rig file rather than kept in a table here, so it is
            // the same number OmniRig is obeying - including on a radio whose owner changed it in
            // the Set mode to run two Icoms at once.
            if (IcomVoiceModels.Any(m => key.StartsWith(m, StringComparison.Ordinal)))
            {
                string address = CwRadio.GetIcomCivAddress(rigType);
                if (address == null) return null;

                string head = "FE FE " + address + " E0 28 00 ";
                return new RadioVoiceCommandProfile(head + "01 FD", head + "02 FD", head + "03 FD",
                                                    head + "04 FD", head + "00 FD");
            }

            if (YaesuVoiceModels.Any(m => key.StartsWith(m, StringComparison.Ordinal)))
                return new RadioVoiceCommandProfile("PB01;", "PB02;", "PB03;", "PB04;", "PB00;");

            // KENWOOD. Four messages on a TS-590 and three on a TS-480, so on a TS-480 the fourth
            // button has nothing to play and is left empty - which it says for itself when pressed,
            // instead of sending the radio a channel it does not have.
            if (key.StartsWith("TS590", StringComparison.Ordinal))
                return new RadioVoiceCommandProfile("PB1;", "PB2;", "PB3;", "PB4;", "PB0;");
            if (key.StartsWith("TS480", StringComparison.Ordinal))
                return new RadioVoiceCommandProfile("PB1;", "PB2;", "PB3;", null, "PB0;");

            // ELECRAFT. K3 before K4 would match neither, so both are asked by name. The K3 line is
            // switch emulation - Table 7 of the Programmer's Reference - and carries no stop.
            if (key.StartsWith("K4", StringComparison.Ordinal))
                return new RadioVoiceCommandProfile("PB1;", "PB2;", "PB3;", "PB4;", "PB0;");
            if (key.StartsWith("K3", StringComparison.Ordinal))
                return new RadioVoiceCommandProfile("SWT21;", "SWT31;", "SWT35;", "SWT39;", null);

            return null;
        }

        internal sealed class RadioVoiceCommandProfile
        {
            public RadioVoiceCommandProfile(string message1, string message2, string message3, string message4, string stop)
            {
                MessageCommands = new[] { message1, message2, message3, message4 };
                StopCommand = stop;
            }

            public string[] MessageCommands { get; }

            public string StopCommand { get; }
        }
    }
}
