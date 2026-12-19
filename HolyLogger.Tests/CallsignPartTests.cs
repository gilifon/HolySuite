using System;
using System.Diagnostics;
using System.IO;

namespace HolyLogger.Tests
{
    // "?SL" in the DX callsign box: one ? stands for any number of characters, at the start or in the middle.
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
            Check.Equal("K1SL 4Z5SL 2E0ASL 4Z5SLA 4Z5SL/M", string.Join(" ", index.Matching("?SL", 500)));
        }

        [Test] public static void One_question_mark_in_the_middle_is_any_number_of_characters()
        {
            var index = Index("4Z4DX", "4DX", "4XDX", "4Z4DXA", "4Z4DX/P", "5Z4DX", "4Z4XD");
            Check.Equal("4XDX 4Z4DX 4Z4DXA 4Z4DX/P", string.Join(" ", index.Matching("4?DX", 500)));
        }

        [Test] public static void Every_lone_question_mark_counts_and_two_together_are_one_each()
        {
            var index = Index("4Z5SL", "4Z5AL", "4Z51SL", "4X5L");
            Check.Equal("4Z5AL 4Z5SL 4Z51SL", string.Join(" ", index.Matching("?Z5?L", 500)));
            Check.Equal("4Z51SL", string.Join(" ", index.Matching("?5??L", 500)));
            Check.False(CallsignIndex.HasAnyNumberMark("4??DX"), "two together");
            Check.False(CallsignIndex.HasAnyNumberMark("4Z5?"), "at the end");
            Check.True(CallsignIndex.HasAnyNumberMark("4?DX"), "one in the middle");
        }

        [Test] public static void The_marks_tell_what_was_typed()
        {
            Check.Equal("T??TT", new string(CallsignIndex.Marks("4Z4DX", "4?DX")));
            Check.Equal("???TT  ", new string(CallsignIndex.Marks("4Z5SL/M", "?SL")));
        }

        [Test] public static void A_callsign_added_while_running_is_found_too()
        {
            var index = Index("4X1AA");
            index.Add("4Z5SL");
            Check.Equal("4Z5SL", string.Join(" ", index.Matching("?SL", 500)));
        }

        [Test] public static void The_real_list_gives_4Z5SL_and_is_quick()
        {
            string file = Path.Combine(Environment.GetEnvironmentVariable("HOLY_SRC") ?? "", @"Data\callsigns_merged_big.txt");
            if (!File.Exists(file)) return;

            var index = new CallsignIndex();
            int version; bool sorted;
            index.LoadFromFile(file, out version, out sorted);
            index.Matching("?SL", 500);

            var clock = Stopwatch.StartNew();
            var found = index.Matching("?SL", 500);
            clock.Stop();
            Console.WriteLine("    ?SL: 4Z5SL is line " + (found.IndexOf("4Z5SL") + 1) + " of " + found.Count + ", " + clock.ElapsedMilliseconds + " ms");
            Check.True(found.Contains("4Z5SL"), "4Z5SL in the list for ?SL");
            Check.True(index.Matching("4?DX", 500).Contains("4Z4DX"), "4Z4DX in the list for 4?DX");
            Check.True(clock.ElapsedMilliseconds < 200, "quick enough for every key typed");
        }
    }
}
