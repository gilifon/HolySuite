using System;
using System.Collections.Generic;
using System.Linq;
using DXCCManager;
using Newtonsoft.Json;

namespace HolyLogger
{
    // THE CERTIFICATES THE CLUSTER WATCHES FOR (his idea, 2026-12-08: "add the group of countries that
    // the user shall work as an alert in the cluster ... the cluster may show 'needed for <the name of
    // the certificate>'").
    //
    // A certificate report has a tick, "Alert me in the cluster". For every ticked certificate the
    // Statistics window saves, per log, what it still needs: for each band (or mode) still short of its
    // target, the countries not confirmed there yet. Worked but not confirmed ones ring too (his rule,
    // 2026-12-08: another QSO with that country may be the one that sends the QSL). The cluster then
    // puts a green frame round the callsign of a spot that one of them needs, names the certificate
    // when pointed at, and rings.
    //
    // The list is made when the Statistics window counts the certificates. A new QSO does not take a
    // country off it: only a confirmation does, at the next count.
    // WAS is not watched (a spot does not say its state), and neither is Satellite (nor its QSOs).
    //
    // ZONES (eQSL eZ40; his rule, 2026-12-08: "only one zone ... do not fool him"): a spot counts for a
    // zone only when its callsign says the zone for sure - a plain home call (no stroke) of a country
    // that lies wholly in one CQ zone, and not a call Club Log lists in a zone of its own. The
    // countries in more than one zone, from CQ's own WAZ zone list (cqww.com/cq_waz_list.htm, "correct
    // as of April 1, 2018") and Club Log's prefix records (checked 2026-12-08): Canada (1-5),
    // Antarctica, Asiatic Russia (16-19, 23), European Russia (16-18), Australia (29, 30), Italy (15;
    // IG9/IH9 in 33), USA (3-5), China (23, 24) and Yemen (21; Socotra in 37).
    //
    // EVERY CERTIFICATE (his rule, 2026-12-08: "make sure the alert ability ... is in all certificates"),
    // as far as a spot can tell for sure:
    // - continents: by the spot's country (QRZ: the ARRL's list, so not Turkey or the Maldives; eQSL:
    //   its own fixed cases);
    // - US states, US counties, grid squares: Alaska and Hawaii by the country; the rest by the
    //   station's home on its QRZ record (SpotHome, his idea) - only for a callsign with no stroke,
    //   since /P, /M and the like may be away from home;
    // - QRZ's 250th Anniversary: a US station not confirmed on that band, while 2026 lasts.
    // No alert where a spot cannot tell: Satellite (a spot does not say it is through a satellite),
    // and the awards any QSO counts for (QRZ's 25 and 30 QSOs, 12 Days) - every spot would ring.
    public static class CertificateWatch
    {
        private const string TickedKey = "CertClusterWatch";    // the ticked certificates' Ids
        private const string NeedsKey = "CertClusterNeeds";     // what they still need (JSON)
        private const string NamesKey = "CertClusterNames";     // the ticked certificates' names (JSON), for the Alerts window

        public sealed class Need
        {
            public string Id;                   // the certificate's Id
            public string Name;                 // the certificate's name, as the cluster says it
            public string Band;                 // null = any band
            public CertModeGroup? ModeGroup;    // null = any mode
            public string ModeName;             // one mode by name, or null
            public string NotMode;              // a mode of the group that does not count, or null
            public bool SixtyCounts;            // eQSL: 60 m counts
            public HashSet<string> Countries = new HashSet<string>();   // keys, see CountryKey
            public HashSet<int> Zones = new HashSet<int>();             // CQ zones (eZ40, WAZ)
            // Every other kind (see the top). Kind null = Countries and Zones above, as saved before.
            public string Kind;                                         // "Continent", "State", "County", "Grid", "Station"
            public bool ArrlContinents;                                 // QRZ: continents by the ARRL's list; else eQSL's
            public HashSet<string> Wanted = new HashSet<string>();      // continents and states still needed ("EU", "CA")
            public HashSet<string> Have = new HashSet<string>();        // counties, grid squares, stations already confirmed
            public string Start, End;                                   // Station: the award's days (yyyyMMdd, End not included)

