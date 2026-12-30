using System;
using System.IO;
using System.Linq;

namespace HolyLogger.Tests
{
    // A profile is written whole, or the old one stays (2026-12-27).
    public static class ProfileWriteTests
    {
        static void InFolder(Action<string> work)
        {
            string dir = Path.Combine(Path.GetTempPath(), "profile-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { work(dir); } finally { Directory.Delete(dir, true); }
        }

        [Test] public static void A_profile_is_written_and_nothing_is_left_beside_it()
        {
            InFolder(dir =>
            {
                string p = Path.Combine(dir, "Home.json");
                ProfileManager.WriteWhole(p, "{ \"a\": \"\u05e9\u05dc\u05d5\u05dd\" }");
                Check.Equal("{ \"a\": \"\u05e9\u05dc\u05d5\u05dd\" }", File.ReadAllText(p), "a new one");
                string old = Path.Combine(dir, "old");
                ProfileManager.WriteWhole(p, "short");
                Check.Equal("short", File.ReadAllText(p), "a shorter one over it");
                File.WriteAllText(old, "short");
                Check.True(File.ReadAllBytes(p).SequenceEqual(File.ReadAllBytes(old)), "the same bytes as before the change");
                File.Delete(old);
                Check.Equal(1, Directory.GetFiles(dir).Length, "one file only");
            });
        }

        // In a profile, "Don't save" after switching it off would switch it on again at the next start.
        [Test] public static void Auto_save_is_a_setting_but_not_part_of_a_profile()
        {
            Check.True(ProfileManager.IsKnownSetting("AutoSaveProfile"), "a setting");
            Check.Equal("True", (string)Properties.Settings.Default.Properties["AutoSaveProfile"].DefaultValue, "on in a new installation");
            Check.True(!ProfileManager.CaptureCurrent().ContainsKey("AutoSaveProfile"), "not in the profile");
        }

        [Test] public static void When_it_cannot_be_written_the_old_one_stays()
        {
            InFolder(dir =>
            {
                string p = Path.Combine(dir, "Home.json");
                File.WriteAllText(p, "old");
                bool failed = false;
                using (new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read))
                    try { ProfileManager.WriteWhole(p, "new"); } catch (Exception) { failed = true; }
                Check.True(failed, "it says so");
                Check.Equal("old", File.ReadAllText(p), "the old one is whole");
                Check.Equal(1, Directory.GetFiles(dir).Length, "nothing left beside it");
            });
        }
    }
}
