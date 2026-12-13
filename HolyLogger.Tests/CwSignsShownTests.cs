using System.Windows.Controls;
using System.Windows.Documents;

namespace HolyLogger.Tests
{
    // THE SIGNS ARE WRITTEN ONE WAY IN THE DECODE WINDOW (2026-12-12): <AR> <BT> <SK> <AS>, whichever
    // reader heard them and when we send them ourselves. RTTY's "=" stays an "=".
    public static class CwSignsShownTests
    {
        static string TextOf(RichTextBox box)
        {
            return new TextRange(box.Document.ContentStart, box.Document.ContentEnd).Text.Trim();
        }

        [Test] public static void Hybrid_shows_BT_by_name_and_the_network_confirms_it()
        {
            var mix = new CwMixText();
            mix.AddPlain("T", 1.0, 600, 20);
            mix.AddPlain("=", 2.0, 600, 20);
            Check.Equal("T<BT>", TextOf((RichTextBox)mix.Box), "as Plain hears it");

            mix.AddNet("T", 1.0);
            mix.AddNet("<BT>", 2.0);
            mix.Covered(0, 3);
            Check.Equal("T<BT>", TextOf((RichTextBox)mix.Box), "once the network has read it: one sign, not two");
        }

        [Test] public static void Plain_shows_BT_by_name_and_RTTY_keeps_its_equals_sign()
        {
            var cw = new RichTextBox();
            new CwDecodedText(cw).Append("UR 599 = NAME DAN ");
            Check.Equal("UR 599 <BT> NAME DAN", TextOf(cw), "CW");

            var rtty = new RichTextBox();
            new CwDecodedText(rtty) { LineEndsAsSent = true }.Append("A=B ");
            Check.Equal("A=B", TextOf(rtty), "RTTY");
        }

        // ^ JOINS LETTERS (2026-12-12).

        [Test] public static void Joined_letters_go_to_each_radio_in_its_own_spelling()
        {
            Check.Equal("TU ^VE", CwRadio.SignsForRadio("IC-7610", "TU ^VE"), "Icom takes any letters");
            Check.Equal("^SOS ", CwRadio.SignsForRadio("IC-7610", "^SOS "), "Icom, three letters");
            Check.Equal("TU >", CwRadio.SignsForRadio("TS-590", "TU ^SK"), "Kenwood SK");
            Check.Equal("TU >", CwRadio.SignsForRadio("TS-590", "TU ^VA"), "VA is SK by another name");
            Check.Equal("]", CwRadio.SignsForRadio("TS-890", "^KN"), "Kenwood KN");
            Check.Equal("(", CwRadio.SignsForRadio("K3", "^KN"), "Elecraft KN");
            Check.Equal("!", CwRadio.SignsForRadio("K3", "^VE"), "Elecraft VE");
            Check.Equal("=", CwRadio.SignsForRadio("FT-891", "^BT"), "Yaesu BT");
        }

        static string Trouble(string rig, string text)
        {
            int at, length;
            string why = CwRadio.SignTrouble(rig, text, out at, out length);
            return why == null ? "" : text.Substring(at, length);
        }

        [Test] public static void What_a_radio_cannot_join_is_named()
        {
            Check.Equal("", Trouble(null, "^SOS DE 4Z1KD ]"), "COM port: anything");
            Check.Equal("", Trouble("IC-7610", "^SOS DE 4Z1KD ]"), "Icom: anything");
            Check.Equal("^SOS", Trouble("TS-590", "QRZ ^SOS DE"), "Kenwood has no SOS");
            Check.Equal("^BK", Trouble("K3", "R ^BK"), "Elecraft has no BK");
            Check.Equal("", Trouble("FT-891", "^AR ^BT + ="), "Yaesu AR and BT");
            Check.Equal("]", Trouble("FT-891", "TU ]"), "Yaesu SK");
            Check.Equal("^", Trouble(null, "TU ^ "), "nothing to join");
        }

        [Test] public static void A_joined_sign_is_keyed_and_timed_as_one_letter()
        {
            var heard = new System.Collections.Generic.List<string>();
            foreach (var l in CwRadio.MorseLetters("A ^BT B")) heard.Add(l.Key + ":" + l.Value);
            Check.Equal("A:.-| :|^BT:-...-| :|B:-...", string.Join("|", heard), "the letters");
            Check.Near(CwSendMonitorWindow.ComputeTotalUnits("="), CwSendMonitorWindow.ComputeTotalUnits("^BT"), 0.0001, "^BT is as long as =");
            Check.Near(CwSendMonitorWindow.ComputeTotalUnits("A ] B"), CwSendMonitorWindow.ComputeTotalUnits("A ^SK B"), 0.0001, "inside a text");
        }

