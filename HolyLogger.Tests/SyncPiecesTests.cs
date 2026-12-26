using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using static HolyLogger.Tests.SyncSimulationTests;

namespace HolyLogger.Tests
{
    // THE DIARY IN PIECES, SIMULATED (2026-12-08).
    //
    // Same computers as SyncSimulationTests, but now with a Google Drive folder between them (in
    // memory). A computer of THIS version sends with the program's own DiaryPieces.Send and reads with
    // DiaryPieces.Sources + SyncDiary.ReadSource, exactly as SyncDiary.FlushSafe and Pull do. An OLDER
    // computer sends its diary whole and reads only whole diaries, as 10.0.6 does. Whatever the mix,
    // all must end with the same logs and QSOs.
    public static class SyncPiecesTests
    {
        public sealed class FakeDrive : ISyncDrive
        {
            sealed class F { public string Id, Name; public byte[] Data = new byte[0]; public Dictionary<string, string> Props = new Dictionary<string, string>(); }
            readonly Dictionary<string, F> _files = new Dictionary<string, F>();
            int _next;
            public long BytesUp;
            public readonly List<string> Writes = new List<string>();   // names sent, in order

            // BAD INTERNET: a call fails now and then - half of them after Drive already did it (the answer
            // was lost on the way back) - and a file just made is sometimes not listed yet.
            public Random Chaos;
            public double FailChance, HideChance;
            public int Failures;
            readonly HashSet<string> _fresh = new HashSet<string>();

            // A SLOW LINE: so many bytes come down, then it is cut (what came stays in the file). 0 = no cut.
            public long CutAfter;
            long _leftBeforeCut;
            public void NewMinute() { _leftBeforeCut = CutAfter; }

            T Maybe<T>(Func<T> act)
            {
                if (Chaos == null) return act();
                double r = Chaos.NextDouble();
                if (r < FailChance / 2) { Failures++; throw new IOException("the line dropped before Drive did it"); }
                T result = act();
                if (r < FailChance) { Failures++; throw new IOException("the line dropped after Drive did it"); }
                return result;
            }

            public List<GoogleDrive.DriveFile> List()
            {
                var hidden = new HashSet<string>(_fresh.Where(id => Chaos != null && Chaos.NextDouble() < HideChance));
                _fresh.RemoveWhere(id => !hidden.Contains(id));
                return _files.Values.Where(f => !hidden.Contains(f.Id)).Select(f => new GoogleDrive.DriveFile
                {
                    Id = f.Id, Name = f.Name, Size = f.Data.Length,
                    Gen = f.Props.TryGetValue("gen", out string g) ? g : null,
                    Machine = f.Props.TryGetValue("machine", out string m) ? m : null,
                    ReadsPieces = f.Props.TryGetValue("pieces", out string p) && p == "1",
                    Props = new Dictionary<string, string>(f.Props),
                }).ToList();
            }

            public string Create(string name, byte[] data, IDictionary<string, string> props)
            {
                return Maybe(() =>
                {
                    var f = new F { Id = "f" + (++_next), Name = name, Data = (byte[])data.Clone() };
                    if (props != null) foreach (var kv in props) f.Props[kv.Key] = kv.Value;
                    _files[f.Id] = f;
                    _fresh.Add(f.Id);
                    BytesUp += data.Length;
                    Writes.Add(name);
                    return f.Id;
                });
            }

            F Get(string fileId)
            {
                if (!_files.TryGetValue(fileId, out F f)) throw new IOException("Google Drive answered 404: no such file");
                return f;
            }

            public void Replace(string fileId, byte[] data) { Maybe(() => { var f = Get(fileId); f.Data = (byte[])data.Clone(); BytesUp += data.Length; Writes.Add(f.Name); return 0; }); }
            public void SetProps(string fileId, IDictionary<string, string> props) { Maybe(() => { foreach (var kv in props) Get(fileId).Props[kv.Key] = kv.Value; return 0; }); }
            public void Delete(string fileId) { Maybe(() => _files.Remove(fileId)); }

