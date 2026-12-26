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
    // Names of bands and spot sources as the cluster window uses them: 20M becomes 20, 2M becomes VHF, and
    // a spot source is telnet unless it is POTA, SOTA or WWFF.
    internal static class ClusterBands
    {
        // Asked for every spot at every refresh of the table, always about the same few names: each is worked out once.
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Keys =
            new System.Collections.Concurrent.ConcurrentDictionary<string, string>();

        internal static string NormalizeClusterBandKey(string bandText)
        {
            string known, asked = bandText ?? string.Empty;
            if (Keys.TryGetValue(asked, out known)) return known;
            known = BandKeyOf(asked);
            if (Keys.Count < 500) Keys[asked] = known;      // the names come from outside: never without end
            return known;
        }

        static string BandKeyOf(string bandText)
        {
            string b = (bandText ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(b))
                return string.Empty;

            // 2m IS the cluster's VHF band, and must be said so BEFORE the plain "<digits>M" rule
            // below turns it into "2" - a key no colour and no band checkbox has. That left the Radio
            // Control Panel's 2m button wearing the fallback orange while the cluster showed the same
            // band green (#5EFFA0), and a spot whose band arrived as "2m" matched no band filter at
            // all. 6m and 4m become "6" and "4", which are cluster bands of their own.
            if (b == "2M")
                return "VHF";

            if (Regex.IsMatch(b, "^\\d+M$"))
                return b.Substring(0, b.Length - 1);

            if (Regex.IsMatch(b, "^\\d+$"))
                return b;

            if (b == "VHF" || b == "UHF" || b == "SHF")
                return b;

            if (b == "2M" || b == "4M" || b == "6M")
                return b.Substring(0, b.Length - 1);

            if (b == "70CM")
                return "UHF";

            if (b.EndsWith("CM", StringComparison.Ordinal))
                return "SHF";

            return b;
        }

        // ---- Spot Source ------------------------------------------------------------------
        // HolyCluster feeds four collectors into one stream: the DX-cluster telnet servers plus the
        // POTA, SOTA and WWFF web sites. Only the last three are tagged in the feed (a "type" of
        // "pota"/"sota"/"wwff"); an untagged spot came off telnet. The operator picks which of the
        // four he wants to see, and at least one is always on - see ClusterSettingsWindow.

        internal static readonly string[] ClusterSpotSourceOptions = { "telnet", "pota", "sota", "wwff" };

        // Anything the feed sends that is not one of the three tags is treated as a telnet spot,
        // so an unknown future tag still shows up rather than vanishing.
        internal static string NormalizeClusterSpotSource(string typeText)
        {
            string t = (typeText ?? string.Empty).Trim().ToLowerInvariant();
            return (t == "pota" || t == "sota" || t == "wwff") ? t : "telnet";
        }
    }
}
