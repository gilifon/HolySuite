using System;
using System.Collections.Generic;

namespace HolyLogger
{
    /// <summary>
    /// THE NUMBER OF COUNTRIES IN THE OPEN LOG, WITHOUT GOING OVER THE WHOLE LOG FOR EVERY QSO SAVED (he agreed,
    /// 2026-12-27). A new QSO can only add its own country, so a save tells it here with Saved, and only that one is
    /// looked at. After anything else - an edit, a delete, an import, the sync, another log - the whole log is
    /// counted, as always: the number is never a guess. The same rule as AddSavedQsoToLogLookups.
    /// </summary>
    internal sealed class CountryTotal<T>
    {
        HashSet<string> _found, _official;
        IList<T> _log;
        int _rows;
        long _version;

        /// <summary>How many QSOs were looked at the last time. For the tests.</summary>
        internal int Looked { get; private set; }

        /// <summary>version: DataAccess.ContentVersion, read before this call.</summary>
        internal int Count(IList<T> log, long version, Func<T, string> countryOf, Func<IEnumerable<string>> official)
        {
            Looked = 0;
            if (_found != null && ReferenceEquals(log, _log) && log.Count == _rows && version == _version) return _found.Count;

            _official = new HashSet<string>(official(), StringComparer.OrdinalIgnoreCase);
            _found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _log = log;
            _rows = log.Count;
            _version = version;
            for (; Looked < _rows; Looked++) Take(countryOf(log[Looked]));
            return _found.Count;
        }

        /// <summary>One QSO was saved and is in the log's list. writes: how many times the save itself moved the version (the
        /// copy to another log does, once). Does nothing when anything else happened since the last count.</summary>
        internal void Saved(IList<T> log, T saved, long version, int writes, Func<T, string> countryOf)
        {
            if (_found == null || saved == null || !ReferenceEquals(log, _log) || log.Count != _rows + 1 || version != _version + writes) return;
            Take(countryOf(saved));
            _rows++;
            _version = version;
        }

        void Take(string country)
        {
            if (!string.IsNullOrEmpty(country) && _official.Contains(country)) _found.Add(country);
        }
    }
}
