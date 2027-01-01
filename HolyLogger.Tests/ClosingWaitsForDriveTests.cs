using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Newtonsoft.Json;

namespace HolyLogger.Tests
{
    // CLOSING NEVER WAITS FOR GOOGLE DRIVE (2027-01-01). 2026-12-31 22:55: the window waited for the profiles' look, the
    // look waited for the window, and HolyLogger had to be stopped by force.
    public static class ClosingWaitsForDriveTests
    {
        // Google Drive on a slow line: a call named in Hold waits until Go.
        sealed class SlowDrive : ISyncDrive
        {
            public readonly ISyncDrive Real;
            public volatile string Hold = "";
            public volatile bool Fail;
            public readonly ManualResetEventSlim Waiting = new ManualResetEventSlim(), Go = new ManualResetEventSlim();
            public SlowDrive(ISyncDrive real) { Real = real; }
            void Pass(string what) { if (Hold == what) { Waiting.Set(); Go.Wait(30000); if (Fail) throw new IOException("no internet"); } }
            public List<GoogleDrive.DriveFile> List() { Pass("list"); return Real.List(); }
            public string Create(string n, byte[] d, IDictionary<string, string> p) { return Real.Create(n, d, p); }
            public void Replace(string id, byte[] d) { Real.Replace(id, d); }
            public void SetProps(string id, IDictionary<string, string> p) { Real.SetProps(id, p); }
            public void ReadTo(string id, long o, string path, bool a) { Real.ReadTo(id, o, path, a); Pass("read"); }
            public void Delete(string id) { Real.Delete(id); }
        }

        static ProfileSyncCore Pc(string machine, ISyncDrive drive, string root)
        {
            string dir = Path.Combine(root, machine, "Profiles");
            Directory.CreateDirectory(dir);
            return new ProfileSyncCore { LocalDir = dir, StatePath = Path.Combine(root, machine, "profile-sync.json"), Machine = machine, Account = "ham@example.com", Drive = drive };
        }
        static string Root() { return Path.Combine(Path.GetTempPath(), "HolyLoggerClosing" + Guid.NewGuid().ToString("N")); }
        static string FileOf(ProfileSyncCore pc) { return Path.Combine(pc.LocalDir, "P.json"); }
        static void Set(ProfileSyncCore pc, string call) { File.WriteAllText(FileOf(pc), JsonConvert.SerializeObject(new Dictionary<string, string> { ["MyCall"] = call })); }
        static string Call(ProfileSyncCore pc) { return JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(FileOf(pc)))["MyCall"]; }

        static Dispatcher Window()
        {
            Dispatcher d = null;
            var up = new ManualResetEventSlim();
            var t = new Thread(() => { d = Dispatcher.CurrentDispatcher; up.Set(); Dispatcher.Run(); }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA); t.Start(); up.Wait();
            return d;
        }

        [Test] public static void The_window_closes_while_Google_Drive_does_not_answer()
        {
            var drive = new SlowDrive(new SyncPiecesTests.FakeDrive());
            ProfileSyncCore pc = Pc("HOME", drive, Root());
            Set(pc, "4X0A"); pc.Tick();
            Check.Equal(false, pc.HasUnsent(), "nothing to send, when nobody is busy");

            drive.Hold = "list";
            Task look = Task.Run(() => pc.Tick());
            Check.True(drive.Waiting.Wait(5000), "the look is waiting for Drive");
            var clock = Stopwatch.StartNew();
            Task<bool> close = Task.Run(() => pc.HasUnsent());
            bool inTime = close.Wait(3000);
            drive.Go.Set(); look.Wait(5000);
            Check.True(inTime, "the close did not wait for Drive");
            Check.Equal(true, close.Result, "busy counts as not sent: the hidden copy looks for itself");
            Check.Equal(false, pc.HasUnsent(), "and afterwards it is exact again");
            Console.WriteLine("      closing waited " + clock.ElapsedMilliseconds + " ms at most");
        }

        // What really happened: the window stands in the close, and the look asks the window something.
        [Test] public static void The_look_and_the_closing_window_do_not_wait_for_each_other()
        {
            var mem = new SyncPiecesTests.FakeDrive();
            string root = Root();
            var drive = new SlowDrive(mem);
            ProfileSyncCore pc = Pc("HOME", drive, root), other = Pc("LAPTOP", mem, root);
            Set(pc, "4X0A"); pc.Tick(); other.Tick(); Set(other, "4X0B"); other.Tick();

            bool stopping = false;
            Dispatcher window = Window();
            pc.Stopping = () => Volatile.Read(ref stopping);
            pc.IsActive = n => ProfileSync.AskWindow(window, () => true, pc.Stopping);
            drive.Hold = "list";
            Task look = Task.Run(() => pc.Tick());
            Check.True(drive.Waiting.Wait(5000), "the look runs");

            bool closed = false, lookEnded = false;
            var done = new ManualResetEventSlim();
            window.BeginInvoke(new Action(() =>
            {
                drive.Go.Set(); Thread.Sleep(100);        // Drive answers now: the look goes on to ask this very thread
                Volatile.Write(ref stopping, true);
                pc.HasUnsent(); closed = true;
                lookEnded = look.Wait(3000);              // still inside the close
                done.Set();
            }));
            done.Wait(8000);
            Check.True(closed, "the window got through its close");
            Check.True(lookEnded, "and the look gave up by itself");
            Check.Equal("4X0A", Call(pc), "nothing half-taken");

            window.BeginInvokeShutdown(DispatcherPriority.Send);
            int asked = 0;
            ProfileSyncCore next = Pc("HOME", mem, root); next.Ask = c => asked++;
            next.Tick();
            Check.Equal("4X0B|0", Call(next) + "|" + asked, "the next start takes it, with no question");
        }