            public void ReadTo(string fileId, long offset, string path, bool append)
            {
                Maybe(() =>
                {
                    byte[] d = Get(fileId).Data;
                    int from = (int)Math.Min(offset, d.Length);
                    int count = d.Length - from;
                    bool cut = CutAfter > 0 && count > _leftBeforeCut;
                    if (cut) count = (int)_leftBeforeCut;
                    using (var fs = new FileStream(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write))
                        fs.Write(d, from, count);
                    _leftBeforeCut -= count;
                    if (cut) throw new OperationCanceledException("The operation was canceled.");
                    return 0;
                });
            }

            // the same piece name more than once
            public int Duplicates() { return _files.Values.GroupBy(f => f.Name).Count(g => g.Count() > 1); }

            // What GoogleDrive.UploadDiary does: the whole diary into <id>.diary, its mark with it;
            // nothing when it has not changed since the last time.
            readonly Dictionary<string, string> _lastWhole = new Dictionary<string, string>();
            public bool SendWhole(Pc pc)
            {
                if (!System.IO.File.Exists(pc.Diary)) return false;
                byte[] all = System.IO.File.ReadAllBytes(pc.Diary);
                string gen = pc.Dal.GetDbState("sync_diary_gen") ?? "";
                string sig = all.Length + "|" + gen;
                if (_lastWhole.TryGetValue(pc.Id, out string was) && was == sig) return false;
                var f = _files.Values.FirstOrDefault(x => x.Name == pc.File);
                if (f == null) Create(pc.File, all, new Dictionary<string, string> { ["machine"] = pc.Name });
                else Replace(f.Id, all);
                f = _files.Values.First(x => x.Name == pc.File);
                if (gen.Length > 0) f.Props["gen"] = gen;
                _lastWhole[pc.Id] = sig;
                return true;
            }

            public bool HasWholeFresh(Pc pc)
            {
                var f = _files.Values.FirstOrDefault(x => x.Name == pc.File);
                return f != null && System.IO.File.Exists(pc.Diary) && f.Data.Length == new FileInfo(pc.Diary).Length;
            }

            public int Pieces(Pc pc) { return _files.Values.Count(f => f.Name.StartsWith(pc.Id + ".") && f.Name.EndsWith(".diarypart")); }
        }

        // Which computers run an older HolyLogger (whole diaries only).
        static readonly HashSet<Pc> Older = new HashSet<Pc>();

        static string Part(Pc pc) { return Path.Combine(Path.GetTempPath(), "HolySyncSim-" + pc.Id + ".part"); }

        // A minute's sending, as FlushSafe does it.
        public static void Upload(FakeDrive drive, Pc pc)
        {
            Write(pc);
            if (Older.Contains(pc)) { drive.SendWhole(pc); return; }
            DiaryPieces.Send(drive, drive.List(), pc.Diary, pc.Id, pc.Dal.GetDbState("sync_diary_gen") ?? "", () => drive.SendWhole(pc));
        }

        // A minute's reading, as Pull does it (an older computer sees only whole diaries).
        public static void Download(FakeDrive drive, Pc me)
        {
            var files = drive.List();
            List<DiaryPieces.Source> sources;
            if (Older.Contains(me))
                sources = files.Where(f => f.Name.EndsWith(".diary") && f.Name != me.File).Select(f =>
                {
                    var s = new DiaryPieces.Source { Computer = f.Name.Substring(0, f.Name.Length - 6), Gen = f.Gen ?? "", Size = f.Size };
                    s.Parts.Add(new KeyValuePair<string, long>(f.Id, 0));
                    return s;
                }).ToList();
            else
                sources = DiaryPieces.Sources(files, me.Id);
            foreach (var src in sources)
                SyncDiary.ReadSource(me.Dal, drive, src, me.File, Part(me), (batch, who, theyWin) =>
                {
                    Write(me);   // own changes first, as Pull does under Gate
                    return me.Dal.ApplySyncLines(batch, who, theyWin);
                });
        }

        static void Settle(FakeDrive drive, params Pc[] pcs)
        {
            for (int round = 0; round < 6; round++)
            {
                foreach (Pc p in pcs) Upload(drive, p);
                foreach (Pc p in pcs) Download(drive, p);
            }
        }

        static void Same(params Pc[] pcs)
        {
            for (int i = 1; i < pcs.Length; i++)
                Check.Equal(0, Differences(pcs[0], pcs[i]), pcs[0].Name + " and " + pcs[i].Name + " the same");
        }

