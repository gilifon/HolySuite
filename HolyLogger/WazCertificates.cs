using System;
using System.Collections.Generic;
using System.Linq;

namespace HolyLogger
{
    // CQ's WORKED ALL ZONES (WAZ), a folder of its own beside ARRL, eQSL and QRZ (4X1ZQ's wish, 2027-01-01).
    // CQ magazine stopped at the end of 2023, but the award goes on: its manager, José Castillo N4BAA, still
    // gives it (n4baa.com/cqwaz.html, standings through December 2026). CQ's WPX has no manager, so it is not here.
    //
    // EVERY RULE HERE IS FROM THE MANAGER'S OWN "Worked All Zones Award Rules" (n4baa.com/9_Rules.pdf, read 2027-01-02):
    // - Section 2: all QSOs "from within the same DXCC Entity".
    // - Section 3: not counted: cross-band, cross-mode, /AM, /MM, stations on floating ice, ships in port, and
    //   repeaters or non-RF paths "except for Satellite". A log does not show ice, a port or a second band or mode.
    //   A satellite QSO is cross-band, so it counts for the Satellite award only.
    // - Section 4, by mode, 40 zones: Mixed, AM, SSB, CW, RTTY from 14 November 1945; SSTV from 1973; Digital from
    //   2000, every digital mode except RTTY. Satellite (from 1989) and EME (from 1973): 25 zones, and stickers
    //   at 35 to 40.
    // - By band: 160 m, any mode, 30 zones, from 1975. 6 m, any mode, 25 zones, from 1973. 80, 40, 20, 15 and 10 m
    //   (from 1973) and 30, 17 and 12 m (from 1991): 40 zones IN ONE MODE, "No Mixed Mode". Listed here in
    //   SSB, CW, RTTY and Digital; AM and SSTV on one band are possible too, but left out of the list, as are
    //   the EME awards of one band (2 m to 3 cm). Digital on one band: from 2000, the later of the two dates.
    // - 5 Band WAZ: 150 of the 200 zones on 80, 40, 20, 15 and 10 m, any mode, from 1 January 1979; then up to
    //   200. Only for one who already holds a 40-zone WAZ.
    // - Digital voice is named nowhere: it is in neither SSB nor Digital. It counts where any mode does.
    // - 60 m is not shut out anywhere, so it counts for the awards of any band.
    // - Deleted entities are not a question: a zone is a place.
    // - Proof: LoTW, eQSL or paper cards. Confirmed here is LoTW, as he said (2027-01-02: "a certificate of the
    //   LoTW"); a card shows in the Paper column, and the report says which ones to send.
    // - The South Pole (section 8: KC4AAA and KC4USN count for any one of seven zones): by the zone in the log.
    public static class WazCertificates
    {
        public const string Provider = "CQ";

        private sealed class Spec
        {
            public string Id, Name, How, Start = "19451114", Family = "WAZ", FamilyTitle = "WAZ - Worked All Zones";
            public int Needed = EqslCertificates.ZoneCount, Points;
            public string Mode;                 // "SSB", "AM", "CW", "RTTY", "SSTV", "Digital"; null = any
            public string[] Bands;              // null = any
            public bool Satellite, Eme;
            public string More = "";
        }

        private static IEnumerable<Spec> Specs()
        {
            yield return new Spec { Id = "MIXED", Name = "Mixed", How = "in any mode" };
            yield return new Spec { Id = "SSB", Name = "SSB", How = "on SSB", Mode = "SSB" };
            yield return new Spec { Id = "CW", Name = "CW", How = "on CW", Mode = "CW" };
            yield return new Spec { Id = "RTTY", Name = "RTTY", How = "on RTTY", Mode = "RTTY" };
            yield return new Spec { Id = "DIGITAL", Name = "Digital", How = "on digital modes (FT8, FT4, PSK and others, not RTTY and not CW)", Mode = "Digital", Start = "20000101" };
            yield return new Spec { Id = "AM", Name = "AM", How = "on AM", Mode = "AM" };
            yield return new Spec { Id = "SSTV", Name = "SSTV", How = "on SSTV", Mode = "SSTV", Start = "19730101" };
            yield return new Spec { Id = "160", Name = "160 m", How = "on 160 m, in any mode", Bands = new[] { "160" }, Start = "19750101", Needed = 30, More = ", then more up to 40" };
            yield return new Spec { Id = "6", Name = "6 m", How = "on 6 m, in any mode", Bands = new[] { "6" }, Start = "19730101", Needed = 25, More = ", then more up to 40" };
            yield return new Spec { Id = "SAT", Name = "Satellite", How = "through satellites", Satellite = true, Start = "19890101", Needed = 25, More = ", then more up to 40" };
            yield return new Spec { Id = "EME", Name = "EME", How = "by moonbounce (EME)", Eme = true, Start = "19730101", Needed = 25, More = ", then more up to 40" };
            foreach (int points in new[] { 150, 200 })
                yield return new Spec { Id = "5B-" + points, Name = "5-Band, " + points + " zones", Bands = ArrlCertificates.FiveBands, Start = "19790101", Points = points };
            foreach (string band in new[] { "80", "40", "30", "20", "17", "15", "12", "10" })
                foreach (string mode in new[] { "SSB", "CW", "RTTY", "Digital" })
                    yield return new Spec
                    {
                        Id = band + "-" + mode.ToUpperInvariant(), Name = band + " m " + mode, Bands = new[] { band }, Mode = mode,
                        How = "on " + band + " m, all " + (mode == "Digital" ? "on digital modes (not RTTY and not CW)" : "on " + mode),
                        Start = mode == "Digital" ? "20000101" : band == "30" || band == "17" || band == "12" ? "19910101" : "19730101",
                        Family = "WAZ one band", FamilyTitle = "WAZ - one band",
                    };
        }

