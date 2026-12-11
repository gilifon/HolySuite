namespace HolyLogger.Tests
{
    // Options > General > CW Decoder > "On band switch" (2026-12-11): a bar, the text wiped, or left alone.
    public static class CwBandSwitchChoiceTests
    {
        [Test] public static void The_three_choices_are_read_as_saved()
        {
            Check.Equal("Bar", CwDecodeWindow.BandSwitchChoice("Bar"));
            Check.Equal("Clear", CwDecodeWindow.BandSwitchChoice("Clear"));
            Check.Equal("Leave", CwDecodeWindow.BandSwitchChoice("Leave"));
        }

        [Test] public static void Anything_else_leaves_the_text_as_it_is()
        {
            Check.Equal("Leave", CwDecodeWindow.BandSwitchChoice(null));
            Check.Equal("Leave", CwDecodeWindow.BandSwitchChoice(""));
            Check.Equal("Leave", CwDecodeWindow.BandSwitchChoice("something"));
        }
    }
}
