using System;

namespace HolyLogger.Tests
{
    // THE NO-CAT FREQUENCY BOX (FreqEntry): nine places MHz.kHz.Hz, what may be typed into them, and
    // the mistakes that are explained instead of logged.
    public static class FreqEntryTests
    {
        static FreqEntry Typed(string keys)
        {
            var e = new FreqEntry();
            foreach (char c in keys)
            {
                if (c == '.' || c == ',') e.TypeDot();
                else e.TypeDigit(c);
            }
            return e;
        }

        static long OkHz(string keys)
        {
            FreqCheck c = Typed(keys).Check();
            Check.Equal(FreqCheckKind.Ok, c.Kind, keys + " kind (" + c.Message + ")");
            return c.Hz;
        }

        static string ErrorOf(string keys)
        {
            FreqCheck c = Typed(keys).Check();
            Check.Equal(FreqCheckKind.Error, c.Kind, keys + " kind");
            return c.Message;
        }

        [Test] public static void Empty_box_draws_all_nine_places()
        {
            var e = new FreqEntry();
            Check.Equal("___.___.___", e.EditingText());
            Check.Equal(FreqCheckKind.Empty, e.Check().Kind, "empty");
        }

        [Test] public static void Digits_fill_the_places_as_they_are_typed()
        {
            Check.Equal("_21.___.___", Typed("21.").EditingText());
            Check.Equal("_21.26_.___", Typed("21.26").EditingText());
            Check.Equal("_21.264.___", Typed("21.264").EditingText());
            Check.Equal("_21.264.5__", Typed("21.2645").EditingText());
            Check.Equal("144.300.000", Typed("144.300000").EditingText());
            Check.Equal("2.400.___.___", Typed("2400.").EditingText());
        }

        [Test] public static void Without_a_dot_digits_come_in_from_the_right_like_a_calculator()
        {
            Check.Equal("___.___.__7", Typed("7").EditingText());
            Check.Equal("___.___._71", Typed("71").EditingText());
            Check.Equal("___.___.713", Typed("713").EditingText());
            Check.Equal("___.__7.130", Typed("7130").EditingText());
            Check.Equal("144.300.000", Typed("144300000").EditingText());
            Check.Equal("1.048.950.000", Typed("1048950000").EditingText());
            Check.Equal("__7.___.___", Typed("7.").EditingText(), "the dot moves the digits into MHz");
            var e = Typed("7.");
            e.Backspace();
            Check.Equal("___.___.__7", e.EditingText(), "back over the dot, back to the calculator");
        }

        [Test] public static void The_caret_stands_where_the_next_digit_goes()
        {
            Check.Equal(11, Typed("21").CaretIndex(), "no dot: at the right end");
            Check.Equal(4, Typed("21.").CaretIndex(), "after the dot: the first kHz place");
            Check.Equal(6, Typed("21.26").CaretIndex(), "kHz");
            Check.Equal(8, Typed("21.264").CaretIndex(), "Hz, after kHz filled up");
        }

        [Test] public static void Dotted_entries_read_as_MHz_kHz_Hz()
        {
            Check.Equal(21264000L, OkHz("21.264"), "Hz left empty");
            Check.Equal(21264000L, OkHz("21.264.000"), "all typed");
            Check.Equal(21264000L, OkHz("21,264"), "comma");
            Check.Equal(21000000L, OkHz("21."), "kHz left empty");
            Check.Equal(21000000L, OkHz("21"), "MHz only");
            Check.Equal(7074500L, OkHz("7.074.500"), "Hz");
            Check.Equal(144300000L, OkHz("144.300"), "2m");
            Check.Equal(2400075000L, OkHz("2400.075"), "13cm");
            Check.Equal(10489500000L, OkHz("10489.500"), "3cm");
        }

        [Test] public static void A_dot_after_a_full_kHz_group_is_taken_as_typed_out_of_habit()
        {
            var e = Typed("21.264");
            Check.True(e.TypeDot(), "the habit dot");
            e.TypeDigit('5'); e.TypeDigit('0'); e.TypeDigit('0');
            Check.Equal(21264500L, e.Check().Hz, "value");
            Check.False(e.TypeDot(), "no group after Hz");
        }

