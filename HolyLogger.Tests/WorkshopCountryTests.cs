using System.Collections.Generic;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // The Log Workshop's country search goes by the number saved in the QSO; the name is only for a QSO without one.
    public static class WorkshopCountryTests
    {
        private static QSO Q(string country, int code) { return new QSO { DXCall = "R1MVW", Country = country, DxccCode = code }; }

        // What the name tables say. They are not on every test computer, and then it is 0.
        private static int ByName(string name) { return DXCCManager.CountryLookup.Shared.EntityCodeForCountry(name); }

        [Test] public static void The_saved_number_wins_over_the_name()
        {
            Check.True(SearchCountryItem.NumberOf(Q("A name nobody knows", 151)) == 151, "unknown name, number 151");
            Check.True(SearchCountryItem.NumberOf(Q("", 151)) == 151, "no name, number 151");
            Check.True(SearchCountryItem.NumberOf(Q("Germany", 230)) == 230, "Germany with today's number");
            Check.True(SearchCountryItem.NumberOf(Q("Israel", 0)) == ByName("Israel"), "no number: the name is asked");
            Check.True(SearchCountryItem.NumberOf(Q("A name nobody knows", 0)) == 0, "nothing known");
        }

        [Test] public static void The_mark_of_a_deleted_country_goes_the_same_way()
        {
            Check.True(DeletedDxccConverter.IsDeleted(151, "A name nobody knows"), "151 is deleted");
            Check.True(!DeletedDxccConverter.IsDeleted(517, "Bonaire, Curacao (Neth Antilles)"), "517 is not deleted");
            string old = "Bonaire, Curacao (Neth Antilles)";
            Check.True(DeletedDxccConverter.IsDeleted(0, old) == DXCCManager.DeletedEntities.IsDeleted(ByName(old)), "no number: the name is asked");
        }

        [Test] public static void The_list_shows_the_numbers_the_QSOs_carry()
        {
            var list = SearchCountryItem.ListFor(new[] { Q("Malyj Vysotskij", 151), Q("MALYJ VYSOTSKIJ", 151), Q("Israel", 336), Q("ISRAEL", 336), Q("", 336) });
            Check.True(list.Count == 2, "two rows, got " + list.Count);
            Check.True(list[0].Code == 336 && list[1].Code == 151, string.Join(", ", list.Select(c => c.ToString())));
        }

        // 4Z1TL, 2027-01-01: one box for a text in any field. Every field has a column, so he sees where it was found.
        [Test] public static void Any_text_is_found_in_every_field()
        {
            System.Func<QSO, string, string> where = (q, text) =>
            {
                var columns = new HashSet<string>();
                Check.Equal(AnyText.Has(q, text, columns), columns.Count > 0, "found, and where");
                return string.Join(",", columns);
            };
            var haifa = new QSO { DXCall = "4X1AA", Name = "Yossi", Qth = "Haifa Bay", Comment = "met in haifa", Date = "20270101", Time = "120000" };
            Check.Equal("Comment,QTH", where(haifa, "HAIFA"), "two fields, capitals do not matter");
            Check.Equal("Callsign", where(haifa, "x1a"), "a part of the callsign");
            Check.Equal("", where(haifa, "Tel Aviv"), "nowhere");
            Check.Equal("", where(haifa, "2027"), "the date has its own box");
            Check.Equal("Activity", where(new QSO { Iota = "EU-005" }, "eu-005"), "an island");

            var columnsOfTheTable = LogTableColumns.Workshop.Groups.SelectMany(g => g.Choices).Select(c => c.Key).ToList();
            Check.Equal("", string.Join(",", AnyText.Columns.Except(columnsOfTheTable)), "fields without a column");
        }

        private static DXCCManager.CountryLookup.EntityRecord E(int code, string name, bool deleted = false)
        {
            return new DXCCManager.CountryLookup.EntityRecord { Code = code, Name = name, Deleted = deleted };
        }

        // 4Z1TL, 2027-01-01: the list had USA and United States, and not the countries never worked.
        [Test] public static void Every_country_once_with_its_official_name()
        {
            var all = new[] { E(291, "United States"), E(336, "Israel"), E(505, "Pratas Island"), E(151, "Malyj Vysotskij I", true), E(23, "Blenheim Reef", true) };
            var log = new[] { Q("USA", 291), Q("UNITED STATES OF AMERICA", 291), Q("Malyj", 151), Q("Rubbish", 0), Q("", 336) };
            var list = SearchCountryItem.FullListFor(log, all);
            Check.Equal("336  Israel|151  Malyj Vysotskij I|505  Pratas Island|291  United States", string.Join("|", list.Select(c => c.ToString())), "the list");
            Check.True(SearchCountryItem.FullListFor(log, new DXCCManager.CountryLookup.EntityRecord[0]).Count >= 3, "no country file: the countries of the log");
        }

        // 4Z1TL, 2027-01-01: all the states, also those never worked. MA is Massachusetts, and also a region of Russia.
        [Test] public static void The_50_states_are_always_offered()
        {
            System.Func<string, string, int, QSO> s = (state, country, code) => new QSO { DXCall = "K1ABC", State = state, Country = country, DxccCode = code };
            var empty = StateChoice.ListFor(new QSO[0]);
            Check.Equal(50, empty.Count, "an empty log");
            Check.True(empty[0].Text == "AK - Alaska" && empty[49].Text == "WY - Wyoming", empty[0].Text + " ... " + empty[49].Text);

            var log = new[] { s("MA", "United States", 291), s("ma", "European Russia", 54), s("AK", "Alaska", 6), s("HI", "Hawaii", 110), s("DC", "United States", 291), s("ON", "Canada", 1), s("", "Canada", 1) };
            var list = StateChoice.ListFor(log);
            Check.Equal("ON (Canada)|MA (European Russia)|DC (United States)", string.Join("|", list.Skip(50).Select(x => x.Text)), "after the 50");
            System.Func<string, string> found = text => string.Join(",", log.Where(list.Single(x => x.Text == text).Has).Select(q => q.Country));
            Check.Equal("United States", found("MA - Massachusetts"), "not the one of Russia");
            Check.Equal("European Russia", found("MA (European Russia)"), "and the other way round");
            Check.Equal("Alaska", found("AK - Alaska"), "a country of its own in the DXCC list");
            Check.Equal("Hawaii", found("HI - Hawaii"), "this one too");
            Check.Equal("", found("WY - Wyoming"), "never worked");
        }

        [Test] public static void Typing_a_name_offers_the_countries_that_begin_with_it()
        {
            var list = SearchCountryItem.FullListFor(new QSO[0], new[] { E(230, "Fed. Rep. of Germany"), E(245, "Ireland"), E(265, "Northern Ireland"), E(137, "Republic of Korea"), E(344, "DPR of Korea") });
            System.Func<string, string> offer = t => string.Join(",", SearchCountryItem.Offer(list, t).Select(c => c.Code));
            Check.Equal("230", offer("germ"), "Germany");
            Check.Equal("344,137", offer("Korea"), "both Koreas");
            Check.Equal("245", offer("Ire"), "one begins with it: only that one");
            Check.Equal("", offer("orea"), "not the middle of a word");
        }

        [Test] public static void A_full_name_typed_by_hand_means_its_number()
        {
            var list = SearchCountryItem.FullListFor(new[] { Q("x", 81) }, new[] { E(230, "Germany"), E(81, "Germany", true), E(107, "Guinea"), E(109, "Guinea-Bissau") });
            Check.True(SearchCountryItem.CodesNamed(list, "germany").SetEquals(new[] { 81, 230 }), "both of them");
            Check.True(SearchCountryItem.CodesNamed(list, "Guinea").SetEquals(new[] { 107 }), "not Guinea-Bissau");
            Check.True(SearchCountryItem.CodesNamed(list, "Guin").Count == 0, "only a part of a name");
        }
    }
}
