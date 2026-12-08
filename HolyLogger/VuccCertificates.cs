using System;
using System.Collections.Generic;
using System.Linq;

namespace HolyLogger
{
    // THE ARRL's VHF/UHF CENTURY CLUB (VUCC), in the ARRL folder (his request, 2026-12-08).
    //
    // EVERY RULE HERE IS FROM THE ARRL's OWN "VHF/UHF Century Club Award Rules" (arrl.org/files/file/
    // Awards/VUCC_Rules.pdf, dated Jan 2026, read 2026-12-08), and arrl.org/vucc:
    // - Rule 1: Maidenhead grid locators, 2 letters and 2 numbers (KM72). Per band: 50 MHz, 144 MHz and
    //   Satellite 100; 222 and 432 MHz 50; 902 and 1296 MHz 25; 2.3 GHz 10; 3.4, 5.7, 10, 24, 47, 75,
    //   119, 142, 241 GHz and Laser (300 GHz and above) 5.
    // - Rule 2: QSOs from 1 January 1983. Rule 3: endorsements every 25 / 10 / 5.
    // - Rule 4: each band its own award; no crossband except Satellite; no repeaters except Satellite;
    //   aeronautical mobiles (/AM) do NOT count, maritime mobiles (/MM) do. A satellite QSO counts only
    //   for the Satellite award (it is crossband, and a repeater). Internet-linked QSOs are not named:
    //   not counted (his rule, 2026-12-08: the stricter reading where a rule is unclear).
    //   Crossband on one band award cannot be seen in a log (no receive band kept): not checked.
    // - Rule 6: 50 to 1296 MHz and Satellite, all QSOs "from locations no more than 200 km apart" -
    //   here, within 100 km of the most used My Locator, so any two are within 200 km. SHF (2.3 GHz
    //   and up): "a single location, defined as within a 300-meter diameter circle" - a 6-character
    //   locator is about 5 by 2.5 km, so it cannot prove that; only QSOs from the main locator itself
    //   are counted, and the report says the 300 m cannot be checked. A QSO with no My Locator: as for
    //   WAS - counted from home with a note, not counted from another country.
    // - Proof: LoTW, or QSL cards checked by a VHF Awards Manager (rule 7). As for every ARRL award
    //   here, a card counts once it is credited (ADIF CREDIT_GRANTED VUCC_...); until then it is a card
    //   to send - to a VUCC awards manager, not to the ARRL.
    // - The other station's grid is the QSO's own grid locator. AA00 is what programs write when they
    //   have no locator: not counted.
    public static class VuccCertificates
    {
        public const string Start = "19830101";
        public const double RadiusKm = 100;   // half of rule 6's 200 km
        public const string CardsTo = "a VUCC awards manager";

        private sealed class Band
        {
            public string Key, Label, Name;     // Key as NormalizeBand gives it; null = Satellite
            public int Needed, Step;
            public bool Shf;
        }

        private static readonly Band[] Bands =
        {
            new Band { Key = "6", Label = "6 m", Name = "50 MHz", Needed = 100, Step = 25 },
            new Band { Key = "2", Label = "2 m", Name = "144 MHz", Needed = 100, Step = 25 },
            new Band { Key = null, Label = "Satellite", Name = "Satellite", Needed = 100, Step = 25 },
            new Band { Key = "1.25", Label = "1.25 m", Name = "222 MHz", Needed = 50, Step = 10 },
            new Band { Key = "70cm", Label = "70 cm", Name = "432 MHz", Needed = 50, Step = 10 },
            new Band { Key = "33cm", Label = "33 cm", Name = "902 MHz", Needed = 25, Step = 5 },
            new Band { Key = "23cm", Label = "23 cm", Name = "1296 MHz", Needed = 25, Step = 5 },
            new Band { Key = "13cm", Label = "13 cm", Name = "2.3 GHz", Needed = 10, Step = 5, Shf = true },
            new Band { Key = "9cm", Label = "9 cm", Name = "3.4 GHz", Needed = 5, Step = 5, Shf = true },
            new Band { Key = "6cm", Label = "6 cm", Name = "5.7 GHz", Needed = 5, Step = 5, Shf = true },
            new Band { Key = "3cm", Label = "3 cm", Name = "10 GHz", Needed = 5, Step = 5, Shf = true },
            new Band { Key = "1.25cm", Label = "1.25 cm", Name = "24 GHz", Needed = 5, Step = 5, Shf = true },
            // StatisticsWindow.NormalizeBand drops one "M": "6MM" -> "6M", "SUBMM" -> "SUBM".
            new Band { Key = "6M", Label = "6 mm", Name = "47 GHz", Needed = 5, Step = 5, Shf = true },
            new Band { Key = "4M", Label = "4 mm", Name = "75 GHz", Needed = 5, Step = 5, Shf = true },
            new Band { Key = "2.5M", Label = "2.5 mm", Name = "119 GHz", Needed = 5, Step = 5, Shf = true },
            new Band { Key = "2M", Label = "2 mm", Name = "142 GHz", Needed = 5, Step = 5, Shf = true },
            new Band { Key = "1M", Label = "1 mm", Name = "241 GHz", Needed = 5, Step = 5, Shf = true },
            new Band { Key = "SUBM", Label = "Laser", Name = "300 GHz and up", Needed = 5, Step = 5, Shf = true },
        };

