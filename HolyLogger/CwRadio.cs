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
    // What each radio can do for CW, and the text of the CAT command for it: sending typed text, reading
    // and setting the keyer speed, stopping, and the CI-V address of an Icom. Nothing here touches the
    // window or the radio - every function takes the radio's name and gives back an answer, so each one
    // can be tested alone.
    // WHO SETS THE KEYER SPEED (his rule, 2026-12-29): the program does - Options at start, then the wheel - unless
    // he turns the radio's own speed knob; then the knob does.
    //
    // His IC-7610 went back from the 22 it had been sent to exactly 20, twice, with no command for it in the diary.
    // The number behind an Icom's knob stays where the knob was left, and the radio returns to it (see "THE NUMBER
    // FOLLOWS THE RADIO" in CwKeyboardWindow). So a fall straight back to where the knob was LEFT is not a turn of
    // the knob: the program's speed is sent again. Any other number means that he turned it, and is taken.
    internal sealed class CwSpeedKeeper
    {
        internal int Knob;                  // where the radio's knob was left, 0 = not known yet
        private int _ours;                  // the speed the program sent; 0 = the knob has the word
        private bool _everSet;
        private int _putBacks;              // in a row, without the radio ever showing our speed
        private DateTime _setUtc;
        private const int MostPutBacks = 3;                                       // a radio that will not take it is left alone
        private static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);        // an answer on its way may be the old speed

        internal void Set(int wpm, DateTime now)
        {
            _ours = wpm; _setUtc = now; _putBacks = 0; _everSet = true;
        }

        /// <summary>The radio said its speed. Returns the speed that counts; putBack = send that one again.</summary>
        internal int Heard(int wpm, DateTime now, bool knobSpringsBack, out bool putBack)
        {
            putBack = false;
            if (!_everSet) return wpm;                      // may be our own speed from the last run: says nothing of the knob
            if (_ours == 0) { Knob = wpm; return wpm; }
            if (wpm == _ours) { _putBacks = 0; return wpm; }
            if (now - _setUtc < Settle) return _ours;

            // Where the knob was left is not known yet: the first fall is taken to be to there.
            if (knobSpringsBack && (Knob == 0 || wpm == Knob) && _putBacks < MostPutBacks)
            {
                Knob = wpm; _putBacks++; _setUtc = now; putBack = true;
                return _ours;
            }
            _ours = 0; _putBacks = 0; Knob = wpm;
            return wpm;
        }
    }

    internal static class CwRadio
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
        internal static string BuildCwChunkCommand(string rigType, string text)
        {
            if (string.IsNullOrEmpty(text)) return null;

            string safe = SignsForRadio(rigType, CwCharacters(text));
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

        // ── AR, BT, SK AND AS (his request, 2026-12-12) ─────────────────────────────────────────
        //
        // Written in a macro the way N1MM writes them: + is AR, = is BT, ] is SK and [ is AS. Each is ONE
        // Morse sign with no gap inside it, and every maker has its own way of asking for that. From their
        // own CAT manuals:
        //
        //   Icom       + and = are on command 17's list as they stand. "^" sends the letters after it
        //              "with no inter-character space", so SK is ^SK and AS is ^AS.
        //   Kenwood    TS-480, TS-590S/SG, TS-890S, TS-990S: AR is _ , BT is [ , SK is > , AS is < .
        //              The TS-2000's manual has no such table: + and = only.
        //   Elecraft   + and = as they stand, SK is * , AS is % .
        //   Yaesu      The CAT manuals do not say what its memory accepts: + and = go as they always
        //              have, SK and AS are refused (CanSendSkAndAs).
        //
        // From a COM port HolyLogger makes the Morse itself, and all four are in CwSendMonitorWindow.Morse.
        private static readonly string[] KenwoodWithSigns = { "TS480", "TS590", "TS890", "TS990" };

        private static bool KenwoodHasSigns(string rigType)
        {
            string name = (rigType ?? string.Empty).Replace("-", string.Empty).Replace(" ", string.Empty);
            return KenwoodWithSigns.Any(m => name.StartsWith(m, StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsKenwoodName(string rigType)
        {
            return (rigType ?? string.Empty).Trim().StartsWith("TS", StringComparison.OrdinalIgnoreCase);
        }

        // Whether this radio can be asked for SK ( ] ) and AS ( [ ) over CAT.
        internal static bool CanSendSkAndAs(string rigType)
        {
            if (IsKenwoodName(rigType)) return KenwoodHasSigns(rigType);
            return KeyedByKyCommand(rigType) || GetIcomCivAddress(rigType) != null;
        }

        // ── > AND < CHANGE THE SPEED INSIDE A MACRO (his request, 2026-12-13) ────────────────────
        //
        // Each > is one WPM faster from there on and each < one slower: "TU UR 5NN >>>5NN<<<" sends the second
        // 5NN three faster. They are instructions to the program and are never keyed - CwCharacters takes them
        // out of everything built for a radio, where < and > would mean something else (an Elecraft goes into TX
        // TEST on <).
        //
        //   COM port   HolyLogger makes the Morse, so the very next letter is at the new speed (PortCwKeyer).
        //   CAT        the radio's speed command acts at once, on what it is sending now. So the text is cut at
        //              the marks, and the command waits until the radio has finished what came before.
        //
        // IN MACROS ONLY. Typed straight onto the air, a forgotten < would leave the radio at the wrong speed. A
        // macro always ends at the speed it began with: SpeedMarks adds what was forgotten.
        internal static bool IsSpeedMark(char c)
        {
            return c == '<' || c == '>';
        }

        internal static bool HasSpeedMarks(string text)
        {
            return (text ?? string.Empty).IndexOfAny(new[] { '<', '>' }) >= 0;
        }

        internal static string WithoutSpeedMarks(string text)
        {
            return (text ?? string.Empty).Replace("<", string.Empty).Replace(">", string.Empty);
        }

        // How many WPM the marks in this text add up to.
        internal static int SpeedOffset(string text)
        {
            int offset = 0;
            foreach (char c in text ?? string.Empty) offset += c == '>' ? 1 : c == '<' ? -1 : 0;
            return offset;
        }

        // A macro's text made ready. THE MARKED TEXT IS A WORD OF ITS OWN (his request, 2026-12-13): UR>>>5NN<<<TU
        // goes out as three words. The space stands before the marks: between two words is the time there is for
        // changing a radio's speed. And at the end as many marks as it takes to be back where it began.
        internal static string SpeedMarks(string text)
        {
            if (!HasSpeedMarks(text)) return text;
            if (string.IsNullOrWhiteSpace(WithoutSpeedMarks(text))) return string.Empty;

            string all = text.Trim();
            string made = System.Text.RegularExpressions.Regex.Replace(all, @"[<> ]*[<>][<> ]*", m =>
            {
                // One space, however they were written, and none before the first word or after the last. An empty
                // pair (><) is as if it were not there.
                int by = SpeedOffset(m.Value);
                bool space = (by != 0 || m.Value.IndexOf(' ') >= 0) && m.Index > 0 && m.Index + m.Length < all.Length;
                return (space ? " " : string.Empty) + new string(by < 0 ? '<' : '>', Math.Abs(by));
            });
            int left = SpeedOffset(made);
            return made.TrimEnd() + new string(left > 0 ? '<' : '>', Math.Abs(left));
        }

        // {LOG}, {WIPE}, {MACROSET:name} and {RUN:name} do something and send nothing, so they have no place between
        // the marks (his request, 2026-12-13). The first one found there, or null.
        private static readonly System.Text.RegularExpressions.Regex ActionShortcut = new System.Text.RegularExpressions.Regex(
            @"\{(LOG|WIPE|MACROSET:[^}]*|RUN:[^}]*)\}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        internal static string ActionBetweenSpeedMarks(string macro)
        {
            if (!HasSpeedMarks(macro)) return null;
            foreach (System.Text.RegularExpressions.Match m in ActionShortcut.Matches(macro))
                if (SpeedOffset(ActionShortcut.Replace(macro.Substring(0, m.Index), string.Empty)) != 0) return m.Value;
            return null;
        }

        // The text in pieces for a radio on CAT: every run of marks by itself, and between them the text in pieces
        // of one command each.
        internal static List<string> SpeedPieces(string rigType, string text)
        {
            var pieces = new List<string>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text ?? string.Empty, "[<>]+|[^<>]+"))
            {
                List<string> cut = IsSpeedMark(m.Value[0]) ? null : SplitLongCwText(rigType, m.Value);
                if (cut == null) pieces.Add(m.Value); else pieces.AddRange(cut);
            }
            return pieces;
        }

        // When the marks after this text may be acted on, counted from the moment the text was to be finished: into
        // the word gap when it ends with one, a touch after the last letter when it does not, and with nothing
        // more to send there is no hurry at all.
        internal static TimeSpan SpeedChangeAfter(string before, bool moreToSend, double wpm)
        {
            if (!moreToSend) return TimeSpan.FromSeconds(0.3);
            return (before ?? string.Empty).EndsWith(" ", StringComparison.Ordinal)
                 ? TimeSpan.FromSeconds(-3.5 * 1.2 / Math.Max(5, wpm)) : TimeSpan.FromSeconds(0.05);
        }

        // How long a text with marks in it takes, from this speed on.
        internal static double KeyingSeconds(string text, double wpm)
        {
            double[] units = CwSendMonitorWindow.CumulativeUnits(text);
            double seconds = 0;
            for (int i = 0; i < units.Length; i++)
            {
                if (IsSpeedMark(text[i])) wpm += SpeedOffset(text[i].ToString());
                else seconds += (units[i] - (i == 0 ? 0 : units[i - 1])) * 1.2 / Math.Max(5, wpm);
            }
            return seconds;
        }

        // Capitals, and only what may be keyed: space to Z, and the two brackets, which stand after Z.
        internal static string CwCharacters(string text)
        {
            return new string((text ?? string.Empty).ToUpper()
                              .Where(c => ((c >= ' ' && c <= 'Z') || c == '[' || c == ']' || c == '^') && !IsSpeedMark(c)).ToArray());
        }

        // ── ^ JOINS LETTERS (his request, 2026-12-12) ───────────────────────────────────────────
        //
        // ^VE is V and E as one sign, ^SOS the three letters as one: for the signs that have no character of
        // their own. The mark is Icom's. It joins the letters and digits after it, up to the next space (or any
        // other character), and it can be written in a macro and typed in both keyers.
        //
        //   COM port   anything: HolyLogger makes the Morse.
        //   Icom       anything: command 17, "^" is used to transmit a string of characters with no
        //              inter-character space.
        //   Kenwood    TS-480, TS-590, TS-890, TS-990: the eight their manuals list.
        //   Elecraft   the six its manuals list.
        //   Yaesu, TS-2000   AR and BT, as + and =.
        //
        // What a radio cannot join is refused in words (SignTrouble), never sent as separate letters. A sign is
        // looked up by its Morse, not its name: SN and VE are the same sound, and so are SK and VA.
        internal const int MostLettersJoined = 10;

        private static readonly Dictionary<string, char> KenwoodSigns = new Dictionary<string, char>
        {
            { "-...-", '[' }, { ".-.-.", '_' }, { ".-...", '<' }, { "........", '#' },          // BT AR AS HH
            { "...-.-", '>' }, { "-.--.", ']' }, { "-...-.-", '\\' }, { "...-.", '%' }          // SK KN BK SN
        };

        private static readonly Dictionary<string, char> ElecraftSigns = new Dictionary<string, char>
        {
            { "-.--.", '(' }, { ".-.-.", '+' }, { "-...-", '=' },                               // KN AR BT
            { ".-...", '%' }, { "...-.-", '*' }, { "...-.", '!' }                               // AS SK VE
        };

        private static readonly Dictionary<string, char> PlainSigns = new Dictionary<string, char>
        {
            { ".-.-.", '+' }, { "-...-", '=' }                                                  // AR BT
        };

        private static bool CanBeJoined(char c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
        }

        // Where the sign whose ^ stands at `at` ends: the first character after its letters.
        internal static int JoinedEnd(string text, int at)
        {
            int end = at + 1;
            while (end < text.Length && CanBeJoined(text[end])) end++;
            return end;
        }

        // Where the sign that is still being written at the end of the text starts, or -1.
        internal static int OpenSignAt(string text)
        {
            int at = (text ?? string.Empty).LastIndexOf('^');
            return at >= 0 && JoinedEnd(text, at) == text.Length ? at : -1;
        }

        // A text that ends in a sign gets a space, so nothing written after it is joined on.
        internal static string CloseSign(string text)
        {
            return OpenSignAt(text) >= 0 ? text + " " : text;
        }

        // A place to cut the text, moved off a sign: before it, or after it when the sign starts the piece.
        internal static int CutOutsideSigns(string text, int from, int cut)
        {
            if (cut <= from || cut >= text.Length) return cut;
            int at = text.LastIndexOf('^', cut - 1, cut - from);
            if (at < 0) return cut;
            int end = JoinedEnd(text, at);
            return end <= cut ? cut : at > from ? at : end;
        }

        // The text letter by letter, as it is keyed: what it is called and its Morse. " " between words, with no
        // Morse; a sign of several letters is one of them. What has no Morse is left out - and so are the speed
        // marks, unless they are asked for (the COM port's keyer acts on them).
        internal static IEnumerable<KeyValuePair<string, string>> MorseLetters(string text, bool speedMarks = false)
        {
            text = (text ?? string.Empty).ToUpperInvariant();
            for (int i = 0; i < text.Length; i++)
            {
                string pattern;
                if (text[i] == ' ') yield return new KeyValuePair<string, string>(" ", null);
                else if (IsSpeedMark(text[i]))
                {
                    if (speedMarks) yield return new KeyValuePair<string, string>(text[i].ToString(), null);
                }
                else if (text[i] == '^')
                {
                    int end = JoinedEnd(text, i);
                    string letters = text.Substring(i + 1, end - i - 1);
                    if (letters.Length > 0) yield return new KeyValuePair<string, string>("^" + letters, JoinedMorse(letters));
                    i = end - 1;
                }
                else if (CwSendMonitorWindow.TryGetMorse(text[i], out pattern))
                    yield return new KeyValuePair<string, string>(text[i].ToString(), pattern);
            }
        }

        private static string JoinedMorse(string letters)
        {
            var made = new StringBuilder();
            foreach (char c in letters)
            {
                string pattern;
                if (CwSendMonitorWindow.TryGetMorse(c, out pattern)) made.Append(pattern);
            }
            return made.ToString();
        }

        private static Dictionary<string, char> SignsOf(string rigType)
        {
            if (KenwoodHasSigns(rigType)) return KenwoodSigns;
            return !IsKenwoodName(rigType) && KeyedByKyCommand(rigType) ? ElecraftSigns : PlainSigns;
        }

        private static bool JoinsAnything(string rigType)
        {
            return !IsKenwoodName(rigType) && !KeyedByKyCommand(rigType) && GetIcomCivAddress(rigType) != null;
        }

        // The first sign in the text that cannot be sent, in words that follow "cannot be sent: " - and where it
        // stands. Null when all is well. rigType null: no radio to ask (a COM port, or none connected).
        internal static string SignTrouble(string rigType, string text, out int at, out int length)
        {
            at = length = 0;
            text = text ?? string.Empty;
            for (int i = 0; i < text.Length; i++)
            {
                at = i;
                length = 1;
                if (text[i] == '[' || text[i] == ']')
                {
                    if (!string.IsNullOrWhiteSpace(rigType) && !CanSendSkAndAs(rigType))
                        return "this radio cannot send " + ShownSigns(text[i].ToString()) + " over CAT";
                }
                else if (text[i] == '^')
                {
                    int end = JoinedEnd(text, i);
                    string letters = text.Substring(i + 1, end - i - 1);
                    length = end - i;
                    if (letters.Length == 0) return "there are no letters after ^";
                    if (letters.Length > MostLettersJoined) return "^ joins up to " + MostLettersJoined + " letters";
                    if (letters.Length > 1 && !string.IsNullOrWhiteSpace(rigType) && !JoinsAnything(rigType)
                        && !SignsOf(rigType).ContainsKey(JoinedMorse(letters)))
                        return "this radio cannot send " + ShownSigns("^" + letters) + " over CAT";
                    i = end - 1;
                }
            }
            at = length = 0;
            return null;
        }

        // HOW THEY ARE SHOWN (his request, 2026-12-12: "why doesn't he see the text?"): once sent or heard, as
        // <AR> <BT> <SK> <AS> - in the sent list, the "Sends:" lines and the decode window alike, so one sign
        // never has two looks. The box a text is written in keeps the keys he presses. Morse only, never RTTY.
        internal static string ShownSigns(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOfAny(new[] { '+', '=', '[', ']', '^' }) < 0) return text ?? string.Empty;
            // Not inside {...}: a program's or a macro set's name may hold one of them.
            return System.Text.RegularExpressions.Regex.Replace(text, @"\{[^}]*\}|\^[A-Za-z0-9]+|[+=\[\]]",
                m => m.Value == "+" ? "<AR>" : m.Value == "=" ? "<BT>" : m.Value == "]" ? "<SK>" : m.Value == "[" ? "<AS>"
                     : m.Value[0] == '^' ? "<" + m.Value.Substring(1).ToUpperInvariant() + ">" : m.Value);
        }

        // In a keyer's typing box: the four signs by name, and ^VE as it was typed - its letters are still being
        // written, and what is drawn must stay as wide as what stands in the box.
        internal static string ShownInBox(string text)
        {
            return (text ?? string.Empty).Replace("+", "<AR>").Replace("=", "<BT>").Replace("]", "<SK>").Replace("[", "<AS>");
        }

        // THE KEYER'S TYPING BOX SHOWS THEM BY NAME TOO (his request, 2026-12-12), while one character stands in it
        // for each - so typing, Backspace, the chunks and the timing are as they were. The box itself draws no
        // text (what is seen is drawn under it, <AR> and all); it only has to keep its caret, clicks, selection
        // and scrolling on those letters. So in the box's font the four signs are as wide as four letters, the
        // width of "<AR>". Measured: every letter after a sign is exactly in place, and the line no higher.
        internal const int ShownSignCells = 4;

        internal static readonly System.Windows.Media.FontFamily WideSignsFont = MakeWideSignsFont();

        private static System.Windows.Media.FontFamily MakeWideSignsFont()
        {
            var font = new System.Windows.Media.FontFamily { LineSpacing = 1.17, Baseline = 0.91 };   // Consolas's own
            font.FamilyMaps.Add(new System.Windows.Media.FontFamilyMap
                { Unicode = "002B,003D,005B,005D", Target = "Consolas", Scale = ShownSignCells });      // + = [ ]
            font.FamilyMaps.Add(new System.Windows.Media.FontFamilyMap { Unicode = "0000-10FFFF", Target = "Consolas", Scale = 1 });
            return font;
        }

        // How many letters wide a text stands in the box: a sign is as wide as its name.
        internal static int ShownCells(string text)
        {
            int cells = 0;
            foreach (char c in text ?? string.Empty) cells += ShownCells(c);
            return cells;
        }

        internal static int ShownCells(char c)
        {
            return c == '+' || c == '=' || c == '[' || c == ']' ? ShownSignCells : 1;
        }

        // The four signs in the radio's own spelling. A sign it cannot send is left out.
        internal static string SignsForRadio(string rigType, string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOfAny(new[] { '+', '=', '[', ']', '^' }) < 0) return text ?? string.Empty;

            bool kenwood = KenwoodHasSigns(rigType);
            bool elecraft = !IsKenwoodName(rigType) && KeyedByKyCommand(rigType);
            bool icom = !kenwood && !elecraft && GetIcomCivAddress(rigType) != null;

            var made = new StringBuilder(text.Length + 8);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '+') made.Append(kenwood ? '_' : '+');
                else if (c == '=') made.Append(kenwood ? '[' : '=');
                else if (c == ']' || c == '[')
                {
                    bool sk = c == ']';
                    if (kenwood) made.Append(sk ? '>' : '<');
                    else if (elecraft) made.Append(sk ? '*' : '%');
                    else if (icom)
                    {
                        made.Append(sk ? "^SK" : "^AS");
                        // The joining runs on to the next space, so what follows must not touch it.
                        if (i + 1 < text.Length && text[i + 1] != ' ') made.Append(' ');
                    }
                }
                else if (c == '^')
                {
                    int end = JoinedEnd(text, i);
                    string letters = text.Substring(i + 1, end - i - 1);
                    char sign;
                    if (letters.Length == 1) made.Append(letters);
                    else if (letters.Length > 1 && JoinsAnything(rigType))
                    {
                        made.Append('^').Append(letters);
                        if (end < text.Length && text[end] != ' ') made.Append(' ');
                    }
                    else if (letters.Length > 1 && SignsOf(rigType).TryGetValue(JoinedMorse(letters), out sign)) made.Append(sign);
                    i = end - 1;
                }
                else made.Append(c);
            }
            return made.ToString();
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
        internal static bool KeyedByKyCommand(string rigType)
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
        internal static bool IsElecraftK4(string rigType)
        {
            string name = (rigType ?? string.Empty).Trim();
            string model = name.StartsWith("Elecraft", StringComparison.OrdinalIgnoreCase)
                         ? name.Substring("Elecraft".Length).Trim()
                         : name;

            return model.StartsWith("K4", StringComparison.OrdinalIgnoreCase);
        }

        // CAN THIS RADIO BE KEYED AT ALL, by any of the three ways? The gates in front of the keyer
        // and the canned messages ask this and nothing else - which command does the work is the
        // business of whoever builds it.
        internal static bool CanKeyCw(string rigType)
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

        internal const int WpmKenwoodLow = 4,  WpmKenwoodHigh = 60;
        internal const int WpmYaesuLow   = 4,  WpmYaesuHigh   = 60;
        internal const int WpmElecraftLow = 8, WpmElecraftHigh = 50;

        // THE K4 IS NOT THE K3, and its own reference says so:
        //
        //   Elecraft K4 Programmer's Reference, Rev. B12
        //     "KS (Keyer Speed)  SET/RESP format: KSnnn; where nnn is the keyer speed, from 8 to
        //      100 WPM."
        //
        // against the K3S/K3/KX3/KX2 reference, Rev. G5, which reads "nnn is 008-050 (8-50 WPM)".
        // Fifty for a K4 would have thrown away every real speed above it as a misread.
        internal const int WpmElecraftK4High = 100;
        internal const int WpmIcomLow    = 6,  WpmIcomHigh    = 48;

        internal static bool StartsWithAny(string name, params string[] prefixes)
        {
            foreach (string prefix in prefixes)
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;

            return false;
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
        internal static string BuildCwSpeedReadCommand(string rigType, out int replyLength, out string replyEnd)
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

        internal static string BreakInFamily(string rigType)
        {
            string n = System.Text.RegularExpressions.Regex.Replace(rigType ?? string.Empty, "[^A-Za-z0-9]", string.Empty).ToUpperInvariant();
            if (GetIcomCivAddress(rigType) != null && (n.Contains("7300") || n.Contains("7610") || n.Contains("9700"))) return "ICOM";
            if (n.StartsWith("TS990")) return "TS990";
            if (n.StartsWith("TS890")) return "TS890";
            if (n.StartsWith("TS590")) return "TS590";
            if (n.StartsWith("FT891") || n.StartsWith("FT991") || n.StartsWith("FTDX10")) return "YAESU";
            return null;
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
        internal static string BuildCwSpeedCommand(string rigType, int wpm)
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

        // OmniRig hands the reply over as a variant holding bytes, and how that arrives on this side is
        // the marshaller's business - so both shapes are unpacked rather than one of them assumed.
        internal static byte[] ReplyBytes(object reply)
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

        internal static int CwSpeedFromReply(object reply)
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
        internal const int YaesuCwMemory = 5;

        // TWO DIALECTS OF THE SAME COMMAND, both read out of Yaesu's own manuals.
        //
        //   FT-991, FT-991A, FT-891, FTDX10    KY P1 ;      P1 1-5 plays keyer memory 1-5
        //   FTDX101, FT-710                    KY P1 P2 ;   P1 0 = CW TEXT memory, P2 1-5 plays it
        //
        // The newer pair split the memories in two - the TEXT memories, which are the ones KM writes,
        // and the MESSAGE memories recorded from the paddle. P1 = 0 asks for the text side, which is
        // where our writing went.
        internal static readonly string[] YaesuTwoPartKy = { "FTDX101", "FT-710", "FTDX-101" };

        internal static bool IsYaesuKeyer(string rigType)
        {
            string name = (rigType ?? string.Empty).Trim();
            if (name.Length == 0) return false;

            foreach (string known in new[] { "FT-991", "FT991", "FT-891", "FT891",
                                             "FTDX10", "FTDX-10", "FTdx10",
                                             "FTDX101", "FTDX-101", "FT-710", "FT710" })
                if (name.StartsWith(known, StringComparison.OrdinalIgnoreCase)) return true;

            return false;
        }

        internal static bool YaesuNeedsTwoPartKy(string rigType)
        {
            string name = (rigType ?? string.Empty).Trim();
            foreach (string two in YaesuTwoPartKy)
                if (name.StartsWith(two, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // The two commands, in the order they must go. Null when this radio is not one of them.
        internal static string[] BuildYaesuCwCommands(string rigType, string text)
        {
            if (!IsYaesuKeyer(rigType)) return null;

            string safe = SignsForRadio(rigType, CwCharacters(text));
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
        internal const int KyTextLimit = 24;
        internal const int IcomCwTextLimit = 30;
        internal const int YaesuMemoryLimit = 50;   // KM: "Message Characters (up to 50 characters)"

        // How much one command may carry. Under every radio's real buffer on purpose: the pacing keeps
        // the radio busy anyway, and a short chunk is a short wait between typing and hearing it.
        internal static int CwChunkSizeFor(string rigType)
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
        internal static readonly string[] IcomWithoutCwCommand = { "IC718", "IC7200" };

        // The address to key this Icom at, or null when it is one of the radios above. Every CW
        // path asks this rather than GetIcomCivAddress, so the refusal cannot be forgotten in one
        // place and remembered in another.
        internal static string IcomCwAddress(string rigType)
        {
            string key = RadioName.VoiceModelKey(rigType);
            if (key.Length > 0 && IcomWithoutCwCommand.Any(m => key.StartsWith(m, StringComparison.Ordinal)))
                return null;

            return GetIcomCivAddress(rigType);
        }

        internal static string BuildCwSendCommand(string rigType, string text)
        {
            // The same one test the keyer uses, so the two cannot come to disagree about which radios
            // can be keyed. It used to be three prefix checks here and three more there, and the
            // Elecraft one was wrong in both.
            if (KeyedByKyCommand(rigType))
            {
                string safe = SignsForRadio(rigType, CwCharacters(text));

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
                string safe = SignsForRadio(rigType, CwCharacters(text));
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
        internal static string BuildCwStopCommand(string rigType)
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
        internal static readonly Dictionary<string, string> CivAddressFromRigFile =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // WHY THE RIG FILE COULD NOT BE READ, for the message that has to tell him. Empty when it was
        // read, or when the built-in table answered and nobody needs to hear about it.
        internal static string _rigFileTrouble;

        internal static string RigFileTrouble { get { return _rigFileTrouble; } }

        internal static string OmniRigRigsFolder()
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
        internal static string CivAddressInRigFile(string rigType)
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

        internal static bool IsHexPair(string two)
        {
            if (two == null || two.Length != 2) return false;
            foreach (char c in two)
                if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'))) return false;
            return true;
        }

        internal static readonly Dictionary<string, string> IcomCivAddresses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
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
        internal static readonly string[] OmniRigVariantSuffixes = { "-DATA", "-D", " DATA" };

        internal static string GetIcomCivAddress(string rigType)
        {
            string name = (rigType ?? string.Empty).Trim();
            if (name.Length == 0) return null;
            if (Hamlib.InUse) return Hamlib.AddressOf(name);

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

        internal static bool CwByPortSetting()
        {
            try
            {
                return string.Equals(Properties.Settings.Default.CwVia, "PORT", StringComparison.OrdinalIgnoreCase)
                       && !string.IsNullOrWhiteSpace(Properties.Settings.Default.CwKeyPort);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        // Null when the text fits in one command; otherwise the pieces, in order.
        internal static List<string> SplitLongCwText(string rigType, string text)
        {
            string safe = CwCharacters(text);
            int oneCommand = CwRadio.KeyedByKyCommand(rigType) ? CwRadio.KyTextLimit
                           : CwRadio.IcomCwAddress(rigType) != null ? CwRadio.IcomCwTextLimit - 1   // the 00 byte counts
                           : int.MaxValue;
            // Counted as the radio gets it: an Icom's ] is three characters, ^SK.
            if (SignsForRadio(rigType, safe).Length <= oneCommand) return null;

            int size = CwRadio.CwChunkSizeFor(rigType);
            var pieces = new List<string>();
            int pos = 0;
            while (pos < safe.Length)
            {
                int take = Math.Min(size, safe.Length - pos);
                if (take == size && pos + take < safe.Length)
                {
                    int lastSpace = safe.LastIndexOf(' ', pos + take - 1, take);
                    if (lastSpace > pos) take = lastSpace - pos + 1;
                }
                take = CutOutsideSigns(safe, pos, pos + take) - pos;
                pieces.Add(safe.Substring(pos, take));
                pos += take;
            }
            return pieces;
        }

        internal static TimeSpan CwKeyingTime(string text, double wpm)
        {
            if (wpm < 5) wpm = 5;
            return TimeSpan.FromSeconds(CwSendMonitorWindow.ComputeTotalUnits(text) * 1.2 / wpm);
        }
    }
}
