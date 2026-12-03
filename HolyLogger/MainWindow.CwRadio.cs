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
    // What each radio can do for CW and the CAT commands for it: sending text, speed, break-in, Icom
    // addresses.
    public partial class MainWindow
    {
        // ONE CHUNK OF TYPING, not a whole message: no truncation to a message length and - for the KY
        // radios - NO PADDING. The canned-message command pads the text out to 28 characters because
        // it is sent once and the trailing spaces cost nothing. Here a chunk follows another chunk,
        // and padding would put twenty spaces of silence in the middle of a word.
        //
        // The Icom form: command 17 and the text as ASCII bytes, NOTHING BETWEEN (Icom's CI-V references for
        // the IC-7300MK2 and IC-7610: "Command: 17", then the characters). There was a 00 byte there until
        // 2026-12-01, which is no CW character; a friend's IC-7300 lost the first letter. The KY form is the same command the canned messages use, minus the
        // padding; it has not been tried against a Yaesu, Kenwood or Elecraft here.
        private static string BuildCwChunkCommand(string rigType, string text)
        {
            if (string.IsNullOrEmpty(text)) return null;

            string safe = new string(text.ToUpper().Where(c => c >= ' ' && c <= 'Z').ToArray());
            if (safe.Length == 0) return null;

            string icomAddress = GetIcomCivAddress(rigType);
            if (icomAddress != null)
            {
                string textHex = string.Join(" ", safe.Select(c => ((byte)c).ToString("X2")));
                return "FE FE " + icomAddress + " E0 17 " + textHex + " FD";
            }

            if (KeyedByKyCommand(rigType)) return "KY " + safe + ";";

            return null;
        }

        // ── THE RADIOS KEYED BY THE "KY" COMMAND ────────────────────────────────────────────────
        //
        // KY carries the text itself on a Kenwood and on an Elecraft, and their manuals agree on the
        // shape of it - the letters KY, one space, the text, a semicolon:
        //
        //   Kenwood TS-590S/SG PC Control Command Reference
        //     "KY - Converts the entered characters into morse code while keying."
        //     KY + P1 (always a space) + up to 24 characters.
        //
        //   Elecraft K3S/K3/KX3/KX2 Programmer's Reference, Rev. G5
        //     "SET format: KY*[text]; where * is normally a BLANK and [text] is 0 to 24 characters."
        //
        // YAESU IS NOT ON THIS LIST, AND NEVER SHOULD HAVE BEEN. Yaesu spells a different command with
        // the same two letters. From their own CAT manuals - FT-991, FT-991A, FT-891, and FTDX101 with
        // a second parameter:
        //
        //     KY  CW KEYING
        //     Set  K Y P1 ;    P1  1..5: Keyer Memory Playback   6..A: Message Keyer Playback
        //
        // It plays back a message ALREADY STORED IN THE RADIO, and takes one digit. It has no way to
        // accept typed text at all. So this program was sending "KY HELLO ;" to a radio waiting for a
        // single digit, and no Yaesu has ever keyed a word of it - the operator saw a keyer that
        // appeared to work and a radio that stayed silent, with nothing said.
        //
        // Refusing them is the honest answer: the message now tells a Yaesu owner to use the radio's
        // own memory keyer, which is the only thing that CAN send CW on his radio.
        //
        // ELECRAFT, meanwhile, was never matched: the test was StartsWith("K3") and OmniRig names them
        // "Elecraft K3", "Elecraft K4", "Elecraft KX2", "Elecraft KX3". Every Elecraft was turned away,
        // a K3 among them - the radio whose manual is quoted above.
        //
        // The K2 is left out deliberately: its KY is an extended-response variant and not something to
        // assume. Kenwood stays a prefix test, knowingly optimistic - a TS-440 is old enough not to
        // have KY, will be sent it, and will quietly ignore it.
        private static bool KeyedByKyCommand(string rigType)
        {
            string name = (rigType ?? string.Empty).Trim();
            if (name.Length == 0) return false;

            if (name.StartsWith("TS", StringComparison.OrdinalIgnoreCase)) return true;    // Kenwood

            // Elecraft, under either spelling: OmniRig's "Elecraft K3", or a bare model name from some
            // other version of its rig list.
            string model = name.StartsWith("Elecraft", StringComparison.OrdinalIgnoreCase)
                         ? name.Substring("Elecraft".Length).Trim()
                         : name;

            foreach (string keyed in new[] { "K3", "K4", "KX2", "KX3" })
                if (model.StartsWith(keyed, StringComparison.OrdinalIgnoreCase)) return true;

            return false;
        }

        // Under either spelling, the same as KeyedByKyCommand reads them: OmniRig's "Elecraft K4"
        // or a bare "K4".
        private static bool IsElecraftK4(string rigType)
        {
            string name = (rigType ?? string.Empty).Trim();
            string model = name.StartsWith("Elecraft", StringComparison.OrdinalIgnoreCase)
                         ? name.Substring("Elecraft".Length).Trim()
                         : name;

            return model.StartsWith("K4", StringComparison.OrdinalIgnoreCase);
        }

        // ── WHICH RADIOS CAN SEND CW FROM HERE, IN WORDS ────────────────────────────────────────
        //
        // The operator finds out today by pressing a key and being refused. This is the same knowledge
        // written down, for the panel behind the keyer's gear button - and it answers the only question
        // he actually has, which is whether HIS radio can do it.
        // The name OmniRig is running under, for the line that says "Your radio: ...". Empty when
        // there is no radio, which the page reads as "nothing to say yet".
        internal string ConnectedRigName()
        {
            return Rig == null ? string.Empty : (Rig.RigType ?? string.Empty).Trim();
        }

        // The ANSWER on its own, without the radio's name in front of it: the page puts the name on a
        // line of its own and this underneath, so the eye finds the radio first and then reads why.
        internal string CwKeyingForThisRadio()
        {
            string rig = ConnectedRigName();
            if (rig.Length == 0)
                return "No radio is connected, so there is nothing to say yet.";

            if (KeyedByKyCommand(rig))
                return "Yes. HolyLogger sends the text with the KY command.";

            string address = IcomCwAddress(rig);
            if (address != null)
                return "Yes. HolyLogger sends the text with CI-V command 17, at address " + address + ".";

            // AN ICOM THAT WAS REFUSED IS OWED THE REASON. It has an address like any Icom, so the
            // line below about "no CW command for this model" would leave him wondering why the
            // radio next to his on the same list can be keyed.
            if (GetIcomCivAddress(rig) != null)
                return "No. This model's own CI-V command table has no command for keying typed "
                     + "text - Icom added that later. Use the radio's own memory keyer.";

            if (IsYaesuKeyer(rig))
                return "Yes, in two steps. Yaesu has no command that keys typed text, so HolyLogger "
                     + "writes it into CW memory " + YaesuCwMemory + " and tells the radio to play "
                     + "that memory. Keep nothing you want to save in memory " + YaesuCwMemory + ".";

            if (rig.StartsWith("FT", StringComparison.OrdinalIgnoreCase))
                return "No. Yaesu has no command that keys typed text, and this model is not one of "
                     + "the ones HolyLogger can do it on in two steps. Use the radio's own memory keyer.";

            return "No. HolyLogger has no CW command for this model. Use the radio's own memory keyer.";
        }

        // THE SAME ANSWER FOR THE VOICE BUTTONS, in his own words and about his own radio. Asked by
        // the Help page, which puts it under the radio's name.
        internal string VoiceMessageForThisRadio()
        {
            string rig = ConnectedRigName();
            if (rig.Length == 0)
                return "No radio is connected, so there is nothing to say yet.";

            RadioVoiceCommandProfile profile = VoiceProfileFor(rig);
            if (profile == null)
                return "No. This radio has no CAT command for playing a recorded voice message. "
                     + "Play your messages from the radio's own memory keys.";

            int held = profile.MessageCommands.Count(c => !string.IsNullOrWhiteSpace(c));

            // A RADIO WITH FEWER MEMORIES THAN BUTTONS. The TS-480 has three, and its owner is owed
            // that plainly rather than finding out by pressing Msg4 and being told it is empty.
            string howMany = held >= 4
                ? "All four Msg buttons play a message recorded in the radio, in SSB."
                : "Msg 1 to " + held + " play a message recorded in the radio, in SSB. This model has "
                  + "only " + held + " message memories, so the last button has nothing to play.";

            // The K3 is the one radio here whose maker documents no way to stop a message once it has
            // started, and Escape is where he will go looking.
            string stopping = string.IsNullOrWhiteSpace(profile.StopCommand)
                ? " Escape cannot stop one once it is playing - this radio's maker publishes no "
                  + "command for that. Stop it at the radio."
                : string.Empty;

            return "Yes. " + howMany + stopping;
        }

        // CAN THIS RADIO BE KEYED AT ALL, by any of the three ways? The gates in front of the keyer
        // and the canned messages ask this and nothing else - which command does the work is the
        // business of whoever builds it.
        private static bool CanKeyCw(string rigType)
        {
            return KeyedByKyCommand(rigType)
                || IcomCwAddress(rigType) != null
                || IsYaesuKeyer(rigType);
        }

        // ── THE RADIO'S KEYER SPEED ─────────────────────────────────────────────────────────────
        //
        // HolyLogger used to TIME the keying and work the speed out from that, which is an estimate of
        // a number the radio knows exactly. Every maker has a command for it - the same command reads
        // it and sets it - quoted here from their own documents:
        //
        //   Kenwood TS-590S/SG PC Control Command Reference
        //     "KS  Sets and reads the Keying speed."   K S P1 P1 P1 ;   P1 004 ~ 060
        //
        //   Yaesu CAT References (FT-991, FT-891, FTDX10, FTDX101, FT-710)
        //     "KS  KEY SPEED"                          K S P1 P1 P1 ;   P1 004 - 060 (WPM)
        //
        //   Elecraft K3S/K3/KX3/KX2 Programmer's Reference rev. G5
        //     "KS (Keyer Speed; GET/SET)  SET/RSP format: KSnnn; where nnn is 008-050 (8-50 WPM)."
        //   Elecraft K4 Programmer's Reference rev. D5
        //     "KS (Keyer Speed)  SET/RESP format: KSnnn; where nnn is the keyer speed, from 8 to 100
        //     WPM."  - the wider ceiling costs nothing here, since the wheel stops at 30 either way.
        //
        //   Icom CI-V Reference Guides (IC-705, IC-7610, IC-9700) and the IC-7300 Full Manual
        //     command 14, sub-command 0C: "Send/read keying speed (0000=6 WPM ~ 0255=48 WPM)"
        //
        // THE LIMITS ARE THE MAKERS' OWN, not one number for everybody. Asking an Elecraft for 60 WPM
        // or an Icom for 4 is asking for something its manual does not offer, and what a radio does
        // with a value outside its range is its own business - better to send the nearest it accepts.
        // Said once a session. A wheel sends one command per notch, and a box per notch would be a
        // worse fault than the one it is reporting.

        private const int WpmKenwoodLow = 4,  WpmKenwoodHigh = 60;
        private const int WpmYaesuLow   = 4,  WpmYaesuHigh   = 60;
        private const int WpmElecraftLow = 8, WpmElecraftHigh = 50;

        // THE K4 IS NOT THE K3, and its own reference says so:
        //
        //   Elecraft K4 Programmer's Reference, Rev. B12
        //     "KS (Keyer Speed)  SET/RESP format: KSnnn; where nnn is the keyer speed, from 8 to
        //      100 WPM."
        //
        // against the K3S/K3/KX3/KX2 reference, Rev. G5, which reads "nnn is 008-050 (8-50 WPM)".
        // Fifty for a K4 would have thrown away every real speed above it as a misread.
        private const int WpmElecraftK4High = 100;
        private const int WpmIcomLow    = 6,  WpmIcomHigh    = 48;

        private static bool StartsWithAny(string name, params string[] prefixes)
        {
            foreach (string prefix in prefixes)
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;

            return false;
        }

        // THE RANGE THE READOUT AND ITS WHEEL KEEP TO. From a port with a speed of our own (no CAT to
        // read the radio's), as slow and as fast as anybody sends by hand; otherwise the radio's own.
        private void KeyerSpeedRange(string rigType, out int low, out int high)
        {
            if (CwByPort && !PortFollowsRadio) { low = PortWpmWithoutCat; high = PortWpmWithoutCat; return; }
            CwSpeedRange(rigType, out low, out high);
        }

        // What this radio will accept - always the RADIO'S range, since the speed commands are built
        // from it (an Icom level is scaled over it), whichever way the CW itself goes.
        internal static void CwSpeedRange(string rigType, out int low, out int high)
        {
            string name = (rigType ?? string.Empty).Trim();

            if (IsYaesuKeyer(name))            { low = WpmYaesuLow;    high = WpmYaesuHigh;    return; }
            if (GetIcomCivAddress(name) != null) { low = WpmIcomLow;   high = WpmIcomHigh;     return; }
            if (name.StartsWith("TS", StringComparison.OrdinalIgnoreCase))
            {
                // THE TS-480 AND THE TS-2000 START AT 10, their brothers at 4. Their own documents
                // say so:
                //
                //   PC Control Command Reference for the TS-480HX/SAT
                //     "KS  Sets and reads the CW electric keyer's keying speed."  010 (min.) ~ 060 (max.)
                //
                //   TS-2000 Instruction Manual, B62-1221-50, PC Control Command Tables
                //     "KS  Sets and reads the keying speed of the electric keyer."  010 (min.) ~ 060 (max.)
                //
                // against the TS-590S/SG, TS-890S and TS-990S, which all say 004 ~ 060. One number for
                // "Kenwood" would have named a speed two of them do not offer.
                low = StartsWithAny(name, "TS-480", "TS480", "TS-2000", "TS2000")
                    ? 10 : WpmKenwoodLow;
                high = WpmKenwoodHigh;
                return;
            }
            if (KeyedByKyCommand(name))
            {
                low = WpmElecraftLow;
                high = IsElecraftK4(name) ? WpmElecraftK4High : WpmElecraftHigh;
                return;
            }

            low = 0; high = 0;   // not a radio this program can key
        }

        // -- ASKING THE RADIO WHAT SPEED IT IS REALLY AT ----------------------------------------
        //
        // THE SPEED HAS TWO CONTROLS - the keyer's wheel and the radio's own knob - and the last one
        // to speak wins. Until now only the program ever spoke, so a knob turned after the command had
        // gone left the readout saying 22 while the radio keyed at 10, and nothing on the screen
        // admitted it. The operator had no way of knowing which of the two numbers was true.
        //
        // THE SAME COMMAND THAT SETS IT READS IT. Icom's 14 0C is "send/READ keying speed" in every
        // guide quoted above, and KS with nothing after it is the read form on Kenwood, Yaesu and
        // Elecraft. OmniRig hands the answer back on its CustomReply event - it HAS one, contrary to
        // what the CW keyer file used to say - so the readout can follow the knob instead of
        // contradicting it. Tried against a live IC-7610 before it was written: the knob was on 10 and
        // the radio answered level 23, which is 9.8 WPM.
        private static string BuildCwSpeedReadCommand(string rigType, out int replyLength, out string replyEnd)
        {
            replyLength = 0;
            replyEnd = string.Empty;

            int low, high;
            CwSpeedRange(rigType, out low, out high);
            if (high == 0) return null;

            string icom = GetIcomCivAddress(rigType);
            if (icom != null)
            {
                // SIXTEEN BYTES, because the radio says it twice: CI-V echoes the seven we sent and
                // then answers with nine of its own. That is not a guess - OmniRig's own IC-7610 file
                // reads the CW pitch with 14 09, the same shape of command, and asks for 16.
                replyLength = 16;
                return "FE FE " + icom + " E0 14 0C FD";
            }

            // The set command is KSnnn; - the same word with no number after it is the question.
            replyEnd = ";";
            return "KS;";
        }

        // Asked while the CW keyer is open, and only while nothing is being sent: a question put on the
        // wire in the middle of a message competes with the text going out on it.
        private void AskRadioCwSpeed()
        {
            // The BK-IN button is read on the same beat, whichever way the CW goes.
            try { AskRadioBreakIn(); } catch (Exception swallowed) { Log.Swallow(swallowed); }

            // From a port the readout is the fixed 20 - unless the port follows the radio's knob
            // (PortFollowsRadio), and then the radio is asked exactly as for CAT keying.
            if (CwByPort && !PortFollowsRadio) { ShowCwPortSpeed(); return; }

            if (!IsCatLive()) return;

            int replyLength;
            string replyEnd;
            string command = BuildCwSpeedReadCommand(NormalizeRigType(Rig != null ? Rig.RigType : null),
                                                     out replyLength, out replyEnd);
            if (command == null) return;

            TrySendOmniRigCustomCommand(command, replyLength, replyEnd);
        }

        // -- IS BREAK-IN ON? (ICOM) ---------------------------------------------------------------
        //
        // WITH BK-IN OFF AN ICOM KEYS NOTHING. CW sent by CAT only goes on the air "when the
        // transceiver is transmitting or the Break-in function is ON in the CW mode" (IC-7300MK2 CI-V
        // Reference Guide, command 17). Otherwise the operator hears the sidetone and believes it went
        // out - found on an IC-7300MK2, where the Msg buttons "sent" and the radio never transmitted.
        //
        // 16 47 reads it: 00 = OFF, 01 = semi, 02 = full (same guide). Asked once at the start of each
        // burst of sending, not per keyer chunk, so the question never sits between two chunks of a
        // message. An Icom that does not know 16 47 answers NG (FA) or nothing, and gets no warning.
        //
        // ONLY ICOM SO FAR. Kenwood, Yaesu and Elecraft are still to be checked against their manuals.
        private DateTime lastCwSendUtc = DateTime.MinValue;
        private DateTime breakInWarnedUtc = DateTime.MinValue;

        private void AskIcomBreakInBeforeCw(string rigType)
        {
            DateTime now = DateTime.UtcNow;
            bool newBurst = now - lastCwSendUtc > TimeSpan.FromSeconds(5);
            lastCwSendUtc = now;
            if (!newBurst) return;

            string icom = GetIcomCivAddress(rigType);
            if (icom == null) return;

            // Seven bytes echoed, then the eight-byte answer FE FE E0 <rig> 16 47 dd FD.
            string ask = "FE FE " + icom + " E0 16 47 FD";
            bool sent = TrySendOmniRigCustomCommand(ask, 15, string.Empty);
            breakInAskedUtc = now;
            Log.Warn("BKIN asked " + rigType + ": " + ask + (sent ? "" : " (SEND FAILED)"));
        }

        // Replies arriving this soon after the question are written to the log, raw, so a radio that
        // answers in a shape not expected here can be seen rather than guessed at.
        private DateTime breakInAskedUtc = DateTime.MinValue;

        // -- THE BK-IN BUTTON (his request, 2026-11-27) -------------------------------------------
        //
        // The radio's break-in, read once a second with the keyer's speed and shown on a button beside
        // it in the CW Keyer window and on the lite keyer; a press moves the radio to its next setting.
        // ONLY THE RADIOS WHOSE MAKER DOCUMENTS IT, each read in the maker's own CAT reference:
        //   Icom IC-7300(MK2), IC-7610, IC-9700 - 16 47, 00 off / 01 semi / 02 full (CI-V guides).
        //   Kenwood TS-990S - BI, 0 off / 1 semi / 2 full;  TS-890S - BI, 0 off / 1 on;
        //   TS-590S/SG - VX, which in CW mode is break-in, 0 off / 1 on. (Kenwood: CW mode only.)
        //   Yaesu FT-891, FT-991A, FTDX10, FTDX101 - BI, 0 off / 1 on.
        // Any other radio: no button. Not in CW, CAT down, or no answer for 4 s: no button.
        private int _breakInState = BreakInButton.Unknown;
        private DateTime _breakInSeenUtc = DateTime.MinValue;

        private static string BreakInFamily(string rigType)
        {
            string n = System.Text.RegularExpressions.Regex.Replace(rigType ?? string.Empty, "[^A-Za-z0-9]", string.Empty).ToUpperInvariant();
            if (GetIcomCivAddress(rigType) != null && (n.Contains("7300") || n.Contains("7610") || n.Contains("9700"))) return "ICOM";
            if (n.StartsWith("TS990")) return "TS990";
            if (n.StartsWith("TS890")) return "TS890";
            if (n.StartsWith("TS590")) return "TS590";
            if (n.StartsWith("FT891") || n.StartsWith("FT991") || n.StartsWith("FTDX10")) return "YAESU";
            return null;
        }

        // The state a reply carries, or Unknown when it is not a break-in answer for this radio.
        private int BreakInFromReply(object reply)
        {
            byte[] b = ReplyBytes(reply);
            if (b == null) return BreakInButton.Unknown;

            string rigType = Rig != null ? Rig.RigType : null;

            // ANY Icom's answer is read: the ask before a send has always gone to every Icom. The button
            // itself is only for the documented ones (see where this is called).
            if (GetIcomCivAddress(rigType) != null)
            {
                // FE FE E0 <rig> 16 47 dd FD - addressed to us (E0), which tells the answer from the echo.
                for (int i = 0; i + 7 < b.Length; i++)
                {
                    if (b[i] != 0xFE || b[i + 1] != 0xFE || b[i + 2] != 0xE0) continue;
                    if (b[i + 4] != 0x16 || b[i + 5] != 0x47 || b[i + 7] != 0xFD) continue;
                    int d = b[i + 6];
                    return d == 0 ? BreakInButton.Off : d == 1 ? BreakInButton.Semi : d == 2 ? BreakInButton.Full : BreakInButton.Unknown;
                }
                return BreakInButton.Unknown;
            }

            string family = BreakInFamily(rigType);
            if (family == null) return BreakInButton.Unknown;

            string s = System.Text.Encoding.ASCII.GetString(b);
            var m = System.Text.RegularExpressions.Regex.Match(s, family == "TS590" ? @"VX(\d);" : @"BI(\d);");
            if (!m.Success) return BreakInButton.Unknown;
            int v = m.Groups[1].Value[0] - '0';
            if (family == "TS990") return v == 0 ? BreakInButton.Off : v == 1 ? BreakInButton.Semi : v == 2 ? BreakInButton.Full : BreakInButton.Unknown;
            return v == 0 ? BreakInButton.Off : v == 1 ? BreakInButton.On : BreakInButton.Unknown;
        }

        // Asked with the speed, once a second while a keyer shows (AskRadioCwSpeed).
        private void AskRadioBreakIn()
        {
            string rigType = Rig != null ? Rig.RigType : null;
            string family = IsCatLive() && IsCwModeActive() ? BreakInFamily(rigType) : null;

            // Gone quiet, or nothing to ask: the button goes.
            if (family == null || DateTime.UtcNow - _breakInSeenUtc > TimeSpan.FromSeconds(4))
            {
                if (_breakInState != BreakInButton.Unknown)
                {
                    _breakInState = BreakInButton.Unknown;
                    ShowBreakInOnKeyers();
                }
            }
            if (family == null) return;

            if (family == "ICOM")
            {
                string icom = GetIcomCivAddress(NormalizeRigType(rigType));
                if (icom != null) TrySendOmniRigCustomCommand("FE FE " + icom + " E0 16 47 FD", 15, string.Empty);
            }
            else TrySendOmniRigCustomCommand(family == "TS590" ? "VX;" : "BI;", 0, ";");
        }

        // The button pressed: the radio's next setting, then asked again so the button shows the truth.
        private void PressBreakIn()
        {
            string rigType = Rig != null ? Rig.RigType : null;
            string family = IsCatLive() ? BreakInFamily(rigType) : null;
            if (family == null || _breakInState == BreakInButton.Unknown) return;

            bool threeWay = family == "ICOM" || family == "TS990";
            int now = _breakInState == BreakInButton.Semi ? 1 : _breakInState == BreakInButton.Full ? 2 : _breakInState == BreakInButton.On ? 1 : 0;
            int next = threeWay ? (now + 1) % 3 : 1 - Math.Min(now, 1);

            string command;
            if (family == "ICOM")
            {
                string icom = GetIcomCivAddress(NormalizeRigType(rigType));
                if (icom == null) return;
                command = "FE FE " + icom + " E0 16 47 0" + next + " FD";
            }
            else command = (family == "TS590" ? "VX" : "BI") + next + ";";

            bool went = TrySendOmniRigCustomCommand(command);
            Log.Warn("BK-IN set " + next + " on " + rigType + ": " + command + (went ? "  sent" : "  REFUSED by OmniRig"));

            AskRadioBreakIn();
        }

        private void ShowBreakInOnKeyers()
        {
            if (cwKeyboard != null) cwKeyboard.ShowBreakIn(_breakInState);
            if (cwLiteKeyer != null) cwLiteKeyer.ShowBreakIn(_breakInState);
        }

        private void ShowBreakInOffWarning()
        {
            // Once per half minute: every keyer chunk of a message that is not going out must not
            // bring up a box of its own.
            if (DateTime.UtcNow - breakInWarnedUtc < TimeSpan.FromSeconds(30)) return;
            breakInWarnedUtc = DateTime.UtcNow;

            // The answer to the Options test button goes on its own line, beside the button.
            var testReport = _cwTestReport;
            _cwTestReport = null;
            if (testReport != null && DateTime.UtcNow - _cwTestAtUtc < TimeSpan.FromSeconds(10))
            {
                try
                {
                    testReport("BK-IN is off on the radio, so it beeps but does not transmit. Turn BK-IN on at the radio.", true);
                    return;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }

            // NO BOX ANY MORE (his request, 2026-11-27: it disturbed his friends). Only the log says so
            // for now; a better way to tell the operator nothing went out is still to be found.
            Log.Warn("BK-IN is off on the radio - the CW did not go out on the air (no message shown).");
        }

        // -- AND SETTING IT, FROM THE WHEEL OVER THE READOUT -------------------------------------
        //
        // THE WHEEL IS BACK, and it is the asking above that makes it safe. It was taken off because
        // the radio's own knob resumes from ITS last number: a speed set from here was thrown away by
        // the first nudge of the knob, and the readout went on showing the number the program had
        // sent rather than the one the radio was keying at. Nothing on the screen admitted it.
        //
        // Now the radio is asked once a second and the readout is whatever it answers. The two
        // controls still overrule each other - that is the radio's arrangement, not ours - but within
        // a second the number on the bar is the truth again whichever of them spoke last.
        //
        // THE SAME COMMAND SETS IT AS READS IT: KSnnn; against KS;, and Icom's 14 0C with a level
        // after it against 14 0C with nothing.
        private static string BuildCwSpeedCommand(string rigType, int wpm)
        {
            int low, high;
            CwSpeedRange(rigType, out low, out high);
            if (high == 0) return null;

            if (wpm < low) wpm = low;
            if (wpm > high) wpm = high;

            // Icom: a level like any other, command 14 sub-command 0C, and the value is BCD in two
            // bytes over the range the manual gives - 0 is 6 WPM and 255 is 48.
            string icom = GetIcomCivAddress(rigType);
            if (icom != null)
            {
                // 14 0C on every Icom checked - IC-705, IC-7300, IC-7610 and IC-9700 all read
                //   "0C  0000 ~ 0255  Send/read keying speed  (0000=6 WPM ~ 0255=48 WPM)"
                // in their own guides. Worth saying how that was established: pdftotext's -layout mode
                // interleaves the two columns of these tables, and reading 0C out of THAT gave a
                // sub-command belonging to a different row. Read in reading order they agree.
                int level = (int)Math.Round((wpm - WpmIcomLow) * 255.0 / (WpmIcomHigh - WpmIcomLow));
                if (level < 0) level = 0;
                if (level > 255) level = 255;

                // 0..255 written as four BCD digits: 0255 becomes the bytes 02 55.
                string digits = level.ToString("0000", CultureInfo.InvariantCulture);
                return "FE FE " + icom + " E0 14 0C " + digits.Substring(0, 2) + " " + digits.Substring(2, 2) + " FD";
            }

            // Kenwood, Yaesu and Elecraft all spell it the same way: KS and three digits.
            return "KS" + wpm.ToString("000", CultureInfo.InvariantCulture) + ";";
        }

        // SAID OUT LOUD ONCE IF IT WILL NOT GO. Every attempt is written to the log with the exact
        // bytes; a refusal is put on the screen the first time only, because a wheel sends one of
        // these per notch and a message box per notch is worse than the fault it reports.
        private bool _cwSpeedRefusalReported;

        private void SetRadioCwSpeed(string rigType, int wpm)
        {
            // No CAT behind the port: the speed is a fixed 20 (CwPortWpm), so the wheel only redraws it.
            if (CwByPort && !PortFollowsRadio) { ShowCwPortSpeed(); return; }

            string command = BuildCwSpeedCommand(rigType, wpm);
            if (command == null) return;

            bool went = TrySendOmniRigCustomCommand(command);
            Log.Warn("CW keyer speed " + wpm + " WPM to " + rigType + ": " + command
                     + (went ? "  sent" : "  REFUSED by OmniRig"));
            if (went || _cwSpeedRefusalReported) return;

            _cwSpeedRefusalReported = true;
            HolyMessageBox.ShowWarning(
                "The keyer speed could not be sent to " + rigType + "."
                + Environment.NewLine + Environment.NewLine
                + "The speed on the radio has not changed."
                + Environment.NewLine + Environment.NewLine
                + "When CAT is working, the radio's name shows in green at the right of the "
                + "status bar. Anything else there means it is not.",
                "CW Keyer", this);
        }

        // Every custom command's answer comes through here, ours and any other. Anything that is not a
        // keying speed is left alone: the reply is read for the one frame we asked about and dropped
        // if it is not in there.
        // WHAT THE RADIO LAST SAID ITS KEYER SPEED WAS. The keyer window has always used this; the
        // sending monitor did not, and ran its cursor on the speed TIMED from the last transmission
        // instead - so the two disagreed on screen and the cursor arrived early or late. The radio's
        // own number is the truth wherever there is one; the timed estimate is for radios that will
        // not answer.
        private int cwRadioWpm;

        private double CwWpmNow()
        {
            if (CwByPort) return CwPortWpm;
            return cwRadioWpm > 0 ? cwRadioWpm : cwLearnedWpm;
        }

        private void OmniRigEngine_CustomReply(int RigNumber, object Command, object Reply)
        {
            PcSoundReplyArrived(Reply);   // the "Set the radio for CW decoding" window reading a setting back
            CwFilterReplyArrived(Reply);  // the CW window's filter waterfall: the radio's filter width and CW pitch

            if (DateTime.UtcNow - breakInAskedUtc < TimeSpan.FromSeconds(3))
            {
                byte[] raw = ReplyBytes(Reply);
                Log.Warn("BKIN reply: " + (raw == null ? "(null, " + (Reply == null ? "null" : Reply.GetType().Name) + ")"
                                                       : BitConverter.ToString(raw).Replace("-", " ")));
            }

            // THE RADIO'S BREAK-IN - the BK-IN button's once-a-second read, or the ask before a send.
            int breakIn = BreakInFromReply(Reply);
            if (breakIn != BreakInButton.Unknown)
            {
                bool beforeSend = DateTime.UtcNow - breakInAskedUtc < TimeSpan.FromSeconds(3);
                bool hasButton = BreakInFamily(Rig != null ? Rig.RigType : null) != null;
                if (hasButton)
                {
                    _breakInState = breakIn;
                    _breakInSeenUtc = DateTime.UtcNow;
                }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (hasButton) ShowBreakInOnKeyers();
                    // Only the ask made for a send (or the Options test) counts as "nothing went out".
                    if (breakIn == BreakInButton.Off && (beforeSend || _cwTestReport != null)) ShowBreakInOffWarning();
                }));
                return;
            }

            int wpm = CwSpeedFromReply(Reply);
            if (wpm <= 0) return;

            cwRadioWpm = wpm;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                // The port keyer follows the knob too, from its next letter - see PortFollowsRadio.
                if (portCwKeyer != null && CwByPort && PortFollowsRadio) portCwKeyer.Wpm = CwPortWpm;

                if (cwKeyboard != null) cwKeyboard.ShowSpeed(wpm);
                if (cwLiteKeyer != null) cwLiteKeyer.ShowSpeed(wpm);

                // AND THE MONITOR, WHILE IT IS RUNNING. The speed knob can be turned in the middle of a
                // message; the keyer bar followed it and the monitor did not, so its cursor went on at
                // the speed the radio had when the message started and stopped matching what was on the
                // air. It counts units as they go (see AdvanceTimer_Tick), so a new speed changes what
                // is still to come and leaves what has been sent where it is.
                if (cwSendMonitor != null) cwSendMonitor.UpdateWpm(wpm);
            }), DispatcherPriority.Background);
        }

        // OmniRig hands the reply over as a variant holding bytes, and how that arrives on this side is
        // the marshaller's business - so both shapes are unpacked rather than one of them assumed.
        private static byte[] ReplyBytes(object reply)
        {
            byte[] bytes = reply as byte[];
            if (bytes != null) return bytes;

            Array array = reply as Array;
            if (array == null) return null;

            bytes = new byte[array.Length];
            try
            {
                for (int i = 0; i < array.Length; i++)
                    bytes[i] = Convert.ToByte(array.GetValue(i), CultureInfo.InvariantCulture);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }

            return bytes;
        }

        private static int CwSpeedFromReply(object reply)
        {
            byte[] b = ReplyBytes(reply);
            if (b == null || b.Length == 0) return 0;

            // ICOM: FE FE E0 <rig> 14 0C d1 d2 FD, the level 0000-0255 written as four BCD digits.
            //
            // ADDRESSED TO US, which is what tells the answer apart from the echo of the question.
            // Both frames carry 14 0C; only the answer has E0 - the controller - in the TO position.
            // Reading the first 14 0C in the buffer would have read our own question back at us.
            for (int i = 0; i + 8 < b.Length; i++)
            {
                if (b[i] != 0xFE || b[i + 1] != 0xFE || b[i + 2] != 0xE0) continue;
                if (b[i + 4] != 0x14 || b[i + 5] != 0x0C || b[i + 8] != 0xFD) continue;

                int level = (((b[i + 6] >> 4) * 10) + (b[i + 6] & 0x0F)) * 100
                          + (((b[i + 7] >> 4) * 10) + (b[i + 7] & 0x0F));
                if (level < 0 || level > 255) return 0;

                // The maker's own scale, the same one BuildCwSpeedCommand writes with: 0 is 6 WPM and
                // 255 is 48.
                return (int)Math.Round(WpmIcomLow + level * (WpmIcomHigh - WpmIcomLow) / 255.0);
            }

            // KENWOOD, YAESU, ELECRAFT: KSnnn; in plain letters.
            string text = Encoding.ASCII.GetString(b);
            int at = text.IndexOf("KS", StringComparison.Ordinal);
            if (at < 0 || at + 5 > text.Length) return 0;

            int wpm;
            if (!int.TryParse(text.Substring(at + 2, 3), NumberStyles.None, CultureInfo.InvariantCulture, out wpm))
                return 0;

            return wpm;
        }

        // ── YAESU: WRITE IT INTO A MEMORY, THEN PLAY THAT MEMORY ────────────────────────────────
        //
        // Yaesu has no command that keys typed text. What it has is a pair, and between them they do
        // the same job in two steps - from their own CAT manuals for the FT-991, FT-991A, FT-891,
        // FTDX10, FTDX101 and FT-710:
        //
        //   KM  KEYER MEMORY   P1 1-5: memory channel, P2: up to 50 characters
        //   KY  CW KEYING      plays one of those memories back
        //
        // So the text is written into a memory and the radio is told to play it.
        //
        // MEMORY 5, ALWAYS, AND SAID OUT LOUD. Writing into a memory overwrites whatever the operator
        // had stored there, and there is no way to send typed CW on these radios without doing it. One
        // fixed memory that the program names - in the keyer, and on the Help page - is honest: he
        // knows to keep nothing in 5. Reading his text first and putting it back afterwards was the
        // alternative and is worse: three more commands on every send, and a failure half way through
        // leaves his memory holding ours anyway.
        private const int YaesuCwMemory = 5;

        // TWO DIALECTS OF THE SAME COMMAND, both read out of Yaesu's own manuals.
        //
        //   FT-991, FT-991A, FT-891, FTDX10    KY P1 ;      P1 1-5 plays keyer memory 1-5
        //   FTDX101, FT-710                    KY P1 P2 ;   P1 0 = CW TEXT memory, P2 1-5 plays it
        //
        // The newer pair split the memories in two - the TEXT memories, which are the ones KM writes,
        // and the MESSAGE memories recorded from the paddle. P1 = 0 asks for the text side, which is
        // where our writing went.
        private static readonly string[] YaesuTwoPartKy = { "FTDX101", "FT-710", "FTDX-101" };

        private static bool IsYaesuKeyer(string rigType)
        {
            string name = (rigType ?? string.Empty).Trim();
            if (name.Length == 0) return false;

            foreach (string known in new[] { "FT-991", "FT991", "FT-891", "FT891",
                                             "FTDX10", "FTDX-10", "FTdx10",
                                             "FTDX101", "FTDX-101", "FT-710", "FT710" })
                if (name.StartsWith(known, StringComparison.OrdinalIgnoreCase)) return true;

            return false;
        }

        private static bool YaesuNeedsTwoPartKy(string rigType)
        {
            string name = (rigType ?? string.Empty).Trim();
            foreach (string two in YaesuTwoPartKy)
                if (name.StartsWith(two, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // The two commands, in the order they must go. Null when this radio is not one of them.
        private static string[] BuildYaesuCwCommands(string rigType, string text)
        {
            if (!IsYaesuKeyer(rigType)) return null;

            string safe = new string((text ?? string.Empty).ToUpper().Where(c => c >= ' ' && c <= 'Z').ToArray());
            if (safe.Length == 0) return null;
            if (safe.Length > YaesuMemoryLimit) safe = safe.Substring(0, YaesuMemoryLimit);

            string write = "KM" + YaesuCwMemory + safe + ";";
            string play  = YaesuNeedsTwoPartKy(rigType)
                         ? "KY0" + YaesuCwMemory + ";"
                         : "KY" + YaesuCwMemory + ";";

            return new[] { write, play };
        }

        // THE MOST TEXT ONE COMMAND MAY CARRY, from the manuals rather than from a round number.
        // Kenwood and Elecraft both stop at 24; Icom's command 17 takes 30. Anything longer is not
        // refused by the radio - it is silently cut, which is worse.
        private const int KyTextLimit = 24;
        private const int IcomCwTextLimit = 30;
        private const int YaesuMemoryLimit = 50;   // KM: "Message Characters (up to 50 characters)"

        // How much one command may carry. Under every radio's real buffer on purpose: the pacing keeps
        // the radio busy anyway, and a short chunk is a short wait between typing and hearing it.
        private static int CwChunkSizeFor(string rigType)
        {
            // From a port a chunk only waits in our own queue, and Escape empties that at once - so
            // a long one costs nothing and saves the keyer holding the next one back.
            if (CwByPortSetting()) return 60;

            // A YAESU GETS THE WHOLE MEMORY. Its text goes into a 50-character memory that is then
            // played, and nothing may be handed over until that playback has finished - so every chunk
            // costs a pause. Filling the memory makes the pause come once every 50 characters instead
            // of once every 12: about twenty seconds apart at 30 WPM rather than five.
            //
            // Twelve is right for the others, whose buffers take the next characters while they are
            // still keying the last ones. A big chunk there would only delay Escape.
            return IsYaesuKeyer(rigType) ? YaesuMemoryLimit : 12;
        }

        // ── THE ICOMS THAT CANNOT BE KEYED, WHATEVER THEIR ADDRESS IS ───────────────────────────
        //
        // Reading the CI-V address out of OmniRig's rig file says WHERE to send a command. It says
        // nothing about whether the radio understands it. Command 17 - the one that keys typed text
        // - did not exist when the older Icoms were built, and their own command tables prove it:
        //
        //   IC-718 Advanced Manual, "Control command" - the table runs to 1A and has no 17.
        //   IC-7200 Instruction Manual, same - no 17.
        //
        // So an IC-718 owner pressed a key, HolyLogger read his address, sent him command 17, and
        // his radio stayed silent with nothing said. He is now told instead.
        //
        // NAMED ONE BY ONE, AND ONLY WHERE THE DOCUMENT SAYS SO. The other way round - keying only
        // the models whose manual has been read - would turn away every Icom nobody has looked up
        // yet, an IC-9100 or an IC-7851 among them, which is the worse mistake of the two. Radios
        // join this list when their maker's own table is seen to lack the command, not before.
        private static readonly string[] IcomWithoutCwCommand = { "IC718", "IC7200" };

        // The address to key this Icom at, or null when it is one of the radios above. Every CW
        // path asks this rather than GetIcomCivAddress, so the refusal cannot be forgotten in one
        // place and remembered in another.
        private static string IcomCwAddress(string rigType)
        {
            string key = VoiceModelKey(rigType);
            if (key.Length > 0 && IcomWithoutCwCommand.Any(m => key.StartsWith(m, StringComparison.Ordinal)))
                return null;

            return GetIcomCivAddress(rigType);
        }

        private static string BuildCwSendCommand(string rigType, string text)
        {
            // The same one test the keyer uses, so the two cannot come to disagree about which radios
            // can be keyed. It used to be three prefix checks here and three more there, and the
            // Elecraft one was wrong in both.
            if (KeyedByKyCommand(rigType))
            {
                string safe = new string(text.ToUpper().Where(c => c >= ' ' && c <= 'Z').ToArray());

                // 24, WHICH IS WHAT THE MANUALS SAY. It was padded to 28 - four characters past what
                // either radio accepts, on a command whose overflow is not refused but silently cut.
                // The padding itself is kept: a canned message is one command, and Kenwood keys the
                // trailing spaces as the gap after the text rather than running the next one into it.
                if (safe.Length > KyTextLimit) safe = safe.Substring(0, KyTextLimit);
                safe = safe.PadRight(KyTextLimit);
                return "KY " + safe + ";";
            }

            // Icom CI-V: FE FE <addr> E0 17 <ASCII bytes as hex> FD - no 00 before the text (see BuildCwChunkCommand).
            string icomAddress = IcomCwAddress(rigType);
            if (icomAddress != null)
            {
                // Keep only printable ASCII (space–Z range is safe for CW keyer)
                string safe = new string(text.ToUpper().Where(c => c >= ' ' && c <= 'Z').ToArray());
                if (string.IsNullOrEmpty(safe)) return null;

                // "To send CW messages of up to 30 characters" - Icom's own CI-V reference. Not padded:
                // command 17 sends what it is given, and spaces on the end would be keyed as silence.
                if (safe.Length > IcomCwTextLimit) safe = safe.Substring(0, IcomCwTextLimit);

                string textHex = string.Join(" ", safe.Select(c => ((byte)c).ToString("X2")));
                return "FE FE " + icomAddress + " E0 17 " + textHex + " FD";
            }

            return null;
        }

        // Builds the CAT command that aborts an in-progress CW transmission.
        // Icom CI-V: command 17 with data byte FF stops CW sending (FE FE <addr> E0 17 FF FD).
        // Returns null for radios where a verified CW-abort command is not available.
        private static string BuildCwStopCommand(string rigType)
        {
            string icomAddress = IcomCwAddress(rigType);
            if (icomAddress != null)
            {
                return "FE FE " + icomAddress + " E0 17 FF FD";
            }

            return null;
        }

        // ── THE RADIO'S CI-V ADDRESS, ASKED OF OMNIRIG'S OWN FILES ──────────────────────────────
        //
        // An Icom is addressed by a number inside every command sent to it, and OmniRig's custom-command
        // interface takes raw bytes - so whoever builds the command has to know that number. OmniRig
        // does not offer it through the COM interface, which is why this program kept a little table of
        // its own: three radios, three numbers, and every other Icom refused.
        //
        // But OmniRig HAS the number, written into the rig file it is running: every Icom command in
        // there begins FE FE <address> E0. Reading it from that file means HolyLogger keys whatever
        // Icom OmniRig supports, at whatever address that file uses, instead of the three it was told
        // about - and cannot disagree with OmniRig about the address, because it is the same number
        // from the same place.
        //
        // The folder is found the way Windows finds OmniRig itself: the COM server's registered path.
        // Guessing "C:\Program Files (x86)\Afreet" would be wrong on a machine that installed it
        // somewhere else.
        private static readonly Dictionary<string, string> CivAddressFromRigFile =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // WHY THE RIG FILE COULD NOT BE READ, for the message that has to tell him. Empty when it was
        // read, or when the built-in table answered and nobody needs to hear about it.
        private static string _rigFileTrouble;

        internal static string RigFileTrouble { get { return _rigFileTrouble; } }

        private static string OmniRigRigsFolder()
        {
            try
            {
                foreach (string root in new[] { @"CLSID\{0839E8C6-ED30-4950-8087-966F970F0CAE}\LocalServer32",
                                                @"WOW6432Node\CLSID\{0839E8C6-ED30-4950-8087-966F970F0CAE}\LocalServer32" })
                {
                    using (var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(root))
                    {
                        if (key == null) continue;
                        string exe = (key.GetValue(null) as string ?? string.Empty).Trim().Trim('"');
                        if (exe.Length == 0) continue;

                        string folder = System.IO.Path.GetDirectoryName(exe);
                        if (string.IsNullOrEmpty(folder)) continue;

                        string rigs = System.IO.Path.Combine(folder, "Rigs");
                        if (System.IO.Directory.Exists(rigs)) return rigs;
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return null;
        }

        // The address out of one rig file: the first Icom command in it, whose first four bytes are
        // FE FE <address> E0. The file is full of them and they all carry the same address.
        private static string CivAddressInRigFile(string rigType)
        {
            string rigs = OmniRigRigsFolder();
            if (rigs == null)
            {
                _rigFileTrouble = "HolyLogger could not find OmniRig's Rigs folder, so it could not read "
                                + "the radio's CI-V address from OmniRig's own file.";
                return null;
            }

            string file = System.IO.Path.Combine(rigs, rigType + ".ini");
            if (!System.IO.File.Exists(file))
            {
                _rigFileTrouble = "OmniRig has no file for " + rigType + " in" + Environment.NewLine + rigs;
                return null;
            }

            try
            {
                foreach (string line in System.IO.File.ReadAllLines(file))
                {
                    string trimmed = line.TrimStart();
                    if (trimmed.StartsWith(";", StringComparison.Ordinal)) continue;   // a comment

                    int at = trimmed.IndexOf("FEFE", StringComparison.OrdinalIgnoreCase);
                    if (at < 0 || trimmed.Length < at + 8) continue;

                    string address = trimmed.Substring(at + 4, 2);
                    string echo = trimmed.Substring(at + 6, 2);

                    // FE FE <radio> E0 - E0 is the computer's own address, and it is what says this is
                    // an Icom frame rather than four hex characters that happen to spell FEFE.
                    if (!string.Equals(echo, "E0", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!IsHexPair(address)) continue;

                    _rigFileTrouble = null;
                    return address.ToUpperInvariant();
                }

                // NOT REPORTED. A rig file with no Icom command in it is a rig that is not an
                // Icom - a Yaesu, a Kenwood, an Elecraft - and those are keyed by a different
                // command entirely, further down. Saying "no CI-V address" to the owner of an
                // FT-991A names a thing his radio was never going to have.
                _rigFileTrouble = null;
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                _rigFileTrouble = "OmniRig's file for " + rigType + " could not be read: " + ex.Message;
            }
            return null;
        }

        private static bool IsHexPair(string two)
        {
            if (two == null || two.Length != 2) return false;
            foreach (char c in two)
                if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'))) return false;
            return true;
        }

        private static readonly Dictionary<string, string> IcomCivAddresses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "IC-7300",    "94" },
            { "IC-7300MK2", "B6" },
            { "IC-7610",    "98" },
        };

        // OMNIRIG NAMES ONE RADIO SEVERAL TIMES, and the extra names are the same radio.
        //
        // Its rig list carries an entry per WAY OF USING a radio, not per radio: IC-7300 and
        // IC-7300-DATA are one transceiver, and which of them an operator picked says only which mode
        // he wants the data ports set for. This table is looked up by name, so the man running as
        // IC-7300-DATA was told "CW keying by CAT is not supported for this radio model" about a radio
        // that supports it perfectly well and is listed here.
        //
        // So the suffix is taken off before the lookup. Only the ones OmniRig actually adds - it is a
        // list, not a rule, because a suffix invented here would silently match a radio this program
        // has never been tested against and send it bytes meant for something else.
        private static readonly string[] OmniRigVariantSuffixes = { "-DATA", "-D", " DATA" };

        private static string GetIcomCivAddress(string rigType)
        {
            string name = (rigType ?? string.Empty).Trim();
            if (name.Length == 0) return null;

            // ASKED OF OMNIRIG FIRST, and remembered: it is a small file, but this is called for every
            // chunk of every message and reading it off the disk each time would be reading it hundreds
            // of times to get the same two characters.
            string address;
            if (CivAddressFromRigFile.TryGetValue(name, out address)) return address;

            address = CivAddressInRigFile(name);
            if (address != null)
            {
                CivAddressFromRigFile[name] = address;
                return address;
            }

            // THE OLD TABLE, KEPT AS A FALLBACK. OmniRig may be installed somewhere this cannot find,
            // or not installed at all on a machine driving the radio some other way. Three radios is
            // better than none, and for those three the numbers are the same ones OmniRig's own files
            // carry - which is how they were checked.
            string key = IcomCivAddresses.Keys.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
            if (key == null)
            {
                // One radio, several OmniRig entries: IC-7300 and IC-7300-DATA are the same transceiver
                // and differ only in which modes DIG maps to. Letter-for-letter matching refused CW on
                // the second name, about a radio sitting on this very list.
                foreach (string suffix in OmniRigVariantSuffixes)
                {
                    if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;

                    string bare = name.Substring(0, name.Length - suffix.Length).Trim();
                    key = IcomCivAddresses.Keys.FirstOrDefault(k => string.Equals(k, bare, StringComparison.OrdinalIgnoreCase));
                    if (key != null) break;
                }
            }

            if (key == null) return null;

            // The table answered, so whatever went wrong reading the file does not matter and must not
            // be reported: CW is about to work.
            _rigFileTrouble = null;
            CivAddressFromRigFile[name] = IcomCivAddresses[key];
            return IcomCivAddresses[key];
        }
    }
}
