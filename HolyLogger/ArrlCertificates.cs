using System;
using System.Collections.Generic;
using System.Linq;

namespace HolyLogger
{
    // THE ARRL'S DXCC AND WAS CERTIFICATES, AS RULES A LOG CAN BE CHECKED AGAINST.
    //
    // Used by the "Potential Certificates" folder of Statistics: one entry per certificate, and for each
    // one whether this log already holds what it takes, and what is still missing.
    //
    // Every number and date here is from the ARRL's own pages, read 2026-12-05:
    //   arrl.org/dxcc-rules (Rule 1 a-v, 2, 6, 9, 10), /5-band-dxcc-application, /10-band-dxcc,
    //   /dxcc-challenge, /dxcc-trident-award.
    // - 100 countries for every initial award (Rule 1).
    // - Mixed, Phone, Digital and every band: from 15 November 1945. CW: from 1 January 1975.
    //   Satellite: from 1 March 1965, and a satellite QSO counts for Satellite ONLY (Rule 1t).
    // - Phone is "radiotelephone", digital voice included (Rule 1d); Digital is every digital mode except
    //   CW. SSTV COUNTS AS PHONE: arrl.org/dxcc-award-information, "SSTV mode also counts towards Phone
    //   DXCC" (re-checked 2026-12-08). ATV and FAX are named nowhere, so they are left out of Phone and
    //   Digital rather than guessed into one; they still count for Mixed.
    // - Repeater QSOs do not count (Rule 6: "Contacts made through 'repeater' devices or any other power
    //   relay methods (other than satellites for Satellite DXCC) are not valid"). Internet-linked QSOs
    //   (EchoLink, IRLP, PROP_MODE ECH / IRL / INTERNET) are relayed too, so they do not count either
    //   (re-checked 2026-12-08: no ARRL page names the Internet; the relay rule is the one that applies).
    //   Ships and aircraft do not count (Rule 8: "All stations contacted must be 'land stations'") - a
    //   call ending /MM or /AM is a ship or an aircraft.
    // - 60 m does not count for DXCC at all (Rule 6).
    // - Deleted countries (arrl.org/country-lists-prefixes, read 2026-12-08): "the entities on this list
    //   can still be used towards the DXCC awards noted in Section I rule 1 (a-q)" - Mixed, Phone, CW,
    //   Digital and the bands 160 m to 23 cm. Not named there: 13 cm (r), 3 cm (s) and Satellite (t),
    //   so deleted countries are left out of those, as of 5-Band DXCC, the Challenge, the Honor Roll and
    //   Trident ("current" entities). 10-Band: his rule (2026-12-08), the same as 5-Band.
    // - Confirmations: LoTW or a paper card, never eQSL (Rule 2, Section IV). A QSO the ARRL has already
    //   credited (CREDIT_GRANTED) is confirmed by definition. 10-Band takes LoTW only, and card credits
    //   once they are in LoTW ("they can be credited to your LoTW account once checked by a card
    //   checker"). Trident takes LoTW only and NO cards ("QSL cards are not accepted for this award"), so
    //   a granted card credit does not count there.
    // - Every QSO of one award made from the same DXCC country (Rule 9a).
    //
    // WORKED ALL STATES (WAS), from arrl.org/was and arrl.org/triple-play, read 2026-12-05:
    // - All 50 states confirmed. "The District of Columbia may be counted for Maryland."
    // - The page's list of WAS awards (rule 9): Mixed, Phone, CW, Digital, RTTY, Satellite, 5-Band WAS
    //   (80, 40, 20, 15, 10 m), Triple Play, SSTV, and the bands 2190 m, 630 m, 160 m, 50 MHz (6 m),
    //   144 MHz (2 m), 222 MHz (1.25 m), 432 MHz / 70 cm, 33 cm, 23 cm, 13 cm and 3 cm. The HF bands
    //   80 to 10 m are only stickers on Mixed WAS, with no rule of their own, so they are not listed.
    // - "Any or all bands may be used (with the exception of 60 Meters)."
    // - No start date: "Contacts may be completed over any period." Triple Play alone has one - QSOs
    //   from 1 January 2009 - and takes LoTW only. 5-Band WAS has none either (the same rule 5).
    // - Confirmations: LoTW or a paper card. A QSO through a repeater or other relay does not count, nor
    //   one with a ship or an aircraft (rule 6); a satellite QSO counts for Satellite WAS only.
    // - Phone WAS is "any voice mode"; Digital WAS "any digital mode", as DXCC Rule 1d defines digital.
    //   SSTV is neither voice nor named as digital: it has its own SSTV WAS (and counts for Mixed).
    // - All QSOs from one place: "from locations no two of which are more than 50 miles (80 kilometers)
    //   apart" (rule 4; Triple Play the same). Checked by the QSO's own My Locator (6 characters or
    //   more): the log's main place is its most used locator, and a QSO counts when made within 35 km of
    //   it - 25 miles less the size of a 6-character square, so that no two QSOs that count can be more
    //   than 50 miles apart. A QSO with no such locator cannot be checked: made from the log's own
    //   country it counts and the report says it was not checked; made from another country it does not.
    // - THE STATE of a QSO is the QSO's own STATE field. Alaska and Hawaii are DXCC countries of their
    //   own, so a QSO with one of them needs no state. Anything else in the USA with no state cannot be
    //   counted: the LoTW check fills the state in (see DataAccess.MarkConfirmedCore).
    //
    // Pure logic - nothing here reads the database or the screen - so the tests can drive it directly.

    // What the rules need to know about one QSO. Filled in by the Statistics window.
    public sealed class CertQso
    {
        public int Entity;            // ARRL DXCC number; 0 = not a DXCC country
        public bool DeletedEntity;
        // A DELETED country the QSO was made AFTER it ended (his check, 2026-12-07: a deleted country
        // counts only for a QSO made while it still existed). The country is picked by the QSO's date,
        // so this should never happen - it guards against a wrong country in an imported log.
        public bool CountryGone;
        public string Band;           // "20", "6", "70cm" ... as StatisticsWindow.NormalizeBand gives it
        public string Mode;           // as logged
        public string State;          // ADIF STATE, for Worked All States ("CA", "NY" ...)
        // 291, 6 or 110 when the QSO is with the USA, Alaska or Hawaii, else 0. Told apart from Entity
        // because the Statistics window's country numbers are its own when it has no Club Log file -
        // there the USA is not 291 - so it says here, by the country's name, what the QSO is.
        // Left 0, Entity itself is used.
        public int UsEntity;
        public string Date;           // ADIF yyyyMMdd
        public bool Satellite;
        public bool Lotw;
        public bool Paper;
        public bool Granted;          // the ARRL has credited it toward DXCC
        public bool FromHome = true;  // made from the log's own DXCC country
        public bool Repeater;         // through a repeater (PROP_MODE RPT): never for the ARRL
        public bool ShipOrAir;        // with a ship or an aircraft (/MM, /AM): never for the ARRL
        public object Source;         // the log's own QSO, so the confirmed ones can be opened in Log Workshop
        // For the eQSL awards (EqslCertificates).
        public bool Eqsl;             // an eQSL was received
        public bool Ag = true;        // ...from a station with Authenticity Guaranteed
        public string Continent;      // AF AN AS EU NA OC SA, eQSL's fixed cases applied
        public int CqZone;            // 1-40; 0 = not known
        public bool Eme;              // by moonbounce (PROP_MODE EME)
        public bool Internet;         // made over the Internet (EchoLink, IRLP...): not for the ARRL
        public string MyLocator;      // where the QSO was made from (WAS: within 50 miles)
        // For the QRZ awards (QrzCertificates).
        public bool Qrz;              // confirmed by the QRZ Logbook
        public string Grid;           // the other station's grid locator
        public string County;         // ADIF CNTY, "ST,Name"
        public string Call;           // the other station's callsign
        public string CountryName;    // the other station's country, for the notes
        public bool VuccGranted;      // the ARRL has credited it toward VUCC (CREDIT_GRANTED VUCC_...)
    }

