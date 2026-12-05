using System;
using System.Collections.Generic;
using System.Linq;

namespace HolyLogger
{
    // THE ARRL'S DXCC CERTIFICATES, AS RULES A LOG CAN BE CHECKED AGAINST.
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
    // - Phone is "radiotelephone", digital voice included; Digital is every digital mode except CW.
    //   The rules never name SSTV (or other picture modes), so those are left out of Phone and Digital
    //   rather than guessed into one of them. They still count for Mixed.
    // - 60 m does not count for DXCC at all (Rule 6).
    // - Deleted countries: left out ONLY where a page says so - 5-Band DXCC, the Challenge, and Trident
    //   ("current" entities). The basic awards and 10-Band say nothing, so they are counted there, and the
    //   10-Band report says that the page is silent.
    // - Confirmations: LoTW or a paper card, never eQSL (Rule 2, Section IV). 10-Band and Trident take LoTW
    //   only. A QSO the ARRL has already credited (CREDIT_GRANTED) is confirmed by definition.
    // - Every QSO of one award made from the same DXCC country (Rule 9a).
    //
    // Pure logic - nothing here reads the database or the screen - so the tests can drive it directly.

    // What the rules need to know about one QSO. Filled in by the Statistics window.
    public sealed class CertQso
    {
        public int Entity;            // ARRL DXCC number; 0 = not a DXCC country
        public bool DeletedEntity;
        public string Band;           // "20", "6", "70cm" ... as StatisticsWindow.NormalizeBand gives it
        public string Mode;           // as logged
        public string Date;           // ADIF yyyyMMdd
        public bool Satellite;
        public bool Lotw;
        public bool Paper;
        public bool Granted;          // the ARRL has credited it toward DXCC
        public bool FromHome = true;  // made from the log's own DXCC country
        public object Source;         // the log's own QSO, so the confirmed ones can be opened in Log Workshop
    }

    public enum CertModeGroup { Phone, Cw, Digital, Other }

    // One band or mode of a certificate. A plain certificate has one part; 5-Band DXCC has five.
    public sealed class CertPart
    {
        public string Label;
        public int Needed;
        public HashSet<int> Confirmed = new HashSet<int>();
        public HashSet<int> WorkedNotConfirmed = new HashSet<int>();
        public HashSet<int> PaperOnly = new HashSet<int>();   // LoTW-only awards: confirmed by card alone
        // QSOs per country that count here, and how many of them are confirmed - for the report's table.
        public Dictionary<int, int> Qsos = new Dictionary<int, int>();
        public Dictionary<int, int> ConfirmedQsos = new Dictionary<int, int>();
        public List<CertQso> ConfirmedList = new List<CertQso>();   // the confirmed QSOs that count here
        public bool Done => Confirmed.Count >= Needed;

        public int QsosOf(int entity) => Qsos.TryGetValue(entity, out int n) ? n : 0;
        public int ConfirmedQsosOf(int entity) => ConfirmedQsos.TryGetValue(entity, out int n) ? n : 0;
    }

    public sealed class CertResult
    {
        public string Id;
        public string Name;
        public string Rule;                 // one plain sentence: what it takes
        public List<CertPart> Parts = new List<CertPart>();
        public int PointsNeeded;            // the Challenge counts band-points, not parts
        public bool Qualifies;
        public List<string> Notes = new List<string>();   // what was left out, and why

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
        // Picture modes: the DXCC rules do not say which group they belong to.
        private static readonly HashSet<string> OtherModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SSTV", "ATV", "FAX",
        };

        public static CertModeGroup ModeGroupOf(string mode)
        {
            string m = (mode ?? "").Trim();
            if (m.Length == 0) return CertModeGroup.Other;
            if (m.Equals("CW", StringComparison.OrdinalIgnoreCase)) return CertModeGroup.Cw;
            if (PhoneModes.Contains(m)) return CertModeGroup.Phone;
            if (OtherModes.Contains(m)) return CertModeGroup.Other;
            return CertModeGroup.Digital;
        }