        // In the bad-internet test a dropped line is what FlushSafe/PullSafe catch and try again next
        // minute. Anything else - a fault in the code - still fails the test.
        static bool _tolerant;
        static void Tolerant(Action act)
        {
            try { act(); }
            catch (IOException) when (_tolerant) { }
        }

        // NEVER THE SAME QSO TWICE ON ONE COMPUTER (2026-12-26). The same callsign could be drawn again with the same
        // band, mode and minute: a real double. The computer that made it keeps both and the others keep one, by the
        // duplicate rule, so the test failed now and then with no fault in the sync. The number at the end keeps them apart.
        static int _qsoNumber;
        static string Unique(string call) { return call + "N" + (++_qsoNumber); }

        static void RandomWork(Random rnd, FakeDrive drive, Pc[] pcs, int steps, ref int extra)
        {
            for (int step = 0; step < steps; step++)
            {
                Pc p = pcs[rnd.Next(pcs.Length)];
                int op = rnd.Next(100);
                List<long> qsos = Ids(p, "SELECT Id FROM qso");
                List<long> logs = Ids(p, "SELECT Id FROM logs WHERE Id <> " + p.Main);
                if (op < 25)
                    Add(p, rnd.Next(3) == 0 && logs.Count > 0 ? logs[rnd.Next(logs.Count)] : p.Main,
                        Enumerable.Range(0, 1 + rnd.Next(5)).Select(i => Q(Unique("R" + rnd.Next(100000)))));
                else if (op < 42 && qsos.Count > 0)
                    Exec(p, "UPDATE qso SET comment = @0 WHERE Id = @1", "c" + rnd.Next(1000), qsos[rnd.Next(qsos.Count)]);
                else if (op < 48 && qsos.Count > 0)
                    p.Dal.Delete((int)qsos[rnd.Next(qsos.Count)]);
                else if (op < 52)
                {
                    long l = p.Dal.CreateLog("Copy" + (++extra), "");
                    Add(p, l, Enumerable.Range(0, 20 + rnd.Next(40)).Select(i => Q(Unique("K" + rnd.Next(100000)))));
                }
                else if (op < 55 && logs.Count > 0)
                    p.Dal.DeleteLog(logs[rnd.Next(logs.Count)]);
                else if (op < 61)
                {
                    List<long> main = Ids(p, "SELECT Id FROM qso WHERE log_id = " + p.Main);
                    FullEqslCheck(p, ConfirmationsFor(p, main.Where(x => rnd.Next(3) > 0), "202612" + (10 + rnd.Next(3))));
                }
                else if (op < 63) Trim(p);
                else if (op < 82) Tolerant(() => Upload(drive, p));
                else Tolerant(() => Download(drive, p));
                Thread.Sleep(3);
            }
        }

        // ── the cases ──────────────────────────────────────────────────────────────────────────────

        // Two computers of this version: only pieces go up, never the whole diary again.
        [Test] public static void Pieces_two_new_computers_send_pieces_only_and_end_the_same()
        {
            foreach (long size in new long[] { 1024L * 1024, 1000 }) TwoNew(size);
            DiaryPieces.PieceBytes = 1024L * 1024;
        }

        static void TwoNew(long size)
        {
            DiaryPieces.PieceBytes = size;
            Older.Clear();
            var drive = new FakeDrive();
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            Settle(drive, a, b);   // both seen in the folder, both marked
            Add(a, a.Main, Enumerable.Range(0, 3000).Select(i => Q("PA" + i, "a comment to make the lines longer, as real QSOs are")));
            Upload(drive, a);
            long afterBig = drive.BytesUp;
            // then one QSO at a time, sent each time
            for (int i = 0; i < 50; i++) { Add(a, a.Main, new[] { Q("ONE" + i) }); Upload(drive, a); }
            long perQso = (drive.BytesUp - afterBig) / 50;
            Settle(drive, a, b);
            long diary = new FileInfo(a.Diary).Length;
            Console.WriteLine("      pieces of " + size + ": A's diary " + diary / 1024 + " KB in " + drive.Pieces(a) + " pieces; sent per QSO: " + perQso / 1024
                              + " KB (whole would be " + diary / 1024 + " KB); A's whole .diary up to date on Drive: " + drive.HasWholeFresh(a));
            Same(a, b);
            if (diary > 20 * DiaryPieces.PieceBytes) Check.True(perQso * 20 < diary, "a QSO sends a small part of the diary, not all of it");
            Check.True(perQso <= 2 * DiaryPieces.PieceBytes + 4096, "a QSO sends only the piece(s) its line is in");
            Check.False(drive.HasWholeFresh(a), "nobody needs the whole diary, so it is not sent");
        }

