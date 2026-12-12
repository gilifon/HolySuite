using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Win32;
using System.Collections.Specialized;
using System.Threading;
using System.Net;
using System.Xml.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using DXCCManager;
using HolyParser;
using System.Diagnostics;
using System.Net.Cache;
using System.Globalization;
using Blue.Windows;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Windows.Documents;
using System.Net.NetworkInformation;
using System.Windows.Media;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Windows.Controls.Primitives;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using System.Data.SQLite;

namespace HolyLogger
{
    // Fast answers about the log: was this station worked, is this country needed or confirmed.
    public partial class MainWindow
    {
        // TWO LOOKUPS OVER THE WHOLE LOG, BUILT ONCE INSTEAD OF OVER AND OVER
        //
        // The cluster asks "is this callsign already in my log?" for every spot on screen, and the
        // duplicate check asks "which QSOs are with this station?" for every character typed into the
        // callsign box. Both used to walk all 28,454 QSOs each time they were asked: measured here at
        // 3.96 ms per cluster refresh and 0.97 ms per keystroke, on a fast machine. Three to five times
        // that on the weak laptop this work is for, and the cluster refreshes on every payload, every
        // band button, every mode button and every move of the VFO.
        //
        // Caching was refused before, and the reason recorded in UpdateDup was a good one: a QSO edit
        // changes the object in place and raises no collection event, so a stale cache could call a
        // contact a duplicate when it is not - worse than slow, mid-contest.
        //
        // What makes it safe now is that every edit in the program funnels through DataAccess, which
        // counts the writes that can add a QSO, remove one, or change its callsigns. THREE things are
        // checked before a cached answer is used: the collection is the same object, its count is
        // unchanged, and nothing has been written since. Any one of them differing rebuilds both.
        private HashSet<string> _loggedDxCalls;
        private Dictionary<string, WorkedOn> _workedOnByCall;
        private Dictionary<string, List<QSO>> _qsosByStation;
        private ObservableCollection<QSO> _lookupsBuiltFrom;
        private int _lookupsBuiltAtCount = -1;
        private long _lookupsBuiltAtVersion = -1;

        // Handed out when a station has never been worked. Shared and never added to - UpdateDupCore
        // only reads it.
        private static readonly List<QSO> _noQsosWithStation = new List<QSO>();

        // Joins the two callsigns into one key. A control character, so it cannot occur inside either
        // one and no pair of callsigns can be mistaken for a different pair.
        private const string StationKeySeparator = "\u0001";

        private bool LogLookupsAreCurrent()
        {
            return _loggedDxCalls != null
                && ReferenceEquals(_lookupsBuiltFrom, Qsos)
                && _lookupsBuiltAtCount == (Qsos == null ? 0 : Qsos.Count)
                && _lookupsBuiltAtVersion == DataAccess.ContentVersion;
        }

        // ONE NEW QSO, NOT THE WHOLE LOG AGAIN (user, 2026-12-13). Every save read all of the log to
        // rebuild the indexes, for one contact more. Called by Add when the QSO is in the table.
        // wereCurrent: LogLookupsAreCurrent(), asked before the save began. writes: how many times the
        // save itself moved DataAccess.ContentVersion (the copy to another log does, once). Anything
        // else that happened meanwhile leaves the numbers unequal, and the whole log is read as before.
        private void AddSavedQsoToLogLookups(QSO saved, bool wereCurrent, int writes)
        {
            if (!wereCurrent || saved == null || Qsos == null) return;
            if (!ReferenceEquals(_lookupsBuiltFrom, Qsos)
                || _lookupsBuiltAtCount + 1 != Qsos.Count
                || _lookupsBuiltAtVersion + writes != DataAccess.ContentVersion) return;

            AddToLogLookups(_loggedDxCalls, _workedOnByCall, _qsosByStation, saved, newestFirst: true);
            _lookupsBuiltAtCount++;
            _lookupsBuiltAtVersion += writes;
        }

