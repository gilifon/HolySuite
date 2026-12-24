namespace HolyLogger.Tests
{
    // WHAT IS TAKEN FOR A DIRECTION (2026-12-23): a controller that knows only azimuth.
    public static class RotatorLinkTests
    {
        static double? Azimuth(string answer)
        {
            double a;
            return RotatorLink.TryAzimuthOnly(answer, out a) ? a : (double?)null;
        }

        [Test] public static void Azimuth_only_answers_are_read()
        {
            Check.True(Azimuth("+0123\r\n\n\n") == 123, "GS-232A");
            Check.True(Azimuth("+0123\r") == 123, "GS-232A, return only");
            Check.True(Azimuth("AZ=007\r\n") == 7, "GS-232B");
            Check.True(Azimuth("+0123+0045\r\n") == 123, "with elevation");
            Check.True(Azimuth("\r\n+0359\r\n") == 359, "after an empty line");
            Check.True(Azimuth("+0400\r\n") == 40, "past north");
        }

        [Test] public static void Nothing_else_is_a_direction()
        {
            foreach (string s in new[] { null, "", "\n", "?>\r\n", "RPRT -5\n", "+01234\r\n", "+0999\r\n", "FA00014250000;", "EL=012" })
                Check.True(Azimuth(s) == null, "not a direction: " + s);
        }

        // ---------------------------------------------------------------- turning (2026-12-24)

        // An antenna and its control box, 6 degrees a second. wound: how far it really stands from the middle of
        // its turn, so more than 180 to either side is past the limited azimuth.
        // "stops": the box knows its own ends. "short": it always takes the shorter way, over the limit too.
        static RotatorTurn.Act Turn(int limit, double from, double to, string box, out double wound, out double farthest, out double seconds, double every = 1)
        {
            var t = new RotatorTurn(limit);
            wound = from;
            farthest = System.Math.Abs(from);
            double target = from;
            t.Read(System.Math.Round(RotatorTurn.AzimuthOf(wound, limit)) % 360);
            t.Order(to, 0);
            for (seconds = 0; seconds < 300; seconds += every)
            {
                double go;
                var act = t.Next(seconds, out go);
                if (act == RotatorTurn.Act.Go)
                    target = box == "stops" ? RotatorTurn.PlaceOf(go, limit) : wound + RotatorTurn.Short(go - RotatorTurn.AzimuthOf(wound, limit));
                else if (act != RotatorTurn.Act.Nothing) return act;
                if (box != "dead")
                {
                    double way = box == "backwards" ? -1 : 1;
                    wound += way * System.Math.Max(-6 * every, System.Math.Min(6 * every, target - wound));
                }
                farthest = System.Math.Max(farthest, System.Math.Abs(wound));
                t.Read(System.Math.Round(RotatorTurn.AzimuthOf(wound, limit)) % 360);
            }
            return RotatorTurn.Act.Nothing;
        }

        [Test] public static void The_antenna_never_passes_the_limited_azimuth()
        {
            foreach (double every in new[] { 1.0, 5.0 })          // seconds between readings, Options
            foreach (string box in new[] { "stops", "short" })
                foreach (int limit in new[] { 0, 90, 180, 275 })
                    for (int from = -174; from <= 174; from += 12)
                        for (int to = 0; to < 360; to += 15)
                        {
                            double wound, farthest, seconds;
                            var act = Turn(limit, from, to, box, out wound, out farthest, out seconds, every);
                            string what = every + " s, " + box + ", limit " + limit + ", from " + from + " to " + to + ": " + act + " at " + wound;
                            Check.True(act == RotatorTurn.Act.Arrived, what);
                            Check.True(farthest <= 180, "passed the limit: " + what);
                            Check.True(System.Math.Abs(RotatorTurn.Short(RotatorTurn.AzimuthOf(wound, limit) - to)) <= 3, "not there: " + what);
                            Check.True(seconds <= System.Math.Abs(RotatorTurn.PlaceOf(to, limit) - from) / 6 + 7 + 3 * every, "stopped on the way: " + what);
                        }
        }

        [Test] public static void A_direction_at_the_limit_is_held_off_it()
        {
            Check.True(RotatorTurn.Allowed(179, 180) == 178, "179");
            Check.True(RotatorTurn.Allowed(181, 180) == 182, "181");
            Check.True(RotatorTurn.Allowed(90, 180) == 90, "90");
            Check.True(RotatorTurn.Allowed(1, 0) == 2 && RotatorTurn.Allowed(359, 0) == 358, "limit 0");
        }

        // It coasted to 181, then is sent to 90: back the way it came, not once more round.
        [Test] public static void A_hair_past_the_limit_is_not_the_other_end()
        {
            var t = new RotatorTurn(180);
            double go;
            t.Read(176); t.Read(179); t.Read(181);
            t.Order(90, 0);
            Check.True(t.Next(0, out go) == RotatorTurn.Act.Go && go == 90, "to " + go);
        }

        [Test] public static void An_antenna_that_does_not_obey_is_given_up()
        {
            double wound, farthest, seconds;
            Check.True(Turn(180, 0, 90, "dead", out wound, out farthest, out seconds) == RotatorTurn.Act.DoesNotMove && seconds < 16, "dead");
            Check.True(Turn(180, 0, 90, "backwards", out wound, out farthest, out seconds) == RotatorTurn.Act.WrongWay && wound > -20, "backwards");
        }

        // HIS BUG, 2026-12-24: the antenna on its way to a far circle, and the circle dragged back to the antenna.
        // It counted as already there, so the controller was never told, and went on to the first place.
        [Test] public static void The_circle_dragged_back_to_a_turning_antenna_stops_it_there()
        {
            foreach (int off in new[] { 0, 1, -1, 4, -4, 30, -30 })
            {
                var t = new RotatorTurn(180);
                double at = 0, target = 0, go, asked = 0;
                t.Read(0); t.Order(120, 0);
                bool arrived = false;
                for (double now = 0; now < 60; now += 0.4)
                {
                    if (System.Math.Abs(now - 8) < 0.01) { asked = System.Math.Round(at) + off; t.Order(asked, now); }
                    var act = t.Next(now, out go);
                    if (act == RotatorTurn.Act.Go) target = RotatorTurn.PlaceOf(go, 180);
                    Check.True(act != RotatorTurn.Act.WrongWay && act != RotatorTurn.Act.DoesNotMove, off + ": " + act);
                    arrived |= act == RotatorTurn.Act.Arrived;
                    at += System.Math.Max(-2.4, System.Math.Min(2.4, target - at));
                    t.Read((System.Math.Round(at) + 360) % 360);
                }
                Check.True(arrived && System.Math.Abs(at - asked) <= 1, off + ": asked " + asked + ", stands at " + at);
            }
        }

        [Test] public static void A_cable_with_a_CH340_is_told_about_its_driver()
        {
            Check.True(RotatorLink.CannotOpen("COM11", "USB-SERIAL CH340").Contains("Roll Back Driver"), "CH340");
            Check.True(!RotatorLink.CannotOpen("COM16", "Silicon Labs Dual CP2105").Contains("CH340"), "another cable");
            Check.True(!RotatorLink.CannotOpen("COM1", null).Contains("CH340"), "no name");
        }

        // STOP goes away with the reading that shows the target - but not when the circle was dragged back to an
        // antenna that is only passing there.
        [Test] public static void The_antenna_is_there_at_the_reading_that_shows_it()
        {
            var t = new RotatorTurn(180);
            double go;
            t.Read(0); t.Order(12, 0); t.Next(0, out go);
            Check.True(!t.There, "just ordered");
            t.Read(6); t.Next(1, out go);
            Check.True(!t.There, "on the way");
            t.Read(12);
            Check.True(t.Next(2, out go) == RotatorTurn.Act.Nothing && t.There && t.Turning, "shows it, still watched");
            Check.True(t.Next(3, out go) == RotatorTurn.Act.Arrived, "stands still");

            t = new RotatorTurn(180);
            t.Read(0); t.Order(120, 0); t.Next(0, out go);
            t.Read(30); t.Order(30, 5); t.Next(5, out go);
            Check.True(!t.There, "dragged back to it");
            t.Read(33); t.Next(6, out go);
            Check.True(!t.There, "ran past");
            t.Read(30); t.Next(7, out go);
            Check.True(t.There, "came back");
        }

        [Test] public static void Auto_turn_stays_below_the_gap()
        {
            Check.True(!RotatorTurn.WorthTurning(59, 50, 10), "9 degrees");
            Check.True(RotatorTurn.WorthTurning(60, 50, 10) && RotatorTurn.WorthTurning(40, 50, 10), "10 degrees");
            Check.True(!RotatorTurn.WorthTurning(355, 3, 10) && RotatorTurn.WorthTurning(350, 5, 10), "across north");
            Check.True(!RotatorTurn.WorthTurning(50, 50, 0) && RotatorTurn.WorthTurning(52, 50, 0), "no gap");
        }
    }
}