    public enum CertModeGroup { Phone, Cw, Digital, Other }

    /// <summary>A certificate's confirmed units by mode (rows) and band (columns); the last of each is "All".</summary>
    public sealed class CertGrid
    {
        public List<string> Bands;
        public List<CertModeGroup> Modes;
        public int[,] Units;
        public List<CertQso>[,] Qsos;
    }

    /// <summary>The QSOs of each state or entity (rows, in Units' order) on each band; the last column is "All".</summary>
    public sealed class UnitBands
    {
        public List<int> Units;
        public List<string> Bands;
        public List<CertQso>[,] Worked, Confirmed;
        public int ConfirmedOn(int band) => Enumerable.Range(0, Units.Count).Count(u => Confirmed[u, band].Count > 0);
    }

    // What a certificate counts: countries, US states, continents or CQ zones. The QRZ awards also
    // count US counties, US stations (once per band), grid squares, QSOs and days.
    public enum CertUnit { Country, State, Continent, Zone, County, Station, Grid, Qso, Day }

    // One band or mode of a certificate. A plain certificate has one part; 5-Band DXCC has five.
    public sealed class CertPart
    {
        public string Label;
        // WHICH QSOs THIS PART TAKES, for the cluster (his idea, 2026-12-08): its band, or its mode
        // group, or its one mode by name; none of them = any band and mode.
        public string Band;
        public CertModeGroup? ModeGroup;
        public string ModeName;
        public string NotMode;        // a mode of the group that does not count (WAZ Digital: RTTY)
        public bool SixtyCounts;      // eQSL counts 60 m; the ARRL never does

