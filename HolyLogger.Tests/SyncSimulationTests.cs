using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using HolyParser;

namespace HolyLogger.Tests
{
    // ONE LOG ON SEVERAL COMPUTERS, SIMULATED (2026-12-08).
    //
    // Each "computer" here is a real database (TestDb) and a real diary file. What it writes is written
    // by the program's own diary writer (SyncDiary.FlushInto), made short by its own trimmer
    // (SyncDiary.MakeDiaryShort), and another computer reads it the way SyncDiary.Pull does - from the
    // place it reached, from the start again when the diary was made short, its waiting lines first -
    // through the program's own ParseLine and DataAccess.ApplySyncLines. Only Google Drive is left out:
    // a computer reads the other's diary file straight from the disk, as if it had just been sent.
    //
    // At the end every computer reads every other until nothing more comes, and all must hold the same
    // logs and QSOs, field for field.
    public static class SyncSimulationTests
    {
        const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        static readonly string Dir = Path.Combine(Path.GetTempPath(), "HolySyncSim-" + Guid.NewGuid().ToString("N"));

        public sealed class Pc
        {
            public string Name, Id, Diary;
            public DataAccess Dal;
            public long Main;
            public readonly Dictionary<string, long> Offset = new Dictionary<string, long>();
            public readonly Dictionary<string, string> Gen = new Dictionary<string, string>();
            public string File { get { return Id + ".diary"; } }
        }

        public static Pc NewPc(string name, int number)
        {
            Directory.CreateDirectory(Dir);
            var pc = new Pc { Name = name, Dal = TestDb.New() };
            pc.Id = "00000000-0000-0000-0000-" + number.ToString("000000000000") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            pc.Diary = Path.Combine(Dir, pc.Id + ".diary");
            pc.Main = pc.Dal.CreateLog("Main", "");
            pc.Dal.ActiveLogId = pc.Main;
            return pc;
        }

        // ── the program's own code, for one computer ──────────────────────────────────────────────

        public static int Write(Pc pc) { return SyncDiary.FlushInto(pc.Dal, pc.Diary, pc.Id); }

        public static void Trim(Pc pc)
        {
            Write(pc);
            if (!System.IO.File.Exists(pc.Diary)) return;
            Thread.Sleep(1100);   // the "made short" mark is a time to the second
            SyncDiary.MakeDiaryShort(pc.Dal, pc.Diary);
        }

        // What SyncDiary.Pull does for one other computer's diary.
        public static int Read(Pc me, Pc other)
        {
            Write(other);   // what the other computer has changed so far is in its diary
            string file = other.File;
            long offset; me.Offset.TryGetValue(file, out offset);
            string myGen; me.Gen.TryGetValue(file, out myGen);
            long size = System.IO.File.Exists(other.Diary) ? new FileInfo(other.Diary).Length : 0;
            string theirGen = other.Dal.GetDbState("sync_diary_gen") ?? "";
            if (size < offset) offset = 0;
            if (theirGen != (myGen ?? "")) offset = 0;
            int applied = 0;
            SyncDiary.TakeReadyWaiting(me.Dal, file, me.File, (lines, who, win) =>
            {
                Write(me);
                var r = me.Dal.ApplySyncLines(lines, who, win);
                applied += r.Applied;
                return r;
            });
            if (size == offset) return applied;

            string machine = me.Dal.GetDbState("sync_machine_" + file);
            bool theyWin = string.CompareOrdinal(file, me.File) < 0;
            var noLog = new List<DataAccess.SyncLine>();
            var batch = new List<DataAccess.SyncLine>();
            Action apply = () =>
            {
                if (batch.Count == 0) return;
                Write(me);   // this computer's own latest changes first, so their times are known
                var r = me.Dal.ApplySyncLines(batch, string.IsNullOrEmpty(machine) ? other.Name : machine, theyWin);
                applied += r.Applied;
                noLog.AddRange(r.NoLog);
                batch.Clear();
            };
            Action<string> take = rawLine =>
            {
                string raw = rawLine.Trim();
                if (raw.Length == 0) return;
                var line = SyncDiary.ParseLine(raw, file, ref machine, me.Dal);
                if (line != null) batch.Add(line);
                if (batch.Count >= 2000) apply();
            };
            long next = offset;
            if (size > offset)
            {
                byte[] all = System.IO.File.ReadAllBytes(other.Diary);
                int end = Array.LastIndexOf(all, (byte)'\n');
                if (end >= offset)
                {
                    string text = Encoding.UTF8.GetString(all, (int)offset, end + 1 - (int)offset);
                    foreach (string raw in text.Split('\n')) take(raw);
                    next = end + 1;
                }
            }
            apply();
            me.Dal.ChangeWaiting(file, new long[0], noLog);
            me.Offset[file] = next;
            me.Gen[file] = theirGen;
            return applied;
        }