        [Test] public static void A_joined_sign_is_never_cut_and_is_shown_by_name()
        {
            Check.Equal("TU <SOS> <AR>", CwRadio.ShownSigns("TU ^SOS +"), "shown");
            Check.Equal(5, CwRadio.CutOutsideSigns("ABCD ^SOS X", 0, 7), "cut before it");
            Check.Equal(4, CwRadio.CutOutsideSigns("^SOS X", 0, 2), "or after it, at the start");
            Check.Equal(3, CwRadio.OpenSignAt("TU ^VE"), "still being written");
            Check.Equal(-1, CwRadio.OpenSignAt("TU ^VE "), "closed by the space");
            foreach (string piece in CwRadio.SplitLongCwText("IC-7610", "CQ CQ CQ DE 4Z1KD 4Z1KD ABCDEF ^SOSSOS TEST TEST TEST"))
                Check.True(piece.IndexOf('^') < 0 || piece.Contains("^SOSSOS"), "whole in its piece: " + piece);
        }

        [Test] public static void Macros_the_radio_cannot_send_are_listed_by_place()
        {
            var book = new MacroFolders.Book();
            var set = new MacroFolders.Folder { Name = "Main" };
            set.Values["CwKeyerButtonsJson"] = "[\"CQ {MYCALL} +\",\"TU {SK}\"]";
            set.Values["CwKeyerExtraKeysJson"] = "{\"Sp\":[\"TU\",\"^KN\"]}";
            set.Values["CwMsgText2"] = "UR 5NN = ]";
            book.Folders.Add(set);

            var places = new System.Collections.Generic.List<string>();
            foreach (var f in MacroSignCheck.InSets(book, "FT-891")) places.Add(f.Where + " " + f.Sign);
            Check.Equal("Main, keyer F2 Run <SK>|Main, keyer key ' S&P <KN>|Main, Msg 2 CQ <SK>", string.Join("|", places), "Yaesu");
            Check.Equal(0, MacroSignCheck.InSets(book, "IC-7610").Count, "Icom sends them all");
            Check.Equal(0, MacroSignCheck.InSets(book, null).Count, "a COM port sends them all");
        }

        // > AND < CHANGE THE SPEED INSIDE A MACRO (2026-12-13).

        [Test] public static void Speed_marks_are_made_ready_and_always_come_back()
        {
            Check.Equal("TU UR 5NN >>>5NN<<<", CwRadio.SpeedMarks("TU UR 5NN >>>5NN<<<"), "his own example");
            Check.Equal("5NN >>>5NN<<<", CwRadio.SpeedMarks("5NN >>>5NN"), "forgotten at the end");
            Check.Equal("5NN >>>5NN <<<TU", CwRadio.SpeedMarks("5NN >>> 5NN<<< TU"), "the space comes first, and only one");
            Check.Equal("<<SLOW>>", CwRadio.SpeedMarks("<<SLOW"), "slower");
            Check.Equal("UR >>>5NN <<<TU", CwRadio.SpeedMarks("UR>>>5NN<<<TU"), "a word of its own");
            Check.Equal("ABCD", CwRadio.SpeedMarks("AB><CD"), "an empty pair");
            Check.Equal("", CwRadio.SpeedMarks(">>"), "nothing but marks");
            Check.Equal("TU 73", CwRadio.SpeedMarks("TU 73"), "none");
        }

        [Test] public static void Speed_marks_never_reach_a_radio()
        {
            Check.Equal("TU 5NN", CwRadio.CwCharacters("TU >>5NN<<"), "taken out");
            Check.Equal("TU 5NN ", CwRadio.BuildCwSendCommand("K3", "TU >5NN<").Substring(3, 7), "Elecraft, where < is TX TEST");
            Check.Equal("TU 5NN |>>>|5NN |<<<|TU", string.Join("|", CwRadio.SpeedPieces("IC-7610", "TU 5NN >>>5NN <<<TU")), "the pieces");
        }

        [Test] public static void Speed_marks_are_counted_in_the_time()
        {
            double slow = CwSendMonitorWindow.ComputeTotalUnits("5NN ") * 1.2 / 20, fast = CwSendMonitorWindow.ComputeTotalUnits("5NN") * 1.2 / 23;
            Check.Near(slow + fast, CwRadio.KeyingSeconds("5NN >>>5NN<<<", 20), 0.0001, "seconds");
            Check.Near(CwSendMonitorWindow.ComputeTotalUnits("5NN 5NN"), CwSendMonitorWindow.ComputeTotalUnits("5NN >>>5NN<<<"), 0.0001, "units");
        }

