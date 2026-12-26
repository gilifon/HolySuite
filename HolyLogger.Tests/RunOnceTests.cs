using System;

namespace HolyLogger.Tests
{
    // Work that used to be repeated and is now done once (2026-12-26): the answers are the same as before.
    public static class RunOnceTests
    {
        [Test] public static void A_band_has_the_same_name_each_time_it_is_asked()
        {
            string[,] want = { { "20M", "20" }, { "20m", "20" }, { " 40 ", "40" }, { "2M", "VHF" }, { "2m", "VHF" }, { "6M", "6" }, { "70CM", "UHF" },
                               { "23cm", "SHF" }, { "VHF", "VHF" }, { "", "" }, { null, "" } };
            for (int pass = 0; pass < 3; pass++)
                for (int i = 0; i < want.GetLength(0); i++)
                    Check.Equal(want[i, 1], ClusterBands.NormalizeClusterBandKey(want[i, 0]), "band " + want[i, 0]);
            for (int i = 0; i < 2000; i++) ClusterBands.NormalizeClusterBandKey("junk" + i);
            Check.Equal("15", ClusterBands.NormalizeClusterBandKey("15M"), "also when the memory is full");
        }

        [Test] public static void A_country_is_the_same_for_small_and_capital_letters()
        {
            foreach (string call in new[] { "4Z1KD", "KG4AB", "KG4ABC", "PJ2/LY4F", "OH0X", "R1FJ", "EA8/DL1ABC", "K1ABC/P" })
            {
                DXCCManager.DXCC a = DXCCManager.CountryLookup.Shared.Resolve(call), b = DXCCManager.CountryLookup.Shared.Resolve(call.ToLowerInvariant());
                Check.Equal(a == null ? null : a.Name + a.DxccCode + a.CqZone, b == null ? null : b.Name + b.DxccCode + b.CqZone, call);
            }
        }
    }
}
