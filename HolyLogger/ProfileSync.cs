using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Newtonsoft.Json;

namespace HolyLogger
{
    // ── THE PROFILES ON ALL HIS COMPUTERS (his wish, 2026-12-21) ──────────────────────────────────────
    //
    // "I want the profiles the user has to be synchronized between his HolyLogger computers." Decided
    // with him, step by step, before a line was written:
    //
    //  1. NOT THE DIARY. "The log is a log, and the profile is a profile, two different entities. We
    //     should never mix them together." So each profile is one small file of its own, <name>.profile,
    //     in a "Profiles" folder inside the HolyLogger Sync folder on Google Drive. Only the sign-in is
    //     shared with the log's sync.
    //
    //  2. NOT THE CLOCK. "If the clock on one computer is not correct, maybe an old profile will be
    //     considered as new one." Each profile carries a NUMBER, one more every time it is sent, from
    //     any computer: the bigger number is the newer profile. The number is a line in the file
    //     (ProfileManager.SyncNumberKey) and, on Drive, also a label on the file ("num"), so one listing
    //     of the folder a minute shows what is new without opening any file.
    //
    //  3. BOTH CHANGED: HE IS ASKED. A computer remembers the number it last agreed with Drive for each
    //     profile. Its own profile changed since then AND Drive's number went up = both changed, and
    //     HolyLogger asks which one to keep. Two computers that send the same number in the same minute
    //     are told apart by a random "tag" sent with it; the one that finds its own version replaced is
    //     asked too, so nothing is lost quietly.
    //
    //  4. OLDER AND NEWER VERSIONS. A setting this version does not know is skipped when the profile is
    //     applied and KEPT when it is saved (ProfileManager.Save), so the newer computer gets it back. A
    //     setting missing from the profile keeps the value it has on this computer.
    //
    //  5. WHAT BELONGS TO ONE COMPUTER STAYS THERE: COM ports, sound cards, folders
    //     (ProfileManager.ComputerOnly). They are left out of the Drive copy, and a profile coming from
    //     Drive keeps this computer's own values for them.
    //
    // A deleted profile leaves a small "deleted" mark on Drive (label deleted = 1), so the other computer
    // does not send it back. A change beats a delete: a profile changed on one computer and deleted on
    // the other comes back. Before a profile is replaced or deleted here, its last copy is kept in
    // Profiles\Old (one per profile name).
    //
    // The work is ProfileSyncCore, which knows nothing of windows or of Google: the tests run it with
    // two computers and a Drive in memory. ProfileSync below joins it to the program.
    public sealed class ProfileSyncCore
    {
        public string LocalDir;          // the Profiles folder: <name>.json
        public string StatePath;         // what was last agreed with Drive, per profile (never in LocalDir)
        public string Machine = Environment.MachineName;
        public string Account = "";      // the Google account: another account starts from nothing
        public ISyncDrive Drive;

        // The hidden copy after a close only sends; it never takes or asks.
        public bool SendOnly;

        // HolyLogger is closing: nothing new is begun, and nothing half-made is kept (2027-01-01).
        public Func<bool> Stopping = () => false;
        void LeaveIfStopping() { if (Stopping()) throw new OperationCanceledException("HolyLogger is closing; it goes on at the next start"); }

        public Func<string, bool> IsActive = n => false;
        // The settings running now differ from the active profile's file (he has not saved them).
        public Func<bool> ActiveHasUnsavedChanges = () => false;
        // The active profile's file was replaced by another computer's (name, that computer).
        public Action<string, string> ActiveTakenFromOther = (n, m) => { };
        // Called BEFORE the active profile's file is deleted, so it can stop being the active one first.
        public Action<string> BeforeActiveDeleted = n => { };
        // Both changed: ask him (once), and he answers through Decide.
        public Action<Conflict> Ask = c => { };

