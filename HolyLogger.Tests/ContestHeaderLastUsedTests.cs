using System.Collections.Generic;

namespace HolyLogger.Tests
{
    // A NEW CONTEST STARTS FROM THE LAST CONTEST'S CHOICES. Only Load is checked here: Save writes the
    // shared settings file, which a test must never touch. The stored text is set in memory and put back.
    public static class ContestHeaderLastUsedTests
    {
        const string Stored = "{\"personal\":{},"
            + "\"byContest\":{\"OLD\":{\"CATEGORY-OPERATOR\":\"MULTI-OP\",\"LOCATION\":\"IOTA\"},\"BLANK\":{\"CATEGORY-POWER\":\"\"}},"
            + "\"lastUsed\":{\"CATEGORY-OPERATOR\":\"SINGLE-OP\",\"CATEGORY-POWER\":\"LOW\",\"CERTIFICATE\":\"YES\"}}";

        static Dictionary<string, string> LoadWith(string contestId)
        {
            string was = Properties.Settings.Default.CabrilloHeaderStore;
            Properties.Settings.Default.CabrilloHeaderStore = Stored;
            try { return Contests.ContestHeaderStore.Load(contestId); }
            finally { Properties.Settings.Default.CabrilloHeaderStore = was; }
        }

        static string V(Dictionary<string, string> d, string tag) { return d.TryGetValue(tag, out var v) ? v : ""; }

        [Test] public static void A_contest_never_saved_starts_from_the_last_choices()
        {
            var d = LoadWith("NEVER-SAVED");
            Check.Equal("SINGLE-OP", V(d, "CATEGORY-OPERATOR"));
            Check.Equal("LOW", V(d, "CATEGORY-POWER"));
            Check.Equal("YES", V(d, "CERTIFICATE"));
            Check.Equal("", V(d, "LOCATION"), "location never carries over");
        }

        [Test] public static void A_contest_saved_with_empty_boxes_also_starts_from_the_last_choices()
        {
            Check.Equal("LOW", V(LoadWith("BLANK"), "CATEGORY-POWER"));
        }

        [Test] public static void A_contest_with_its_own_choices_keeps_them()
        {
            var d = LoadWith("OLD");
            Check.Equal("MULTI-OP", V(d, "CATEGORY-OPERATOR"));
            Check.Equal("", V(d, "CATEGORY-POWER"), "nothing from the last contest mixed in");
            Check.Equal("IOTA", V(d, "LOCATION"));
        }
    }
}