        // True when a QSO on this band and mode would count in this part.
        public bool Takes(string band, string mode)
        {
            if (band == "60" && !SixtyCounts) return false;
            if (Band != null && !string.Equals(Band, band, StringComparison.OrdinalIgnoreCase)) return false;
            if (ModeGroup != null && ArrlCertificates.ModeGroupOf(mode) != ModeGroup.Value) return false;
            if (ModeName != null && !string.Equals(ModeName, (mode ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return false;
            if (NotMode != null && string.Equals(NotMode, (mode ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }
        public int Needed;
        public HashSet<int> Confirmed = new HashSet<int>();
        public HashSet<int> WorkedNotConfirmed = new HashSet<int>();
        public HashSet<int> PaperOnly = new HashSet<int>();   // LoTW-only awards: confirmed by card alone
        // QSOs per country that count here, and how many of them are confirmed - for the report's table.
        public Dictionary<int, int> Qsos = new Dictionary<int, int>();
        public Dictionary<int, int> ConfirmedQsos = new Dictionary<int, int>();
        // QSOs per country that count here and have a paper card - the cards that could go to the ARRL.
        public Dictionary<int, int> PaperQsos = new Dictionary<int, int>();
        // PAPER CARDS WORTH SENDING (his idea, 2026-12-06): a country confirmed here by a paper card and by
        // nothing else - no LoTW, no ARRL credit - counts only once the ARRL has seen the card. One card
        // per such country is enough: the earliest QSO with a card.
        public HashSet<int> ByLotwOrArrl = new HashSet<int>();
        public Dictionary<int, CertQso> PaperCard = new Dictionary<int, CertQso>();
        public List<CertQso> CardsToSend = new List<CertQso>();
        public List<CertQso> PaperList = new List<CertQso>();       // the QSOs with a card, to open in Log Workshop
        public List<CertQso> ConfirmedList = new List<CertQso>();   // the confirmed QSOs that count here
        public List<CertQso> CountedList = new List<CertQso>();     // every QSO that counts here (the "what to do" lists)
        // CONFIRMED BY LoTW (or ARRL credit) ALONE - the report's table (his rule, 2026-12-06: "a paper QSL
        // does not mean he has a confirmation in this table"). A paper card shows in its own Paper column.
        public Dictionary<int, int> LotwQsos = new Dictionary<int, int>();
        public List<CertQso> LotwList = new List<CertQso>();
        // The entities whose QSO here the ARRL has credited toward DXCC - the Granted column.
        public HashSet<int> GrantedUnits = new HashSet<int>();
        public int LotwQsosOf(int entity) => LotwQsos.TryGetValue(entity, out int n) ? n : 0;
        public bool Done => Confirmed.Count >= Needed;

        public int QsosOf(int entity) => Qsos.TryGetValue(entity, out int n) ? n : 0;
        public int ConfirmedQsosOf(int entity) => ConfirmedQsos.TryGetValue(entity, out int n) ? n : 0;
        public int PaperQsosOf(int entity) => PaperQsos.TryGetValue(entity, out int n) ? n : 0;

        // One QSO that counts here as this unit (VUCC, WAZ).
        public void Count(CertQso q, int unit, bool confirmed)
        {
            Qsos[unit] = QsosOf(unit) + 1;
            CountedList.Add(q);
            if (q.Paper) { PaperQsos[unit] = PaperQsosOf(unit) + 1; PaperList.Add(q); }
            if (confirmed)
            {
                ConfirmedQsos[unit] = ConfirmedQsosOf(unit) + 1;
                ByLotwOrArrl.Add(unit);
                LotwQsos[unit] = LotwQsosOf(unit) + 1;
                LotwList.Add(q);
                Confirmed.Add(unit);
                ConfirmedList.Add(q);
            }
            else WorkedNotConfirmed.Add(unit);
            if (q.Paper && (!PaperCard.TryGetValue(unit, out CertQso had) || string.CompareOrdinal(q.Date ?? "", had.Date ?? "") < 0))
                PaperCard[unit] = q;
        }

        // After the last one. Only the cards that are a must: none once there is enough without them.
        public void Close(bool enough)
        {
            WorkedNotConfirmed.ExceptWith(Confirmed);
            CardsToSend = enough ? new List<CertQso>() : PaperCard.Where(kv => !ByLotwOrArrl.Contains(kv.Key)).Select(kv => kv.Value).ToList();
        }
    }

    public sealed class CertResult
    {
        public string Id;
        public string Name;
        public string ListName;             // the name in the narrow list (Honor Roll: the mode alone)
        public string Rule;                 // one plain sentence: what it takes
        public List<CertPart> Parts = new List<CertPart>();
        public int PointsNeeded;            // the Challenge counts band-points, not parts
        public string PointsWord = "points";   // QRZ calls them "credits"
        public string CardsTo = "the ARRL";   // where paper cards go to be checked (VUCC: an awards manager)
        public string FirstDay;               // ARRL: QSOs from this day count; empty = any date
        // The days the award's QSOs must be on are over: a new QSO cannot help any more.
        public bool WindowOver(DateTime utc) => !string.IsNullOrEmpty(WindowEnd)
            && string.CompareOrdinal(utc.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture), WindowEnd) >= 0;
        // ...and even every QSO made in them would not be enough: the award is out of reach.
        public bool OutOfReach(DateTime utc) => !Qualifies && WindowOver(utc) && Parts.Any(p => p.Qsos.Count < p.Needed);
        public string WindowStart, WindowEnd;  // yyyyMMdd, End not included: the days the award's QSOs must be on (QRZ)
        // ROWS OF THEIR OWN (the QRZ awards' counties, stations, grid squares, QSOs, days): each counted
        // QSO's row number, and each row's name. Null for countries, states, continents and zones.
        public Dictionary<CertQso, int> UnitKeys;
        public Dictionary<int, string> UnitNames;
        // The rows a certificate can have, where not every country (or every continent) can count:
        // QRZ's Master of Radio Communications (one continent's countries), World Continents (not
        // Antarctica). Null = all of them.
        public HashSet<int> AllowedUnits;
        public bool Qualifies;
        public List<string> Notes = new List<string>();   // what was left out, and why
        public string Family = "DXCC";      // "DXCC" or "WAS": the heading it is listed under
        public string FamilyTitle;          // the heading's words; null = Family
        // WHO GIVES IT: "ARRL" or "eQSL" (EqslCertificates). The report says "LoTW" or "eQSL" by it.
        public string Provider = "ARRL";
        public CertUnit Unit = CertUnit.Country;
        // WAS: the rows are the 50 states, not countries.
        public bool States { get => Unit == CertUnit.State; set => Unit = value ? CertUnit.State : CertUnit.Country; }
        public bool IsEqsl => Provider == EqslCertificates.Provider;
        public bool IsQrz => Provider == QrzCertificates.Provider;
        public bool IsCq => Provider == WazCertificates.Provider;
        public string Confirmer => IsEqsl ? "eQSL" : IsQrz ? "QRZ" : "LoTW";
        public bool AgKnown = true;         // eQSL: the AG list was there to check against
        public int NotAgUnits;              // eQSL: units confirmed only by stations without AG
        public string ApplyNote;            // eQSL: who can apply, as the award's page says
        public bool LotwOnly;               // paper cards do not count here at all
        // The paper-card column: the awards of the ARRL and of CQ that take cards.
        public bool ShowsPaper => (Provider == "ARRL" || IsCq) && !LotwOnly;
        // What can be instead of a LoTW confirmation, in the words of the report ("" = nothing).
        public string OrGrant => States || IsCq ? "" : " or ARRL grant";
        // The Granted column: the ARRL's DXCC certificates (his request, 2026-12-31).
        public bool ShowsGranted => Provider == "ARRL" && Unit == CertUnit.Country;
        public bool Satellite;              // through satellites only (no cluster alert for these)
        public bool Eme;                    // by moonbounce only (no cluster alert either)
        // DELETED COUNTRIES (his rule, 2026-12-06): where the award takes them, the report says how many
        // of the confirmed countries are deleted ones; where it does not, it says none was counted.
        public bool TakesDeleted;           // false for 5-Band, 10-Band, Challenge, Trident - and for WAS (no countries)
        public int DeletedConfirmed;        // confirmed deleted countries, summed over the parts

        // ENTITY, NOT COUNTRY (his rule, 2026-12-09): the ARRL counts DXCC entities, so ARRL awards say
        // "entity". QRZ and eQSL say "countries" in their own award rules, so theirs keep "country".
        public bool SaysCountry => IsEqsl || IsQrz;
        public string Units => Pick("states", "continents", "zones", "counties", "stations", "grid squares", "QSOs", "days", SaysCountry ? "countries" : "entities");
        public string UnitOne => Pick("state", "continent", "zone", "county", "station", "grid square", "QSO", "day", SaysCountry ? "country" : "entity");
        public string UnitHeader => Pick("State", "Continent", "CQ zone", "County", "Station and band", "Grid square", "QSO", "Day", SaysCountry ? "Country" : "Entity");
        private string Pick(string state, string continent, string zone, string county, string station, string grid,
                            string qso, string day, string country)
        {
            switch (Unit)
            {
                case CertUnit.State: return state;
                case CertUnit.Continent: return continent;
                case CertUnit.Zone: return zone;
                case CertUnit.County: return county;
                case CertUnit.Station: return station;
                case CertUnit.Grid: return grid;
                case CertUnit.Qso: return qso;
                case CertUnit.Day: return day;
                default: return country;
            }
        }
        // What one QSO counts as here: its state's number (1-50) for WAS, its DXCC country otherwise.
        // eQSL: its continent (1-7) or its CQ zone (1-40) too.
        public int UnitOf(CertQso q)
        {
            if (UnitKeys != null) return q != null && UnitKeys.TryGetValue(q, out int key) ? key : 0;
            switch (Unit)
            {
                case CertUnit.State: return ArrlCertificates.StateIndex(q);
                case CertUnit.Continent: return EqslCertificates.ContinentIndexOf(q.Continent);
                case CertUnit.Zone: return q.CqZone >= 1 && q.CqZone <= EqslCertificates.ZoneCount ? q.CqZone : 0;
                default: return q.Entity;
            }
        }

        public bool IsPoints => PointsNeeded > 0;
        public int Points => Parts.Sum(p => p.Confirmed.Count);

        // The short "87/100" shown beside the name in the list.
        public string ShortStatus
        {
            get
            {
                if (Qualifies) return "✔";
                if (IsPoints) return Points + "/" + PointsNeeded;
                if (Parts.Count == 1) return Parts[0].Confirmed.Count + "/" + Parts[0].Needed;
                return Parts.Count(p => p.Done) + "/" + Parts.Count;
            }
        }
    }

    public static class ArrlCertificates
    {
        public const string DxccStart = "19451115";
        public const string CwStart = "19750101";
        public const string SatelliteStart = "19650301";
        public const string TridentStart = "19761101";
        public const string TriplePlayStart = "20090101";

        public static readonly string[] DxccBands =
            { "160", "80", "40", "30", "20", "17", "15", "12", "10", "6", "2", "70cm", "23cm", "13cm", "3cm" };
        public static readonly string[] FiveBands = { "80", "40", "20", "15", "10" };
        public static readonly string[] TenBands = { "160", "80", "40", "30", "20", "17", "15", "12", "10", "6" };

        private static readonly HashSet<string> PhoneModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SSB", "USB", "LSB", "AM", "FM", "PH", "PHONE",
            // digital voice counts for Phone (Rule 1d); the ADIF mode and its sub-modes
            "DIGITALVOICE", "DSTAR", "C4FM", "DMR", "FREEDV", "M17",
        };
        // Picture modes the ARRL names nowhere.
        private static readonly HashSet<string> OtherModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ATV", "FAX",
        };

        // was: Worked All States, where Phone is "any voice mode" and SSTV is an award of its own, so SSTV
        // is in no group there. For DXCC, SSTV counts as Phone (arrl.org/dxcc-award-information).
        public static CertModeGroup ModeGroupOf(string mode, bool was = false)
        {
            string m = (mode ?? "").Trim();
            if (m.Length == 0) return CertModeGroup.Other;
            if (m.Equals("CW", StringComparison.OrdinalIgnoreCase)) return CertModeGroup.Cw;
            if (PhoneModes.Contains(m)) return CertModeGroup.Phone;
            if (m.Equals("SSTV", StringComparison.OrdinalIgnoreCase)) return was ? CertModeGroup.Other : CertModeGroup.Phone;
            if (OtherModes.Contains(m)) return CertModeGroup.Other;
            return CertModeGroup.Digital;
        }

        // THE CONFIRMED ONES BY BAND AND MODE (4X1ZQ's wish, 2026-12-29): how many units (countries, states...) are
        // confirmed on each band in each mode, of the QSOs that count for this certificate. The last row and
        // the last column are "All": each unit once, so they are not the sums of the others.
        public static CertGrid BandModeGrid(CertResult r)
        {
            var seen = new HashSet<CertQso>();
            var qsos = r.Parts.SelectMany(p => p.ConfirmedList).Where(q => !string.IsNullOrEmpty(q.Band) && seen.Add(q)).ToList();
            // Each QSO is looked at once (2027-01-01): every cell went over all of them, a second with 100,000 confirmed.
            var groupOf = qsos.Select(q => q.Mode ?? "").Distinct().ToDictionary(m => m, m => ModeGroupOf(m, r.States));
            var bands = qsos.Select(q => q.Band).Distinct().OrderByDescending(Metres).ToList();
            var modes = groupOf.Values.Distinct().OrderBy(m => m).ToList();
            var g = new CertGrid { Bands = bands, Modes = modes, Qsos = new List<CertQso>[modes.Count + 1, bands.Count + 1],
                                   Units = new int[modes.Count + 1, bands.Count + 1] };
            var units = new HashSet<int>[modes.Count + 1, bands.Count + 1];
            for (int m = 0; m <= modes.Count; m++)
                for (int b = 0; b <= bands.Count; b++) { g.Qsos[m, b] = new List<CertQso>(); units[m, b] = new HashSet<int>(); }
            var modeAt = groupOf.ToDictionary(x => x.Key, x => modes.IndexOf(x.Value));
            var bandAt = bands.Select((band, i) => new { band, i }).ToDictionary(x => x.band, x => x.i);
            foreach (CertQso q in qsos)
            {
                int unit = r.UnitOf(q), inMode = modeAt[q.Mode ?? ""], onBand = bandAt[q.Band];
                foreach (int m in new[] { inMode, modes.Count })
                    foreach (int b in new[] { onBand, bands.Count }) { g.Qsos[m, b].Add(q); units[m, b].Add(unit); }
            }
            for (int m = 0; m <= modes.Count; m++)
                for (int b = 0; b <= bands.Count; b++) g.Units[m, b] = units[m, b].Count;
            return g;
        }

        // THE STATES BY BAND (4X1ZQ, 2026-12-31), and the entities by band (2027-01-01). A certificate of one band, or
        // 5-Band WAS and Triple Play whose report has a column for each part already, needs no such table.
        public static bool HasUnitsByBand(CertResult r)
        {
            return (r.States || r.Unit == CertUnit.Country) && r.UnitNames == null && r.Parts.Count == 1 && r.Parts[0].Band == null
                && (!r.Satellite || r.Parts[0].CountedList.Any(q => !string.IsNullOrEmpty(q.Band)));
        }

        /// <summary>units: every state or entity there is. A deleted entity that counts here is added to them.</summary>
        public static UnitBands UnitsByBand(CertResult r, IEnumerable<int> units)
        {
            List<CertQso> all = r.Parts.SelectMany(p => p.CountedList).Where(q => !string.IsNullOrEmpty(q.Band)).ToList();
            var confirmed = new HashSet<CertQso>(r.Parts.SelectMany(p => p.ConfirmedList));
            // These bands always, so a band with nothing yet shows its crosses; the others when worked (4X1ZQ,
            // 2027-01-01). 60 m only where it counts: for an ARRL award its crosses would be wrong, and never turn green.
            // Not for Satellite, which has no such bands.
            var bands = all.Select(q => q.Band).Concat(r.Satellite ? new string[0] : r.Parts[0].SixtyCounts ? MainBands.Concat(new[] { "60" }) : MainBands).Distinct().OrderByDescending(Metres).ToList();
            var rows = units.Concat(all.Select(r.UnitOf)).Where(u => u > 0).Distinct().ToList();
            var rowOf = rows.Select((unit, i) => new { unit, i }).ToDictionary(x => x.unit, x => x.i);
            var t = new UnitBands { Units = rows, Bands = bands, Worked = new List<CertQso>[rows.Count, bands.Count + 1],
                                    Confirmed = new List<CertQso>[rows.Count, bands.Count + 1] };
            for (int s = 0; s < rows.Count; s++)
                for (int b = 0; b <= bands.Count; b++) { t.Worked[s, b] = new List<CertQso>(); t.Confirmed[s, b] = new List<CertQso>(); }
            foreach (CertQso q in all)
            {
                int s;
                if (!rowOf.TryGetValue(r.UnitOf(q), out s)) continue;
                foreach (int b in new[] { bands.IndexOf(q.Band), bands.Count })
                {
                    t.Worked[s, b].Add(q);
                    if (confirmed.Contains(q)) t.Confirmed[s, b].Add(q);
                }
            }
            return t;
        }

        private static readonly string[] MainBands = { "160", "80", "40", "30", "20", "17", "15", "12", "10", "6", "2", "70cm" };

        // "20" is 20 m, "70cm" is 0.7 m: the longest wave first.
        private static double Metres(string band)
        {
            bool cm = band.EndsWith("cm"), mm = band.EndsWith("mm");
            double n;
            double.TryParse(cm || mm ? band.Substring(0, band.Length - 2) : band, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out n);
            return cm ? n / 100 : mm ? n / 1000 : n;
        }

        // A ship (/MM) or an aircraft (/AM): ARRL Rule 8 and WAS rule 6 count land stations only.
        public static bool IsShipOrAircraft(string call)
        {
            string c = (call ?? "").Trim();
            return c.EndsWith("/MM", StringComparison.OrdinalIgnoreCase) || c.EndsWith("/AM", StringComparison.OrdinalIgnoreCase);
        }

        public static bool HasDxccCredit(string creditGranted) => HasCredit(creditGranted, "DXCC");

        // ADIF CREDIT_GRANTED holds the award's credits, "DXCC_BAND,VUCC_SAT,...".
        public static bool HasCredit(string creditGranted, string award)
        {
            if (string.IsNullOrWhiteSpace(creditGranted)) return false;
            foreach (string token in creditGranted.Split(','))
                if (token.Trim().StartsWith(award, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        internal static string BandLabel(string b) => b.EndsWith("cm") ? b.Replace("cm", " cm") : b + " m";

        // ---- the 50 states --------------------------------------------------------------------------

        public const int UsaEntity = 291, AlaskaEntity = 6, HawaiiEntity = 110;   // ADIF DXCC numbers
        public const int StateCount = 50;

        // The WAS band awards the page lists (rule 9 i-t). 432 MHz is 70 cm, listed twice there.
        public static readonly string[] WasBands =
            { "2190", "630", "160", "6", "2", "1.25", "70cm", "33cm", "23cm", "13cm", "3cm" };

        // Code, name, and roughly the middle of the state (latitude, longitude) - only for placing a dot
        // on the map when a QSO has no grid locator.
        private static readonly (string Code, string Name, double Lat, double Lon)[] StateTable =
        {
            ("AL", "Alabama", 32.8, -86.8), ("AK", "Alaska", 64.0, -152.0), ("AZ", "Arizona", 34.2, -111.7),
            ("AR", "Arkansas", 34.8, -92.4), ("CA", "California", 37.2, -119.4), ("CO", "Colorado", 39.0, -105.5),
            ("CT", "Connecticut", 41.6, -72.7), ("DE", "Delaware", 39.0, -75.5), ("FL", "Florida", 28.6, -82.4),
            ("GA", "Georgia", 32.7, -83.4), ("HI", "Hawaii", 20.9, -157.0), ("ID", "Idaho", 44.4, -114.6),
            ("IL", "Illinois", 40.0, -89.2), ("IN", "Indiana", 39.9, -86.3), ("IA", "Iowa", 42.1, -93.5),
            ("KS", "Kansas", 38.5, -98.4), ("KY", "Kentucky", 37.5, -85.3), ("LA", "Louisiana", 31.1, -92.0),
            ("ME", "Maine", 45.4, -69.2), ("MD", "Maryland", 39.0, -76.8), ("MA", "Massachusetts", 42.3, -71.8),
            ("MI", "Michigan", 44.3, -85.4), ("MN", "Minnesota", 46.3, -94.3), ("MS", "Mississippi", 32.7, -89.7),
            ("MO", "Missouri", 38.4, -92.5), ("MT", "Montana", 47.0, -109.6), ("NE", "Nebraska", 41.5, -99.8),
            ("NV", "Nevada", 39.3, -116.6), ("NH", "New Hampshire", 43.7, -71.6), ("NJ", "New Jersey", 40.2, -74.7),
            ("NM", "New Mexico", 34.4, -106.1), ("NY", "New York", 42.9, -75.5), ("NC", "North Carolina", 35.6, -79.4),
            ("ND", "North Dakota", 47.4, -100.5), ("OH", "Ohio", 40.3, -82.8), ("OK", "Oklahoma", 35.6, -97.5),
            ("OR", "Oregon", 43.9, -120.6), ("PA", "Pennsylvania", 40.9, -77.8), ("RI", "Rhode Island", 41.7, -71.6),
            ("SC", "South Carolina", 33.9, -80.9), ("SD", "South Dakota", 44.4, -100.2), ("TN", "Tennessee", 35.9, -86.4),
            ("TX", "Texas", 31.5, -99.3), ("UT", "Utah", 39.3, -111.7), ("VT", "Vermont", 44.1, -72.7),
            ("VA", "Virginia", 37.5, -78.9), ("WA", "Washington", 47.4, -120.5), ("WV", "West Virginia", 38.6, -80.6),
            ("WI", "Wisconsin", 44.6, -89.9), ("WY", "Wyoming", 43.0, -107.5),
        };

        // A state's number, 1-50 in the order of the names; 0 = no such state.
        public static int StateIndexOf(string code)
        {
            string c = (code ?? "").Trim();
            if (c.Equals("DC", StringComparison.OrdinalIgnoreCase)) c = "MD";   // DC counts for Maryland
            for (int i = 0; i < StateTable.Length; i++)
                if (StateTable[i].Code.Equals(c, StringComparison.OrdinalIgnoreCase)) return i + 1;
            return 0;
        }

        // The state a QSO counts for, 1-50; 0 = none (not in the USA, or the state is not known).
        public static int StateIndex(CertQso q)
        {
            if (q == null) return 0;
            int e = q.UsEntity != 0 ? q.UsEntity : q.Entity;
            if (e == AlaskaEntity) return StateIndexOf("AK");
            if (e == HawaiiEntity) return StateIndexOf("HI");
            return e == UsaEntity ? StateIndexOf(q.State) : 0;
        }

        // Which of the three a country is, by its number or - when the number is not an ADIF one - by
        // its name. -1 = none of them (never 0, which would mean "not said": see CertQso.UsEntity).
        public static int UsEntityOf(int code, string name)
        {
            if (code == UsaEntity || code == AlaskaEntity || code == HawaiiEntity) return code;
            if (code > 0) return -1;
            string n = (name ?? "").Trim();
            if (n.Equals("Alaska", StringComparison.OrdinalIgnoreCase)) return AlaskaEntity;
            if (n.Equals("Hawaii", StringComparison.OrdinalIgnoreCase)) return HawaiiEntity;
            if (n.StartsWith("United States", StringComparison.OrdinalIgnoreCase)
                || n.Equals("USA", StringComparison.OrdinalIgnoreCase)) return UsaEntity;
            return -1;
        }

        // How many LoTW-confirmed QSOs with the USA have no state: confirmed, and still counted for no
        // state at all. A log that was checked against LoTW before the check saved states is full of
        // them, and one full check puts them right (see StatisticsWindow: "LotwStatesRead").
        public static int ConfirmedUsaWithoutState(IEnumerable<CertQso> qsos)
        {
            int n = 0;
            foreach (var q in qsos ?? Enumerable.Empty<CertQso>())
                if (q != null && q.Lotw && (q.UsEntity != 0 ? q.UsEntity : q.Entity) == UsaEntity && StateIndexOf(q.State) == 0)
                    n++;
            return n;
        }

        public static string StateName(int index) => index >= 1 && index <= StateTable.Length ? StateTable[index - 1].Name : "";
        public static string StateCode(int index) => index >= 1 && index <= StateTable.Length ? StateTable[index - 1].Code : "";
        public static void StateCentre(int index, out double lat, out double lon)
        {
            lat = lon = 0;
            if (index < 1 || index > StateTable.Length) return;
            lat = StateTable[index - 1].Lat; lon = StateTable[index - 1].Lon;
        }

        // ---- the certificate list -------------------------------------------------------------------

        private enum Kind { Any, Mode, Band, Satellite, OneMode }

        private sealed class Spec
        {
            public string Id, Name, Rule, Start, StartText;
            public Kind Kind;
            public CertModeGroup Mode;          // Kind.Mode with one part
            public string[] Bands;              // Kind.Band: one or more parts
            public CertModeGroup[] Modes;       // Kind.Mode with several parts (Trident)
            public bool CurrentOnly, LotwOnly;
            public bool NoCards;                // not even a card the ARRL has granted (Trident)
            public int PointsNeeded;
            public bool States;                 // Worked All States: counts states, 50 needed
            public string ModeName;             // Kind.OneMode: this one mode exactly (RTTY, SSTV)
            // HONOR ROLL: the number needed follows the current DXCC list - all its countries less
            // BelowAll (9 for the Honor Roll, 0 for #1 Honor Roll). -1 = not an Honor Roll award.
            public int BelowAll = -1;
            public string Family;               // the heading it is listed under; null = DXCC or WAS
            public string ListName;             // a shorter name for the narrow list; null = Name
        }

        private const string AnyConf = "LoTW, or a paper QSL once the ARRL has granted it.";  // an unsent card is not counted (2026-12-06)
        private const string LotwConf = "LoTW only.";

        private static List<Spec> Specs()
        {
            var list = new List<Spec>
            {
                new Spec { Id = "DXCC-MIXED", Name = "DXCC Mixed", Kind = Kind.Any, Start = DxccStart, StartText = "15 November 1945",
                           Rule = "100 entities confirmed, any mode. QSOs from 15 November 1945. " + AnyConf },
                new Spec { Id = "DXCC-PHONE", Name = "DXCC Phone", Kind = Kind.Mode, Mode = CertModeGroup.Phone, Start = DxccStart, StartText = "15 November 1945",
                           Rule = "100 entities confirmed on Phone (SSB, AM, FM, digital voice). QSOs from 15 November 1945. " + AnyConf },
                new Spec { Id = "DXCC-CW", Name = "DXCC CW", Kind = Kind.Mode, Mode = CertModeGroup.Cw, Start = CwStart, StartText = "1 January 1975",
                           Rule = "100 entities confirmed on CW. QSOs from 1 January 1975. " + AnyConf },
                new Spec { Id = "DXCC-DIGITAL", Name = "DXCC Digital", Kind = Kind.Mode, Mode = CertModeGroup.Digital, Start = DxccStart, StartText = "15 November 1945",
                           Rule = "100 entities confirmed on digital modes (FT8, FT4, RTTY, PSK and others, not CW). QSOs from 15 November 1945. " + AnyConf },
                new Spec { Id = "DXCC-SAT", Name = "DXCC Satellite", Kind = Kind.Satellite, Start = SatelliteStart, StartText = "1 March 1965",
                           CurrentOnly = true,
                           Rule = "100 entities confirmed through satellites. QSOs from 1 March 1965. Deleted entities do not count. " + AnyConf },
            };
            foreach (string b in DxccBands)
            {
                bool current = b == "13cm" || b == "3cm";   // not in "rule 1 (a-q)", see the top
                list.Add(new Spec
                {
                    Id = "DXCC-" + b.ToUpperInvariant(), Name = "DXCC " + BandLabel(b), Kind = Kind.Band, Bands = new[] { b },
                    Start = DxccStart, StartText = "15 November 1945", CurrentOnly = current,
                    Rule = "100 entities confirmed on " + BandLabel(b) + ". QSOs from 15 November 1945. "
                           + (current ? "Deleted entities do not count. " : "") + AnyConf,
                });
            }
            list.Add(new Spec
            {
                Id = "DXCC-5B", Name = "5-Band DXCC", Kind = Kind.Band, Bands = FiveBands, Start = DxccStart, StartText = "15 November 1945",
                CurrentOnly = true,
                Rule = "100 entities confirmed on each of 80, 40, 20, 15 and 10 m. Deleted entities do not count. " + AnyConf,
            });
            list.Add(new Spec
            {
                Id = "DXCC-10B", Name = "10-Band DXCC", Kind = Kind.Band, Bands = TenBands, Start = DxccStart, StartText = "15 November 1945",
                // The ARRL's 10-Band page does not say whether deleted countries count; his rule
                // (2026-12-08): "use the same rules for the 10 as for the 5" - 5-Band takes current only.
                LotwOnly = true, CurrentOnly = true,
                Rule = "100 entities confirmed on each of 160, 80, 40, 30, 20, 17, 15, 12, 10 and 6 m. Deleted entities do not count. " + LotwConf,
            });
            list.Add(new Spec
            {
                Id = "DXCC-CHAL", Name = "DXCC Challenge", Kind = Kind.Band, Bands = TenBands, Start = DxccStart, StartText = "15 November 1945",
                CurrentOnly = true, PointsNeeded = 1000,
                Rule = "1,000 band-entities on 160 to 6 m (one point for each entity on each band). Deleted entities do not count. " + AnyConf,
            });
            list.Add(new Spec
            {
                Id = "DXCC-TRIDENT", Name = "DXCC Trident", Kind = Kind.Mode,
                Modes = new[] { CertModeGroup.Cw, CertModeGroup.Phone, CertModeGroup.Digital },
                Start = TridentStart, StartText = "1 November 1976", CurrentOnly = true, LotwOnly = true, NoCards = true,
                Rule = "100 current entities confirmed on each of CW, Phone and Digital. QSOs from 1 November 1976. No satellite. LoTW only, no QSL cards.",
            });
            // ---- DXCC Honor Roll (his request, 2026-12-07). arrl.org/dxcc-rules Rule 1(x)/(y) and
            // arrl.org/dxcc-award-information: the Honor Roll is the current DXCC list less 9 (340 less 9 =
            // 331 in December 2026), #1 Honor Roll is every current country; deleted countries do not
            // count; Mixed, Phone, CW and Digital only. Dates, modes and "no satellite" as the basic
            // award of the same mode. ----
            // The four Honor Roll ones first, then the four #1 Honor Roll ones. In the narrow list they
            // go by their mode alone ("Mixed", "#1 Mixed"): the heading above them says Honor Roll.
            foreach (int below in new[] { 9, 0 })
            foreach (var hr in new[]
            {
                new { Id = "MIXED", Word = "Mixed", Kind = Kind.Any, Mode = CertModeGroup.Other, Start = DxccStart, StartText = "15 November 1945", How = "any mode" },
                new { Id = "PHONE", Word = "Phone", Kind = Kind.Mode, Mode = CertModeGroup.Phone, Start = DxccStart, StartText = "15 November 1945", How = "on Phone" },
                new { Id = "CW", Word = "CW", Kind = Kind.Mode, Mode = CertModeGroup.Cw, Start = CwStart, StartText = "1 January 1975", How = "on CW" },
                new { Id = "DIGITAL", Word = "Digital", Kind = Kind.Mode, Mode = CertModeGroup.Digital, Start = DxccStart, StartText = "15 November 1945", How = "on digital modes" },
            })
            {
                bool top = below == 0;
                list.Add(new Spec
                {
                    Id = (top ? "HR1-" : "HR-") + hr.Id, Name = (top ? "#1 Honor Roll " : "Honor Roll ") + hr.Word,
                    ListName = (top ? "#1 " : "") + hr.Word, Kind = hr.Kind, Mode = hr.Mode, Family = "DXCC Honor Roll",
                    Start = hr.Start, StartText = hr.StartText, CurrentOnly = true, BelowAll = below,
                    Rule = (top ? "All {ALL} current entities confirmed " + hr.How + "."
                                : "{N} current entities confirmed " + hr.How + " (all {ALL} current entities less 9).")
                           + " Deleted entities do not count. QSOs from " + hr.StartText + ". " + AnyConf,
                });
            }

            // ---- Worked All States. No start date (Start = "") except Triple Play. ----
            const string all50 = "All 50 states confirmed";
            const string onePlace = " All QSOs made within 50 miles (80 km) of each other.";
            list.Add(new Spec { Id = "WAS-MIXED", Name = "WAS Mixed", Kind = Kind.Any, States = true, Start = "",
                                Rule = all50 + ", any mode." + onePlace + " " + AnyConf });
            list.Add(new Spec { Id = "WAS-PHONE", Name = "WAS Phone", Kind = Kind.Mode, Mode = CertModeGroup.Phone, States = true, Start = "",
                                Rule = all50 + " on Phone (SSB, AM, FM, digital voice)." + onePlace + " " + AnyConf });
            list.Add(new Spec { Id = "WAS-CW", Name = "WAS CW", Kind = Kind.Mode, Mode = CertModeGroup.Cw, States = true, Start = "",
                                Rule = all50 + " on CW." + onePlace + " " + AnyConf });
            list.Add(new Spec { Id = "WAS-DIGITAL", Name = "WAS Digital", Kind = Kind.Mode, Mode = CertModeGroup.Digital, States = true, Start = "",
                                Rule = all50 + " on digital modes (FT8, FT4, RTTY, PSK and others, not CW)." + onePlace + " " + AnyConf });
            list.Add(new Spec { Id = "WAS-RTTY", Name = "WAS RTTY", Kind = Kind.OneMode, ModeName = "RTTY", States = true, Start = "",
                                Rule = all50 + " on RTTY." + onePlace + " " + AnyConf });
            list.Add(new Spec { Id = "WAS-SSTV", Name = "WAS SSTV", Kind = Kind.OneMode, ModeName = "SSTV", States = true, Start = "",
                                Rule = all50 + " on SSTV." + onePlace + " " + AnyConf });
            list.Add(new Spec { Id = "WAS-SAT", Name = "WAS Satellite", Kind = Kind.Satellite, States = true, Start = "",
                                Rule = all50 + " through satellites." + onePlace + " " + AnyConf });
            foreach (string b in WasBands)
                list.Add(new Spec
                {
                    Id = "WAS-" + b.ToUpperInvariant(), Name = "WAS " + BandLabel(b), Kind = Kind.Band, Bands = new[] { b },
                    States = true, Start = "", Rule = all50 + " on " + BandLabel(b) + "." + onePlace + " " + AnyConf,
                });
            list.Add(new Spec
            {
                Id = "WAS-5B", Name = "5-Band WAS", Kind = Kind.Band, Bands = FiveBands, States = true, Start = "",
                Rule = all50 + " on each of 80, 40, 20, 15 and 10 m." + onePlace + " " + AnyConf,
            });
            list.Add(new Spec
            {
                Id = "WAS-TRIPLE", Name = "Triple Play WAS", Kind = Kind.Mode,
                Modes = new[] { CertModeGroup.Cw, CertModeGroup.Phone, CertModeGroup.Digital },
                States = true, Start = TriplePlayStart, StartText = "1 January 2009", LotwOnly = true,
                Rule = all50 + " on each of CW, Phone and Digital. QSOs from 1 January 2009." + onePlace + " " + LotwConf,
            });
            return list;
        }

        private static string ModeLabel(CertModeGroup g)
            => g == CertModeGroup.Cw ? "CW" : g == CertModeGroup.Phone ? "Phone" : "Digital";

        // The countries on the current DXCC list (December 2026, arrl.org). Used when the window cannot
        // count them itself (no Club Log file); the Honor Roll's number follows it.
        public const int CurrentDxccCountries = 340;

        // homeName: the log's own country, for the note about QSOs made somewhere else.
        // currentCountries: the countries on the current DXCC list, for the Honor Roll's number.
        public static List<CertResult> Evaluate(IEnumerable<CertQso> qsos, string homeName, int currentCountries = CurrentDxccCountries)
        {
            var all = (qsos ?? Enumerable.Empty<CertQso>()).Where(q => q != null && q.Entity != 0).ToList();
            if (currentCountries <= 100) currentCountries = CurrentDxccCountries;
            var place = WasPlaces(all, out string main);
            return Specs().Select(s => Evaluate(s, all, homeName, currentCountries, place, main)).ToList();
        }

        internal enum Place { Near, Far, NotKnown }

        // WAS RULE 4: where each QSO was made, against the log's main place (see the top).
        public const double WasRadiusKm = 35;
        internal static Dictionary<CertQso, Place> WasPlaces(List<CertQso> qsos, out string main)
        {
            var known = qsos.Select(q => (q.MyLocator ?? "").Trim().ToUpperInvariant())
                            .Where(l => l.Length >= 6 && HolyParser.MaidenheadLocator.IsValidLocator(l)).ToList();
            main = known.GroupBy(l => l.Substring(0, 6)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
                        .Select(g => g.Key).FirstOrDefault();
            var place = new Dictionary<CertQso, Place>();
            var distance = new Dictionary<string, double>();
            foreach (var q in qsos)
            {
                string l = (q.MyLocator ?? "").Trim().ToUpperInvariant();
                if (main == null || l.Length < 6 || !HolyParser.MaidenheadLocator.IsValidLocator(l)) { place[q] = Place.NotKnown; continue; }
                if (!distance.TryGetValue(l, out double km))
                {
                    try { km = HolyParser.MaidenheadLocator.Distance(main, l); }
                    catch (Exception) { km = double.NaN; }
                    distance[l] = km;
                }
                place[q] = double.IsNaN(km) ? Place.NotKnown : km <= WasRadiusKm ? Place.Near : Place.Far;
            }
            return place;
        }

        private static CertResult Evaluate(Spec s, List<CertQso> qsos, string homeName, int currentCountries,
                                           Dictionary<CertQso, Place> place, string mainPlace)
        {
            int needed = s.States ? StateCount : s.BelowAll >= 0 ? currentCountries - s.BelowAll : 100;
            string rule = s.Rule.Replace("{N}", needed.ToString()).Replace("{ALL}", currentCountries.ToString());
            var r = new CertResult { Id = s.Id, Name = s.Name, ListName = s.ListName ?? s.Name, Rule = rule, PointsNeeded = s.PointsNeeded,
                                     States = s.States, LotwOnly = s.LotwOnly, Family = s.Family ?? (s.States ? "WAS" : "DXCC") };
            var parts = new Dictionary<string, CertPart>();
            r.Satellite = s.Kind == Kind.Satellite;
            r.FirstDay = s.Start;
            if (s.Bands != null)
                foreach (string b in s.Bands) parts[b] = new CertPart { Label = BandLabel(b), Needed = needed, Band = b };
            else if (s.Modes != null)
                foreach (var m in s.Modes) parts[m.ToString()] = new CertPart { Label = ModeLabel(m), Needed = needed, ModeGroup = m };
            else
                parts[""] = new CertPart
                {
                    Label = s.Name, Needed = needed,
                    ModeGroup = s.Kind == Kind.Mode ? s.Mode : (CertModeGroup?)null,
                    ModeName = s.Kind == Kind.OneMode ? s.ModeName : null,
                };
            if (s.PointsNeeded > 0)
                foreach (var p in parts.Values) p.Needed = 0;   // no minimum per band (Challenge)

            int early = 0, sat = 0, abroad = 0, deleted = 0, otherMode = 0, noDate = 0, sixty = 0, relay = 0, notLand = 0;
            int internet = 0, far = 0, noPlace = 0;

            foreach (var q in qsos)
            {
                // What the QSO counts as: a country, or for WAS a state. A QSO that is no state at all
                // (another country, or the USA with no state saved) is simply not part of a WAS award.
                int unit = r.UnitOf(q);
                if (unit == 0) continue;
                if (q.CountryGone) continue;   // a deleted country, worked after it had ended: counts nowhere

                // 60 m never counts, for DXCC (Rule 6) or for WAS.
                if (q.Band == "60") { sixty++; continue; }
                // Repeaters (DXCC Rule 6, WAS rule 6) and ships or aircraft (DXCC Rule 8, WAS rule 6).
                if (q.Repeater) { relay++; continue; }
                if (q.Internet) { internet++; continue; }
                if (q.ShipOrAir) { notLand++; continue; }

                // Which part this QSO belongs to, by band or mode alone.
                string key;
                CertModeGroup group = ModeGroupOf(q.Mode, s.States);
                switch (s.Kind)
                {
                    case Kind.Band:
                        key = q.Band != null && parts.ContainsKey(q.Band) ? q.Band : null;
                        break;
                    case Kind.Mode:
                        if (group == CertModeGroup.Other) { otherMode++; continue; }
                        key = s.Modes != null ? (parts.ContainsKey(group.ToString()) ? group.ToString() : null)
                                              : (group == s.Mode ? "" : null);
                        break;
                    case Kind.OneMode:
                        key = string.Equals((q.Mode ?? "").Trim(), s.ModeName, StringComparison.OrdinalIgnoreCase) ? "" : null;
                        break;
                    default:
                        // Mixed and Satellite: any band. A QSO with no band at all cannot be checked.
                        key = q.Band != null || q.Satellite ? "" : null;
                        break;
                }
                if (key == null) continue;

                if (s.Kind == Kind.Satellite) { if (!q.Satellite) continue; }
                else if (q.Satellite) { sat++; continue; }

                if (s.States)
                {
                    // WAS rule 4: within 50 miles (see the top).
                    Place where = place.TryGetValue(q, out Place p0) ? p0 : Place.NotKnown;
                    if (where == Place.Far) { far++; continue; }
                    if (where == Place.NotKnown)
                    {
                        if (!q.FromHome) { abroad++; continue; }
                        noPlace++;
                    }
                }
                else if (!q.FromHome) { abroad++; continue; }
                // An award with no start date (WAS) does not need the QSO's date at all.
                if (s.Start.Length > 0)
                {
                    if (string.IsNullOrEmpty(q.Date) || q.Date.Length < 8) { noDate++; continue; }
                    if (string.CompareOrdinal(q.Date, s.Start) < 0) { early++; continue; }
                }
                if (s.CurrentOnly && q.DeletedEntity) { deleted++; continue; }

                var part = parts[key];
                // "Granted" is the ARRL's DXCC credit: it says nothing for WAS.
                bool granted = q.Granted && !s.States && !s.NoCards;
                // CONFIRMED = LoTW or the ARRL's credit, on every certificate (his rule, 2026-12-06). A paper
                // card the ARRL has not seen yet is not a confirmation: it shows in the Paper column, and the
                // report says which cards to send.
                bool confirmed = q.Lotw || granted;
                if (q.Granted && !s.States && (!s.NoCards || q.Lotw)) part.GrantedUnits.Add(unit);
                part.Qsos[unit] = part.QsosOf(unit) + 1;
                part.CountedList.Add(q);
                if (confirmed) part.ConfirmedQsos[unit] = part.ConfirmedQsosOf(unit) + 1;
                if (q.Paper) { part.PaperQsos[unit] = part.PaperQsosOf(unit) + 1; part.PaperList.Add(q); }
                if (q.Lotw || granted)
                {
                    part.ByLotwOrArrl.Add(unit);
                    part.LotwQsos[unit] = part.LotwQsosOf(unit) + 1;
                    part.LotwList.Add(q);
                }
                // A card worth sending: not for the LoTW-only awards, where a card never counts.
                if (q.Paper && !s.LotwOnly
                    && (!part.PaperCard.TryGetValue(unit, out CertQso had) || string.CompareOrdinal(q.Date ?? "", had.Date ?? "") < 0))
                    part.PaperCard[unit] = q;
                if (confirmed) part.Confirmed.Add(unit);
                if (confirmed) part.ConfirmedList.Add(q);
                else
                {
                    part.WorkedNotConfirmed.Add(unit);
                    if (s.LotwOnly && q.Paper) part.PaperOnly.Add(unit);
                }
            }

            foreach (var p in parts.Values)
            {
                p.WorkedNotConfirmed.ExceptWith(p.Confirmed);
                p.PaperOnly.ExceptWith(p.Confirmed);
                p.CardsToSend = p.PaperCard.Where(kv => !p.ByLotwOrArrl.Contains(kv.Key)).Select(kv => kv.Value).ToList();
                r.Parts.Add(p);
            }

            // ONLY THE CARDS THAT ARE A MUST (his rule, 2026-12-06): a card is worth sending only where the
            // target is not reached without it. A band that already has enough by LoTW and ARRL credit alone
            // needs none of its paper cards (5-Band: 40 m had 137 without them, 100 needed). The Challenge
            // counts band-points over all bands, so it is the total that decides there.
            if (s.PointsNeeded > 0)
            {
                if (r.Parts.Sum(p => p.ByLotwOrArrl.Count) >= s.PointsNeeded)
                    foreach (var p in r.Parts) p.CardsToSend.Clear();
            }
            else
            {
                foreach (var p in r.Parts)
                    if (p.ByLotwOrArrl.Count >= p.Needed) p.CardsToSend.Clear();
            }

            r.Qualifies = s.PointsNeeded > 0 ? r.Points >= s.PointsNeeded : r.Parts.All(p => p.Done);

            // What was left out, so the numbers above can be believed.
            if (early > 0) r.Notes.Add(Qsos(early) + " from before " + s.StartText + " " + DoNot(early) + " count.");
            if (sat > 0) r.Notes.Add(Qsos(sat) + " through a satellite " + DoNot(sat) + " count here (" + (sat == 1 ? "it counts" : "they count") + " for " + (s.States ? "WAS" : "DXCC") + " Satellite).");
            if (abroad > 0) r.Notes.Add(s.States
                ? Qsos(abroad) + " made from another entity, with no My Locator, " + DoNot(abroad) + " count. "
                  + "All QSOs must be made within 50 miles (80 km) of each other."
                : Qsos(abroad) + " made from another entity " + DoNot(abroad) + " count. "
                  + "All QSOs must be made from " + (string.IsNullOrEmpty(homeName) ? "one entity" : homeName) + ".");
            if (deleted > 0) r.Notes.Add(Qsos(deleted) + " with deleted entities " + DoNot(deleted) + " count for this award.");
            if (otherMode > 0 && s.Kind == Kind.Mode)
                r.Notes.Add(Qsos(otherMode) + (s.States ? " in SSTV, ATV or FAX" : " in ATV or FAX") + ", or with no mode, " + IsNot(otherMode) + " counted: "
                            + "the ARRL rules do not say if those are " + (s.States ? "voice or digital." : "Phone or Digital."));
            if (relay > 0) r.Notes.Add(Qsos(relay) + " through a repeater " + DoNot(relay) + " count.");
            if (internet > 0) r.Notes.Add(Qsos(internet) + " over the Internet (EchoLink, IRLP) " + DoNot(internet) + " count.");
            if (far > 0) r.Notes.Add(Qsos(far) + " made more than " + WasRadiusKm + " km from " + mainPlace + " " + DoNot(far)
                                     + " count. All QSOs must be made within 50 miles (80 km) of each other.");
            if (noPlace > 0) r.Notes.Add(Qsos(noPlace) + " with no My Locator " + (noPlace == 1 ? "was" : "were")
                                           + " counted, but where " + (noPlace == 1 ? "it was" : "they were")
                                           + " made from could not be checked (all QSOs within 50 miles of each other).");
            if (notLand > 0) r.Notes.Add(Qsos(notLand) + " with a ship or an aircraft (/MM, /AM) " + DoNot(notLand) + " count.");
            if (noDate > 0) r.Notes.Add(Qsos(noDate) + " with no date " + IsNot(noDate) + " counted.");
            if (sixty > 0 && (s.Kind == Kind.Any || s.Kind == Kind.Mode)) r.Notes.Add(Qsos(sixty) + " on 60 m " + DoNot(sixty) + " count for " + (s.States ? "WAS" : "DXCC") + ".");
            int paperOnly = r.Parts.Sum(p => p.PaperOnly.Count);
            if (paperOnly > 0)
                r.Notes.Add((r.Parts.Count == 1 ? "" : "Altogether ") + (s.States ? StatesAre(paperOnly) : EntitiesAre(paperOnly))
                            + " confirmed by paper card only: this award takes LoTW only.");
            r.TakesDeleted = !s.CurrentOnly && !s.States;
            if (r.TakesDeleted)
            {
                var deletedOnes = new HashSet<int>(qsos.Where(q => q.DeletedEntity).Select(q => q.Entity));
                r.DeletedConfirmed = r.Parts.Sum(p => p.Confirmed.Count(deletedOnes.Contains));
            }
            return r;
        }

        internal static string Qsos(int n) => n == 1 ? "1 QSO" : n.ToString("N0") + " QSOs";
        internal static string DoNot(int n) => n == 1 ? "does not" : "do not";
        private static string IsNot(int n) => n == 1 ? "is not" : "are not";
        private static string EntitiesAre(int n) => n == 1 ? "1 entity is" : n + " entities are";
        private static string StatesAre(int n) => n == 1 ? "1 state is" : n + " states are";
    }
}