        [Test] public static void Without_a_dot_the_number_is_read_by_where_the_bands_are()
        {
            Check.Equal(21264000L, OkHz("21264"), "kHz 15m");
            Check.Equal(7074000L, OkHz("7074"), "kHz 40m");
            Check.Equal(1840000L, OkHz("1840"), "kHz 160m");
            Check.Equal(50125000L, OkHz("50125"), "kHz 6m");
            Check.Equal(432000000L, OkHz("432"), "MHz 70cm");
            Check.Equal(2400000000L, OkHz("2400"), "MHz 13cm");
            Check.Equal(1296000000L, OkHz("1296"), "MHz 23cm");
            Check.Equal(7130000L, OkHz("7130"), "kHz 40m");
            Check.Equal(14000000L, OkHz("14"), "MHz 20m");
            Check.Equal(144300000L, OkHz("144300"), "kHz 2m");
            Check.Equal(7130000L, OkHz("7130000"), "Hz 40m");
            Check.Equal(21264000L, OkHz("21264000"), "Hz 15m");
        }

        static long[] ChoicesOf(string keys)
        {
            FreqCheck c = Typed(keys).Check();
            Check.Equal(FreqCheckKind.TwoBands, c.Kind, keys + " kind");
            return c.Choices;
        }

        [Test] public static void A_number_that_fits_two_bands_offers_both()
        {
            long[] c = ChoicesOf("10116");
            Check.Equal(2, c.Length, "10116 two choices");
            Check.Equal(10116000L, c[0], "30m first");
            Check.Equal(10116000000L, c[1], "3cm second");
            Check.Equal("10.116.000  (30M)", FreqEntry.ChoiceText(c[0]), "button text");
            Check.True(Typed("10116").Check().Message.Contains("10116 fits two bands"), "message");
            Check.Equal(2, ChoicesOf("3500").Length, "3500");
            Check.Equal(2, ChoicesOf("3500000").Length, "3500000: Hz on 80m or kHz on 9cm");
        }

        [Test] public static void A_long_number_in_no_band_says_only_that()
        {
            Check.Equal("24.563.000 is not in a ham band.", ErrorOf("24563"), "24563");
            Check.Equal("21.500.000 is not in a ham band.", ErrorOf("21500"), "21500");
            Check.Equal("9.999.000 is not in a ham band.", ErrorOf("9999"), "9999");
            Check.Equal("12.312.000 is not in a ham band.", ErrorOf("12312"), "12312");
        }

        [Test] public static void One_or_two_kHz_digits_is_a_question()
        {
            string m = ErrorOf("21.26");
            Check.True(m.Contains("kHz part needs 3 digits"), m);
            Check.True(m.Contains("21.260.000 or 21.026.000"), m);
            Check.True(ErrorOf("7.74").Contains("7.740.000 or 7.074.000"), "7.74");
        }

        [Test] public static void One_or_two_Hz_digits_is_a_question()
        {
            string m = ErrorOf("21.264.5.");
            Check.True(m.Contains("Hz part needs 3 digits"), m);
            Check.True(m.Contains("21.264.500 or 21.264.005"), m);
        }

        [Test] public static void kHz_without_MHz_and_zero_are_mistakes()
        {
            Check.True(ErrorOf(".264").Contains("Type the MHz first"), ".264");
            Check.True(ErrorOf("0").Contains("0 is not a frequency"), "0");
            Check.True(ErrorOf("0.000").Contains("0 is not a frequency"), "0.000");
        }

        [Test] public static void Outside_the_bands_names_the_nearest_band()
        {
            FreqCheck c = Typed("21.500").Check();
            Check.Equal(FreqCheckKind.OutOfBand, c.Kind, "kind");
            Check.Equal(21500000L, c.Hz, "value kept");
            Check.True(c.Message.Contains("21.500.000 is not in a ham band"), c.Message);
            Check.True(c.Message.Contains("15M"), c.Message);
            Check.True(c.Message.Contains("21.000.000 to 21.450.000"), c.Message);
            Check.Equal(FreqCheckKind.OutOfBand, Typed("9").Check().Kind, "9 MHz");
        }

        [Test] public static void Backspace_takes_back_digits_and_dots()
        {
            var e = Typed("21.264");   // kHz full, now in Hz without a typed dot
            e.Backspace();
            Check.Equal("_21.26_.___", e.EditingText(), "straight back into kHz");
            e.Backspace(); e.Backspace();
            Check.Equal("_21.___.___", e.EditingText(), "kHz empty");
            e.Backspace();
            Check.Equal(0, e.Group, "back over the dot");
            Check.Equal("___.___._21", e.EditingText(), "no dot again");
            e.Backspace();
            Check.Equal("___.___.__2", e.EditingText(), "a digit");
            e.Backspace();
            Check.True(e.IsEmpty, "empty");
            Check.False(e.Backspace(), "nothing left");
        }

