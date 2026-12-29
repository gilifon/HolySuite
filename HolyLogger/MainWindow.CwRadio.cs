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

            if (CwRadio.KeyedByKyCommand(rig))
                return "Yes. HolyLogger sends the text with the KY command.";

            string address = CwRadio.IcomCwAddress(rig);
            if (address != null)
                return "Yes. HolyLogger sends the text with CI-V command 17, at address " + address + ".";

            // AN ICOM THAT WAS REFUSED IS OWED THE REASON. It has an address like any Icom, so the
            // line below about "no CW command for this model" would leave him wondering why the
            // radio next to his on the same list can be keyed.
            if (CwRadio.GetIcomCivAddress(rig) != null)
                return "No. This model's own CI-V command table has no command for keying typed "
                     + "text - Icom added that later. Use the radio's own memory keyer.";

            if (CwRadio.IsYaesuKeyer(rig))
                return "Yes, in two steps. Yaesu has no command that keys typed text, so HolyLogger "
                     + "writes it into CW memory " + CwRadio.YaesuCwMemory + " and tells the radio to play "
                     + "that memory. Keep nothing you want to save in memory " + CwRadio.YaesuCwMemory + ".";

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

            VoiceRadio.RadioVoiceCommandProfile profile = VoiceRadio.VoiceProfileFor(rig);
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

        // THE RANGE THE READOUT AND ITS WHEEL KEEP TO. From a port with a speed of our own (no CAT to
        // read the radio's), as slow and as fast as anybody sends by hand; otherwise the radio's own.
        private void KeyerSpeedRange(string rigType, out int low, out int high)
        {
            if (CwByPort && !PortFollowsRadio) { low = PortWpmWithoutCat; high = PortWpmWithoutCat; return; }
            CwRadio.CwSpeedRange(rigType, out low, out high);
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
            string command = CwRadio.BuildCwSpeedReadCommand(NormalizeRigType(Rig != null ? Rig.RigType : null),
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

            string icom = CwRadio.GetIcomCivAddress(rigType);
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

        // The state a reply carries, or Unknown when it is not a break-in answer for this radio.
        private int BreakInFromReply(object reply)
        {
            byte[] b = CwRadio.ReplyBytes(reply);
            if (b == null) return BreakInButton.Unknown;

            string rigType = Rig != null ? Rig.RigType : null;

            // ANY Icom's answer is read: the ask before a send has always gone to every Icom. The button
            // itself is only for the documented ones (see where this is called).
            if (CwRadio.GetIcomCivAddress(rigType) != null)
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

            string family = CwRadio.BreakInFamily(rigType);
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
            string family = IsCatLive() && IsCwModeActive() ? CwRadio.BreakInFamily(rigType) : null;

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
                string icom = CwRadio.GetIcomCivAddress(NormalizeRigType(rigType));
                if (icom != null) TrySendOmniRigCustomCommand("FE FE " + icom + " E0 16 47 FD", 15, string.Empty);
            }
            else TrySendOmniRigCustomCommand(family == "TS590" ? "VX;" : "BI;", 0, ";");
        }

        // The button pressed: the radio's next setting, then asked again so the button shows the truth.
        private void PressBreakIn()
        {
            string rigType = Rig != null ? Rig.RigType : null;
            string family = IsCatLive() ? CwRadio.BreakInFamily(rigType) : null;
            if (family == null || _breakInState == BreakInButton.Unknown) return;

            bool threeWay = family == "ICOM" || family == "TS990";
            int now = _breakInState == BreakInButton.Semi ? 1 : _breakInState == BreakInButton.Full ? 2 : _breakInState == BreakInButton.On ? 1 : 0;
            int next = threeWay ? (now + 1) % 3 : 1 - Math.Min(now, 1);

            string command;
            if (family == "ICOM")
            {
                string icom = CwRadio.GetIcomCivAddress(NormalizeRigType(rigType));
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

        // SAID OUT LOUD ONCE IF IT WILL NOT GO. Every attempt is written to the log with the exact
        // bytes; a refusal is put on the screen the first time only, because a wheel sends one of
        // these per notch and a message box per notch is worse than the fault it reports.
        private bool _cwSpeedRefusalReported;

        // THE START SPEED GOES TO THE RADIO (his request, 2026-12-16: "set the radio speed at start").
        // The first time in a run that CAT answers, the radio's keyer is set to the Start speed in
        // Options > CW via. Once only: after that the knob, the wheel and the macros are his as before.
        // Not marked done until a command could be built - the radio's type may not be known yet on
        // the very first status change - so the next status or params change tries again.
        private bool _cwStartSpeedSentToRadio;

        private string _cwStartSpeedWaitLogged;

        // Options changed the Start speed while running and was closed: send it to the radio now, by
        // the same road as at start (it writes the same diary lines if it cannot).
        internal void SendCwStartSpeedToRadioNow()
        {
            if (_isShutdownCleanupDone) return;
            _cwStartSpeedSentToRadio = false;
            _cwStartSpeedWaitLogged = null;
            SendCwStartSpeedToRadioOnce();
        }

        private void SendCwStartSpeedToRadioOnce()
        {
            if (_cwStartSpeedSentToRadio || _isShutdownCleanupDone) return;

            string rigType = NormalizeRigType(Rig != null ? Rig.RigType : null);
            int wpm = CwStartWpm();
            string wait = !IsCatLive() ? "CAT not answering yet"
                        : CwByPort && !PortFollowsRadio ? "the port keys at it itself (no speed to read from the radio)"
                        : CwRadio.BuildCwSpeedCommand(rigType, wpm) == null ? "no speed command for radio '" + rigType + "'"
                        : null;
            if (wait != null)
            {
                // Each reason once, so the diary shows why the radio was not set - and not every poll.
                if (wait != _cwStartSpeedWaitLogged) Log.Warn("CW start speed " + wpm + " WPM not sent yet: " + wait);
                _cwStartSpeedWaitLogged = wait;
                return;
            }

            _cwStartSpeedSentToRadio = true;
            Log.Warn("CW start speed " + wpm + " WPM (Options) goes to the radio, once this run.");
            SetRadioCwSpeed(rigType, wpm);
            cwRadioWpm = wpm;
            if (!cwWpmMeasured) cwLearnedWpm = wpm;
            AskRadioCwSpeed();     // the radio's own answer then fills the readouts
        }

        // The program's speed or the radio's knob - see CwSpeedKeeper.
        private readonly CwSpeedKeeper _cwSpeedKeeper = new CwSpeedKeeper { Knob = Properties.Settings.Default.CwKnobWpm };

        // The radio told its speed: the one that counts, and the program's own sent again if the radio let go of it.
        private int CwSpeedThatCounts(int heard)
        {
            string rigType = NormalizeRigType(Rig != null ? Rig.RigType : null);
            int counts, knobWas, knob;
            bool putBack;
            lock (_cwSpeedKeeper)
            {
                knobWas = _cwSpeedKeeper.Knob;
                counts = _cwSpeedKeeper.Heard(heard, DateTime.UtcNow, CwRadio.GetIcomCivAddress(rigType) != null, out putBack);
                knob = _cwSpeedKeeper.Knob;
            }
            if (!putBack && knob == knobWas) return counts;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (knob != knobWas) Properties.Settings.Default.CwKnobWpm = knob;
                    if (putBack && !_isShutdownCleanupDone && cwSpeedOffset == 0)
                    {
                        string command = CwRadio.BuildCwSpeedCommand(rigType, counts);
                        Log.Warn("CW speed: the radio went by itself to " + heard + " WPM, where its knob was left - " + counts + " WPM sent again: "
                                 + command + (command != null && TrySendOmniRigCustomCommand(command) ? "  sent" : "  NOT SENT"));
                    }
                    else if (!putBack) Log.Warn("CW speed: the radio's knob was turned, now " + heard + " WPM.");
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }));
            return counts;
        }

        private void SetRadioCwSpeed(string rigType, int wpm)
        {
            int his = wpm;
            // No CAT behind the port: the speed is a fixed 20 (CwPortWpm), so the wheel only redraws it.
            if (CwByPort && !PortFollowsRadio) { ShowCwPortSpeed(); return; }

            // The wheel turned while a macro has the radio faster or slower: the macro stays that much off the new speed.
            if (cwSpeedOffset != 0) { cwRadioWpm = wpm; wpm += cwSpeedOffset; }

            string command = CwRadio.BuildCwSpeedCommand(rigType, wpm);
            if (command == null) return;

            bool went = TrySendOmniRigCustomCommand(command);
            Log.Warn("CW keyer speed " + wpm + " WPM to " + rigType + ": " + command
                     + (went ? "  sent" : "  REFUSED by OmniRig"));
            if (went)
            {
                lock (_cwSpeedKeeper) _cwSpeedKeeper.Set(his, DateTime.UtcNow);
                cwRadioWpm = his;
            }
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

        // -- > AND < IN A MACRO, OVER CAT (his request, 2026-12-13) ---------------------------------
        //
        // The radio put at HIS speed plus this many WPM; 0 puts it back. cwRadioWpm stays his own speed all the
        // while - see OmniRigEngine_CustomReply. The caller has waited until the radio has finished what was to
        // go out at the old speed. From a COM port the keyer does it by itself, and there is only the putting back.
        private volatile int cwSpeedOffset;
        private DateTime cwSpeedBackUtc = DateTime.MinValue;
        private DateTime cwSpeedHeardUtc = DateTime.MinValue;      // the radio's last answer to "what is your speed"

        private void ChangeCwSpeedBy(int offset)
        {
            if (CwByPort && cwSpeedOffset == 0)
            {
                if (offset == 0 && portCwKeyer != null) portCwKeyer.ForgetSpeedMarks();
                return;
            }
            if (offset == cwSpeedOffset) return;

            // A radio that has not said its speed has none to go back to.
            string rigType = NormalizeRigType(Rig != null ? Rig.RigType : null);
            string command = cwRadioWpm > 0 ? CwRadio.BuildCwSpeedCommand(rigType, cwRadioWpm + offset) : null;
            if (command == null) { Log.Warn("CW macro speed " + offset + ": " + rigType + " has not told its speed - not changed."); return; }

            bool went = TrySendOmniRigCustomCommand(command);
            Log.Warn("CW macro speed " + (offset > 0 ? "+" : string.Empty) + offset + " of " + cwRadioWpm + " WPM to " + rigType + ": "
                     + command + (went ? "  sent" : "  REFUSED by OmniRig"));
            if (!went) return;
            if (offset == 0) cwSpeedBackUtc = DateTime.UtcNow;
            cwSpeedOffset = offset;
        }

        // THE NUMBER ON THE KEYER IS THE SPEED BEING SENT (his request, 2026-12-13): his own speed, and what > and <
        // add to it at this moment. Both keyers ask on every tick.
        private int CwSpeedShown(int wpm)
        {
            int by = CwByPort ? (portCwKeyer != null ? portCwKeyer.FasterBy : 0) : cwSpeedOffset;
            if (by == 0 || wpm <= 0) return wpm;

            int low = PortCwKeyer.SlowestWpm, high = PortCwKeyer.FastestWpm;
            if (!CwByPort) CwRadio.CwSpeedRange(NormalizeRigType(Rig != null ? Rig.RigType : null), out low, out high);
            return high == 0 ? wpm : Math.Max(low, Math.Min(high, wpm + by));
        }

        // What the radio is keying at this moment.
        private double CwWpmGoingOut()
        {
            return CwWpmNow() + cwSpeedOffset;
        }

        private double CwWpmNow()
        {
            if (CwByPort) return CwPortWpm;
            return cwRadioWpm > 0 ? cwRadioWpm : cwLearnedWpm;
        }

        private void OmniRigEngine_CustomReply(int RigNumber, object Command, object Reply)
        {
            PcSoundReplyArrived(Reply);   // the "Set the radio for CW decoding" window reading a setting back
            SetupReplyArrived(Command, Reply);   // the Radio Setup window
            CwFilterReplyArrived(Reply);  // the CW window's filter waterfall: the radio's filter width and CW pitch

            if (DateTime.UtcNow - breakInAskedUtc < TimeSpan.FromSeconds(3))
            {
                byte[] raw = CwRadio.ReplyBytes(Reply);
                Log.Warn("BKIN reply: " + (raw == null ? "(null, " + (Reply == null ? "null" : Reply.GetType().Name) + ")"
                                                       : BitConverter.ToString(raw).Replace("-", " ")));
            }

            // THE RADIO'S BREAK-IN - the BK-IN button's once-a-second read, or the ask before a send.
            int breakIn = BreakInFromReply(Reply);
            if (breakIn != BreakInButton.Unknown)
            {
                bool beforeSend = DateTime.UtcNow - breakInAskedUtc < TimeSpan.FromSeconds(3);
                bool hasButton = CwRadio.BreakInFamily(Rig != null ? Rig.RigType : null) != null;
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

            int wpm = CwRadio.CwSpeedFromReply(Reply);
            if (wpm <= 0) return;

            cwSpeedHeardUtc = DateTime.UtcNow;

            // In the middle of a macro that changes it (> and <) the radio is not at HIS speed, and an answer may
            // come a moment late: his own number stays in the readouts and everywhere else.
            if (cwSpeedOffset != 0 || DateTime.UtcNow - cwSpeedBackUtc < TimeSpan.FromSeconds(2)) wpm = cwRadioWpm;
            else wpm = CwSpeedThatCounts(wpm);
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
    }
}
