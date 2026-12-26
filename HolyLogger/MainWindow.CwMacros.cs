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
    // CW macros: turning {MYCALL}, {HISCALL} and the others into the text that is sent.
    public partial class MainWindow
    {
        // What the CW key sends: numbers short if the Short numbers tick is on (CwMacroMarks.CutSerial).
        internal string ExpandCwMacros(string text)
        {
            // > and < only here: not in RTTY, and not in what a {RUN} program is given.
            return CwRadio.SpeedMarks(ExpandMacros(text, Properties.Settings.Default.CwShortNumbers));
        }

        // shortNumbers is false for whatever is not CW - RTTY, and the arguments of a {RUN} program.
        internal string ExpandMacros(string text, bool shortNumbers)
        {
            if (string.IsNullOrEmpty(text)) return text;

            string serial = SentSerialForMacro();
            string rst = SentRstForMacro();
            string rstCut = CwMacroMarks.CutNumbers(rst);
            if (shortNumbers)
            {
                serial = CwMacroMarks.CutSerial(serial);
                rst = rstCut;
            }

            // {MACROSET:name} first: never keyed, and its name must not be read as other macros.
            text = MacroFolders.WithoutFolderMarks(text);

            // {RUN:name} the same: it starts a program, it is never keyed (see MacroPrograms).
            text = MacroPrograms.WithoutRunMarks(text);

            text = CwMacroMarks.SignsFromLongForms(text);   // {AR} is +, and so on

            text = text
                .Replace("{MYCALL}", MyCallForMacro())
                .Replace("{CALL}", HisCallForMacro())
                .Replace("{EXCH}", SentExchangeForMacro())
                .Replace("{EXCHANGE#}", serial)   // before the # below, which is inside it
                .Replace("*", MyCallForMacro())
                .Replace("!", HisCallForMacro())
                .Replace("#", serial)
                .Replace("$", SentExchangeForMacro());

            // Only when it is asked for: the zone needs the country files, and the first to ask waits for them.
            if (text.Contains("{ZONE}")) text = text.Replace("{ZONE}", MyZoneForMacro());

            return text
                .Replace("{SENTRSTCUT}", rstCut)
                .Replace("{SENTRST}", rst)
                .Replace("{GRIDSQUARE}", HisGridForMacro())
                .Replace("{GRID}", MyGridForMacro())
                .Replace("{NAME}", HisNameForMacro())
                .Replace("{LASTCALL}", LastCallForMacro())

                // Never keyed - they are instructions to the program, not to the radio.
                .Replace("{LOG}", string.Empty)
                .Replace("{WIPE}", string.Empty);
        }

        // -- WHAT A MACRO KEY WILL SEND, FOR ITS TOOLTIP (his request, 2026-12-01) -------------------------
        //
        // The text as it would go out if pressed now: everything that will be keyed in BOLD BLUE - the plain
        // words and every shortcut that has a value at this moment (his callsign, the callsign typed in the
        // form, the RST...). A shortcut with nothing behind it yet - no callsign typed, no exchange outside a
        // contest - and the ones that key nothing ({LOG}, {WIPE}, {MACROSET:name}) stay as their shortcut,
        // in plain black. `expand` is ExpandCwMacros (the keyer holds it as a delegate), asked one shortcut
        // at a time, so this can never disagree with what is really sent.
        private static readonly System.Text.RegularExpressions.Regex CwMacroToken =
            new System.Text.RegularExpressions.Regex(@"\{[A-Za-z]+#?(?::[^}]*)?\}|[*!#$]");

        private static readonly Brush SentTextBrush = MakeSentTextBrush();

        private static Brush MakeSentTextBrush()
        {
            var b = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0));
            b.Freeze();
            return b;
        }

        internal static void AddCwMacroSends(System.Windows.Documents.InlineCollection into, string text, Func<string, string> expand,
                                             bool rtty = false)
        {
            if (into == null || string.IsNullOrEmpty(text)) return;

            Action<string> sent = s =>
            {
                if (s.Length > 0)
                    into.Add(new System.Windows.Documents.Run(rtty ? s : CwRadio.ShownSigns(s)) { FontWeight = FontWeights.Bold, Foreground = SentTextBrush });
            };

            int at = 0;
            foreach (System.Text.RegularExpressions.Match m in CwMacroToken.Matches(text))
            {
                sent(text.Substring(at, m.Index - at));
                string value = expand != null ? (expand(m.Value) ?? string.Empty) : string.Empty;
                if (value.Trim().Length > 0) sent(value);
                else into.Add(new System.Windows.Documents.Run(m.Value) { Foreground = Brushes.Black });
                at = m.Index + m.Length;
            }
            sent(text.Substring(at));
        }

        // The Add button, reached from a message. Everything Add does it still does - the checks, the
        // warnings, the entry form emptied afterwards - because a QSO logged from a macro is not a
        // second kind of QSO.
        internal void LogQsoFromCwMacro()
        {
            AddQsoFrom("a CW message carrying {LOG}");
        }

        // {WIPE} - the Clear button, reached from a message. N1MM has it too, and it does here what
        // it does there: empties the entry form so the next callsign can be typed into it.
        internal void WipeFormFromCwMacro()
        {
            ClearBtn_Click(null, null);
        }

        // WHAT A MESSAGE ASKS THE PROGRAM TO DO, once the keying is under way.
        //
        // LOG WINS OVER WIPE, rather than both running. Add clears the form itself when it succeeds -
        // and when it FAILS it deliberately leaves the form exactly as it was typed, so the operator
        // can press Add again instead of retyping a callsign, a time, a band and a mode. A {WIPE}
        // running after a refused {LOG} would empty the very thing that was kept for him.
        private void RunCwMacroActions(bool logsQso, bool wipesForm, string folder = null, string programsFrom = null)
        {
            // {RUN:name} FIRST, while the form still holds the QSO - {LOG} empties it, and the
            // program's {CALL} must be the callsign that was being worked.
            RunMacroPrograms(programsFrom);

            if (logsQso) LogQsoFromCwMacro();
            else if (wipesForm) WipeFormFromCwMacro();

            // {MACROSET:name} last: the text has gone out from the folder it was written in.
            if (!string.IsNullOrEmpty(folder)) ActivateMacroFolder(folder);

            PutCursorInDxCallsign();
        }

        // AFTER ANY MACRO - AND ANY SSB VOICE MESSAGE - THE CURSOR IS IN THE DX CALLSIGN BOX (his request, 2026-12-11), to the right
        // of whatever is written there - the next thing he types is a callsign. From the main window
        // and from the keyer alike (CwKeyboardWindow.MacroPressed). It used to stay wherever the press
        // left it: on the Msg button after a click, in the keyer's row after a keyer button.
        //
        // Posted, not done here: {LOG} and {WIPE} have just run the Add and Clear buttons, and this
        // must be the last word on where the cursor is.
        internal void PutCursorInDxCallsign()
        {
            // Not for a message repeating by itself: nobody pressed anything, and the cursor would jump out
            // of the box he is typing in every few seconds - see MainWindow.MsgRepeat.
            if (MsgSentAgainByItself) return;
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (TB_DXCallsign == null || !TB_DXCallsign.IsEnabled || !TB_DXCallsign.IsVisible) return;

                        // Only when the keyboard is with HolyLogger now: a macro must not pull the
                        // program in front of another one he has moved to.
                        bool ours = false;
                        foreach (Window w in Application.Current.Windows) if (w.IsActive) { ours = true; break; }
                        if (!ours) return;

                        if (!IsActive) Activate();   // the press was in the keyer: the keys come back here
                        TB_DXCallsign.Focus();
                        System.Windows.Input.Keyboard.Focus(TB_DXCallsign);
                        TB_DXCallsign.CaretIndex = (TB_DXCallsign.Text ?? string.Empty).Length;
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }), System.Windows.Threading.DispatcherPriority.Input);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // {RUN:name} - starts each program the stored text names, its arguments filled in from the form
        // with the same values the macro text gets. Checked before anything went out (see
        // DescribeCwMacroProblem), so what is left to go wrong here is Windows refusing to start it.
        internal void RunMacroPrograms(string storedText)
        {
            var names = MacroPrograms.NamesIn(storedText);
            if (names.Count == 0) return;
            try
            {
                var all = MacroPrograms.Load();
                foreach (string name in names)
                {
                    var p = MacroPrograms.Find(all, name);
                    if (p == null) continue;
                    string args = MacroPrograms.FillArguments(p.Arguments, s => (ExpandMacros(s, false) ?? string.Empty).Trim());
                    string why = MacroPrograms.Start(p, args);
                    if (why != null) HolyMessageBox.ShowWarning(why, "Program", this);
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE {MACROSET:name} MACRO, and anything else that makes a folder active: the folder goes into
        // the settings (MacroFolders.Activate), and everything showing macros is redrawn from them.
        internal void ActivateMacroFolder(string name)
        {
            try
            {
                if (!MacroFolders.Activate(name)) return;
                UpdateMessageButtonLabels();
                if (cwKeyboard != null) { cwKeyboard.ReloadButtonTexts(); cwKeyboard.RefreshFolderName(); }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The same expansion, but with a name in place of anything that has nothing behind it yet,
        // so a message can be read while it is being written.
        internal string ExpandCwMacrosForPreview(string text, bool rtty = false)
        {
            if (string.IsNullOrEmpty(text)) return text;

            // FIRST, before anything is said in [ ] below: those brackets are ours, not the AS and SK signs.
            if (!rtty) text = CwRadio.ShownSigns(CwMacroMarks.SignsFromLongForms(text));

            string folder = MacroFolders.FolderIn(text);
            text = MacroFolders.WithoutFolderMarks(text);
            if (folder != null) text = text.TrimEnd() + " [makes macro set " + folder + " active]";
            text = MacroPrograms.RunMarksSaid(text);

            string mine = MyCallForMacro();
            string his = HisCallForMacro();
            string serial = SentSerialForMacro();
            string exchange = SentExchangeForMacro();
            string zone = MyZoneForMacro();
            string rst = SentRstForMacro();
            string myGrid = MyGridForMacro();
            string hisGrid = HisGridForMacro();
            string name = HisNameForMacro();
            string lastCall = LastCallForMacro();

            if (mine.Length == 0) mine = "[Station Callsign]";
            if (his.Length == 0) his = "[DX Callsign]";
            if (serial.Length == 0) serial = "[serial]";
            if (exchange.Length == 0) exchange = "[exchange]";
            if (zone.Length == 0) zone = "[zone]";
            if (rst.Length == 0) rst = "[RST sent]";
            if (myGrid.Length == 0) myGrid = "[My Locator]";
            if (hisGrid.Length == 0) hisGrid = "[DX Locator]";
            if (name.Length == 0) name = "[Name]";
            if (lastCall.Length == 0) lastCall = "[last callsign]";

            string rstCut = rst.StartsWith("[") ? rst : CwMacroMarks.CutNumbers(rst);
            if (Properties.Settings.Default.CwShortNumbers)
            {
                if (!serial.StartsWith("[")) serial = CwMacroMarks.CutSerial(serial);
                rst = rstCut;
            }

            return text
                .Replace("{MYCALL}", mine)
                .Replace("{CALL}", his)
                .Replace("{EXCH}", exchange)
                .Replace("{EXCHANGE#}", serial)
                .Replace("{ZONE}", zone)
                .Replace("{SENTRSTCUT}", rstCut)
                .Replace("{SENTRST}", rst)
                .Replace("{GRIDSQUARE}", hisGrid)
                .Replace("{GRID}", myGrid)
                .Replace("{NAME}", name)
                .Replace("{LASTCALL}", lastCall)
                .Replace("*", mine)
                .Replace("!", his)
                .Replace("#", serial)
                .Replace("$", exchange)

                // Said rather than sent, so the line reads as what will happen: TU [logs the QSO].
                .Replace("{LOG}", "[logs the QSO]")
                .Replace("{WIPE}", "[clears the form]");
        }

        private string MyCallForMacro()
        {
            return TB_MyCallsign != null ? (TB_MyCallsign.Text ?? string.Empty).Trim() : string.Empty;
        }

        private string HisCallForMacro()
        {
            return TB_DXCallsign != null ? (TB_DXCallsign.Text ?? string.Empty).Trim() : string.Empty;
        }

        // The serial cell of the SEND frame. Null when contest mode is off - the frame is not built.
        private string SentSerialForMacro()
        {
            if (_contestSendSerialBox == null) return string.Empty;
            return (_contestSendSerialBox.Text ?? string.Empty).Trim();
        }

        // Every field of the sent exchange, in the order the frame shows them, separated by a space.
        // RST is not among them - it has its own cell and its own place in a message.
        private string SentExchangeForMacro()
        {
            if (_contestSendBoxes == null || _contestSendBoxes.Count == 0) return string.Empty;

            var parts = _contestSendBoxes
                .Select(b => b != null ? (b.Text ?? string.Empty).Trim() : string.Empty)
                .Where(t => t.Length > 0);

            return string.Join(" ", parts);
        }

        // {ZONE} - your own CQ zone. NOT one of N1MM's: over there the zone rides inside {EXCH}, and
        // there is no macro for it on its own. It is here because half of what a CQ WW message says is
        // the zone, and because the zone is known from the callsign whether a contest is running or
        // not - so 5NN {ZONE} keys correctly with no contest selected, which {EXCH} cannot do.
        //
        // The number the operator typed over the contest bar's zone cell wins, exactly as it does for
        // the exchange itself; otherwise it comes from the country rules, by the Station Callsign.
        private string MyZoneForMacro()
        {
            string typed = (Properties.Settings.Default.ContestMyZoneOverride ?? string.Empty).Trim();
            if (typed.Length > 0) return typed;

            try
            {
                var d = MyStationEntity(MyCallForMacro());
                if (d != null && d.CqZone > 0) return d.CqZone.ToString(CultureInfo.InvariantCulture);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            return string.Empty;
        }

        // {SENTRST} - the RST you are sending, as it stands in the RST-S box. N1MM's own macro, and
        // the reason a message copied from there reads "{SENTRST} {EXCH}" rather than "5NN".
        private string SentRstForMacro()
        {
            return RstForLog(TB_RSTSent);
        }

        // {GRID} - your own square, from My Locator. N1MM takes it from Station Info; here it is the
        // same box the log is written from.
        private string MyGridForMacro()
        {
            return TB_MyLocator != null ? (TB_MyLocator.Text ?? string.Empty).Trim() : string.Empty;
        }

        // {GRIDSQUARE} - HIS square, from the DX Locator box of the entry form. The two are easy to
        // confuse, so they are named here exactly as N1MM names them: {GRID} is mine, {GRIDSQUARE} is
        // the one I am working.
        private string HisGridForMacro()
        {
            return TB_DXLocator != null ? (TB_DXLocator.Text ?? string.Empty).Trim() : string.Empty;
        }

        // {NAME} - his name, from the entry form (filled by hand or by the QRZ lookup).
        private string HisNameForMacro()
        {
            return TB_DX_Name != null ? (TB_DX_Name.Text ?? string.Empty).Trim() : string.Empty;
        }

        // {LASTCALL} - the callsign of the last QSO logged, for the "QSO B4" answer. The QSO this
        // program logged itself if there has been one this session; otherwise the newest in the log,
        // which is the first row of the collection (loaded date DESC, time DESC).
        private string LastCallForMacro()
        {
            try
            {
                if (LastQSO != null && !string.IsNullOrWhiteSpace(LastQSO.DXCall))
                    return LastQSO.DXCall.Trim();

                var newest = Qsos != null ? Qsos.FirstOrDefault() : null;
                if (newest != null && !string.IsNullOrWhiteSpace(newest.DXCall))
                    return newest.DXCall.Trim();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            return string.Empty;
        }

        // True with no radio known too: there is nothing to refuse for then.
        internal bool CanSendSkAndAsNow()
        {
            if (CwByPort) return true;
            string rigType = NormalizeRigType(Rig != null ? Rig.RigType : null);
            return string.IsNullOrWhiteSpace(rigType) || CwRadio.CanSendSkAndAs(rigType);
        }

        // Why the radio there is now cannot send a sign in this text - null when it can, or when there is no radio
        // to ask. From a COM port every sign can be sent.
        internal string SignTroubleNow(string text, out int at, out int length)
        {
            string rigType = CwByPort ? null : NormalizeRigType(Rig != null ? Rig.RigType : null);
            return CwRadio.SignTrouble(rigType, text, out at, out length);
        }

        // The radio whose CAT commands send the CW - null when a COM port does, or when no radio is known.
        internal string CwRigOverCat()
        {
            if (CwByPort) return null;
            string rigType = NormalizeRigType(Rig != null ? Rig.RigType : null);
            return string.IsNullOrWhiteSpace(rigType) ? null : rigType;
        }

        // A RADIO CHOSEN, in Options > General or in OmniRig's own window: every macro it cannot send, said now and
        // not with a station waiting (his request, 2026-12-12). See MacroSignCheck.
        internal void TellOfMacrosThisRigCannotSend(string rigType, Window owner)
        {
            try
            {
                if (CwByPort) return;
                string rig = NormalizeRigType(rigType);
                var book = MacroFolders.Load();
                var active = book.Find(book.Active);
                if (active != null) active.Values = MacroFolders.Snapshot();     // the settings are newer than the book
                MacroSignCheck.Tell(MacroSignCheck.InSets(book, rig), rig, owner ?? this);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The same for one macro as it is stored.
        internal string SignTroubleInMacro(string macro)
        {
            int at, length;
            return SignTroubleNow(CwMacroMarks.SignsFromLongForms(
                MacroPrograms.WithoutRunMarks(MacroFolders.WithoutFolderMarks(macro ?? string.Empty))), out at, out length);
        }

        // Names the FIRST macro in the text that has nothing to put there, in words the operator can
        // act on. Null when everything the message asks for can be supplied.
        internal string DescribeCwMacroProblem(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;

            if (CwMacroMarks.UsesCwMacro(text, "*", "{MYCALL}") && MyCallForMacro().Length == 0)
                return "your own callsign is empty";

            if (CwMacroMarks.UsesCwMacro(text, "!", "{CALL}") && HisCallForMacro().Length == 0)
                return "there is no callsign in the entry form";

            if (CwMacroMarks.UsesCwMacro(text, "#", "{EXCHANGE#}") && SentSerialForMacro().Length == 0)
                return "there is no serial number to send - turn contest mode on";

            if (CwMacroMarks.UsesCwMacro(text, "$", "{EXCH}") && SentExchangeForMacro().Length == 0)
                return "there is no sent exchange - turn contest mode on";

            if (CwMacroMarks.UsesCwMacro(text, "{ZONE}") && MyZoneForMacro().Length == 0)
                return "your Station Callsign has no CQ zone in the country file";

            if (CwMacroMarks.UsesCwMacro(text, "{SENTRST}", "{SENTRSTCUT}") && SentRstForMacro().Length == 0)
                return "the RST you are sending is empty";

            if (CwMacroMarks.UsesCwMacro(text, "{GRID}") && MyGridForMacro().Length == 0)
                return "your My Locator is empty";

            if (CwMacroMarks.UsesCwMacro(text, "{GRIDSQUARE}") && HisGridForMacro().Length == 0)
                return "there is no DX Locator in the entry form";

            if (CwMacroMarks.UsesCwMacro(text, "{NAME}") && HisNameForMacro().Length == 0)
                return "there is no Name in the entry form";

            if (CwMacroMarks.UsesCwMacro(text, "{LASTCALL}") && LastCallForMacro().Length == 0)
                return "no QSO has been logged yet";

            // ] (SK) and [ (AS) on a radio whose CAT cannot ask for them. From a COM port all can.
            // And a ^ sign it cannot join.
            if (IsCwModeActive())
            {
                string sign = SignTroubleInMacro(text);
                if (sign != null) return sign;
            }

            // {MACROSET:name} for a folder that is not there - said by name, before anything goes out.
            string folder = MacroFolders.FolderIn(text);
            if (folder != null && MacroFolders.Load().Find(folder) == null)
                return "there is no macro set called \"" + folder + "\"";

            // A set this contest does not use (Contest Settings > Macros, his request 2026-12-03).
            if (folder != null && !Contests.ContestMacroSets.IsAllowed(folder))
                return "this contest does not use the macro set \"" + folder + "\"";

            // {RUN:name}: a program that is not in the list or not on the disk, or a shortcut in its
            // arguments with nothing behind it - each said the same way as in the text.
            string programProblem = MacroPrograms.ProblemWith(text, DescribeCwMacroProblem);
            if (programProblem != null) return programProblem;

            return null;
        }
    }
}
