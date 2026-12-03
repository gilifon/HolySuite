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
        internal string ExpandCwMacros(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;

            // {MACROSET:name} first: never keyed, and its name must not be read as other macros.
            text = MacroFolders.WithoutFolderMarks(text);

            return text
                .Replace("{MYCALL}", MyCallForMacro())
                .Replace("{CALL}", HisCallForMacro())
                .Replace("{EXCH}", SentExchangeForMacro())
                .Replace("*", MyCallForMacro())
                .Replace("!", HisCallForMacro())
                .Replace("#", SentSerialForMacro())
                .Replace("$", SentExchangeForMacro())
                .Replace("{ZONE}", MyZoneForMacro())
                .Replace("{SENTRSTCUT}", CutNumbers(SentRstForMacro()))
                .Replace("{SENTRST}", SentRstForMacro())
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
            new System.Text.RegularExpressions.Regex(@"\{[A-Za-z]+(?::[^}]*)?\}|[*!#$]");

        private static readonly Brush SentTextBrush = MakeSentTextBrush();

        private static Brush MakeSentTextBrush()
        {
            var b = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0));
            b.Freeze();
            return b;
        }

        internal static void AddCwMacroSends(System.Windows.Documents.InlineCollection into, string text, Func<string, string> expand)
        {
            if (into == null || string.IsNullOrEmpty(text)) return;

            Action<string> sent = s =>
            {
                if (s.Length > 0)
                    into.Add(new System.Windows.Documents.Run(s) { FontWeight = FontWeights.Bold, Foreground = SentTextBrush });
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

        // Whether this text asks for the QSO to be logged. Read off the STORED text, before the
        // expansion above has taken the mark out of it.
        internal static bool CwMacroLogsQso(string text)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf("{LOG}", StringComparison.Ordinal) >= 0;
        }

        // Whether this text asks for the entry form to be cleared. Read off the STORED text, like
        // {LOG} above, before the expansion has taken the mark out of it.
        internal static bool CwMacroWipesForm(string text)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf("{WIPE}", StringComparison.Ordinal) >= 0;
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
        private void RunCwMacroActions(bool logsQso, bool wipesForm, string folder = null)
        {
            if (logsQso) LogQsoFromCwMacro();
            else if (wipesForm) WipeFormFromCwMacro();

            // {MACROSET:name} last: the text has gone out from the folder it was written in.
            if (!string.IsNullOrEmpty(folder)) ActivateMacroFolder(folder);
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
        internal string ExpandCwMacrosForPreview(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;

            string folder = MacroFolders.FolderIn(text);
            text = MacroFolders.WithoutFolderMarks(text);
            if (folder != null) text = text.TrimEnd() + " [makes macro set " + folder + " active]";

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

            return text
                .Replace("{MYCALL}", mine)
                .Replace("{CALL}", his)
                .Replace("{EXCH}", exchange)
                .Replace("{ZONE}", zone)
                .Replace("{SENTRSTCUT}", rst.StartsWith("[") ? rst : CutNumbers(rst))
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
        // the exchange itself; otherwise it comes from the country file, by the Station Callsign.
        private string MyZoneForMacro()
        {
            string typed = (Properties.Settings.Default.ContestMyZoneOverride ?? string.Empty).Trim();
            if (typed.Length > 0) return typed;

            try
            {
                var d = rem != null ? rem.GetDXCC(MyCallForMacro()) : null;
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

        // Names the FIRST macro in the text that has nothing to put there, in words the operator can
        // act on. Null when everything the message asks for can be supplied.
        internal string DescribeCwMacroProblem(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;

            if (UsesCwMacro(text, "*", "{MYCALL}") && MyCallForMacro().Length == 0)
                return "your own callsign is empty";

            if (UsesCwMacro(text, "!", "{CALL}") && HisCallForMacro().Length == 0)
                return "there is no callsign in the entry form";

            if (UsesCwMacro(text, "#") && SentSerialForMacro().Length == 0)
                return "there is no serial number to send - turn contest mode on";

            if (UsesCwMacro(text, "$", "{EXCH}") && SentExchangeForMacro().Length == 0)
                return "there is no sent exchange - turn contest mode on";

            if (UsesCwMacro(text, "{ZONE}") && MyZoneForMacro().Length == 0)
                return "your Station Callsign has no CQ zone in the country file";

            if (UsesCwMacro(text, "{SENTRST}", "{SENTRSTCUT}") && SentRstForMacro().Length == 0)
                return "the RST you are sending is empty";

            if (UsesCwMacro(text, "{GRID}") && MyGridForMacro().Length == 0)
                return "your My Locator is empty";

            if (UsesCwMacro(text, "{GRIDSQUARE}") && HisGridForMacro().Length == 0)
                return "there is no DX Locator in the entry form";

            if (UsesCwMacro(text, "{NAME}") && HisNameForMacro().Length == 0)
                return "there is no Name in the entry form";

            if (UsesCwMacro(text, "{LASTCALL}") && LastCallForMacro().Length == 0)
                return "no QSO has been logged yet";

            // {MACROSET:name} for a folder that is not there - said by name, before anything goes out.
            string folder = MacroFolders.FolderIn(text);
            if (folder != null && MacroFolders.Load().Find(folder) == null)
                return "there is no macro set called \"" + folder + "\"";

            // A set this contest does not use (Contest Settings > Macros, his request 2026-12-03).
            if (folder != null && !Contests.ContestMacroSets.IsAllowed(folder))
                return "this contest does not use the macro set \"" + folder + "\"";

            return null;
        }

        private static bool UsesCwMacro(string text, params string[] marks)
        {
            foreach (string mark in marks)
            {
                if (text.IndexOf(mark, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }
    }
}
