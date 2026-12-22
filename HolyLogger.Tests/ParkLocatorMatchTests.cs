namespace HolyLogger.Tests
{
    // MY PARK AND MY LOCATOR: more than 50 km apart is "do not match".
    public static class ParkLocatorMatchTests
    {
        [Test] public static void A_park_far_from_my_locator_does_not_match()
        {
            int km;
            Check.True(ActivityReference.IsFarFromPark("KM72lb", "FN54vh", out km), "Israel and Maine");
            Check.True(km > 8000, "the distance is given");
            Check.False(ActivityReference.IsFarFromPark("KM72lb", "KM72lc", out km), "the next small square is near");
        }

        [Test] public static void A_short_locator_is_given_room_and_a_missing_one_says_nothing()
        {
            int km;
            // KM72 is about 150 km across: a park at its far corner is still in it.
            Check.False(ActivityReference.IsFarFromPark("KM72", "KM72xx", out km), "inside my own square");
            Check.False(ActivityReference.IsFarFromPark("", "FN54vh", out km), "no locator of mine");
            Check.False(ActivityReference.IsFarFromPark("KM72lb", "", out km), "a park with no locator");
        }
    }
}
