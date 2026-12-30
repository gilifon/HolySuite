using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HolyParser;

namespace HolyLogger
{
    // References of the activity programs - IOTA, SOTA, POTA, WWFF and castles: what a correct one looks
    // like, which program a reference belongs to, and guessing what a badly typed park number was meant to
    // be.
    internal static class ActivityReference
    {
        // What each program's reference has to look like, straight out of the ADIF data types.
        // Anchored and upper-case only: every box on the row is CharacterCasing="Upper".
        internal static readonly Regex IotaPattern = new Regex(@"^(AF|AN|AS|EU|NA|OC|SA)-\d{3}$", RegexOptions.Compiled);
        internal static readonly Regex SotaPattern = new Regex(@"^[A-Z0-9]{1,8}/[A-Z]{2}-\d{3}$", RegexOptions.Compiled);
        internal static readonly Regex PotaPattern = new Regex(@"^[A-Z0-9]{1,4}-\d{4,5}(@[A-Z0-9\-]{1,6})?$", RegexOptions.Compiled);
        internal static readonly Regex WwffPattern = new Regex(@"^[A-Z0-9]{1,4}FF-\d{4}$", RegexOptions.Compiled);

        public static bool IsValidIota(string s) { return IotaPattern.IsMatch((s ?? "").Trim()); }
        public static bool IsValidSota(string s) { return SotaPattern.IsMatch((s ?? "").Trim()); }
        public static bool IsValidWwff(string s) { return WwffPattern.IsMatch((s ?? "").Trim()); }

        // POTA is the one that can hold a LIST: "K-0001,US-4578" is one QSO inside two parks, which the
        // standard allows and which really happens where parks overlap. Every item has to be a park.
        public static bool IsValidPota(string s)
        {
            string t = (s ?? "").Trim();
            if (t.Length == 0) return false;
            foreach (string part in t.Split(','))
            {
                if (!PotaPattern.IsMatch(part.Trim())) return false;
            }
            return true;
        }

        // MY PARK AND MY LOCATOR DO NOT MATCH (his rule, 2026-12-22): more than 50 km apart. A 4-character
        // locator only says which square, up to about 100 km from its middle, so 100 km more is allowed
        // for each side given that way - otherwise a station in the right park would be told it is not.
        // False, and km = 0, when either locator is missing or not a real one: nothing can be said.
        internal const int ParkMismatchKm = 50;

        internal static bool IsFarFromPark(string myLocator, string parkLocator, out int km)
        {
            km = 0;
            string me = (myLocator ?? "").Trim(), park = (parkLocator ?? "").Trim();
            if (!MaidenheadLocator.IsValidLocator(me) || !MaidenheadLocator.IsValidLocator(park)) return false;
            km = (int)Math.Round(MaidenheadLocator.Distance(me, park));
            int allowed = ParkMismatchKm + (me.Length <= 4 ? 100 : 0) + (park.Length <= 4 ? 100 : 0);
            return km > allowed;
        }

        // Which program a lone reference belongs to, or null when it is not a reference at all. The
        // four formats cannot be confused with each other, which is what lets the Verify Log tool offer
        // to move a reference out of a comment without having to ask the operator which program it is.
        public static string ProgramOf(string reference)
        {
            string t = (reference ?? "").Trim().ToUpperInvariant();
            if (t.Length == 0) return null;
            if (IsValidIota(t)) return "IOTA";
            if (IsValidSota(t)) return "SOTA";
            if (IsValidWwff(t)) return "WWFF";
            if (IsValidPota(t)) return "POTA";
            return null;
        }

        // HOW TO FIX A WWFF PARK, not just "wrong". Says how one is written, and when the mistake is a
        // usual one - no dash, the zeros left out, one F, a space - gives the number it was surely
        // meant to be: "4XFF16" -> 4XFF-0016.
        internal static string WwffHowToFix(string boxName, string typed)
        {
            string t = (typed ?? "").Trim();
            string text = boxName + " \"" + t + "\" is not a park number."
                + Environment.NewLine + "Write it as: country, FF, a dash, four digits - 4XFF-0016.";
            string guess = GuessWwff(t);
            // A statement, not "did you mean ...?": the dialog ends with its own yes/no question, and a
            // second question above it would leave "Yes" answering the wrong one.
            if (guess != null) text += Environment.NewLine + "It is probably " + guess + ".";
            return text;
        }

        internal static readonly Regex WwffLoosePattern =
            new Regex(@"^([A-Z0-9]{1,4}?)F{1,2}[\s\-_/.]*(\d{1,4})$", RegexOptions.Compiled);

        // The park a mistyped reference was meant to be, or null when there is no safe guess.
        public static string GuessWwff(string typed)
        {
            string t = (typed ?? "").Trim().ToUpperInvariant();
            Match m = WwffLoosePattern.Match(t);
            if (!m.Success) return null;
            string guess = m.Groups[1].Value + "FF-" + m.Groups[2].Value.PadLeft(4, '0');
            return IsValidWwff(guess) && guess != t ? guess : null;
        }
        private static readonly Regex WwffInText =
            new Regex(@"(?<![A-Z0-9])([A-Z0-9]{1,4}?)FF[\s\-_/.:#]*(\d{1,4})(?![A-Z0-9])", RegexOptions.Compiled);

        // THE WWFF PARK WRITTEN SOMEWHERE IN A COMMENT, small mistakes put right: "4XFF41", "4XFF 0041", and "WWFF-0041",
        // where the program's name stands in place of the country (4X1ZQ, 2026-12-29). Only a park that is on the
        // list is given: "STAFF 12" looks like one too. For WWFF the country comes from the callsign: sameCountry says
        // whether a prefix (4X) is of its country. Null when there is none, or when more than one fits.
        internal static WwffDirectory.Park WwffParkIn(string comment, Func<string, bool> sameCountry)
        {
            WwffDirectory.Park found = null;
            foreach (Match m in WwffInText.Matches((comment ?? "").ToUpperInvariant()))
            {
                string number = "FF-" + m.Groups[2].Value.PadLeft(4, '0');
                var fits = new List<WwffDirectory.Park>();
                if (m.Groups[1].Value != "WW")
                {
                    WwffDirectory.Park park = WwffDirectory.Find(m.Groups[1].Value + number);
                    if (park != null) fits.Add(park);
                }
                else
                    foreach (WwffDirectory.Park park in WwffDirectory.List.EndingWith(number))
                        if (sameCountry(park.Ref.Substring(0, park.Ref.Length - number.Length))) fits.Add(park);

                foreach (WwffDirectory.Park park in fits)
                {
                    if (found != null && found.Ref != park.Ref) return null;
                    found = park;
                }
            }
            return found;
        }

        internal static readonly Regex CastlePattern = new Regex(@"^[A-Z0-9]{1,4}-\d{5}$", RegexOptions.Compiled);
        public static bool IsValidCastle(string s) { return CastlePattern.IsMatch((s ?? "").Trim()); }

        internal static string ParkNotListedTip(string reference)
        {
            return reference + " is not on the WWFF park list. Check the number.";
        }
    }
}
