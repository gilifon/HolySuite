using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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
using System.Windows.Documents;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Windows.Controls.Primitives;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using System.Data.SQLite;

namespace HolyLogger
{
    // Reading what a radio answers: one value out of an Icom answer, the number in a Kenwood or Yaesu
    // answer, and small helpers of the same kind. Also one command out of OmniRig's rig file.
    internal static class RadioAnswers
    {
        // The answer FE FE E0 <radio> 1A 05 i1 i2 dd FD - E0 in the TO place tells it from the echo.
        internal static Func<byte[], int> IcomValueOf(string item)
        {
            string[] two = item.Split(' ');
            byte i1 = Convert.ToByte(two[0], 16), i2 = Convert.ToByte(two[1], 16);
            return b =>
            {
                for (int i = 0; i + 9 < b.Length; i++)
                    if (b[i] == 0xFE && b[i + 1] == 0xFE && b[i + 2] == 0xE0 && b[i + 4] == 0x1A && b[i + 5] == 0x05
                        && b[i + 6] == i1 && b[i + 7] == i2 && b[i + 9] == 0xFD)
                        return b[i + 8];
                return -1;
            };
        }

        // The number written after `prefix` and before ";" in a Kenwood answer, or -1.
        internal static Func<byte[], int> AsciiNumberAfter(string prefix)
        {
            var pattern = new System.Text.RegularExpressions.Regex(System.Text.RegularExpressions.Regex.Escape(prefix) + @"(\d+);");
            return b =>
            {
                var m = pattern.Match(System.Text.Encoding.ASCII.GetString(b));
                int value;
                return m.Success && int.TryParse(m.Groups[1].Value, out value) ? value : -1;
            };
        }

        // TS590 / TS890 / TS990 / FTDX / FT991, or null for a radio whose guide was not read for this.
        internal static string AsciiFilterFamily(string rigType)
        {
            string n = System.Text.RegularExpressions.Regex.Replace(rigType ?? string.Empty, "[^A-Za-z0-9]", string.Empty).ToUpperInvariant();
            if (n.StartsWith("TS590")) return "TS590";
            if (n.StartsWith("TS890")) return "TS890";
            if (n.StartsWith("TS990")) return "TS990";
            if (n.StartsWith("FTDX10")) return "FTDX";      // FTDX10 and FTDX101 alike
            if (n.StartsWith("FT991") || n.StartsWith("FT891")) return "FT991";
            return null;
        }

        // Two decimal digits in one byte, or -1 when it is not that.
        internal static int Bcd(byte value)
        {
            int high = value >> 4, low = value & 0x0F;
            return high > 9 || low > 9 ? -1 : high * 10 + low;
        }

        // The value in an Icom answer FE FE E0 <radio> <cmd and item bytes> <value> FD - E0 in the TO place
        // tells it from the echo. For any command form, not only 1A 05 <two bytes>.
        internal static Func<byte[], int> IcomValueAfter(string cmdAndItem)
        {
            string[] parts = cmdAndItem.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var want = new byte[parts.Length];
            for (int k = 0; k < parts.Length; k++) want[k] = Convert.ToByte(parts[k], 16);
            return b =>
            {
                for (int i = 0; i + 5 + want.Length < b.Length; i++)
                {
                    if (b[i] != 0xFE || b[i + 1] != 0xFE || b[i + 2] != 0xE0) continue;
                    bool same = true;
                    for (int k = 0; k < want.Length && same; k++) same = b[i + 4 + k] == want[k];
                    if (same && b[i + 5 + want.Length] == 0xFD) return b[i + 4 + want.Length];
                }
                return -1;
            };
        }

        // Kenwood MS answers, spelled out for the log and the messages.
        internal static string Ts890Ms(int v)
        {
            string[] front = { "OFF", "Microphone" }, rear = { "OFF", "ACC 2", "USB Audio", "LAN" };
            int f = v / 10, r = v % 10;
            return "front " + (f < front.Length ? front[f] : f.ToString()) + ", rear " + (r < rear.Length ? rear[r] : r.ToString());
        }

        internal static string Ts990Ms(int v)
        {
            string[] names = { "Microphone", "ACC2", "USB Audio", "Optical" };
            var on = new System.Collections.Generic.List<string>();
            string d = v.ToString("0000");
            for (int i = 0; i < 4; i++) if (d[i] == '1') on.Add(names[i]);
            return on.Count == 0 ? "(none)" : string.Join(" + ", on);
        }

        // The first Command= line of a section, e.g. "FEFE94E0.06.07.FD" under [pmCW_U].
        internal static string ReadIniCommand(string path, string section)
        {
            bool inSection = false;

            foreach (string raw in File.ReadLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";"))
                {
                    continue;
                }

                if (line.StartsWith("["))
                {
                    if (inSection)
                    {
                        return null;   // the section ended without a Command= line
                    }

                    inSection = string.Equals(line.Trim('[', ']').Trim(), section,
                                              StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (inSection && line.StartsWith("Command", StringComparison.OrdinalIgnoreCase))
                {
                    int equals = line.IndexOf('=');
                    if (equals > 0)
                    {
                        return line.Substring(equals + 1).Trim();
                    }
                }
            }

            return null;
        }

        // FEFE <to> <from> <command> ... FD, written in the .ini with dots wherever the author felt
        // like one: "FEFE94E0.06.07.FD", "FEFE76E0.0603.FD" and "FEFE94E0.2600.07.FD" are all the
        // same bytes once the dots are gone. Command 06 is "set mode" and the mode byte follows it;
        // command 26 is "set mode, VFO and filter" and a VFO byte comes first. Returns -1 for
        // anything else, including the (MD7;) style ASCII commands of the other makers.
        internal static int CivModeByte(string command)
        {
            string hex = (command ?? string.Empty).Replace(".", string.Empty)
                                                  .Replace(" ", string.Empty)
                                                  .Trim()
                                                  .ToUpperInvariant();

            foreach (char c in hex)
            {
                if (!Uri.IsHexDigit(c))
                {
                    return -1;
                }
            }

            if (hex.Length < 12 || !hex.StartsWith("FEFE"))
            {
                return -1;
            }

            string civCommand = hex.Substring(8, 2);
            int modeAt = civCommand == "06" ? 10
                       : civCommand == "26" ? 12
                       : -1;

            if (modeAt < 0 || hex.Length < modeAt + 2)
            {
                return -1;
            }

            return Convert.ToInt32(hex.Substring(modeAt, 2), 16);
        }
    }
}
