using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace HolyLogger
{
    // THE CALLSIGNS THE SERVER SENT SINCE THIS HOLYLOGGER WAS INSTALLED.
    //
    // The big list that comes with the installer lies under Program Files, where an ordinary user may
    // not write. The update used to be written into it, so on an installed copy it failed at every start
    // and nobody saw a callsign another user had added until the next installer (found 2026-12-19).
    //
    // So the big list is only read. What the server adds to it, or takes out of it, is kept in this small
    // file in the operator's own folder, with the number of the last change it holds - the next start
    // asks the server only for what came after that.
    //
    // First line: "<last change> <the big list's own number when this file was begun>". Then one callsign
    // per line; "-" in front of one means the server took it out.
    internal sealed class CallsignAddedList
    {
        private readonly string _path;

        public int Version { get; private set; }
        public int BaseVersion { get; private set; }
        public readonly HashSet<string> Added = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> Removed = new HashSet<string>(StringComparer.Ordinal);

        // shippedVersion: the number on the first line of the big list. A newer installer brings a big
        // list that already holds everything in here, and then this starts again from nothing.
        public CallsignAddedList(string path, int shippedVersion)
        {
            _path = path;
            Version = BaseVersion = shippedVersion;

            try
            {
                if (!File.Exists(path)) return;
                string[] lines = File.ReadAllLines(path);
                if (lines.Length == 0) return;

                string[] head = lines[0].Split(' ');
                int version, begunAt;
                if (head.Length != 2 || !TryNumber(head[0], out version) || !TryNumber(head[1], out begunAt)) return;

                // Older than the list this file was begun on: there would be a hole between the two.
                if (version <= shippedVersion || shippedVersion < begunAt) return;

                Version = version;
                BaseVersion = begunAt;
                for (int i = 1; i < lines.Length; i++)
                {
                    string call = lines[i].Trim();
                    if (call.Length > 1 && call[0] == '-') Removed.Add(call.Substring(1));
                    else if (call.Length > 0) Added.Add(call);
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        public void Apply(IEnumerable<string> add, IEnumerable<string> remove, int version)
        {
            foreach (string call in add) { Added.Add(call); Removed.Remove(call); }
            foreach (string call in remove) { Removed.Add(call); Added.Remove(call); }
            if (version > Version) Version = version;
        }

        // Written beside the real file and then put in its place, so a power cut leaves the old one whole.
        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            var text = new StringBuilder();
            text.AppendLine(Version.ToString(CultureInfo.InvariantCulture) + " "
                            + BaseVersion.ToString(CultureInfo.InvariantCulture));
            foreach (string call in Added.OrderBy(c => c, StringComparer.Ordinal)) text.AppendLine(call);
            foreach (string call in Removed.OrderBy(c => c, StringComparer.Ordinal)) text.AppendLine("-" + call);

            string temp = _path + ".tmp";
            File.WriteAllText(temp, text.ToString());
            if (File.Exists(_path)) File.Replace(temp, _path, null); else File.Move(temp, _path);
        }

        private static bool TryNumber(string text, out int value)
        {
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }
    }

    // NEW CALLSIGNS WAITING FOR THE SERVER. Kept in a file, so one worked without internet is sent the next
    // time there is some. Used by the window (adding) and by the sending thread (taking off), hence the lock.
    internal sealed class PendingCallsigns
    {
        private readonly string _path;
        private readonly object _gate = new object();

        public PendingCallsigns(string path) { _path = path; }

        public List<string> All()
        {
            lock (_gate) return Read();
        }

        public void Add(string call)
        {
            lock (_gate)
            {
                if (Read().Contains(call)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                File.AppendAllText(_path, call + Environment.NewLine);
            }
        }

        // Only those the server has confirmed. One added while they were on their way stays in the file.
        public void Remove(ICollection<string> sent)
        {
            lock (_gate)
            {
                List<string> left = Read().Where(c => !sent.Contains(c)).ToList();
                if (left.Count == 0) File.Delete(_path); else File.WriteAllLines(_path, left);
            }
        }

        private List<string> Read()
        {
            if (!File.Exists(_path)) return new List<string>();
            return File.ReadAllLines(_path).Select(l => l.Trim().ToUpperInvariant())
                       .Where(l => l.Length > 0).Distinct().ToList();
        }
    }
}
