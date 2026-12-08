using System.Collections.Generic;
using System.Linq;

namespace HolyLogger.Tests
{
    // THE eQSL eAWARDS of the Potential Certificates folder (see EqslCertificates.cs for each rule).
    public static class EqslCertificatesTests
    {
        static CertQso Q(int entity, string band = "20", string mode = "SSB", bool eqsl = true, bool ag = true,
                         string cont = "EU", int zone = 14, bool sat = false, bool deleted = false,
                         bool internet = false)
            => new CertQso { Entity = entity, Band = band, Mode = mode, Date = "20200101", Eqsl = eqsl, Ag = ag,
                             Continent = cont, CqZone = zone, Satellite = sat, DeletedEntity = deleted, Internet = internet };

        static CertResult Get(List<CertQso> qsos, string id)
            => EqslCertificates.Evaluate(qsos, "Israel", true).Single(r => r.Id == id);

        static List<CertQso> Countries(int count, string band = "20", string mode = "SSB", bool ag = true)
            => Enumerable.Range(1, count).Select(e => Q(e, band, mode, ag: ag)).ToList();

        [Test] public static void Only_eQSLs_from_AG_stations_count()
        {
            Check.True(Get(Countries(100), "EQSL-EDX100").Qualifies, "100 AG countries");
            var r = Get(Countries(100, ag: false), "EQSL-EDX100");
            Check.False(r.Qualifies, "no AG, no award");
            Check.Equal(100, r.Parts[0].WorkedNotConfirmed.Count, "worked, not counted");
            Check.Equal(100, r.NotAgUnits, "said why");
            Check.True(Get(Countries(25), "EQSL-EDX").Qualifies, "eDX starts at 25");
        }

        [Test] public static void Deleted_countries_and_Internet_QSOs_do_not_count()
        {
            var qsos = Countries(99);
            qsos.Add(Q(500, deleted: true));
            qsos.Add(Q(501, internet: true));
            Check.Equal(99, Get(qsos, "EQSL-EDX100").Parts[0].Confirmed.Count);
        }

        // Only the six eAwards whose rules eQSL publishes; endorsement rules are not published.
        [Test] public static void Only_the_published_eAwards_are_listed_and_60_m_counts()
        {
            var ids = EqslCertificates.Evaluate(Countries(1), "Israel", true).Select(r => r.Id).OrderBy(x => x).ToArray();
            Check.Equal("EQSL-EDX,EQSL-EDX100,EQSL-EWAC,EQSL-EWAC-ALL7,EQSL-EWAS,EQSL-EZ40", string.Join(",", ids));
            Check.True(Get(Countries(100, band: "60"), "EQSL-EDX100").Qualifies, "60 m counts for eQSL");
            Check.True(Get(Countries(1), "EQSL-EDX100").Parts[0].Takes("60", "SSB"), "the cluster watch takes 60 m here");
            Check.True(Get(Countries(1), "EQSL-EZ40").ApplyNote.Contains("Gold"), "eZ40: Bronze or Silver with AG, or Gold");
        }

        [Test] public static void Continents_and_zones_are_counted()
        {
            var six = new[] { "AF", "AS", "EU", "NA", "OC", "SA" }.Select((c, i) => Q(i + 1, cont: c)).ToList();
            Check.True(Get(six, "EQSL-EWAC").Qualifies, "any 6 continents");
            Check.False(Get(six, "EQSL-EWAC-ALL7").Qualifies, "all 7 needs Antarctica");
            six.Add(Q(99, cont: "AN"));
            Check.True(Get(six, "EQSL-EWAC-ALL7").Qualifies, "with Antarctica");

            var zones = Enumerable.Range(1, 40).Select(z => Q(z, zone: z)).ToList();
            Check.True(Get(zones, "EQSL-EZ40").Qualifies, "40 zones");
            Check.False(Get(zones.Take(39).ToList(), "EQSL-EZ40").Qualifies, "39 zones");
        }

        [Test] public static void eWAC_fixed_continents()
        {
            Check.Equal("EU", EqslCertificates.WacContinent("AS", "Italy", "IG9A"));
            Check.Equal("AS", EqslCertificates.WacContinent("", "Maldives", "8Q7AA"));
            Check.Equal("EU", EqslCertificates.WacContinent("AS", "Turkey", "TA1AB"));
            Check.Equal("AS", EqslCertificates.WacContinent("EU", "Turkey", "TA2AB"));
        }

        [Test] public static void Country_and_zone_awards_can_ring_in_the_cluster()
        {
            var all = EqslCertificates.Evaluate(Countries(5), "Israel", true);
            Check.True(CertificateWatch.CanWatch(all.Single(r => r.Id == "EQSL-EDX100")), "eDX100");
            Check.True(CertificateWatch.CanWatch(all.Single(r => r.Id == "EQSL-EWAS")), "eWAS: the state from QRZ (his rule, 2026-12-08)");
            Check.True(CertificateWatch.CanWatch(all.Single(r => r.Id == "EQSL-EZ40")), "eZ40, for one-zone countries");
            Check.True(CertificateWatch.CanWatch(all.Single(r => r.Id == "EQSL-EWAC")), "eWAC: every certificate (his rule, 2026-12-08)");
            Check.Equal(0, CertificateWatch.ZoneForSure("4X/W1AW"), "a stroke call: zone not sure");
        }
    }
}
