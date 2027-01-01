using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HolyParser;

namespace HolyLogger
{
    // TWO COPIES OF ONE QSO BECOME ONE, AND NOTHING THEY SAY IS LOST (4Z1TL, 2026-12-31). The copy that is
    // deleted used to take its RST and its confirmations with it; only its comment was moved. Now the QSO
    // that stays gets every detail it does not have. A detail that both have, and not the same, is for the
    // operator to choose. Used by the Log Fixer and by Tools > Remove Duplicates.
    // What an IMPORT fills into a QSO the log already has is DataAccess.CompleteExistingQsos.
    internal static class DuplicateJoin
    {
        internal enum Compare { Text, Longer, Number }

        internal sealed class Field
        {
            public string Name;
            public Func<QSO, string> Get;
            public Action<QSO, string> Set;
            public Compare How;
            public bool Ask = true;     // false: only filled when empty, never asked about
        }

        private static Field F(string name, Func<QSO, string> get, Action<QSO, string> set,
                               Compare how = Compare.Text, bool ask = true)
        {
            return new Field { Name = name, Get = get, Set = set, How = how, Ask = ask };
        }

        // The comment is not here: it has its own rule, and can be joined (DupGroup.ChosenComment).
        internal static readonly Field[] Fields =
        {
            F("RST sent",     q => q.RST_SENT,  (q, v) => q.RST_SENT = v),
            F("RST received", q => q.RST_RCVD,  (q, v) => q.RST_RCVD = v),
            F("Submode",      q => q.SUBMode,   (q, v) => q.SUBMode = v),
            F("Frequency",    q => q.Freq,      (q, v) => q.Freq = v, Compare.Number),
            F("Name",         q => q.Name,      (q, v) => q.Name = v, Compare.Longer),
            F("Station",      q => q.MyCall,    (q, v) => q.MyCall = v),
            F("Operator",     q => q.Operator,  (q, v) => q.Operator = v),
            F("My locator",   q => q.MyLocator, (q, v) => q.MyLocator = v, Compare.Longer),
            F("DX locator",   q => q.DXLocator, (q, v) => q.DXLocator = v, Compare.Longer),
            F("State",        q => q.State,     (q, v) => q.State = v),
            F("QTH",          q => q.Qth,       (q, v) => q.Qth = v, Compare.Longer),
            F("Exchange",     q => q.SRX,       (q, v) => q.SRX = v),
            F("My square",    q => q.STX,       (q, v) => q.STX = v),
            F("IOTA",         q => q.Iota,      (q, v) => q.Iota = v),
            F("SOTA",         q => q.SotaRef,   (q, v) => q.SotaRef = v),
            F("POTA",         q => q.PotaRef,   (q, v) => q.PotaRef = v),
            F("WWFF",         q => q.WwffRef,   (q, v) => q.WwffRef = v),
            F("SIG",          q => q.Sig,       (q, v) => q.Sig = v),
            F("SIG info",     q => q.SigInfo,   (q, v) => q.SigInfo = v),
            F("My WWFF",      q => q.MyWwffRef, (q, v) => q.MyWwffRef = v),
            F("My POTA",      q => q.MyPotaRef, (q, v) => q.MyPotaRef = v),
            F("County",       q => q.Cnty,      (q, v) => q.Cnty = v),
            F("Contest",      q => q.ContestId, (q, v) => q.ContestId = v),
            F("Propagation",  q => q.PROP_MODE, (q, v) => q.PROP_MODE = v),
            F("Satellite",    q => q.SAT_NAME,  (q, v) => q.SAT_NAME = v),
            F("QSL via",      q => q.QslVia,    (q, v) => q.QslVia = v),
            F("Soapbox",      q => q.SOAPBOX,   (q, v) => q.SOAPBOX = v, Compare.Longer),
            F("Notes",        q => q.Notes,     (q, v) => q.Notes = v, Compare.Longer),

            // From the callsign and the date, which are the same in both; the Log Fixer has its own checks for them.
            F("Country",      q => q.Country,   (q, v) => q.Country = v, ask: false),
            F("DXCC", q => q.DxccCode > 0 ? q.DxccCode.ToString(CultureInfo.InvariantCulture) : "",
                      (q, v) => q.DxccCode = int.Parse(v, CultureInfo.InvariantCulture), ask: false),
            F("Continent",    q => q.Continent, (q, v) => q.Continent = v, ask: false),
            F("CQ zone",      q => q.CQZone,    (q, v) => q.CQZone = v, ask: false),
            F("ITU zone",     q => q.ITUZone,   (q, v) => q.ITUZone = v, ask: false),

            F("Card sent",     q => q.QslSent,         (q, v) => q.QslSent = v, ask: false),
            F("Card received", q => q.QslRDate,        (q, v) => q.QslRDate = v, ask: false),
            F("Date off",      q => q.DateOff,         (q, v) => q.DateOff = v, ask: false),
            F("Time off",      q => q.TimeOff,         (q, v) => q.TimeOff = v, ask: false),
            F("QRZ log id",    q => q.QrzLogId,        (q, v) => q.QrzLogId = v, ask: false),
            F("LoTW date",     q => q.LotwQslRDate,    (q, v) => q.LotwQslRDate = v, ask: false),
            F("QRZ date",      q => q.QrzQslRDate,     (q, v) => q.QrzQslRDate = v, ask: false),
            F("eQSL date",     q => q.EqslQslRDate,    (q, v) => q.EqslQslRDate = v, ask: false),
            F("Club Log date", q => q.ClublogQslRDate, (q, v) => q.ClublogQslRDate = v, ask: false),
        };

