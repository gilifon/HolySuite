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
    // Keying CW through the radio's own USB port: which radios can, finding the port, and checking and
    // setting the radio by CAT.
    public partial class MainWindow
    {
        // ── THE RADIO'S OWN USB PORT AS THE CW KEY (his request, 2026-12-03) ──────────────────────────
        //
        // "Key from" may be the radio's own USB port - many radios show Windows two virtual COM ports on
        // the one USB cable, so no keying cable is needed. But the radio keys from that port only when its
        // menu says so, and HIS RULE: when HolyLogger relies on a radio setting, the program checks it by
        // CAT and offers to set it; where it cannot, it says so - never silence.
        //
        // WHICH RADIO A PORT BELONGS TO, from Windows:
        //   Icom writes the model, serial and the port's letter into the USB chip, and Windows keeps it as
        //   the instance name - USB\VID_10C4&PID_EA60\IC-7610_13001194_B on his PC (COM9 = A, COM10 = B).
        //   Yaesu and the Kenwood TS-890S use a dual chip that Windows names "... Enhanced COM Port" and
        //   "... Standard COM Port" (FTDX10 / FTDX101 CAT References say so). Such a port belongs to the
        //   radio on CAT when it hangs off the same USB device as the CAT port.
        //
        // EACH RADIO FROM THE MAKER'S OWN DOCUMENT (copies in his Radio Manuals folder, read 2026-12-03):
        //   Icom, 1A 05 <item>, 00=OFF 01=(A) DTR 02=(A) RTS 03=(B) DTR 04=(B) RTS; the CW line may not be
        //   the USB SEND line ("You cannot select the same setting"):
        //     IC-7610    CI-V Reference p. 7: CW 00 96, SEND 00 95 ("USB1 (A)"...)
        //     IC-7300MK2 CI-V Reference: CW 00 97, SEND 00 96
        //     IC-9700    CI-V Reference: CW 01 21, SEND 01 20
        //     IC-705     CI-V Reference: CW 01 26, SEND 01 25, and not the RTTY line either (01 27)
        //     IC-905     CI-V Reference: CW 01 37, SEND 01 36
        //     IC-7760    CI-V Reference: CW 01 34, SEND 01 33 (the 2 virtual ports on the controller's [USB B])
        //     IC-7850/51 Instruction Manual, CI-V table: CW 01 61, SEND 01 60 (USB1 = CI-V side, USB2 = DECODE side)
        //   Yaesu, PC KEYING by EX (CW keying on the Standard COM Port):
        //     FTDX10     CAT Reference Table 2: EX 02 01 16, 0 OFF 1 DAKY 2 RTS 3 DTR
        //     FTDX101    CAT Reference Table 2: EX 02 01 15, the same values
        //     FT-710     CAT Reference (Japanese edition): EX 02 01 15, 0 OFF 1 RTS 2 DTR 3 DAKY - its own order
        //     FT-991A    CAT Reference: EX 060, 0 OFF 1 DAKY 2 RTS 3 DTR
        //     FT-891     CAT Reference: EX 0712, the same values
        //   Kenwood TS-890S, PC Command Reference "EX Menu Setting" + Instruction Manual: Advanced Menu
        //     17 Virtual Standard COM Port-RTS (Flow Control/CW Keying/RTTY Keying/PTT/DATA SEND),
        //     18 Standard-DTR, 19 Enhanced-RTS, 20 Enhanced-DTR (Off/CW Keying/...). EX1001x P4 P5; with
        //     P4 a space: "EX10018 001;". Told from other Kenwoods by its ID; 024.
        // CANNOT, from the same documents: IC-7300 and Elecraft K3/KX3/KX2 key only on the one port CAT
        // already holds; IC-7600, IC-9100, IC-7410, IC-7100, IC-7200, IC-7000, IC-756 series, TS-990S,
        // TS-590S/SG, TS-480, TS-2000 have no keying line on USB at all (no DTR/RTS in their manuals).
        // Elecraft K4: its PK command sets it, but HolyLogger cannot tell its USB-PC1 from USB-PC2, so it
        // is left to the K4's menu.
        enum UsbKeyFamily { Icom, Yaesu, Kenwood }

        sealed class UsbKeyingRadio
        {
            public string Key;          // VoiceModelKey's start; for Icom also the model in the port's name, dashes out
            public string Name;         // as people write it
            public UsbKeyFamily Family;
            public string Path;         // where it is in the radio's menu (Kenwood: per port, see KenwoodUsbKeyItem)
            public string[] Values;     // what each value means, in the radio's words
            public string Item;         // Icom: the CW item after 1A 05
            public string[] Exclusive;  // Icom: the items the CW line may not share (USB SEND...)
            public string Ask;          // Yaesu: the read command
            public int Rts, Dtr;        // Yaesu: the values meaning RTS and DTR
            public int KenwoodId;       // Kenwood: the radio's ID; answer
        }

        static readonly string[] IcomUsbKeyValues = { "OFF", "USB (A) DTR", "USB (A) RTS", "USB (B) DTR", "USB (B) RTS" };
        const string IcomUsbKeyPath = "SET > Connectors > USB SEND/Keying > USB Keying (CW)";
        static readonly string[] YaesuPcKeyingValues = { "OFF", "DAKY", "RTS", "DTR" };

        // Order matters where one name starts another: IC7300MK2 before IC7300, FTDX101 before FTDX10.
        static readonly UsbKeyingRadio[] UsbKeyingRadios =
        {
            new UsbKeyingRadio { Key = "IC7610", Name = "IC-7610", Family = UsbKeyFamily.Icom, Item = "00 96", Exclusive = new[] { "00 95" },
                Path = IcomUsbKeyPath, Values = new[] { "OFF", "USB1 (A) DTR", "USB1 (A) RTS", "USB1 (B) DTR", "USB1 (B) RTS" } },
            new UsbKeyingRadio { Key = "IC7300MK2", Name = "IC-7300MK2", Family = UsbKeyFamily.Icom, Item = "00 97", Exclusive = new[] { "00 96" },
                Path = IcomUsbKeyPath, Values = IcomUsbKeyValues },
            new UsbKeyingRadio { Key = "IC9700", Name = "IC-9700", Family = UsbKeyFamily.Icom, Item = "01 21", Exclusive = new[] { "01 20" },
                Path = IcomUsbKeyPath, Values = IcomUsbKeyValues },
            new UsbKeyingRadio { Key = "IC705", Name = "IC-705", Family = UsbKeyFamily.Icom, Item = "01 26", Exclusive = new[] { "01 25", "01 27" },
                Path = IcomUsbKeyPath, Values = IcomUsbKeyValues },
            new UsbKeyingRadio { Key = "IC905", Name = "IC-905", Family = UsbKeyFamily.Icom, Item = "01 37", Exclusive = new[] { "01 36" },
                Path = IcomUsbKeyPath, Values = IcomUsbKeyValues },
            new UsbKeyingRadio { Key = "IC7760", Name = "IC-7760", Family = UsbKeyFamily.Icom, Item = "01 34", Exclusive = new[] { "01 33" },
                Path = IcomUsbKeyPath, Values = IcomUsbKeyValues },
            new UsbKeyingRadio { Key = "IC785", Name = "IC-7850/7851", Family = UsbKeyFamily.Icom, Item = "01 61", Exclusive = new[] { "01 60" },
                Path = "SET > Others > USB Keying (CW)", Values = new[] { "OFF", "USB1 DTR", "USB1 RTS", "USB2 DTR", "USB2 RTS" } },
            new UsbKeyingRadio { Key = "FTDX101", Name = "FTDX101", Family = UsbKeyFamily.Yaesu, Ask = "EX020115;", Rts = 2, Dtr = 3,
                Path = "CW SETTING > MODE CW > PC KEYING", Values = YaesuPcKeyingValues },
            new UsbKeyingRadio { Key = "FTDX10", Name = "FTDX10", Family = UsbKeyFamily.Yaesu, Ask = "EX020116;", Rts = 2, Dtr = 3,
                Path = "CW SETTING > MODE CW > PC KEYING", Values = YaesuPcKeyingValues },
            new UsbKeyingRadio { Key = "FT710", Name = "FT-710", Family = UsbKeyFamily.Yaesu, Ask = "EX020115;", Rts = 1, Dtr = 2,
                Path = "CW SETTING > MODE CW > PC KEYING", Values = new[] { "OFF", "RTS", "DTR", "DAKY" } },
            new UsbKeyingRadio { Key = "FT991", Name = "FT-991A", Family = UsbKeyFamily.Yaesu, Ask = "EX060;", Rts = 2, Dtr = 3,
                Path = "MENU 060 PC KEYING", Values = YaesuPcKeyingValues },
            new UsbKeyingRadio { Key = "FT891", Name = "FT-891", Family = UsbKeyFamily.Yaesu, Ask = "EX0712;", Rts = 2, Dtr = 3,
                Path = "MENU 07-12 PC KEYING", Values = YaesuPcKeyingValues },
            new UsbKeyingRadio { Key = "TS", Name = "TS-890S", Family = UsbKeyFamily.Kenwood, KenwoodId = 24 },
        };

        // The ones whose documents say they cannot (see above), by VoiceModelKey's start.
        static readonly string[] UsbKeyingOnCatPortOnly = { "IC7300", "K3", "KX3", "KX2" };
        static readonly string[] UsbKeyingNone = { "IC7600", "IC9100", "IC7410", "IC7100", "IC7200", "IC7000", "IC756",
                                                   "TS990", "TS590", "TS480", "TS2000" };
        static readonly Dictionary<int, string> KenwoodNames = new Dictionary<int, string>
            { { 21, "TS-590S" }, { 22, "TS-990S" }, { 23, "TS-590SG" }, { 24, "TS-890S" } };

        // TS-890S Advanced Menu 17-20: the item for a port (S = Standard, E = Enhanced) and line.
        static string KenwoodUsbKeyItem(char side, bool rts, out string path, out string[] values)
        {
            int n = side == 'S' ? (rts ? 17 : 18) : (rts ? 19 : 20);
            path = "Advanced Menu " + n + " Virtual " + (side == 'S' ? "Standard" : "Enhanced") + " COM Port-" + (rts ? "RTS" : "DTR");
            values = new[] { n == 17 ? "Flow Control" : "Off", "CW Keying", "RTTY Keying", "PTT", "DATA SEND" };
            return "EX100" + n;
        }

        // port|line already settled this run - right, set, or answered "Not now" / told why not. Emptied
        // when Options changes "CW via", the port or the line.
        readonly HashSet<string> _usbKeyingSettled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool _usbKeyingChecking;

        internal void ForgetUsbKeyingChecks()
        {
            _usbKeyingSettled.Clear();
        }

        [System.Runtime.InteropServices.DllImport("cfgmgr32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, int flags);
        [System.Runtime.InteropServices.DllImport("cfgmgr32.dll")]
        static extern int CM_Get_Parent(out uint parent, uint devInst, int flags);
        [System.Runtime.InteropServices.DllImport("cfgmgr32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int CM_Get_Device_IDW(uint devInst, StringBuilder buffer, int length, int flags);

        // "COM10" -> its device's instance id and the name Device Manager shows; null when no device has it.
        static string PortDevice(string port, out string friendly)
        {
            friendly = null;
            try
            {
                using (var enumKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum"))
                {
                    if (enumKey == null) return null;
                    foreach (string bus in enumKey.GetSubKeyNames())
                        using (var busKey = enumKey.OpenSubKey(bus))
                        {
                            if (busKey == null) continue;
                            foreach (string device in busKey.GetSubKeyNames())
                                using (var deviceKey = busKey.OpenSubKey(device))
                                {
                                    if (deviceKey == null) continue;
                                    foreach (string instance in deviceKey.GetSubKeyNames())
                                        using (var parameters = deviceKey.OpenSubKey(instance + @"\Device Parameters"))
                                        {
                                            string p = parameters == null ? null : parameters.GetValue("PortName") as string;
                                            if (!string.Equals(p, port, StringComparison.OrdinalIgnoreCase)) continue;
                                            using (var instanceKey = deviceKey.OpenSubKey(instance))
                                                friendly = instanceKey == null ? null : instanceKey.GetValue("FriendlyName") as string;
                                            return bus + @"\" + device + @"\" + instance;
                                        }
                                }
                        }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return null;
        }

        // The device a plugged-in device hangs off, or null (not plugged in now).
        static string ParentDevice(string instanceId)
        {
            try
            {
                if (instanceId == null || CM_Locate_DevNodeW(out uint node, instanceId, 0) != 0) return null;
                if (CM_Get_Parent(out uint parent, node, 0) != 0) return null;
                var id = new StringBuilder(512);
                return CM_Get_Device_IDW(parent, id, id.Capacity, 0) == 0 ? id.ToString() : null;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // Whose port is this? model: an Icom from the port's own name (else null = the radio on CAT).
        // side: A / B (Icom), S / E (Standard / Enhanced). False when it is not a radio's own port.
        static bool RadioUsbPortOf(string port, string catPort, out string model, out char side)
        {
            model = null; side = ' ';
            string id = PortDevice(port, out string friendly);
            if (id == null) return false;

            var icom = System.Text.RegularExpressions.Regex.Match(id.Substring(id.LastIndexOf('\\') + 1),
                @"^(IC-[0-9A-Z]+)_[0-9A-Z]+_([AB])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (icom.Success)
            {
                model = icom.Groups[1].Value.ToUpperInvariant();
                side = char.ToUpperInvariant(icom.Groups[2].Value[0]);
                return true;
            }

            string name = friendly ?? string.Empty;
            bool standard = name.IndexOf("Standard COM Port", StringComparison.OrdinalIgnoreCase) >= 0;
            bool enhanced = name.IndexOf("Enhanced COM Port", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!standard && !enhanced || catPort == null) return false;
            string parent = ParentDevice(id);
            if (parent == null || !string.Equals(parent, ParentDevice(PortDevice(catPort, out _)), StringComparison.OrdinalIgnoreCase))
                return false;
            side = standard ? 'S' : 'E';
            return true;
        }

        // A Kenwood answers its ID; once per radio name (FindTxAudioRadio keeps the same table).
        async Task<int> KenwoodIdOf(string rigType)
        {
            if (_kenwoodIds.TryGetValue(rigType ?? string.Empty, out int known)) return known;
            int id = await AskRig(Rig, "ID;", 0, ";", RadioAnswers.AsciiNumberAfter("ID"));
            if (id >= 0) _kenwoodIds[rigType] = id;
            return id;
        }

        // ONE LINE FOR THE KEY'S MESSAGE: can the radio on CAT key CW over its own USB cable?
        internal string UsbKeyingHint()
        {
            const string general = "On many radios their own USB port can do it - no cable needed.";
            try
            {
                if (!IsCatLive()) return general;
                string rigType = NormalizeRigType(Rig.RigType);
                string key = RadioName.VoiceModelKey(rigType);
                string can = " can do it over its own USB cable - no keying cable needed.";
                string cannot = " cannot key CW over its USB cable - it needs a keying cable.";

                if (key.StartsWith("TS", StringComparison.Ordinal) && _kenwoodIds.TryGetValue(rigType, out int id) && KenwoodNames.ContainsKey(id))
                    return "Your " + KenwoodNames[id] + (id == 24 ? can : cannot);
                var radio = UsbKeyingRadios.FirstOrDefault(r => r.Family != UsbKeyFamily.Kenwood && key.StartsWith(r.Key, StringComparison.Ordinal));
                if (radio != null) return "Your " + radio.Name + can;
                if (key.StartsWith("K4", StringComparison.Ordinal))
                    return "Your K4 can do it over its own USB cable - set it in the K4's Serial USB-PC menu.";
                if (UsbKeyingOnCatPortOnly.Any(k => key.StartsWith(k, StringComparison.Ordinal)))
                    return "Your " + rigType + " keys only on the USB port CAT uses - it needs a keying cable.";
                if (UsbKeyingNone.Any(k => key.StartsWith(k, StringComparison.Ordinal)))
                    return "Your " + rigType + cannot;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return general;
        }

        // One readable, settable menu item of one radio, for the port and line chosen.
        sealed class UsbKeySetting
        {
            public string Read; public int Length; public string End; public Func<byte[], int> Parse;
            public Func<int, string> Write;
            public string Path; public string[] Values; public int Wanted;
            public string Name(int v) => v < 0 ? "(no answer)" : v < Values.Length ? Values[v] : "(" + v + ")";
        }

        UsbKeySetting UsbKeySettingFor(UsbKeyingRadio radio, char side, bool rts, string address, bool? echo, string item = null)
        {
            var s = new UsbKeySetting { Path = radio.Path, Values = radio.Values };
            switch (radio.Family)
            {
                case UsbKeyFamily.Icom:
                {
                    string cmd = "1A 05 " + (item ?? radio.Item);
                    int asked = cmd.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length + 5;
                    var raw = RadioAnswers.IcomValueAfter(cmd);
                    s.Read = "FE FE " + address + " E0 " + cmd + " FD";
                    s.Length = (echo == false ? 0 : asked) + asked + 1;
                    s.End = string.Empty;
                    s.Parse = b => { int v = raw(b); return v < 0 ? v : (v >> 4) * 10 + (v & 0x0F); };   // BCD
                    s.Write = v => "FE FE " + address + " E0 " + cmd + " " + v.ToString("00") + " FD";
                    s.Wanted = (side == 'A' ? 1 : 3) + (rts ? 1 : 0);
                    break;
                }
                case UsbKeyFamily.Yaesu:
                {
                    string ask = radio.Ask.TrimEnd(';');
                    s.Read = radio.Ask; s.Length = 0; s.End = ";";
                    s.Parse = RadioAnswers.AsciiNumberAfter(ask);
                    s.Write = v => ask + v + ";";
                    s.Wanted = rts ? radio.Rts : radio.Dtr;
                    break;
                }
                default:
                {
                    string ex = KenwoodUsbKeyItem(side, rts, out string path, out string[] values);
                    var answer = new System.Text.RegularExpressions.Regex(ex + @"\s?(\d+);");
                    s.Read = ex + ";"; s.Length = 0; s.End = ";";
                    s.Parse = b =>
                    {
                        var m = answer.Match(System.Text.Encoding.ASCII.GetString(b));
                        return m.Success && int.TryParse(m.Groups[1].Value, out int v) ? v : -1;
                    };
                    s.Write = v => ex + " " + v.ToString("000") + ";";
                    s.Path = path; s.Values = values; s.Wanted = 1;   // CW Keying
                    break;
                }
            }
            return s;
        }

        // Called as CW is about to go out by the port (Msg, keyer, the key icon, Test) and when Options
        // picks a port. Never holds the sending up: the radio is asked on the side, and anything to say
        // comes a moment later.
        internal async void CheckRadioUsbKeying()
        {
            if (_usbKeyingChecking) return;
            string port = (Properties.Settings.Default.CwKeyPort ?? string.Empty).Trim();
            bool rts = string.Equals(Properties.Settings.Default.CwKeyLine, "RTS", StringComparison.OrdinalIgnoreCase);
            if (!CwByPort || port.Length == 0) return;
            string line = rts ? "RTS" : "DTR";
            string settledKey = port + "|" + line;
            if (_usbKeyingSettled.Contains(settledKey)) return;

            _usbKeyingChecking = true;
            try
            {
                string catPort = ReadOmniRigCatPortFromFile(Properties.Settings.Default.SelectedOmniRig2);
                if (!RadioUsbPortOf(port, catPort, out string model, out char side))
                {
                    _usbKeyingSettled.Add(settledKey);      // a keying cable of its own - nothing in a radio to set
                    return;
                }
                Log.Warn("USB keying: " + port + " is " + (model ?? "the CAT radio") + "'s own USB port (" + side + ")");

                bool catOn = Properties.Settings.Default.EnableOmniRigCAT && Rig != null;
                UsbKeyingRadio radio = null;
                string radioName = model;
                if (model != null)
                {
                    string key = model.Replace("-", string.Empty);
                    radio = UsbKeyingRadios.FirstOrDefault(r => r.Family == UsbKeyFamily.Icom && key.StartsWith(r.Key, StringComparison.Ordinal));
                    if (radio != null) radioName = radio.Name;
                }
                else
                {
                    if (!catOn)
                    {
                        _usbKeyingSettled.Add(settledKey);
                        HolyMessageBox.ShowWarning("HolyLogger cannot check your radio's CW keying: CAT is off.\n"
                            + "In the radio's menu, set CW keying to " + port + "'s " + line + ".", "CW key", ActiveOwner(), fitLongestLine: true);
                        return;
                    }
                    if (!IsCatLive()) return;                // not answering yet - asked again on the next send
                    string rigType = NormalizeRigType(Rig.RigType);
                    string key = RadioName.VoiceModelKey(rigType);
                    radioName = rigType;
                    if (key.StartsWith("TS", StringComparison.Ordinal))
                    {
                        int id = await KenwoodIdOf(rigType);
                        if (id < 0) return;                  // no answer - asked again on the next send
                        radio = UsbKeyingRadios.FirstOrDefault(r => r.Family == UsbKeyFamily.Kenwood && r.KenwoodId == id);
                        if (KenwoodNames.ContainsKey(id)) radioName = KenwoodNames[id];
                    }
                    else
                        radio = UsbKeyingRadios.FirstOrDefault(r => r.Family == UsbKeyFamily.Yaesu && key.StartsWith(r.Key, StringComparison.Ordinal));
                    if (radio != null) radioName = radio.Name;
                }

                if (radio == null)
                {
                    _usbKeyingSettled.Add(settledKey);
                    Log.Warn("USB keying: no documented command to read " + radioName + "'s keying setting");
                    HolyMessageBox.ShowWarning("HolyLogger cannot check your " + radioName + "'s USB keying from here.\n"
                        + "In the radio's menu, set CW keying to " + port + "'s " + line + ".", "CW key", ActiveOwner(), fitLongestLine: true);
                    return;
                }

                // Yaesu keys CW on the Standard COM Port only (its CAT References: Enhanced = CAT).
                if (radio.Family == UsbKeyFamily.Yaesu && side != 'S')
                {
                    _usbKeyingSettled.Add(settledKey);
                    OfferUploadServiceOptions("Your " + radio.Name + " keys CW only on its Standard COM Port.\n\n"
                        + "Press Open Options and choose that port beside \"Key from\".", "CW key", o => o.GeneralItem);
                    return;
                }

                string menuIfNoCat = radio.Family == UsbKeyFamily.Kenwood
                    ? "Advanced Menu " + (side == 'S' ? (rts ? 17 : 18) : (rts ? 19 : 20)) + " = CW Keying"
                    : radio.Path + " = " + radio.Values[radio.Family == UsbKeyFamily.Yaesu ? (rts ? radio.Rts : radio.Dtr) : (side == 'A' ? 1 : 3) + (rts ? 1 : 0)];
                if (!catOn)
                {
                    _usbKeyingSettled.Add(settledKey);
                    HolyMessageBox.ShowWarning("HolyLogger cannot check your " + radio.Name + ": CAT is off.\n"
                        + "In the radio's menu, set:\n" + menuIfNoCat, "CW key", ActiveOwner(), fitLongestLine: true);
                    return;
                }
                if (!IsCatLive()) return;

                string rigNow = NormalizeRigType(Rig.RigType);
                if (model != null && !RadioName.VoiceModelKey(rigNow).StartsWith(radio.Key, StringComparison.Ordinal))
                {
                    _usbKeyingSettled.Add(settledKey);
                    HolyMessageBox.ShowWarning("HolyLogger cannot check your " + radio.Name + ": CAT talks to " + rigNow + ".\n"
                        + "In the " + radio.Name + "'s menu, set:\n" + menuIfNoCat, "CW key", ActiveOwner(), fitLongestLine: true);
                    return;
                }

                string address = radio.Family == UsbKeyFamily.Icom ? CwRadio.GetIcomCivAddress(rigNow) : null;
                if (radio.Family == UsbKeyFamily.Icom && address == null) { Log.Warn("USB keying: no CI-V address for " + rigNow); return; }
                bool? echo = radio.Family == UsbKeyFamily.Icom ? IcomEchoesCommands(rigNow) : null;

                var setting = UsbKeySettingFor(radio, side, rts, address, echo);
                string menu = setting.Path + " = " + setting.Name(setting.Wanted);
                int now = await AskRig(Rig, setting.Read, setting.Length, setting.End, setting.Parse);
                Log.Warn("USB keying: " + radio.Name + " " + setting.Path + " = " + setting.Name(now) + ", wanted " + setting.Name(setting.Wanted));
                if (now < 0) return;                         // no answer - asked again on the next send
                if (now == setting.Wanted) { _usbKeyingSettled.Add(settledKey); return; }

                // A LINE THE RADIO WILL NOT GIVE TWICE (Icom: USB SEND, and on the IC-705 the RTTY line too).
                foreach (string other in radio.Exclusive ?? new string[0])
                {
                    var o = UsbKeySettingFor(radio, side, rts, address, echo, other);
                    if (await AskRig(Rig, o.Read, o.Length, o.End, o.Parse) != setting.Wanted) continue;
                    _usbKeyingSettled.Add(settledKey);
                    OfferUploadServiceOptions("Your " + radio.Name + " already uses " + port + "'s " + line + " for something else\n"
                        + "(to go to transmit, or for RTTY), so CW cannot use it too.\n\n"
                        + "Press Open Options and choose " + (rts ? "DTR" : "RTS") + " beside \"Key from\".", "CW key", o2 => o2.GeneralItem);
                    return;
                }

                bool yes = HolyMessageBox.ShowConfirm("Your " + radio.Name + " is not set to take CW from " + port + ".\n"
                        + "Now:      " + setting.Name(now) + "\n"
                        + "Needed:  " + setting.Name(setting.Wanted) + "\n\nSet it now?",
                    "CW key", HolyMsgType.Warning, ActiveOwner(), yesText: "Set it", noText: "Not now",
                    yesBackground: "#2E7D32", yesForeground: "#FFFFFF", yesBorder: "#1B5E20", fitLongestLine: true);
                _usbKeyingSettled.Add(settledKey);
                if (!yes) return;

                bool took = SendToRig(Rig, setting.Write(setting.Wanted), 0)
                            && await AskRig(Rig, setting.Read, setting.Length, setting.End, setting.Parse) == setting.Wanted;
                Log.Warn("USB keying: " + radio.Name + " set to " + setting.Name(setting.Wanted) + " - " + (took ? "the radio took it" : "THE RADIO DID NOT TAKE IT"));
                if (took)
                    HolyMessageBox.ShowSuccess("Done. Your " + radio.Name + " now takes CW from " + port + ".", "CW key", ActiveOwner(), fitLongestLine: true);
                else
                    HolyMessageBox.ShowWarning("Your " + radio.Name + " did not take the change.\nIn the radio's menu, set:\n" + menu,
                        "CW key", ActiveOwner(), fitLongestLine: true);
            }
            catch (Exception ex) { Log.Swallow(ex); }
            finally { _usbKeyingChecking = false; }
        }
    }
}