        // An older computer in the folder still gets the whole diary; once it updates, the whole stops.
        [Test] public static void Pieces_an_older_computer_keeps_getting_the_whole_diary_until_it_updates()
        {
            DiaryPieces.PieceBytes = 509;   // many pieces, cut inside lines
            Older.Clear();
            var drive = new FakeDrive();
            Pc a = NewPc("A", 1), b = NewPc("B", 2), c = NewPc("C", 3);
            Older.Add(b);
            var rnd = new Random(7);
            int extra = 0;
            RandomWork(rnd, drive, new[] { a, b, c }, 200, ref extra);
            Settle(drive, a, b, c);
            Console.WriteLine("      with B older: A's whole diary up to date on Drive: " + drive.HasWholeFresh(a) + ", A's pieces " + drive.Pieces(a));
            Same(a, b, c);
            Check.True(drive.HasWholeFresh(a), "B is older: A still sends the whole diary");

            Older.Remove(b);   // B is updated
            RandomWork(rnd, drive, new[] { a, b, c }, 200, ref extra);
            Settle(drive, a, b, c);
            Add(a, a.Main, new[] { Q("AFTER1") });
            Settle(drive, a, b, c);
            Console.WriteLine("      after B updated: A's whole diary up to date on Drive: " + drive.HasWholeFresh(a));
            Same(a, b, c);
            Check.False(drive.HasWholeFresh(a), "nobody older is left: the whole diary is no longer sent");
        }

        // The small pieces go up BEFORE the big whole file, so that a close with little time still sends them.
        [Test] public static void Pieces_go_up_before_the_whole_diary()
        {
            DiaryPieces.PieceBytes = 509;
            Older.Clear();
            var drive = new FakeDrive();
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            Older.Add(b);
            Settle(drive, a, b);
            Add(a, a.Main, Enumerable.Range(0, 30).Select(i => Q("ORD" + i)));
            drive.Writes.Clear();
            Upload(drive, a);
            int lastPiece = drive.Writes.FindLastIndex(n => n.EndsWith(".diarypart"));
            int whole = drive.Writes.IndexOf(a.File);
            Console.WriteLine("      " + drive.Writes.Count + " files sent; last piece at " + lastPiece + ", whole diary at " + whole);
            Check.True(lastPiece >= 0 && whole > lastPiece, "the pieces first, the whole diary last");
            DiaryPieces.PieceBytes = 1024L * 1024;
        }

        // HolyLogger and the hidden copy that finishes after a close never send at the same time; one that
        // was ended in the middle (it never gave its turn back) does not block the next.
        [Test] public static void One_sender_at_a_time_and_a_killed_one_does_not_block()
        {
            string name = "Local\\HolyLoggerTest." + Guid.NewGuid().ToString("N");
            using (var inside = new ManualResetEvent(false))
            using (var go = new ManualResetEvent(false))
            using (var keep = new Mutex(false, name))   // keeps the name alive after the killed thread
            {
                var first = new Thread(() => SyncDiary.OneSender(TimeSpan.Zero, () => { inside.Set(); go.WaitOne(); }, name));
                first.Start();
                inside.WaitOne();
                bool ran = false;
                Check.False(SyncDiary.OneSender(TimeSpan.FromMilliseconds(100), () => ran = true, name), "refused while the other sends");
                Check.False(ran, "and did not send");
                go.Set();
                first.Join();
                Check.True(SyncDiary.OneSender(TimeSpan.Zero, () => ran = true, name) && ran, "free again when the other is done");

                var killed = new Thread(() => keep.WaitOne());   // takes the turn and ends without giving it back
                killed.Start();
                killed.Join();
                ran = false;
                Check.True(SyncDiary.OneSender(TimeSpan.FromSeconds(2), () => ran = true, name) && ran, "a killed sender does not block");
            }
        }