        private static bool IsMode(string wanted, string mode)
        {
            string m = (mode ?? "").Trim().ToUpperInvariant();
            switch (wanted)
            {
                case null: return true;
                case "SSB": return m == "SSB" || m == "USB" || m == "LSB";
                case "Digital": return m != "RTTY" && ArrlCertificates.ModeGroupOf(m) == CertModeGroup.Digital;
                default: return m == wanted;
            }
        }

        public static List<CertResult> Evaluate(IEnumerable<CertQso> qsos, string homeName)
        {
            var all = (qsos ?? Enumerable.Empty<CertQso>()).Where(q => q != null).ToList();
            return Specs().Select(s => Evaluate(s, all, homeName)).ToList();
        }

        private static CertResult Evaluate(Spec s, List<CertQso> qsos, string homeName)
        {
            string from = DateTime.ParseExact(s.Start, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)
                                  .ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
            var r = new CertResult
            {
                Id = "WAZ-" + s.Id, Name = "WAZ " + s.Name, ListName = s.Points > 0 ? "5-Band (" + s.Points + ")" : s.Name, Provider = Provider, Unit = CertUnit.Zone,
                Family = s.Family, FamilyTitle = s.FamilyTitle, Satellite = s.Satellite, Eme = s.Eme, FirstDay = s.Start,
                PointsNeeded = s.Points, PointsWord = "zones", CardsTo = "the WAZ award manager",
                Rule = (s.Points > 0 ? s.Points + " zones confirmed on 80, 40, 20, 15 and 10 m together, in any mode"
                                       + (s.Points == 200 ? ": all 40 on each band" : " (each band has 40)")
                                     : (s.Needed == EqslCertificates.ZoneCount ? "All 40" : s.Needed.ToString()) + " CQ zones confirmed " + s.How + s.More)
                       + ". QSOs from " + from + ". Confirmed by LoTW. Paper QSLs and eQSLs also count, if you send them to the WAZ award manager.",
                ApplyNote = s.Points > 0 ? "To apply you must already have a WAZ award for all 40 zones." : null,
            };
            foreach (string band in s.Points > 0 ? s.Bands : new[] { s.Bands?[0] })
                r.Parts.Add(new CertPart
                {
                    Label = s.Points > 0 ? ArrlCertificates.BandLabel(band) : r.Name, Needed = s.Points > 0 ? 0 : s.Needed, Band = band, SixtyCounts = true,
                    // For the cluster: what a spot's mode must be.
                    ModeGroup = s.Mode == "Digital" ? CertModeGroup.Digital : (CertModeGroup?)null,
                    NotMode = s.Mode == "Digital" ? "RTTY" : null,
                    ModeName = s.Mode == "Digital" ? null : s.Mode,
                });

            int abroad = 0, early = 0, noDate = 0, relay = 0, notLand = 0;
            foreach (var q in qsos)
            {
                int zone = r.UnitOf(q);
                if (zone == 0 || q.Satellite != s.Satellite || s.Eme && !q.Eme || !IsMode(s.Mode, q.Mode)) continue;
                if (q.Band == null && !q.Satellite) continue;   // no band at all
                CertPart part = r.Parts.FirstOrDefault(p => p.Band == null || p.Band == q.Band);
                if (part == null) continue;

                if (q.Internet || q.Repeater && !s.Satellite) { relay++; continue; }
                if (q.ShipOrAir) { notLand++; continue; }
                if (!q.FromHome) { abroad++; continue; }
                if (string.IsNullOrEmpty(q.Date) || q.Date.Length < 8) { noDate++; continue; }
                if (string.CompareOrdinal(q.Date, s.Start) < 0) { early++; continue; }
                part.Count(q, zone, q.Lotw);
            }

            bool enough = s.Points > 0 && r.Points >= s.Points;
            foreach (CertPart p in r.Parts) p.Close(enough || s.Points == 0 && p.Done);
            r.Qualifies = s.Points > 0 ? enough : r.Parts[0].Done;

            void Note(int n, string what) { if (n > 0) r.Notes.Add(ArrlCertificates.Qsos(n) + " " + what + " " + ArrlCertificates.DoNot(n) + " count."); }
            Note(relay, "through a repeater or the Internet");
            Note(notLand, "with a ship or an aircraft (/MM, /AM)");
            if (abroad > 0) r.Notes.Add(ArrlCertificates.Qsos(abroad) + " made from another entity " + ArrlCertificates.DoNot(abroad) + " count. All QSOs must be made from "
                                        + (string.IsNullOrEmpty(homeName) ? "one entity" : homeName) + ".");
            Note(noDate, "with no date");
            Note(early, "from before " + from);
            return r;
        }
    }
}
