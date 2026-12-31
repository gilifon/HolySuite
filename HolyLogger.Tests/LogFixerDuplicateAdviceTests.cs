namespace HolyLogger.Tests
{
    // The Fix boxes are hidden until one kind is clicked, so the note on a duplicate must name that kind
    // and must not tell the operator to tick a box he cannot see (4X1BQ, 2026-12-28).
    public static class LogFixerDuplicateAdviceTests
    {
        [Test] public static void The_note_names_the_kind_to_click_first()
        {
            foreach (bool differ in new[] { false, true })
            {
                string s = LogVerifierWindow.DuplicateAdvice(differ);
                int kind = s.IndexOf("click \"" + LogVerifierWindow.DuplicateKind + "\"");
                Check.True(kind >= 0 && s.IndexOf("tick Fix") > kind, s);
            }
            Check.True(LogVerifierWindow.DuplicateAdvice(true).Contains("which one to keep"), "different details");
        }
    }
}
