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
    // Small questions about a CW macro text: does it log the QSO, does it clear the form, does it hold one
    // of the given marks - and the cut numbers of a report (9 sent as N).
    internal static class CwMacroMarks
    {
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

        // DOES THIS MACRO CALL CQ (his request, 2026-12-20: a held key repeats only a CQ). A callsign may hold
        // the letters CQ - CQ7X, 4Z1CQ, CQ/4Z1KD - and that is not a call. So CQ counts only as a word of its
        // own: the {marks} are taken out first, and a word with a digit or a / in it is a callsign, never a
        // CQ. CQCQ, CQDX and CQTEST written in one word do count.
        internal static bool CwMacroCallsCq(string text, string myCall)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string words = Regex.Replace(text, @"\{[^}]*\}", " ");

            // His own callsign goes out as well, also when it is written with a space in it ("4Z1 CQ").
            string mine = (myCall ?? string.Empty).Trim();
            if (mine.IndexOf("CQ", StringComparison.OrdinalIgnoreCase) >= 0 && mine.Any(char.IsDigit))
            {
                string spaced = string.Join(@"\s*", mine.Select(c => Regex.Escape(c.ToString())));
                words = Regex.Replace(words, "(?<![A-Z0-9/])" + spaced + "(?![A-Z0-9])", " ", RegexOptions.IgnoreCase);
            }

            return Regex.IsMatch(words, "(?<![A-Z0-9/])(CQ)+(DX|TEST)?(?![A-Z0-9/])", RegexOptions.IgnoreCase);
        }

        // Logs the QSO, clears the form, changes the macro set or starts a program: sent once, never repeated.
        internal static bool CwMacroDoesMore(string text)
        {
            return CwMacroLogsQso(text) || CwMacroWipesForm(text)
                || MacroFolders.FolderIn(text) != null || MacroPrograms.NamesIn(text).Count > 0;
        }

        internal static bool UsesCwMacro(string text, params string[] marks)
        {
            foreach (string mark in marks)
            {
                if (text.IndexOf(mark, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        // THE MACROS. The same four N1MM leans on hardest, written the way N1MM writes them so a
        // message copied across from there works as it stands:
        //
        //   *  {MYCALL}    your own callsign
        //   !  {CALL}      the callsign in the entry form
        //   #  {EXCHANGE#} the serial number you are sending for this QSO
        //   $  {EXCH}      the rest of your sent exchange
        //   {ZONE}         your own CQ zone
        //   {SENTRST}      the RST you are sending
        //   {GRID}         your own square      {GRIDSQUARE}  his square
        //   {NAME}         his name             {LASTCALL}    the last callsign logged
        //   {LOG}          logs the QSO, the same as pressing Add
        //   {WIPE}         clears the entry form, the same as pressing Clear
        //
        // Both spellings of each, because N1MM's own list gives some of them only one way round:
        // * and {MYCALL} are both N1MM's, ! and # are N1MM's with no long form, and {EXCH} is
        // N1MM's with no short form. The $ is ours, so a man need not type {EXCH} in full, and so is
        // {EXCHANGE#} (his request, 2026-12-12: a lone # is easy to miss).
        //
        // {LOG} IS N1MM'S TOO - "Logs the current contact. Same as the Log It button in the Entry
        // Window" - and it does here what it does there. It keys NOTHING: it is taken out of the
        // text before a character reaches the radio, so TU {LOG} sends TU and logs the contact.
        //
        // WHEN. N1MM runs a macro as the message goes out, not when the keying finishes (that is
        // what its {END} is for), and this follows it: the contact is logged as the button is
        // pressed, while the TU is still on its way. That is the point of it in a contest - the
        // form is clear and the next callsign can be typed into it without waiting for the radio.
        // Nothing on air is affected: the callsign and the exchange were put into the text before
        // any of this, so emptying the form cannot change what is being keyed.
        //
        // A text that is nothing BUT {LOG} is allowed, and logs without transmitting.
        //
        // {CALL} IS NOT QUITE N1MM'S {CALL}. Over there it sends "the previous or uncorrected call"
        // - the call as it stood before you fixed it, for the "sorry, I had you wrong" message.
        // HolyLogger keeps no such thing: there is one callsign in the entry form and that is what
        // {CALL} sends. It is the same in every case except the one N1MM built it for.
        //
        // The last two are read off the contest SEND frame, which only exists while a contest is
        // selected. Outside one there is no serial and no exchange - and rather than key a gap where
        // a number should have been, the send is refused and says why (see DescribeCwMacroProblem).
        //
        // {SENTRSTCUT} - N1MM's macro of the same name: the RST sent with 9 as N, so 599 goes out as
        // 5NN, the way CW operators send it (his request, 2026-11-23). Only 9: an RST has no 0, and
        // N for 9 is the one cut every operator reads.
        internal static string CutNumbers(string rst)
        {
            return (rst ?? string.Empty).Replace('9', 'N');
        }

        // SHORT NUMBERS (his request, 2026-12-12): the tick in CW Macros, CwShortNumbers. With it on, # and
        // {EXCHANGE#} send 0 as T and 9 as N - 003 goes out as TT3 - and {SENTRST} sends what {SENTRSTCUT}
        // always sends. One option over the ordinary macros, not a macro of its own: that is how N1MM and
        // WinWarbler have it. The log keeps the real number. Nothing else is cut: the exchange may hold a
        // square, and callsigns, squares and names must go out as they are.
        internal static string CutSerial(string serial)
        {
            return (serial ?? string.Empty).Replace('0', 'T').Replace('9', 'N');
        }

        // {AR} {BT} {SK} {AS}: the long form of N1MM's + = ] [ (his request, 2026-12-12). The long forms are
        // ours, for the same reason as {EXCHANGE#}: a lone ] says nothing to who reads the macro later. From
        // here on only the sign exists - see CwRadio.SignsForRadio for how each radio is asked for it.
        internal static string SignsFromLongForms(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('{') < 0) return text;
            return text.Replace("{AR}", "+").Replace("{BT}", "=").Replace("{SK}", "]").Replace("{AS}", "[");
        }
    }
}