        // An older computer that turns up AFTER the whole diary had stopped going up gets it again, whole
        // and up to date, and ends the same as the others.
        [Test] public static void Pieces_an_older_computer_that_turns_up_later_is_served_again()
        {
            DiaryPieces.PieceBytes = 509;   // many pieces, cut inside lines
            Older.Clear();
            var drive = new FakeDrive();
            Pc a = NewPc("A", 1), c = NewPc("C", 3);
            var rnd = new Random(11);
            int extra = 0;
            RandomWork(rnd, drive, new[] { a, c }, 200, ref extra);
            Settle(drive, a, c);
            Check.False(drive.HasWholeFresh(a), "before: pieces only");

            Pc b = NewPc("B", 2);
            Older.Add(b);
            RandomWork(rnd, drive, new[] { a, b, c }, 200, ref extra);
            Settle(drive, a, b, c);
            Console.WriteLine("      old B turned up: A's whole diary up to date on Drive again: " + drive.HasWholeFresh(a));
            Same(a, b, c);
            Check.True(drive.HasWholeFresh(a), "the whole diary goes up again for B");
        }

        // A computer that read the whole diary before the update goes on from the same place in pieces.
        [Test] public static void Pieces_a_reader_goes_from_whole_to_pieces_without_reading_again()
        {
            DiaryPieces.PieceBytes = 509;   // many pieces, cut inside lines
            Older.Clear();
            var drive = new FakeDrive();
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            Older.Add(a); Older.Add(b);   // both on the old version
            Add(a, a.Main, Enumerable.Range(0, 2000).Select(i => Q("WH" + i, "some words in the comment")));
            Settle(drive, a, b);
            long readBefore = long.Parse(b.Dal.GetDbState("sync_read_" + a.File));

            Older.Clear();   // both updated
            Upload(drive, b); Upload(drive, a);   // marks, and A's pieces go up
            Add(a, a.Main, new[] { Q("NEW1") });
            Upload(drive, a); Upload(drive, a);
            Download(drive, b);
            long readAfter = long.Parse(b.Dal.GetDbState("sync_read_" + a.File));
            Console.WriteLine("      B had read " + readBefore + " bytes whole; now " + readAfter + " in pieces");
            Same(a, b);
            Check.True(readAfter > readBefore, "B went on from where it was");
        }

        // HIS LAPTOP, 2026-12-14: the other computer's diary was too big for the time one read got, so every
        // minute started it from the beginning and it never arrived. Now each minute goes on from where the
        // line was cut - with the diary in pieces and with one whole file alike.
        [Test] public static void Pieces_a_diary_too_big_for_one_read_arrives_bit_by_bit()
        {
            foreach (bool whole in new[] { false, true })
            {
                DiaryPieces.PieceBytes = 20000;
                Older.Clear();
                var drive = new FakeDrive();
                Pc a = NewPc("A", 1), b = NewPc("B", 2);
                if (whole) Older.Add(a);   // an older computer: one whole file, no pieces
                Settle(drive, a, b);
                Add(a, a.Main, Enumerable.Range(0, 600).Select(i => Q("BIG" + i, "some words in the comment")));
                Upload(drive, a);
                long diary = new FileInfo(a.Diary).Length;
                drive.CutAfter = diary / 7;
                long last = -1;
                int minutes = 0;
                while (last < diary && minutes < 20)
                {
                    drive.NewMinute();
                    Download(drive, b);
                    minutes++;
                    long now = long.Parse(b.Dal.GetDbState("sync_read_" + a.File));
                    Check.True(now > last, "every minute gets further (" + last + " -> " + now + ")");
                    last = now;
                }
                Console.WriteLine("      " + (whole ? "whole file" : "pieces") + ": " + diary / 1024 + " KB arrived in " + minutes + " reads");
                Same(a, b);

                // nothing at all arrives: the fault is told, not hidden
                drive.CutAfter = 1;
                Add(a, a.Main, new[] { Q("LAST1") });
                Upload(drive, a);
                drive.NewMinute();
                bool told = false;
                try { Download(drive, b); } catch (OperationCanceledException) { told = true; }
                Check.True(told, "a read that brought nothing is reported");
            }
            DiaryPieces.PieceBytes = 1024L * 1024;
        }

