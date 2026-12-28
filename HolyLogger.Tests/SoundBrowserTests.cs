using System;
using System.IO;
using System.Linq;

namespace HolyLogger.Tests
{
    // The sound browser: which files it lists, and what it hands back. Nothing is played here.
    public static class SoundBrowserTests
    {
        static string NewFolder(params string[] files)
        {
            string dir = Path.Combine(Path.GetTempPath(), "SoundBrowser" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            for (int i = 0; i < files.Length; i++)
            {
                string f = Path.Combine(dir, files[i]);
                File.WriteAllText(f, "x");
                File.SetLastWriteTimeUtc(f, new DateTime(2026, 1, 1 + i, 0, 0, 0, DateTimeKind.Utc));
            }
            return dir;
        }

        static string Names(System.Collections.Generic.IEnumerable<SoundBrowserWindow.Entry> all)
        {
            return string.Join("|", all.Select(e => e.Name));
        }

        [Test] public static void It_lists_only_sounds_by_name_or_the_newest_first()
        {
            string dir = NewFolder("b.wav", "notes.txt", "A.MP3", "c.WAV");
            try
            {
                var ask = new SoundBrowserWindow.Ask { Current = Path.Combine(dir, "B.wav") };
                var all = SoundBrowserWindow.Entries(dir, ask);
                Check.Equal("A.MP3|b.wav|c.WAV", Names(all), "by name");
                Check.Equal("b.wav", Names(all.Where(e => e.InUse)), "the one in use");
                Check.Equal(Path.Combine(dir, "c.WAV"), all[2].Value, "a full path is handed back");

                ask.NewestFirst = true;
                Check.Equal("c.WAV|A.MP3|b.wav", Names(SoundBrowserWindow.Entries(dir, ask)), "newest first");
                Check.Equal(0, SoundBrowserWindow.Entries(Path.Combine(dir, "gone"), ask).Count, "a folder that has gone");
            }
            finally { Directory.Delete(dir, true); }
        }

        // The settings of everyone who already chose a sound hold "Chime" or "Ring08.wav": these must stay valid.
        [Test] public static void A_cluster_alert_keeps_a_Windows_sound_by_its_name_alone()
        {
            var ask = new SoundBrowserWindow.Ask { Names = new[] { "Chime", "Beep" }, Current = "beep" };
            var all = SoundBrowserWindow.Entries(SoundBrowserWindow.WindowsFolder, ask);
            Check.Equal("Chime|Beep", Names(all.Take(2)), "the names come first");
            Check.Equal("Beep", Names(all.Where(e => e.InUse)), "in use");
            foreach (var e in all.Skip(2).Where(e => e.Name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)))
            {
                Check.Equal(e.Name, e.Value, "the name alone");
                Check.True(File.Exists(MainWindow.AlertSoundFile(e.Value)), "and it is found again: " + e.Value);
            }

            ask.Names = null;   // the other places keep a full path
            foreach (var e in SoundBrowserWindow.Entries(SoundBrowserWindow.WindowsFolder, ask))
                Check.Equal(e.Path, e.Value, "the path");

            string dir = NewFolder("mine.wav");
            try
            {
                string mine = Path.Combine(dir, "mine.wav");
                ask.Names = new[] { "Chime" };
                Check.Equal("mine.wav", Names(SoundBrowserWindow.Entries(dir, ask)), "no names in his own folder");
                Check.Equal(mine, SoundBrowserWindow.Entries(dir, ask)[0].Value, "his own file: the full path");
                Check.Equal(mine, MainWindow.AlertSoundFile(mine), "a full path stays as it is");
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test] public static void Find_My_Sounds_takes_every_MP3_but_WAV_only_from_his_own_folders()
        {
            string disk = NewFolder("top.mp3", "top.wav");
            try
            {
                foreach (string f in new[] { @"Music\a.wav", @"Music\Old\b.mp3", @"Other\c.mp3", @"Other\c.wav", @"Windows\w.mp3",
                                             @"Program Files\p.mp3", @"Other\Windows\d.mp3", @"Secret\s.mp3" })
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(disk, f)));
                    File.WriteAllText(Path.Combine(disk, f), "x");
                }
                File.SetAttributes(Path.Combine(disk, "Secret"), FileAttributes.Directory | FileAttributes.Hidden);

                var got = new System.Collections.Generic.List<string>();
                SoundFinder.Search(new[] { Path.Combine(disk, "Music"), null }, new[] { disk }, () => false, got.AddRange);
                Check.Equal(@"Music\a.wav|Music\Old\b.mp3|top.mp3|Other\c.mp3|Other\Windows\d.mp3",
                    string.Join("|", got.Select(f => f.Substring(disk.Length + 1))), "found, his own folders first, each one once");

                got.Clear();
                SoundFinder.Search(new string[0], new[] { disk }, () => true, got.AddRange);
                Check.Equal(0, got.Count, "stopped");
            }
            finally { Directory.Delete(disk, true); }
        }

        [Test] public static void He_chooses_MP3_or_WAV()
        {
            Check.True(SoundBrowserWindow.Shown("a.MP3", true, false) && !SoundBrowserWindow.Shown("a.wav", true, false), "MP3 only");
            Check.True(!SoundBrowserWindow.Shown("a.mp3", false, true) && SoundBrowserWindow.Shown("a.WAV", false, true), "WAV only");
        }

        [Test] public static void The_length_is_easy_to_read()
        {
            Check.Equal("1.5 seconds", SoundBrowserWindow.Length(1.5), "short");
            Check.Equal("15 seconds", SoundBrowserWindow.Length(15.2), "seconds");
            Check.Equal("2:05 minutes", SoundBrowserWindow.Length(125), "minutes");
        }
    }
}
