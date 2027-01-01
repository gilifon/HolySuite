using System;
using System.Collections.Generic;
using DXCCManager;
using HolyParser;

namespace HolyLogger
{
    /// <summary>
    /// THE COUNTRIES WORKED IN THE OPEN LOG, FOR THE CLUSTER'S COLOURS (he agreed, 2027-01-01). Every QSO is looked up on
    /// its own date and hour. That was done for the whole log twice at each start, and again after every delete, edit
    /// and undo. Now the answer for a callsign at a moment is remembered, so only a QSO that is new or was changed is
    /// looked up. The set itself is still made afresh from the QSOs in the log each time: a country whose only QSO was
    /// deleted goes, and nothing has to be told here what was changed.
    /// </summary>
    internal sealed class WorkedCountries
    {
        Dictionary<string, string> _known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        CountryLookup _lookup;

        /// <summary>How many QSOs were looked up the last time. For the tests.</summary>
        internal int LookedUp { get; private set; }

        internal HashSet<string> In(IEnumerable<QSO> log)
        {
            LookedUp = 0;
            var worked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (log == null) return worked;

            CountryLookup lookup = CountryLookup.Shared;
            if (!ReferenceEquals(lookup, _lookup)) _known.Clear();   // other country files: other answers
            _lookup = lookup;

            // Only what this log uses is kept, so logs opened and closed do not pile up.
            var used = new Dictionary<string, string>(_known.Count, StringComparer.OrdinalIgnoreCase);
            DateTime recent = DateTime.UtcNow.AddDays(-1);
            foreach (var qso in log)
            {
                if (string.IsNullOrWhiteSpace(qso.DXCall)) continue;
                string call = qso.DXCall.Trim(), key = call + "|" + qso.Date + "|" + qso.Time, country;
                if (!_known.TryGetValue(key, out country) && !used.TryGetValue(key, out country))
                {
                    LookedUp++;
                    DateTime when = CountryLookup.QsoDate(qso.Date, qso.Time);
                    DXCC dxcc = lookup.Resolve(call, when);
                    country = dxcc == null ? null : dxcc.Entity;
                    // A QSO with no readable date is looked up as of now, and now moves on: not remembered.
                    if (when > recent)
                    {
                        Add(worked, country);
                        continue;
                    }
                }
                used[key] = country;
                Add(worked, country);
            }
            _known = used;
            return worked;
        }

        static void Add(HashSet<string> worked, string country)
        {
            if (!string.IsNullOrWhiteSpace(country) && country != "-1") worked.Add(country);
        }
    }
}
