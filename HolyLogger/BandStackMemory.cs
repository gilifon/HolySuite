using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace HolyLogger
{
    /// <summary>
    /// The Radio Control Panel's band memory, copied from the IC-7610's "band stacking register": three
    /// memories for every band, each a frequency and a mode, one to three, in fixed places.
    ///
    /// Pressing a band button goes to the most recent memory of that band - where the radio was when it
    /// last left it - and pressing the button of the band the radio is already on steps to the next
    /// memory, round the three. While the radio sits on a band the memory in use follows it (frequency
    /// and mode), so leaving a band saves where it was, and tuning inside a band overwrites the memory
    /// in use, as on the radio.
    ///
    /// A band with no memory yet gets three equal memories: the band's SSB frequency from the Options
    /// page, in SSB (30m: its CW frequency, in CW). Kept in the user settings (BandStacks).
    /// </summary>
    internal static class BandStackMemory
    {
        internal sealed class Slot
        {
            public double Khz;
            public string Mode;
            // Still the Options page RTTY frequency (the signal), not yet a dial reading: with AFSK the
            // radio's dial goes 2.125 kHz above it.
            public bool FromRttyPreset;
        }

        private static Dictionary<string, List<Slot>> _stacks;
        // Which of a band's memories is the one in use (0-based). The memories keep their places - the
        // number shown on the band button is this index plus one, so it must not change by itself.
        private static Dictionary<string, int> _current;
        private static DateTime _quietUntilUtc = DateTime.MinValue;
        // A band press in progress: the memory takes nothing from the radio until the radio is AT the
        // recalled frequency (his rule: the button moves the radio, the radio does not move the memory).
        private static bool _waiting;
        private static double _waitTargetKhz, _waitFromKhz;
        private static DateTime _waitUntilUtc;

        private static readonly string[] Modes = { "SSB", "CW", "RTTY", "AM", "FM" };

        private static void EnsureLoaded()
        {
            if (_stacks != null) return;
            _stacks = new Dictionary<string, List<Slot>>(StringComparer.OrdinalIgnoreCase);
            _current = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string text = Properties.Settings.Default.BandStacks ?? string.Empty;
                foreach (var bandPart in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = bandPart.IndexOf('=');
                    if (eq <= 0) continue;
                    var list = new List<Slot>();
                    string slotText = bandPart.Substring(eq + 1);
                    int at = slotText.IndexOf('@');
                    int cur = 0;
                    if (at >= 0)
                    {
                        int.TryParse(slotText.Substring(at + 1), out cur);
                        slotText = slotText.Substring(0, at);
                    }
                    foreach (var slotPart in slotText.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var f = slotPart.Split('|');
                        double khz;
                        if (f.Length < 2 || !double.TryParse(f[0], NumberStyles.Float, CultureInfo.InvariantCulture, out khz) || khz <= 0) continue;
                        if (!Modes.Contains(f[1], StringComparer.OrdinalIgnoreCase)) continue;
                        list.Add(new Slot { Khz = khz, Mode = f[1].ToUpperInvariant(), FromRttyPreset = f.Length > 2 && f[2] == "p" });
                    }
                    if (list.Count > 0)
                    {
                        _stacks[bandPart.Substring(0, eq)] = list;
                        _current[bandPart.Substring(0, eq)] = cur >= 0 && cur < list.Count ? cur : 0;
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static void Save()
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var pair in _stacks)
                {
                    if (sb.Length > 0) sb.Append(';');
                    sb.Append(pair.Key).Append('=');
                    sb.Append(string.Join(",", pair.Value.Select(s =>
                        s.Khz.ToString("0.###", CultureInfo.InvariantCulture) + "|" + s.Mode + (s.FromRttyPreset ? "|p" : ""))));
                    int cur;
                    sb.Append('@').Append(_current.TryGetValue(pair.Key, out cur) ? cur : 0);
                }
                Properties.Settings.Default.BandStacks = sb.ToString();
                SettingsFlush.RequestSave();   // the debounced save every other window uses
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        /// <summary>The band's memories, most recent first; made from the Options frequencies the first time.</summary>
        private static List<Slot> StackOf(RadioBandPreset band)
        {
            EnsureLoaded();
            List<Slot> list;
            if (_stacks.TryGetValue(band.Name, out list) && list.Count > 0) return list;

            // A new band starts with all three memories the same: the band's SSB frequency from the
            // Options table, in SSB - the most used mode (his rule). 30m has no phone, so there all
            // three are its CW frequency, in CW. A band with no SSB frequency in the table uses CW too.
            list = new List<Slot>();
            bool cw = string.Equals(band.Name, "30m", StringComparison.OrdinalIgnoreCase) || band.SsbKhz <= 0;
            double khz = cw ? band.CwKhz : band.SsbKhz;
            if (khz > 0)
                for (int i = 0; i < 3; i++)
                    list.Add(new Slot { Khz = khz, Mode = cw ? "CW" : "SSB" });
            _stacks[band.Name] = list;
            _current[band.Name] = 0;
            return list;
        }

        /// <summary>Where the radio was when it last left this band (or is now, if it is on it).</summary>
        public static Slot Latest(RadioBandPreset band)
        {
            var list = StackOf(band);
            return list.Count > 0 ? list[CurrentIndex(band, list)] : null;
        }

        private static int CurrentIndex(RadioBandPreset band, List<Slot> list)
        {
            int cur;
            return _current.TryGetValue(band.Name, out cur) && cur >= 0 && cur < list.Count ? cur : 0;
        }

        /// <summary>The number (1, 2 or 3) of the memory this band is in - what the band button shows.</summary>
        public static int CurrentNumber(RadioBandPreset band)
        {
            var list = StackOf(band);
            return list.Count == 0 ? 0 : CurrentIndex(band, list) + 1;
        }

        /// <summary>The band button pressed again: on to the next memory, round the three.</summary>
        public static Slot Next(RadioBandPreset band)
        {
            var list = StackOf(band);
            if (list.Count == 0) return null;
            int cur = CurrentIndex(band, list);
            if (list.Count > 1)
            {
                cur = (cur + 1) % list.Count;
                _current[band.Name] = cur;
                Save();
            }
            return list[cur];
        }

        /// <summary>
        /// The radio is on this band at this frequency and mode: the memory in use follows it. Not while
        /// a panel press is still being carried out - the radio then still reports where it came from,
        /// and that must not overwrite the memory it is on its way to.
        /// </summary>
        public static void Observe(RadioBandPreset band, double khz, string mode)
        {
            if (DateTime.UtcNow < _quietUntilUtc) return;
            if (_waiting)
            {
                if (Math.Abs(khz - _waitTargetKhz) < 0.05)
                    _waiting = false;                       // arrived: from now on the memory follows the radio
                else if (DateTime.UtcNow < _waitUntilUtc)
                    return;                                 // still on its way
                else if (Math.Abs(khz - _waitFromKhz) < 0.05)
                    return;                                 // never moved: keep the memory as it is
                else
                {
                    Log.Warn("Band memory: radio did not arrive at " + _waitTargetKhz + " kHz, it is at " + khz + " kHz - following it");
                    _waiting = false;                       // he tuned somewhere else himself
                }
            }
            Remember(band, khz, mode);
        }

        /// <summary>
        /// Puts this frequency and mode into the band's memory in use at once, without waiting for the
        /// radio to report it: a mode button pressed and the band left a moment later must still leave
        /// the new mode in the memory (the radio's own report comes only on OmniRig's next poll).
        /// </summary>
        public static void Remember(RadioBandPreset band, double khz, string mode)
        {
            if (band == null || khz <= 0 || string.IsNullOrEmpty(mode)) return;
            mode = mode.ToUpperInvariant();
            if (!Modes.Contains(mode)) return;

            var list = StackOf(band);
            if (list.Count == 0) { list.Add(new Slot { Khz = khz, Mode = mode }); Save(); return; }
            var s = list[CurrentIndex(band, list)];
            if (Math.Abs(s.Khz - khz) < 0.0005 && s.Mode == mode) return;
            s.Khz = khz;
            s.Mode = mode;
            s.FromRttyPreset = false;
            Save();
        }

        /// <summary>Forgets every band's memories: each band starts again from the Options table.</summary>
        public static void ResetAll()
        {
            EnsureLoaded();
            _stacks.Clear();
            _current.Clear();
            Save();
        }

        /// <summary>
        /// A band button sent the radio from fromKhz to targetKhz: nothing the radio reports goes into the
        /// memory until it reports targetKhz. If it has not got there in 5 seconds, a frequency other than
        /// the one it left from means he tuned it himself, and the memory follows again.
        /// </summary>
        public static void WaitForArrival(double fromKhz, double targetKhz)
        {
            _waiting = true;
            _waitFromKhz = fromKhz;
            _waitTargetKhz = targetKhz;
            _waitUntilUtc = DateTime.UtcNow.AddSeconds(5);
        }

        /// <summary>Ignore what the radio reports for a moment: a panel press has just sent it somewhere.</summary>
        public static void PauseObserving(int milliseconds)
        {
            _quietUntilUtc = DateTime.UtcNow.AddMilliseconds(milliseconds);
        }
    }
}
