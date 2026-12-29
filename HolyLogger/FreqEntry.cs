using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using HolyParser;

namespace HolyLogger
{
    internal enum FreqCheckKind { Empty, Ok, OutOfBand, Error, TwoBands }

    /// <summary>What a typed frequency turned out to be.</summary>
    internal sealed class FreqCheck
    {
        public FreqCheckKind Kind { get; private set; }
        public long Hz { get; private set; }          // the value read: Ok and OutOfBand
        public string Message { get; private set; }   // what to tell the operator: Error, OutOfBand, TwoBands
        public long[] Choices { get; private set; }   // TwoBands: the readings he picks from, lowest first

        public static FreqCheck Empty() { return new FreqCheck { Kind = FreqCheckKind.Empty }; }
        public static FreqCheck Ok(long hz) { return new FreqCheck { Kind = FreqCheckKind.Ok, Hz = hz }; }
        public static FreqCheck Error(string message) { return new FreqCheck { Kind = FreqCheckKind.Error, Message = message }; }
        public static FreqCheck OutOfBand(long hz, string message)
        {
            return new FreqCheck { Kind = FreqCheckKind.OutOfBand, Hz = hz, Message = message };
        }
        public static FreqCheck TwoBands(long[] choices, string message)
        {
            return new FreqCheck { Kind = FreqCheckKind.TwoBands, Choices = choices, Message = message };
        }
    }

    /// <summary>
    /// THE NO-CAT FREQUENCY BOX AS NINE FIELDS (his design, 2026-12-05). With CAT off the operator types
    /// the frequency himself, and his friends did not know whether 21.264 MHz was to be typed 21.264 or
    /// 21264 - the box used to want kHz, so 21.264 went into the log as 21.264 kHz without a word.
    ///
    /// The box always shows MHz.kHz.Hz with both dots drawn: empty it reads ___.___.___.
    ///
    /// WITHOUT A DOT IT IS A CALCULATOR (his rule, 2026-12-05): each digit comes in at the rightmost
    /// place and pushes the earlier ones one place left through the fixed dots - 7, then 71, 713, and
    /// 7130 reads ___.__7.130. On Enter the program decides the unit itself by where the bands are:
    /// 14 is MHz, 7130 and 144300 are kHz, 7130000 is Hz. The readings almost never land in two
    /// bands; where they do (3500, 10100) he is shown both and picks one - no retyping (his rule,
    /// 2026-12-08).
    ///
    /// A DOT (or a comma) SAYS "THESE WERE MHz": the digits so far move into the MHz group
    /// (__7.___.___), and the ones after it fill kHz, then Hz, from the left; kHz moves on to Hz by
    /// itself once it has its three digits. An empty kHz or Hz group counts as 000, so "21.264" is
    /// enough - but a group with one or two digits is a question, not an answer (21.26 is 21.260 or
    /// 21.026), and the operator is asked which he meant.
    ///
    /// Pure: no window, no settings - the main window does the showing and the asking.
    /// </summary>
    internal sealed class FreqEntry
    {
        // 5 MHz digits reach the 24 GHz band; 3 are drawn when there are fewer.
        public const int MaxMhzDigits = 5;
        // Without a dot: 11 digits hold QO-100's 10489.500.000 typed in Hz.
        public const int MaxPlainDigits = 11;
        public const string Example = "21.264.000";

        // Before a dot is typed (Group 0) this holds the plain run of digits, drawn from the right;
        // after it, the MHz digits.
        public string Mhz { get; private set; } = string.Empty;
        public string Khz { get; private set; } = string.Empty;
        public string Hz { get; private set; } = string.Empty;

        /// <summary>The group the next digit goes into: 0 MHz, 1 kHz, 2 Hz.</summary>
        public int Group { get; private set; }

        // True while the entry stands in the Hz group only because kHz filled up - no dot was typed
        // there. A dot typed now is the one he would have typed anyway, and Backspace goes straight
        // back into the kHz digits.
        private bool _autoAdvanced;

        public bool IsEmpty => Mhz.Length == 0 && Khz.Length == 0 && Hz.Length == 0;

        /// <summary>Every group full: a settled frequency, as Load leaves it.</summary>
        public bool IsComplete => Mhz.Length > 0 && Khz.Length == 3 && Hz.Length == 3;

        /// <summary>The frequency in Hz when IsComplete, else 0.</summary>
        public long Value => IsComplete
            ? long.Parse(Mhz, CultureInfo.InvariantCulture) * 1000000
              + long.Parse(Khz, CultureInfo.InvariantCulture) * 1000
              + long.Parse(Hz, CultureInfo.InvariantCulture)
            : 0;

