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
    }
}
