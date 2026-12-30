using System;
using System.IO;
using System.Linq;

namespace HolyLogger.Tests
{
    // Help > Support > Messages you sent (4Z1TL's wish, 2026-12-30).
    public static class SentMessagesTests
    {
        [Test] public static void Every_message_is_kept_and_the_newest_is_first()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sent-" + Guid.NewGuid().ToString("N"));
            try
            {
                Check.Equal(0, SentMessages.All(dir).Count, "nothing sent yet");
                Directory.CreateDirectory(dir);
                string pic = Path.Combine(dir, "picture-1.png");
                File.WriteAllText(pic, "p");
                var at = new DateTime(2026, 12, 30, 18, 44, 0);
                Check.True(SentMessages.Keep(new SentMessage { Sent = at, Subject = "First", Body = "a\r\nb", AnswerTo = "me@x.org" }, null, dir), "kept");
                Check.True(SentMessages.Keep(new SentMessage { Sent = at, Subject = "Same second" }, new[] { pic, Path.Combine(dir, "gone.png") }, dir), "a second one in the same second");
                SentMessages.Keep(new SentMessage { Sent = at.AddDays(1), Subject = "\u05e9\u05dc\u05d5\u05dd" }, null, dir);
                Directory.CreateDirectory(Path.Combine(dir, "broken"));
                File.WriteAllText(Path.Combine(dir, "broken", "message.json"), "{ not json");

                var all = SentMessages.All(dir);
                Check.Equal(3, all.Count, "the broken one is left out");
                Check.Equal("\u05e9\u05dc\u05d5\u05dd", all[0].Subject, "the newest is first, in Hebrew too");
                Check.Equal("a\r\nb", all.Single(m => m.Subject == "First").Body, "the text as written");
                Check.Equal(1, all.Single(m => m.Subject == "Same second").Pictures.Count, "with its picture");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test] public static void Hebrew_is_shown_from_the_right()
        {
            Check.True(SentMessages.IsRightToLeft("73, \u05d3\u05df"), "numbers do not decide");
            Check.True(!SentMessages.IsRightToLeft("Hello \u05d3\u05df"), "English first");
            Check.True(!SentMessages.IsRightToLeft(null), "nothing");
        }
    }
}
