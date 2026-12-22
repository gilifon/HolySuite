using System.IO;

namespace HolyLogger.Tests
{
    // THE POTA PARK LIST: read from POTA's own CSV, as it is downloaded, and used for suggestions.
    public static class PotaDirectoryTests
    {
        const string Csv =
            "\"reference\",\"name\",\"active\",\"entityId\",\"locationDesc\",\"latitude\",\"longitude\",\"grid\"\n" +
            "\"US-0001\",\"Acadia National Park\",\"1\",\"291\",\"US-ME\",\"44.31\",\"-68.2034\",\"FN54vh\"\n" +
            "\"US-0002\",\"Alagnak Wild River National Park\",\"1\",\"6\",\"US-AK\",\"59.0908\",\"-156.463\",\"BO19sc\"\n" +
            "\"US-0099\",\"Closed Park\",\"0\",\"291\",\"US-ME\",\"44\",\"-68\",\"FN54\"\n" +
            "\"4X-0001\",\"Park, with a comma\",\"1\",\"336\",\"4X-IL\",\"32\",\"35\",\"KM72\"\n";

        [Test] public static void Parks_are_read_with_their_name_and_place()
        {
            PotaDirectory.UseCsv(new StringReader(Csv));
            WwffDirectory.Park p = PotaDirectory.Find("us-0001");
            Check.True(p != null, "found, small letters too");
            Check.Equal("Acadia National Park, US-ME", p.Name);
            Check.Equal("FN54vh", p.Locator);
            Check.Equal("Park, with a comma, 4X-IL", PotaDirectory.Find("4X-0001").Name, "a comma inside quotes");
            Check.Equal(false, PotaDirectory.IsKnown("US-0099"), "a closed park is left out");
        }

        [Test] public static void Typing_the_start_or_a_name_suggests_parks()
        {
            PotaDirectory.UseCsv(new StringReader(Csv));
            Check.Equal(2, PotaDirectory.Suggest("US-000", 30).Count, "by the start of the number");
            Check.Equal("US-0002", PotaDirectory.Suggest("alagnak", 30)[0].Ref, "by the name");
        }

        [Test] public static void An_empty_box_offers_the_parks_nearest_my_locator()
        {
            PotaDirectory.UseCsv(new StringReader(Csv));
            var near = PotaDirectory.Nearest("KM72lb", 30);
            Check.Equal(3, near.Count, "every open park with a locator");
            Check.Equal("4X-0001", near[0].Ref, "the park in Israel first, for a station in Israel");
            Check.Equal("US-0001", near[1].Ref, "then Maine, nearer than Alaska");
            Check.Equal(0, PotaDirectory.Nearest("", 30).Count, "no locator, no list");
        }
    }
}
