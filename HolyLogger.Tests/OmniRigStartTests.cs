using System;
using System.Runtime.InteropServices;

namespace HolyLogger.Tests
{
    // WHAT THE OPERATOR IS TOLD WHEN OMNIRIG WILL NOT START, and when the "Close OmniRig and try
    // again" button is offered. A user's log of 2026-12-10 had OmniRig.exe running and Windows
    // answering "Server execution failed"; the message said only that.
    public static class OmniRigStartTests
    {
        static Exception Com(int hr) { return new COMException("Server execution failed", hr); }

        static OmniRigStart.Seen Seen(bool running, bool? asAdmin)
        {
            return new OmniRigStart.Seen { Running = running, AsAdmin = asAdmin };
        }

        // CAT off and on again did nothing until a restart: a start that was over at once stayed "going on" (2026-12-30).
        [Test] public static void A_start_that_is_over_at_once_does_not_stop_the_next_one()
        {
            var one = new OneAtATime();
            int starts = 0;
            System.Func<System.Threading.Tasks.Task> quick = () => { starts++; return System.Threading.Tasks.Task.CompletedTask; };
            one.Run(quick);
            Check.True(one.Now == null, "nothing is going on after it");
            one.Run(quick);
            Check.Equal(2, starts, "the second start really starts");

            var slow = new System.Threading.Tasks.TaskCompletionSource<bool>();
            var first = one.Run(() => { starts++; return slow.Task; });
            Check.True(ReferenceEquals(first, one.Run(quick)), "while one is going on, the same one is given");
            Check.Equal(3, starts, "and no other is started");
            slow.SetResult(true);
            Check.True(one.Now == null, "over");
        }

        [Test] public static void OmniRig_as_admin_and_we_are_not_gives_the_untick_steps_and_no_button()
        {
            var e = Com(OmniRigStart.ServerExecFailure);
            string text = OmniRigStart.ProblemText(e, Seen(true, true), false);
            Check.True(text.Contains("OmniRig on this computer runs as administrator"), text);
            Check.True(text.Contains("Untick"), "the steps are there");
            Check.True(text.Contains(@"C:\Program Files (x86)\Afreet\OmniRig"), "the folder is written with single backslashes");
            Check.True(!OmniRigStart.CanOfferToClose(e, Seen(true, true), false), "no close button: we may not close it");
        }

        [Test] public static void Windows_own_elevation_code_gives_the_same_steps()
        {
            string text = OmniRigStart.ProblemText(Com(OmniRigStart.RequiresElevation), Seen(false, null), false);
            Check.True(text.Contains("OmniRig on this computer runs as administrator"), text);
        }

        [Test] public static void We_are_admin_and_OmniRig_is_not_says_start_HolyLogger_normally()
        {
            var e = Com(OmniRigStart.ServerExecFailure);
            string text = OmniRigStart.ProblemText(e, Seen(true, false), true);
            Check.True(text.Contains("HolyLogger is running as administrator and OmniRig is not"), text);
            Check.True(!OmniRigStart.CanOfferToClose(e, Seen(true, false), true), "closing OmniRig would not cure it");
        }

        [Test] public static void Running_with_the_same_rights_and_silent_offers_to_close_it()
        {
            var e = Com(OmniRigStart.ServerExecFailure);
            foreach (bool admin in new[] { false, true })
            {
                Check.True(OmniRigStart.CanOfferToClose(e, Seen(true, admin), admin), "button offered, admin=" + admin);
                string text = OmniRigStart.ProblemText(e, Seen(true, admin), admin);
                Check.True(text.Contains("does not answer HolyLogger"), text);
            }
        }

        [Test] public static void Rights_unknown_or_not_running_never_offers_the_button()
        {
            var e = Com(OmniRigStart.ServerExecFailure);
            Check.True(!OmniRigStart.CanOfferToClose(e, Seen(true, null), false), "rights unknown");
            Check.True(!OmniRigStart.CanOfferToClose(e, Seen(false, null), false), "not running");
            Check.True(!OmniRigStart.CanOfferToClose(new Exception("x"), Seen(true, false), false), "another fault");
            string text = OmniRigStart.ProblemText(e, Seen(false, null), false);
            Check.True(text.Contains("OmniRig is installed, but Windows could not start it"), text);
            Check.True(text.Contains("Most likely"), "a most likely fix is given");
            Check.True(!text.Contains("If it is not installed"), "never tells him to install what he has");
        }

        [Test] public static void Not_installed_says_so()
        {
            string text = OmniRigStart.ProblemText(Com(OmniRigStart.ClassNotRegistered), Seen(false, null), false);
            Check.True(text.Contains("Windows cannot find OmniRig"), text);
        }

        [Test] public static void Looking_for_OmniRig_never_throws()
        {
            OmniRigStart.Seen seen = OmniRigStart.Look();
            Check.True(seen.ToString().Length > 0, "a line for the log");
            OmniRigStart.WeAreAdmin();
        }
    }
}
