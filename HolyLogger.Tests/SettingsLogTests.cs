using System;
using System.Configuration;
using System.Linq;

namespace HolyLogger.Tests
{
    // The settings written into the log at every start. An operator sends that file to other people.
    public static class SettingsLogTests
    {
        [Test] public static void A_password_key_or_mail_address_is_never_written()
        {
            foreach (string name in new[] { "qrz_password", "EqslPassword", "ClublogPassword", "LotwWebPassword", "LotwTqslPassword",
                                            "qrz_api_key", "QrzMoreKeys", "AiApiKey", "AiApiKeyOpenRouter",
                                            "qrz_username", "hamqth_username", "hamqth_password", "EqslUsername", "LotwWebUser", "ClublogEmail",
                                            "PersonalInfoEmail", "SupportSenderEmail", "CabrilloHeaderStore" })
            {
                Check.Equal(name + "=(filled in, not shown)", SettingsLog.Describe(name, "abc123"), name);
                Check.Equal(name + "=(empty)", SettingsLog.Describe(name, ""), name + ", empty");
            }
        }

        // A new setting that sounds like a secret: hide it in SettingsLog, or add it here as harmless.
        [Test] public static void Every_setting_that_sounds_secret_is_hidden_or_known_harmless()
        {
            string[] sounds = { "pass", "key", "token", "secret", "user", "mail", "login", "auth" };
            string[] harmless = { "qrz_logbook_key_valid", "NonEnglishKeyBeep", "MarkLotwUsersInLog", "LotwSeenKeysJson",
                                  "ClusterSpotSources", "LogInfoWindowLeft", "LogInfoWindowTop" };
            var open = Properties.Settings.Default.Properties.Cast<SettingsProperty>().Select(p => p.Name)
                .Where(n => sounds.Any(w => n.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                .Where(n => !SettingsLog.IsPrivate(n) && !harmless.Contains(n))
                .Where(n => !n.StartsWith("CwKey") && !n.StartsWith("RttyKey") && !n.Contains("CwKeyer")
                            && !n.StartsWith("UserManualWindow")).ToList();
            Check.Equal("", string.Join(" ", open), "settings to decide about");
        }

        [Test] public static void Only_what_differs_is_listed_and_all_settings_are_counted()
        {
            var s = Properties.Settings.Default;
            int atDefault;
            var changed = SettingsLog.Changed(s, out atDefault);
            Check.Equal(s.Properties.Count, changed.Count + atDefault, "every setting is accounted for");
            Check.True(!changed.Any(c => c.Contains("could not be read")), "all can be read");

            bool was = s.isAutoCheckUpdates;
            try
            {
                s.isAutoCheckUpdates = false;
                Check.True(SettingsLog.Changed(s, out atDefault).Contains("isAutoCheckUpdates=False"), "the unticked box is in the list");
            }
            finally { s.isAutoCheckUpdates = was; }   // never saved
        }

        [Test] public static void Long_values_are_counted_and_lines_stay_short()
        {
            Check.Equal("BandStacks=(548 characters)", SettingsLog.Describe("BandStacks", new string('x', 548)), "a long value");
            Check.Equal("Comment=a  b", SettingsLog.Describe("Comment", "a\r\nb"), "one line only");

            var items = Enumerable.Range(0, 100).Select(i => "Setting" + i + "=" + new string('v', 40)).ToList();
            var lines = SettingsLog.Lines(items);
            Check.True(lines.All(l => l.Length < 1000), "no line is very long");
            Check.Equal(string.Join(" | ", items), string.Join(" | ", lines), "nothing is lost");
        }
    }
}
