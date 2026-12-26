using System;
using System.Collections.Generic;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // THE ADIF FIELDS AN IMPORTED QSO CARRIES THAT HAVE NO COLUMN (2026-12-26). They are kept squeezed
    // once they are long, and used to be read back as unreadable text: they vanished from every export.
    public static class CarriedAdifTests
    {
        static readonly string Long = string.Concat(Enumerable.Range(1, 40).Select(i => "<app_x_" + i.ToString("00") + ":5>caf\u00e9" + i % 10));
        const string Short = "<ant_az:2>45";

        static QSO Q(string call, string time, string extra)
        {
            return new QSO
            {
                MyCall = "4X0TEST", DXCall = call, Date = "20261203", Time = time, Band = "20M", Mode = "CW",
                Freq = "14.025", RST_RCVD = "599", RST_SENT = "599", Comment = "", SRX = "", STX = "", Name = "",
                ExtraAdif = extra
            };
        }

        static void AddThree(DataAccess dal)
        {
            dal.InsertBatch(new List<QSO> { Q("K1LONG", "100000", Long), Q("K1SHORT", "100100", Short), Q("K1NONE", "100200", null) });
        }

        static string Extra(DataAccess dal, long logId, string call)
        {
            QSO q = dal.GetQSOsForLog(logId).First(x => x.DXCall == call);
            dal.FillCarriedAdif(new[] { q });
            return q.ExtraAdif ?? "";
        }

        [Test] public static void Long_carried_fields_are_read_back_whole()
        {
            DataAccess dal = TestDb.New();
            long id = dal.CreateLog("Test log", "");
            dal.ActiveLogId = id;
            Check.True(DataAccess.PackCarriedAdif(Long) is byte[], "the long text is kept squeezed");
            AddThree(dal);
            Check.Equal(Long, Extra(dal, id, "K1LONG"), "for the export");
            Check.Equal(Short, Extra(dal, id, "K1SHORT"), "short text");
            Check.Equal("", Extra(dal, id, "K1NONE"), "none");
            // the readers that take every column at once
            var all = dal.GetTopQSOs(3);
            Check.Equal(Long, all.First(q => q.DXCall == "K1LONG").ExtraAdif, "with the whole row");
            Check.Equal(Short, all.First(q => q.DXCall == "K1SHORT").ExtraAdif, "with the whole row, short");
        }

        [Test] public static void Long_carried_fields_reach_the_other_computer_and_come_back()
        {
            var a = SyncSimulationTests.NewPc("A", 1);
            var b = SyncSimulationTests.NewPc("B", 2);
            AddThree(a.Dal);
            SyncSimulationTests.SettleAll(a, b);
            Check.Equal(Long, Extra(b.Dal, b.Main, "K1LONG"), "on the other computer");
            Check.Equal(Short, Extra(b.Dal, b.Main, "K1SHORT"), "short, on the other computer");

            System.Threading.Thread.Sleep(5);
            QSO q = b.Dal.GetQSOsForLog(b.Main).First(x => x.DXCall == "K1LONG");
            q.Name = "Changed there";
            b.Dal.Update(q);
            SyncSimulationTests.SettleAll(a, b);
            Check.Equal("Changed there", a.Dal.GetQSOsForLog(a.Main).First(x => x.DXCall == "K1LONG").Name, "the edit came");
            Check.Equal(Long, Extra(a.Dal, a.Main, "K1LONG"), "still whole after an edit on the other computer");
        }

        // An older version sends the squeezed bytes as unreadable text. That must not wipe the good ones here.
        [Test] public static void Unreadable_fields_from_an_older_version_are_not_taken()
        {
            var a = SyncSimulationTests.NewPc("A", 1);
            var b = SyncSimulationTests.NewPc("B", 2);
            AddThree(a.Dal);
            SyncSimulationTests.SettleAll(a, b);
            string bad = System.Text.Encoding.UTF8.GetString((byte[])DataAccess.PackCarriedAdif(Long));
            string sid = a.Dal.SyncIdsOf("qso", a.Dal.GetQSOsForLog(a.Main).Select(q => (long)q.id).ToList())
                .First(kv => a.Dal.GetQSOsForLog(a.Main).First(q => q.id == kv.Key).DXCall == "K1LONG").Value;
            var row = b.Dal.ReadRowsForSync("qso", b.Dal.GetQSOsForLog(b.Main).Select(q => (long)q.id).ToList())
                .Values.First(r => (string)r["dx_callsign"] == "K1LONG");
            var fields = new Dictionary<string, object>(row);
            fields["extra_adif"] = bad;
            fields["name"] = "Older";
            string log = a.Dal.SyncIdsOf("logs", new List<long> { a.Main })[a.Main];
            fields["log"] = log;
            var line = new DataAccess.SyncLine { At = "2099-01-01T00:00:00.000Z", What = "qso", Op = "put", Id = sid, Fields = fields };
            Check.Equal(1, a.Dal.ApplySyncLines(new List<DataAccess.SyncLine> { line }, "Old one", false).Applied, "the change is made");
            Check.Equal("Older", a.Dal.GetQSOsForLog(a.Main).First(x => x.DXCall == "K1LONG").Name, "its name came");
            Check.Equal(Long, Extra(a.Dal, a.Main, "K1LONG"), "the good fields stay");
        }

        // ONE SAVE COMMAND SERVES MANY QSOs, and SQLite's parameter keeps the kind of its first value: after a
        // squeezed one the next short text was refused, and after a short text the next squeezed one was
        // saved as rubbish. Any order must come out whole.
        [Test] public static void Long_and_short_can_follow_each_other_in_one_import()
        {
            DataAccess dal = TestDb.New();
            long id = dal.CreateLog("Test log", "");
            dal.ActiveLogId = id;
            var refused = new List<KeyValuePair<QSO, string>>();
            int faulty = dal.InsertBatch(new List<QSO>
            {
                Q("K1A", "100000", Short), Q("K1B", "100100", Long), Q("K1C", "100200", null),
                Q("K1D", "100300", Short), Q("K1E", "100400", Long), Q("K1F", "100500", Short)
            }, null, refused);
            Check.Equal("", string.Join("; ", refused.Select(f => f.Key.DXCall + ": " + f.Value)), "refused");
            Check.Equal(0, faulty, "faulty");
            Check.Equal("short long none short long short", Kinds(dal, id), "every one as it came");
        }

        static string Kinds(DataAccess dal, long id)
        {
            return string.Join(" ", new[] { "K1A", "K1B", "K1C", "K1D", "K1E", "K1F" }.Select(c =>
            {
                string x = Extra(dal, id, c);
                return x == Long ? "long" : x == Short ? "short" : x == "" ? "none" : "WRONG(" + x + ")";
            }));
        }

        // Importing the file again fills the fields in on QSOs that had none - one command for many here too.
        [Test] public static void Merging_fills_long_and_short_in_any_order()
        {
            DataAccess dal = TestDb.New();
            long id = dal.CreateLog("Test log", "");
            dal.ActiveLogId = id;
            Func<string[], List<QSO>> six = x => Enumerable.Range(0, 6)
                .Select(i => Q("K1" + (char)('A' + i), "10" + i.ToString("00") + "00", x[i])).ToList();
            dal.InsertBatch(six(new string[6]));
            int done, unclear;
            var left = dal.CompleteExistingQsos(six(new[] { Short, Long, null, Short, Long, Short }), id, out done, out unclear);
            Check.Equal(0, left.Count, "all were in the log already");
            Check.Equal("short long none short long short", Kinds(dal, id), "every one as it came");
        }

        // A log an older version spoiled is mended by importing its file again; good fields are left alone.
        [Test] public static void Importing_again_mends_spoiled_fields()
        {
            DataAccess dal = TestDb.New();
            long id = dal.CreateLog("Test log", "");
            dal.ActiveLogId = id;
            string bytesAsText = System.Text.Encoding.UTF8.GetString((byte[])DataAccess.PackCarriedAdif(Long));
            // the marks are short enough to go in as plain text, which is how they stand in a spoiled log
            dal.InsertBatch(new List<QSO> { Q("K1A", "100000", "System.Byte[]"), Q("K1B", "100100", bytesAsText.Substring(0, 60)), Q("K1C", "100200", Short) });
            Check.Equal("", Extra(dal, id, "K1A"), "rubbish is not exported");
            Check.Equal("", Extra(dal, id, "K1B"), "nor this kind");
            int done, unclear;
            dal.CompleteExistingQsos(new List<QSO> { Q("K1A", "100000", Long), Q("K1B", "100100", Long), Q("K1C", "100200", Long) }, id, out done, out unclear);
            Check.Equal(Long, Extra(dal, id, "K1A"), "mended");
            Check.Equal(Long, Extra(dal, id, "K1B"), "mended too");
            Check.Equal(Short, Extra(dal, id, "K1C"), "a good one is not written over");
        }
    }
}