        // newestFirst: put it before the station's other QSOs, as the log table does with a new one.
        private static void AddToLogLookups(HashSet<string> calls, Dictionary<string, WorkedOn> workedOn,
            Dictionary<string, List<QSO>> byStation, QSO q, bool newestFirst)
        {
            string c = (q.DXCall ?? string.Empty).Trim();
            if (c.Length > 0)
            {
                calls.Add(c);
                WorkedOn on;
                if (!workedOn.TryGetValue(c, out on))
                    workedOn[c] = on = new WorkedOn();
                on.Add(q.Band, q.Mode);
            }

            // A QSO with no callsign at all is left out of the station index on purpose: the
            // old comparison was against the text of a box, which is never null, so null could
            // never match. Keying it would have made an empty callsign box find these.
            if (q.MyCall == null || q.DXCall == null)
                return;

            string key = q.MyCall + StationKeySeparator + q.DXCall;
            List<QSO> withStation;
            if (!byStation.TryGetValue(key, out withStation))
            {
                withStation = new List<QSO>();
                byStation[key] = withStation;
            }
            if (newestFirst) withStation.Insert(0, q);
            else withStation.Add(q);
        }

        private void EnsureLogLookups()
        {
            if (LogLookupsAreCurrent()) return;

            var qsos = Qsos;
            int count = qsos == null ? 0 : qsos.Count;
            long version = DataAccess.ContentVersion;

            var calls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var workedOn = new Dictionary<string, WorkedOn>(StringComparer.OrdinalIgnoreCase);
            // Ordinal and case-sensitive, because that is what the walk it replaces used: string ==
            // in C# is an ordinal compare, and answering a different set of QSOs than the old code did
            // is exactly the kind of change nobody would notice until a contest.
            var byStation = new Dictionary<string, List<QSO>>(StringComparer.Ordinal);

            if (qsos != null)
            {
                foreach (var q in qsos)
                    AddToLogLookups(calls, workedOn, byStation, q, newestFirst: false);
            }

            _loggedDxCalls = calls;
            _workedOnByCall = workedOn;
            _qsosByStation = byStation;
            _lookupsBuiltFrom = qsos;
            _lookupsBuiltAtCount = count;
            _lookupsBuiltAtVersion = version;
        }

        // A case-insensitive set of all DX callsigns currently in the log, so cluster spot processing
        // can test "is this call already logged?" in O(1) instead of scanning the whole log per spot.
        // The callers only ask it questions; nothing adds to it.
        private HashSet<string> BuildLoggedDxCallSet()
        {
            EnsureLogLookups();
            return _loggedDxCalls;
        }

        // THE RED STAR in the cluster (his idea, 2026-12-11): the spotted callsign is in the open log,
        // but never on the spot's band, or never in the spot's mode. Call after BuildLoggedDxCallSet.
        private bool IsSpotNewBandOrMode(string dxCallsign, string spotBand, string spotMode)
        {
            EnsureLogLookups();
            WorkedOn on;
            return _workedOnByCall.TryGetValue((dxCallsign ?? string.Empty).Trim(), out on)
                   && on.IsNew(spotBand, spotMode);
        }

        private bool IsMyStationCallsign(string dxCallsign)
        {
            string target = (dxCallsign ?? string.Empty).Trim();
            string myCallsign = TB_MyCallsign != null ? (TB_MyCallsign.Text ?? string.Empty).Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(myCallsign))
            {
                return false;
            }

            return string.Equals(target, myCallsign, StringComparison.OrdinalIgnoreCase);
        }

        private HashSet<string> GetWorkedCountriesFromLog()
        {
            var workedCountries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Qsos == null)
            {
                return workedCountries;
            }

            // MEASURED, AND LEFT ALONE. A cache of already-answered callsign-and-date pairs lived here
            // for one afternoon. Across the whole database it looked worth having - 113,626 QSOs but
            // only 52,948 different pairs - but this walks ONE LOG, not the database, and inside one log
            // the repeats are 1,060 of 10,946. The loop itself costs 6.4 MB and 41 ms; the 64 MB that
            // sent me looking belongs to the country databases, which are built on FIRST USE and this
            // happens to be the first caller.
            //
            // Using the entity number already stored on each QSO was measured too, and it is wrong:
            // PJ2/LY4F in 2007 carries 517 (Curacao) where resolving on its own date says 85,
            // Netherlands Antilles, and OK2OII in 1991 carries 218 but resolves to Czechoslovakia. Six
            // worked countries went missing from the set - all of them DELETED entities, which are the
            // whole reason this resolves per QSO date in the first place.
            foreach (var qso in Qsos)
            {
                if (!string.IsNullOrWhiteSpace(qso.DXCall))
                {
                    // Each QSO is resolved on its own date: a prefix that no longer exists (4N = Serbia)
                    // still counts as that country worked.
                    var dxcc = CountryLookup.Shared.Resolve(qso.DXCall.Trim(), CountryLookup.QsoDate(qso.Date, qso.Time));
                    if (dxcc != null && !string.IsNullOrWhiteSpace(dxcc.Entity) && dxcc.Entity != "-1")
                    {
                        workedCountries.Add(dxcc.Entity);
                    }
                }
            }

