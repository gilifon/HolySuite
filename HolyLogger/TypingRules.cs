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
    // What may be typed into the boxes: English letters only, and one line only.
    internal static class TypingRules
    {
        // True only when every character belongs to the Latin script (or is a common digit,
        // space or punctuation symbol). Standard ASCII plus the Latin accented ranges are
        // allowed — so names like "José" or "Müller" pass — while non-Latin scripts such as
        // Hebrew, Cyrillic, Greek, Arabic and CJK are rejected.
        internal static bool IsEnglishOnly(string text)
        {
            if (string.IsNullOrEmpty(text)) return true;
            foreach (char c in text)
            {
                if (!IsAllowedLatinChar(c))
                    return false;
            }
            return true;
        }

        internal static bool IsAllowedLatinChar(char c)
        {
            // Printable ASCII: English letters, digits and common punctuation (U+0020..U+007E).
            if (c >= ' ' && c <= '~') return true;
            // Latin-1 Supplement: accented Western letters (U+00A0..U+00FF).
            if (c >= ' ' && c <= 'ÿ') return true;
            // Latin Extended-A and Extended-B (U+0100..U+024F).
            if (c >= 'Ā' && c <= 'ɏ') return true;
            // Latin Extended Additional (U+1E00..U+1EFF, e.g. Vietnamese letters).
            if (c >= 'Ḁ' && c <= 'ỿ') return true;
            // Everything else - Hebrew, Cyrillic, Greek, Arabic, CJK, etc. - is rejected.
            return false;
        }

        // Pasted text as a single line: every run of breaks, tabs and spaces becomes one space.
        internal static string OneLine(string text)
        {
            var said = new StringBuilder();
            bool gap = false;
            foreach (char c in text ?? string.Empty)
            {
                if (c == '\t' || c == '\r' || c == '\n' || c == ' ') { gap = said.Length > 0; continue; }
                if (gap) { said.Append(' '); gap = false; }
                said.Append(c);
            }
            return said.ToString();
        }
    }
}
