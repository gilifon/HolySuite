using System;
using System.Collections.Generic;
using System.Linq;

namespace HolyParser
{
    // WHAT WAS ANSWERED, FOR EACH KIND OF PROBLEM BY ITSELF (his design, 2026-12-31). One mark for the whole QSO
    // hid its other problems too: a country that was fixed hid a wrong frequency nobody had looked at.
    //
    // Kept as text in one column: "|Wrong continent=1|Frequency is outside the ham bands=2|".
    //   1 fixed, 2 approved, 4 approved with an AI   (the same numbers as review_state)
    // A kind is known by its name, so a kind that gets a new name is asked about again.
    public static class FixerMarks
    {
        public const int Fixed = 1, Approved = 2, ApprovedWithAi = 4;

        // Not a kind of problem: an approval from before there were marks, which covers the whole QSO.
        public const string WholeQso = "*";
        // Not a kind either: other problems of the QSO were on show and got no answer yet.
        private const string Open = "?";

        public static int Of(string marks, string kind)
        {
            int state;
            return Read(marks).TryGetValue(kind ?? "", out state) ? state : 0;
        }

        public static bool Any(string marks, params int[] states)
        {
            return Read(marks).Any(m => m.Key != Open && states.Contains(m.Value));
        }

        public static bool HasOpen(string marks) => Of(marks, Open) != 0;

        public static string With(string marks, string kind, int state, bool othersOpen)
        {
            Dictionary<string, int> all = Read(marks);
            all[kind] = state;
            if (othersOpen) all[Open] = 1; else all.Remove(Open);
            return "|" + string.Join("|", all.Select(m => m.Key + "=" + m.Value)) + "|";
        }

        private static Dictionary<string, int> Read(string marks)
        {
            var all = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string part in (marks ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int at = part.LastIndexOf('='), state;
                if (at > 0 && int.TryParse(part.Substring(at + 1), out state)) all[part.Substring(0, at)] = state;
            }
            return all;
        }
    }
}