        [Test] public static void From_1_GHz_up_there_is_a_third_point()
        {
            Check.Equal("999.000.000", FreqEntry.Format(999000000L));
            Check.Equal("1.296.200.000", FreqEntry.Format(1296200000L));
            Check.Equal("10.489.700.000", FreqEntry.Format(10489700000L));
            Check.Equal("2.400.2__.___", Typed("2400.2").EditingText());
            Check.Equal(7, Typed("2400.2").CaretIndex(), "caret after the last digit");
        }

        [Test] public static void Typed_with_all_the_points_as_it_is_shown()
        {
            Check.Equal(2400200000L, OkHz("2.400.200.000"), "13cm");
            Check.Equal(2400200000L, OkHz("2.400.200."), "13cm, no Hz");
            Check.Equal(10489700000L, OkHz("10.489.700.000"), "3cm");
            Check.Equal(1296200000L, OkHz("1.296.200.000"), "23cm");
            Check.Equal(21264000L, OkHz("21.264.000."), "15m keeps its MHz");
            Check.Equal(10116000L, OkHz("10.116.000."), "30m keeps its MHz");
            Check.True(FreqEntry.TryParsePasted("2.400.200.000", out long hz) && hz == 2400200000L, "pasted");
            Check.False(FreqEntry.TryParsePasted("2.40.200.000", out hz), "pasted, a short group");
        }

        [Test] public static void Too_many_digits_are_refused()
        {
            var e = Typed("10489500000");
            Check.False(e.TypeDigit('1'), "twelfth digit");
            e = Typed("123456");
            Check.False(e.TypeDot(), "six digits cannot be MHz");
            e = Typed("10489.");
            Check.False(e.TypeDigit('1') && e.Group == 0, "after the dot the digits go to kHz");
            e = Typed("21.264.000");
            Check.False(e.TypeDigit('1'), "fourth Hz digit");
            Check.False(e.TypeDigit('x'), "a letter");
        }

        [Test] public static void Load_and_Format_read_like_the_LED()
        {
            var e = new FreqEntry();
            e.Load(21278520);
            Check.True(e.IsComplete, "complete");
            Check.Equal(21278520L, e.Value, "value");
            Check.Equal("21.278.520", FreqEntry.Format(e.Value));
            Check.Equal("2.400.075.000", FreqEntry.Format(2400075000L));
            Check.Equal(FreqCheckKind.Ok, e.Check().Kind, "a loaded frequency checks out");
        }

        [Test] public static void Pasted_frequencies_in_any_common_form()
        {
            long hz;
            Check.True(FreqEntry.TryParsePasted("21.264.000", out hz) && hz == 21264000, "dotted");
            Check.True(FreqEntry.TryParsePasted("21.264", out hz) && hz == 21264000, "decimal MHz");
            Check.True(FreqEntry.TryParsePasted("21264.000", out hz) && hz == 21264000, "kHz, the old box");
            Check.True(FreqEntry.TryParsePasted("14074000", out hz) && hz == 14074000, "Hz");
            Check.True(FreqEntry.TryParsePasted(" 7,074 MHz ", out hz) && hz == 7074000, "comma and unit");
            Check.True(FreqEntry.TryParsePasted("14200 kHz", out hz) && hz == 14200000, "kHz unit");
            Check.False(FreqEntry.TryParsePasted("abc", out hz), "letters");
            Check.False(FreqEntry.TryParsePasted("", out hz), "nothing");
        }

        [Test] public static void Satellite_frequencies_always_differ_by_the_shift()
        {
            Check.Equal(10489700000L, MainWindow.SatelliteReceiveHz(2400200000L, 8089.5), "QO-100");
            Check.Equal(8089502400L, MainWindow.SatelliteReceiveHz(2400L, 8089.5), "2400 is 2400 Hz");
            Check.Equal(145900000L, MainWindow.SatelliteReceiveHz(435000000L, -289.1), "down below up");
            Check.Equal(0L, MainWindow.SatelliteReceiveHz(0, 8089.5), "no frequency");
            Check.Equal(2400200000L, MainWindow.SatelliteTransmitHz(10489700000L, 8089.5), "back up");
            Check.Equal(0L, MainWindow.SatelliteTransmitHz(8089500000L, 8089.5), "nothing left");
            Check.Equal(435000000L, MainWindow.SatelliteTransmitHz(145900000L, -289.1), "back up, down below up");
        }

