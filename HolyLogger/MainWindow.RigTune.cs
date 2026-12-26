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
    // Tuning the radio from the program: frequency, mode and filter width.
    public partial class MainWindow
    {
        private void SelectLoggerMode(string mode)
        {
            string normalized = (mode ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(normalized))
            {
                return;
            }

            ComboBoxItem selectedItem = CB_Mode.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => string.Equals((i.Content as string) ?? string.Empty, normalized, StringComparison.OrdinalIgnoreCase));

            if (selectedItem != null)
            {
                CB_Mode.SelectedItem = selectedItem;
            }
            else
            {
                CB_Mode.Text = normalized;
            }
        }

        private async Task TryTuneRigFrequencyAsync(long frequencyHz, OmniRig.RigParamX mode, bool sendSpectrumWidth = true,
                                                    string widthColumn = null)
        {
            if (Rig == null || Rig.Status != OmniRig.RigStatusX.ST_ONLINE)
            {
                return;
            }

            bool modeSent = false;
            try
            {
                int writable = (int)Rig.WriteableParams;
                bool freqWritable = (writable & PM_FREQ) != 0;
                bool freqAWritable = (writable & PM_FREQA) != 0;

                try
                {
                    SetRigMode(mode);
                    modeSent = true;
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }

                bool arrived = false;
                if (freqWritable)
                {
                    Rig.SetHz(true, frequencyHz);
                    arrived = await TryGetRigReadbackAsync(frequencyHz);
                }
                else if (freqAWritable)
                {
                    Rig.SetHz(false, frequencyHz);
                    arrived = await TryGetRigReadbackAsync(frequencyHz);
                }

                // IC-910: Main cannot go to the band Sub is on - a 70cm frequency is refused while Sub
                // sits on 70cm, and the frequency command never changes band by itself. 07 B0 swaps the
                // two, then the mode and frequency go again, now to the band that was Sub's.
                if (!arrived && (freqWritable || freqAWritable) && IsIc910OnCat())
                {
                    Log.Warn("IC-910 did not take " + frequencyHz + " Hz - swapping Main and Sub (07 B0) and trying once more");
                    if (TrySendOmniRigCustomCommand(Ic910SwapMainSubCommand))
                    {
                        await Task.Delay(300);
                        try { SetRigMode(mode); }
                        catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                        if (freqWritable) Rig.SetHz(true, frequencyHz);
                        else Rig.SetHz(false, frequencyHz);
                        await TryGetRigReadbackAsync(frequencyHz);
                    }
                }
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // AFTER the frequency, not between the mode and it: the radio is where it is going by now,
            // so nothing that follows the band change can put the old width back.
            if (modeSent && sendSpectrumWidth)
                SendSpectrumWidthForMode(mode, widthColumn);
        }

        // ── SPECTRUM WIDTH, SENT WITH THE MODE ──────────────────────────────────────────────────
        //
        // Only here, right after HolyLogger itself has sent the radio a mode - the operator's rule.
        // Turning the radio's own mode knob sends nothing. The width is his choice in
        // Options > Radio Control Panel > Spectrum width manager, per radio model and per mode; an
        // empty cell, or a radio not on that list, sends nothing. What each radio accepts is in
        // SpectrumWidths (RadioPanelPresets.cs), all of it from the makers' own documents.
        // widthColumn: the column to use instead of the mode's own - "RTTY" for AFSK RTTY, which the radio
        // works on LSB but wants the RTTY span (his report, 2026-11-14). Only the RTTY button and the switch
        // to AFSK ask for it: SSB itself keeps the SSB span, decoder open or not.
        private void SendSpectrumWidthForMode(OmniRig.RigParamX mode, string widthColumn = null)
        {
            try
            {
                string column = widthColumn;
                if (column == null)
                switch ((int)mode)
                {
                    case PM_SSB_U: case PM_SSB_L: column = "SSB"; break;
                    case PM_CW_U: case PM_CW_L: column = "CW"; break;
                    case PM_AM: column = "AM"; break;
                    case PM_FM: column = "FM"; break;
                    case PM_DIG_L: column = "RTTY"; break;   // the RTTY slot; DIG_U is FT8/data, no column
                    default: return;
                }

                string rigName = ConnectedRigName();
                SpectrumRadio radio = SpectrumWidths.RadioFor(rigName);
                SpectrumWidthChoice width = SpectrumWidths.ChosenFor(radio, column);
                // Every way out is written down (his report, 2026-11-14: the span stayed at 5k whatever
                // the mode, with nothing in the log to say why).
                if (width == null)
                {
                    Log.Warn("Spectrum width: nothing set for " + rigName + " " + column
                             + (radio == null ? " (radio not in the list)" : string.Empty));
                    return;
                }

                string command;
                if (radio.Kind == SpectrumCommandKind.IcomCiv)
                {
                    // The address is read from OmniRig's own rig file, as for CW and voice messages.
                    string address = CwRadio.GetIcomCivAddress(rigName);
                    if (address == null)
                    {
                        Log.Warn("Spectrum width: no CI-V address for " + rigName);
                        return;
                    }
                    command = "FE FE " + address + " E0 " + radio.Command(width.Code) + " FD";
                }
                else
                {
                    command = radio.Command(width.Code);
                }

                if (!TrySendOmniRigCustomCommand(command))
                    Log.Warn("Spectrum width not sent to " + rigName + ": " + command);
                else
                    Log.Warn("Spectrum width " + column + " = " + width.Code + " sent to " + rigName + ": " + command);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // IC-910 FM. Icom's printed IC-910H manual says 06 04 is FM, and OmniRig's IC-910 file sends
        // that - but 04 left his radio out of FM. The radio's FM is 05, as on every other Icom: Hamlib's
        // IC-910 driver sends 05, and OmniRig's own IC-910 file reads FM back from the radio as 05.
        // 01 = the normal (wide) filter, 02 = narrow (Hamlib's IC-910 filter coding).
        private const string Ic910FmCommand = "FE FE 60 E0 06 05 01 FD";
        // "Switch VFO A and VFO B" in the manual's table; on the IC-910 it swaps the Main and Sub bands.
        private const string Ic910SwapMainSubCommand = "FE FE 60 E0 07 B0 FD";

        private bool IsIc910OnCat()
        {
            try { return Rig != null && string.Equals(NormalizeRigType(Rig.RigType), "IC-910", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        // Every mode HolyLogger itself sends the radio goes through here, so the IC-910's FM is the
        // right command and not OmniRig's.
        private void SetRigMode(OmniRig.RigParamX mode)
        {
            if ((int)mode == PM_FM && IsIc910OnCat())
            {
                if (!TrySendOmniRigCustomCommand(Ic910FmCommand))
                    throw new InvalidOperationException("IC-910 FM command not sent");
                return;
            }
            Rig.Mode = mode;
        }

        private async Task<bool> TryGetRigReadbackAsync(long targetHz)
        {
            long rxReadbackHz = 0;

            for (int i = 0; i < 8; i++)
            {
                try
                {
                    rxReadbackHz = Rig.RxHz();
                    if (Math.Abs(rxReadbackHz - targetHz) <= 5000)
                    {
                        return true;
                    }
                }
                catch
                {
                    return false;
                }

                await Task.Delay(120);
            }

            return false;
        }
    }
}