        internal static string Value(Field f, QSO q) { return (f.Get(q) ?? string.Empty).Trim(); }

        // One value out of two, or null when they say different things. "14.07" is 14.07015 rounded, and
        // "JF96" is JF96ie said shorter: the one that says more is taken, and nobody is asked.
        internal static string One(Field f, string a, string b)
        {
            if (a.Length == 0) return b;
            if (b.Length == 0 || string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return a;

            string more = b.Length > a.Length ? b : a, less = b.Length > a.Length ? a : b;
            if (f.How == Compare.Longer && more.StartsWith(less, StringComparison.OrdinalIgnoreCase)) return more;

            decimal m, l;
            if (f.How == Compare.Number
                && decimal.TryParse(more, NumberStyles.Number, CultureInfo.InvariantCulture, out m)
                && decimal.TryParse(less, NumberStyles.Number, CultureInfo.InvariantCulture, out l))
            {
                if (m == l) return a;
                int dot = less.IndexOf('.');
                int places = Math.Min(20, dot < 0 ? 0 : less.Length - dot - 1);
                if (Math.Round(m, places, MidpointRounding.AwayFromZero) == l || Cut(m, places) == l) return more;
            }
            return null;
        }

        private static decimal Cut(decimal d, int places)
        {
            decimal step = 1;
            for (int i = 0; i < places; i++) step *= 10;
            return decimal.Truncate(d * step) / step;
        }

        // The fullest value there is, or null where they contradict each other.
        internal static string Joined(Field f, IEnumerable<QSO> members)
        {
            string one = string.Empty;
            foreach (QSO q in members)
            {
                one = One(f, one, Value(f, q));
                if (one == null) return null;
            }
            return one;
        }

        // The details that the copies do not agree on.
        internal static List<Field> Differ(IList<QSO> members)
        {
            return Fields.Where(f => f.Ask && Joined(f, members) == null).ToList();
        }

        internal static string Confirmed(QSO q)
        {
            return string.Join(", ", new[]
            {
                q.LotwQslRcvd == 1 ? "LoTW" : null, q.EqslQslRcvd == 1 ? "eQSL" : null, q.QrzQslRcvd == 1 ? "QRZ" : null,
                q.ClublogQslRcvd == 1 ? "Club Log" : null, q.PaperQslRcvd == 1 ? "Paper" : null
            }.Where(s => s != null));
        }

        // How much a QSO holds: its filled details and its confirmations.
        internal static int Holds(QSO q)
        {
            return Fields.Count(f => Value(f, q).Length > 0)
                 + (string.IsNullOrWhiteSpace(q.Comment) ? 0 : 1)
                 + (Confirmed(q).Length == 0 ? 0 : Confirmed(q).Split(',').Length);
        }

        // Fills what "keep" does not have. What it says itself stays. The database's half of this, with the
        // same rules, is DataAccess.JoinDuplicates.
        internal static void Fill(QSO keep, QSO copy)
        {
            bool sameCountry = SameCountry(keep, copy);
            foreach (Field f in Fields)
            {
                if (!sameCountry && OfCountry.Contains(f.Name)) continue;
                string have = Value(f, keep), one = One(f, have, Value(f, copy));
                if (!string.IsNullOrEmpty(one) && !string.Equals(one, have, StringComparison.Ordinal)) f.Set(keep, one);
            }

            if (keep.LotwQslRcvd != 1 && copy.LotwQslRcvd == 1) { keep.LotwQslRcvd = 1; keep.LotwDeletedEntity = copy.LotwDeletedEntity; }
            if (keep.EqslQslRcvd != 1 && copy.EqslQslRcvd == 1) { keep.EqslQslRcvd = 1; keep.EqslDeletedEntity = copy.EqslDeletedEntity; }
            if (keep.QrzQslRcvd != 1 && copy.QrzQslRcvd == 1) { keep.QrzQslRcvd = 1; keep.QrzDeletedEntity = copy.QrzDeletedEntity; }
            if (keep.ClublogQslRcvd != 1 && copy.ClublogQslRcvd == 1) { keep.ClublogQslRcvd = 1; keep.ClublogDeletedEntity = copy.ClublogDeletedEntity; }
            if (copy.PaperQslRcvd == 1) keep.PaperQslRcvd = 1;

            keep.CreditGranted = StatisticsWindow.MergeCredit(keep.CreditGranted, copy.CreditGranted);
            if (copy.PaperQslSent) keep.PaperQslSent = true;

            keep.LotwStatus = UploadStatus(keep.LotwStatus, copy.LotwStatus);
            keep.EqslStatus = UploadStatus(keep.EqslStatus, copy.EqslStatus);
            keep.QrzStatus = UploadStatus(keep.QrzStatus, copy.QrzStatus);
            keep.ClublogStatus = UploadStatus(keep.ClublogStatus, copy.ClublogStatus);
        }

        // THE COUNTRY IS ONE THING: its name, number, continent and zones come from one copy (2027-01-01). Filled one by
        // one, a QSO with the name Russia and no number took the number of the other copy's Ukraine. Copies that do
        // not agree on the country give each other nothing of it; what is missing then is for the Log Fixer.
        private static readonly string[] OfCountry = { "Country", "DXCC", "Continent", "CQ zone", "ITU zone" };

        internal static bool SameCountry(QSO a, QSO b)
        {
            string an = (a.Country ?? string.Empty).Trim(), bn = (b.Country ?? string.Empty).Trim();
            if ((an.Length == 0 && a.DxccCode <= 0) || (bn.Length == 0 && b.DxccCode <= 0)) return true;    // one says nothing
            if (a.DxccCode > 0 && b.DxccCode > 0) return a.DxccCode == b.DxccCode;
            if (an.Length > 0 && string.Equals(an, bn, StringComparison.OrdinalIgnoreCase)) return true;
            int ac = CountryNumber(a, an), bc = CountryNumber(b, bn);       // "USA" and "United States of America" are one country
            return ac > 0 && ac == bc;
        }

        // By the name. Knows nothing until Club Log's country file is there; a test has its own.
        internal static Func<string, DateTime, int> NumberOfName = (name, day) => DXCCManager.CountryLookup.Shared.EntityCodeForCountry(name, day);

        private static int CountryNumber(QSO q, string name)
        {
            if (q.DxccCode > 0) return q.DxccCode;
            DateTime day;
            if (!DateTime.TryParseExact((q.Date ?? string.Empty).Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) day = DateTime.UtcNow;
            try { return NumberOfName(name, day); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return 0; }
        }

        // 1 sent, 0 waiting to be uploaded, 2 not to be sent. Sent once is sent: the service has this contact
        // already. And WAITING IS NOT LOST WITH THE COPY: an imported QSO is 2, and being the fuller one it often
        // stays, while the one he logged, still waiting, goes - the contact was then never uploaded (2027-01-01).
        // DataAccess.JoinDuplicates says the same to the database.
        internal static int UploadStatus(int keep, int copy) => keep == 1 || copy == 1 ? 1 : keep == 0 || copy == 0 ? 0 : keep;
    }
}