        /// <summary>What the box reads as it stands, in Hz: no guessing, and the empty places count as 0.</summary>
        public long ShownHz
        {
            get
            {
                if (IsEmpty) return 0;
                string digits = NoDot ? Mhz : Mhz + Khz.PadRight(3, '0') + Hz.PadRight(3, '0');
                return long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long hz) ? hz : 0;
            }
        }

        /// <summary>True when no dot was typed: the number is still one plain run of digits.</summary>
        public bool NoDot => Group == 0;

        public void Clear()
        {
            Mhz = Khz = Hz = string.Empty;
            Group = 0;
            _autoAdvanced = false;
        }

        /// <summary>Fills every group from a frequency, as if it had been typed in full.</summary>
        public void Load(long hz)
        {
            Clear();
            if (hz <= 0) return;
            Mhz = (hz / 1000000).ToString(CultureInfo.InvariantCulture);
            Khz = (hz / 1000 % 1000).ToString("D3", CultureInfo.InvariantCulture);
            Hz = (hz % 1000).ToString("D3", CultureInfo.InvariantCulture);
            Group = 2;
        }

        /// <summary>False when the digit has nowhere to go.</summary>
        public bool TypeDigit(char d)
        {
            if (d < '0' || d > '9') return false;

            switch (Group)
            {
                case 0:
                    if (Mhz == "0") Mhz = string.Empty;   // a leading zero gives way
                    if (Mhz.Length >= MaxPlainDigits) return false;
                    Mhz += d;
                    return true;
                case 1:
                    if (Khz.Length >= 3) return false;
                    Khz += d;
                    if (Khz.Length == 3) { Group = 2; _autoAdvanced = true; }
                    return true;
                default:
                    if (Hz.Length >= 3) return false;
                    Hz += d;
                    return true;
            }
        }

