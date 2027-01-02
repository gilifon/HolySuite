using System.Collections.Generic;
using System.Linq;

namespace HolyLogger.Tests
{
    // CQ's WORKED ALL ZONES of the Potential Certificates folder (see WazCertificates.cs for each rule).
    public static class WazCertificatesTests
    {
        static CertQso Q(int zone, string band = "20", string mode = "SSB", string date = "20200101", bool lotw = true)
            => new CertQso { Entity = 1, CqZone = zone, Band = band, Mode = mode, Date = date, Lotw = lotw };

        static List<CertQso> Zones(int count, string band = "20", string mode = "SSB", string date = "20200101", bool lotw = true)
            => Enumerable.Range(1, count).Select(z => Q(z, band, mode, date, lotw)).ToList();

        static CertResult Get(List<CertQso> qsos, string id) => WazCertificates.Evaluate(qsos, "Israel").Single(r => r.Id == "WAZ-" + id);
        static int Have(List<CertQso> qsos, string id) => Get(qsos, id).Parts.Sum(p => p.Confirmed.Count);

        [Test] public static void All_40_zones_make_WAZ_Mixed()
        {
            Check.False(Get(Zones(39), "MIXED").Qualifies, "39 zones");
            Check.True(Get(Zones(40), "MIXED").Qualifies, "40 zones");
            Check.True(Get(Zones(40), "20-SSB").Qualifies, "20 m SSB");
            Check.Equal(0, Have(Zones(40), "20-CW"), "20 m CW");
            Check.Equal(0, Have(Zones(40, lotw: false), "MIXED"), "LoTW confirms");
            Check.Equal(40, Get(Zones(40, lotw: false), "MIXED").Parts[0].WorkedNotConfirmed.Count, "worked");
            Check.Equal(0, Have(new List<CertQso> { Q(0), Q(41) }, "MIXED"), "no such zone");
        }

        [Test] public static void One_band_never_mixes_modes_but_160_and_6_do()
        {
            var mixed = Zones(20).Concat(Zones(40, "20", "CW").Skip(20)).ToList();
            Check.True(Get(mixed, "MIXED").Qualifies, "Mixed takes both");
            Check.False(WazCertificates.Evaluate(mixed, "").Any(r => r.Id.StartsWith("WAZ-20-") && r.Qualifies), "no mixed award on 20 m");
            Check.True(Get(Zones(15, "160").Concat(Zones(30, "160", "CW").Skip(15)).ToList(), "160").Qualifies, "160 m: 30 zones, any mode");
            Check.True(Get(Zones(25, "6", "FT8"), "6").Qualifies, "6 m: 25 zones");
            Check.False(Get(Zones(24, "6", "FT8"), "6").Qualifies, "24 are not enough");
        }

        [Test] public static void Digital_is_without_RTTY_and_from_2000()
        {
            var qsos = new List<CertQso> { Q(1, mode: "FT8"), Q(2, mode: "RTTY"), Q(3, mode: "PSK", date: "19991231"), Q(4, mode: "CW"), Q(5, mode: "USB"), Q(6, mode: "DMR") };
            Check.Equal(1, Have(qsos, "DIGITAL"), "FT8 only");
            Check.Equal(1, Have(qsos, "RTTY"), "RTTY is an award of its own");
            Check.Equal(1, Have(qsos, "SSB"), "USB is SSB");
            Check.Equal(6, Have(qsos, "MIXED"), "Mixed takes them all");
            CertPart p = Get(qsos, "20-DIGITAL").Parts[0];
            Check.True(p.Takes("20", "FT8") && !p.Takes("20", "RTTY") && !p.Takes("40", "FT8") && !p.Takes("20", "CW"), "the cluster asks the same");
        }

        [Test] public static void Every_award_has_its_first_day()
        {
            foreach (var x in new[] { ("MIXED", "20", "SSB", "19451114", "19451113"), ("20-SSB", "20", "SSB", "19730101", "19721231"), ("17-CW", "17", "CW", "19910101", "19901231"),
                                      ("160", "160", "CW", "19750101", "19741231"), ("5B-150", "20", "SSB", "19790101", "19781231"), ("20-DIGITAL", "20", "PSK", "20000101", "19991231") })
            {
                Check.Equal(1, Have(new List<CertQso> { Q(1, x.Item2, x.Item3, x.Item4) }, x.Item1), x.Item1 + " on the first day");
                Check.Equal(0, Have(new List<CertQso> { Q(1, x.Item2, x.Item3, x.Item5) }, x.Item1), x.Item1 + " the day before");
            }
        }

        [Test] public static void Five_band_WAZ_adds_up_the_zones_of_five_bands()
        {
            var qsos = new[] { "80", "40", "20" }.SelectMany(b => Zones(40, b)).Concat(Zones(29, "15", "CW")).Concat(Zones(40, "17")).ToList();
            CertResult r = Get(qsos, "5B-150");
            Check.Equal("149/150", r.ShortStatus, "17 m is not one of the five");
            qsos.Add(Q(1, "10"));
            Check.True(Get(qsos, "5B-150").Qualifies, "150 in any combination");
            Check.Equal("150/200", Get(qsos, "5B-200").ShortStatus, "200");
        }

        [Test] public static void Ships_repeaters_and_other_countries_do_not_count()
        {
            var ship = Q(1); ship.ShipOrAir = true;
            var repeater = Q(2); repeater.Repeater = true;
            var internet = Q(3); internet.Internet = true;
            var abroad = Q(4); abroad.FromHome = false;
            var sat = Q(5); sat.Satellite = true;
            var moon = Q(6, "2"); moon.Eme = true;
            var deleted = Q(7); deleted.DeletedEntity = true;
            var qsos = new List<CertQso> { ship, repeater, internet, abroad, sat, moon, deleted };
            Check.Equal("6,7", string.Join(",", Get(qsos, "MIXED").Parts[0].Confirmed.OrderBy(z => z)), "a zone is a place, so a deleted entity counts");
            Check.Equal("5", string.Join(",", Get(qsos, "SAT").Parts[0].Confirmed), "Satellite");
            Check.Equal("6", string.Join(",", Get(qsos, "EME").Parts[0].Confirmed), "EME");
            Check.False(CertificateWatch.CanWatch(Get(qsos, "EME")) || CertificateWatch.CanWatch(Get(qsos, "SAT")), "a spot cannot tell");
            Check.True(CertificateWatch.CanWatch(Get(qsos, "20-CW")), "a spot can tell");
        }

        [Test] public static void A_paper_card_is_sent_to_the_WAZ_manager_only_when_it_is_needed()
        {
            var card = Q(40, lotw: false); card.Paper = true;
            var qsos = Zones(39); qsos.Add(card);
            CertResult r = Get(qsos, "MIXED");
            Check.Equal(39, r.Parts[0].Confirmed.Count, "a card is not a LoTW confirmation");
            Check.Equal(1, r.Parts[0].CardsToSend.Count, "but it can be sent");
            Check.True(r.ShowsPaper && !r.ShowsGranted && r.Confirmer == "LoTW" && r.OrGrant == "", "the report's words");
            qsos.Add(Q(40));
            Check.Equal(0, Get(qsos, "MIXED").Parts[0].CardsToSend.Count, "not needed any more");
            Check.Equal(WazCertificates.Evaluate(qsos, "").Count, WazCertificates.Evaluate(qsos, "").Select(x => x.Id).Distinct().Count(), "every award has its own Id");
        }
    }
}
