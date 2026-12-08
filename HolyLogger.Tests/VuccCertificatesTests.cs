using System.Collections.Generic;
using System.Linq;

namespace HolyLogger.Tests
{
    // THE ARRL's VUCC in the Potential Certificates folder (see VuccCertificates.cs for each rule).
    public static class VuccCertificatesTests
    {
        static CertQso Q(string grid, string band = "6", bool lotw = true, string date = "20200101", string myLoc = "KM72OR",
                         bool sat = false, bool rpt = false, bool internet = false, string call = "K1ABC",
                         bool paper = false, bool granted = false, bool home = true)
            => new CertQso { Entity = 291, Band = band, Mode = "SSB", Date = date, Lotw = lotw, Grid = grid, MyLocator = myLoc,
                             Satellite = sat, Repeater = rpt, Internet = internet, Call = call, Paper = paper,
                             VuccGranted = granted, FromHome = home };

        static List<CertQso> Grids(int n, string band = "6", bool sat = false)
            => Enumerable.Range(0, n).Select(i => Q("FN" + (i / 10) + (i % 10), band, sat: sat)).ToList();

        static CertResult Get(List<CertQso> qsos, string id) => VuccCertificates.Evaluate(qsos).Single(r => r.Id == id);

        [Test] public static void Every_band_of_the_rules_is_listed_with_its_number()
        {
            var all = VuccCertificates.Evaluate(Grids(1));
            Check.Equal(18, all.Count, "6 m, 2 m, Satellite, 222, 432, 902, 1296, 2.3 G ... 241 G, Laser");
            Check.Equal(100, all.Single(r => r.Id == "VUCC-6").Parts[0].Needed, "6 m");
            Check.Equal(50, all.Single(r => r.Id == "VUCC-70cm").Parts[0].Needed, "432 MHz");
            Check.Equal(25, all.Single(r => r.Id == "VUCC-23cm").Parts[0].Needed, "1296 MHz");
            Check.Equal(10, all.Single(r => r.Id == "VUCC-13cm").Parts[0].Needed, "2.3 GHz");
            Check.Equal(5, all.Single(r => r.Id == "VUCC-3cm").Parts[0].Needed, "10 GHz");
            Check.True(all.All(r => r.Provider == "ARRL" && r.Family == "VUCC"), "in the ARRL folder");
            Check.True(CertificateWatch.CanWatch(all.Single(r => r.Id == "VUCC-6")), "6 m: grid from QRZ");
            Check.False(CertificateWatch.CanWatch(all.Single(r => r.Id == "VUCC-SAT")), "Satellite: a spot does not say it");
        }

        [Test] public static void Grid_squares_on_one_band_count_once()
        {
            var qsos = Grids(100);
            qsos.Add(Q("FN00"));
            Check.True(Get(qsos, "VUCC-6").Qualifies, "100 squares on 6 m");
            Check.False(Get(Grids(100, "2"), "VUCC-6").Qualifies, "2 m is another award");
            Check.True(Get(Grids(100, "2"), "VUCC-2").Qualifies, "2 m");
            Check.Equal(1, Get(new List<CertQso> { Q("FN31pr") }, "VUCC-6").Parts[0].Confirmed.Count, "a 6-character locator is its square");
            Check.Equal(0, Get(new List<CertQso> { Q("AA00aa") }, "VUCC-6").Parts[0].Qsos.Count, "AA00 is no place");
        }

        [Test] public static void Satellites_count_only_for_the_Satellite_award()
        {
            var sats = Grids(100, "2", sat: true);
            Check.Equal(0, Get(sats, "VUCC-2").Parts[0].Qsos.Count, "not on 2 m");
            Check.True(Get(sats, "VUCC-SAT").Qualifies, "Satellite");
        }

        [Test] public static void Old_repeater_Internet_and_aircraft_QSOs_do_not_count_but_ships_do()
        {
            var qsos = new List<CertQso>
            {
                Q("FN00", date: "19821231"), Q("FN01", rpt: true), Q("FN02", internet: true), Q("FN03", call: "K1ABC/AM"),
                Q("FN04", call: "K1ABC/MM"), Q("FN05", date: "19830101"),
            };
            var r = Get(qsos, "VUCC-6");
            Check.Equal(2, r.Parts[0].Confirmed.Count, "the ship and 1 January 1983");
            Check.Equal(4, r.Notes.Count, "each said");
        }

        [Test] public static void QSOs_must_be_made_within_200_km_of_each_other()
        {
            var qsos = new List<CertQso> { Q("FN00"), Q("FN01"), Q("FN02", myLoc: "KM72GR"), Q("FN03", myLoc: "KM62OR") };
            // KM72GR is about 62 km from KM72OR (in), KM62OR about 187 km (out).
            Check.Equal(3, Get(qsos, "VUCC-6").Parts[0].Confirmed.Count);
            Check.Equal(4, Get(new List<CertQso> { Q("FN00"), Q("FN01"), Q("FN02"), Q("FN03", myLoc: null) }, "VUCC-6").Parts[0].Confirmed.Count,
                        "no My Locator: counted, with a note");
            Check.Equal(0, Get(new List<CertQso> { Q("FN00", myLoc: null, home: false) }, "VUCC-6").Parts[0].Qsos.Count,
                        "from another country, no locator");
        }

        [Test] public static void A_paper_card_counts_once_it_is_credited()
        {
            var r = Get(new List<CertQso> { Q("FN00", lotw: false, paper: true) }, "VUCC-6");
            Check.Equal(0, r.Parts[0].Confirmed.Count, "a card not yet checked");
            Check.Equal(1, r.Parts[0].CardsToSend.Count, "a card to send");
            Check.Equal("a VUCC awards manager", r.CardsTo);
            Check.Equal(1, Get(new List<CertQso> { Q("FN00", lotw: false, paper: true, granted: true) }, "VUCC-6").Parts[0].Confirmed.Count, "credited");
        }
    }
}
