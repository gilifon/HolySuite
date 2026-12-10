namespace HolyLogger.Tests
{
    // THE CW DECODER SAYS A CALLSIGN QRZ.COM CONFIRMS, letter by letter in the phonetic alphabet.
    // Only the words are tested here; the speaking and the playing need a sound card.
    public static class SayCallsignTests
    {
        [Test] public static void A_callsign_becomes_phonetic_words()
        {
            Check.Equal("Four Zulu Five Sierra Lima", VoiceAlerts.PhoneticWords("4Z5SL"));
            Check.Equal("Four X-ray One Zulu Quebec", VoiceAlerts.PhoneticWords(" 4x1zq "), "small letters and spaces");
        }

        [Test] public static void A_stroke_is_said_and_anything_else_is_left_out()
        {
            Check.Equal("Oscar Kilo One Delta Lima Stroke Papa", VoiceAlerts.PhoneticWords("OK1DL/P"));
            Check.Equal("Whiskey One Alfa Whiskey", VoiceAlerts.PhoneticWords("W1-AW?"));
            Check.Equal("", VoiceAlerts.PhoneticWords(null));
        }

        // No commas between the words: with them the voice stopped after every one (too slow, his word).
        [Test] public static void Every_letter_and_figure_has_a_word_and_no_pause_is_asked_for()
        {
            string all = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
            string said = VoiceAlerts.PhoneticWords(all);
            Check.Equal(all.Length, said.Split(' ').Length, "one word each");
            Check.Equal(-1, said.IndexOf(','), "no commas");
        }
    }
}
