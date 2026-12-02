using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace HolyLogger
{
    /// <summary>
    /// The Radio Control Panel's band memory, copied from the IC-7610's "band stacking register": three
    /// memories for every band, each a frequency and a mode, most recent first.
    ///
    /// Pressing a band button goes to the most recent memory of that band - where the radio was when it
    /// last left it - and pressing the button of the band the radio is already on steps to the next
    /// memory, round the three. While the radio sits on a band the first memory follows it (frequency
    /// and mode), so leaving a band saves where it was, and tuning inside a band overwrites the memory
    /// in use, as on the radio.
    ///
    /// A band with no memory yet starts from the Options page frequencies: the SSB, CW and RTTY
    /// frequencies of the band become its first memories. Kept in the user settings (BandStacks).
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
        private static DateTime _quietUntilUtc = DateTime.MinValue;

        private static readonly string[] Modes = { "SSB", "CW", "RTTY", "AM", "FM" };

        private static void EnsureLoaded()
        {
            if (_stacks != null) return;
            _stacks = new Dictionary<string, List<Slot>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string text = Properties.Settings.Default.BandStacks ?? string.Empty;
                foreach (var bandPart in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = bandPart.IndexOf('=');
                    if (eq <= 0) continue;
                    var list = new List<Slot>();
                    foreach (var slotPart in bandPart.Substring(eq + 1).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var f = slotPart.Split('|');
                        double khz;
                        if (f.Length < 2 || !double.TryParse(f[0], NumberStyles.Float, CultureInfo.InvariantCulture, out khz) || khz <= 0) continue;
                        if (!Modes.Contains(f[1], StringComparer.OrdinalIgnoreCase)) continue;
                        list.Add(new Slot { Khz = khz, Mode = f[1].ToUpperInvariant(), FromRttyPreset = f.Length > 2 && f[2] == "p" });
                    }
                    if (list.Count > 0) _stacks[bandPart.Substring(0, eq)] = list;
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

            list = new List<Slot>();
            if (band.SsbKhz > 0) list.Add(new Slot { Khz = band.SsbKhz, Mode = "SSB" });
            if (band.CwKhz > 0) list.Add(new Slot { Khz = band.CwKhz, Mode = "CW" });
            if (band.RttyKhz > 0) list.Add(new Slot { Khz = band.RttyKhz, Mode = "RTTY", FromRttyPreset = true });
            _stacks[band.Name] = list;
            return list;
        }

        /// <summary>Where the radio was when it last left this band (or is now, if it is on it).</summary>
        public static Slot Latest(RadioBandPreset band)
        {
            var list = StackOf(band);
            return list.Count > 0 ? list[0] : null;
        }

        /// <summary>The band button pressed again: on to the next memory, round the three.</summary>
        public static Slot Next(RadioBandPreset band)
        {
            var list = StackOf(band);
            if (list.Count == 0) return null;
            if (list.Count > 1)
            {
                var first = list[0];
                list.RemoveAt(0);
                list.Add(first);
                Save();
            }
            return list[0];
        }

        /// <summary>
        /// The radio is on this band at this frequency and mode: the first memory follows it. Not while
        /// a panel press is still being carried out - the radio then still reports where it came from,
        /// and that must not overwrite the memory it is on its way to.
        /// </summary>
        public static void Observe(RadioBandPreset band, double khz, string mode)
        {
            if (band == null || khz <= 0 || string.IsNullOrEmpty(mode)) return;
            if (DateTime.UtcNow < _quietUntilUtc) return;
            mode = mode.ToUpperInvariant();
            if (!Modes.Contains(mode)) return;

            var list = StackOf(band);
            if (list.Count == 0) { list.Add(new Slot { Khz = khz, Mode = mode }); Save(); return; }
            var s = list[0];
            if (Math.Abs(s.Khz - khz) < 0.0005 && s.Mode == mode) return;
            s.Khz = khz;
            s.Mode = mode;
            s.FromRttyPreset = false;
            Save();
        }

        /// <summary>Ignore what the radio reports for a moment: a panel press has just sent it somewhere.</summary>
        public static void PauseObserving(int milliseconds)
        {
            _quietUntilUtc = DateTime.UtcNow.AddMilliseconds(milliseconds);
        }
    }
}