        public static bool HasDxccCredit(string creditGranted)
        {
            if (string.IsNullOrWhiteSpace(creditGranted)) return false;
            foreach (string token in creditGranted.Split(','))
                if (token.Trim().StartsWith("DXCC", StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static string BandLabel(string b) => b.EndsWith("cm") ? b.Replace("cm", " cm") : b + " m";

        // ---- the certificate list -------------------------------------------------------------------

        private enum Kind { Any, Mode, Band, Satellite }

        private sealed class Spec
        {
            public string Id, Name, Rule, Start, StartText;
            public Kind Kind;
            public CertModeGroup Mode;          // Kind.Mode with one part
            public string[] Bands;              // Kind.Band: one or more parts
            public CertModeGroup[] Modes;       // Kind.Mode with several parts (Trident)
            public bool CurrentOnly, LotwOnly, DeletedUnstated;
            public int PointsNeeded;
        }

        private const string AnyConf = "LoTW or paper QSL.";
        private const string LotwConf = "LoTW only.";

        private static List<Spec> Specs()
        {
            var list = new List<Spec>
            {
                new Spec { Id = "DXCC-MIXED", Name = "DXCC Mixed", Kind = Kind.Any, Start = DxccStart, StartText = "15 November 1945",
                           Rule = "100 countries confirmed, any mode. QSOs from 15 November 1945. " + AnyConf },
                new Spec { Id = "DXCC-PHONE", Name = "DXCC Phone", Kind = Kind.Mode, Mode = CertModeGroup.Phone, Start = DxccStart, StartText = "15 November 1945",
                           Rule = "100 countries confirmed on Phone (SSB, AM, FM, digital voice). QSOs from 15 November 1945. " + AnyConf },
                new Spec { Id = "DXCC-CW", Name = "DXCC CW", Kind = Kind.Mode, Mode = CertModeGroup.Cw, Start = CwStart, StartText = "1 January 1975",
                           Rule = "100 countries confirmed on CW. QSOs from 1 January 1975. " + AnyConf },
                new Spec { Id = "DXCC-DIGITAL", Name = "DXCC Digital", Kind = Kind.Mode, Mode = CertModeGroup.Digital, Start = DxccStart, StartText = "15 November 1945",
                           Rule = "100 countries confirmed on digital modes (FT8, FT4, RTTY, PSK and others, not CW). QSOs from 15 November 1945. " + AnyConf },
                new Spec { Id = "DXCC-SAT", Name = "DXCC Satellite", Kind = Kind.Satellite, Start = SatelliteStart, StartText = "1 March 1965",
                           Rule = "100 countries confirmed through satellites. QSOs from 1 March 1965. " + AnyConf },
            };
            foreach (string b in DxccBands)
                list.Add(new Spec
                {
                    Id = "DXCC-" + b.ToUpperInvariant(), Name = "DXCC " + BandLabel(b), Kind = Kind.Band, Bands = new[] { b },
                    Start = DxccStart, StartText = "15 November 1945",
                    Rule = "100 countries confirmed on " + BandLabel(b) + ". QSOs from 15 November 1945. " + AnyConf,
                });
            list.Add(new Spec
            {
                Id = "DXCC-5B", Name = "5-Band DXCC", Kind = Kind.Band, Bands = FiveBands, Start = DxccStart, StartText = "15 November 1945",
                CurrentOnly = true,
                Rule = "100 countries confirmed on each of 80, 40, 20, 15 and 10 m. Deleted countries do not count. " + AnyConf,
            });
            list.Add(new Spec
            {
                Id = "DXCC-10B", Name = "10-Band DXCC", Kind = Kind.Band, Bands = TenBands, Start = DxccStart, StartText = "15 November 1945",
                LotwOnly = true, DeletedUnstated = true,
                Rule = "100 countries confirmed on each of 160, 80, 40, 30, 20, 17, 15, 12, 10 and 6 m. " + LotwConf,
            });
            list.Add(new Spec
            {
                Id = "DXCC-CHAL", Name = "DXCC Challenge", Kind = Kind.Band, Bands = TenBands, Start = DxccStart, StartText = "15 November 1945",
                CurrentOnly = true, PointsNeeded = 1000,
                Rule = "1,000 band-countries on 160 to 6 m (one point for each country on each band). Deleted countries do not count. " + AnyConf,
            });
            list.Add(new Spec
            {
                Id = "DXCC-TRIDENT", Name = "DXCC Trident", Kind = Kind.Mode,
                Modes = new[] { CertModeGroup.Cw, CertModeGroup.Phone, CertModeGroup.Digital },
                Start = TridentStart, StartText = "1 November 1976", CurrentOnly = true, LotwOnly = true,
                Rule = "100 current countries confirmed on each of CW, Phone and Digital. QSOs from 1 November 1976. No satellite. " + LotwConf,
            });
            return list;
        }

        private static string ModeLabel(CertModeGroup g)
            => g == CertModeGroup.Cw ? "CW" : g == CertModeGroup.Phone ? "Phone" : "Digital";

        // homeName: the log's own country, for the note about QSOs made somewhere else.
        public static List<CertResult> Evaluate(IEnumerable<CertQso> qsos, string homeName)
        {
            var all = (qsos ?? Enumerable.Empty<CertQso>()).Where(q => q != null && q.Entity != 0).ToList();
            return Specs().Select(s => Evaluate(s, all, homeName)).ToList();
        }

        private static CertResult Evaluate(Spec s, List<CertQso> qsos, string homeName)
        {
            var r = new CertResult { Id = s.Id, Name = s.Name, Rule = s.Rule, PointsNeeded = s.PointsNeeded };
            var parts = new Dictionary<string, CertPart>();
            if (s.Bands != null)
                foreach (string b in s.Bands) parts[b] = new CertPart { Label = BandLabel(b), Needed = 100 };
            else if (s.Modes != null)
                foreach (var m in s.Modes) parts[m.ToString()] = new CertPart { Label = ModeLabel(m), Needed = 100 };
            else
                parts[""] = new CertPart { Label = s.Name, Needed = 100 };
            if (s.PointsNeeded > 0)
                foreach (var p in parts.Values) p.Needed = 0;   // no minimum per band (Challenge)

            int early = 0, sat = 0, abroad = 0, deleted = 0, otherMode = 0, noDate = 0, sixty = 0;

            foreach (var q in qsos)
            {
                // 60 m never counts for DXCC (Rule 6).
                if (q.Band == "60") { sixty++; continue; }

                // Which part this QSO belongs to, by band or mode alone.
                string key;
                CertModeGroup group = ModeGroupOf(q.Mode);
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
                    default:
                        // Mixed and Satellite: any band. A QSO with no band at all cannot be checked.
                        key = q.Band != null || q.Satellite ? "" : null;
                        break;
                }
                if (key == null) continue;

                if (s.Kind == Kind.Satellite) { if (!q.Satellite) continue; }
                else if (q.Satellite) { sat++; continue; }

                if (!q.FromHome) { abroad++; continue; }
                if (string.IsNullOrEmpty(q.Date) || q.Date.Length < 8) { noDate++; continue; }
                if (string.CompareOrdinal(q.Date, s.Start) < 0) { early++; continue; }
                if (s.CurrentOnly && q.DeletedEntity) { deleted++; continue; }

                var part = parts[key];
                bool confirmed = s.LotwOnly ? (q.Lotw || q.Granted) : (q.Lotw || q.Paper || q.Granted);
                part.Qsos[q.Entity] = part.QsosOf(q.Entity) + 1;
                if (confirmed) part.ConfirmedQsos[q.Entity] = part.ConfirmedQsosOf(q.Entity) + 1;
                if (confirmed) part.Confirmed.Add(q.Entity);
                if (confirmed) part.ConfirmedList.Add(q);
                else
                {
                    part.WorkedNotConfirmed.Add(q.Entity);
                    if (s.LotwOnly && q.Paper) part.PaperOnly.Add(q.Entity);
                }
            }

            foreach (var p in parts.Values)
            {
                p.WorkedNotConfirmed.ExceptWith(p.Confirmed);
                p.PaperOnly.ExceptWith(p.Confirmed);
                r.Parts.Add(p);
            }

            r.Qualifies = s.PointsNeeded > 0 ? r.Points >= s.PointsNeeded : r.Parts.All(p => p.Done);

            // What was left out, so the numbers above can be believed.
            if (early > 0) r.Notes.Add(Qsos(early) + " from before " + s.StartText + " " + DoNot(early) + " count.");
            if (sat > 0) r.Notes.Add(Qsos(sat) + " through a satellite " + DoNot(sat) + " count here (" + (sat == 1 ? "it counts" : "they count") + " for DXCC Satellite).");
            if (abroad > 0) r.Notes.Add(Qsos(abroad) + " made from another country " + DoNot(abroad) + " count. "
                                        + "All QSOs must be made from " + (string.IsNullOrEmpty(homeName) ? "one country" : homeName) + ".");
            if (deleted > 0) r.Notes.Add(Qsos(deleted) + " with deleted countries " + DoNot(deleted) + " count for this award.");
            if (otherMode > 0 && s.Kind == Kind.Mode)
                r.Notes.Add(Qsos(otherMode) + " in SSTV or other picture modes, or with no mode, " + IsNot(otherMode) + " counted: "
                            + "the ARRL rules do not say if those are Phone or Digital.");
            if (noDate > 0) r.Notes.Add(Qsos(noDate) + " with no date " + IsNot(noDate) + " counted.");
            if (sixty > 0 && (s.Kind == Kind.Any || s.Kind == Kind.Mode)) r.Notes.Add(Qsos(sixty) + " on 60 m " + DoNot(sixty) + " count for DXCC.");
            int paperOnly = r.Parts.Sum(p => p.PaperOnly.Count);
            if (paperOnly > 0)
                r.Notes.Add((r.Parts.Count == 1 ? "" : "Altogether ") + Countries(paperOnly)
                            + " confirmed by paper card only: this award takes LoTW only.");
            if (s.DeletedUnstated)
            {
                var deletedCodes = new HashSet<int>(qsos.Where(q => q.DeletedEntity).Select(q => q.Entity));
                int del = r.Parts.Sum(p => p.Confirmed.Count(deletedCodes.Contains));
                if (del > 0)
                    r.Notes.Add("Deleted countries are counted (" + del + "): the ARRL page does not say if they count for this award.");
            }
            return r;
        }

        private static string Qsos(int n) => n == 1 ? "1 QSO" : n.ToString("N0") + " QSOs";
        private static string DoNot(int n) => n == 1 ? "does not" : "do not";
        private static string IsNot(int n) => n == 1 ? "is not" : "are not";
        private static string Countries(int n) => n == 1 ? "1 country is" : n + " countries are";
    }
}
