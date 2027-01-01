namespace HolyLogger.Tests
{
    // ALERT ON ENTITY, in the Alerts window: what is stored, what rings, and what typing finds.
    public static class AlertEntitiesTests
    {
        [Test] public static void A_star_in_a_callsign_finds_many()
        {
            var lines = new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase) { "*WWA", "VP8*", "A*B*C", "4Z5SL", "*" };
            var modes = new System.Collections.Generic.Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase) { { "VP8*", "CW" } };
            System.Func<string, string, string> line = (c, m) => AlertCalls.LineOf(lines, modes, c, m);
            Check.Equal("*WWA", line("EG3WWA", "FT8"), "the end");
            Check.Equal("*WWA", line("eg3wwa/p", "FT8"), "portable, small letters");
            Check.Equal("VP8*", line("VP8LP", "CW"), "the beginning, on its mode");
            Check.True(line("VP8LP", "SSB") == null, "another mode");
            Check.Equal("A*B*C", line("A1B2C", "CW"), "two stars");
            Check.True(line("A1C", "CW") == null, "the middle is missing");
            Check.Equal("4Z5SL", line("4Z5SL/M", "CW"), "a plain line as before");
            Check.True(line("WWA3EG", "CW") == null, "not the beginning; and a star alone finds nothing");
            Check.True(AlertCalls.LooksRight("*WWA") && AlertCalls.LooksRight("4Z5SL"), "no question");
            Check.True(!AlertCalls.LooksRight("*") && !AlertCalls.LooksRight("WWA") && !AlertCalls.LooksRight("*W-A"), "asked about");
        }

        [Test] public static void The_list_survives_saving()
        {
            var map = AlertEntities.Parse("336,291=cw, junk,0,336=SSB");
            Check.Equal(2, map.Count, "two entities");
            Check.Equal("336,291=CW", AlertEntities.Format(map), "written back");
            Check.Equal(0, AlertEntities.Parse(null).Count, "nothing stored");
        }

        [Test] public static void Only_the_entity_and_its_mode_ring()
        {
            var map = AlertEntities.Parse("336,291=CW");
            Check.True(AlertEntities.IsAlert(map, 336, "FT8"), "any mode");
            Check.True(AlertEntities.IsAlert(map, 291, "CW"), "the mode asked for");
            Check.False(AlertEntities.IsAlert(map, 291, "SSB"), "another mode");
            Check.False(AlertEntities.IsAlert(map, 230, "CW"), "another entity");
            Check.False(AlertEntities.IsAlert(map, 0, "CW"), "no entity");
        }

        [Test] public static void Typing_finds_the_number_or_the_name()
        {
            Check.Equal(0, AlertEntities.Rank("1", 1, "Canada"), "the number itself comes first");
            Check.Equal(1, AlertEntities.Rank("1", 100, "Argentina"), "then numbers beginning with it");
            Check.Equal(-1, AlertEntities.Rank("1", 336, "Israel"), "not this one");
            Check.Equal(0, AlertEntities.Rank("isr", 336, "Israel"), "name");
            Check.Equal(1, AlertEntities.Rank("germ", 230, "Fed. Rep. of Germany"), "a later word");
            Check.Equal(-1, AlertEntities.Rank("ra", 336, "Israel"), "not the middle of a word");
        }

        [Test] public static void States_are_kept_and_matched_like_entities()
        {
            var map = AlertStates.Parse("TX,ca=cw,ZZ,TX=SSB");
            Check.Equal("TX,CA=CW", AlertStates.Format(map), "written back");
            Check.True(AlertStates.IsAlert(map, "TX", "FT8"), "any mode");
            Check.True(AlertStates.IsAlert(map, "CA", "CW"), "the mode asked for");
            Check.False(AlertStates.IsAlert(map, "CA", "SSB"), "another mode");
            Check.False(AlertStates.IsAlert(map, "NY", "CW"), "another state");
            Check.False(AlertStates.IsAlert(map, "", "CW"), "state not known");
            Check.Equal(50, System.Linq.Enumerable.Count(AlertStates.All()), "all the states");
        }

        [Test] public static void Typing_finds_the_state()
        {
            Check.Equal(0, AlertStates.Rank("tx", "TX", "Texas"), "two letters");
            Check.Equal(1, AlertStates.Rank("tex", "TX", "Texas"), "name");
            Check.Equal(2, AlertStates.Rank("caro", "NC", "North Carolina"), "a later word");
            Check.Equal(-1, AlertStates.Rank("tx", "CA", "California"), "not this one");
        }
    }
}