        // THE EXTRAS (2026-12-22): the move kit sent with every profile (ProfileManager.SyncKitText), and
        // the mark of what in it is worth sending again for (SyncKitMark). Null in the tests that do not
        // need them. The hidden copy after a close cannot make a kit (it never opens the database), so
        // the last one made is kept in KitCachePath and it sends that.
        public Func<Dictionary<string, string>, string> Kit;
        public Func<string> KitMark;
        public string KitCachePath;

        public const string Ext = ".profile";
        const string MoveKitKey = ProfileManager.MoveKitKey;
        string _mark;   // the extras' mark, this look

        public sealed class Conflict
        {
            public string Name, OtherMachine;
            public long RemoteNumber;
            public bool Active;
        }

        sealed class Entry
        {
            public long Number;
            public string Tag, Hash, FileId;
            public bool Mine, Deleted;
            public string Choice;      // "mine" / "theirs": his answer to a question
            public long ChoiceFor;     // ... about this number on Drive
            public string KitMark;     // the extras' mark when this profile was last sent or taken
        }

        sealed class StateFile
        {
            public string Account;
            public Dictionary<string, Entry> Profiles = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            // SENDS THAT WERE BEGUN (2026-12-30): written before the first byte goes, taken out when Drive has
            // answered. HolyLogger was closed in between: Drive held number 23 from this very computer, the
            // state still said 22, and he was asked to choose between his computer and his computer.
            public Dictionary<string, Entry> Sending = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        }

        sealed class Remote
        {
            public GoogleDrive.DriveFile File;
            public long Num;
            public string Tag, Machine;
            public bool Deleted;
        }

        readonly object _gate = new object();
        StateFile _state;   // this look's, for the note of a send (Send)
        readonly HashSet<string> _asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // name#number

        // ── the state ──