        /// <summary>
        /// A dot or a comma: on to the next group. False when there is no next group, or when the digits
        /// before it are too many to be MHz.
        /// </summary>
        public bool TypeDot()
        {
            if (Group == 0)
            {
                if (Mhz.Length > MaxMhzDigits) return false;
                Group = 1;   // the digits so far become the MHz
                return true;
            }
            if (Group == 1) { Group = 2; _autoAdvanced = false; return true; }

            // In Hz because kHz filled up: this is the dot after the kHz, typed out of habit.
            if (Hz.Length == 0 && _autoAdvanced) { _autoAdvanced = false; return true; }

            // A THIRD DOT: 2.400.200.000 typed the way it is shown, so the first digits were GHz and
            // every group moves up one. Only when that lands in a band and the number as it stands does
            // not: 21.264.000 with a dot after it stays 21 MHz, and 10.116.000 stays 30M.
            if (Hz.Length == 3 && Khz.Length == 3 && (Mhz.Length == 1 || Mhz.Length == 2) && Mhz[0] != '0')
            {
                long asMhz = Value;
                if (BandOf(asMhz) == null && BandOf(asMhz * 1000) != null)
                {
                    Mhz += Khz;
                    Khz = Hz;
                    Hz = string.Empty;
                    _autoAdvanced = false;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Takes back the last thing typed - a digit, or the dot before an empty group.</summary>
        public bool Backspace()
        {
            if (Group == 2)
            {
                if (Hz.Length > 0) { Hz = Hz.Substring(0, Hz.Length - 1); return true; }
                if (_autoAdvanced)
                {
                    _autoAdvanced = false;
                    Group = 1;
                    Khz = Khz.Substring(0, Khz.Length - 1);
                    return true;
                }
                Group = 1;   // back over the dot
                return true;
            }
            if (Group == 1)
            {
                if (Khz.Length > 0) { Khz = Khz.Substring(0, Khz.Length - 1); return true; }
                Group = 0;   // back over the dot
                return true;
            }
            if (Mhz.Length > 0) { Mhz = Mhz.Substring(0, Mhz.Length - 1); return true; }
            return false;
        }

        /// <summary>
        /// The box while it is being typed in, every place drawn. No dot yet: the digits from the right,
        /// "___.__7.130". After a dot: MHz, then kHz and Hz from the left, "_21.26_.___".
        /// </summary>
        public string EditingText()
        {
            if (Group == 0) return PlainText();
            return MhzShown() + "." + Khz.PadRight(3, '_') + "." + Hz.PadRight(3, '_');
        }

        // The plain run of digits in groups of three from the right, at least nine places.
        private string PlainText()
        {
            string d = Mhz.Length < 9 ? Mhz.PadLeft(9, '_') : Mhz;
            string text = string.Empty;
            for (int end = d.Length; end > 0; end -= 3)
            {
                int start = Math.Max(0, end - 3);
                string group = d.Substring(start, end - start);
                text = text.Length == 0 ? group : group + "." + text;
            }
            return text;
        }

        /// <summary>Where the caret stands in EditingText: right after the last digit of the active group.</summary>
        public int CaretIndex()
        {
            if (Group == 0) return PlainText().Length;
            int m = MhzShown().Length;
            if (Group == 1) return m + 1 + Khz.Length;
            return m + 1 + 3 + 1 + Hz.Length;
        }

        private string MhzShown()
        {
            return Mhz.Length >= 3 ? WithGhzPoint(Mhz) : Mhz.PadLeft(3, '_');
        }

        // From 1 GHz up the MHz have a point of their own: 2.400 (his call, 2026-12-24).
        private static string WithGhzPoint(string mhz)
        {
            return mhz.Length > 3 ? mhz.Insert(mhz.Length - 3, ".") : mhz;
        }

        /// <summary>A frequency the way the LED shows it: 21.264.000, 2.400.200.000.</summary>
        public static string Format(long hz)
        {
            if (hz < 0) hz = 0;
            return WithGhzPoint((hz / 1000000).ToString(CultureInfo.InvariantCulture)) + "."
                   + (hz / 1000 % 1000).ToString("D3", CultureInfo.InvariantCulture) + "."
                   + (hz % 1000).ToString("D3", CultureInfo.InvariantCulture);
        }

        /// <summary>A button's text for one reading: "10.116.000  (30M)".</summary>
        public static string ChoiceText(long hz)
        {
            return Format(hz) + "  (" + BandOf(hz) + ")";
        }

        /// <summary>The amateur band a frequency is in, or null.</summary>
        public static string BandOf(long hz)
        {
            double mhz = hz / 1000000.0;
            var edge = HolyLogParser.BandEdgesMhz.FirstOrDefault(b => mhz >= b.Low && mhz <= b.High);
            return edge == null ? null : edge.Band;
        }

        /// <summary>What has been typed: no frequency, a frequency, or a mistake to explain.</summary>
        /// <param name="plainIsHz">Satellite mode: a run of digits with no dot is the Hz it reads as on
        /// the screen, never kHz or MHz (his rule, 2026-12-24): the other frequency stands beside it, and
        /// the two must agree digit for digit.</param>
        public FreqCheck Check(bool plainIsHz = false)
        {
            if (IsEmpty) return FreqCheck.Empty();

            if (Mhz.Length == 0)
                return FreqCheck.Error("Type the MHz first, then a dot." + Environment.NewLine + Environment.NewLine
                                       + "Example: " + Example);

            if (Khz.Length == 1 || Khz.Length == 2)
            {
                string hz = Hz.PadRight(3, '0');
                return FreqCheck.Error("The kHz part needs 3 digits." + Environment.NewLine + Environment.NewLine
                                       + "Did you mean " + Mhz + "." + Khz.PadRight(3, '0') + "." + hz
                                       + " or " + Mhz + "." + Khz.PadLeft(3, '0') + "." + hz + "?");
            }

            if (Hz.Length == 1 || Hz.Length == 2)
            {
                string khz = Khz.PadRight(3, '0');
                return FreqCheck.Error("The Hz part needs 3 digits." + Environment.NewLine + Environment.NewLine
                                       + "Did you mean " + Mhz + "." + khz + "." + Hz.PadRight(3, '0')
                                       + " or " + Mhz + "." + khz + "." + Hz.PadLeft(3, '0') + "?");
            }

            long mhzPart = long.Parse(Mhz, CultureInfo.InvariantCulture);
            long khzPart = Khz.Length == 0 ? 0 : long.Parse(Khz, CultureInfo.InvariantCulture);
            long hzPart = Hz.Length == 0 ? 0 : long.Parse(Hz, CultureInfo.InvariantCulture);
            long value = mhzPart * 1000000 + khzPart * 1000 + hzPart;

            if (value == 0)
                return FreqCheck.Error("0 is not a frequency." + Environment.NewLine + Environment.NewLine
                                       + "Example: " + Example);

            if (NoDot && plainIsHz) value = mhzPart;
            else if (NoDot)
            {
                // One run of digits: Hz, kHz or MHz, whichever lands in a band.
                var readings = new[] { mhzPart, mhzPart * 1000, mhzPart * 1000000 }
                    .Where(hz => BandOf(hz) != null)
                    .ToList();

                // Fits two bands (10116: 30M or 3CM). He picks one from buttons rather than typing it
                // again with a dot (his rule, 2026-12-08). Lowest first: the HF reading is the usual one.
                if (readings.Count > 1)
                    return FreqCheck.TwoBands(readings.OrderBy(hz => hz).ToArray(),
                                              Mhz + " fits two bands." + Environment.NewLine + Environment.NewLine
                                              + "Which one did you mean?");
                if (readings.Count == 1) return FreqCheck.Ok(readings[0]);

                // In no band whichever way it is read. Up to 3 digits it is taken as MHz (a short wave
                // station, say) and the band question below decides. More than that: say it is not in a
                // ham band, and nothing else (his wording, 2026-12-05) - the dot was never the mistake.
                // The reading shown is the one nearest a band in MHz, which is the one he meant: 24563
                // shows as 24.563.000 (by 12M), not as 24563 MHz or 24563 Hz.
                if (Mhz.Length > 3)
                {
                    long nearest = new[] { mhzPart, mhzPart * 1000, mhzPart * 1000000 }
                        .OrderBy(MhzFromNearestBand).First();
                    return FreqCheck.Error(Format(nearest) + " is not in a ham band.");
                }
                value = mhzPart * 1000000;
            }

            if (BandOf(value) == null) return FreqCheck.OutOfBand(value, OutOfBandMessage(value));
            return FreqCheck.Ok(value);
        }

        /// <summary>How far a frequency is from the nearest band, in MHz; 0 inside one. Not counting 2190m and
        /// 630m: down there every small number is "near", and 24563 would be read as 0.024.563.</summary>
        private static double MhzFromNearestBand(long hz)
        {
            double mhz = hz / 1000000.0;
            return HolyLogParser.BandEdgesMhz.Where(b => b.Low >= 1)
                .Min(b => mhz < b.Low ? b.Low - mhz : (mhz > b.High ? mhz - b.High : 0));
        }

        /// <summary>"21.500.000 is not in a ham band" and the band nearest to it.</summary>
        public static string OutOfBandMessage(long hz)
        {
            double mhz = hz / 1000000.0;
            var near = HolyLogParser.BandEdgesMhz
                .OrderBy(b => mhz < b.Low ? b.Low - mhz : (mhz > b.High ? mhz - b.High : 0))
                .First();
            return Format(hz) + " is not in a ham band." + Environment.NewLine + Environment.NewLine
                   + "The nearest band is " + near.Band + ":" + Environment.NewLine
                   + Format((long)Math.Round(near.Low * 1000000)) + " to "
                   + Format((long)Math.Round(near.High * 1000000));
        }

        private static readonly Regex PastedNumber =
            new Regex(@"^(\d+(?:\.\d+)*)([a-zA-Z]*)$", RegexOptions.CultureInvariant);

        /// <summary>
        /// A frequency pasted from somewhere else: 21.264.000, 21.264 (MHz), 21264.000 (kHz, the old
        /// box), 21264000 (Hz), with or without MHz / kHz / Hz after it. A number with no unit is read
        /// as MHz, kHz or Hz - whichever lands in a band first - and as MHz when none does.
        /// </summary>
        public static bool TryParsePasted(string text, out long hz)
        {
            hz = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string t = new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray()).Replace(',', '.');
            Match m = PastedNumber.Match(t);
            if (!m.Success) return false;

            string number = m.Groups[1].Value;
            string unit = m.Groups[2].Value.ToLowerInvariant();
            if (unit.Length > 0 && unit != "mhz" && unit != "khz" && unit != "hz") return false;

            string[] parts = number.Split('.');
            if (parts.Length == 3)
            {
                if (parts[1].Length != 3 || parts[2].Length != 3) return false;
                hz = long.Parse(parts[0], CultureInfo.InvariantCulture) * 1000000
                     + long.Parse(parts[1], CultureInfo.InvariantCulture) * 1000
                     + long.Parse(parts[2], CultureInfo.InvariantCulture);
                return hz > 0;
            }
            if (parts.Length == 4)   // GHz.MHz.kHz.Hz, the way the box shows it: 2.400.200.000
            {
                if (parts[1].Length != 3 || parts[2].Length != 3 || parts[3].Length != 3) return false;
                return long.TryParse(string.Concat(parts), NumberStyles.None, CultureInfo.InvariantCulture, out hz) && hz > 0;
            }
            if (parts.Length > 4) return false;

            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || v <= 0)
                return false;

            double factor;
            if (unit == "mhz") factor = 1000000;
            else if (unit == "khz") factor = 1000;
            else if (unit == "hz") factor = 1;
            else if (BandOf((long)Math.Round(v * 1000000)) != null) factor = 1000000;
            else if (BandOf((long)Math.Round(v * 1000)) != null) factor = 1000;
            else if (BandOf((long)Math.Round(v)) != null) factor = 1;
            else factor = 1000000;

            hz = (long)Math.Round(v * factor);
            return hz > 0;
        }
    }
}
