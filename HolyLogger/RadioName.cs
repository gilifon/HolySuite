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
    // The name OmniRig gives a radio, cut down to its model.
    internal static class RadioName
    {
        // OMNIRIG'S NAME, REDUCED TO THE MODEL. Its rig list carries an entry per way of using a
        // radio and per author who contributed a file: "IC-9700-SAT", "FT-891 - WA2FZW", "FTdx3000",
        // "Elecraft K3". Taking out the spaces, the dashes and the maker's name leaves the model,
        // and a table matched on that turns nobody away over a suffix.
        internal static string VoiceModelKey(string rigType)
        {
            string name = (rigType ?? string.Empty).Trim().ToUpperInvariant();
            if (name.StartsWith("ELECRAFT", StringComparison.Ordinal))
                name = name.Substring("ELECRAFT".Length);

            var model = new StringBuilder(name.Length);
            foreach (char c in name)
                if (char.IsLetterOrDigit(c)) model.Append(c);

            return model.ToString();
        }
    }
}
