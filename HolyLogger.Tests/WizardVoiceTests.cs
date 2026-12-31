namespace HolyLogger.Tests
{
    // The Setup Wizard's cards said aloud (2026-12-20): the text as it goes to the voice.
    public static class WizardVoiceTests
    {
        static void Said(string expected, string card) { Check.Equal(expected, VoiceAlerts.SpokenCard(card)); }

        [Test] public static void Ham_short_names_are_said_letter_by_letter()
        {
            Said("your Q S O's with that station.", "your QSOs with that station.");
            Said("Q R Z dot com confirms it.", "QRZ.com confirms it.");
            Said("Ham Q T H dot com is free. Ham Q T H was asked for the W A S certificate.", "HamQTH.com is free. HamQTH was asked for the WAS certificate.");
            Said("Your E Q S L dot C C login.", "Your eQSL.cc login.");
            Said("if your radio goes to C W R.", "if your radio goes to CW-R.");
            Said("300 to 1000 hertz.", "300 to 1000 Hz.");
            Said("Mark L O T W User, and L O T W.", "Mark LOTW User, and LoTW.");
            Said("every D X pedition on 20 words per minute.", "every DXpedition on 20 WPM.");
            Said("message 1 to message 4. The message buttons.", "Msg1 to Msg4.\nThe Msg buttons.");
        }

        [Test] public static void Every_line_ends_with_a_stop_and_menus_with_a_pause()
        {
            Said("One. Two.", "One\nTwo.");
            Said("Help, Check for updates works.", "Help > Check for updates works.");
            Said("Tools, Options, User Interface.", "Tools > Options > User Interface.");
            Said("", null);
        }

        [Test] public static void Signs_are_said_by_name()
        {
            Said("The greater-than sign makes it faster, the less-than sign makes it slower.",
                 "> makes it faster, < makes it slower.");
            Said("The caret sign joins the letters: caret V E is one sign.", "^ joins the letters: ^VE is one sign.");
            Said("The question mark explains it.", "The ? explains it.");
            Said("Blinking red exclamation mark: 1 word per minute.", "Blinking red \"!\": 1 WPM.");
            Said("Type one question mark for it: 4, question mark, D X finds 4 Z 4 D X.", "Type one ? for it: 4?DX finds 4Z4DX.");
            Said("Is it ready? Yes.", "Is it ready? Yes.");
            Said("The C Q or A N S button. Q S O per hour.", "The CQ / ANS button.\nQso/Hour.");
        }
    }
}