            public bool Takes(string band, string mode)
                => new CertPart { Band = Band, ModeGroup = ModeGroup, ModeName = ModeName, NotMode = NotMode, SixtyCounts = SixtyCounts }.Takes(band, mode);
        }

        // Raised (on the caller's thread) when the list changes: the cluster marks its spots again.
        public static event Action Changed;

        // Raised (on a worker thread) when a spotted station's QRZ record came (SpotHome): the cluster
        // marks its spots again, and rings for one that is needed now and still fresh.
        public static event Action<string> LookedUp;

        static CertificateWatch()
        {
            SpotHome.Found += call => LookedUp?.Invoke(call);
        }

        // One spot, as the needs ask about it: its country, and - only when a need asks - the
        // station's home from QRZ.
        private sealed class Spot
        {
            public readonly string Call, Band;
            public readonly DXCC Dxcc;
            public readonly int Entity;
            private bool _homeAsked;
            private SpotHome.Info _home;

            public Spot(string call, string band, DXCC country = null)
            {
                Call = (call ?? "").Trim().ToUpperInvariant();
                Band = band;
                Dxcc = country ?? CountryLookup.Shared.Resolve(Call);
                Entity = Dxcc == null ? 0 : Dxcc.DxccCode;
                if (Dxcc != null && Entity <= 0)
                {
                    try { Entity = CountryLookup.Shared.EntityCodeForCountry(Dxcc.Name); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); Entity = 0; }
                }
            }

            // The station's QRZ record, or null: not for a stroke call, and not yet when it is still
            // being asked for (the cluster is told when it comes).
            public SpotHome.Info Home()
            {
                if (_homeAsked) return _home;
                _homeAsked = true;
                if (Call.Contains("/")) return null;
                if (SpotHome.TryGet(Call, out _home)) return _home;
                SpotHome.Request(Call);
                return null;
            }

            public bool InUsa => Entity == ArrlCertificates.UsaEntity || Entity == ArrlCertificates.AlaskaEntity
                                 || Entity == ArrlCertificates.HawaiiEntity;

            // The state for sure: Alaska and Hawaii by the country, the rest from QRZ. "" = not known.
            public string State()
            {
                if (Entity == ArrlCertificates.AlaskaEntity) return "AK";
                if (Entity == ArrlCertificates.HawaiiEntity) return "HI";
                if (Entity != ArrlCertificates.UsaEntity) return "";
                return ArrlCertificates.StateCode(ArrlCertificates.StateIndexOf(Home()?.State));   // DC counts as MD
            }
        }

        // The USA state a spotted station is in, "TX", or "" while it is not known: Alaska and Hawaii by
        // the callsign, the rest by its home on QRZ (asked for in the background; LookedUp says when it
        // came). For the Alerts window's "Alert on USA State".
        public static string StateOf(string callsign) => new Spot(callsign, null).State();

        // The state to show after a spotted USA callsign in the cluster, "TX", or "" while it is not known
        // (his request, 2026-12-14). As StateOf, but the entity is given - this is asked for every row at every
        // refresh - and DC is shown as DC: counting it as Maryland is a rule of the awards only.
        public static string StateToShow(string callsign, int entity)
        {
            if (entity == ArrlCertificates.AlaskaEntity) return "AK";
            if (entity == ArrlCertificates.HawaiiEntity) return "HI";
            if (entity != ArrlCertificates.UsaEntity) return "";
            string call = (callsign ?? "").Trim();
            if (call.Length == 0 || call.Contains("/")) return "";   // a stroke call may be away from home
            SpotHome.Info home;
            if (!SpotHome.TryGet(call, out home)) { SpotHome.Request(call); return ""; }
            string state = (home?.State ?? "").Trim().ToUpperInvariant();
            return ArrlCertificates.StateIndexOf(state) == 0 ? "" : state;
        }

