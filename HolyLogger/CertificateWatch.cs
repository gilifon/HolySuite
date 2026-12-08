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
            public bool SixtyCounts;            // eQSL: 60 m counts
            public HashSet<string> Countries = new HashSet<string>();   // keys, see CountryKey
            public HashSet<int> Zones = new HashSet<int>();             // CQ zones (eZ40)

            public bool Takes(string band, string mode)
                => new CertPart { Band = Band, ModeGroup = ModeGroup, ModeName = ModeName, SixtyCounts = SixtyCounts }.Takes(band, mode);
        }

        // Raised (on the caller's thread) when the list changes: the cluster marks its spots again.
        public static event Action Changed;

        private static readonly object Gate = new object();
        private static List<Need> _needs = new List<Need>();
        private static long _loadedFor = long.MinValue;

        // ---- the tick ----

        // Countries, and zones (see the top). Not states (a spot does not say its state) and not
        // continents (not asked for).
        public static bool CanWatch(CertResult r)
            => r != null && (r.Unit == CertUnit.Country || r.Unit == CertUnit.Zone) && !r.Satellite;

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
                    var need = new Need { Id = r.Id, Name = r.Name, Band = p.Band, ModeGroup = p.ModeGroup, ModeName = p.ModeName,
                                         SixtyCounts = p.SixtyCounts };
                    if (r.Unit == CertUnit.Zone)
                    {
                        for (int z = 1; z <= EqslCertificates.ZoneCount; z++)
                            if (!p.Confirmed.Contains(z)) need.Zones.Add(z);
                    }
                    else
                        foreach (int code in all)
                            if (!p.Confirmed.Contains(code) && (r.AllowedUnits == null || r.AllowedUnits.Contains(code)))
                            {
                                string key = keyOf(code);
                                if (key != null) need.Countries.Add(key);
                            }
                    if (need.Countries.Count > 0 || need.Zones.Count > 0) needs.Add(need);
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

        // The certificates a spot is needed for ("5-Band DXCC, DXCC CW"), or null.
        public static string NeededFor(string callsign, string bandText, string mode)
        {
            try
            {
                List<Need> needs = Current();
                if (needs.Count == 0 || string.IsNullOrWhiteSpace(callsign)) return null;
                string key = CountryKey(callsign);
                if (key == null) return null;
                int zone = ZoneForSure(callsign);
                string band = SpotBand(bandText);
                var names = needs.Where(n => (n.Countries.Contains(key) || (zone > 0 && n.Zones != null && n.Zones.Contains(zone)))
                                             && n.Takes(band, mode)).Select(n => n.Name).Distinct().ToList();
                return names.Count == 0 ? null : string.Join(", ", names);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // A country's key: "c" and its DXCC number, or "n" and its name when there is no number (no
        // Club Log file). The Statistics window and the cluster both key by this.
        public static string KeyOf(int code, string name)
        {
            if (code > 0) return "c" + code;
            return string.IsNullOrWhiteSpace(name) ? null : "n" + name.Trim().ToUpperInvariant();
        }

        private static string CountryKey(string callsign)
        {
            DXCC d = CountryLookup.Shared.Resolve(callsign.Trim());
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
        public static int ZoneForSure(string callsign)
        {
            string call = (callsign ?? "").Trim();
            if (call.Length == 0 || call.Contains("/")) return 0;
            DXCC d = CountryLookup.Shared.Resolve(call);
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
        private static string SpotBand(string bandText)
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
