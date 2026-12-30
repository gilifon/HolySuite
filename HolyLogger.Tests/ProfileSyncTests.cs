using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace HolyLogger.Tests
{
    // THE PROFILES ON TWO COMPUTERS (2026-12-21), with a Google Drive in memory between them. Each
    // computer has a Profiles folder of the test's own - never his.
    public static class ProfileSyncTests
    {
        sealed class Pc
        {
            public ProfileSyncCore Core;
            public string Dir;
            public readonly List<ProfileSyncCore.Conflict> Asked = new List<ProfileSyncCore.Conflict>();
            public string Active = "";
            public readonly List<string> Taken = new List<string>();

            public Dictionary<string, string> Read(string name)
            {
                string f = Path.Combine(Dir, name + ".json");
                return File.Exists(f) ? JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(f)) : null;
            }

            public void Write(string name, Dictionary<string, string> d)
            {
                File.WriteAllText(Path.Combine(Dir, name + ".json"), JsonConvert.SerializeObject(d, Formatting.Indented));
            }

            public void Set(string name, string key, string value)
            {
                var d = Read(name) ?? new Dictionary<string, string>();
                d[key] = value;
                Write(name, d);
            }

            public void Delete(string name) { File.Delete(Path.Combine(Dir, name + ".json")); }
        }

        static Pc NewPc(string machine, ISyncDrive drive, string root)
        {
            var pc = new Pc { Dir = Path.Combine(root, machine, "Profiles") };
            Directory.CreateDirectory(pc.Dir);
            pc.Core = new ProfileSyncCore
            {
                LocalDir = pc.Dir, StatePath = Path.Combine(root, machine, "profile-sync.json"),
                Machine = machine, Account = "ham@example.com", Drive = drive,
            };
            pc.Core.Ask = c => pc.Asked.Add(c);
            pc.Core.IsActive = n => string.Equals(n, pc.Active, StringComparison.OrdinalIgnoreCase);
            pc.Core.ActiveTakenFromOther = (n, m) => pc.Taken.Add(n);
            pc.Core.BeforeActiveDeleted = n => pc.Active = "";
            return pc;
        }

        static void Two(out Pc a, out Pc b, out SyncPiecesTests.FakeDrive drive)
        {
            string root = Path.Combine(Path.GetTempPath(), "HolyLoggerProfileSync" + Guid.NewGuid().ToString("N"));
            drive = new SyncPiecesTests.FakeDrive();
            a = NewPc("HOME", drive, root);
            b = NewPc("LAPTOP", drive, root);
        }

        static Dictionary<string, string> Profile(string call, string port) =>
            new Dictionary<string, string> { ["MyCall"] = call, ["CwKeyPort"] = port };

        [Test] public static void A_profile_made_on_one_computer_reaches_the_other_without_its_ports()
        {
            Two(out var a, out var b, out var drive);
            a.Write("Contest", Profile("4X0A", "COM7"));
            a.Core.Tick();
            b.Write("Other", Profile("4Z1KD", "COM3"));
            b.Core.Tick();
            a.Core.Tick();

            Check.Equal("4X0A", b.Read("Contest")["MyCall"]);
            Check.Equal(false, b.Read("Contest").ContainsKey("CwKeyPort"), "the home PC's COM port stays at home");
            Check.Equal("COM7", a.Read("Contest")["CwKeyPort"], "and is still there");
            Check.Equal("4Z1KD", a.Read("Other")["MyCall"]);
            Check.Equal("1", a.Read("Contest")[ProfileManager.SyncNumberKey], "the number is a line in the file");
            Check.Equal(0, a.Asked.Count + b.Asked.Count);
        }

        [Test] public static void A_change_goes_over_and_the_other_computer_keeps_its_own_port()
        {
            Two(out var a, out var b, out var drive);
            a.Write("Contest", Profile("4X0A", "COM7"));
            a.Core.Tick(); b.Core.Tick();
            b.Set("Contest", "CwKeyPort", "COM3");   // his laptop's port: not a change of the profile
            b.Core.Tick();
            Check.Equal("1", drive.List().Single().Props["num"], "a port alone is not sent");

            a.Set("Contest", "MyCall", "4X0B");
            a.Core.Tick(); b.Core.Tick();
            Check.Equal("4X0B", b.Read("Contest")["MyCall"]);
            Check.Equal("COM3", b.Read("Contest")["CwKeyPort"], "the laptop keeps its own port");
            Check.Equal("2", drive.List().Single().Props["num"]);

            // and back the other way
            b.Set("Contest", "MyCall", "4X0C");
            b.Core.Tick(); a.Core.Tick();
            Check.Equal("4X0C", a.Read("Contest")["MyCall"]);
            Check.Equal("COM7", a.Read("Contest")["CwKeyPort"]);
            Check.Equal(0, a.Asked.Count + b.Asked.Count);
        }

        [Test] public static void A_setting_the_other_version_does_not_know_comes_back()
        {
            Two(out var a, out var b, out _);
            var p = Profile("4X0A", "COM7"); p["SomeNewSetting"] = "on";
            a.Write("Contest", p);
            a.Core.Tick(); b.Core.Tick();
            b.Set("Contest", "MyCall", "4X0B");   // the older one changes something else, keeping the line
            b.Core.Tick(); a.Core.Tick();
            Check.Equal("on", a.Read("Contest")["SomeNewSetting"]);
            Check.Equal("4X0B", a.Read("Contest")["MyCall"]);
        }

        [Test] public static void Changed_on_both_he_is_asked_and_his_answer_is_kept_on_both()
        {
            Two(out var a, out var b, out _);
            a.Write("Contest", Profile("4X0A", "COM7"));
            a.Core.Tick(); b.Core.Tick();
            a.Set("Contest", "MyCall", "HOME1");
            b.Set("Contest", "MyCall", "LAPTOP1");
            a.Core.Tick();   // the home PC sends first
            b.Core.Tick();   // the laptop finds both changed
            Check.Equal(1, b.Asked.Count);
            Check.Equal("HOME", b.Asked[0].OtherMachine);
            Check.Equal("LAPTOP1", b.Read("Contest")["MyCall"], "nothing changes before he answers");
            b.Core.Tick();
            Check.Equal(1, b.Asked.Count, "asked once, not every minute");

            b.Core.Decide("Contest", b.Asked[0].RemoteNumber, mine: true);
            b.Core.Tick(); a.Core.Tick();
            Check.Equal("LAPTOP1", a.Read("Contest")["MyCall"]);
            Check.Equal("LAPTOP1", b.Read("Contest")["MyCall"]);
            Check.Equal(0, a.Asked.Count);
        }

        [Test] public static void Taking_the_other_one_replaces_this_one_and_keeps_a_copy()
        {
            Two(out var a, out var b, out _);
            a.Write("Contest", Profile("4X0A", "COM7"));
            a.Core.Tick(); b.Core.Tick();
            a.Set("Contest", "MyCall", "HOME1"); b.Set("Contest", "MyCall", "LAPTOP1");
            a.Core.Tick(); b.Core.Tick();
            b.Core.Decide("Contest", b.Asked[0].RemoteNumber, mine: false);
            b.Core.Tick(); a.Core.Tick();
            Check.Equal("HOME1", b.Read("Contest")["MyCall"]);
            Check.Equal("HOME1", a.Read("Contest")["MyCall"]);
            Check.Equal(true, File.Exists(Path.Combine(b.Dir, "Old", "Contest.json")), "the old one is kept");
        }

        // A Drive that shows an old listing: the laptop looked before the home PC's send arrived.
        sealed class LateDrive : ISyncDrive
        {
            public ISyncDrive Real;
            public List<GoogleDrive.DriveFile> Frozen;
            public List<GoogleDrive.DriveFile> List() { return Frozen ?? Real.List(); }
            public string Create(string name, byte[] data, IDictionary<string, string> props) { return Real.Create(name, data, props); }
            public void Replace(string fileId, byte[] data) { Real.Replace(fileId, data); }
            public void SetProps(string fileId, IDictionary<string, string> props) { Real.SetProps(fileId, props); }
            public void ReadTo(string fileId, long offset, string path, bool append) { Real.ReadTo(fileId, offset, path, append); }
            public void Delete(string fileId) { Real.Delete(fileId); }
        }

        [Test] public static void The_same_number_sent_in_the_same_minute_is_not_lost_quietly()
        {
            Two(out var a, out var b, out var drive);
            var late = new LateDrive { Real = drive };
            b.Core.Drive = late;
            a.Write("Contest", Profile("4X0A", "COM7"));
            a.Core.Tick(); b.Core.Tick();
            a.Set("Contest", "MyCall", "HOME1"); b.Set("Contest", "MyCall", "LAPTOP1");

            late.Frozen = drive.List();   // the laptop's look, before the home PC sends
            a.Core.Tick();                // the home PC sends number 2
            b.Core.Tick();                // the laptop sends number 2 too, over it
            late.Frozen = null;
            Check.Equal("2", drive.List().Single().Props["num"]);

            a.Core.Tick();
            Check.Equal(1, a.Asked.Count, "the home PC finds its own version replaced, and asks");
            Check.Equal("HOME1", a.Read("Contest")["MyCall"], "and keeps it until he answers");
        }

        // HolyLogger closed in the middle: the send reached Drive, and this computer never heard that it did.
        sealed class CutDrive : ISyncDrive
        {
            public ISyncDrive Real;
            public bool Cut;
            void End() { if (Cut) throw new IOException("closed in the middle"); }
            public List<GoogleDrive.DriveFile> List() { return Real.List(); }
            public string Create(string name, byte[] data, IDictionary<string, string> props) { string id = Real.Create(name, data, props); End(); return id; }
            public void Replace(string fileId, byte[] data) { Real.Replace(fileId, data); }
            public void SetProps(string fileId, IDictionary<string, string> props) { Real.SetProps(fileId, props); End(); }
            public void ReadTo(string fileId, long offset, string path, bool append) { Real.ReadTo(fileId, offset, path, append); }
            public void Delete(string fileId) { Real.Delete(fileId); }
        }

        // His screenshot, 2026-12-30: "changed on this computer and also on 4Z5SLBASE" - on 4Z5SLBASE itself.
        [Test] public static void His_own_send_cut_short_is_not_taken_for_another_computers()
        {
            Two(out var a, out var b, out var drive);
            var cut = new CutDrive { Real = drive, Cut = true };
            a.Core.Drive = cut;
            a.Write("Contest", Profile("4X0A", "COM7"));
            a.Core.Tick();                          // the very first send, cut short
            a.Set("Contest", "MyCall", "HOME1");    // and changed since
            cut.Cut = false;
            a.Core.Tick();
            Check.Equal(0, a.Asked.Count, "after the first send");
            Check.Equal("2", drive.List().Single().Props["num"]);

            cut.Cut = true;
            a.Set("Contest", "MyCall", "HOME2");
            a.Core.Tick();                          // a later one, cut short
            Check.Equal("3", drive.List().Single().Props["num"], "it reached Drive");
            a.Set("Contest", "MyCall", "HOME3");
            cut.Cut = false;
            a.Core.Tick(); b.Core.Tick();
            Check.Equal(0, a.Asked.Count + b.Asked.Count, "after a later send");
            Check.Equal("HOME3", a.Read("Contest")["MyCall"]);
            Check.Equal("HOME3", b.Read("Contest")["MyCall"], "his newest one is on both");
        }

        // The version before this one left no note of a send it had begun: the same name and the same text is his own.
        [Test] public static void His_own_send_from_an_older_version_is_known_by_its_text()
        {
            Two(out var a, out var b, out var drive);
            a.Write("Contest", Profile("4X0A", "COM7"));
            a.Core.Tick();
            string before = File.ReadAllText(a.Core.StatePath);
            a.Set("Contest", "MyCall", "HOME1");
            a.Core.Tick();
            File.WriteAllText(a.Core.StatePath, before);   // it never wrote down that number 2 was sent
            a.Core.Tick();
            Check.Equal(0, a.Asked.Count);
            Check.Equal("2", drive.List().Single().Props["num"], "and nothing is sent again");
        }

        [Test] public static void A_send_cut_short_does_not_hide_the_other_computers_change()
        {
            Two(out var a, out var b, out var drive);
            var cut = new CutDrive { Real = drive };
            a.Core.Drive = cut;
            a.Write("Contest", Profile("4X0A", "COM7"));
            a.Core.Tick(); b.Core.Tick();
            cut.Cut = true;
            a.Set("Contest", "MyCall", "HOME1");
            a.Core.Tick();                          // reached Drive, cut short here
            b.Core.Tick();                          // the laptop takes it
            b.Set("Contest", "MyCall", "LAPTOP1");
            b.Core.Tick();                          // and changes it
            a.Set("Contest", "MyCall", "HOME2");
            cut.Cut = false;
            a.Core.Tick();
            Check.Equal(1, a.Asked.Count, "changed on both: he is asked");
            Check.Equal("LAPTOP", a.Asked[0].OtherMachine);
            Check.Equal("HOME2", a.Read("Contest")["MyCall"]);
        }

        [Test] public static void A_deleted_profile_is_deleted_on_the_other_computer_and_does_not_come_back()
        {
            Two(out var a, out var b, out var drive);
            a.Write("Old", Profile("4X0A", "COM7"));
            a.Core.Tick(); b.Core.Tick();
            Check.True(b.Read("Old") != null, "it arrived");
            a.Delete("Old");
            a.Core.Tick(); b.Core.Tick(); a.Core.Tick();
            Check.True(b.Read("Old") == null, "deleted there too");
            Check.True(a.Read("Old") == null, "and not sent back");
            Check.Equal("1", drive.List().Single().Props["deleted"]);
            Check.Equal(true, File.Exists(Path.Combine(b.Dir, "Old", "Old.json")), "a copy is kept");
        }

        [Test] public static void The_active_profile_deleted_elsewhere_stops_being_the_active_one_first()
        {
            Two(out var a, out var b, out _);
            a.Write("Main", Profile("4X0A", "COM7"));
            a.Core.Tick(); b.Core.Tick();
            b.Active = "Main";
            a.Delete("Main");
            a.Core.Tick(); b.Core.Tick();
            Check.Equal("", b.Active);
        }

        [Test] public static void A_change_beats_a_delete()
        {
            Two(out var a, out var b, out _);
            a.Write("Contest", Profile("4X0A", "COM7"));
            a.Core.Tick(); b.Core.Tick();
            a.Delete("Contest");
            b.Set("Contest", "MyCall", "LAPTOP1");
            b.Core.Tick(); a.Core.Tick();
            Check.Equal("LAPTOP1", a.Read("Contest")["MyCall"], "the changed one comes back");
        }

        [Test] public static void The_same_profile_on_both_at_sign_in_asks_nothing()
        {
            Two(out var a, out var b, out _);
            a.Write("Contest", Profile("4X0A", "COM7"));
            b.Write("Contest", Profile("4X0A", "COM3"));
            a.Core.Tick(); b.Core.Tick(); a.Core.Tick();
            Check.Equal(0, a.Asked.Count + b.Asked.Count);
            Check.Equal("COM3", b.Read("Contest")["CwKeyPort"]);
        }

        [Test] public static void Different_profiles_of_one_name_at_sign_in_he_is_asked()
        {
            Two(out var a, out var b, out _);
            a.Write("Contest", Profile("4X0A", "COM7"));
            b.Write("Contest", Profile("4Z1KD", "COM3"));
            a.Core.Tick(); b.Core.Tick();
            Check.Equal(1, b.Asked.Count);
        }

        [Test] public static void The_active_profile_taken_from_the_other_computer_is_told()
        {
            Two(out var a, out var b, out _);
            a.Write("Main", Profile("4X0A", "COM7"));
            a.Core.Tick(); b.Core.Tick();
            b.Active = "Main";
            a.Set("Main", "MyCall", "4X0B");
            a.Core.Tick(); b.Core.Tick();
            Check.Equal(1, b.Taken.Count);
            Check.Equal("4X0B", b.Read("Main")["MyCall"]);
        }

        // The new profile came in quietly: at closing, only what was changed here since then is his.
        [Test] public static void Only_what_was_changed_here_after_it_came_is_offered_at_closing()
        {
            Func<string, string, string, string, Dictionary<string, string>> P = (color, sound, call, wpm) => new Dictionary<string, string>
                { ["Color"] = color, ["Sound"] = sound, ["Call"] = call, ["Wpm"] = wpm };
            var ranThen = P("blue", "on", "4X0A", "20");
            var file = P("green", "on", "4X0B", "25");           // color, call and speed changed over there
            Check.Equal("", string.Join(",", ProfileManager.ChangedHereSince(ranThen, P("blue", "on", "4X0A", "20"), file)), "nothing touched here: no question");
            Check.Equal("Sound", string.Join(",", ProfileManager.ChangedHereSince(ranThen, P("blue", "off", "4X0A", "20"), file)), "only his own change");
            Check.Equal("", string.Join(",", ProfileManager.ChangedHereSince(ranThen, P("blue", "on", "4X0A", "25"), file)), "the same change on both");
        }

        // Another profile changed on the laptop never touches which one is in use here (a friend's report, 2026-12-24).
        [Test] public static void A_different_profile_changed_elsewhere_says_nothing_and_switches_nothing()
        {
            Two(out var a, out var b, out _);
            a.Write("Home", Profile("4X0A", "COM7"));
            a.Core.Tick(); b.Core.Tick();
            a.Active = "Home";
            b.Write("Field", Profile("4X0A/P", "COM3"));
            b.Active = "Field";
            b.Core.Tick(); b.Set("Field", "MyCall", "4X0A/M"); b.Core.Tick();
            a.Core.Tick();
            Check.Equal("4X0A/M", a.Read("Field")["MyCall"], "the laptop's profile is here too");
            Check.Equal("Home", a.Active);
            Check.Equal("4X0A", a.Read("Home")["MyCall"]);
            Check.Equal(0, a.Taken.Count + a.Asked.Count, "nothing told, nothing asked");
        }

        [Test] public static void The_active_profile_with_unsaved_changes_is_asked_about()
        {
            Two(out var a, out var b, out _);
            a.Write("Main", Profile("4X0A", "COM7"));
            a.Core.Tick(); b.Core.Tick();
            b.Active = "Main";
            b.Core.ActiveHasUnsavedChanges = () => true;
            a.Set("Main", "MyCall", "4X0B");
            a.Core.Tick(); b.Core.Tick();
            Check.Equal(1, b.Asked.Count);
            Check.Equal("4X0A", b.Read("Main")["MyCall"], "not replaced before he answers");
        }

        [Test] public static void What_is_not_sent_yet_is_known_without_the_internet_and_the_hidden_copy_only_sends()
        {
            Two(out var a, out var b, out var drive);
            a.Write("Contest", Profile("4X0A", "COM7"));
            Check.Equal(true, a.Core.HasUnsent());
            a.Core.Tick();
            Check.Equal(false, a.Core.HasUnsent());
            a.Set("Contest", "CwKeyPort", "COM9");
            Check.Equal(false, a.Core.HasUnsent(), "a port alone is not a change");

            b.Core.SendOnly = true;
            b.Core.Tick();
            Check.True(b.Read("Contest") == null, "the hidden copy takes nothing");
            b.Write("Mine", Profile("4Z1KD", "COM3"));
            b.Core.Tick();
            Check.Equal(2, drive.List().Count, "but it sends");
        }

        [Test] public static void Another_Google_account_starts_from_nothing()
        {
            Two(out var a, out _, out var drive);
            a.Write("Contest", Profile("4X0A", "COM7"));
            a.Core.Tick();
            a.Core.Account = "other@example.com";
            Check.Equal(true, a.Core.HasUnsent());
        }

        [Test] public static void The_extras_go_with_the_profile_and_wait_as_a_move_kit()
        {
            Two(out var a, out var b, out var drive);
            string mark = "m1";
            a.Core.Kit = l => "{\"Settings\":{\"CwKeyerWpm\":\"25\"}}";
            a.Core.KitMark = () => mark;
            b.Core.KitMark = () => "laptop";
            a.Write("Main", Profile("4X0A", "COM7"));
            a.Core.Tick(); b.Core.Tick();
            Check.Equal(true, b.Read("Main")[ProfileManager.MoveKitKey].Contains("25"), "kept for the next start");
            Check.Equal(false, a.Read("Main").ContainsKey(ProfileManager.SyncKitKey), "never in the file here");
            b.Core.Tick();
            Check.Equal("1", drive.List().Single().Props["num"], "taking it is not a change");

            // an eQSL account added at home: the profile in use goes again, with the new extras
            a.Active = "Main";
            mark = "m2";
            a.Core.Tick(); b.Core.Tick();
            Check.Equal("2", drive.List().Single().Props["num"]);
            a.Core.Tick();
            Check.Equal("2", drive.List().Single().Props["num"], "once");
            Check.Equal(0, a.Asked.Count + b.Asked.Count);
        }

        [Test] public static void Every_profile_goes_once_more_when_this_version_first_runs()
        {
            Two(out var a, out _, out var drive);
            a.Write("One", Profile("4X0A", "COM7"));
            a.Write("Two", Profile("4X0B", "COM7"));
            a.Core.Tick();   // an older look, with no extras
            a.Core.Kit = l => "{}";
            a.Core.KitMark = () => "m";
            a.Core.Tick();
            Check.Equal(true, drive.List().All(f => f.Props["num"] == "2"), "both sent again");
        }

        [Test] public static void The_recordings_keep_their_places_on_each_computer()
        {
            Two(out var a, out var b, out _);
            var p = Profile("4X0A", "COM7");
            p[ProfileParts.AudioKey] = "{\"UsePc\":true,\"MessageFiles\":[\"C:\\\\home\\\\cq.wav\"]}";
            a.Write("Main", p);
            a.Core.Tick(); b.Core.Tick();
            var q = b.Read("Main");
            q[ProfileParts.AudioKey] = "{\"UsePc\":true,\"MessageFiles\":[\"D:\\\\laptop\\\\cq.wav\"]}";
            b.Write("Main", q);
            b.Core.Tick();
            Check.Equal(false, b.Core.HasUnsent(), "another place is not a change");

            a.Set("Main", ProfileParts.AudioKey, "{\"UsePc\":false,\"MessageFiles\":[\"C:\\\\home\\\\cq.wav\"]}");
            a.Core.Tick(); b.Core.Tick();
            string got = b.Read("Main")[ProfileParts.AudioKey];
            Check.Equal(true, got.Contains("laptop") && got.Contains("false"), got);
        }
    }
}
