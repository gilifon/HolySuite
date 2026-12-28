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
    }
}
