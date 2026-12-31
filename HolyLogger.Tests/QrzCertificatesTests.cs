using System.Collections.Generic;
using System.Linq;

namespace HolyLogger.Tests
{
    // THE QRZ OPERATING AWARDS of the Potential Certificates folder (see QrzCertificates.cs for each rule).
    public static class QrzCertificatesTests
    {
        static CertQso Q(int entity, string band = "20", bool qrz = true, string date = "20200101", string call = "K1ABC",
                         string state = null, string grid = null, string county = null, string myLoc = null,
                         bool home = true, bool sat = false, bool rpt = false, bool internet = false, bool ship = false,
                         bool deleted = false)
            => new CertQso { Entity = entity, Band = band, Mode = "SSB", Date = date, Qrz = qrz, Call = call, State = state,
                             Grid = grid, County = county, MyLocator = myLoc, FromHome = home, Satellite = sat, Repeater = rpt,
                             Internet = internet, ShipOrAir = ship, DeletedEntity = deleted };

        static List<CertResult> All(List<CertQso> qsos)
            => QrzCertificates.Evaluate(qsos, "Israel", Enumerable.Range(1, 530).Where(c => QrzCertificates.ArrlContinent(c) != null));

        static CertResult Get(List<CertQso> qsos, string id) => All(qsos).Single(r => r.Id == id);

        static List<CertQso> Countries(int count) => Enumerable.Range(1, 530).Where(c => QrzCertificates.ArrlContinent(c) != null)
                                                              .Take(count).Select(c => Q(c)).ToList();

        [Test] public static void Only_the_dated_QRZ_awards_are_listed()
        {
            var ids = All(Countries(1)).Select(r => r.Id).ToArray();
            Check.Equal(18, ids.Length, "19 on qrz.com/awards, less 12 Days 2026 (no dates published)");
            Check.False(ids.Contains("QRZ-12DQ26"), "no 2026 edition");
            Check.True(All(Countries(1)).All(r => r.ApplyNote.Contains("QRZ member")), "membership said");
        }

        // EVERY CERTIFICATE HAS THE CLUSTER ALERT, or says why not (his rule, 2026-12-08).
        [Test] public static void Every_award_has_a_cluster_alert_or_says_why_not()
        {
            var all = All(Countries(1));
            foreach (var r in all)
                Check.True(CertificateWatch.CanWatch(r) || CertificateWatch.WhyNot(r).Length > 0, r.Id);
            Check.False(CertificateWatch.CanWatch(all.Single(r => r.Id == "QRZ-QRZ30")), "any QSO counts: every spot would ring");
            Check.False(CertificateWatch.CanWatch(all.Single(r => r.Id == "QRZ-12DQ25")), "any QSO counts");
            foreach (string id in new[] { "QRZ-DXWA", "QRZ-MRCEU", "QRZ-WCA", "QRZ-USA", "QRZ-USCA", "QRZ-USA250", "QRZ-GSA" })
                Check.True(CertificateWatch.CanWatch(all.Single(r => r.Id == id)), id);
            Check.Equal("CA, Los Angeles", QrzCertificates.CountyKey("ca", "LOS  ANGELES"), "a QRZ county, written as the log's");
            Check.Equal("K0ABC on 20 m", QrzCertificates.StationKey("k0abc/p", "20"), "a station once per band");
            Check.Equal("20260101", all.Single(r => r.Id == "QRZ-USA250").WindowStart, "the alert knows 2026");
        }