        // HIS CLOSE THAT TOOK 82 SECONDS, 2026-12-14: HolyLogger closed in the middle of reading another
        // computer's big diary. The reading lets go at once, the half-made batch is undone, the batches
        // before it are kept, the place is kept (every 2,000 lines or so), and the next start ends with
        // the same log. Batches of at most 300 here (BatchPace, 2026-12-15).
        [Test] public static void Closing_in_the_middle_of_reading_lets_go_at_once_and_goes_on_later()
        {
            DiaryPieces.PieceBytes = 50000;
            SyncDiary.BatchPace.MaxSize = 300;
            Older.Clear();
            var drive = new FakeDrive();
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            Settle(drive, a, b);
            Add(a, a.Main, Enumerable.Range(0, 5000).Select(i => Q("CL" + i, "\u05e9\u05dc\u05d5\u05dd \u00e9 comment")));   // letters of 2 bytes: the place is in bytes
            Upload(drive, a);
            long start = long.Parse(b.Dal.GetDbState("sync_read_" + a.File) ?? "0");
            long before = b.Dal.CountAllQsos();

            bool closing = false;
            int batches = 0, asked = 0, madeWhole = 0, lastBatch = 0;
            var since = new System.Diagnostics.Stopwatch();
            bool left = false;
            try
            {
                foreach (var src in DiaryPieces.Sources(drive.List(), b.Id))
                    SyncDiary.ReadSource(b.Dal, drive, src, b.File, Part(b), (batch, who, theyWin) =>
                    {
                        Write(b);
                        batches++;
                        madeWhole += lastBatch;   // the batch before this one was made whole
                        lastBatch = batch.Count;
                        asked = 0;
                        return b.Dal.ApplySyncLines(batch, who, theyWin, () =>
                        {
                            if (madeWhole >= 2000 && ++asked == batch.Count / 2 && !closing) { closing = true; since.Start(); }   // in the middle of the first batch after 2,000 lines
                            return closing;
                        });
                    });
            }
            catch (OperationCanceledException) { left = true; }
            b.Dal.CountAllQsos();   // what the close waits for: the database's lock
            since.Stop();
            long here = b.Dal.CountAllQsos() - before;
            long place = long.Parse(b.Dal.GetDbState("sync_read_" + a.File) ?? "0");
            Console.WriteLine("      let go after " + since.ElapsedMilliseconds + " ms; " + here + " QSOs kept of " + madeWhole + " in " + (batches - 1) + " whole batches; place " + start + " -> " + place + " of " + new FileInfo(a.Diary).Length);
            Check.True(left, "the reading stopped");
            Check.True(since.ElapsedMilliseconds < 1000, "the database is free at once");
            Check.Equal((long)madeWhole, here, "the whole batches are kept, the half-made one not at all");
            Check.True(place > start && place < new FileInfo(a.Diary).Length, "the place after 2,000 lines is kept");

            Download(drive, b);   // the next start
            Settle(drive, a, b);
            Same(a, b);
            DiaryPieces.PieceBytes = 1024L * 1024;
            SyncDiary.BatchPace.MaxSize = 2000;
        }

