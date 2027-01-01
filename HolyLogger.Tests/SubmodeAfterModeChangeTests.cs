using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HolyParser;

namespace HolyLogger.Tests
{
    // THE MODE OF A CONTACT CHANGED BY HAND (2027-01-01): a submode that does not fit the new mode goes with the old one.
    public static class SubmodeAfterModeChangeTests
    {
        const BindingFlags Any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static object Call(Type t, string name, params object[] args) => t.GetMethod(name, Any).Invoke(null, args);

        [Test] public static void A_mode_typed_in_the_Log_Fixer_takes_the_old_submode_away_and_can_be_put_back()
        {
            Type w = typeof(LogVerifierWindow);
            var q = new QSO { Mode = "MFSK", SUBMode = "FT4" };
            var before = LogFixerNameTests.Snapshot(q);
            Call(w, "WriteField", q, "Mode", "cw");
            Check.Equal("CW|", q.Mode + "|" + q.SUBMode, "FT4 to CW");
            var after = LogFixerNameTests.Snapshot(q);
            Check.Equal("Mode,Submode", string.Join(",", after.Keys.Where(k => after[k] != before[k])), "the history tells both");
            foreach (string k in new[] { "Mode", "Submode" }) Call(w, "RestoreField", q, k, before[k]);
            Check.Equal("MFSK|FT4", q.Mode + "|" + q.SUBMode, "put back");
            Call(w, "WriteField", q, "Mode", "psk31");
            Check.Equal("PSK|PSK31", q.Mode + "|" + q.SUBMode, "a submode typed as the mode");
        }

        [Test] public static void Only_a_submode_that_does_not_fit_goes()
        {
            // old mode, old submode, new mode -> submode
            foreach (string line in new[]
            {
                "MFSK,FT4,CW,", "MFSK,FT4,SSB,", "SSB,USB,CW,", "SSB,LSB,FM,", "MFSK,FT4,FT8,", "PSK,PSK31,RTTY,", "PSK31,PSK31,PSK63,", "SSB,SSB,CW,", "SSB,USB,DIGI,",
                "MFSK,FT4,MFSK,FT4", "MFSK,FT4,mfsk,FT4", "MFSK,FT4,FT4,FT4", "MFSK,FT4,DIGI,FT4", "DATA,FT4,MFSK,FT4", "CW,USB,SSB,USB", "CW,USB,CW,USB",
                "MFSK,FT4,PHONE,FT4", "MFSK,FT4,,FT4", "CW,,SSB,"
            })
            {
                string[] p = line.Split(',');
                var q = new QSO { Mode = p[0], SUBMode = p[1] };
                typeof(AdifModes).GetMethod("ChangeMode").Invoke(null, new object[] { q, p[2] });
                Check.Equal(p[2] + "|" + p[3], q.Mode + "|" + q.SUBMode, line);
            }
            var none = new QSO { Mode = "CW", SUBMode = null };
            typeof(AdifModes).GetMethod("ChangeMode").Invoke(null, new object[] { none, "SSB" });
            Check.True(none.SUBMode == null, "nothing there, nothing changed");
        }

        // The Log Workshop puts back every field its "before" holds.
        [Test] public static void Undo_in_the_Log_Workshop_brings_the_submode_back_too()
        {
            var q = new QSO { Mode = "MFSK", SUBMode = "FT4" };
            var before = (Dictionary<string, string>)Call(typeof(SearchWindow), "Snapshot", q);
            q.Mode = "CW"; q.SUBMode = "";
            var changed = (Dictionary<string, string>)Call(typeof(SearchWindow), "ChangedFields", q, before);
            Check.Equal("Mode=MFSK,SUBMode=FT4", string.Join(",", changed.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value)));
        }
    }
}
