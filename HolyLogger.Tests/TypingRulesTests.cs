using System;

namespace HolyLogger.Tests
{
    // WHAT MAY BE TYPED. The boxes of the main window take Latin letters only, and a text that
    // is shown on one line has its line breaks and runs of spaces turned into one space.
    public static class TypingRulesTests
    {
        [Test] public static void Plain_English_and_nothing_at_all_are_allowed()
        {
            Check.True(TypingRules.IsEnglishOnly(null), "nothing");
            Check.True(TypingRules.IsEnglishOnly(""), "empty");
            Check.True(TypingRules.IsEnglishOnly("4X1AA de K1ABC 599 TU ~!@#$%^&*()"), "plain text");
        }

        [Test] public static void Latin_letters_with_marks_are_allowed()
        {
            Check.True(TypingRules.IsEnglishOnly("José"), "e with acute");
            Check.True(TypingRules.IsEnglishOnly("Ærø"), "Danish letters");
            Check.True(TypingRules.IsEnglishOnly("Čech"), "C with caron");
            Check.True(TypingRules.IsEnglishOnly("Việt"), "Vietnamese e");
            Check.True(TypingRules.IsAllowedLatinChar(' '), "no-break space");
            Check.True(TypingRules.IsAllowedLatinChar('ÿ'), "last letter of Latin-1");
            Check.True(TypingRules.IsAllowedLatinChar('ɏ'), "last letter of Latin Extended-B");
            Check.True(TypingRules.IsAllowedLatinChar('ỿ'), "last letter of Latin Extended Additional");
        }

        [Test] public static void Other_alphabets_and_control_characters_are_refused()
        {
            Check.False(TypingRules.IsEnglishOnly("שלום"), "Hebrew");
            Check.False(TypingRules.IsEnglishOnly("Привет"), "Russian");
            Check.False(TypingRules.IsEnglishOnly("日本"), "Japanese");
            Check.False(TypingRules.IsEnglishOnly("abc א"), "one Hebrew letter in English text");
            Check.False(TypingRules.IsEnglishOnly("a\tb"), "a tab");
            Check.False(TypingRules.IsEnglishOnly("a\r\nb"), "a line break");
            Check.False(TypingRules.IsAllowedLatinChar('\u007F'), "delete");
            Check.False(TypingRules.IsAllowedLatinChar('\u009F'), "control block after ASCII");
            Check.False(TypingRules.IsAllowedLatinChar('ɐ'), "first letter after Latin Extended-B");
            Check.False(TypingRules.IsAllowedLatinChar('᷿'), "just before Latin Extended Additional");
            Check.False(TypingRules.IsAllowedLatinChar('ἀ'), "just after Latin Extended Additional");
        }

        [Test] public static void One_line_text_has_single_spaces_and_no_line_breaks()
        {
            Check.Equal("", TypingRules.OneLine(null));
            Check.Equal("", TypingRules.OneLine(" \r\n\t "));
            Check.Equal("abc", TypingRules.OneLine("abc"));
            Check.Equal("a b c", TypingRules.OneLine("  a \r\n b\t\tc  "));
            Check.Equal("CQ CQ de 4X1AA", TypingRules.OneLine("CQ CQ\nde    4X1AA\r\n"));
        }
    }
}