        // Every computer reads every other until a whole round brings nothing.
        public static void SettleAll(params Pc[] pcs)
        {
            for (int round = 0; round < 10; round++)
            {
                int applied = 0;
                foreach (Pc a in pcs) foreach (Pc b in pcs) if (a != b) applied += Read(a, b);
                if (applied == 0) return;
            }
        }

        // ── what a computer holds ──────────────────────────────────────────────────────────────────

        internal static SQLiteConnection Con(DataAccess dal)
        {
            return (SQLiteConnection)typeof(DataAccess).GetField("con", Hidden).GetValue(dal);
        }

        public static void Exec(Pc pc, string sql, params object[] args)
        {
            using (var cmd = new SQLiteCommand(sql, Con(pc.Dal)))
            {
                for (int i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("@" + i, args[i]);
                cmd.ExecuteNonQuery();
            }
        }

        public static List<long> Ids(Pc pc, string sql)
        {
            var list = new List<long>();
            using (var cmd = new SQLiteCommand(sql, Con(pc.Dal)))
            using (var r = cmd.ExecuteReader())
                while (r.Read()) list.Add(r.GetInt64(0));
            return list;
        }

        // Every log (by name) and every QSO (all its fields but the local numbers), one text each, sorted.
        public static List<string> State(Pc pc)
        {
            var rows = new List<string>();
            var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Id", "sync_id", "log_id", "source_qso_id", "copy_target_log_id" };
            using (var cmd = new SQLiteCommand("SELECT l.name AS log_name, q.* FROM qso q JOIN logs l ON l.Id = q.log_id", Con(pc.Dal)))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                {
                    var sb = new StringBuilder();
                    for (int i = 0; i < r.FieldCount; i++)
                    {
                        if (skip.Contains(r.GetName(i))) continue;
                        object v = r.GetValue(i);
                        sb.Append(r.GetName(i)).Append('=').Append(v == DBNull.Value ? "" : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)).Append('|');
                    }
                    rows.Add(sb.ToString());
                }
            using (var cmd = new SQLiteCommand("SELECT name FROM logs", Con(pc.Dal)))
            using (var r = cmd.ExecuteReader())
                while (r.Read()) rows.Add("LOG " + r.GetString(0));
            rows.Sort(StringComparer.Ordinal);
            return rows;
        }

        // How many rows two computers do not share (0 = the same).
        public static int Differences(Pc a, Pc b)
        {
            var sa = State(a); var sb = State(b);
            var ca = sa.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            var cb = sb.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            int diff = 0;
            foreach (var k in ca.Keys.Union(cb.Keys))
            {
                int x, y; ca.TryGetValue(k, out x); cb.TryGetValue(k, out y);
                diff += Math.Abs(x - y);
            }
            return diff;
        }

        public static int Lines(Pc pc, string contains = null)
        {
            if (!System.IO.File.Exists(pc.Diary)) return 0;
            return System.IO.File.ReadLines(pc.Diary).Count(l => l.Length > 0 && !l.Contains("\"diary\":") && (contains == null || l.Contains(contains)));
        }

        public static int Waiting(Pc pc)
        {
            return (int)TestDb.Scalar(pc.Dal, "SELECT count(*) FROM sync_waiting");
        }

