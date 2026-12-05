using System.Collections.Generic;
using System.Linq;

namespace HolyLogger.Tests
{
    // THE ARRL DXCC CERTIFICATES of the Potential Certificates folder: which QSOs count for which
    // certificate, by the ARRL's own rules (see ArrlCertificates.cs for where each rule comes from).
    public static class ArrlCertificatesTests
    {
        static CertQso Q(int entity, string band = "20", string mode = "SSB", string date = "20200101",
                         bool lotw = true, bool paper = false, bool sat = false, bool home = true, bool deleted = false)
            => new CertQso { Entity = entity, Band = band, Mode = mode, Date = date, Lotw = lotw, Paper = paper,
                             Satellite = sat, FromHome = home, DeletedEntity = deleted };

        static CertResult Get(List<CertQso> qsos, string id)
            => ArrlCertificates.Evaluate(qsos, "Israel").Single(r => r.Id == id);

        static List<CertQso> Countries(int count, string band = "20", string mode = "SSB", string date = "20200101",
                                       bool lotw = true, bool paper = false, int first = 1)
            => Enumerable.Range(first, count).Select(e => Q(e, band, mode, date, lotw, paper)).ToList();

        [Test] public static void One_hundred_confirmed_countries_make_DXCC_Mixed()
        {
            Check.True(Get(Countries(100), "DXCC-MIXED").Qualifies, "100 countries");
            var r = Get(Countries(99), "DXCC-MIXED");
            Check.False(r.Qualifies, "99 countries");
            Check.Equal("99/100", r.ShortStatus);
        }

        [Test] public static void A_worked_country_without_LoTW_or_card_is_not_confirmed()
        {
            var qsos = Countries(99);
            qsos.Add(Q(500, lotw: false));
            var r = Get(qsos, "DXCC-MIXED");
            Check.False(r.Qualifies, "not confirmed");
            Check.True(r.Parts[0].WorkedNotConfirmed.Contains(500), "listed as worked, not confirmed");
        }

        [Test] public static void A_paper_card_counts_but_not_for_the_LoTW_only_awards()
        {
            var qsos = Countries(100, mode: "CW", lotw: false, paper: true);
            Check.True(Get(qsos, "DXCC-CW").Qualifies, "CW by paper cards");
            var trident = Get(qsos, "DXCC-TRIDENT");
            Check.Equal(0, trident.Parts.Single(p => p.Label == "CW").Confirmed.Count, "Trident takes LoTW only");
            Check.True(trident.Notes.Any(n => n.Contains("paper card only")), "the report says why");
        }

        [Test] public static void CW_counts_only_from_1975()
        {
            var qsos = Countries(100, mode: "CW", date: "19740601");
            Check.False(Get(qsos, "DXCC-CW").Qualifies, "CW before 1975");
            Check.True(Get(qsos, "DXCC-MIXED").Qualifies, "but they count for Mixed");
        }

        [Test] public static void Satellite_QSOs_count_for_Satellite_only()
        {
            var qsos = Enumerable.Range(1, 100).Select(e => Q(e, band: "70cm", sat: true)).ToList();
            Check.True(Get(qsos, "DXCC-SAT").Qualifies, "Satellite");
            Check.False(Get(qsos, "DXCC-MIXED").Qualifies, "not Mixed");
            Check.False(Get(qsos, "DXCC-70CM").Qualifies, "not 70 cm");
        }

        [Test] public static void Sixty_metres_never_counts()
        {
            Check.False(Get(Countries(100, band: "60"), "DXCC-MIXED").Qualifies, "60 m");
        }

        [Test] public static void Modes_go_to_Phone_Digital_or_neither()
        {
            Check.True(ArrlCertificates.ModeGroupOf("FT8") == CertModeGroup.Digital, "FT8");
            Check.True(ArrlCertificates.ModeGroupOf("RTTY") == CertModeGroup.Digital, "RTTY");
            Check.True(ArrlCertificates.ModeGroupOf("FM") == CertModeGroup.Phone, "FM");
            Check.True(ArrlCertificates.ModeGroupOf("DIGITALVOICE") == CertModeGroup.Phone, "digital voice is Phone");
            Check.True(ArrlCertificates.ModeGroupOf("SSTV") == CertModeGroup.Other, "SSTV is not guessed");
            Check.True(ArrlCertificates.ModeGroupOf("cw") == CertModeGroup.Cw, "small letters");
        }

        [Test] public static void QSOs_made_from_another_country_do_not_count()
        {
            var qsos = Countries(100);
            qsos[0].FromHome = false;
            var r = Get(qsos, "DXCC-MIXED");
            Check.False(r.Qualifies, "one QSO from abroad");
            Check.True(r.Notes.Any(n => n.Contains("another country") && n.Contains("Israel")), "the report says why");
        }

        [Test] public static void Deleted_countries_count_for_Mixed_but_not_for_5_Band()
        {
            var qsos = new List<CertQso>();
            foreach (string b in ArrlCertificates.FiveBands)
                qsos.AddRange(Countries(100, band: b));
            qsos.First().DeletedEntity = true;
            foreach (var q in qsos.Where(x => x.Entity == qsos.First().Entity)) q.DeletedEntity = true;

            Check.True(Get(qsos, "DXCC-MIXED").Qualifies, "Mixed");
            var five = Get(qsos, "DXCC-5B");
            Check.False(five.Qualifies, "5-Band: every band is one deleted country short");
            Check.Equal("0/5", five.ShortStatus);
            Check.True(five.Notes.Any(n => n.Contains("deleted")), "the report says why");
        }

        [Test] public static void The_Challenge_adds_up_countries_on_each_band()
        {
            var qsos = new List<CertQso>();
            foreach (string b in ArrlCertificates.TenBands)
                qsos.AddRange(Countries(99, band: b));
            var r = Get(qsos, "DXCC-CHAL");
            Check.Equal(990, r.Points);
            Check.False(r.Qualifies, "990 points");
            qsos.AddRange(Countries(10, band: "20", first: 200));
            Check.True(Get(qsos, "DXCC-CHAL").Qualifies, "1,000 points");
        }
    }
}