        // HIS LAPTOP, 2026-12-15: while 11,000 QSOs of another computer came, the window waited for the
        // database up to 90 s. Here each line costs 5 ms, as on his laptop (2,000 lines took 18 s there);
        // while the lines are made on another thread, "the window" asks the database again and again. It
        // must never wait long - and the log must still come whole.
        [Test] public static void A_big_read_on_a_slow_computer_never_holds_the_window_long()
        {
            DiaryPieces.PieceBytes = 1024L * 1024;
            Older.Clear();
            var drive = new FakeDrive();
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            Settle(drive, a, b);
            Add(a, a.Main, Enumerable.Range(0, 1500).Select(i => Q("SL" + i, "a slow computer")));
            Upload(drive, a);

            int batches = 0, biggest = 0;
            Exception fault = null;
            var reader = new Thread(() =>
            {
                try
                {
                    foreach (var src in DiaryPieces.Sources(drive.List(), b.Id))
                        SyncDiary.ReadSource(b.Dal, drive, src, b.File, Part(b), (batch, who, theyWin) =>
                        {
                            Write(b);
                            batches++;
                            biggest = Math.Max(biggest, batch.Count);
                            return b.Dal.ApplySyncLines(batch, who, theyWin, () =>
                            {
                                var w = System.Diagnostics.Stopwatch.StartNew();
                                while (w.ElapsedTicks < System.Diagnostics.Stopwatch.Frequency / 200) { }   // 5 ms a line
                                return false;
                            });
                        });
                }
                catch (Exception ex) { fault = ex; }
            });
            var all = System.Diagnostics.Stopwatch.StartNew();
            reader.Start();
            long longest = 0;
            int asks = 0;
            while (reader.IsAlive)
            {
                var w = System.Diagnostics.Stopwatch.StartNew();
                b.Dal.CountAllQsos();   // the window asking the database, as GetLogName or GetEqslAccounts do
                longest = Math.Max(longest, w.ElapsedMilliseconds);
                asks++;
                Thread.Sleep(20);
            }
            reader.Join();
            Console.WriteLine("      1,500 lines in " + all.ElapsedMilliseconds / 1000.0 + " s, " + batches + " batches (largest " + biggest
                              + "); the window asked " + asks + " times, longest wait " + longest + " ms (all at once would be about 7,500 ms)");
            if (fault != null) throw fault;
            Check.True(longest < 1000, "the window never waits more than a moment");
            Same(a, b);
        }

        // THE ROUGH ROAD, 2026-12-15: a big read in small batches, with the line cut every minute, calls
        // failing, and HolyLogger closed in the middle of a batch now and then - every way, at the end the
        // two computers have the same logs and QSOs.
        [Test] public static void A_big_read_in_small_steps_survives_lost_internet_and_closing()
        {
            foreach (int seed in new[] { 1, 2, 3, 4, 5 })
            {
                DiaryPieces.PieceBytes = seed % 2 == 0 ? 30000 : 1024L * 1024;
                SyncDiary.BatchPace.MaxSize = 40 + seed * 17;
                Older.Clear();
                var rnd = new Random(seed);
                var drive = new FakeDrive();
                Pc a = NewPc("A", 1), b = NewPc("B", 2);
                Settle(drive, a, b);
                Add(a, a.Main, Enumerable.Range(0, 2500).Select(i => Q("RR" + i, "rough road " + i)));
                long other = b.Dal.CreateLog("Second", "");   // b works too, meanwhile
                Add(b, other, Enumerable.Range(0, 300).Select(i => Q("BB" + i)));
                Upload(drive, a);
                long diary = new FileInfo(a.Diary).Length;
                drive.CutAfter = diary / 6;
                drive.Chaos = new Random(seed * 7);
                drive.FailChance = 0.2;
                int minutes = 0, cuts = 0, closes = 0, failures = 0;
                while (minutes < 80)
                {
                    minutes++;
                    drive.NewMinute();
                    int closeAt = rnd.Next(3) == 0 ? rnd.Next(1, 2500) : -1;   // a third of the minutes end with a close
                    int seen = 0;
                    try
                    {
                        Upload(drive, b);
                        foreach (var src in DiaryPieces.Sources(drive.List(), b.Id))
                            SyncDiary.ReadSource(b.Dal, drive, src, b.File, Part(b), (batch, who, theyWin) =>
                            {
                                Write(b);
                                return b.Dal.ApplySyncLines(batch, who, theyWin, () => ++seen == closeAt);
                            });
                    }
                    catch (OperationCanceledException ex) { if (ex.Message.Contains("closing")) closes++; else cuts++; }
                    catch (IOException) { failures++; }
                    if (b.Dal.GetDbState("sync_read_" + a.File) == diary.ToString()) break;   // all of a's diary is here
                }
                drive.Chaos = null; drive.CutAfter = 0;   // the line is good again
                Settle(drive, a, b);
                Console.WriteLine("      seed " + seed + " (batches of " + SyncDiary.BatchPace.MaxSize + " or less): " + minutes + " minutes, "
                                  + closes + " closes, " + cuts + " cut lines, " + failures + " failed calls; " + State(a).Count + " rows");
                Same(a, b);
            }
            DiaryPieces.PieceBytes = 1024L * 1024;
            SyncDiary.BatchPace.MaxSize = 2000;
        }

