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
    // Split: whether the radio can do it, switching it on and off, and the split offset.
    public partial class MainWindow
    {
        // ---- split: the radio's other VFO ----------------------------------------------------------
        //
        // Split is switched with PM_SPLITON / PM_SPLITOFF and the transmit frequency is simply the
        // radio's other VFO, written through FreqA / FreqB. SetSplitMode is not used: what it does to the
        // VFOs differs from radio to radio.

        internal bool RigCanSplit()
        {
            try
            {
                if (Rig == null) return false;
                if (_writeableParamsCache < 0) _writeableParamsCache = (int)Rig.WriteableParams;
                int c = _writeableParamsCache;
                return (c & PM_SPLITON) != 0 && (c & PM_SPLITOFF) != 0 && (c & PM_FREQA) != 0 && (c & PM_FREQB) != 0;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                _writeableParamsCache = -1;
                return false;
            }
        }

        // The VFO that is NOT the main one: A unless the radio is listening on B alone.
        private bool OtherVfoIsA(long rxHz)
        {
            long a = Rig.FreqA, b = Rig.FreqB;
            return rxHz == b && rxHz != a;
        }

        // What the box shows (in grey) while split is off: the From value of the mode in use (CW has its
        // own), which is exactly where switching split on will put the other VFO.
        private double SplitOffsetIfSwitchedOn(string mode)
        {
            bool cw = string.Equals(mode, "CW", StringComparison.OrdinalIgnoreCase);
            int from = Math.Max(1, cw ? Properties.Settings.Default.SplitCwRangeFromKhz : Properties.Settings.Default.SplitRangeFromKhz);
            return from;
        }

        // The From..To range of the mode in use (CW has its own), as the Radio Control Panel uses it.
        private static void SplitRangeKhz(string mode, out double from, out double to)
        {
            bool cw = string.Equals(mode, "CW", StringComparison.OrdinalIgnoreCase);
            int f = Math.Max(1, cw ? Properties.Settings.Default.SplitCwRangeFromKhz : Properties.Settings.Default.SplitRangeFromKhz);
            int t = Math.Max(f, cw ? Properties.Settings.Default.SplitCwRangeToKhz : Properties.Settings.Default.SplitRangeToKhz);
            from = f;
            to = t;
        }

        private DateTime _splitClampAt = DateTime.MinValue;

        /// <summary>
        /// Chase DX, split on: the mouse wheel on a frequency display (main window LED, Radio Control
        /// Panel box) does nothing, so the frequency he listens to the DX station on is not moved by
        /// mistake (his request, 2026-12-04). The radio's own knob is left alone: a small nudge to
        /// follow a drifting station, and the Leave distance that ends split, work as before.
        /// </summary>
        internal bool WheelLockedForChaseDx()
        {
            try
            {
                if (Properties.Settings.Default.SplitIAmDx) return false;
                if (!RigCanSplit() || Rig.Status != OmniRig.RigStatusX.ST_ONLINE) return false;
                return Rig.Split == (OmniRig.RigParamX)PM_SPLITON;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                return false;
            }
        }

        /// <summary>
        /// I am DX, split on: the mouse wheel on a frequency display (main window LED, Radio Control
        /// Panel box) tunes where he listens, so it stops at the From..To range above the transmit
        /// frequency (his report, 2026-12-04: the wheel took him past To). Anything else: unchanged.
        /// </summary>
        internal double LimitWheelForIAmDx(double khz)
        {
            try
            {
                if (!Properties.Settings.Default.SplitIAmDx || _splitWantedKhz != null) return khz;
                if (!RigCanSplit() || Rig.Status != OmniRig.RigStatusX.ST_ONLINE) return khz;
                if (Rig.Split != (OmniRig.RigParamX)PM_SPLITON) return khz;
                // After a VFO swap he listens on his own transmit frequency on purpose: no limit then.
                if (_splitAnchorKhz != null && _splitVfoAIsSelected) return khz;
                long tx = Rig.GetTxFrequency();
                if (tx <= 0) return khz;
                double from, to;
                SplitRangeKhz(GetNormalizedRigMode(), out from, out to);
                double txKhz = tx / 1000.0;
                return Math.Max(txKhz + from, Math.Min(txKhz + to, khz));
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                return khz;
            }
        }

        // I am DX: put the listening VFO back this many kHz above the transmit one.
        private void HoldListenAt(double upKhz)
        {
            try
            {
                long rx = Rig.GetRxFrequency();
                long tx = Rig.GetTxFrequency();
                if (rx <= 0 || tx <= 0) return;
                int listenHz = (int)Math.Round(tx + upKhz * 1000.0);
                if (OtherVfoIsA(rx)) Rig.FreqB = listenHz; else Rig.FreqA = listenHz;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                _writeableParamsCache = -1;
            }
        }

        /// <summary>Switch split on or off. Switching on first moves the other VFO into the From..To window, so it never starts on a leftover frequency far away.</summary>
        internal void ToggleRadioSplit(int fromKhz, int toKhz)
        {
            try
            {
                if (!RigCanSplit() || Rig.Status != OmniRig.RigStatusX.ST_ONLINE) return;

                if (Rig.Split == (OmniRig.RigParamX)PM_SPLITON)
                {
                    Rig.Split = (OmniRig.RigParamX)PM_SPLITOFF;
                }
                else
                {
                    long rx = Rig.GetRxFrequency();
                    if (rx <= 0) return;
                    bool otherIsA = OtherVfoIsA(rx);
                    // Always starts at the From value: a leftover frequency on the other VFO (say +5
                    // from an earlier SSB split) is no guide for this one.
                    double offKhz = fromKhz;

                    // The other VFO must be in the SAME MODE as the main one, and the radio's mode
                    // commands only touch the VFO that is selected - writing its frequency leaves its old
                    // mode as it was. "A=B" (pmVfoEqual) copies the main VFO to the other one, mode
                    // included, so it goes first; the frequency is written after it.
                    if ((_writeableParamsCache & PM_VFOEQUAL) != 0)
                        Rig.Vfo = (OmniRig.RigParamX)PM_VFOEQUAL;

                    int hz = (int)Math.Round(rx + offKhz * 1000.0);

                    // THE RADIO MUST NOT HAVE THE LAST WORD (his observation: the radio went to +1 and
                    // at once to +5 - it put the other VFO back to a frequency of its own). So split goes on
                    // first, the frequency is written after it, and then the radio is asked what it
                    // really holds; if it is not the wanted offset the frequency is written again.
                    Rig.Split = (OmniRig.RigParamX)PM_SPLITON;
                    // The log showed the radio's other VFO coming back to its OLD frequency about a
                    // second after split went on, whatever was written in that first second (the IC-7610
                    // has Main and Sub bands, not A and B, and brings the Sub band up when split starts).
                    // So the frequency is written once that has settled, and checked again after it.
                    //
                    // I AM DX: the frequency he is on now is where he TRANSMITS, and stays; the VFO he
                    // listens on moves up by the offset. After A=B both VFOs hold it, so it is the
                    // listening VFO that is written, and the transmit VFO is checked to still hold it.
                    _splitDxTxHz = Properties.Settings.Default.SplitIAmDx ? rx : 0;
                    EnforceSplitOffset(offKhz, 0);
                }
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                _writeableParamsCache = -1;
            }
        }

        // Looks again after the radio has had time to settle and, if the transmit VFO is not where it
        // was told to go, writes it again - up to three times.
        private bool _splitVfoAIsSelected = true;   // which slot (selected / other) VFO A is in now
        private double _splitPrevSel, _splitPrevOth;
        private DateTime? _splitLeaveSince;
        private double? _splitAnchorKhz;   // the main frequency when split was seen to start
        private double? _splitWantedKhz;   // set from the press of SPLIT until the radio has settled on it
        private long _splitDxTxHz;         // I am DX: the transmit frequency held while split is set up (0 = Chase DX)

        private void EnforceSplitOffset(double wantedKhz, int attempt)
        {
            _splitWantedKhz = wantedKhz;
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1200) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                bool again = false;
                try
                {
                    if (Rig == null || Rig.Status != OmniRig.RigStatusX.ST_ONLINE) return;
                    if (Rig.Split != (OmniRig.RigParamX)PM_SPLITON) return;   // he switched it off meanwhile
                    long rx = Rig.GetRxFrequency();
                    long tx = Rig.GetTxFrequency();
                    if (_splitDxTxHz > 0)
                    {
                        // I am DX: transmit stays on _splitDxTxHz, listening goes the offset above it.
                        bool txRight = Math.Abs(tx - _splitDxTxHz) < 50;
                        bool rxRight = Math.Abs(rx - (_splitDxTxHz + wantedKhz * 1000.0)) < 50;
                        if (attempt > 0 && txRight && rxRight) return;
                        if (attempt >= 4) return;
                        bool otherIsA = OtherVfoIsA(rx);
                        int listenHz = (int)Math.Round(_splitDxTxHz + wantedKhz * 1000.0);
                        if (!txRight) { if (otherIsA) Rig.FreqA = (int)_splitDxTxHz; else Rig.FreqB = (int)_splitDxTxHz; }
                        if (!rxRight) { if (otherIsA) Rig.FreqB = listenHz; else Rig.FreqA = listenHz; }
                        again = true;
                        EnforceSplitOffset(wantedKhz, attempt + 1);
                        return;
                    }
                    double now = ((double)tx - rx) / 1000.0;
                    if (attempt > 0 && Math.Abs(now - wantedKhz) < 0.05) return;
                    if (attempt >= 4) return;
                    int hz = (int)Math.Round(rx + wantedKhz * 1000.0);
                    if (OtherVfoIsA(rx)) Rig.FreqA = hz; else Rig.FreqB = hz;
                    again = true;
                    EnforceSplitOffset(wantedKhz, attempt + 1);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                finally
                {
                    if (!again)
                    {
                        _splitWantedKhz = null;
                        UpdateRadioPanel();
                    }
                }
            };
            timer.Start();
        }

        /// <summary>Switch split off if it is on; does nothing otherwise.</summary>
        internal void TurnSplitOffIfOn()
        {
            try
            {
                if (!RigCanSplit() || Rig.Status != OmniRig.RigStatusX.ST_ONLINE) return;
                if (Rig.Split == (OmniRig.RigParamX)PM_SPLITON) Rig.Split = (OmniRig.RigParamX)PM_SPLITOFF;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                _writeableParamsCache = -1;
            }
        }

        /// <summary>Chase DX: put the transmit VFO this many kHz above the main frequency.
        /// I am DX: put the listening VFO this many kHz above the transmit frequency, which stays.</summary>
        internal void SetSplitOffsetKhz(double offsetKhz)
        {
            try
            {
                if (!RigCanSplit() || Rig.Status != OmniRig.RigStatusX.ST_ONLINE) return;
                long rx = Rig.GetRxFrequency();
                if (rx <= 0) return;
                if (Properties.Settings.Default.SplitIAmDx)
                {
                    long tx = Rig.GetTxFrequency();
                    if (tx <= 0) return;
                    int listenHz = (int)Math.Round(tx + offsetKhz * 1000.0);
                    if (OtherVfoIsA(rx)) Rig.FreqB = listenHz; else Rig.FreqA = listenHz;
                    return;
                }
                int hz = (int)Math.Round(rx + offsetKhz * 1000.0);
                if (OtherVfoIsA(rx)) Rig.FreqA = hz; else Rig.FreqB = hz;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                _writeableParamsCache = -1;
            }
        }
    }
}
