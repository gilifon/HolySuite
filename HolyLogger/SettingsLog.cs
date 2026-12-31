using System;
using System.Collections.Generic;
using System.Configuration;
using System.Globalization;
using System.Linq;
using System.Text;

namespace HolyLogger
{
    // THE SETTINGS, WRITTEN INTO THE LOG AT EVERY START (his request, 2026-12-20). An operator reported that
    // 10.0.19 did not tell him about 10.0.20, and his log could not say whether the box for it was ticked.
    //
    // Only what differs from the default is written, and how many do not - which says the same as all of
    // them and stays short enough to be there at every start.
    //
    // AN OPERATOR SENDS THIS FILE TO OTHER PEOPLE. A password, a key, a user name or a mail address is never
    // in it, only whether there is one. SettingsLogTests fails when a new setting looks like a secret and is
    // not decided here.
    internal static class SettingsLog
    {
        private const int LongestValue = 160;    // a list or a store: its size is written instead
        private const int LongestLine = 900;

        private static readonly string[] SecretWords = { "password", "apikey", "api_key", "token", "secret" };

        private static readonly HashSet<string> Private = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "QrzMoreKeys", "qrz_username", "hamqth_username", "EqslUsername", "ClublogEmail", "LotwWebUser",
            "PersonalInfoName", "PersonalInfoEmail", "PersonalInfoEmailConf", "SupportSenderName", "SupportSenderEmail",
            "CabrilloHeaderStore",      // name, address and mail of the contest header
        };

        internal static bool IsPrivate(string name)
        {
            return Private.Contains(name)
                || SecretWords.Any(w => name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        internal static string Describe(string name, string value)
        {
            value = value ?? string.Empty;
            if (IsPrivate(name)) return name + (value.Length == 0 ? "=(empty)" : "=(filled in, not shown)");
            if (value.Length > LongestValue)
                return name + "=(" + value.Length.ToString(CultureInfo.InvariantCulture) + " characters)";
            return name + "=" + value.Replace("\r", " ").Replace("\n", " ");
        }

        internal static List<string> Lines(IEnumerable<string> items)
        {
            var lines = new List<string>();
            var line = new StringBuilder();
            foreach (string item in items)
            {
                if (line.Length > 0 && line.Length + item.Length > LongestLine)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                }
                if (line.Length > 0) line.Append(" | ");
                line.Append(item);
            }
            if (line.Length > 0) lines.Add(line.ToString());
            return lines;
        }

        // What every setting is now, against its default.
        internal static List<string> Changed(ApplicationSettingsBase settings, out int atDefault)
        {
            var changed = new List<string>();
            atDefault = 0;
            foreach (SettingsProperty p in settings.Properties.Cast<SettingsProperty>()
                                                   .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                string now;
                try { now = Convert.ToString(settings[p.Name], CultureInfo.InvariantCulture) ?? string.Empty; }
                catch (Exception ex) { changed.Add(p.Name + "=(could not be read: " + ex.GetType().Name + ")"); continue; }

                string byDefault = Convert.ToString(p.DefaultValue, CultureInfo.InvariantCulture) ?? string.Empty;
                if (string.Equals(now, byDefault, StringComparison.OrdinalIgnoreCase)) { atDefault++; continue; }
                changed.Add(Describe(p.Name, now));
            }
            return changed;
        }

        public static void WriteAtStart()
        {
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                int atDefault;
                List<string> changed = Changed(Properties.Settings.Default, out atDefault);
                List<string> lines = Lines(changed);

                Log.Warn("SETTINGS  HolyLogger " + ReleaseNotes.CurrentVersion
                         + " | " + System.Reflection.Assembly.GetExecutingAssembly().Location
                         + " | " + Environment.OSVersion.VersionString
                         + " | language " + CultureInfo.CurrentCulture.Name
                         + " | " + changed.Count.ToString(CultureInfo.InvariantCulture) + " settings differ from the default, "
                         + atDefault.ToString(CultureInfo.InvariantCulture) + " are at the default"
                         + " | read in " + watch.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms");
                foreach (string line in lines) Log.Warn("SETTINGS  " + line);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }
    }
}
