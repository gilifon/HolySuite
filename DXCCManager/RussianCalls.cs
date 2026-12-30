using System;
using System.Collections.Generic;

namespace DXCCManager
{
    // FOUR KINDS OF RUSSIAN CALLSIGN THE COUNTRY FILES LEAVE OUT (2026-12-14).
    //
    // cty.dat and Club Log name the ordinary Russian prefixes correctly, and list many single calls.
    // Where neither lists the call, some kinds fell through to a bare "R" or to the home call:
    //
    //   1. A number after the stroke: UA0JL/6 is in district 6, European Russia. A bare digit is dropped
    //      for every country ("a call-area change, not a country"), which in Russia is not true.
    //   2. The rare prefixes RB RH RP RR RS with 0, 8 or 9, and RI8/RI9 with F or G: they follow the same
    //      rule as UA0, UA8 and UA9 (F, G, X after 8 or 9 is European Russia).
    //   3. RI00ANT to RI99ANT: the Russian Antarctic stations.
    //   4. RA2 and UA2-UI2: Kaliningrad only when the letters begin with F or K. Both files still give
    //      the whole of these prefixes to Kaliningrad, as it was before 2010.
    //      NOT UE2 (2026-12-30): it stays Kaliningrad with any letters, as both files say. LoTW confirmed
    //      UE2SK (2015-04-19) as Kaliningrad. The few UE2 calls of European Russia are listed singly.
    //
    // The source is the ARRL's "New Russian Prefix System in Use", 8 June 2011
    // (arrl.org/news/new-russian-prefix-system-in-use); the number after the stroke is not in it.
    //
    // 2, 3 and 4 are the prefixes adopted in January 2010 - Club Log's own records change on that day - so
    // they are used only for contacts from then on.
    //
    // The answer is an ORDINARY PREFIX that both files know, to be looked up in place of the call. So the
    // country, number, zones and dates still come from the files. A call either file lists by itself is
    // never touched; CountryLookup checks that before asking here.
    //
    // R2F, RN2K and the like stay Kaliningrad, though the ARRL text does not name them: both files say
    // so, and so do the stations' own squares (KO04) on contacts confirmed in LoTW. A "/2" gets no answer
    // here: district 2 is Kaliningrad or not depending on letters that a stroke number does not carry.
    internal static class RussianCalls
    {
        // Old Kaliningrad calls kept by their holders after 2010, with other letters than F or K.
        private static readonly HashSet<string> OldKaliningradCalls = new HashSet<string> { "UA2CZ", "UA2DC", "UA2DF" };

        internal static readonly DateTime NewPrefixesFrom = new DateTime(2010, 1, 21);

        // The callsign without /P, /M, /QRP and the like, keeping a district number: UA0JL/6/P is UA0JL/6.
        // Null when this is not a callsign for the rules here (not Russian, or at sea or in the air).
        internal static string Core(string callsign)
        {
            string call = (callsign ?? string.Empty).Trim().ToUpperInvariant();
            if (call.Length < 3 || (call[0] != 'R' && call[0] != 'U')) return null;
            if (call.IndexOf('/') < 0) return call;

            var kept = new List<string>();
            foreach (string part in call.Split('/'))
            {
                if (part.Length == 0) continue;
                if (part == "MM" || part == "AM") return null;
                if (kept.Count > 0 && !IsDigit(part) && EntityResolver.IsPlacelessSuffix(part)) continue;
                kept.Add(part);
            }
            return string.Join("/", kept.ToArray());
        }

        // UA0JL/6 -> home UA0JL, district 6. False for anything else.
        internal static bool SplitDistrict(string core, out string home, out char district)
        {
            home = null; district = '\0';
            if (core == null || core.Length < 3 || core[core.Length - 2] != '/') return false;
            char d = core[core.Length - 1];
            string before = core.Substring(0, core.Length - 2);
            if (d < '0' || d > '9' || before.IndexOf('/') >= 0) return false;
            home = before; district = d;
            return true;
        }

        // The prefix to look up for a Russian station that signs a district number, or null to leave it
        // as it is. The caller has checked that the home call is Russian.
        internal static string ForDistrict(string home, char district)
        {
            if (district == '2') return null;
            if (district == '8' || district == '9')
            {
                // Perm and Komi (European Russia) are in these districts too. A station that is at home
                // there already said which side it is on by its own letters: RA9FOR/9 stays European.
                char own = FirstDigit(home);
                if (own == '8' || own == '9') return null;
            }
            return "UA" + district;
        }

        // The prefix to look up for the rare prefixes and the Antarctic calls, or null.
        internal static string ForPrefix(string core, DateTime whenUtc)
        {
            if (core == null || core.Length < 3 || whenUtc < NewPrefixesFrom) return null;
            if (core.IndexOf('/') >= 0) return null;

            bool oldKaliningradPrefix = core[2] == '2'
                && ((core[0] == 'R' && core[1] == 'A') || (core[0] == 'U' && core[1] >= 'A' && core[1] <= 'I' && core[1] != 'E'));
            if (oldKaliningradPrefix)
            {
                char letter = core.Length > 3 ? core[3] : '\0';
                if (letter < 'A' || letter > 'Z' || letter == 'F' || letter == 'K') return null;
                return OldKaliningradCalls.Contains(core) ? null : "R2" + letter;
            }

            if (core[0] != 'R') return null;

            char second = core[1], digit = core[2];
            if (second == 'I' && core.Length == 7 && IsDigit(core.Substring(2, 2))
                && core.EndsWith("ANT", StringComparison.Ordinal)) return "RI1AN";

            if (digit != '0' && digit != '8' && digit != '9') return null;

            // RP80A: a second digit is an anniversary call, and those are listed one by
            // one in both files - there is no rule for them.
            char first = core.Length > 3 ? core[3] : '\0';
            if (first != '\0' && (first < 'A' || first > 'Z')) return null;

            bool rare = "BHPRS".IndexOf(second) >= 0;
            bool perm = second == 'I' && digit != '0' && (first == 'F' || first == 'G');
            if (!rare && !perm) return null;

            return "UA" + digit + (first == '\0' ? "" : first.ToString());
        }

        private static bool IsDigit(string s)
        {
            foreach (char c in s) if (c < '0' || c > '9') return false;
            return s.Length > 0;
        }

        private static char FirstDigit(string s)
        {
            foreach (char c in s) if (c >= '0' && c <= '9') return c;
            return '\0';
        }
    }
}
