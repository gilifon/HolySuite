using System.IO;

namespace HolyLogger.Tests
{
    // THE SOTA SUMMIT LIST AND THE IOTA ISLAND LIST: read from each program's own file, as downloaded.
    public static class SotaIotaDirectoryTests
    {
        const string SotaCsv =
            "SOTA Summits List (Date=22/12/2026)\n" +
            "SummitCode,AssociationName,RegionName,SummitName,AltM,AltFt,GridRef1,GridRef2,Longitude,Latitude,Points,BonusPoints,ValidFrom,ValidTo,ActivationCount,ActivationDate,ActivationCall\n" +
            "4X/HG-001,Israel,Golan Heights,\"Har Hermon, top\",2236,7336,35.857,33.416,35.857,33.416,10,0,01/01/2010,31/12/2099,5,,\n" +
            "4X/HG-002,Israel,Golan Heights,Old Summit,1000,3281,35.8,33.1,35.8,33.1,8,0,01/01/2010,31/12/2015,0,,\n";

        const string IotaJson =
            "[{\"refno\":\"AS-004\",\"name\":\"Cyprus\",\"latitude_max\":\"35.75\",\"latitude_min\":\"34.50\"," +
            "\"longitude_max\":\"34.75\",\"longitude_min\":\"32.25\",\"sub_groups\":[]}," +
            "{\"refno\":\"EU-005\",\"name\":\"Great Britain\",\"latitude_max\":\"58.75\",\"latitude_min\":\"49.75\"," +
            "\"longitude_max\":\"1.75\",\"longitude_min\":\"-6.25\",\"sub_groups\":[]}]";

        [Test] public static void Summits_are_read_after_the_title_line_and_old_ones_left_out()
        {
            SotaDirectory.List.UseCsv(new StringReader(SotaCsv));
            WwffDirectory.Park p = SotaDirectory.List.Find("4X/HG-001");
            Check.True(p != null, "the summit is there");
            Check.Equal("Har Hermon, top 2236 m, Golan Heights", p.Name);
            Check.Equal("KM73", p.Locator.Substring(0, 4), "its locator, from latitude and longitude");
            Check.Equal(false, SotaDirectory.List.IsKnown("4X/HG-002"), "a summit no longer valid is left out");
        }

        [Test] public static void Islands_are_read_from_the_json_list()
        {
            IotaDirectory.List.UseCsv(new StringReader(IotaJson));
            Check.Equal("Cyprus", IotaDirectory.List.Find("AS-004").Name);
            Check.Equal("AS-004", IotaDirectory.List.Suggest("cyp", 30)[0].Ref, "by the name");
            Check.Equal("AS-004", IotaDirectory.List.Nearest("KM72lb", 30)[0].Ref, "Cyprus is nearer Israel than Great Britain");
        }
    }
}
