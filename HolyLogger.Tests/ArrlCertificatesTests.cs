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

        // 4X1ZQ's table: the same country on two bands counts once in "All".
        [Test] public static void Confirmed_countries_are_counted_by_band_and_mode()
        {
            var qsos = new List<CertQso> { Q(1), Q(1), Q(1, "70cm"), Q(2), Q(2, "20", "CW"), Q(3, "160", "FT8"), Q(4, "20", "SSB", "20200101", false) };
            CertGrid g = ArrlCertificates.BandModeGrid(Get(qsos, "DXCC-MIXED"));
            Check.Equal("160,20,70cm", string.Join(",", g.Bands), "bands, longest wave first");
            Check.Equal("Phone,Cw,Digital", string.Join(",", g.Modes), "modes");
            Check.Equal("0,2,1,2", string.Join(",", Enumerable.Range(0, 4).Select(b => g.Units[0, b])), "Phone");
            Check.Equal("0,1,0,1", string.Join(",", Enumerable.Range(0, 4).Select(b => g.Units[1, b])), "CW");
            Check.Equal("1,2,1,3", string.Join(",", Enumerable.Range(0, 4).Select(b => g.Units[3, b])), "All: every country once");
            Check.Equal(3, g.Qsos[0, 1].Count, "the QSOs behind 20m Phone");
            Check.Equal(0, ArrlCertificates.BandModeGrid(Get(new List<CertQso>(), "DXCC-MIXED")).Bands.Count, "an empty log");
        }

        // Every cell against the plain question, asked of every QSO: the same QSOs, in the same order, and the same count.
        [Test] public static void The_band_and_mode_table_of_a_large_log_is_right_in_every_cell()
        {
            string[] bands = { "160", "80", "40", "20", "10", "6", "70cm", "" }, modes = { "CW", "cw", "SSB", "USB", "FT8", "RTTY", "SSTV", "ATV", " CW ", "", null };
            var rnd = new System.Random(7);
            var qsos = Enumerable.Range(0, 30000).Select(i => new CertQso { Entity = 291, State = "CA,TX,FL,NY,OH".Split(',')[rnd.Next(5)],
                Band = bands[rnd.Next(8)], Mode = modes[rnd.Next(11)], Date = "20200101", Lotw = rnd.Next(3) > 0 }).ToList();
            qsos.AddRange(Enumerable.Range(0, 30000).Select(i => new CertQso { Entity = 1 + rnd.Next(290), Band = bands[rnd.Next(8)], Mode = modes[rnd.Next(11)], Date = "20200101", Lotw = true }));
            foreach (string id in new[] { "DXCC-MIXED", "WAS-MIXED" })
            {
                CertResult r = Get(qsos, id);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                CertGrid g = ArrlCertificates.BandModeGrid(r);
                System.Console.WriteLine("      " + id + ": " + clock.ElapsedMilliseconds + " ms");
                var all = r.Parts.SelectMany(p => p.ConfirmedList).Where(q => !string.IsNullOrEmpty(q.Band)).Distinct().ToList();
                Check.True(all.Count > 10000 && g.Modes.Count >= 3 && g.Bands.Count == 7, id + ": there is something to compare");
                for (int m = 0; m <= g.Modes.Count; m++)
                    for (int b = 0; b <= g.Bands.Count; b++)
                    {
                        var here = all.Where(q => (m == g.Modes.Count || ArrlCertificates.ModeGroupOf(q.Mode, r.States) == g.Modes[m]) && (b == g.Bands.Count || q.Band == g.Bands[b])).ToList();
                        Check.True(here.SequenceEqual(g.Qsos[m, b]), id + " QSOs " + m + "," + b);
                        Check.Equal(here.Select(r.UnitOf).Distinct().Count(), g.Units[m, b], id + " count " + m + "," + b);
                    }
            }
        }

        // 4X1ZQ's second table: which states, on which band.
        [Test] public static void The_states_are_shown_by_band()
        {
            CertQso S(string state, string band, bool lotw) => new CertQso { Entity = 291, State = state, Band = band, Mode = "SSB", Date = "20200101", Lotw = lotw, FromHome = true };
            var qsos = new List<CertQso> { S("FL", "20", true), S("FL", "40", false), S("TX", "6", false), S("TX", "6", true) };
            CertResult r = Get(qsos, "WAS-MIXED");
            var fifty = Enumerable.Range(1, 50).ToList();
            UnitBands t = ArrlCertificates.UnitsByBand(r, fifty);
            Check.Equal("160,80,40,30,20,17,15,12,10,6,2,70cm", string.Join(",", t.Bands), "always these bands, and no 60 m for the ARRL");
            r.Parts[0].SixtyCounts = true;
            Check.Equal("160,80,60,40,30,20,17,15,12,10,6,2,70cm", string.Join(",", ArrlCertificates.UnitsByBand(r, fifty).Bands), "60 m where it counts (eQSL, QRZ)");
            r.Parts[0].SixtyCounts = false;
            qsos.Add(S("TX", "1.25", false));
            Check.Equal("2,1.25,70cm", string.Join(",", ArrlCertificates.UnitsByBand(Get(qsos, "WAS-MIXED"), fifty).Bands.Skip(10)), "another band when worked");
            Check.Equal(1, t.ConfirmedOn(4), "20 m");
            Check.Equal(0, t.ConfirmedOn(2), "40 m is only worked");
            Check.Equal(2, t.ConfirmedOn(12), "all bands");
            var rows = UnitsByBandWindow.Rows(r, t, ArrlCertificates.StateName, ArrlCertificates.StateCode);
            Check.Equal(50, rows.Count, "states");
            Check.Equal("✖✖W✖✔✖✖✖✖✖✖✖✔", string.Concat(rows.Single(x => x.Code == "FL").Marks.Select(m => m.Sign)), "Florida");
            Check.Equal(1, rows.Single(x => x.Name == "Texas").Marks[9].Qsos.Count, "the confirmed QSO opens, not the other");
            Check.True(ArrlCertificates.HasUnitsByBand(r), "WAS Mixed has the table");
            foreach (string id in new[] { "WAS-6", "WAS-5B", "WAS-TRIPLE" })
                Check.False(ArrlCertificates.HasUnitsByBand(Get(qsos, id)), id + " does not need it");
        }

        // 4X1ZQ, 2027-01-01: the same table for the entities.
        [Test] public static void The_entities_are_shown_by_band()
        {
            var gone = Q(99, "20"); gone.DeletedEntity = true;
            var card = Q(3, "40", "SSB", "20200101", false, true);
            var qsos = new List<CertQso> { Q(1, "20"), Q(1, "40", "SSB", "20200101", false), Q(3, "60"), card, gone };
            var there = new[] { 1, 3, 10 };
            CertResult r = Get(qsos, "DXCC-MIXED");
            UnitBands t = ArrlCertificates.UnitsByBand(r, there);
            Check.Equal("1,3,10,99", string.Join(",", t.Units), "every entity, and the deleted one that counts");
            Check.False(t.Bands.Contains("60"), "the ARRL does not count 60 m");
            var rows = UnitsByBandWindow.Rows(r, t, u => "E" + (100 - u), u => u.ToString());
            Check.Equal("99,10,3,1", string.Join(",", rows.Select(x => x.Code)), "by name");
            Check.Equal("1,3,10,99", string.Join(",", rows.OrderBy(x => x.CodeOrder).Select(x => x.Code)), "the number sorts as a number");
            System.Func<string, string> marks = code => string.Concat(rows.Single(x => x.Code == code).Marks.Select(m => m.Sign));
            Check.Equal("✖✖W✖✔✖✖✖✖✖✖✖✔", marks("1")); Check.Equal("✖✖W✖✖✖✖✖✖✖✖✖W", marks("3"), "a paper card is not a confirmation"); Check.Equal("✖✖✖✖✖✖✖✖✖✖✖✖✖", marks("10"), "never worked");
            foreach (string id in new[] { "DXCC-CW", "DXCC-PHONE", "DXCC-DIGITAL" }) Check.True(ArrlCertificates.HasUnitsByBand(Get(qsos, id)), id);
            foreach (string id in new[] { "DXCC-20", "DXCC-5B", "DXCC-10B", "DXCC-CHAL", "DXCC-TRIDENT", "DXCC-SAT" }) Check.False(ArrlCertificates.HasUnitsByBand(Get(qsos, id)), id);
        }

        // 4X1ZQ, 2027-01-01: a G in the same table where the ARRL has granted it.
        [Test] public static void The_entities_by_band_show_what_the_ARRL_granted()
        {
            var credit = Q(1, "20"); credit.Granted = true;
            var qsos = new List<CertQso> { credit, Q(1, "20"), Q(1, "40"), Q(3, "20"), Q(10, "20", "SSB", "20200101", false) };
            System.Func<string, int[], string> marks = (id, anyhow) =>
            {
                CertResult r = Get(qsos, id);
                var rows = UnitsByBandWindow.Rows(r, ArrlCertificates.UnitsByBand(r, new[] { 1, 3, 10 }), u => "E" + u.ToString("00"), u => u.ToString(), anyhow);
                return string.Join(" ", rows.Select(x => x.Marks[2].Sign + x.Marks[4].Sign + x.Marks.Last().Sign));
            };
            Check.Equal("✔GG ✖✔✔ ✖WW", marks("DXCC-MIXED", null), "G only on the band of the credited QSO, and under All");
            Check.Equal("✔GG ✖✔G ✖WW", marks("DXCC-MIXED", new[] { 3, 10 }), "a credit with no QSO here: only under All, and only in place of a tick");
            qsos.ForEach(q => q.Lotw = false);
            Check.Equal("WGG ✖WW ✖WW", marks("DXCC-MIXED", new[] { 3 }), "granted and nothing else is a G; worked and granted elsewhere stays W");
            var usa = new CertQso { Entity = 291, State = "FL", Band = "20", Mode = "SSB", Date = "20200101", Lotw = true, Granted = true, FromHome = true };
            CertResult was = Get(new List<CertQso> { usa }, "WAS-MIXED");
            Check.Equal("✔", UnitsByBandWindow.Rows(was, ArrlCertificates.UnitsByBand(was, new[] { 1 }), ArrlCertificates.StateName, ArrlCertificates.StateCode, new[] { 1 }).Single(x => x.Code == "FL").Marks[4].Sign, "a DXCC credit says nothing for WAS");
        }

        // WHAT TO DO NEXT and the Granted column say the same. Israel is confirmed here, and granted on another QSO.
        [Test] public static void Advice_never_says_not_granted_about_an_entity_with_a_G()
        {
            const System.Reflection.BindingFlags Own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var other = new HolyParser.QSO { DXCall = "4X1AA", Date = "20200101", CreditGranted = "DXCC" };
            var israel = new DXCCManager.DXCC { Name = "Israel", Entity = "4X", DxccCode = 336 };
            var window = (StatisticsWindow)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(StatisticsWindow));
            System.Action<string, object> put = (name, value) => typeof(StatisticsWindow).GetField(name, Own).SetValue(window, value);
            put("_isFiltered", true);      // so the database is not asked
            put("_allQsos", new System.Collections.ObjectModel.ObservableCollection<HolyParser.QSO> { other });
            put("_qsoDxcc", new Dictionary<HolyParser.QSO, DXCCManager.DXCC> { { other, israel } });
            System.Func<List<CertQso>, string, string> advice = (list, id) => (string)typeof(StatisticsWindow)
                .GetMethod("GrantedAdvice", Own).Invoke(window, new object[] { Get(list, id), true });

            var qsos = Enumerable.Range(1001, 100).Select(e => Q(e, "20", "CW")).ToList();
            foreach (var q in qsos) q.Granted = true;
            qsos.Add(Q(336, "20", "CW"));
            string mixed = advice(qsos, "DXCC-MIXED");
            Check.True(mixed.Contains("granted you 101 "), mixed);
            Check.False(mixed.Contains("not granted yet"), mixed);

            string cw = advice(qsos, "DXCC-CW");           // the other QSO does not say in which mode
            Check.True(cw.Contains("granted you 100 ") && cw.Contains("1 more is confirmed but not granted yet"), cw);

            qsos.Add(Q(2001, "20", "CW"));                 // and a really new one is still told
            Check.True(advice(qsos, "DXCC-MIXED").Contains("1 more is confirmed but not granted yet"), "a new one");
        }

        // The Granted column: only the QSO's own band and mode, and never for states.
        [Test] public static void Granted_entities_are_known_for_each_band_and_mode()
        {
            var g = Q(1, "20", "SSB"); g.Granted = true;
            var qsos = new List<CertQso> { g, Q(1, "40", "CW"), Q(2) };
            Check.Equal("1", string.Join(",", Get(qsos, "DXCC-MIXED").Parts[0].GrantedUnits), "Mixed");
            Check.Equal(0, Get(qsos, "DXCC-CW").Parts[0].GrantedUnits.Count, "not on CW");
            Check.Equal("20 m", string.Join(",", Get(qsos, "DXCC-5B").Parts.Where(p => p.GrantedUnits.Count > 0).Select(p => p.Label)), "20 m only");
            Check.True(Get(qsos, "DXCC-MIXED").ShowsGranted, "the column is there");
            Check.False(Get(qsos, "WAS-MIXED").ShowsGranted, "a DXCC grant says nothing about states");
        }

        [Test] public static void One_hundred_confirmed_countries_make_DXCC_Mixed()
        {
            Check.True(Get(Countries(100), "DXCC-MIXED").Qualifies, "100 countries");
            var r = Get(Countries(99), "DXCC-MIXED");
            Check.False(r.Qualifies, "99 countries");
            Check.Equal("99/100", r.ShortStatus);
        }

        // HONOR ROLL: the current DXCC list less 9; #1 Honor Roll: all of it. Deleted countries never count.
        [Test] public static void Honor_Roll_needs_the_current_list_less_9_and_number_1_needs_all()
        {
            var qsos = Countries(331);
            Check.True(ArrlCertificates.Evaluate(qsos, "Israel", 340).Single(r => r.Id == "HR-MIXED").Qualifies, "331 of 340");
            var top = ArrlCertificates.Evaluate(qsos, "Israel", 340).Single(r => r.Id == "HR1-MIXED");
            Check.False(top.Qualifies, "#1 needs all 340");
            Check.Equal(340, top.Parts[0].Needed, "#1 target");
            Check.True(top.Rule.Contains("All 340 current entities"), "rule names the number: " + top.Rule);

            var short1 = Countries(330);
            short1.Add(Q(900, deleted: true));                                 // a deleted country does not help
            var hr = ArrlCertificates.Evaluate(short1, "Israel", 340).Single(r => r.Id == "HR-MIXED");
            Check.False(hr.Qualifies, "330 current + 1 deleted is not the Honor Roll");
            Check.Equal(331, hr.Parts[0].Needed, "Honor Roll target");
            Check.True(hr.Rule.StartsWith("331 current entities"), "rule: " + hr.Rule);
            Check.False(hr.TakesDeleted, "no deleted countries for the Honor Roll");

            Check.Equal(332, ArrlCertificates.Evaluate(qsos, "Israel", 341).Single(r => r.Id == "HR-MIXED").Parts[0].Needed,
                        "the number follows the list");
            var cw = ArrlCertificates.Evaluate(Countries(331, mode: "CW", date: "19740601"), "Israel", 340).Single(r => r.Id == "HR-CW");
            Check.False(cw.Qualifies, "CW QSOs before 1975 do not count for Honor Roll CW");
            Check.True(Get(Countries(331, mode: "CW"), "HR-CW").Qualifies, "Honor Roll CW");
            Check.False(Get(Countries(331), "HR-CW").Qualifies, "SSB is not CW");
        }

        // THE CLUSTER WATCH asks each part whether a spot's band and mode would count there.
        [Test] public static void Each_part_says_which_band_and_mode_it_takes()
        {
            var five = Get(Countries(10), "DXCC-5B");
            var p80 = five.Parts.Single(p => p.Band == "80");
            Check.True(p80.Takes("80", "FT8"), "80 m takes any mode");
            Check.False(p80.Takes("40", "CW"), "not another band");
            var cw = Get(Countries(10), "DXCC-CW").Parts[0];
            Check.True(cw.Takes("20", "CW"), "CW on any band");
            Check.False(cw.Takes("20", "SSB"), "not SSB");
            var mixed = Get(Countries(10), "DXCC-MIXED").Parts[0];
            Check.True(mixed.Takes("17", "FT4"), "Mixed takes anything");
            Check.False(mixed.Takes("60", "SSB"), "but never 60 m");
            Check.True(Get(Countries(10), "DXCC-SAT").Satellite, "Satellite is marked, so the cluster leaves it out");
            Check.False(CertificateWatch.CanWatch(Get(Countries(10), "DXCC-SAT")), "no cluster alert for Satellite");
        }

        [Test] public static void A_worked_country_without_LoTW_or_card_is_not_confirmed()
        {
            var qsos = Countries(99);
            qsos.Add(Q(500, lotw: false));
            var r = Get(qsos, "DXCC-MIXED");
            Check.False(r.Qualifies, "not confirmed");
            Check.True(r.Parts[0].WorkedNotConfirmed.Contains(500), "listed as worked, not confirmed");
        }

        [Test] public static void Only_a_country_confirmed_by_paper_alone_needs_its_card_sent()
        {
            var qsos = Countries(3);                                                     // LoTW: nothing to send
            qsos.Add(Q(10, lotw: false, paper: true, date: "20190101"));                 // card only, two cards:
            qsos.Add(Q(10, lotw: false, paper: true, date: "20150101"));                 //   the earliest is picked
            qsos.Add(Q(11, lotw: false, paper: true));                                   // card, but also on LoTW:
            qsos.Add(Q(11, lotw: true));                                                 //   nothing to send
            qsos.Add(Q(12, lotw: true, paper: true));                                    // both on one QSO
            var part = Get(qsos, "DXCC-MIXED").Parts[0];
            Check.Equal(1, part.CardsToSend.Count, "one card, for the one country on paper alone");
            Check.Equal(10, part.CardsToSend[0].Entity, "that country");
            Check.Equal("20150101", part.CardsToSend[0].Date, "its earliest card");
            Check.Equal(2, part.PaperQsosOf(10), "both cards counted in the Paper QSL column");
            Check.Equal(2, part.PaperList.Count(q => q.Entity == 10), "and both open from that number");
            Check.Equal(4, part.PaperList.Count, "every QSO with a card");
        }

        [Test] public static void The_report_knows_how_many_confirmed_countries_are_deleted()
        {
            var qsos = Countries(98);
            qsos.Add(Q(500, deleted: true));
            qsos.Add(Q(501, deleted: true));
            var mixed = Get(qsos, "DXCC-MIXED");
            Check.True(mixed.TakesDeleted, "DXCC Mixed takes deleted countries");
            Check.Equal(2, mixed.DeletedConfirmed, "and two of its 100 are deleted");
            var challenge = Get(qsos, "DXCC-CHAL");
            Check.False(challenge.TakesDeleted, "the Challenge does not");
            Check.Equal(0, challenge.DeletedConfirmed, "so none is counted there");
        }

        [Test] public static void A_deleted_country_worked_after_it_ended_counts_nowhere()
        {
            var qsos = Countries(99);
            qsos.Add(new CertQso { Entity = 500, Band = "20", Mode = "SSB", Date = "20200101", Lotw = true,
                                   DeletedEntity = true, CountryGone = true });
            var mixed = Get(qsos, "DXCC-MIXED");
            Check.Equal(99, mixed.Parts[0].Confirmed.Count, "not confirmed");
            Check.False(mixed.Parts[0].WorkedNotConfirmed.Contains(500), "and not worked either");
            Check.Equal(0, mixed.DeletedConfirmed, "and not among the deleted ones");
        }

        [Test] public static void No_card_is_a_must_where_LoTW_alone_reaches_the_target()
        {
            var qsos = Countries(100);                                                   // 100 by LoTW: done
            qsos.Add(Q(300, lotw: false, paper: true));
            Check.Equal(0, Get(qsos, "DXCC-MIXED").Parts[0].CardsToSend.Count, "done without it: not a must");

            qsos = Countries(99);                                                        // 99 by LoTW: one short
            qsos.Add(Q(300, lotw: false, paper: true));
            Check.Equal(1, Get(qsos, "DXCC-MIXED").Parts[0].CardsToSend.Count, "short without it: a must");
        }

        [Test] public static void A_paper_card_counts_once_the_ARRL_credits_it_but_never_for_the_LoTW_only_awards()
        {
            var qsos = Countries(100, mode: "CW", lotw: false, paper: true);
            var cw = Get(qsos, "DXCC-CW");
            Check.False(cw.Qualifies, "a card the ARRL has not seen is not a confirmation");
            Check.Equal(100, cw.Parts[0].CardsToSend.Count, "so every card is one to send");
            foreach (var q in qsos) q.Granted = true;                                  // the ARRL has seen them
            Check.True(Get(qsos, "DXCC-CW").Qualifies, "CW by credited paper cards");
            foreach (var q in qsos) q.Granted = false;
            var trident = Get(qsos, "DXCC-TRIDENT");
            Check.Equal(0, trident.Parts.Sum(p => p.CardsToSend.Count), "Trident takes LoTW only: no card to send");
            Check.Equal(0, trident.Parts.Single(p => p.Label == "CW").Confirmed.Count, "Trident takes LoTW only");
            Check.True(trident.Notes.Any(n => n.Contains("paper card only")), "the report says why");
            foreach (var q in qsos) q.Granted = true;                                  // "QSL cards are not accepted"
            Check.Equal(0, Get(qsos, "DXCC-TRIDENT").Parts.Single(p => p.Label == "CW").Confirmed.Count,
                        "Trident takes no card, not even one the ARRL has granted");
        }

        // DXCC rule 6 and WAS rule 6: no repeater QSOs. DXCC rule 8 and WAS rule 6: land stations only.
        [Test] public static void Repeater_ship_and_aircraft_QSOs_do_not_count()
        {
            var qsos = Countries(100);
            qsos[0].Repeater = true;
            var r = Get(qsos, "DXCC-MIXED");
            Check.False(r.Qualifies, "a repeater QSO does not count");
            Check.True(r.Notes.Any(n => n.Contains("repeater")), "the report says why");
            qsos[0].Repeater = false; qsos[0].ShipOrAir = true;
            r = Get(qsos, "DXCC-MIXED");
            Check.False(r.Qualifies, "a /MM QSO does not count");
            Check.True(r.Notes.Any(n => n.Contains("/MM")), "the report says why");
            Check.True(ArrlCertificates.IsShipOrAircraft("4X1ABC/MM"), "/MM");
            Check.True(ArrlCertificates.IsShipOrAircraft("w1aw/am"), "/AM small letters");
            Check.False(ArrlCertificates.IsShipOrAircraft("4X1ABC/M"), "/M is a land mobile");
            Check.False(ArrlCertificates.IsShipOrAircraft("4X1ABC/P"), "/P");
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
            Check.True(ArrlCertificates.ModeGroupOf("SSTV") == CertModeGroup.Phone, "SSTV counts as Phone for DXCC");
            Check.True(ArrlCertificates.ModeGroupOf("SSTV", was: true) == CertModeGroup.Other, "WAS has its own SSTV award");
            Check.True(ArrlCertificates.ModeGroupOf("ATV") == CertModeGroup.Other, "ATV is not guessed");
            Check.True(ArrlCertificates.ModeGroupOf("cw") == CertModeGroup.Cw, "small letters");
        }

        [Test] public static void QSOs_made_from_another_country_do_not_count()
        {
            var qsos = Countries(100);
            qsos[0].FromHome = false;
            var r = Get(qsos, "DXCC-MIXED");
            Check.False(r.Qualifies, "one QSO from abroad");
            Check.True(r.Notes.Any(n => n.Contains("another entity") && n.Contains("Israel")), "the report says why");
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

        // His rule (2026-12-08): 10-Band as 5-Band - deleted countries do not count.
        [Test] public static void Deleted_countries_do_not_count_for_10_Band()
        {
            var qsos = new List<CertQso>();
            foreach (string b in ArrlCertificates.TenBands)
                qsos.AddRange(Countries(100, band: b));
            Check.True(Get(qsos, "DXCC-10B").Qualifies, "100 current countries on each band");
            foreach (var q in qsos.Where(x => x.Entity == 1)) q.DeletedEntity = true;
            var ten = Get(qsos, "DXCC-10B");
            Check.False(ten.Qualifies, "every band is one deleted country short");
            Check.False(ten.TakesDeleted, "10-Band takes no deleted countries");
            Check.True(ten.Notes.Any(n => n.Contains("deleted")), "the report says why");
        }

        // Rule 6: "any other power relay methods" - the Internet (EchoLink, IRLP) is a relay too.
        [Test] public static void Internet_QSOs_do_not_count_for_the_ARRL()
        {
            var qsos = Countries(100);
            qsos[0].Internet = true;
            var r = Get(qsos, "DXCC-MIXED");
            Check.False(r.Qualifies, "an EchoLink QSO does not count");
            Check.True(r.Notes.Any(n => n.Contains("Internet")), "the report says why");
        }

        // arrl.org/country-lists-prefixes: deleted countries count for "rule 1 (a-q)" - not 13 cm, 3 cm, Satellite.
        [Test] public static void Deleted_countries_count_only_for_the_awards_of_rule_1_a_to_q()
        {
            foreach (string b in new[] { "23cm", "13cm", "3cm" })
            {
                var qsos = Countries(100, band: b);
                qsos[0].DeletedEntity = true;
                bool counts = b == "23cm";
                Check.Equal(counts, Get(qsos, "DXCC-" + b.ToUpperInvariant()).Qualifies, b);
            }
            var sat = Enumerable.Range(1, 100).Select(e => Q(e, band: "70cm", sat: true)).ToList();
            sat[0].DeletedEntity = true;
            Check.False(Get(sat, "DXCC-SAT").Qualifies, "Satellite takes current countries only");
            Check.False(Get(sat, "DXCC-SAT").TakesDeleted, "and says so");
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

        // ---- Worked All States ----

        static readonly string[] States =
        {
            "AL", "AK", "AZ", "AR", "CA", "CO", "CT", "DE", "FL", "GA", "HI", "ID", "IL", "IN", "IA", "KS", "KY",
            "LA", "ME", "MD", "MA", "MI", "MN", "MS", "MO", "MT", "NE", "NV", "NH", "NJ", "NM", "NY", "NC", "ND",
            "OH", "OK", "OR", "PA", "RI", "SC", "SD", "TN", "TX", "UT", "VT", "VA", "WA", "WV", "WI", "WY",
        };

        // One QSO with a state. Alaska and Hawaii are DXCC countries of their own.
        static CertQso S(string state, string band = "20", string mode = "SSB", string date = "20200101",
                         bool lotw = true, bool paper = false, bool sat = false)
        {
            int entity = state == "AK" ? ArrlCertificates.AlaskaEntity
                       : state == "HI" ? ArrlCertificates.HawaiiEntity : ArrlCertificates.UsaEntity;
            var q = Q(entity, band, mode, date, lotw, paper, sat);
            q.State = state;
            return q;
        }

        static List<CertQso> AllStates(int count = 50, string band = "20", string mode = "SSB", string date = "20200101",
                                       bool lotw = true, bool paper = false, bool sat = false)
            => States.Take(count).Select(s => S(s, band, mode, date, lotw, paper, sat)).ToList();

        [Test] public static void Fifty_confirmed_states_make_WAS_Mixed()
        {
            Check.Equal(50, States.Distinct().Count(), "the list of states");
            Check.True(Get(AllStates(), "WAS-MIXED").Qualifies, "50 states");
            var r = Get(AllStates(49), "WAS-MIXED");
            Check.False(r.Qualifies, "49 states");
            Check.Equal("49/50", r.ShortStatus);
            Check.True(r.States, "its rows are states");
        }

        [Test] public static void The_states_do_not_change_DXCC()
        {
            // 50 states are three DXCC countries: the USA, Alaska and Hawaii.
            Check.Equal(3, Get(AllStates(), "DXCC-MIXED").Parts[0].Confirmed.Count);
        }

        [Test] public static void Alaska_and_Hawaii_need_no_state_and_the_USA_does()
        {
            var qsos = new List<CertQso>
            {
                Q(ArrlCertificates.AlaskaEntity), Q(ArrlCertificates.HawaiiEntity),
                Q(ArrlCertificates.UsaEntity),       // no state: counts for no state
                Q(1),                                // Canada: no state of the USA
            };
            var part = Get(qsos, "WAS-MIXED").Parts[0];
            Check.Equal(2, part.Confirmed.Count, "Alaska and Hawaii");
            Check.Equal(2, part.Qsos.Count, "the others are not counted at all");
        }

        [Test] public static void The_USA_is_known_by_name_when_its_number_is_not_an_ADIF_one()
        {
            Check.Equal(ArrlCertificates.UsaEntity, ArrlCertificates.UsEntityOf(-323, "United States"));
            Check.Equal(ArrlCertificates.UsaEntity, ArrlCertificates.UsEntityOf(-1, "United States Of America"));
            Check.Equal(ArrlCertificates.AlaskaEntity, ArrlCertificates.UsEntityOf(-4, "Alaska"));
            Check.Equal(ArrlCertificates.HawaiiEntity, ArrlCertificates.UsEntityOf(-9, "Hawaii"));
            Check.Equal(-1, ArrlCertificates.UsEntityOf(-53, "Canada"));
            Check.Equal(-1, ArrlCertificates.UsEntityOf(1, "United States"), "a real number is believed");
            Check.Equal(ArrlCertificates.UsaEntity, ArrlCertificates.UsEntityOf(291, "anything"));

            // A window with its own numbers: the USA is -323 there, and the states still count.
            var qsos = AllStates();
            foreach (var q in qsos) { q.UsEntity = q.Entity; q.Entity = -323; }
            Check.True(Get(qsos, "WAS-MIXED").Qualifies, "50 states under the window's own numbers");
            foreach (var q in qsos) q.UsEntity = -1;
            Check.Equal(0, Get(qsos, "WAS-MIXED").Parts[0].Qsos.Count, "said to be no part of the USA");
        }

        [Test] public static void Confirmed_USA_QSOs_with_no_state_are_counted_for_the_notice()
        {
            var qsos = new List<CertQso>
            {
                Q(ArrlCertificates.UsaEntity),                  // confirmed, no state: counted
                Q(ArrlCertificates.UsaEntity, lotw: false),     // not confirmed by LoTW
                S("CA"),                                        // has its state
                Q(ArrlCertificates.AlaskaEntity),               // Alaska needs no state
                Q(1),                                           // Canada
            };
            Check.Equal(1, ArrlCertificates.ConfirmedUsaWithoutState(qsos));
        }

        [Test] public static void The_District_of_Columbia_counts_for_Maryland()
        {
            var qsos = AllStates().Where(q => q.State != "MD").ToList();
            Check.False(Get(qsos, "WAS-MIXED").Qualifies, "no Maryland");
            qsos.Add(S("DC"));
            Check.True(Get(qsos, "WAS-MIXED").Qualifies, "DC stands in for Maryland");
            Check.Equal(ArrlCertificates.StateIndexOf("MD"), ArrlCertificates.StateIndexOf("dc"));
        }

        [Test] public static void WAS_has_no_start_date_but_Triple_Play_starts_in_2009()
        {
            Check.True(Get(AllStates(date: "19500101"), "WAS-MIXED").Qualifies, "old QSOs count for WAS");

            var qsos = new List<CertQso>();
            foreach (string mode in new[] { "CW", "SSB", "FT8" }) qsos.AddRange(AllStates(mode: mode, date: "20081231"));
            Check.Equal("0/3", Get(qsos, "WAS-TRIPLE").ShortStatus, "QSOs of 2008");
            foreach (var q in qsos) q.Date = "20090101";
            Check.True(Get(qsos, "WAS-TRIPLE").Qualifies, "QSOs of 2009");
        }

        [Test] public static void Triple_Play_takes_LoTW_only()
        {
            var qsos = new List<CertQso>();
            foreach (string mode in new[] { "CW", "SSB", "FT8" }) qsos.AddRange(AllStates(mode: mode, lotw: false, paper: true));
            Check.Equal("0/3", Get(qsos, "WAS-TRIPLE").ShortStatus, "paper cards");
            var cw = Get(qsos, "WAS-CW");
            Check.False(cw.Qualifies, "WAS CW counts a card only once the ARRL has seen it");
            Check.Equal(50, cw.Parts[0].CardsToSend.Count, "so all 50 are cards to send");
        }

        [Test] public static void WAS_bands_modes_and_satellites()
        {
            Check.False(Get(AllStates(band: "60"), "WAS-MIXED").Qualifies, "60 m never counts");

            var sat = AllStates(band: "70cm", sat: true);
            Check.True(Get(sat, "WAS-SAT").Qualifies, "Satellite");
            Check.False(Get(sat, "WAS-MIXED").Qualifies, "a satellite QSO is not Mixed");
            Check.False(Get(sat, "WAS-70CM").Qualifies, "nor 70 cm");

            var rtty = AllStates(band: "40", mode: "RTTY");
            Check.True(Get(rtty, "WAS-RTTY").Qualifies, "RTTY");
            Check.True(Get(rtty, "WAS-DIGITAL").Qualifies, "RTTY is Digital too");
            Check.False(Evaluate(rtty).Any(r => r.Id == "WAS-40"), "no WAS 40 m award: HF bands are stickers on Mixed");
            Check.False(Get(rtty, "WAS-CW").Qualifies, "not CW");
            Check.False(Get(AllStates(mode: "FT8"), "WAS-RTTY").Qualifies, "FT8 is not RTTY");

            var five = new List<CertQso>();
            foreach (string b in ArrlCertificates.FiveBands) five.AddRange(AllStates(band: b));
            Check.True(Get(five, "WAS-5B").Qualifies, "5-Band WAS");
            five.RemoveAll(q => q.Band == "80" && q.State == "WY");
            Check.Equal("4/5", Get(five, "WAS-5B").ShortStatus);

            // WAS rule 9 lists these band awards.
            foreach (string b in new[] { "2190", "630", "160", "6", "2", "1.25", "70cm", "33cm", "23cm", "13cm", "3cm" })
                Check.True(Evaluate(new List<CertQso>()).Any(r => r.States && r.Parts.Count == 1 && r.Parts[0].Band == b), "WAS band " + b);
            Check.True(Get(AllStates(band: "630"), "WAS-630").Qualifies, "630 m");
            Check.True(Get(AllStates(band: "23cm"), "WAS-23CM").Qualifies, "23 cm");
        }

        static List<CertResult> Evaluate(List<CertQso> qsos) => ArrlCertificates.Evaluate(qsos, "Israel");

        // WAS rule 4: "from locations no two of which are more than 50 miles (80 kilometers) apart".
        [Test] public static void WAS_QSOs_must_be_made_within_50_miles()
        {
            var qsos = AllStates();
            foreach (var q in qsos) q.MyLocator = "KM72OR";
            Check.True(Get(qsos, "WAS-MIXED").Qualifies, "all from one place");
            qsos[0].MyLocator = "KM72PR";                          // about 7 km away: near
            Check.True(Get(qsos, "WAS-MIXED").Qualifies, "a few km away still counts");
            qsos[0].MyLocator = "KM71OR";                          // about 100 km away
            var r = Get(qsos, "WAS-MIXED");
            Check.False(r.Qualifies, "100 km away does not count");
            Check.True(r.Notes.Any(n => n.Contains("KM72OR")), "the report names the main place");

            qsos[0].MyLocator = null;                              // no locator, from home: counted, said
            r = Get(qsos, "WAS-MIXED");
            Check.True(r.Qualifies, "no locator: counted");
            Check.True(r.Notes.Any(n => n.Contains("My Locator")), "but the report says it was not checked");
            qsos[0].FromHome = false;                              // no locator, from another country
            Check.False(Get(qsos, "WAS-MIXED").Qualifies, "another country with no locator does not count");

            var dx = Countries(100);                               // DXCC: the country rule, not 50 miles
            foreach (var q in dx) q.MyLocator = "KM72OR";
            dx[0].MyLocator = "KM71OR";
            Check.True(Get(dx, "DXCC-MIXED").Qualifies, "DXCC needs one country only");
        }
    }
}
