using System;
using System.Collections.Generic;

namespace HolyLogger.Tests
{
    // The Log Fixer's capital-letter check on country names: only the case changes, never the words.
    public static class LogFixerCountryCapitalsTests
    {
        private static readonly Dictionary<string, string> Known =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Isle of Man", "Isle of Man" }, { "United States", "United States" },
                { "Abu Ail Is.", "Abu Ail Is." }, { "DPR of Korea", "DPR of Korea" },
            };

        private static void Is(string from, string to)
        {
            string got = LogVerifierWindow.ProperCountryName(from, Known);
            Check.True(got == to, from + " -> " + got + ", wanted " + to);
        }

        [Test] public static void Wrong_capitals_are_put_right()
        {
            Is("united states", "United States");
            Is("UNITED STATES", "United States");
            Is("United states", "United States");
            Is("israel", "Israel");
            Is("ISRAEL", "Israel");
            Is("ISLE OF MAN", "Isle of Man");
            Is("dpr of korea", "DPR of Korea");
            Is("new land (south part)", "New Land (South Part)");
            Is("ABU AIL IS.", "Abu Ail Is.");
            Is("COTE D'IVOIRE", "Cote d'Ivoire");
        }

        [Test] public static void A_name_already_right_is_left_alone()
        {
            foreach (string n in new[] { "Israel", "Isle of Man", "Isle Of Man", "ITU HQ", "DPR of Korea", "USA",
                                         "Cote d'Ivoire", "Fernando de Noronha", "St. Kitts & Nevis", "Guinea-Bissau", "" })
                Is(n, n);
        }

        [Test] public static void Every_name_the_program_itself_writes_passes()
        {
            foreach (var e in DXCCManager.CountryLookup.Shared.AllEntities())
                if (!string.IsNullOrWhiteSpace(e.Name))
                {
                    var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { e.Name, e.Name } };
                    Check.True(LogVerifierWindow.ProperCountryName(e.Name, known) == e.Name.Trim(), e.Name);
                }
        }

        [Test] public static void A_QSO_marked_clean_earlier_is_still_asked()
        {
            var clean = new HolyParser.QSO { ReviewState = 3 };
            var approved = new HolyParser.QSO { ReviewState = 2 };
            Check.True(!LogVerifierWindow.IsSettled(clean, LogVerifierWindow.CountryCapitals), "clean");
            Check.True(LogVerifierWindow.IsSettled(approved, LogVerifierWindow.CountryCapitals), "approved by him");
        }
    }
}
