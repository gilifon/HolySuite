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
    // ESM - Enter Sends Message: which CW message the Enter key sends next.
    public partial class MainWindow
    {
        // ── ESM: ENTER SENDS MESSAGE ────────────────────────────────────────────────────────
        //
        // One key walks the whole contact. Which text Enter sends is decided by how far this QSO has
        // got, so a callsign is typed and Enter pressed until the QSO is in the log:
        //
        //   RUN   empty form             ->  Txt 1   CQ
        //         a callsign is in       ->  Txt 2   his call and your exchange
        //         the exchange has gone  ->  Txt 3   TU, and the QSO is logged
        //
        //   S&P   a callsign is in       ->  Txt 4   your own callsign
        //         he came back           ->  Txt 2   your exchange
        //         the exchange has gone  ->  Txt 3   TU, and the QSO is logged
        //
        // FOUR FIXED TEXTS, the way N1MM fixes its own to F1/F2/F3: Txt 1 is the CQ, Txt 2 the
        // exchange, Txt 3 the TU, Txt 4 your callsign. What they SAY is the operator's business -
        // ESM only decides which of them Enter reaches for.
        //
        // IT INVENTS NOTHING. An empty text, or a macro with nothing behind it, is refused exactly as
        // it is when the button itself is pressed. ESM changes which button is pressed, and no more.
        private const int EsmCqMessage = 1;
        private const int EsmExchangeMessage = 2;
        private const int EsmTuMessage = 3;
        private const int EsmMyCallMessage = 4;

        // How far this contact has got. Cleared with the form - by F9, and by a QSO being logged,
        // which clears the form itself - so the next contact starts at the beginning.
        private enum EsmStage { Nothing, CalledHim, ExchangeSent }
        private EsmStage _esmStage = EsmStage.Nothing;

        // WHICH TEXT ENTER WOULD SEND, RIGHT NOW. 0 for none - ESM off, no radio to send to, or S&P
        // over an empty form, where there is nobody being answered yet and Enter is left to do what
        // it always did.
        //
        // ASKED BY BOTH the key and the highlight, so the button lit green is by construction the one
        // Enter presses. Two copies of this rule would drift apart the first time either changed.
        private int EsmNextMessage()
        {
            if (!Properties.Settings.Default.EsmEnabled) return 0;
            if (!_messageSendAvailable) return 0;

            bool searchAndPounce = Properties.Settings.Default.EsmSearchAndPounce;

            if (HisCallForMacro().Length == 0) return searchAndPounce ? 0 : EsmCqMessage;

            switch (_esmStage)
            {
                case EsmStage.Nothing:   return searchAndPounce ? EsmMyCallMessage : EsmExchangeMessage;
                case EsmStage.CalledHim: return EsmExchangeMessage;
                default:                 return EsmTuMessage;
            }
        }

        // THE KEYER'S OWN TEXT, read straight from its setting so ESM works whether the keyer window
        // is open or not. Buttons 1-4 are the ESM steps: CQ, exchange, TU, his own call.
        private string GetKeyerText(int number)
        {
            if (number < 1) return string.Empty;

            try
            {
                // Whichever bank the keyer is showing - Off, Run or Search and Pounce. ESM sends the
                // set the operator is working with, which is the whole point of there being three.
                string json = CwKeyboardWindow.ReadBankJson(CwKeyboardWindow.ShowingBank);
                if (string.IsNullOrWhiteSpace(json)) return string.Empty;

                var saved = Newtonsoft.Json.JsonConvert.DeserializeObject<string[]>(json);
                if (saved == null || number > saved.Length) return string.Empty;

                return saved[number - 1] ?? string.Empty;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); return string.Empty; }
        }

        // ESM's one way out to the radio. In CW it is the keyer's text - through the keyer window when
        // it is open, so what went out shows up in its send line like everything else it keys. In SSB
        // it is the radio's own recorded voice message, which only the four Msg buttons have.
        private void SendEsmMessage(int number)
        {
            if (IsCwModeActive())
            {
                if (cwKeyboard != null) { cwKeyboard.PressButton(number - 1); return; }
                TriggerCwTextMessage(number, GetKeyerText(number));
                return;
            }

            TriggerVoiceMessage(number);
        }

        /// <summary>Enter, with ESM on. True when ESM has dealt with the key.</summary>
        private bool TryHandleEsmEnter()
        {
            int next = EsmNextMessage();
            if (next == 0) return false;

            if (next == EsmTuMessage)
            {
                SendEsmTuAndLog();
                RefreshEsmHint();
                return true;
            }

            // Where the contact stands AFTER this message. A CQ leaves it where it was - nobody has
            // been worked yet - which is why an unanswered CQ can be sent again and again.
            _esmStage = next == EsmMyCallMessage ? EsmStage.CalledHim
                      : next == EsmExchangeMessage ? EsmStage.ExchangeSent
                      : EsmStage.Nothing;

            SendEsmMessage(next);
            RefreshEsmHint();
            return true;
        }

        // Lights the button Enter will press, on the Msg row and on the keyer's first four buttons,
        // which are the same four texts shown twice.
        internal void RefreshEsmHint()
        {
            try
            {
                UpdateVoiceMessageButtonHighlight();
                if (cwKeyboard == null) return;

                cwKeyboard.ShowEsmNext(EsmNextMessage());

                // Ctrl+M switches ESM from over here; the Off / Run / S&P choice on the keyer's own bar
                // must not go on showing the one he has just left.
                cwKeyboard.RefreshEsmChoice();
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE LAST STEP LOGS, WHATEVER THE TEXT SAYS. The supplied TU text carries {LOG} and logs by
        // itself; an operator who writes his own without it would otherwise press Enter, hear TU, and
        // find nothing in the log. "TU and log" is what the last step of ESM IS, so where the text
        // does not do it, this does.
        //
        // EXCEPT WHEN NOTHING WENT OUT. A text refused for an empty macro sends nothing at all, and a
        // QSO logged after a message that was never keyed is a QSO the other station never made.
        private void SendEsmTuAndLog()
        {
            string tu = GetKeyerText(EsmTuMessage) ?? string.Empty;
            bool cw = IsCwModeActive();
            string problem = cw ? DescribeCwMacroProblem(tu) : null;

            _esmStage = EsmStage.Nothing;
            SendEsmMessage(EsmTuMessage);

            if (problem != null) return;            // refused: nothing sent, so nothing logged
            if (cw && CwMacroMarks.CwMacroLogsQso(tu)) return;   // the text logged it itself

            LogQsoFromCwMacro();
        }

        // Ctrl+M, the key N1MM uses for it. Off and on only: it comes back on the side it was last
        // used on, because a man who works S&P does not want Run every time he switches it back.
        private void ToggleEsm()
        {
            Properties.Settings.Default.EsmEnabled = !Properties.Settings.Default.EsmEnabled;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            _esmStage = EsmStage.Nothing;
            RefreshEsmHint();
        }
    }
}
