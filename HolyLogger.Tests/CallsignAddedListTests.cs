using System;
using System.IO;

namespace HolyLogger.Tests
{
    // The callsigns users add: kept in the operator's own folder, beside the big list that is only read.
    public static class CallsignAddedListTests
    {
        private static string NewFile()
        {
            return Path.Combine(Path.GetTempPath(), "HolyLoggerTests-" + Guid.NewGuid().ToString("N") + ".txt");
        }

        private static string Text(CallsignAddedList list)
        {
            return list.Version + " | " + string.Join(" ", list.Added) + " | " + string.Join(" ", list.Removed);
        }

        [Test] public static void What_the_server_sent_is_there_at_the_next_start()
        {
            string file = NewFile();
            try
            {
                var list = new CallsignAddedList(file, 732);
                Check.Equal("732 |  | ", Text(list));
                list.Apply(new[] { "PI27HNY", "K3L" }, new[] { "BAD1X" }, 735);
                list.Save();
                list.Apply(new[] { "4Z9NEW" }, new[] { "K3L" }, 737);
                list.Save();   // over the first one

                Check.Equal("737 | 4Z9NEW PI27HNY | BAD1X K3L", Text(new CallsignAddedList(file, 732)));
            }
            finally { File.Delete(file); }
        }

        [Test] public static void A_newer_big_list_starts_it_again_and_an_older_one_leaves_no_hole()
        {
            string file = NewFile();
            try
            {
                var list = new CallsignAddedList(file, 732);
                list.Apply(new[] { "PI27HNY" }, new string[0], 740);
                list.Save();

                Check.Equal("800 |  | ", Text(new CallsignAddedList(file, 800)));
                Check.Equal("740 | PI27HNY | ", Text(new CallsignAddedList(file, 735)));
                Check.Equal("100 |  | ", Text(new CallsignAddedList(file, 100)));
                File.WriteAllText(file, "rubbish");
                Check.Equal("732 |  | ", Text(new CallsignAddedList(file, 732)));
            }
            finally { File.Delete(file); }
        }

        [Test] public static void A_callsign_worked_while_others_are_being_sent_is_not_lost()
        {
            string file = NewFile();
            try
            {
                var pending = new PendingCallsigns(file);
                pending.Add("4Z9AA"); pending.Add("4Z9BB"); pending.Add("4Z9AA");
                var sent = pending.All();
                Check.Equal("4Z9AA 4Z9BB", string.Join(" ", sent));

                pending.Add("4Z9CC");
                pending.Remove(sent);
                Check.Equal("4Z9CC", string.Join(" ", new PendingCallsigns(file).All()));

                pending.Remove(pending.All());
                Check.False(File.Exists(file), "the file is gone when nothing waits");
            }
            finally { File.Delete(file); }
        }

        [Test] public static void A_callsign_the_server_took_out_is_not_found()
        {
            var index = new CallsignIndex();
            index.LoadFromStrings(new[] { "4X1AA", "4Z4DX", "K1SL" });
            index.Add("4Z9NEW"); index.Add("4Z9TWO");
            index.Remove("4Z4DX"); index.Remove("4Z9NEW"); index.Remove("W1NOT");

            Check.Equal(3, index.Count);
            Check.True(index.BinarySearch("4Z4DX") < 0, "taken out of the block");
            Check.True(index.BinarySearch("4Z9NEW") < 0, "taken out of the added ones");
            Check.Equal("4X1AA", index[index.BinarySearch("4X1AA")]);
            Check.Equal("K1SL", index[index.BinarySearch("K1SL")]);
            index.Add("4X1A");
            Check.Equal("4X1AA", index[index.FirstNotBefore("4X1A")]);
            Check.Equal("4Z9TWO", index[index.BinarySearch("4Z9TWO")]);
        }
    }
}
