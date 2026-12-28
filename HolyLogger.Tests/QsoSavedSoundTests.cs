using System;
using System.IO;

namespace HolyLogger.Tests
{
    // The sound of a saved QSO: his file, or the chime when his cannot be played. Nothing is played here.
    public static class QsoSavedSoundTests
    {
        [Test] public static void His_file_is_played_and_the_chime_when_it_cannot_be()
        {
            string dir = Path.Combine(Path.GetTempPath(), "QsoSavedSound" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string mine = Path.Combine(dir, "mine.wav"), chime = Path.Combine(dir, "chime.wav"), bad = Path.Combine(dir, "bad.wav");
                Check.True(AudioMessages.Save(mine, new short[] { 1, 2, 3 }, 8000), "saved");
                Check.True(AudioMessages.Save(chime, new short[] { 4, 5 }, 8000), "saved");
                File.WriteAllText(bad, "not a sound");

                string key, again; short[] s; int rate;
                Check.True(QsoSavedSound.Choose(mine, chime, null, out key, out s, out rate), "his file");
                Check.Equal(3, s.Length, "his file is the one read");
                Check.True(QsoSavedSound.Choose(mine, chime, key, out again, out s, out rate) && s == null && again == key, "not read twice");

                foreach (string file in new[] { null, "", bad, Path.Combine(dir, "gone.wav") })
                {
                    Check.True(QsoSavedSound.Choose(file, chime, null, out key, out s, out rate), "the chime");
                    Check.Equal(2, s.Length, "the chime for: " + file);
                }
                Check.True(!QsoSavedSound.Choose("", Path.Combine(dir, "gone.wav"), null, out key, out s, out rate), "nothing to play");
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test] public static void The_volume_stays_between_silent_and_full()
        {
            Check.Equal(0.0, QsoSavedSound.Level(-5), "under");
            Check.Equal(0.5, QsoSavedSound.Level(50), "half");
            Check.Equal(1.0, QsoSavedSound.Level(300), "over");
        }

        [Test] public static void Off_until_he_ticks_it_and_the_file_stays_on_this_computer()
        {
            var p = Properties.Settings.Default.Properties;
            Check.Equal("False", (string)p["QsoSavedSoundOn"].DefaultValue, "off");
            Check.Equal("50", (string)p["QsoSavedSoundVolume"].DefaultValue, "volume");
            Check.True(ProfileManager.ComputerOnly.Contains("QsoSavedSoundFile"), "a path on this disk");
        }
    }
}
