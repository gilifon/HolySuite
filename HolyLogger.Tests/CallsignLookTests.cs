using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace HolyLogger.Tests
{
    // A CALLSIGN QRZ.COM CONFIRMED LOOKS IN THE DECODED TEXT AS IT DOES IN THE CLUSTER (his rule, 2026-12-14).
    // Both take the look from CallsignLook; these check the decoder's side of it.
    public static class CallsignLookTests
    {
        // A box with one word in it, shown as a callsign the decoder offers and QRZ.com has not confirmed.
        static Run Offered(out RichTextBox box, string call)
        {
            var word = new Run(call) { Tag = call, Background = CwDecodedText.CallsignPatch, Foreground = CwDecodedText.CallsignInk };
            box = new RichTextBox { Document = new FlowDocument(new Paragraph(word)) };
            return word;
        }

        static void With(CallsignAppearance look, Action<Run, CallsignMarks> check)
        {
            var before = CallsignLook.Ask;
            try
            {
                CallsignLook.Ask = (call, band, mode) => look;
                RichTextBox box;
                Run word = Offered(out box, "UR5FI");
                check(word, new CallsignMarks(box, () => "CW"));
            }
            finally { CallsignLook.Ask = before; }
        }

        [Test] public static void A_confirmed_callsign_takes_the_look_and_gives_its_reason()
        {
            var look = new CallsignAppearance { Ink = Brushes.Red, Patch = Brushes.Yellow, AlertFrame = CallsignLook.AlertFrame, Why = "because" };
            With(look, (word, marks) =>
            {
                Check.Equal(null, CwDecodedText.ConfirmedCallsignOf(word), "before QRZ.com answered");
                marks.Confirm(new[] { word }, new[] { false }, "UR5FI", "20M");
                Check.True(ReferenceEquals(word.Foreground, Brushes.Red), "the ink");
                Check.True(ReferenceEquals(word.Background, Brushes.Yellow), "the patch");
                Check.Equal("UR5FI", CwDecodedText.ConfirmedCallsignOf(word), "the card opens on it");
                Check.Equal("because", CallsignMarks.WhyOf(word), "the reason in the card");
            });
        }

        [Test] public static void Without_a_patch_the_word_is_still_confirmed()
        {
            With(new CallsignAppearance { Ink = Brushes.Black }, (word, marks) =>
            {
                marks.Confirm(new[] { word }, new[] { false }, "UR5FI", "20M");
                Check.True(word.Background == null, "no patch, as in the cluster");
                Check.Equal("UR5FI", CwDecodedText.ConfirmedCallsignOf(word), "confirmed");
            });
        }

        [Test] public static void A_word_painted_again_is_not_confirmed_any_more()
        {
            With(new CallsignAppearance { Ink = Brushes.Black }, (word, marks) =>
            {
                marks.Confirm(new[] { word }, new[] { false }, "UR5FI", "20M");
                word.Background = CwDecodedText.CallsignPatch;
                Check.Equal(null, CwDecodedText.ConfirmedCallsignOf(word), "offered again, not asked yet");
                word.ClearValue(TextElement.BackgroundProperty);
                word.Tag = "UR5FIX";
                Check.Equal(null, CwDecodedText.ConfirmedCallsignOf(word), "another callsign");
                word.Tag = null;
                Check.Equal(null, CwDecodedText.ConfirmedCallsignOf(word), "not a callsign");
                Check.Equal(null, CwDecodedText.ConfirmedCallsignOf(null), "no word under the mouse");
            });
        }

        [Test] public static void The_same_order_of_colours_as_the_cluster()
        {
            Check.True(ReferenceEquals(Brushes.Red, CallsignLook.InkOf(false, true, false, true, true)), "a new entity is red");
            Check.True(!ReferenceEquals(CallsignLook.InkOf(false, false, true, true, true), CallsignLook.InkOf(false, false, false, true, true)),
                       "not confirmed wins over worked before");
            Check.True(ReferenceEquals(CallsignLook.CertificateFrame, CallsignLook.FrameOf(true, true)), "a certificate wins over a DXpedition");
            Check.True(ReferenceEquals(CallsignLook.DxpeditionFrame, CallsignLook.FrameOf(false, true)), "a DXpedition");
            Check.True(CallsignLook.FrameOf(false, false) == null, "no frame");
        }

        // The card that opens on a callsign stands slightly right of it and below, on either screen (one above the
        // other's zero here), and never covers it.
        [Test] public static void The_card_opens_next_to_the_callsign()
        {
            var screen = new System.Windows.Rect(1920, -300, 1280, 1000);
            Func<double, double, System.Windows.Rect> word = (x, y) => new System.Windows.Rect(x, y, 80, 24);
            var card = new System.Windows.Size(460, 440);
            Check.Equal(new System.Windows.Point(2095, 39), QrzCallsignWindow.NextTo(card, word(2000, 0), screen), "right of it and below");
            Check.Equal(new System.Windows.Point(2740, 39), QrzCallsignWindow.NextTo(card, word(3000, 0), screen), "no room on the right: still below");
            Check.Equal(new System.Windows.Point(2095, -55), QrzCallsignWindow.NextTo(card, word(2000, 400), screen), "no room below: above");
            var tall = new System.Windows.Size(460, 900);
            Check.Equal(new System.Windows.Point(2095, -200), QrzCallsignWindow.NextTo(tall, word(2000, 200), screen), "neither: on its right");
            Check.Equal(new System.Windows.Point(2525, -200), QrzCallsignWindow.NextTo(tall, word(3000, 200), screen), "neither: on its left");
        }

        // A reason that needs two rows breaks at its second half; one that fits stays whole (2026-12-14).
        [Test] public static void A_long_reason_breaks_at_its_second_half()
        {
            string nl = System.Environment.NewLine;
            Check.Equal("You worked Reunion Island," + nl + "but it is not confirmed on LoTW.", CallsignLook.InRows("You worked Reunion Island,", "but it is not confirmed on LoTW."));
            Check.Equal("New entity: you have never worked Cuba.", CallsignLook.InRows("New entity:", "you have never worked Cuba."));
        }

        // It is the entity that is not confirmed, not the station: the words must say so.
        [Test] public static void The_green_frame_says_what_is_not_confirmed()
        {
            string cw = "Lithuania" + CertificateWatch.HowOf(new CertificateWatch.Need { ModeGroup = CertModeGroup.Cw });
            string on20 = "Lithuania" + CertificateWatch.HowOf(new CertificateWatch.Need { Band = "20" });
            Check.Equal("Lithuania is not confirmed on 70 cm", "Lithuania" + CertificateWatch.HowOf(new CertificateWatch.Need { Band = "70cm" }), "cm band");
            Check.Equal("Lithuania is not confirmed in CW," + System.Environment.NewLine + "needed for DXCC CW." + System.Environment.NewLine
                        + "Lithuania is not confirmed on 20 m," + System.Environment.NewLine + "needed for 5-Band DXCC, DXCC Challenge.",
                CertificateWatch.ReasonText(new[]
                {
                    new System.Collections.Generic.KeyValuePair<string, string>(cw, "DXCC CW"),
                    new System.Collections.Generic.KeyValuePair<string, string>(on20, "5-Band DXCC"),
                    new System.Collections.Generic.KeyValuePair<string, string>(on20, "DXCC Challenge"),
                }), "the reasons");
            Check.True(CertificateWatch.ReasonText(new System.Collections.Generic.KeyValuePair<string, string>[0]) == null, "not needed");
        }
    }
}