            return workedCountries;
        }

        private bool IsNeededCountry(string dxCallsign, HashSet<string> workedCountries)
        {
            if (string.IsNullOrWhiteSpace(dxCallsign) || workedCountries == null)
            {
                return false;
            }

            var dxcc = CountryLookup.Shared.Resolve(dxCallsign.Trim());
            if (dxcc == null || string.IsNullOrWhiteSpace(dxcc.Entity) || dxcc.Entity == "-1")
            {
                return false;
            }

            return !workedCountries.Contains(dxcc.Entity);
        }

        // Worked but NOT confirmed on LoTW. Worked is keyed by entity prefix (dxcc.Entity); the LoTW
        // confirmed cache is keyed by entity NAME (dxcc.Name), so we bridge via the resolved DXCC.
        // Returns false when there's no LoTW data yet (empty set) — the feature stays inert until the
        // user runs Check LoTW confirmations in Statistics.
        private bool IsUnconfirmedCountry(string dxCallsign, HashSet<string> workedCountries, HashSet<string> confirmedNames)
        {
            if (confirmedNames == null || confirmedNames.Count == 0) return false;
            if (string.IsNullOrWhiteSpace(dxCallsign) || workedCountries == null) return false;

            var dxcc = CountryLookup.Shared.Resolve(dxCallsign.Trim());
            if (dxcc == null || string.IsNullOrWhiteSpace(dxcc.Entity) || dxcc.Entity == "-1") return false;

            if (!workedCountries.Contains(dxcc.Entity)) return false;   // not worked -> that's a New Country, not unconfirmed
            return !string.IsNullOrWhiteSpace(dxcc.Name) && !confirmedNames.Contains(dxcc.Name);
        }

        // The LoTW-confirmed entity NAMES, from the Statistics download cache (Settings.LotwConfirmedEntities).
        private HashSet<string> GetClusterConfirmedEntities()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string cached = Properties.Settings.Default.LotwConfirmedEntities;
            if (!string.IsNullOrWhiteSpace(cached))
                foreach (var n in cached.Split('|'))
                    if (!string.IsNullOrWhiteSpace(n)) set.Add(n.Trim());
            return set;
        }
    }
    // The bands and modes one callsign was worked on, for the cluster's red star.
    //
    // Bands are compared the way the certificates write them ("20M", "20m" and "20" are one band).
    // Modes are compared in three groups - CW, Phone, Digital - the same groups the worked-before
    // matrix and the certificates use: the cluster often says only "DIGI", so comparing mode names
    // would put a star on every digital spot. A spot with no band says nothing about the band, and a
    // spot with no mode (or a picture mode) says nothing about the mode.
    internal sealed class WorkedOn
    {
        private readonly HashSet<string> _bands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool _cw, _phone, _digital;

        public void Add(string band, string mode)
        {
            string b = CertificateWatch.SpotBand(band);
            if (b != null) _bands.Add(b);
            switch (ArrlCertificates.ModeGroupOf(mode))
            {
                case CertModeGroup.Cw: _cw = true; break;
                case CertModeGroup.Phone: _phone = true; break;
                case CertModeGroup.Digital: _digital = true; break;
            }
        }

        // True when the spot is on a band this callsign was never worked on, or in a mode group it
        // was never worked in.
        public bool IsNew(string spotBand, string spotMode)
        {
            string b = CertificateWatch.SpotBand(spotBand);
            if (b != null && !_bands.Contains(b)) return true;
            switch (ArrlCertificates.ModeGroupOf(spotMode))
            {
                case CertModeGroup.Cw: return !_cw;
                case CertModeGroup.Phone: return !_phone;
                case CertModeGroup.Digital: return !_digital;
            }
            return false;
        }
    }
}