        StateFile LoadState()
        {
            StateFile s = null;
            try
            {
                if (File.Exists(StatePath)) s = JsonConvert.DeserializeObject<StateFile>(File.ReadAllText(StatePath));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            if (s == null || s.Profiles == null || !string.Equals(s.Account ?? "", Account ?? "", StringComparison.OrdinalIgnoreCase))
                s = new StateFile { Account = Account ?? "" };
            s.Profiles = new Dictionary<string, Entry>(s.Profiles, StringComparer.OrdinalIgnoreCase);
            s.Sending = new Dictionary<string, Entry>(s.Sending ?? new Dictionary<string, Entry>(), StringComparer.OrdinalIgnoreCase);
            return s;
        }

        void SaveState(StateFile s)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StatePath));
            string tmp = StatePath + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(s, Formatting.Indented));
            if (File.Exists(StatePath)) File.Replace(tmp, StatePath, null); else File.Move(tmp, StatePath);
        }

        // ── the profile files here ──

        string PathFor(string name) { return Path.Combine(LocalDir, name + ".json"); }

        Dictionary<string, Dictionary<string, string>> ReadLocal()
        {
            var all = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(LocalDir)) return all;
            foreach (string f in Directory.GetFiles(LocalDir, "*.json"))
            {
                try
                {
                    var d = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(f));
                    if (d != null) all[Path.GetFileNameWithoutExtension(f)] = d;
                }
                catch (Exception ex) { Log.Warn("Profile sync: " + Path.GetFileName(f) + " cannot be read - " + ex.Message); }
            }
            return all;
        }

        // What travels: the profile without this computer's own settings, the number, a move kit, the
        // extras (sent beside it, never part of what counts as a change) and the recordings' places.
        internal static Dictionary<string, string> Travelling(Dictionary<string, string> d)
        {
            var t = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in d)
                if (!ProfileManager.ComputerOnly.Contains(kv.Key) && kv.Key != ProfileManager.SyncNumberKey
                    && kv.Key != MoveKitKey && kv.Key != ProfileManager.SyncKitKey)
                    t[kv.Key] = kv.Key == ProfileParts.AudioKey ? ProfileParts.WithoutFiles(kv.Value) : kv.Value;
            return t;
        }

        // The same text for the same profile on every computer, whatever order its lines are in.
        internal static string HashOf(Dictionary<string, string> d)
        {
            var sb = new StringBuilder();
            foreach (var kv in Travelling(d).OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.Append(kv.Key).Append('\u0001').Append(kv.Value ?? "").Append('\u0002');
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
        }

        void WriteLocal(string name, Dictionary<string, string> d)
        {
            Directory.CreateDirectory(LocalDir);
            ProfileManager.WriteWhole(PathFor(name), JsonConvert.SerializeObject(d, Formatting.Indented));
        }

        // The last copy before it is replaced or deleted, in Profiles\Old - the Profiles window lists
        // only the folder itself, so it never shows there.
        void KeepOld(string name)
        {
            try
            {
                if (!File.Exists(PathFor(name))) return;
                string old = Path.Combine(LocalDir, "Old");
                Directory.CreateDirectory(old);
                File.Copy(PathFor(name), Path.Combine(old, name + ".json"), true);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ── Drive ──

        Dictionary<string, Remote> ReadRemote(out List<GoogleDrive.DriveFile> extra)
        {
            var byName = new Dictionary<string, List<Remote>>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Drive.List())
            {
                if (f.Name == null || !f.Name.EndsWith(Ext, StringComparison.OrdinalIgnoreCase)) continue;
                string name = f.Name.Substring(0, f.Name.Length - Ext.Length);
                var p = f.Props ?? new Dictionary<string, string>();
                p.TryGetValue("num", out string num);
                p.TryGetValue("tag", out string tag);
                p.TryGetValue("machine", out string machine);
                p.TryGetValue("deleted", out string deleted);
                long.TryParse(num, out long n);
                var r = new Remote { File = f, Num = n, Tag = tag ?? "", Machine = machine ?? "", Deleted = deleted == "1" };
                if (!byName.TryGetValue(name, out var list)) byName[name] = list = new List<Remote>();
                list.Add(r);
            }
            // Two files of one name (two computers made it in the same minute): every computer takes the
            // same one - the biggest number, then the tag - and the rest are removed.
            var best = new Dictionary<string, Remote>(StringComparer.OrdinalIgnoreCase);
            extra = new List<GoogleDrive.DriveFile>();
            foreach (var kv in byName)
            {
                var ordered = kv.Value.OrderByDescending(r => r.Num).ThenBy(r => r.Tag, StringComparer.Ordinal).ToList();
                best[kv.Key] = ordered[0];
                extra.AddRange(ordered.Skip(1).Select(r => r.File));
            }
            return best;
        }

        Dictionary<string, string> Download(Remote r)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "HolyLoggerProfile" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                Drive.ReadTo(r.File.Id, 0, tmp, false);
                return JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(tmp))
                       ?? new Dictionary<string, string>();
            }
            finally { try { File.Delete(tmp); } catch (Exception swallowed) { Log.Swallow(swallowed); } }
        }

        // ── one look, once a minute ──

        public void Tick()
        {
            lock (_gate)
            try
            {
                NoteAnswers();
                var state = _state = LoadState();
                var local = ReadLocal();
                var remote = ReadRemote(out var extra);
                if (!SendOnly)
                    foreach (var f in extra)
                    {
                        try { Drive.Delete(f.Id); }
                        catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }

                _mark = null;
                if (KitMark != null && !SendOnly)
                {
                    try { _mark = KitMark(); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }

                var names = new HashSet<string>(local.Keys, StringComparer.OrdinalIgnoreCase);
                names.UnionWith(remote.Keys);
                names.UnionWith(state.Profiles.Keys);
                foreach (string name in names)
                {
                    if (Stopping()) break;
                    state.Profiles.TryGetValue(name, out var e);
                    string choice = e?.Choice;
                    try
                    {
                        local.TryGetValue(name, out var l);
                        remote.TryGetValue(name, out var r);
                        if (r != null && state.Sending.TryGetValue(name, out var begun) && begun.Tag == r.Tag)
                        {
                            // begun here and cut short, but it did arrive: what Drive holds is our own
                            Log.Warn("Profile sync: \"" + name + "\" number " + r.Num + " is this computer's own, sent just before HolyLogger closed.");
                            begun.FileId = r.File.Id;
                            state.Profiles[name] = e = begun;
                            state.Sending.Remove(name);
                        }
                        Entry now = Step(name, l, r, e);
                        if (now == null) state.Profiles.Remove(name); else state.Profiles[name] = now;
                    }
                    catch (OperationCanceledException) when (Stopping())
                    {
                        if (e != null) e.Choice = choice;   // his answer was not acted on yet: it stands
                    }
                    catch (Exception ex) { Log.Warn("Profile sync: \"" + name + "\" - " + ex.GetBaseException().Message); }
                    finally { SaveState(state); }   // after each one: what was done is never done twice
                }
            }
            finally { NoteAnswers(); }   // given while this look went on
        }

        // What to do with one profile; returns what is agreed with Drive afterwards (null = nothing known).
        Entry Step(string name, Dictionary<string, string> l, Remote r, Entry e)
        {
            string h = l != null ? HashOf(l) : null;
            bool localChanged = l != null && (e == null || e.Deleted || e.Hash != h);
            bool remoteNewer = r != null && e != null && (r.Num > e.Number || (r.Num == e.Number && r.Tag != (e.Tag ?? "")));

            // his answer to a question about exactly this version on Drive
            if (e != null && e.Choice != null && r != null && e.ChoiceFor == r.Num && !SendOnly)
            {
                bool mine = e.Choice == "mine";
                e.Choice = null;
                if (mine && l != null) return Upload(name, l, h, Math.Max(r.Num, e.Number) + 1, r, e);
                if (!mine && !r.Deleted) return Take(name, l, r);
            }

            if (e == null)
            {
                if (l != null)
                {
                    if (r == null) return Upload(name, l, h, 1, null, null);
                    if (r.Deleted) return Upload(name, l, h, r.Num + 1, r, null);
                    if (SendOnly) return null;
                    // the same profile on both already (signing in on a second computer)
                    var rd = Download(r);
                    if (HashOf(rd) == h) return new Entry { Number = r.Num, Tag = r.Tag, Hash = h, FileId = r.File.Id };
                    AskOnce(name, r);
                    return null;
                }
                if (r != null && !r.Deleted && !SendOnly) return Take(name, null, r);
                return null;
            }

            if (l != null)
            {
                if (r == null) return Upload(name, l, h, e.Number + 1, null, e);   // gone from Drive: put it back
                if (r.Deleted)
                {
                    if (localChanged) return Upload(name, l, h, Math.Max(r.Num, e.Number) + 1, r, e);   // a change beats a delete
                    if (remoteNewer && !SendOnly) { DeleteLocal(name); return new Entry { Number = r.Num, Tag = r.Tag, Deleted = true, FileId = r.File.Id }; }
                    return e;
                }
                if (remoteNewer)
                {
                    if (SendOnly) return e;
                    bool active = IsActive(name);
                    if (localChanged || e.Mine && r.Num == e.Number || active && ActiveHasUnsavedChanges())
                    {
                        // Sent from here by a version that left no note of it (up to 10.0.45): the same computer
                        // and the same text. Not read again every minute while a question waits.
                        if (string.Equals(r.Machine, Machine, StringComparison.OrdinalIgnoreCase) && !_asked.Contains(AskKey(name, r))
                            && HashOf(Download(r)) == h)
                            return new Entry { Number = r.Num, Tag = r.Tag, Hash = h, FileId = r.File.Id, Mine = true, KitMark = e.KitMark };
                        AskOnce(name, r);
                        return e;
                    }
                    return Take(name, l, r);
                }
                // The extras changed (an eQSL account, a recording): sent again with them. Every profile once
                // when this version first runs, then the one in use.
                bool extras = _mark != null && !e.Deleted && e.KitMark != _mark && (e.KitMark == null || IsActive(name));
                if (localChanged || extras) return Upload(name, l, h, Math.Max(r.Num, e.Number) + 1, r, e);
                return e;
            }

            // no file here
            if (e.Deleted)
            {
                if (r != null && !r.Deleted && remoteNewer && !SendOnly) return Take(name, null, r);   // made again over there
                return r == null ? null : e;
            }
            // deleted here since it was agreed
            if (r == null) return null;
            if (r.Deleted) { e.Deleted = true; e.Number = r.Num; e.Tag = r.Tag; return e; }
            if (remoteNewer) return SendOnly ? e : Take(name, null, r);   // changed over there: a change beats a delete
            return Send(name, "{}", Math.Max(r.Num, e.Number) + 1, true, r, e, null);
        }

        Entry Upload(string name, Dictionary<string, string> l, string h, long n, Remote r, Entry e)
        {
            var t = Travelling(l);
            t[ProfileManager.SyncNumberKey] = n.ToString();
            string kit = null;
            try
            {
                if (Kit != null && !SendOnly)
                {
                    kit = Kit(l);
                    if (!string.IsNullOrEmpty(KitCachePath) && kit != null) File.WriteAllText(KitCachePath, kit);
                }
                else if (!string.IsNullOrEmpty(KitCachePath) && File.Exists(KitCachePath)) kit = File.ReadAllText(KitCachePath);
            }
            catch (OperationCanceledException) { throw; }   // closing: never sent without its extras for that
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            if (!string.IsNullOrEmpty(kit)) t[ProfileManager.SyncKitKey] = kit;
            LeaveIfStopping();   // the hidden copy sends it
            Entry done = Send(name, JsonConvert.SerializeObject(t, Formatting.Indented), n, false, r, e, h);
            done.KitMark = _mark ?? e?.KitMark;
            // the number is a line in the file here too
            try
            {
                if (!l.TryGetValue(ProfileManager.SyncNumberKey, out string had) || had != n.ToString())
                {
                    l[ProfileManager.SyncNumberKey] = n.ToString();
                    WriteLocal(name, l);
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return done;
        }

        Entry Send(string name, string text, long n, bool deleted, Remote r, Entry e, string h)
        {
            byte[] data = Encoding.UTF8.GetBytes(text);
            string tag = Guid.NewGuid().ToString("N").Substring(0, 12);
            var props = new Dictionary<string, string>
            {
                ["num"] = n.ToString(), ["tag"] = tag, ["machine"] = Machine, ["deleted"] = deleted ? "1" : "0",
            };
            // before the first byte: if HolyLogger is closed before Drive answers, the next look knows its own
            _state.Sending[name] = new Entry { Number = n, Tag = tag, Hash = h, Mine = true, Deleted = deleted, KitMark = _mark ?? e?.KitMark };
            SaveState(_state);
            string id = r?.File.Id;
            if (id == null && !string.IsNullOrEmpty(e?.FileId))
            {
                // made here a moment ago and not listed yet: the same file, not a second one
                try { Drive.Replace(e.FileId, data); Drive.SetProps(e.FileId, props); id = e.FileId; }
                catch (Exception) { id = null; }   // gone from Drive
                if (id != null) return Sent(name, n, tag, h, id, deleted);
            }
            if (id == null) id = Drive.Create(name + Ext, data, props);
            else
            {
                // the text first, then the number: a computer that sees the new number finds the new text
                Drive.Replace(id, data);
                Drive.SetProps(id, props);
            }
            return Sent(name, n, tag, h, id, deleted);
        }

        Entry Sent(string name, long n, string tag, string h, string id, bool deleted)
        {
            Log.Warn("Profile sync: \"" + name + "\" " + (deleted ? "deleted" : "sent") + " (number " + n + ").");
            _state.Sending.Remove(name);
            return new Entry { Number = n, Tag = tag, Hash = h, FileId = id, Mine = true, Deleted = deleted };
        }

        Entry Take(string name, Dictionary<string, string> l, Remote r)
        {
            var rd = Download(r);
            LeaveIfStopping();   // from here to the note of it (SaveState) there is no waiting
            var w = Travelling(rd);
            if (l != null)
                foreach (var kv in l)   // this computer's own ports, cards and folders, and a move kit not applied yet
                    if (ProfileManager.ComputerOnly.Contains(kv.Key) || kv.Key == MoveKitKey) w[kv.Key] = kv.Value;
            // the recordings stay where they are on this computer; new ones come with the extras
            if (l != null && w.TryGetValue(ProfileParts.AudioKey, out string audio) && l.TryGetValue(ProfileParts.AudioKey, out string mine))
                w[ProfileParts.AudioKey] = ProfileParts.WithFilesOf(audio, mine);
            // the extras become a move kit: used once, at the start where this profile is the one in use
            if (rd.TryGetValue(ProfileManager.SyncKitKey, out string kit) && !string.IsNullOrWhiteSpace(kit)) w[MoveKitKey] = kit;
            w[ProfileManager.SyncNumberKey] = r.Num.ToString();
            KeepOld(name);
            WriteLocal(name, w);
            Log.Warn("Profile sync: \"" + name + "\" taken from " + r.Machine + " (number " + r.Num + ").");
            if (IsActive(name)) ActiveTakenFromOther(name, r.Machine);
            return new Entry { Number = r.Num, Tag = r.Tag, Hash = HashOf(w), FileId = r.File.Id, KitMark = _mark };
        }

        void DeleteLocal(string name)
        {
            if (IsActive(name)) BeforeActiveDeleted(name);
            KeepOld(name);
            File.Delete(PathFor(name));
            Log.Warn("Profile sync: \"" + name + "\" was deleted on another computer, so here too.");
        }

        static string AskKey(string name, Remote r) { return name + "#" + r.Num + "#" + r.Tag; }

        void AskOnce(string name, Remote r)
        {
            if (SendOnly || !_asked.Add(AskKey(name, r))) return;
            Log.Warn("Profile sync: \"" + name + "\" changed here and on " + r.Machine + " - asking which to keep.");
            Ask(new Conflict { Name = name, OtherMachine = r.Machine, RemoteNumber = r.Num, Active = IsActive(name) });
        }

        // His answer: true = keep this computer's, false = take the other computer's. Acted on at the next Tick.
        //
        // GIVEN BY THE WINDOW, SO IT NEVER WAITS FOR GOOGLE DRIVE (2027-01-01), for the reason at HasUnsent. Put
        // on a list; when a look is going on, that look writes it down as it ends.
        public void Decide(string name, long remoteNumber, bool mine)
        {
            _answers.Enqueue(new KeyValuePair<string, Entry>(name, new Entry { Choice = mine ? "mine" : "theirs", ChoiceFor = remoteNumber }));
            if (!Monitor.TryEnter(_gate, 100)) return;
            try { NoteAnswers(); }
            finally { Monitor.Exit(_gate); }
        }

        readonly ConcurrentQueue<KeyValuePair<string, Entry>> _answers = new ConcurrentQueue<KeyValuePair<string, Entry>>();

        // Only inside the gate, and not while a look is between reading the state and its last SaveState.
        void NoteAnswers()
        {
            if (_answers.IsEmpty) return;
            var state = LoadState();
            while (_answers.TryDequeue(out var a))
            {
                if (!state.Profiles.TryGetValue(a.Key, out var e))
                    state.Profiles[a.Key] = e = new Entry { Number = 0, Tag = "", Hash = "" };
                e.Choice = a.Value.Choice;
                e.ChoiceFor = a.Value.ChoiceFor;
            }
            SaveState(state);
        }

        // Something here not sent yet (no internet needed to know) - for the hidden copy after a close.
        //
        // ASKED BY THE WINDOW AS IT CLOSES, SO IT NEVER WAITS FOR GOOGLE DRIVE (2027-01-01). Tick holds the
        // gate while it talks to Drive, and it also asks the window things: each waited for the other, and
        // HolyLogger had to be stopped by force. A look still going on counts as "not sent yet": the hidden
        // copy then sees for itself, and ends if there is nothing to send.
        public bool HasUnsent()
        {
            if (!Monitor.TryEnter(_gate, 300)) return true;
            try
            {
                var state = LoadState();
                var local = ReadLocal();
                foreach (var kv in local)
                    if (!state.Profiles.TryGetValue(kv.Key, out var e) || e.Deleted || e.Hash != HashOf(kv.Value)) return true;
                foreach (var kv in state.Profiles)
                    if (!kv.Value.Deleted && !local.ContainsKey(kv.Key)) return true;
                return false;
            }
            finally { Monitor.Exit(_gate); }
        }
    }

    // ── JOINED TO THE PROGRAM ──
    public static class ProfileSync
    {
        static ProfileSyncCore _core;
        static int _busy;

        // Set when the active profile was replaced from another computer while HolyLogger runs: the
        // running settings are the old ones, so closing must not offer to save them over the new profile.
        // NO MESSAGE (his decision, 2026-12-24): it comes in quietly, and the next start uses it. A friend
        // read "HolyLogger will use the new one" as being moved to the other computer's profile.
        public static volatile bool ActiveTakenFromOther;

        // The settings as they ran at that moment. What differs from them at closing was changed here since,
        // and is offered to be kept (MainWindow.GuardUnsavedProfile) - never lost without a word.
        public static volatile Dictionary<string, string> RunningWhenTaken;

        static void NoteTaken()
        {
            try { if (RunningWhenTaken == null) RunningWhenTaken = OnUi(() => ProfileManager.CaptureCurrent()); }
            catch (OperationCanceledException) { }   // closing: that question has been asked already
            ActiveTakenFromOther = true;
        }

        static ProfileSyncCore Core(bool sendOnly)
        {
            var c = _core;
            if (c != null && c.SendOnly == sendOnly) { c.Account = GoogleDrive.Email ?? ""; return c; }
            c = new ProfileSyncCore
            {
                LocalDir = ProfileManager.ProfilesFolder,
                StatePath = Path.Combine(Path.GetDirectoryName(ProfileManager.ProfilesFolder), "profile-sync.json"),
                Account = GoogleDrive.Email ?? "",
                Drive = GoogleDrive.ProfilesDrive,
                SendOnly = sendOnly,
                KitCachePath = Path.Combine(Path.GetDirectoryName(ProfileManager.ProfilesFolder), "profile-sync-kit.json"),
            };
            if (!sendOnly)
            {
                c.Stopping = SyncDiary.Stopping;
                c.IsActive = n => string.Equals(OnUi(() => ProfileManager.ActiveProfile), n, StringComparison.OrdinalIgnoreCase);
                c.ActiveHasUnsavedChanges = () => !ActiveTakenFromOther && OnUi(() => ProfileManager.WhatDiffersFromActive().Count > 0);
                c.BeforeActiveDeleted = n => OnUi(() => ProfileManager.StopUsing());
                c.ActiveTakenFromOther = (n, machine) => NoteTaken();
                c.Ask = AskWhichToKeep;
                // the database first, on this thread: the window must not wait for it (2026-12-24)
                c.Kit = l => { var a = Accounts(); return OnUi(() => ProfileManager.SyncKitText(l, a)); };
                c.KitMark = () => { var a = Accounts(); return OnUi(() => ProfileManager.SyncKitMark(a)); };
            }
            return _core = c;
        }

        // Cannot be read = an error, never "no accounts": the look then leaves the extras alone (Tick), and
        // an upload sends the profile without them, as for any other fault in making them (Upload).
        static List<EqslAccount> Accounts() { return DataAccess.GetInstance().GetEqslAccounts(); }

        static string Other(string machine) { return string.IsNullOrWhiteSpace(machine) ? "your other computer" : machine; }

        static T OnUi<T>(Func<T> f)
        {
            var d = Application.Current?.Dispatcher;
            return d == null || d.CheckAccess() ? f() : AskWindow(d, f, SyncDiary.Stopping);
        }

        // Asks the window's thread and waits for the answer - but not when HolyLogger is closing: that thread
        // is busy closing and may never answer.
        internal static T AskWindow<T>(Dispatcher d, Func<T> f, Func<bool> stopping)
        {
            var asked = d.InvokeAsync(f, DispatcherPriority.Send);
            while (!asked.Task.IsCompleted)
            {
                try { asked.Task.Wait(50); } catch (AggregateException) { }   // thrown plainly below
                if (stopping() && asked.Abort()) throw new OperationCanceledException("HolyLogger is closing");
            }
            return asked.Task.GetAwaiter().GetResult();
        }

        static void Post(Action a)
        {
            var d = Application.Current?.Dispatcher;
            d?.BeginInvoke(new Action(() => { try { a(); } catch (Exception swallowed) { Log.Swallow(swallowed); } }));
        }

        static void AskWhichToKeep(ProfileSyncCore.Conflict c)
        {
            var core = _core;
            Post(() =>
            {
                string other = Other(c.OtherMachine);
                int choice = HolyMessageBox.ShowChoice(
                    "The profile \"" + c.Name + "\" was changed on this computer and also on " + other + ".\n\n" +
                    "Which one do you want to keep?",
                    "Profiles", HolyMsgType.Warning, Application.Current?.MainWindow,
                    "Keep this computer's", "Take " + other + "'s", "Ask me later");
                if (choice == 0) return;
                bool mine = choice == 1;
                // the active profile on this computer is what runs now, saved or not
                if (mine && c.Active && string.Equals(ProfileManager.ActiveProfile, c.Name, StringComparison.OrdinalIgnoreCase))
                    ProfileManager.Save(c.Name);
                if (!mine && c.Active) NoteTaken();
                core.Decide(c.Name, c.RemoteNumber, mine);
                Task.Run(() => TickSafe());
            });
        }

        // Once a minute, on the sync timer's thread (SyncDiary.Start). Never two at once, on this
        // computer: the hidden copy after a close may be sending at the same time.
        public static void TickSafe()
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                if (!GoogleDrive.Registered || !GoogleDrive.SignedIn || SyncDiary.Stopping()) return;
                SyncDiary.OneSender(TimeSpan.FromSeconds(30), () => Core(false).Tick(), "Local\\HolyLogger.SendingProfiles");
            }
            catch (Exception ex) { Log.Warn("Profile sync: " + ex.GetBaseException().Message); }
            finally { Volatile.Write(ref _busy, 0); }
        }

        // A profile saved as HolyLogger closes (the "save the changes?" question) would wait for the next
        // start; the hidden copy that finishes the diary sends it too.
        public static bool HasUnsent()
        {
            try { return GoogleDrive.Registered && GoogleDrive.SignedIn && Core(false).HasUnsent(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        public static void SendInHiddenCopy()
        {
            try
            {
                if (!GoogleDrive.Registered || !GoogleDrive.SignedIn) return;
                SyncDiary.OneSender(TimeSpan.FromMinutes(1), () => Core(true).Tick(), "Local\\HolyLogger.SendingProfiles");
            }
            catch (Exception ex) { Log.Warn("Profile sync, after closing: " + ex.GetBaseException().Message); }
        }
    }
}