        // ── operations, the way the program makes them ────────────────────────────────────────────

        static int _serial;

        public static QSO Q(string call, string comment = "")
        {
            int n = Interlocked.Increment(ref _serial);
            string[] bands = { "20M", "40M", "15M", "10M" };
            string[] modes = { "CW", "SSB", "FT8" };
            return new QSO
            {
                MyCall = "4X1ZQ", DXCall = call, Date = "2026" + (10 + n % 2).ToString() + (10 + n % 18).ToString(),
                Time = (n % 24).ToString("00") + (n % 60).ToString("00") + "00", Band = bands[n % 4], Mode = modes[n % 3],
                Freq = "14.025", RST_RCVD = "599", RST_SENT = "599", Comment = comment, SRX = "", STX = "", Name = "",
            };
        }

        public static void Add(Pc pc, long log, IEnumerable<QSO> qsos)
        {
            pc.Dal.ActiveLogId = log;
            try { pc.Dal.InsertBatch(qsos.ToList()); }
            finally { pc.Dal.ActiveLogId = pc.Main; }
        }

        public static List<DataAccess.LotwConfirmation> ConfirmationsFor(Pc pc, IEnumerable<long> qsoIds, string rdate)
        {
            var list = new List<DataAccess.LotwConfirmation>();
            foreach (long id in qsoIds)
                using (var cmd = new SQLiteCommand("SELECT dx_callsign, band, mode, date, my_callsign FROM qso WHERE Id = @i", Con(pc.Dal)))
                {
                    cmd.Parameters.AddWithValue("@i", id);
                    using (var r = cmd.ExecuteReader())
                        if (r.Read())
                            list.Add(new DataAccess.LotwConfirmation
                            {
                                Call = r.GetString(0), Band = r.GetString(1), Mode = r.GetString(2), QsoDate = r.GetString(3),
                                StationCallsign = r.GetString(4), QslRDate = rdate,
                            });
                }
            return list;
        }

        public static void FullEqslCheck(Pc pc, List<DataAccess.LotwConfirmation> confs)
        {
            pc.Dal.ActiveLogId = pc.Main;
            List<DataAccess.LotwConfirmation> unmatched;
            pc.Dal.MarkEqslConfirmed(confs, true, out unmatched);
        }

        static void Tick() { Thread.Sleep(3); }   // changes on different computers are never at one millisecond

        // ── the cases ──────────────────────────────────────────────────────────────────────────────

        // His case: copies of the log made and deleted. Every reader - one that read all along, and a new
        // one that reads the trimmed diary from its start - ends with what the writer has.
        [Test] public static void Sync_deleted_log_copies_leave_the_trimmed_diary_and_every_reader_ends_the_same()
        {
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            Add(a, a.Main, Enumerable.Range(0, 50).Select(i => Q("DL" + i + "AA")));
            long tmp = a.Dal.CreateLog("TMP1", "");
            Add(a, tmp, Enumerable.Range(0, 300).Select(i => Q("F" + i + "BB")));
            Write(a); Tick();
            Read(b, a);
            Check.Equal(350, (int)TestDb.Scalar(b.Dal, "SELECT count(*) FROM qso"), "B has the copy too before it is deleted");

            a.Dal.DeleteLog(tmp); Tick();
            Trim(a);
            Pc c = NewPc("C", 3);   // a computer that starts after the trim
            SettleAll(a, b, c);

            Console.WriteLine("      diary of A after the trim: " + Lines(a) + " lines, " + Lines(a, "\"what\":\"qso\"") + " QSO lines; waiting on C: " + Waiting(c));
            Check.Equal(0, Differences(a, b), "B holds what A holds");
            Check.Equal(0, Differences(a, c), "C holds what A holds");
            Check.Equal(50, (int)TestDb.Scalar(c.Dal, "SELECT count(*) FROM qso"), "C has the 50 QSOs of Main");
            Check.Equal(50, Lines(a, "\"what\":\"qso\""), "the trimmed diary keeps only Main's 50 QSOs");
            Check.Equal(0, Waiting(c), "nothing waits for a log that is gone");
        }

