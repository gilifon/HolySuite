using System.Collections.Generic;
using Newtonsoft.Json;

namespace HolyLogger.Contests
{
    // Root of the bundled contest database (contests.json). Only the fields the program needs are
    // mapped; varying-type fields (multipliers, qso_points) are intentionally left unmapped so
    // Newtonsoft simply ignores them.
    public class ContestDatabase
    {
        [JsonProperty("contests")]
        public List<Contest> Contests { get; set; } = new List<Contest>();

        [JsonProperty("metadata")]
        public ContestDatabaseInfo Metadata { get; set; }
    }

    public class ContestDatabaseInfo
    {
        // The day the list was last checked against the sponsors' own rules pages (yyyy-MM-dd),
        // shown as "Last Update" in the contest list.
        [JsonProperty("last_updated")] public string LastUpdated { get; set; }
    }

    public class Contest
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("sponsor")] public string Sponsor { get; set; }
        [JsonProperty("period")] public string Period { get; set; }
        // Optional line shown under the name in the contest picker, in place of sponsor and period.
        [JsonProperty("description")] public string Description { get; set; }
        [JsonProperty("bands")] public List<string> Bands { get; set; }
        [JsonProperty("modes")] public List<string> Modes { get; set; }
        [JsonProperty("asymmetric")] public bool Asymmetric { get; set; }

        // The exchange keyed by side: "sent"/"received" for symmetric contests, or variants like
        // "sent_DX", "sent_4X_4Z", "received_DX"… for asymmetric ones. Each maps to the ordered list
        // of field names (RST, SERIAL, HOLYLAND_AREA, …).
        [JsonProperty("exchange")] public Dictionary<string, List<string>> Exchange { get; set; }

        [JsonProperty("dupe_rule")] public string DupeRule { get; set; }
        [JsonProperty("cabrillo_name")] public string CabrilloName { get; set; }
        [JsonProperty("rules_url")] public string RulesUrl { get; set; }

        // Fingerprint of the rules page when the list was last checked (RulesCheck.Fingerprint, made by
        // tools/contest_rules_fingerprint). Empty for a page that changes on every visit: no warning then.
        [JsonProperty("rules_fingerprint")] public string RulesFingerprint { get; set; }

        // Optional per-contest overrides for which Cabrillo header fields the operator must fill.
        // Both are absent for most contests, which then use the default required set (see
        // CabrilloHeader.RequiredFor). "cabrillo_required" adds contest-specific mandatory tags
        // (e.g. CATEGORY-OVERLAY, CATEGORY-TRANSMITTER, LOCATION); "cabrillo_optional" drops
        // default-required tags a given contest does not need.
        [JsonProperty("cabrillo_required")] public List<string> CabrilloRequired { get; set; }
        [JsonProperty("cabrillo_optional")] public List<string> CabrilloOptional { get; set; }

        // Optional extra choices for a Contest Information drop-down, by Cabrillo tag, added after the
        // standard ones. Sukkot has a "2M & 70CM" band category that no standard list offers.
        [JsonProperty("extra_choices")] public Dictionary<string, List<string>> ExtraChoices { get; set; }

        // Optional fixed operating channels (Sukkot: the 2m / 70cm FM channels). When present, the
        // contest bar shows a Channel drop-down that fills the frequency, since most radios used on
        // such channels have no CAT to read it from.
        [JsonProperty("channels")] public List<ContestChannel> Channels { get; set; }

        // True for a contest not worked through satellites (Sukkot): opening its log turns Satellite
        // Mode off.
        [JsonProperty("no_satellite")] public bool NoSatellite { get; set; }

        // Optional boxes in the received row that are NOT part of the exchange (not in SRX, not in
        // Cabrillo): what is typed there is added to the QSO's Comment, so it travels in every ADIF
        // export. Sukkot: HOLYLAND_AREA - the other station's Holyland square, when he gives it.
        [JsonProperty("comment_fields")] public List<string> CommentFields { get; set; }

        // Optional: how the contest is scored, shown live in the Score frame beside the send bar. A
        // contest without it has no Score frame. Known kinds:
        //   "DISTANCE_SUM" - total km of all QSOs, each station once per band (Sukkot).
        [JsonProperty("score")] public string Score { get; set; }
    }

    public class ContestChannel
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("mhz")] public double Mhz { get; set; }
    }
}
