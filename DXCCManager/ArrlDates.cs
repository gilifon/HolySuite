using System;
using System.Collections.Generic;

namespace DXCCManager
{
    // THE ARRL IS THE JUDGE (his decision, 2026-12-16).
    //
    // Source: the ARRL DXCC List, Current Entities, March 2022 edition
    // (www.arrl.org/files/file/DXCC/2022_DXCC_Current.pdf) - its table and the notes at its end.
    // The ARRL runs the DXCC award, so where cty.dat or Club Log says something else, the ARRL answer
    // is the one used. These are OUR OWN RULES: they are written here, not read from cty.dat or
    // cty.xml, so a new download of either file can never undo them.
    //
    // Three kinds of rule:
    //   1. Start dates. "Only contacts made <date> and after count for this entity." A contact made
    //      before the date counts for none of today's countries (unless Club Log, which keeps dates,
    //      knows the country it belonged to then).
    //   2. Callsigns that belonged to another country for a while (note 10 Singapore, note 21 Palau,
    //      note 42 UK Bases on Cyprus).
    //   3. Continent and ITU zone where cty.dat differs from the ARRL table.
    public static class ArrlDates
    {
        public const int Eritrea = 51, Bosnia = 501, Reunion = 453, NorthKorea = 344, Palau = 22,
                         BurkinaFaso = 480, WestMalaysia = 299, Singapore = 381, UkBasesCyprus = 283,
                         Antarctica = 13, PeterI = 199, Guatemala = 76, CocosIsland = 37, SouthCook = 234;

        private struct Window
        {
            public DateTime From;   // first moment that counts (UTC, inclusive)
            public DateTime To;     // last moment that counts (inclusive)
        }

        private static DateTime D(int y, int m, int d) { return new DateTime(y, m, d, 0, 0, 0, DateTimeKind.Utc); }
        private static Window From(DateTime d) { return new Window { From = d, To = DateTime.MaxValue }; }

        // Entity code -> when the ARRL counts it. Note numbers are the ARRL's.
        private static readonly Dictionary<int, Window[]> windows = new Dictionary<int, Window[]>
        {
            { 444, new[] { From(D(1960, 6, 20)) } },   // 2  5T Mauritania
            { 187, new[] { From(D(1960, 8, 3)) } },    // 3  5U Niger
            { 456, new[] { From(D(1960, 6, 20)) } },   // 4  6W Senegal
            { 492, new[] { From(D(1990, 5, 22)) } },   // 5  7O Yemen
            { 497, new[] { From(D(1991, 6, 26)) } },   // 6  9A Croatia
            { 499, new[] { From(D(1991, 6, 26)) } },   // 6  S5 Slovenia
            { 424, new[] { From(D(1957, 3, 5)) } },    // 7  9G Ghana
            { 299, new[] { From(D(1963, 9, 16)) } },   // 8  9M2,4 West Malaysia
            { 46,  new[] { From(D(1963, 9, 16)) } },   // 8  9M6,8 East Malaysia
            { 404, new[] { From(D(1962, 7, 1)) } },    // 9  9U Burundi
            { 454, new[] { From(D(1962, 7, 1)) } },    // 9  9X Rwanda
            { 506, new[] { From(D(1995, 1, 1)) } },    // 11 BS7 Scarborough Reef
            { 505, new[] { From(D(1994, 1, 1)) } },    // 12 BV9P Pratas I.
            { 411, new[] { From(D(1975, 7, 6)) } },    // 13 D6 Comoros
            { 169, new[] { From(D(1975, 7, 6)) } },    // 13 FH Mayotte
            { 230, new[] { From(D(1973, 9, 17)) } },   // 14 DA-DL Germany (Y2-Y9 from 3 Oct 1990: Club Log has it)
            { Eritrea, new[] {                         // 15 E3: up to 14 Nov 1962, and from 24 May 1991
                new Window { From = DateTime.MinValue, To = D(1962, 11, 15).AddTicks(-1) },
                From(D(1991, 5, 24)) } },
            { 508, new[] { From(D(1998, 4, 1)) } },    // 16 FO Austral I. (after 23:59 UTC 31 Mar 1998)
            { 509, new[] { From(D(1998, 4, 1)) } },    // 16 FO Marquesas Is.
            { Reunion, new[] { From(D(1960, 6, 25)) } },  // 17 FR Reunion
            { 507, new[] { From(D(1998, 4, 1)) } },    // 18 H40 Temotu (after 23:59 UTC 31 Mar 1998)
            { Palau, new[] { From(D(1994, 1, 1)) } },  // 21 T8 Palau (KC6 before)
            { 43,  new[] { From(D(1979, 3, 1)) } },    // 22 KP5 Desecheo I.
            { 503, new[] { From(D(1993, 1, 1)) } },    // 23 OK-OL Czech Republic
            { 504, new[] { From(D(1993, 1, 1)) } },    // 23 OM Slovak Republic
            { 163, new[] { From(D(1975, 9, 16)) } },   // 24 P2 Papua New Guinea
            { 91,  new[] { From(D(1986, 1, 1)) } },    // 25 P4 Aruba
            { NorthKorea, new[] { From(D(1995, 5, 14)) } },  // 26 P5 DPR of Korea
            { 282, new[] { From(D(1976, 1, 1)) } },    // 28 T2 Tuvalu
            { Bosnia, new[] { From(D(1991, 10, 15)) } },     // 29 E7 Bosnia-Herzegovina
            { 408, new[] { From(D(1960, 8, 13)) } },   // 30 TL Central Africa
            { 412, new[] { From(D(1960, 8, 15)) } },   // 31 TN Congo
            { 420, new[] { From(D(1960, 8, 17)) } },   // 32 TR Gabon
            { 410, new[] { From(D(1960, 8, 11)) } },   // 33 TT Chad
            { 428, new[] { From(D(1960, 8, 7)) } },    // 34 TU Cote d'Ivoire
            { 416, new[] { From(D(1960, 8, 1)) } },    // 35 TY Benin
            { 442, new[] { From(D(1960, 6, 20)) } },   // 36 TZ Mali
            { BurkinaFaso, new[] { From(D(1960, 8, 16)) } }, // 39 XT Burkina Faso
            { 327, new[] { From(D(1963, 5, 1)) } },    // 40 YB Indonesia
            { 502, new[] { From(D(1991, 9, 8)) } },    // 41 Z3 North Macedonia
            { UkBasesCyprus, new[] { From(D(1960, 8, 16)) } }, // 42 ZC4 UK Sov. Base Areas
            { 510, new[] { From(D(1999, 2, 1)) } },    // 43 E4 Palestine
            { 511, new[] { From(D(2000, 3, 1)) } },    // 44 4W Timor-Leste
            { 512, new[] { From(D(2000, 3, 23)) } },   // 45 FK/C Chesterfield Is.
            { 513, new[] { From(D(2001, 11, 16)) } },  // 46 VP6 Ducie I.
            { 514, new[] { From(D(2006, 6, 28)) } },   // 47 4O Montenegro
            { 515, new[] { From(D(2006, 7, 22)) } },   // 48 KH8 Swains I.
            { 516, new[] { From(D(2007, 12, 14)) } },  // 49 FJ Saint Barthelemy
            { 517, new[] { From(D(2010, 10, 10).AddHours(4)) } },  // 50 PJ2 Curacao
            { 520, new[] { From(D(2010, 10, 10).AddHours(4)) } },  // 51 PJ4 Bonaire
            { 519, new[] { From(D(2010, 10, 10).AddHours(4)) } },  // 52 PJ5,6 Saba & St. Eustatius
            { 518, new[] { From(D(2010, 10, 10).AddHours(4)) } },  // 53 PJ7 Sint Maarten
            { 521, new[] { From(D(2011, 7, 14)) } },   // 54 Z8 South Sudan
            { 522, new[] { From(D(2018, 1, 21)) } },   // 55 Z6 Kosovo
        };