        // His diary was made short by today's version, which puts every log line first - so a deleted log's
        // delete stands ABOVE its QSOs. The trim must still leave those QSOs out.
        [Test] public static void Sync_a_diary_trimmed_before_with_logs_first_still_loses_the_deleted_logs_QSOs()
        {
            Pc a = NewPc("A", 1);
            Add(a, a.Main, Enumerable.Range(0, 40).Select(i => Q("OK" + i + "EE")));
            long tmp = a.Dal.CreateLog("TMP2", "");
            Add(a, tmp, Enumerable.Range(0, 200).Select(i => Q("SP" + i + "FF")));
            Tick();
            a.Dal.DeleteLog(tmp); Tick();
            Write(a);
            // as an older trim left it: the header, every log line, then the QSOs
            var lines = System.IO.File.ReadAllLines(a.Diary).Where(l => l.Length > 0).ToList();
            var reordered = new List<string> { lines[0] };
            reordered.AddRange(lines.Skip(1).Where(l => l.Contains("\"what\":\"log\"")));
            reordered.AddRange(lines.Skip(1).Where(l => !l.Contains("\"what\":\"log\"")));
            System.IO.File.WriteAllText(a.Diary, string.Join("\n", reordered) + "\n");

            Pc before = NewPc("Before", 2);
            Read(before, a);
            Trim(a);
            Pc after = NewPc("After", 3);
            Read(after, a);
            Read(before, a);
            Console.WriteLine("      QSO lines after the trim: " + Lines(a, "\"what\":\"qso\"") + "; waiting on a new reader: " + Waiting(after));
            Check.Equal(40, Lines(a, "\"what\":\"qso\""), "only Main's 40 QSOs are left");
            Check.Equal(0, Waiting(after), "nothing waits");
            Check.Equal(0, Differences(before, after), "a reader from before and a new one hold the same");
        }

        // His diary was last made short at 354 MB; by the old rule the next trim would wait for 708 MB.
        // The first look after the update makes it short at once - and only that once.
        [Test] public static void Sync_the_first_look_after_the_update_trims_once()
        {
            Pc a = NewPc("A", 1);
            long tmp = a.Dal.CreateLog("TMP3", "");
            Add(a, tmp, Enumerable.Range(0, 9000).Select(i => Q("W" + i + "GG", "a comment long enough to make the line a little longer")));
            Add(a, a.Main, Enumerable.Range(0, 100).Select(i => Q("JA" + i + "HH")));
            Write(a);   // the QSOs go into the diary first, as on his computer
            Tick();
            a.Dal.DeleteLog(tmp);
            Write(a);
            long before = new FileInfo(a.Diary).Length;
            Check.True(before > 5L * 1024 * 1024, "the diary is past 5 MB (" + before + " bytes)");
            a.Dal.SetDbState("sync_diary_short_bytes", (354L * 1024 * 1024).ToString());   // as on his computer

            Thread.Sleep(1100);
            SyncDiary.MakeDiaryShortIfDue(a.Dal, a.Diary);
            string gen1 = a.Dal.GetDbState("sync_diary_gen");
            long after = new FileInfo(a.Diary).Length;
            Thread.Sleep(1100);
            SyncDiary.MakeDiaryShortIfDue(a.Dal, a.Diary);
            string gen2 = a.Dal.GetDbState("sync_diary_gen");
            Console.WriteLine("      " + before / 1024 + " KB -> " + after / 1024 + " KB; second look trimmed again: " + (gen1 != gen2));

            Check.True(!string.IsNullOrEmpty(gen1), "made short at the first look");
            Check.Equal(100, Lines(a, "\"what\":\"qso\""), "only Main's QSOs are left");
            Check.Equal(gen1, gen2, "not made short again at the second look");
        }