        // The whole diary and its pieces are both on Drive with the same bytes (an older computer is in the
        // folder, as his laptop's earlier name is): the pieces are read.
        [Test] public static void Pieces_are_read_when_the_whole_diary_is_there_too()
        {
            DiaryPieces.PieceBytes = 509;
            Older.Clear();
            var drive = new FakeDrive();
            Pc a = NewPc("A", 1), b = NewPc("B", 2), old = NewPc("C", 3);
            Older.Add(old);
            Settle(drive, a, b, old);
            Add(a, a.Main, Enumerable.Range(0, 30).Select(i => Q("TIE" + i)));
            Upload(drive, a);
            Check.True(drive.HasWholeFresh(a), "the whole diary is on Drive too");
            var src = DiaryPieces.Sources(drive.List(), b.Id).First(s => s.Computer == a.Id);
            Check.True(src.InPieces, "the pieces are chosen");
            DiaryPieces.PieceBytes = 1024L * 1024;
        }

        // BAD INTERNET: sends and reads fail at random (half of them after Drive did the work), and new
        // files are not listed at once. A failed minute is simply tried again the next minute, as
        // FlushSafe and PullSafe do. When the line is good again, all must end the same, and no piece
        // may be left twice on Drive.
        [Test] public static void Pieces_bad_internet_mixed_versions_all_end_the_same()
        {
            foreach (long size in new long[] { 300, 2000 })
            foreach (int seed in new[] { 1, 2, 3, 4 })
            {
                DiaryPieces.PieceBytes = size;
                Older.Clear();
                var rnd = new Random(seed);
                var drive = new FakeDrive { Chaos = new Random(seed * 31), FailChance = 0.15, HideChance = 0.3 };
                Pc[] pcs = { NewPc("A", 1), NewPc("B", 2), NewPc("C", 3) };
                Older.Add(pcs[seed % 3]);
                int extra = 0;
                _tolerant = true;
                try
                {
                    RandomWork(rnd, drive, pcs, 250, ref extra);
                    Older.Clear();
                    RandomWork(rnd, drive, pcs, 250, ref extra);
                }
                finally { _tolerant = false; }
                drive.Chaos = null;   // the line is good again
                Settle(drive, pcs);
                Console.WriteLine("      pieces of " + size + ", seed " + seed + ": " + drive.Failures + " failed calls, "
                                  + State(pcs[0]).Count + " rows, pieces twice on Drive: " + drive.Duplicates());
                Same(pcs);
                Check.Equal(0, drive.Duplicates(), "no piece left twice");
            }
            DiaryPieces.PieceBytes = 1024L * 1024;
        }

        // Many random runs, a mix of old and new computers, with updates on the way.
        [Test] public static void Pieces_random_mixed_versions_all_end_the_same()
        {
            foreach (long size in new long[] { 257, 1500, 65536, 1024L * 1024 })
            foreach (int seed in new[] { 1, 2, 3, 4 })
            {
                DiaryPieces.PieceBytes = size;
                Older.Clear();
                var rnd = new Random(seed);
                var drive = new FakeDrive();
                Pc[] pcs = { NewPc("A", 1), NewPc("B", 2), NewPc("C", 3) };
                Older.Add(pcs[seed % 3]);
                int extra = 0;
                RandomWork(rnd, drive, pcs, 250, ref extra);
                Older.Clear();
                RandomWork(rnd, drive, pcs, 250, ref extra);
                Settle(drive, pcs);
                Console.WriteLine("      pieces of " + size + " bytes, seed " + seed + ": " + State(pcs[0]).Count + " rows, sent " + drive.BytesUp / 1024 + " KB, pieces A/B/C "
                                  + drive.Pieces(pcs[0]) + "/" + drive.Pieces(pcs[1]) + "/" + drive.Pieces(pcs[2]));
                Same(pcs);
            }
            DiaryPieces.PieceBytes = 1024L * 1024;
        }
    }
}