        // True when the ARRL does NOT count a contact with this country on this date.
        public static bool NotCounting(int dxccCode, DateTime whenUtc)
        {
            Window[] w;
            if (!windows.TryGetValue(dxccCode, out w)) return false;
            foreach (Window x in w)
                if (whenUtc >= x.From && whenUtc <= x.To) return false;
            return true;
        }

        // The ARRL rule in a few words, for a message ("ARRL: counts from 14-05-1995").
        public static string RuleText(int dxccCode)
        {
            Window[] w;
            if (!windows.TryGetValue(dxccCode, out w)) return null;
            if (dxccCode == Eritrea) return "ARRL: counts up to 14-11-1962 and from 24-05-1991";
            return "ARRL: counts from " + w[0].From.ToString("dd-MM-yyyy");
        }

        // CALLSIGNS THAT BELONGED TO ANOTHER COUNTRY FOR A WHILE. Returns the entity code the ARRL gives,
        // or 0 when no such rule is about this call and date.
        //   note 10  9V from 16 Sep 1963 to 8 Aug 1965 counts for West Malaysia.
        //   note 21  T8 is Palau from 1 Jan 1994 (Club Log: South Africa to end of 1994, Palau from 1996).
        //   note 42  ZC4 is UK Sov. Base Areas from 16 Aug 1960 (Club Log: Cyprus to 30 Jun 1962).
        public static int PrefixRuleFor(string callsign, DateTime whenUtc)
        {
            string call = (callsign ?? string.Empty).Trim().ToUpperInvariant();
            if (call.Length == 0 || call.IndexOf('/') >= 0) return 0;
            if (call.StartsWith("9V") && whenUtc >= D(1963, 9, 16) && whenUtc < D(1965, 8, 9)) return WestMalaysia;
            if (call.StartsWith("T8") && whenUtc >= D(1994, 1, 1) && whenUtc < D(1996, 1, 1)) return Palau;
            if (call.StartsWith("ZC4") && whenUtc >= D(1960, 8, 16) && whenUtc < D(1964, 9, 17)) return UkBasesCyprus;
            return 0;
        }

        // CONTINENT AND ITU ZONE FROM THE ARRL TABLE, where cty.dat says otherwise.
        //   Antarctica, Peter I I.   continent AN   (cty.dat: SA)
        //   Guatemala, Cocos I.      ITU zone 12    (cty.dat: 11)
        //   South Cook Is.           ITU zone 62    (cty.dat: 63)
        public static void ApplyTable(DXCC d)
        {
            if (d == null) return;
            int code = d.DxccCode;
            if (code <= 0)
            {
                // No Club Log file to give the number: know the country by cty.dat's own main prefix.
                switch ((d.Entity ?? string.Empty).ToUpperInvariant())
                {
                    case "CE9": code = Antarctica; break;
                    case "3Y/P": code = PeterI; break;
                    case "TG": code = Guatemala; break;
                    case "TI9": code = CocosIsland; break;
                    case "E5/S": code = SouthCook; break;
                }
            }
            switch (code)
            {
                case Antarctica:
                case PeterI:      d.Continent = "AN"; break;
                case Guatemala:
                case CocosIsland: d.ItuZone = 12; break;
                case SouthCook:   d.ItuZone = 62; break;
            }
        }
    }
}
