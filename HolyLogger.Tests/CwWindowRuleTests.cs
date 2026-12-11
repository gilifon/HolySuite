namespace HolyLogger.Tests
{
    // WHEN A CW WINDOW CLOSED BY HAND STAYS CLOSED. A friend's log of 2026-12-10: the keyer came up
    // at the start with the radio in DIGI, he closed it, and going to CW then opened nothing.
    public static class CwWindowRuleTests
    {
        [Test] public static void Closed_by_hand_outside_CW_still_opens_with_CW()
        {
            Check.True(CwWindowRule.OpensWithCwAfterClose(was: true, byHand: true, inCw: false), "closed in DIGI");
        }

        [Test] public static void Closed_by_hand_in_CW_stays_closed()
        {
            Check.True(!CwWindowRule.OpensWithCwAfterClose(was: true, byHand: true, inCw: true), "closed in CW");
        }

        [Test] public static void Closed_by_the_program_changes_nothing()
        {
            Check.True(CwWindowRule.OpensWithCwAfterClose(was: true, byHand: false, inCw: true), "the radio left CW");
            Check.True(!CwWindowRule.OpensWithCwAfterClose(was: false, byHand: false, inCw: false), "was already no");
        }

        [Test] public static void A_close_outside_CW_does_not_bring_back_a_window_he_closed_in_CW()
        {
            Check.True(!CwWindowRule.OpensWithCwAfterClose(was: false, byHand: true, inCw: false), "stays no");
        }

        [Test] public static void At_the_start_a_keyer_closed_outside_CW_waits_for_CW()
        {
            Check.True(!CwWindowRule.OpensAtStart(wasOpen: true, shutOutsideCw: true, inCwNow: false), "start in DIGI");
            Check.True(CwWindowRule.OpensAtStart(wasOpen: true, shutOutsideCw: true, inCwNow: true), "start in CW");
        }

        [Test] public static void At_the_start_a_keyer_that_was_open_comes_back_in_any_mode()
        {
            Check.True(CwWindowRule.OpensAtStart(wasOpen: true, shutOutsideCw: false, inCwNow: false), "was open, DIGI");
            Check.True(!CwWindowRule.OpensAtStart(wasOpen: false, shutOutsideCw: false, inCwNow: true), "closed in CW");
        }

        // "Open on any switching to CW" in Options (2026-12-11).
        [Test] public static void Ticked_it_opens_with_CW_also_after_a_close_by_hand()
        {
            Check.True(CwWindowRule.OpensOnComingIntoCw(always: true, allowed: true, wasOpen: false), "closed by hand in CW");
            Check.True(CwWindowRule.OpensOnComingIntoCw(always: true, allowed: false, wasOpen: false), "older keyer box off");
        }

        [Test] public static void Not_ticked_it_is_as_before()
        {
            Check.True(CwWindowRule.OpensOnComingIntoCw(always: false, allowed: true, wasOpen: true), "was open");
            Check.True(!CwWindowRule.OpensOnComingIntoCw(always: false, allowed: true, wasOpen: false), "closed by hand in CW");
            Check.True(!CwWindowRule.OpensOnComingIntoCw(always: false, allowed: false, wasOpen: true), "older keyer box off");
        }
    }
}