        // Two computers change the same QSO at the very same millisecond: a delete against an edit (the
        // delete wins on both), and two edits (the same side wins on both). Both must end the same.
        [Test] public static void Sync_the_same_millisecond_on_two_computers_ends_the_same()
        {
            foreach (string kind in new[] { "delete vs edit", "edit vs edit" })
            {
                Pc a = NewPc("A", 1), b = NewPc("B", 2);
                Add(a, a.Main, new[] { Q("TIE1"), Q("TIE2") });
                SettleAll(a, b);
                long xa = Ids(a, "SELECT Id FROM qso WHERE dx_callsign = 'TIE1'")[0];
                long xb = Ids(b, "SELECT Id FROM qso WHERE dx_callsign = 'TIE1'")[0];
                if (kind == "delete vs edit") a.Dal.Delete((int)xa);
                else Exec(a, "UPDATE qso SET comment = 'from A' WHERE Id = @0", xa);
                Exec(b, "UPDATE qso SET comment = 'from B' WHERE Id = @0", xb);
                string T = DateTime.UtcNow.AddSeconds(5).ToString("yyyy-MM-dd'T'HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture) + "Z";   // after every time already in both logs
                Exec(a, "UPDATE sync_journal SET at_utc = @0 WHERE seq = (SELECT max(seq) FROM sync_journal)", T);
                Exec(b, "UPDATE sync_journal SET at_utc = @0 WHERE seq = (SELECT max(seq) FROM sync_journal)", T);
                SettleAll(a, b);
                Console.WriteLine("      " + kind + ": A has " + Ids(a, "SELECT Id FROM qso").Count + " QSOs, B has " + Ids(b, "SELECT Id FROM qso").Count
                                  + ", differences " + Differences(a, b));
                Check.Equal(0, Differences(a, b), kind + ": A and B the same");
                if (kind == "delete vs edit") Check.Equal(1, Ids(b, "SELECT Id FROM qso").Count, "the delete won");
            }
        }

        // A full eQSL check that finds what the log already says writes nothing.
        [Test] public static void Sync_a_full_check_that_changes_nothing_writes_nothing()
        {
            Pc a = NewPc("A", 1);
            Add(a, a.Main, Enumerable.Range(0, 200).Select(i => Q("G" + i + "CC")));
            Write(a);
            List<long> ids = Ids(a, "SELECT Id FROM qso ORDER BY Id");
            var confs = ConfirmationsFor(a, ids.Take(120), "20261201");

            FullEqslCheck(a, confs);
            int first = Write(a);
            FullEqslCheck(a, confs);
            int second = Write(a);
            // one confirmation gone from eQSL, one new one
            var changed = ConfirmationsFor(a, ids.Skip(1).Take(120), "20261201");
            FullEqslCheck(a, changed);
            int third = Write(a);
            Console.WriteLine("      lines written: first check " + first + ", same check again " + second + ", one gone + one new " + third);

            Check.Equal(120, first, "the first check ticks 120 QSOs");
            Check.Equal(0, second, "the same check again changes nothing and writes nothing");
            Check.Equal(2, third, "one tick cleared, one tick set: two lines");
            Check.Equal(120, (int)TestDb.Scalar(a.Dal, "SELECT count(*) FROM qso WHERE eqsl_qsl_rcvd = 1"), "120 ticked");
            Check.Equal(0, (int)TestDb.Scalar(a.Dal, "SELECT count(*) FROM qso WHERE eqsl_qsl_rcvd = 1 AND Id = " + ids[0]), "the one eQSL no longer sends is cleared");
            Check.Equal(1, (int)TestDb.Scalar(a.Dal, "SELECT count(*) FROM qso WHERE eqsl_qsl_rcvd = 1 AND eqsl_qsl_rdate = '20261201' AND Id = " + ids[120]), "the new one is ticked with its date");
            Check.Equal(1, (int)TestDb.Scalar(a.Dal, "SELECT count(*) FROM qso WHERE eqsl_qsl_rcvd = 0 AND eqsl_qsl_rdate IS NULL AND Id = " + ids[0]), "the cleared one has no date");
        }

        // An edit made on one computer survives a full check run on the other before it read the edit.
        [Test] public static void Sync_an_edit_on_one_computer_survives_a_full_check_on_the_other()
        {
            Pc a = NewPc("A", 1), b = NewPc("B", 2);
            Add(a, a.Main, Enumerable.Range(0, 30).Select(i => Q("I" + i + "DD")));
            List<long> ids = Ids(a, "SELECT Id FROM qso ORDER BY Id");
            var confs = ConfirmationsFor(a, ids, "20261201");
            FullEqslCheck(a, confs); Tick();
            SettleAll(a, b);
            Check.Equal(0, Differences(a, b), "the same before");

            // B edits a confirmed QSO; A, not yet knowing, runs the same full check again
            long bId = Ids(b, "SELECT Id FROM qso ORDER BY Id").First();
            Exec(b, "UPDATE qso SET comment = 'edited on B' WHERE Id = @0", bId); Write(b); Tick();
            FullEqslCheck(a, confs); Write(a); Tick();
            SettleAll(a, b);

            int onA = (int)TestDb.Scalar(a.Dal, "SELECT count(*) FROM qso WHERE comment = 'edited on B'");
            int onB = (int)TestDb.Scalar(b.Dal, "SELECT count(*) FROM qso WHERE comment = 'edited on B'");
            Console.WriteLine("      B's edit is on A: " + onA + ", on B: " + onB);
            Check.Equal(0, Differences(a, b), "the same after");
            Check.Equal(1, onA, "B's edit reached A");
            Check.Equal(1, onB, "B's edit is still on B");
        }

        // Three computers, many random changes, read in random order, diaries trimmed now and then.
        [Test] public static void Sync_three_computers_random_changes_all_end_the_same()
        {
            foreach (int seed in new[] { 1, 2, 3, 4, 5 })
            {
                var rnd = new Random(seed);
                Pc[] pcs = { NewPc("A", 1), NewPc("B", 2), NewPc("C", 3) };
                var logsOf = new Dictionary<Pc, List<long>>();
                foreach (Pc p in pcs) logsOf[p] = new List<long>();
                int extra = 0, trims = 0;

                for (int step = 0; step < 400; step++)
                {
                    Pc p = pcs[rnd.Next(3)];
                    int op = rnd.Next(100);
                    List<long> qsos = Ids(p, "SELECT Id FROM qso");
                    List<long> logs = Ids(p, "SELECT Id FROM logs WHERE Id <> " + p.Main);
                    if (op < 25)
                        Add(p, rnd.Next(3) == 0 && logs.Count > 0 ? logs[rnd.Next(logs.Count)] : p.Main,
                            Enumerable.Range(0, 1 + rnd.Next(5)).Select(i => Q("R" + rnd.Next(100000))));
                    else if (op < 45 && qsos.Count > 0)
                        Exec(p, "UPDATE qso SET comment = @0 WHERE Id = @1", "c" + rnd.Next(1000), qsos[rnd.Next(qsos.Count)]);
                    else if (op < 52 && qsos.Count > 0)
                        p.Dal.Delete((int)qsos[rnd.Next(qsos.Count)]);
                    else if (op < 56)
                    {
                        long l = p.Dal.CreateLog("Copy" + (++extra), "");
                        Add(p, l, Enumerable.Range(0, 20 + rnd.Next(40)).Select(i => Q("K" + rnd.Next(100000))));
                    }
                    else if (op < 59 && logs.Count > 0)
                        p.Dal.DeleteLog(logs[rnd.Next(logs.Count)]);
                    else if (op < 66)
                    {
                        List<long> main = Ids(p, "SELECT Id FROM qso WHERE log_id = " + p.Main);
                        FullEqslCheck(p, ConfirmationsFor(p, main.Where(x => rnd.Next(3) > 0), "202612" + (10 + rnd.Next(3))));
                    }
                    else if (op < 68) { Trim(p); trims++; }
                    else
                    {
                        Pc other = pcs[rnd.Next(3)];
                        if (other != p) Read(p, other);
                    }
                    Tick();
                }
                SettleAll(pcs);

                int ab = Differences(pcs[0], pcs[1]), ac = Differences(pcs[0], pcs[2]);
                Console.WriteLine("      seed " + seed + ": " + State(pcs[0]).Count + " rows on A, trims " + trims
                                  + ", differences A-B " + ab + ", A-C " + ac
                                  + ", diary lines A/B/C " + Lines(pcs[0]) + "/" + Lines(pcs[1]) + "/" + Lines(pcs[2])
                                  + ", waiting A/B/C " + Waiting(pcs[0]) + "/" + Waiting(pcs[1]) + "/" + Waiting(pcs[2]));
                Check.Equal(0, ab, "seed " + seed + ": A and B the same");
                Check.Equal(0, ac, "seed " + seed + ": A and C the same");
            }
        }

        // His real diary (HOLY_DIARY = its path): a new computer that reads it whole, and one that reads it
        // after the trim, must end with the same logs and QSOs.
        [Test] public static void Sync_real_diary_read_whole_or_trimmed_gives_the_same_log()
        {
            string path = Environment.GetEnvironmentVariable("HOLY_DIARY");
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) { Console.WriteLine("      (no HOLY_DIARY given - skipped)"); return; }

            Pc writer = NewPc("W", 9);
            SyncDiary.FlushInto(writer.Dal, Path.Combine(Dir, "not-his.diary"), "x");   // its own "Main" stays out of his diary
            string id = Path.GetFileNameWithoutExtension(path);
            writer.Id = id;
            writer.Diary = Path.Combine(Dir, id + ".diary");
            System.IO.File.Copy(path, writer.Diary, true);

            // reading it whole takes most of an hour: what that gives is kept beside the diary and reused
            // one row per line: a line break inside a field (a comment, an address) is written as \n
            string cache = path + ".whole-state-v2.txt";
            Func<string, string> oneLine = x => x.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n");
            Pc whole = null;
            List<string> wholeState;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (System.IO.File.Exists(cache))
            {
                wholeState = System.IO.File.ReadAllLines(cache).ToList();
                Console.WriteLine("      read whole: taken from the earlier run, " + wholeState.Count(s => !s.StartsWith("LOG ")) + " QSOs");
            }
            else
            {
                whole = NewPc("Whole", 1);
                Read(whole, writer);
                wholeState = State(whole).Select(oneLine).ToList();
                System.IO.File.WriteAllLines(cache, wholeState);
                Console.WriteLine("      read whole: " + new FileInfo(writer.Diary).Length / 1048576 + " MB in " + clock.Elapsed.TotalSeconds.ToString("0") + " s, "
                                  + TestDb.Scalar(whole.Dal, "SELECT count(*) FROM qso") + " QSOs, waiting " + Waiting(whole));
            }

            Thread.Sleep(1100);
            SyncDiary.MakeDiaryShort(writer.Dal, writer.Diary);
            Pc trimmed = NewPc("Trimmed", 2);
            clock.Restart();
            Read(trimmed, writer);
            Console.WriteLine("      read trimmed: " + new FileInfo(writer.Diary).Length / 1048576 + " MB in " + clock.Elapsed.TotalSeconds.ToString("0") + " s, "
                              + TestDb.Scalar(trimmed.Dal, "SELECT count(*) FROM qso") + " QSOs, waiting " + Waiting(trimmed));

            // and the computer that read it whole goes on reading after the trim, as a real one would
            if (whole != null)
            {
                Read(whole, writer);
                Check.Equal(0, Differences(whole, trimmed), "the reader from before, after reading the trimmed diary");
            }
            var t = State(trimmed).Select(oneLine).ToList();
            int diff = wholeState.Except(t).Count() + t.Except(wholeState).Count();
            Console.WriteLine("      differences whole vs trimmed: " + diff + "; trimmed diary " + Lines(writer, "\"what\":\"qso\"") + " QSO lines");
            Check.Equal(0, diff, "the same logs and QSOs either way");
        }
    }
}
