using System;
using System.Diagnostics;
using System.IO;

namespace HolyLogger.Tests
{
    // "?SL" in the DX callsign box: one ? at the start stands for any number of characters.
    public static class CallsignPartTests
    {
        private static CallsignIndex Index(params string[] calls)
        {
            var index = new CallsignIndex();
            index.LoadFromStrings(calls);
            return index;
        }

        [Test] public static void The_part_is_found_after_any_number_of_characters()
        {
            var index = Index("4Z5SL", "K1SL", "2E0ASL", "SL5AB", "4X1AA", "4Z5SLA", "4Z5SL/M");
            Check.Equal("K1SL 4Z5SL 2E0ASL 4Z5SLA 4Z5SL/M", string.Join(" ", index.WithPartInside("SL", 500)));
        }

        [Test] public static void A_question_mark_inside_the_part_is_one_character()
        {
            var index = Index("4Z5SL", "4Z5AL", "4Z51SL");
            Check.Equal("4Z5AL 4Z5SL", string.Join(" ", index.WithPartInside("Z5?L", 500)));
        }

        [Test] public static void A_callsign_added_while_running_is_found_too()
        {
            var index = Index("4X1AA");
            index.Add("4Z5SL");
            Check.Equal("4Z5SL", string.Join(" ", index.WithPartInside("SL", 500)));
        }

        [Test] public static void The_real_list_gives_4Z5SL_and_is_quick()
        {
            string file = Path.Combine(Environment.GetEnvironmentVariable("HOLY_SRC") ?? "", @"Data\callsigns_merged_big.txt");
            if (!File.Exists(file)) return;

            var index = new CallsignIndex();
            int version; bool sorted;
            index.LoadFromFile(file, out version, out sorted);
            index.WithPartInside("SL", 500);

            var clock = Stopwatch.StartNew();
            var found = index.WithPartInside("SL", 500);
            clock.Stop();
            Console.WriteLine("    ?SL: 4Z5SL is line " + (found.IndexOf("4Z5SL") + 1) + " of " + found.Count + ", " + clock.ElapsedMilliseconds + " ms");
            Check.True(found.Contains("4Z5SL"), "4Z5SL in the list for ?SL");
            Check.True(clock.ElapsedMilliseconds < 200, "quick enough for every key typed");
        }
    }
}