        [Test] public static void Closed_in_the_middle_of_taking_a_profile()
        {
            foreach (bool answered in new[] { false, true })      // true: he had just said "take the other computer's"
            {
                var mem = new SyncPiecesTests.FakeDrive();
                string root = Root();
                var drive = new SlowDrive(mem);
                ProfileSyncCore pc = Pc("HOME", drive, root), other = Pc("LAPTOP", mem, root);
                Set(pc, "4X0A"); pc.Tick(); other.Tick(); Set(other, "4X0B"); other.Tick();
                if (answered)
                {
                    long number = 0;
                    Set(pc, "4X0C"); pc.Ask = c => number = c.RemoteNumber; pc.Tick();
                    Check.True(number > 0, "he is asked");
                    pc.Decide("P", number, false);
                }
                string before = Call(pc);
                bool stopping = false; pc.Stopping = () => Volatile.Read(ref stopping);
                drive.Hold = "read";
                Task look = Task.Run(() => pc.Tick());
                Check.True(drive.Waiting.Wait(5000), "it is coming down");
                Volatile.Write(ref stopping, true); drive.Go.Set();
                Check.True(look.Wait(5000), "the look ended");
                Check.Equal(before, Call(pc), "the profile here is as it was");

                int asked = 0;
                ProfileSyncCore next = Pc("HOME", mem, root); next.Ask = c => asked++;
                next.Tick();
                Check.Equal("4X0B|0", Call(next) + "|" + asked, "the next start takes it, and does not ask (again)");
            }
        }

        // "Which one do you want to keep?" is answered on the window's thread, with the look still going on.
        [Test] public static void An_answer_does_not_wait_for_the_look_and_is_kept()
        {
            foreach (bool offline in new[] { false, true })       // true: that look then ends in an error
            foreach (bool mine in new[] { false, true })
            {
                var mem = new SyncPiecesTests.FakeDrive();
                string root = Root();
                var drive = new SlowDrive(mem);
                ProfileSyncCore pc = Pc("HOME", drive, root), other = Pc("LAPTOP", mem, root);
                Set(pc, "4X0A"); pc.Tick(); other.Tick(); Set(other, "4X0B"); other.Tick(); Set(pc, "4X0C");
                long number = 0; int asked = 0;
                pc.Ask = c => { number = c.RemoteNumber; asked++; };
                pc.Tick();
                Check.Equal(1, asked, "he is asked");

                Dispatcher window = Window();
                pc.IsActive = n => ProfileSync.AskWindow(window, () => true, () => false);
                drive.Hold = "list"; drive.Fail = offline;
                Task look = Task.Run(() => { try { pc.Tick(); } catch (IOException) { } });
                Check.True(drive.Waiting.Wait(5000), "the look runs");
                var answered = new ManualResetEventSlim();
                window.BeginInvoke(new Action(() => { pc.Decide("P", number, mine); answered.Set(); }));
                bool inTime = answered.Wait(3000);
                drive.Go.Set();
                bool ended = look.Wait(5000);
                Check.True(inTime && ended, "the window went on at once: " + inTime + ", the look ended: " + ended);

                drive.Hold = ""; drive.Fail = false;
                pc.Tick(); other.Tick();
                string want = mine ? "4X0C" : "4X0B";
                Check.Equal(want + "|" + want + "|1", Call(pc) + "|" + Call(other) + "|" + asked, "his answer was done, and he is not asked again");
                window.BeginInvokeShutdown(DispatcherPriority.Send);
            }
        }

        // The extras come from the window. Closing in the middle must not send the profile without them.
        [Test] public static void A_changed_profile_goes_up_whole_after_the_close()
        {
            var mem = new SyncPiecesTests.FakeDrive();
            string root = Root();
            ProfileSyncCore pc = Pc("HOME", mem, root);
            Set(pc, "4X0A"); pc.Tick(); Set(pc, "4X0B");
            bool stopping = false; pc.Stopping = () => stopping;
            pc.Kit = l => { stopping = true; throw new OperationCanceledException(); };
            int sent = mem.Writes.Count;
            pc.Tick();
            Check.Equal(sent, mem.Writes.Count, "nothing went up without its extras");
            Check.Equal(true, pc.HasUnsent(), "the hidden copy is told");

            ProfileSyncCore hidden = Pc("HOME", mem, root); hidden.SendOnly = true; hidden.Tick();
            ProfileSyncCore other = Pc("LAPTOP", mem, root); other.Tick();
            Check.Equal("4X0B", Call(other), "and it reached the other computer");
        }

        [Test] public static void Asking_the_window_still_gives_its_answer_and_its_error()
        {
            Dispatcher window = Window();
            Check.Equal(7, ProfileSync.AskWindow(window, () => { Thread.Sleep(200); return 7; }, () => false));
            string error = "";
            try { ProfileSync.AskWindow<int>(window, () => { throw new InvalidOperationException("no"); }, () => false); }
            catch (InvalidOperationException ex) { error = ex.Message; }
            Check.Equal("no", error);
            window.BeginInvokeShutdown(DispatcherPriority.Send);
        }
    }
}
