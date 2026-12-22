using System.IO;

namespace HolyLogger.Tests
{
    // GMA, MOTA AND THE LIGHTHOUSES: read from GMA's files, each with a "created:" line before its header.
    public static class OtherActivityListTests
    {
        const string Lights =
            "created: 22.12.2026 - 06.02.56\n" +
            "ILLW,WLOTA,ARLHS,\"Local LH\",DXCC,IOTA,WFF,GIA,Name,Longitude,Latitude,\"Maidenhead Locator\",Comment\n" +
            "IL0001,471,\"ISR 003\",,4X,,,,\"Haifa Stella Maris\",34.97,32.83,KM72KT,\n" +
            "BE-0005,,,,ON,,,,\"Nowhere Light\",0,0,JJ00AA,\n";

        [Test] public static void Lighthouse_numbers_are_written_the_way_each_program_writes_them()
        {
            OtherActivityLists.ArlhsList.UseCsv(new StringReader(Lights));
            OtherActivityLists.IllwList.UseCsv(new StringReader(Lights));
            OtherActivityLists.WlotaList.UseCsv(new StringReader(Lights));
            Check.Equal("Haifa Stella Maris", OtherActivityLists.ArlhsList.Find("ISR-003").Name, "ARLHS with a dash");
            Check.Equal("Haifa Stella Maris", OtherActivityLists.WlotaList.Find("LH-0471").Name, "WLOTA as LH-0471");
            Check.True(OtherActivityLists.IllwList.Find("BE0005") != null, "ILLW without the dash");
            Check.Equal("", OtherActivityLists.IllwList.Find("BE0005").Locator, "a 0,0 place has no locator");
            Check.True(OtherActivityLists.For("arlhs") == OtherActivityLists.ArlhsList, "found by the program's name");
            Check.True(OtherActivityLists.For("BOTA") == null, "no list for BOTA");
        }

        [Test] public static void Gma_summits_and_mills_are_read_with_their_place()
        {
            OtherActivityLists.GmaList.UseCsv(new StringReader(
                "created: 22.12.2026\n" +
                "Reference,Name,\"Height (m)\",Longitude,Latitude,\"Maidenhead Locator\",\"valid from\",\"valid to\",deleted,Activations,\"last activated by\",\"last date\"\n" +
                "4L/SZ-001,Schchara,5201,43.1128,43.0003,LN13NA,20181031,21991231,0,0,,\n" +
                "4L/SZ-002,Gone,100,43,43,LN13NA,20181031,20190101,0,0,,\n"));
            Check.Equal("Schchara 5201 m", OtherActivityLists.GmaList.Find("4L/SZ-001").Name);
            Check.Equal(false, OtherActivityLists.GmaList.IsKnown("4L/SZ-002"), "an old summit is left out");

            OtherActivityLists.MotaList.UseCsv(new StringReader(
                "created: 22.12.2026\n" +
                "Reference,Name,Type,Function,City,State,District,Latitude,Longitude,\"Maidenhead Locator\",\"valid to\",Wikipedia\n" +
                "X00000,\"Laxey Grain Mill\",1,\"grain mill\",Laxey,\"Isle of Man\",,54.23744,-4.408795,IO74TF,21991231,\n"));
            Check.Equal("Laxey Grain Mill, Laxey", OtherActivityLists.MotaList.Find("X00000").Name);
        }

        [Test] public static void Typing_shows_every_match_not_only_30()
        {
            var csv = new System.Text.StringBuilder("created: 22.12.2026\n" +
                "Reference,Name,\"Height (m)\",Longitude,Latitude,\"Maidenhead Locator\",\"valid from\",\"valid to\",deleted,Activations,\"last activated by\",\"last date\"\n");
            for (int i = 1; i <= 100; i++)
                csv.Append("DA/BW-" + i.ToString("000") + ",Hill " + i + ",500,9,48,JN48AA,20100101,21991231,0,0,,\n");
            OtherActivityLists.GmaList.UseCsv(new StringReader(csv.ToString()));
            Check.Equal(100, OtherActivityLists.GmaList.Suggest("DA", int.MaxValue).Count, "all 100 by the start of the number");
            Check.Equal(100, OtherActivityLists.GmaList.Suggest("hill", int.MaxValue).Count, "all 100 by the name, each once");
        }
    }
}