        // Does this need want this spot? (The band and mode are asked before.)
        private static bool Needs(Need n, string countryKey, int zone, Spot spot)
        {
            switch (n.Kind)
            {
                case null:
                    return n.Countries.Contains(countryKey) || (zone > 0 && n.Zones != null && n.Zones.Contains(zone));
                case "Continent":
                {
                    if (spot.Dxcc == null) return false;
                    string c = n.ArrlContinents ? QrzCertificates.ArrlContinent(spot.Entity)
                                                : EqslCertificates.WacContinent(spot.Dxcc.Continent, spot.Dxcc.Name, spot.Call);
                    return !string.IsNullOrEmpty(c) && n.Wanted.Contains(c);
                }
                case "State":
                {
                    string st = spot.State();
                    return st.Length > 0 && n.Wanted.Contains(st);
                }
                case "County":
                {
                    if (!spot.InUsa) return false;
                    var home = spot.Home();
                    string st = spot.State();
                    string county = home == null || st.Length == 0 ? null : QrzCertificates.CountyKey(st, home.County);
                    return county != null && !n.Have.Contains(county);
                }
                case "Grid":
                {
                    string g = (spot.Home()?.Grid ?? "").Trim().ToUpperInvariant();
                    if (g.Length < 4 || g.StartsWith("AA00") || !HolyParser.MaidenheadLocator.IsValidLocator(g.Substring(0, 4))) return false;
                    return !n.Have.Contains(g.Substring(0, 4));
                }
                case "Station":
                {
                    string today = DateTime.UtcNow.ToString("yyyyMMdd");
                    if (n.Start != null && string.CompareOrdinal(today, n.Start) < 0) return false;
                    if (n.End != null && string.CompareOrdinal(today, n.End) >= 0) return false;
                    if (!QrzCertificates.IsUsa250Entity(spot.Entity)) return false;
                    string key = QrzCertificates.StationKey(spot.Call, spot.Band);
                    return key != null && !n.Have.Contains(key);
                }
                default:
                    return false;
            }
        }

        private static readonly object Gate = new object();
        private static List<Need> _needs = new List<Need>();
        private static long _loadedFor = long.MinValue;

        // ---- the tick ----

        // Every certificate a spot can tell about for sure (see the top).
        public static bool CanWatch(CertResult r) => r != null && WhyNot(r) == null;

        // Why a certificate has no cluster alert, in a few words for the report; null = it has one.
        public static string WhyNot(CertResult r)
        {
            if (r == null) return "";
            if (r.Satellite) return "No cluster alert here: a spot does not say if a QSO is through a satellite.";
            if (r.Eme) return "No cluster alert here: a spot does not say if a QSO is by moonbounce.";
            if (r.Unit == CertUnit.Qso || r.Unit == CertUnit.Day) return "No cluster alert here: any QSO counts, so every spot would ring.";
            return null;
        }

        // The words for the report's alert button: what will ring.
        public static string Tip(CertResult r)
        {
            const string frame = " gets a green frame round its callsign in the cluster, and rings.";
            const string byQrz = " The place is the station's home on its QRZ page (QRZ subscription needed); calls with a / are left out.";
            switch (r.Unit)
            {
                case CertUnit.Zone: return "A spot from a zone not confirmed yet for this certificate" + frame + " Only for " + (r.SaysCountry ? "countries" : "entities") + " that lie in one zone.";
                case CertUnit.Continent: return "A spot from a continent not confirmed yet for this certificate" + frame;
                case CertUnit.State: return "A spot from a state not confirmed yet for this certificate" + frame + byQrz;
                case CertUnit.County: return "A spot from a US county not confirmed yet for this certificate" + frame + byQrz;
                case CertUnit.Grid: return "A spot from a grid square not confirmed yet for this certificate" + frame + byQrz;
                case CertUnit.Station: return "A spot of a US station not confirmed yet on that band" + frame;
                default: return "A spot of " + (r.SaysCountry ? "a country" : "an entity") + " not confirmed yet for this certificate" + frame;
            }
        }

        // The countries in more than one CQ zone, by DXCC number (see the top).
        private static readonly HashSet<int> ManyZones = new HashSet<int> { 1, 13, 15, 54, 150, 248, 291, 318, 492 };

