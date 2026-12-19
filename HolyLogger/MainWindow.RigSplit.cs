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

        // ---- split in the log ----------------------------------------------------------------------
        //
        // EVERY STEP OF SPLIT IS WRITTEN TO THE LOG (his request, 2026-12-19). A friend's FT-891 went
        // to split when SPLIT was pressed, but the panel never showed it - and his log had not one
        // word about split to say why. Now a press, what was sent, what the radio answered at each
        // check, and what the panel made of it are all there, together with the one fact that
        // differs from PC to PC: what the radio's OmniRig file can SET and what it can REPORT. A file
        // that sets split but does not report it leaves the radio in split and the panel dark.
        private const string SplitTag = "SPLIT  ";

        private static string SplitParamName(int raw)
        {
            switch (raw)
            {
                case PM_SPLITON: return "ON";
                case PM_SPLITOFF: return "OFF";
                case PM_UNKNOWN: return "NOT REPORTED";
                case PM_VFOAA: return "AA";
                case PM_VFOAB: return "AB";
                case PM_VFOBA: return "BA";
                case PM_VFOBB: return "BB";
                case PM_VFOA: return "A";
                case PM_VFOB: return "B";
                default: return "0x" + raw.ToString("X8", CultureInfo.InvariantCulture);
            }
        }

        // What the radio (through OmniRig) says right now. Never throws: this is only for the log.
        private string SplitRadioNow()
        {
            try
            {
                if (Rig == null) return "no radio";
                return "radio says split=" + SplitParamName((int)Rig.Split) + " vfo=" + SplitParamName((int)Rig.Vfo)
                     + " | listen=" + Rig.GetRxFrequency() + " transmit=" + Rig.GetTxFrequency()
                     + " | A=" + Rig.FreqA + " B=" + Rig.FreqB;
            }
            catch (Exception ex) { return "radio state not readable (" + ex.Message + ")"; }
        }

        // What this radio's OmniRig file can set and can report. Never throws.
        private string SplitRadioFile()
        {
            try
            {
                if (Rig == null) return "no radio";
                int w = (int)Rig.WriteableParams, r = (int)Rig.ReadableParams;
                Func<int, int, string> yn = (bits, bit) => (bits & bit) != 0 ? "yes" : "NO";
                return "radio=" + Rig.RigType
                     + " | its OmniRig file can SET: split on=" + yn(w, PM_SPLITON) + " split off=" + yn(w, PM_SPLITOFF)
                     + " A=" + yn(w, PM_FREQA) + " B=" + yn(w, PM_FREQB) + " A=B=" + yn(w, PM_VFOEQUAL)
                     + " | can REPORT: split on=" + yn(r, PM_SPLITON) + " split off=" + yn(r, PM_SPLITOFF)
                     + " A=" + yn(r, PM_FREQA) + " B=" + yn(r, PM_FREQB)
                     + " vfo AA=" + yn(r, PM_VFOAA) + " AB=" + yn(r, PM_VFOAB);
            }
            catch (Exception ex) { return "radio file not readable (" + ex.Message + ")"; }
        }

        // One line whenever what the panel shows about split changes (called from UpdateRadioPanel,
        // which runs at every report from the radio - so only a CHANGE is written). The first line of
        // a run also carries what the radio's file can do.
        private string _splitSeenLogged;

        private void LogSplitSeen(bool online, bool canSplit, bool? splitOn, double txKhz)
        {
            try
            {
                if (!online) return;
                string seen = !canSplit ? "the SPLIT button is disabled: the radio file cannot set split"
                            : splitOn == true ? (txKhz > 0 ? "ON, TX row open" : "ON, but TX row CLOSED (no transmit frequency)")
                            : splitOn == false ? "OFF"
                            : "NOT REPORTED by the radio: lamp dark, TX row closed, offset box off";
                if (seen == _splitSeenLogged) return;
                bool first = _splitSeenLogged == null;
                _splitSeenLogged = seen;
                Log.Warn(SplitTag + "the panel shows: " + seen + " | " + SplitRadioNow()
                         + (first || !canSplit || splitOn == null ? " | " + SplitRadioFile() : ""));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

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
                bool toB = OtherVfoIsA(rx);
                Log.Warn(SplitTag + "I am DX: listening went outside From..To, put back to +" + upKhz.ToString("0.###", CultureInfo.InvariantCulture)
                         + " kHz: wrote " + (toB ? "B=" : "A=") + listenHz + " | before: " + SplitRadioNow());
                if (toB) Rig.FreqB = listenHz; else Rig.FreqA = listenHz;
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
                if (!RigCanSplit() || Rig.Status != OmniRig.RigStatusX.ST_ONLINE)
                {
                    Log.Warn(SplitTag + "SPLIT pressed, NOTHING SENT: the radio is not online or its file cannot set split | " + SplitRadioFile());
                    return;
                }

                Log.Warn(SplitTag + "SPLIT pressed | side=" + (Properties.Settings.Default.SplitIAmDx ? "I am DX" : "Chase DX")
                         + " | From " + fromKhz + " To " + toKhz + " kHz | " + SplitRadioNow() + " | " + SplitRadioFile());

                if (Rig.Split == (OmniRig.RigParamX)PM_SPLITON)
                {
                    Rig.Split = (OmniRig.RigParamX)PM_SPLITOFF;
                    Log.Warn(SplitTag + "split OFF sent (the radio said split was on)");
                }
                else
                {
                    long rx = Rig.GetRxFrequency();
                    if (rx <= 0)
                    {
                        Log.Warn(SplitTag + "split ON NOT SENT: the radio gives no listening frequency");
                        return;
                    }
                    bool otherIsA = OtherVfoIsA(rx);
                    // Always starts at the From value: a leftover frequency on the other VFO (say +5
                    // from an earlier SSB split) is no guide for this one.
                    double offKhz = fromKhz;

                    // The other VFO must be in the SAME MODE as the main one, and the radio's mode
                    // commands only touch the VFO that is selected - writing its frequency leaves its old
                    // mode as it was. "A=B" (pmVfoEqual) copies the main VFO to the other one, mode
                    // included, so it goes first; the frequency is written after it.
                    bool equalSent = (_writeableParamsCache & PM_VFOEQUAL) != 0;
                    if (equalSent)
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
                    Log.Warn(SplitTag + "split ON sent | A=B " + (equalSent ? "sent first" : "NOT in the radio file, not sent")
                             + " | wanted: " + (_splitDxTxHz > 0
                                 ? "transmit stays on " + rx + ", listen " + offKhz.ToString("0.###", CultureInfo.InvariantCulture) + " kHz above it"
                                 : "listen stays on " + rx + ", transmit " + offKhz.ToString("0.###", CultureInfo.InvariantCulture) + " kHz above it")
                             + " | first check in 1.2 s");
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
                    string check = SplitTag + "check " + (attempt + 1) + " (wanted +" + wantedKhz.ToString("0.###", CultureInfo.InvariantCulture) + " kHz): ";
                    if (Rig == null || Rig.Status != OmniRig.RigStatusX.ST_ONLINE)
                    {
                        Log.Warn(check + "STOPPED, the radio is not online");
                        return;
                    }
                    if (Rig.Split != (OmniRig.RigParamX)PM_SPLITON)   // he switched it off meanwhile - or the radio's file does not report split
                    {
                        Log.Warn(check + "STOPPED, the radio does NOT report split on, so no frequency was written | "
                                 + SplitRadioNow() + " | " + SplitRadioFile());
                        return;
                    }
                    long rx = Rig.GetRxFrequency();
                    long tx = Rig.GetTxFrequency();
                    if (_splitDxTxHz > 0)
                    {
                        // I am DX: transmit stays on _splitDxTxHz, listening goes the offset above it.
                        bool txRight = Math.Abs(tx - _splitDxTxHz) < 50;
                        bool rxRight = Math.Abs(rx - (_splitDxTxHz + wantedKhz * 1000.0)) < 50;
                        if (attempt > 0 && txRight && rxRight) { Log.Warn(check + "as wanted, done | " + SplitRadioNow()); return; }
                        if (attempt >= 4) { Log.Warn(check + "GAVE UP, the radio is still not where it was told | " + SplitRadioNow()); return; }
                        bool otherIsA = OtherVfoIsA(rx);
                        int listenHz = (int)Math.Round(_splitDxTxHz + wantedKhz * 1000.0);
                        Log.Warn(check + "before: " + SplitRadioNow() + " | writing"
                                 + (!txRight ? " transmit " + (otherIsA ? "A=" : "B=") + _splitDxTxHz : "")
                                 + (!rxRight ? " listen " + (otherIsA ? "B=" : "A=") + listenHz : "")
                                 + (txRight && rxRight ? " nothing (already right), looking once more" : ""));
                        if (!txRight) { if (otherIsA) Rig.FreqA = (int)_splitDxTxHz; else Rig.FreqB = (int)_splitDxTxHz; }
                        if (!rxRight) { if (otherIsA) Rig.FreqB = listenHz; else Rig.FreqA = listenHz; }
                        again = true;
                        EnforceSplitOffset(wantedKhz, attempt + 1);
                        return;
                    }
                    double now = ((double)tx - rx) / 1000.0;
                    if (attempt > 0 && Math.Abs(now - wantedKhz) < 0.05) { Log.Warn(check + "as wanted, done | " + SplitRadioNow()); return; }
                    if (attempt >= 4) { Log.Warn(check + "GAVE UP, the radio is still not where it was told | " + SplitRadioNow()); return; }
                    int hz = (int)Math.Round(rx + wantedKhz * 1000.0);
                    bool txIsA = OtherVfoIsA(rx);
                    Log.Warn(check + "before: " + SplitRadioNow() + " | writing transmit " + (txIsA ? "A=" : "B=") + hz);
                    if (txIsA) Rig.FreqA = hz; else Rig.FreqB = hz;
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
                if (Rig.Split == (OmniRig.RigParamX)PM_SPLITON)
                {
                    Rig.Split = (OmniRig.RigParamX)PM_SPLITOFF;
                    Log.Warn(SplitTag + "split OFF sent by the program (side changed, or the frequency left the station)");
                }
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
                    bool listenIsB = OtherVfoIsA(rx);
                    Log.Warn(SplitTag + "offset +" + offsetKhz.ToString("0.###", CultureInfo.InvariantCulture) + " kHz asked (I am DX): writing listen "
                             + (listenIsB ? "B=" : "A=") + listenHz + " | before: " + SplitRadioNow());
                    if (listenIsB) Rig.FreqB = listenHz; else Rig.FreqA = listenHz;
                    return;
                }
                int hz = (int)Math.Round(rx + offsetKhz * 1000.0);
                bool txIsA = OtherVfoIsA(rx);
                Log.Warn(SplitTag + "offset +" + offsetKhz.ToString("0.###", CultureInfo.InvariantCulture) + " kHz asked (Chase DX): writing transmit "
                         + (txIsA ? "A=" : "B=") + hz + " | before: " + SplitRadioNow());
                if (txIsA) Rig.FreqA = hz; else Rig.FreqB = hz;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                _writeableParamsCache = -1;
            }
        }
    }
}
