using System.Windows.Documents;
using System.Windows.Media;

namespace HolyLogger.Tests
{
    // THE QRZ CARD OPENS WHEN THE MOUSE RESTS ON A GREEN CALLSIGN in the CW Decoder. Only a word
    // QRZ.com has confirmed (the green patch, or yellow for an LoTW user) counts; a blue one keeps its tooltip.
    public static class QrzCardHoverTests
    {
        [Test] public static void Only_a_green_callsign_opens_the_card()
        {
            var green = new Run("ur5fi") { Tag = " ur5fi ", Background = CwDecodedText.RegisteredPatch };
            Check.Equal("UR5FI", CwDecodedText.GreenCallsignOf(green), "the green word's callsign");

            var yellow = new Run("UR5FI") { Tag = "UR5FI", Background = CwDecodedText.LotwPatch };
            Check.Equal("UR5FI", CwDecodedText.GreenCallsignOf(yellow), "an LoTW user's yellow word");

            var blue = new Run("UR5FI") { Tag = "UR5FI", Background = Brushes.LightBlue };
            Check.Equal(null, CwDecodedText.GreenCallsignOf(blue), "a callsign QRZ has not confirmed");

            var word = new Run("TEST") { Background = CwDecodedText.RegisteredPatch };
            Check.Equal(null, CwDecodedText.GreenCallsignOf(word), "a word that is not a callsign");
            Check.Equal(null, CwDecodedText.GreenCallsignOf(null), "no word under the mouse");
        }
    }
}