        [Test] public static void In_satellite_mode_a_number_is_the_Hz_it_reads_as()
        {
            Check.Equal(2400L, Typed("2400").ShownHz, "no dot");
            Check.Equal(2400000000L, Typed("2400.").ShownHz, "a dot: MHz");
            Check.Equal(2400200000L, Typed("2400.2").ShownHz, "empty places are 0");
            Check.Equal(0L, Typed("").ShownHz, "empty");
            Check.Equal(2400L, Typed("2400").Check(plainIsHz: true).Hz, "Enter does not make it MHz");
            Check.Equal(FreqCheckKind.OutOfBand, Typed("2400").Check(plainIsHz: true).Kind, "but asks");
            Check.Equal(FreqCheckKind.Ok, Typed("2400200000").Check(plainIsHz: true).Kind, "in full");
            Check.Equal(2400000000L, OkHz("2400"), "outside satellite mode: MHz, as before");
        }

        [Test] public static void Satellite_receive_frequency_typed()
        {
            Check.Equal(FreqCheckKind.Ok, MainWindow.CheckSatelliteRx(Typed("10489700000"), 8089.5).Kind, "in full");
            Check.Equal(FreqCheckKind.Ok, MainWindow.CheckSatelliteRx(Typed("10.489.700.000"), 8089.5).Kind, "all points");
            Check.Equal(FreqCheckKind.Error, MainWindow.CheckSatelliteRx(Typed("10489"), 8089.5).Kind, "10489 Hz is below the shift");
            Check.Equal(FreqCheckKind.OutOfBand, MainWindow.CheckSatelliteRx(Typed("12000000000"), 8089.5).Kind, "transmit in no band");
            Check.Equal(FreqCheckKind.Empty, MainWindow.CheckSatelliteRx(Typed(""), 8089.5).Kind, "empty");
        }

        // A contact exactly on the start or the end of a band is legal: no warning on Add, nothing in the
        // Log Fixer (his rule, 2026-12-29). Each warning has its own table, so both are checked.
        [Test] public static void The_exact_start_and_end_of_a_band_are_in_the_band()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var b in HolyParser.HolyLogParser.BandEdgesMhz)
                foreach (double mhz in new[] { b.Low, b.High })
                {
                    string text = mhz.ToString(inv);
                    Check.Equal(b.Band, HolyParser.HolyLogParser.convertMhzToBand(text), "Add " + text);
                    if (text != "3500")   // 3500 is read as kHz, the start of 80m, not as the end of 9cm
                        Check.Equal(b.Band, HolyParser.HolyLogParser.convertFreqToBand(HolyParser.HolyLogParser.NormalizeFreqToMhz(text)), "Log Fixer " + text);
                }
        }

        // 30m and 17m started at 10000 and 18000 until 2026-12-29; officially it is 10100 and 18068.
        [Test] public static void Just_outside_the_official_limits_is_in_no_band()
        {
            foreach (string text in new[] { "10.099", "18.067", "5.059", "5.451", "14.351", "7.301" })
            {
                Check.Equal("", HolyParser.HolyLogParser.convertMhzToBand(text), "Add " + text);
                Check.Equal("", HolyParser.HolyLogParser.convertFreqToBand(text), "Log Fixer " + text);
            }
            Check.Equal("10.12", HolyParser.HolyLogParser.NormalizeFreqToMhz("10120"), "30m in kHz");
            Check.Equal("10368.2", HolyParser.HolyLogParser.NormalizeFreqToMhz("10368.2"), "3cm in MHz");
        }

        // The panel's own frequencies must lie inside the one list of limits, on every band.
        [Test] public static void Radio_panel_uses_the_same_band_limits()
        {
            foreach (var p in RadioPanelPresets.Defaults())
            {
                var e = HolyParser.HolyLogParser.EdgesOf(p.Name);
                Check.Equal(e.High * 1000, (double)p.HighKhz, p.Name + " end");
                foreach (int khz in new[] { p.SsbKhz, p.CwKhz, p.RttyKhz })
                    Check.True(p.Contains(khz), p.Name + " " + khz);
            }
        }

        [Test] public static void Band_table_gives_the_same_bands_as_before()
        {
            Check.Equal("40M", HolyParser.HolyLogParser.convertMhzToBand("7.3"), "upper edge");
            Check.Equal("160M", HolyParser.HolyLogParser.convertMhzToBand("1.8"), "lower edge");
            Check.Equal("13CM", HolyParser.HolyLogParser.convertMhzToBand("2400.2"), "13cm");
            Check.Equal("", HolyParser.HolyLogParser.convertMhzToBand("21.5"), "between bands");
            Check.Equal("", HolyParser.HolyLogParser.convertMhzToBand("x"), "not a number");
        }
    }
}
