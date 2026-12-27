using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using static HolyLogger.Tests.SyncSimulationTests;

namespace HolyLogger.Tests
{
    // A computer with an older HolyLogger must not empty a field it has never heard of (2026-12-27).
    public static class SyncVersionTests
    {
        static string Park(Pc pc) { return Text(pc, "SELECT ifnull(my_pota_ref, '') FROM qso"); }
        static string Text(Pc pc, string sql)
        {
            using (var cmd = new SQLiteCommand(sql, Con(pc.Dal))) return Convert.ToString(cmd.ExecuteScalar());
        }

        // B has the QSO with its park; A changes the comment and does not know the park.
        static void ChangedOnA(bool olderVersion, out Pc a, out Pc b)
        {
            a = NewPc("A", 1); b = NewPc("B", 2);
            Add(a, a.Main, new[] { Q("K1ABC") });
            Exec(a, "UPDATE qso SET my_pota_ref = 'IL-0001'");
            Read(b, a);
            Check.Equal("IL-0001", Park(b), "it came with its park");
            System.Threading.Thread.Sleep(5);
            Exec(a, "UPDATE qso SET comment = 'changed', my_pota_ref = NULL");
            Write(a);
            if (olderVersion) File.WriteAllText(a.Diary, File.ReadAllText(a.Diary).Replace(",\"v\":" + DataAccess.FieldsVersion + "}", "}"));
            b.Offset.Clear();
            Read(b, a);
            Check.Equal("changed", Text(b, "SELECT comment FROM qso"), "the change came");
        }

        [Test] public static void An_older_version_does_not_empty_a_field_it_does_not_know()
        {
            ChangedOnA(true, out Pc a, out Pc b);
            Check.Equal("IL-0001", Park(b), "the park stays");
        }

        [Test] public static void The_same_version_still_empties_a_field()
        {
            ChangedOnA(false, out Pc a, out Pc b);
            Check.Equal("", Park(b), "he emptied it, so it is empty here too");
        }

        // The columns there were when lines began to say their version. A new one must be in NewerFields.
        [Test] public static void Every_new_column_says_since_which_version()
        {
            const string old = "Id,my_callsign,operator,my_square,my_locator,dx_locator,frequency,band,dx_callsign,rst_rcvd,rst_sent,date," +
        "time,mode,submode,exchange,comment,name,country,continent,prop_mode,sat_name,soapbox,eqsl_status," +
        "qrz_status,qrz_logid,lotw_status,cq_zone,itu_zone,log_id,clublog_status,source_qso_id,lotw_qsl_rcvd,lotw_qsl_rdate,state,lotw_deleted_entity," +
        "qrz_qsl_rcvd,qrz_qsl_rdate,qrz_deleted_entity,eqsl_qsl_rcvd,eqsl_qsl_rdate,eqsl_deleted_entity,clublog_qsl_rcvd,clublog_qsl_rdate,clublog_deleted_entity,paper_qsl_rcvd,iota,sota_ref," +
        "pota_ref,wwff_ref,sig,sig_info,credit_granted,cnty,qsl_via,qsl_rdate,qsl_sent,contest_id,time_off,date_off," +
        "extra_adif,qth,dxcc,review_state,notes,my_wwff_ref,distance,sync_id";
            var known = new HashSet<string>(old.Split(','), StringComparer.OrdinalIgnoreCase);
            var missing = new List<string>();
            using (var cmd = new SQLiteCommand("SELECT name FROM pragma_table_info('qso')", Con(TestDb.New())))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                    if (!known.Contains(r.GetString(0)) && !DataAccess.NewerFields.ContainsKey(r.GetString(0))) missing.Add(r.GetString(0));
            Check.Equal("", string.Join(",", missing), "add these to DataAccess.NewerFields with the next number");
        }
    }
}