        public static List<CertResult> Evaluate(IEnumerable<CertQso> qsos)
        {
            var all = (qsos ?? Enumerable.Empty<CertQso>()).Where(q => q != null).ToList();
            var place = ArrlCertificates.WasPlaces(all, out string main);
            return Bands.Select(b => Evaluate(b, all, place, main)).ToList();
        }

        private static CertResult Evaluate(Band b, List<CertQso> qsos, Dictionary<CertQso, ArrlCertificates.Place> place, string main)
        {
            string what = b.Key == null ? "Satellite" : b.Label + " (" + b.Name + ")";
            string where = b.Shf
                ? " All QSOs made from one place (within a 300 m circle)."
                : " All QSOs made within 200 km of each other.";
            var r = new CertResult
            {
                Id = "VUCC-" + (b.Key ?? "SAT"), Name = "VUCC " + what, ListName = what,
                Family = "VUCC", FamilyTitle = "VUCC - VHF/UHF Century Club", Unit = CertUnit.Grid,
                Satellite = b.Key == null, CardsTo = CardsTo,
                UnitKeys = new Dictionary<CertQso, int>(), UnitNames = new Dictionary<int, string>(),
                Rule = b.Needed + " grid squares (like KM72) confirmed" + (b.Key == null ? " through satellites" : " on " + b.Label)
                       + ", then more every " + b.Step + ". QSOs from 1 January 1983." + where
                       + " No repeaters" + (b.Key == null ? " other than the satellite" : " or satellites")
                       + ", no Internet, no aircraft (/AM). LoTW, or a paper QSL once a VUCC awards manager has checked it.",
            };
            var part = new CertPart { Label = what, Band = b.Key, Needed = b.Needed, SixtyCounts = false };
            r.Parts.Add(part);
            var keyOf = new Dictionary<string, int>();

            int placeholder = 0, early = 0, noDate = 0, internet = 0, repeater = 0, air = 0, abroad = 0, far = 0, noPlace = 0, shfNear = 0;
            foreach (var q in qsos)
            {
                if (b.Key == null ? !q.Satellite : (q.Satellite || !string.Equals(q.Band, b.Key, StringComparison.Ordinal))) continue;
                string g = (q.Grid ?? "").Trim().ToUpperInvariant();
                if (g.StartsWith("AA00")) { placeholder++; continue; }
                if (g.Length < 4 || !HolyParser.MaidenheadLocator.IsValidLocator(g.Substring(0, 4))) continue;
                g = g.Substring(0, 4);

                if (string.IsNullOrEmpty(q.Date) || q.Date.Length < 8) { noDate++; continue; }
                if (string.CompareOrdinal(q.Date, Start) < 0) { early++; continue; }
                if (q.Internet) { internet++; continue; }
                if (q.Repeater && b.Key != null) { repeater++; continue; }
                if ((q.Call ?? "").Trim().EndsWith("/AM", StringComparison.OrdinalIgnoreCase)) { air++; continue; }

                var at = place.TryGetValue(q, out var pl) ? pl : ArrlCertificates.Place.NotKnown;
                if (at == ArrlCertificates.Place.NotKnown)
                {
                    if (!q.FromHome) { abroad++; continue; }
                    noPlace++;
                }
                else if (b.Shf)
                {
                    if (!string.Equals((q.MyLocator ?? "").Trim().Substring(0, 6), main, StringComparison.OrdinalIgnoreCase)) { far++; continue; }
                    shfNear++;
                }
                else if (Km(q.MyLocator, main) > RadiusKm) { far++; continue; }

                if (!keyOf.TryGetValue(g, out int unit)) { unit = keyOf.Count + 1; keyOf[g] = unit; r.UnitNames[unit] = g; }
                r.UnitKeys[q] = unit;
                bool confirmed = q.Lotw || q.VuccGranted;
                part.Qsos[unit] = part.QsosOf(unit) + 1;
                part.CountedList.Add(q);
                if (q.Paper) { part.PaperQsos[unit] = part.PaperQsosOf(unit) + 1; part.PaperList.Add(q); }
                if (confirmed)
                {
                    part.ConfirmedQsos[unit] = part.ConfirmedQsosOf(unit) + 1;
                    part.ByLotwOrArrl.Add(unit);
                    part.LotwQsos[unit] = part.LotwQsosOf(unit) + 1;
                    part.LotwList.Add(q);
                    part.Confirmed.Add(unit);
                    part.ConfirmedList.Add(q);
                }
                else part.WorkedNotConfirmed.Add(unit);
                if (q.Paper && (!part.PaperCard.TryGetValue(unit, out CertQso had) || string.CompareOrdinal(q.Date ?? "", had.Date ?? "") < 0))
                    part.PaperCard[unit] = q;
            }
            part.WorkedNotConfirmed.ExceptWith(part.Confirmed);
            // Only the cards that are a must: none once the band has enough without them.
            part.CardsToSend = part.ByLotwOrArrl.Count >= part.Needed ? new List<CertQso>()
                             : part.PaperCard.Where(kv => !part.ByLotwOrArrl.Contains(kv.Key)).Select(kv => kv.Value).ToList();
            r.Qualifies = part.Done;

            if (placeholder > 0) r.Notes.Add(Qsos(placeholder) + " with grid AA00 " + DoNot(placeholder) + " count: programs write AA00 when there is no locator.");
            if (noDate > 0) r.Notes.Add(Qsos(noDate) + " with no date " + DoNot(noDate) + " count.");
            if (early > 0) r.Notes.Add(Qsos(early) + " from before 1 January 1983 " + DoNot(early) + " count.");
            if (internet > 0) r.Notes.Add(Qsos(internet) + " over the Internet " + DoNot(internet) + " count.");
            if (repeater > 0) r.Notes.Add(Qsos(repeater) + " through a repeater " + DoNot(repeater) + " count.");
            if (air > 0) r.Notes.Add(Qsos(air) + " with an aircraft (/AM) " + DoNot(air) + " count.");
            if (abroad > 0) r.Notes.Add(Qsos(abroad) + " made from another country, with no My Locator, " + DoNot(abroad) + " count.");
            if (far > 0) r.Notes.Add(b.Shf
                ? Qsos(far) + " made away from " + main + " " + DoNot(far) + " count. All QSOs must be made from one place."
                : Qsos(far) + " made more than " + RadiusKm.ToString("0") + " km from " + main + " " + DoNot(far) + " count. All QSOs must be made within 200 km of each other.");
            if (noPlace > 0)
                r.Notes.Add(Qsos(noPlace) + " with no My Locator " + (noPlace == 1 ? "was" : "were")
                            + " counted, but where " + (noPlace == 1 ? "it was" : "they were") + " made from could not be checked.");
            if (shfNear > 0)
                r.Notes.Add("All QSOs must be made within a 300 m circle. A locator cannot show that, so check it yourself.");
            return r;
        }

        private static double Km(string a, string main)
        {
            try { return HolyParser.MaidenheadLocator.Distance(main, (a ?? "").Trim().ToUpperInvariant()); }
            catch (Exception) { return double.MaxValue; }
        }

        private static string Qsos(int n) => n == 1 ? "1 QSO" : n.ToString("N0") + " QSOs";
        private static string DoNot(int n) => n == 1 ? "does not" : "do not";
    }
}