        // The keyer itself, with no port behind it: how long each letter really took.
        [Test] public static void The_COM_port_keys_the_marked_word_faster_and_comes_back()
        {
            var took = new System.Collections.Generic.List<double>();
            using (var keyer = PortCwKeyer.WithoutPort(30))
            {
                keyer.LetterSent += (letter, ms) => { if (letter != " ") lock (took) took.Add(ms); };
                keyer.Send("0 >>>>>>>>>>0<<<<<<<<<< 0");
                System.Threading.Thread.Sleep(100);
                while (keyer.Busy) System.Threading.Thread.Sleep(20);
                System.Threading.Thread.Sleep(50);
            }
            Check.Equal(3, took.Count, "three letters");
            Check.Near(19 * 1200.0 / 30, took[0], 8, "his speed");
            Check.Near(19 * 1200.0 / 40, took[1], 8, "ten faster");
            Check.Near(19 * 1200.0 / 30, took[2], 8, "and back");
        }

        // Keys pressed one after another: > and < themselves, R the right arrow, B Backspace, D Delete, the rest text.
        private static string Keyed(string keys, string text = "")
        {
            int caret = text.IndexOf('|') < 0 ? text.Length : text.IndexOf('|'), selected;
            text = text.Replace("|", "");
            foreach (char k in keys)
            {
                if (CwRadio.IsSpeedMark(k)) text = CwSpeedPairs.Typed(text, caret, 0, k, out caret, out selected);
                else if (k == 'R') caret = CwSpeedPairs.PastClosing(text, caret);
                else if (k == 'B') text = CwSpeedPairs.Without(text, caret - 1, out caret);
                else if (k == 'D') text = CwSpeedPairs.Without(text, caret, out caret);
                else text = text.Insert(caret++, k.ToString());
            }
            return text.Insert(caret, "|");
        }

        [Test] public static void Speed_marks_are_typed_in_pairs()
        {
            Check.Equal(">|<", Keyed(">"), "one");
            Check.Equal(">>>|<<<", Keyed(">>>"), "three");
            Check.Equal("<<|>>", Keyed("<<"), "slower");
            Check.Equal("5NN >>>5NN<<< TU|", Keyed("5NN >>>5NNR TU"), "the right arrow leaves it");
            Check.Equal(">>>5NN<<<|", Keyed(">>>5NN<<<"), "all typed by hand");
            Check.Equal(">>5NN<< <SK|>", Keyed(">>5NNR <SK"), "a slow word after a fast one");
            Check.Equal(">>>|5NN<<<", Keyed(">", ">>|5NN<<"), "one more, after the signs");
            Check.Equal(">|>>5NN<<<", Keyed(">", "|>>5NN<<"), "one more, before them");
            Check.Equal(">>>5NN<|", Keyed("<", ">>>5NN|"), "an old text left open");
        }

        [Test] public static void A_speed_mark_goes_with_its_partner()
        {
            Check.Equal("|", Keyed("BB", ">>|<<"), "the empty pair");
            Check.Equal(">|5NN<", Keyed("B", ">>|5NN<<"), "the opening one");
            Check.Equal(">5NN<|", Keyed("B", ">>5NN<<|"), "the closing one");
            Check.Equal("|>5NN<", Keyed("D", "|>>5NN<<"), "Delete");
            int caret, selected;
            Check.Equal("UR >5NN<", CwSpeedPairs.Typed("UR 5NN", 3, 3, '>', out caret, out selected), "round a selection");
            Check.Equal("4 3", caret + " " + selected, "which stays selected");
        }

        [Test] public static void Actions_do_not_stand_between_speed_marks()
        {
            Check.Equal("{LOG}", CwRadio.ActionBetweenSpeedMarks("TU >>5NN {LOG}<<"), "log");
            Check.Equal("{RUN:X}", CwRadio.ActionBetweenSpeedMarks("<{RUN:X}>"), "run");
            Check.True(CwRadio.ActionBetweenSpeedMarks("TU >>5NN<< {LOG}") == null, "after them");
            Check.True(CwRadio.ActionBetweenSpeedMarks(">>{CALL} {EXCH}<<{WIPE}") == null, "these send text");
        }
    }
}