        public static HashSet<string> Ticked(long logId)
        {
            string saved = State(logId, TickedKey);
            return new HashSet<string>(saved.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()));
        }

        public static void SetTicked(long logId, string id, bool on)
        {
            var ids = Ticked(logId);
            if (on) ids.Add(id); else ids.Remove(id);
            State(logId, TickedKey, string.Join(",", ids));
        }

        // ---- the list, made by the Statistics window ----

        // results: the certificates as counted. current: the countries that exist today (only those can
        // be worked). keyOf: a country's key (see CountryKey).
        public static void Save(long logId, List<CertResult> results, IEnumerable<int> current, Func<int, string> keyOf)
        {
            var ticked = Ticked(logId);
            var needs = new List<Need>();
            var all = current.ToList();
            var names = results.Where(x => ticked.Contains(x.Id) && CanWatch(x)).ToDictionary(x => x.Id, x => x.Name);
            State(logId, NamesKey, names.Count == 0 ? "" : JsonConvert.SerializeObject(names));
            foreach (var r in results.Where(x => ticked.Contains(x.Id) && CanWatch(x) && !x.Qualifies))
            {
                var open = r.IsPoints ? r.Parts : r.Parts.Where(p => !p.Done).ToList();
                foreach (var p in open)
                {
                    var need = new Need { Id = r.Id, Name = r.Name, Band = p.Band, ModeGroup = p.ModeGroup, ModeName = p.ModeName, NotMode = p.NotMode,
                                         SixtyCounts = p.SixtyCounts };
                    switch (r.Unit)
                    {
                        case CertUnit.Zone:
                            for (int z = 1; z <= EqslCertificates.ZoneCount; z++)
                                if (!p.Confirmed.Contains(z)) need.Zones.Add(z);
                            break;
                        case CertUnit.Continent:
                            need.Kind = "Continent";
                            need.ArrlContinents = r.IsQrz;
                            foreach (int c in r.AllowedUnits ?? Enumerable.Range(1, EqslCertificates.ContinentCount))
                                if (!p.Confirmed.Contains(c)) need.Wanted.Add(EqslCertificates.ContinentCode(c));
                            break;
                        case CertUnit.State:
                            need.Kind = "State";
                            for (int s = 1; s <= ArrlCertificates.StateCount; s++)
                                if (!p.Confirmed.Contains(s)) need.Wanted.Add(ArrlCertificates.StateCode(s));
                            break;
                        case CertUnit.County:
                        case CertUnit.Grid:
                        case CertUnit.Station:
                            need.Kind = r.Unit.ToString();
                            need.Start = r.WindowStart;
                            need.End = r.WindowEnd;
                            foreach (int u in p.Confirmed)
                                if (r.UnitNames != null && r.UnitNames.TryGetValue(u, out string n)) need.Have.Add(n);
                            break;
                        default:
                            foreach (int code in all)
                                if (!p.Confirmed.Contains(code) && (r.AllowedUnits == null || r.AllowedUnits.Contains(code)))
                                {
                                    string key = keyOf(code);
                                    if (key != null) need.Countries.Add(key);
                                }
                            break;
                    }
                    if (need.Countries.Count > 0 || need.Zones.Count > 0 || need.Wanted.Count > 0 || need.Kind == "County"
                        || need.Kind == "Grid" || need.Kind == "Station")
                        needs.Add(need);
                }
            }
            State(logId, NeedsKey, needs.Count == 0 ? "" : JsonConvert.SerializeObject(needs));
            lock (Gate) { _needs = needs; _loadedFor = logId; }
            Changed?.Invoke();
        }

        // ---- the cluster's Alerts window ----

        // The ticked certificates, Id and name, in name order.
        public static List<KeyValuePair<string, string>> Watched(long logId)
        {
            var names = new Dictionary<string, string>();
            try
            {
                string json = State(logId, NamesKey);
                if (json.Length > 0) names = JsonConvert.DeserializeObject<Dictionary<string, string>>(json) ?? names;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return Ticked(logId)
                .Select(id => new KeyValuePair<string, string>(id, names.TryGetValue(id, out string n) ? n : id))
                .OrderBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // Removed in the Alerts window: off, so the report shows it off next time.
        public static void Stop(long logId, string id)
        {
            SetTicked(logId, id, false);
            List<Need> needs = logId == ActiveLogId() ? Current() : LoadNeeds(logId);
            string name = null;
            try
            {
                string json = State(logId, NamesKey);
                if (json.Length > 0) JsonConvert.DeserializeObject<Dictionary<string, string>>(json)?.TryGetValue(id, out name);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            List<Need> kept;
            lock (Gate) kept = needs.Where(n => n.Id != null ? n.Id != id : n.Name != name).ToList();
            State(logId, NeedsKey, kept.Count == 0 ? "" : JsonConvert.SerializeObject(kept));
            lock (Gate) { if (_loadedFor == logId) _needs = kept; }
            Changed?.Invoke();
        }

        public static long ActiveLogId()
        {
            try { return DataAccess.GetInstance()?.ActiveLogId ?? 0; }
            catch (Exception swallowed) { Log.Swallow(swallowed); return 0; }
        }

        // ---- the cluster's questions ----

        // Why a spot is needed, or null: "Lithuania is not confirmed in CW, needed for DXCC CW." - a line for
        // each thing not confirmed. It says WHAT is not confirmed (his question, 2026-12-14): "Needed for DXCC CW"
        // alone read as if the STATION were needed, though he had it in the log twice, not confirmed.
        public static string NeededFor(string callsign, string bandText, string mode, DXCC country = null)
        {
            try
            {
                List<Need> needs = Current();
                if (needs.Count == 0 || string.IsNullOrWhiteSpace(callsign)) return null;
                if (country == null) country = CountryLookup.Shared.Resolve(callsign.Trim());
                string key = CountryKey(callsign, country);
                if (key == null) return null;
                int zone = ZoneForSure(callsign, country);
                string band = SpotBand(bandText);
                var spot = new Spot(callsign, band, country);
                return ReasonText(needs.Where(n => n.Takes(band, mode) && Needs(n, key, zone, spot))
                                       .Select(n => new KeyValuePair<string, string>(WhatOf(n, key, zone, spot) + HowOf(n), n.Name)));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // Each pair: what is not confirmed ("Lithuania is not confirmed in CW"), and the certificate's name.
        // "needed for ..." starts a row of its own (his request, 2026-12-14): on the QRZ card it broke after "for".
        internal static string ReasonText(IEnumerable<KeyValuePair<string, string>> reasons)
        {
            var lines = reasons.GroupBy(r => r.Key)
                               .Select(g => g.Key + "," + Environment.NewLine + "needed for " + string.Join(", ", g.Select(r => r.Value).Distinct()) + ".").ToList();
            return lines.Count == 0 ? null : string.Join(Environment.NewLine, lines);
        }

        // What this need still lacks, that the spot would give. Asked only after Needs said yes.
        private static string WhatOf(Need n, string countryKey, int zone, Spot spot)
        {
            switch (n.Kind)
            {
                case "Continent":
                {
                    string c = n.ArrlContinents ? QrzCertificates.ArrlContinent(spot.Entity)
                                                : EqslCertificates.WacContinent(spot.Dxcc.Continent, spot.Dxcc.Name, spot.Call);
                    for (int i = 1; i <= EqslCertificates.ContinentCount; i++)
                        if (EqslCertificates.ContinentCode(i) == c) return EqslCertificates.ContinentName(i);
                    return c;
                }
                case "State": return ArrlCertificates.StateName(ArrlCertificates.StateIndexOf(spot.State()));
                case "County": return "The county " + QrzCertificates.CountyKey(spot.State(), spot.Home()?.County);
                case "Grid": return "Grid square " + spot.Home().Grid.Trim().ToUpperInvariant().Substring(0, 4);
                case "Station": return spot.Call;
                default: return n.Countries.Contains(countryKey) ? spot.Dxcc?.Name ?? "This entity" : "CQ zone " + zone;
            }
        }

        // " is not confirmed", and on which band or in which mode when the certificate asks for one.
        internal static string HowOf(Need n)
        {
            string mode = n.ModeName != null ? " in " + n.ModeName
                        : n.ModeGroup == CertModeGroup.Cw ? " in CW"
                        : n.ModeGroup == CertModeGroup.Phone ? " in voice"
                        : n.ModeGroup == CertModeGroup.Digital ? " in digital" : "";
            string band = n.Band == null ? n.Kind == "Station" ? " on this band" : ""
                        : " on " + (n.Band.EndsWith("cm") ? n.Band.Replace("cm", " cm") : n.Band + " m");
            return " is not confirmed" + mode + band;
        }

        // A country's key: "c" and its DXCC number, or "n" and its name when there is no number (no
        // Club Log file). The Statistics window and the cluster both key by this.
        public static string KeyOf(int code, string name)
        {
            if (code > 0) return "c" + code;
            return string.IsNullOrWhiteSpace(name) ? null : "n" + name.Trim().ToUpperInvariant();
        }

        private static string CountryKey(string callsign, DXCC country)
        {
            DXCC d = country;
            if (d == null || !d.IsDxccEntity) return null;
            int code = d.DxccCode;
            if (code <= 0)
            {
                try { code = CountryLookup.Shared.EntityCodeForCountry(d.Name); }
                catch (Exception swallowed) { Log.Swallow(swallowed); code = 0; }
            }
            return KeyOf(code, d.Name);
        }

        // The CQ zone a callsign is in for sure, or 0 (see the top).
        public static int ZoneForSure(string callsign, DXCC country = null)
        {
            string call = (callsign ?? "").Trim();
            if (call.Length == 0 || call.Contains("/")) return 0;
            DXCC d = country ?? CountryLookup.Shared.Resolve(call);
            if (d == null || !d.IsDxccEntity) return 0;
            int code = d.DxccCode;
            if (code <= 0)
            {
                try { code = CountryLookup.Shared.EntityCodeForCountry(d.Name); }
                catch (Exception swallowed) { Log.Swallow(swallowed); code = 0; }
            }
            if (code <= 0 || ManyZones.Contains(code)) return 0;
            if (CountryLookup.Shared.HasZoneException(call)) return 0;
            return d.CqZone >= 1 && d.CqZone <= EqslCertificates.ZoneCount ? d.CqZone : 0;
        }

        // "20m", "20", "70CM", "VHF" -> "20", "70cm", "2": the band as the certificates write it.
        internal static string SpotBand(string bandText)
        {
            string b = (bandText ?? "").Trim().ToUpperInvariant();
            if (b.Length == 0) return null;
            if (b == "VHF") return "2";                    // the cluster's name for 2 m (ClusterBands)
            if (b.EndsWith("CM")) return b.ToLowerInvariant();
            if (b.EndsWith("M")) return b.Substring(0, b.Length - 1);
            return b;
        }

        // The list for the log open now, read from the database the first time it is asked for.
        private static List<Need> Current()
        {
            long logId;
            try { logId = DataAccess.GetInstance()?.ActiveLogId ?? 0; }
            catch (Exception swallowed) { Log.Swallow(swallowed); return new List<Need>(); }
            lock (Gate)
            {
                if (_loadedFor == logId) return _needs;
            }
            var loaded = LoadNeeds(logId);
            lock (Gate) { _needs = loaded; _loadedFor = logId; }
            return loaded;
        }

        private static List<Need> LoadNeeds(long logId)
        {
            try
            {
                string json = State(logId, NeedsKey);
                if (json.Length > 0) return JsonConvert.DeserializeObject<List<Need>>(json) ?? new List<Need>();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return new List<Need>();
        }

        private static string State(long logId, string key)
        {
            try { return DataAccess.GetInstance()?.GetLogState(logId, key) ?? string.Empty; }
            catch (Exception swallowed) { Log.Swallow(swallowed); return string.Empty; }
        }

        private static void State(long logId, string key, string value)
        {
            try { DataAccess.GetInstance()?.SetLogState(logId, key, value ?? string.Empty); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }
    }
}
