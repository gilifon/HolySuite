using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace HolyLogger
{
    // One message he sent to the developers, as it was kept.
    public sealed class SentMessage
    {
        public DateTime Sent { get; set; }          // his own clock
        public string Subject { get; set; }
        public string Body { get; set; }
        public string AnswerTo { get; set; }        // the address the answer goes to
        [JsonIgnore] public List<string> Pictures { get; set; } = new List<string>();   // full paths, in the order sent
    }

    // A COPY OF EVERY MESSAGE SENT TO THE DEVELOPERS (4Z1TL's wish, 2026-12-30; Help > Support > Messages you sent).
    // One folder for each message: message.json and its pictures. Our answers go to his own mail, so they are not here.
    public static class SentMessages
    {
        const string FileName = "message.json";

        public static string Folder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "4Z1KD", "HolyLogger", "SentMessages");

        // Only after the server took the message. A copy that cannot be kept must never look like a failed send.
        public static bool Keep(SentMessage m, IEnumerable<string> pictures, string folder = null)
        {
            try
            {
                string start = Path.Combine(folder ?? Folder, m.Sent.ToString("yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture));
                string dir = start;
                for (int n = 2; Directory.Exists(dir); n++) dir = start + " (" + n + ")";
                Directory.CreateDirectory(dir);

                int i = 0;
                foreach (string p in pictures ?? Enumerable.Empty<string>())
                {
                    try { if (File.Exists(p)) File.Copy(p, Path.Combine(dir, (++i).ToString("00") + Path.GetExtension(p)), true); }
                    catch (Exception ex) { Log.Swallow(ex); }
                }
                File.WriteAllText(Path.Combine(dir, FileName), JsonConvert.SerializeObject(m, Formatting.Indented), Encoding.UTF8);
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("The copy of a sent message could not be kept: " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        // The newest first. One that cannot be read is left out; the others are still shown.
        public static List<SentMessage> All(string folder = null)
        {
            var found = new List<SentMessage>();
            string root = folder ?? Folder;
            if (!Directory.Exists(root)) return found;
            foreach (string dir in Directory.GetDirectories(root))
            {
                try
                {
                    string file = Path.Combine(dir, FileName);
                    if (!File.Exists(file)) continue;
                    var m = JsonConvert.DeserializeObject<SentMessage>(File.ReadAllText(file, Encoding.UTF8));
                    if (m == null) continue;
                    m.Pictures = Directory.GetFiles(dir).Where(f => !f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                                          .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                    found.Add(m);
                }
                catch (Exception ex) { Log.Swallow(ex); }
            }
            return found.OrderByDescending(m => m.Sent).ToList();
        }

        // Hebrew is read from the right: the first letter that has a direction decides.
        public static bool IsRightToLeft(string text)
        {
            foreach (char c in text ?? "")
            {
                if (c >= '\u0590' && c <= '\u08FF') return true;
                if (char.IsLetter(c)) return false;
            }
            return false;
        }
    }
}