        // 4 m has its own place in the statistics, between 6 m and 2 m, and not under "Other" (his wish, 2026-12-14).
        [Test] public static void Four_metres_has_its_place_in_the_band_lists()
        {
            foreach (var (type, field) in new[] { (typeof(StatisticsWindow), "PivotBands"), (typeof(StatisticsWindow), "MapBandOrder"), (typeof(QrzCertificates), "CreditBands") })
            {
                var bands = (string[])type.GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
                int i = System.Array.IndexOf(bands, "4");
                Check.True(i > 0 && bands[i - 1] == "6" && bands[i + 1] == "2", field);
            }
            var normalize = typeof(StatisticsWindow).GetMethod("NormalizeBand", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Check.Equal("4", (string)normalize.Invoke(null, new object[] { "4M" }), "as the log writes it");
        }

        // "What to do next" must not send anybody to work QSOs for an award whose days are over.
        [Test] public static void An_award_whose_days_are_over_is_known()
        {
            var after = new System.DateTime(2026, 12, 31, 0, 0, 0, System.DateTimeKind.Utc);
            var last = new System.DateTime(2026, 12, 30, 23, 59, 0, System.DateTimeKind.Utc);
            var five = Enumerable.Range(1, 5).Select(i => Q(291, qrz: false, date: "20260601", call: "K" + i + "ABC")).ToList();
            var r = Get(five, "QRZ-USA250");
            Check.False(r.WindowOver(last), "30 December is the last day");
            Check.True(r.OutOfReach(after), "5 stations of 250, and the days are over");
            var days = Enumerable.Range(1, 12).Select(d => Q(291, qrz: false, date: "202212" + d.ToString("00"))).ToList();
            Check.False(Get(days, "QRZ-12DQ22").OutOfReach(after), "12 days worked: confirmations can still do it");
            Check.False(Get(five, "QRZ-DXWA").WindowOver(after), "no last day");
        }

        [Test] public static void Only_QRZ_Logbook_confirmations_count()
        {
            Check.True(Get(Countries(100), "QRZ-DXWA").Qualifies, "100 countries");
            var r = Get(Countries(100).Select(q => { q.Qrz = false; q.Lotw = true; q.Paper = true; return q; }).ToList(), "QRZ-DXWA");
            Check.False(r.Qualifies, "LoTW and paper do not count");
            Check.Equal(100, r.Parts[0].WorkedNotConfirmed.Count, "worked, waiting");
            Check.False(r.ShowsPaper, "no paper column");
            Check.Equal("QRZ", r.Confirmer);
        }

        [Test] public static void Relays_ships_old_QSOs_and_deleted_countries_do_not_count_for_DX_World()
        {
            var qsos = Countries(99);
            qsos.Add(Q(500, sat: true));
            qsos.Add(Q(501, rpt: true));
            qsos.Add(Q(502, internet: true));
            qsos.Add(Q(503, ship: true));
            qsos.Add(Q(504, date: "19451115"));
            qsos.Add(Q(505, deleted: true));
            qsos.Add(Q(506, home: false));
            var r = Get(qsos, "QRZ-DXWA");
            Check.Equal(99, r.Parts[0].Confirmed.Count);
            Check.Equal(7, r.Notes.Count, "each said");
            qsos.Add(Q(507, date: "19451116"));
            Check.True(Get(qsos, "QRZ-DXWA").Qualifies, "16 November 1945 counts");
        }

        [Test] public static void Master_of_Radio_Communications_counts_a_country_once_per_band()
        {
            var sa = Enumerable.Range(1, 530).Where(c => QrzCertificates.ArrlContinent(c) == "SA").Take(10).ToList();
            var qsos = new List<CertQso>();
            foreach (string b in new[] { "20", "40", "15" }) qsos.AddRange(sa.Select(c => Q(c, band: b)));
            qsos.Add(Q(sa[0], band: "20"));   // the same again: no more credit
            var r = Get(qsos, "QRZ-MRCSA");
            Check.Equal(30, r.Points, "10 countries x 3 bands");
            Check.True(r.Qualifies, "30 credits for South America");
            Check.True(r.TakesDeleted, "deleted countries count here");
            Check.Equal(0, Get(qsos, "QRZ-MRCEU").Points, "not European");
            Check.True(r.AllowedUnits.All(c => QrzCertificates.ArrlContinent(c) == "SA"), "rows: South America only");
        }

        [Test] public static void Two_continent_countries_count_for_no_continent()
        {
            Check.Equal(null, QrzCertificates.ArrlContinent(390), "Turkey: EU/AS on the ARRL list");
            Check.Equal(null, QrzCertificates.ArrlContinent(159), "Maldives: AS/AF");
            Check.Equal(null, QrzCertificates.ArrlContinent(522), "Kosovo: not on the list");
            Check.Equal("AS", QrzCertificates.ArrlContinent(336), "Israel");
            var r = Get(new List<CertQso> { Q(390) }, "QRZ-MRCEU");
            Check.Equal(0, r.Points);
            Check.True(r.Notes.Any(n => n.Contains("two continents")), "said why");
        }

        [Test] public static void World_Continents_needs_the_six_not_Antarctica()
        {
            var six = new[] { "AF", "AS", "EU", "NA", "OC", "SA" }
                .Select(k => Q(Enumerable.Range(1, 530).First(c => QrzCertificates.ArrlContinent(c) == k))).ToList();
            Check.True(Get(six, "QRZ-WCA").Qualifies, "six continents");
            Check.False(Get(six.Take(5).ToList(), "QRZ-WCA").Qualifies, "five");
            Check.Equal(0, Get(new List<CertQso> { Q(13) }, "QRZ-WCA").Parts[0].Qsos.Count, "Antarctica is not one of the six");
        }

        [Test] public static void Grid_squares_must_be_worked_from_one_square()
        {
            var grids = Enumerable.Range(0, 100).Select(i => Q(291, grid: "FN" + (i / 10) + (i % 10), myLoc: "KM72OR")).ToList();
            Check.True(Get(grids, "QRZ-GSA").Qualifies, "100 squares from KM72");
            grids[0].MyLocator = "KM71OR";    // another square, about 110 km away
            var r = Get(grids, "QRZ-GSA");
            Check.Equal(99, r.Parts[0].Confirmed.Count, "not from the main square");
            grids[0].MyLocator = null;
            Check.Equal(100, Get(grids, "QRZ-GSA").Parts[0].Confirmed.Count, "no My Locator: counted, with a note");
            Check.True(Get(grids, "QRZ-GSA").Notes.Any(n => n.Contains("could not be checked")), "said");
            grids[1].Grid = "AA00AA";
            Check.Equal(99, Get(grids, "QRZ-GSA").Parts[0].Confirmed.Count, "AA00 is no place");
        }

        [Test] public static void USA_250_counts_a_station_once_per_band_in_2026()
        {
            var qsos = Enumerable.Range(0, 250).Select(i => Q(291, call: "K" + i + "ABC", date: "20260315")).ToList();
            Check.True(Get(qsos, "QRZ-USA250").Qualifies, "250 stations");
            qsos[0].Date = "20261231";        // 00:00 UTC 31 December ends it
            Check.False(Get(qsos, "QRZ-USA250").Qualifies, "31 December is out");
            qsos[0].Date = "20260315";
            qsos[1].Call = "K0ABC/P";         // the same station as K0ABC, same band
            Check.Equal(249, Get(qsos, "QRZ-USA250").Parts[0].Confirmed.Count, "once per band");
            qsos[1].Band = "40";
            Check.Equal(250, Get(qsos, "QRZ-USA250").Parts[0].Confirmed.Count, "again on another band");
            Check.Equal(0, Get(new List<CertQso> { Q(336, date: "20260315") }, "QRZ-USA250").Parts[0].Qsos.Count, "not US");
            Check.Equal(1, Get(new List<CertQso> { Q(202, date: "20260315") }, "QRZ-USA250").Parts[0].Qsos.Count, "Puerto Rico is");
        }

        [Test] public static void States_counties_QSOs_and_days()
        {
            Check.Equal(1, Get(new List<CertQso> { Q(291, state: "DC") }, "QRZ-USA").Parts[0].Confirmed.Count, "DC counts as Maryland");
            var counties = new List<CertQso> { Q(291, county: "CA,Los Angeles"), Q(291, county: "ca, los  angeles"), Q(291, county: "XX,Nowhere") };
            Check.Equal(1, Get(counties, "QRZ-USCA").Parts[0].Confirmed.Count, "one county, written two ways; XX is no state");
            Check.True(Get(Countries(25), "QRZ-WRFA").Qualifies, "25 QSOs");
            Check.False(Get(Countries(25), "QRZ-QRZ30").Qualifies, "30 needed");
            var days = Enumerable.Range(1, 12).Select(d => Q(291, date: "202212" + d.ToString("00"))).ToList();
            Check.True(Get(days, "QRZ-12DQ22").Qualifies, "12 days in December 2022");
            Check.False(Get(days, "QRZ-12DQ23").Qualifies, "not that winter");
            days.Add(Q(291, date: "20221201"));
            Check.Equal(12, Get(days, "QRZ-12DQ22").Parts[0].Confirmed.Count, "a day counts once");
        }
    }
}
