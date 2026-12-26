using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace HolyLogger.Tests
{
    // THE RADIO ALWAYS GOES BACK TO RECEIVE (2026-12-26), with a pretend radio.
    public static class TransmitGuardTests
    {
        sealed class Radio
        {
            public volatile bool There = true, Dead, Hangs;
            public volatile bool Sending;
            public int Receives, Emergencies;
            public bool Online() { if (Dead) throw new COMException("the server is gone"); return There; }
            public void Receive() { if (Dead) throw new COMException("the server is gone"); Receives++; if (There) Sending = false; }
            public void Emergency() { Interlocked.Increment(ref Emergencies); Sending = false; }
        }

        static TransmitGuard Sending(Radio r, string owner = "voice")
        {
            var g = new TransmitGuard();
            g.Key(owner, r.Online, r.Receive, r.Emergency);
            r.Sending = true;
            return g;
        }

        static bool Soon(Func<bool> yes, int ms = 2000)
        {
            for (int i = 0; i < ms / 10; i++) { if (yes()) return true; Thread.Sleep(10); }
            return yes();
        }

        [Test] public static void Usually_receive_is_said_once_and_that_is_all()
        {
            var r = new Radio(); var g = Sending(r);
            Check.True(g.Pending && !g.Waiting, "sending");
            g.Release("voice");
            Check.False(r.Sending, "receives at once");
            g.Check(); g.Check();
            Check.False(g.Pending, "finished");
            Check.Equal(1, r.Receives, "his own microphone right after it is not cut off");
            Check.Equal(0, r.Emergencies);
        }

        [Test] public static void A_radio_that_was_away_is_told_when_it_is_back()
        {
            var r = new Radio(); var g = Sending(r);
            r.There = false;
            g.Release("voice"); g.Check(); g.Check();
            Check.True(r.Sending && g.Waiting, "it could not hear it");
            r.There = true;
            g.Check(); Check.False(r.Sending, "told when it is back");
            g.Check(); Check.False(g.Pending, "finished");
        }

        [Test] public static void A_radio_that_goes_away_right_after_it_is_told_again()
        {
            var r = new Radio(); var g = Sending(r);
            g.Release("voice"); r.There = false; g.Check(); r.Sending = true;   // it was not heard after all
            r.There = true; g.Check();
            Check.False(r.Sending, "told again");
        }

        [Test] public static void The_first_radio_is_told_when_another_was_chosen()
        {
            var one = new Radio(); var g = Sending(one);
            g.Finish(50);
            Check.False(one.Sending, "the radio that was sending");
            Check.False(g.Pending, "nothing left over");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            g.Finish(1000);
            Check.True(clock.ElapsedMilliseconds < 200, "no wait when nothing was sent");
        }

        [Test] public static void Only_the_one_who_switched_it_on_switches_it_off()
        {
            var r = new Radio(); var g = Sending(r, "RTTY");
            g.Release("voice");
            Check.True(r.Sending, "RTTY goes on");
            g.Release("RTTY");
            Check.False(r.Sending, "RTTY ended");
        }

        [Test] public static void A_window_that_hangs_does_not_keep_it_on()
        {
            var r = new Radio(); var g = Sending(r);
            g.MustEndWithin(g.KeyOf("voice"), 100);
            Check.True(Soon(() => !r.Sending), "without the window");
            Check.Equal(1, r.Emergencies);

            r = new Radio(); g = Sending(r);
            g.MustEndWithin(g.KeyOf("voice"), 100);
            g.Release("voice"); Thread.Sleep(300);
            Check.Equal(0, r.Emergencies, "not when the window did it in time");
        }

        [Test] public static void A_late_end_of_a_stopped_message_does_not_cut_the_next_one()
        {
            var r = new Radio(); var g = Sending(r);
            object first = g.KeyOf("voice");
            g.Release("voice");
            g.Key("voice", r.Online, r.Receive, r.Emergency); r.Sending = true;
            g.MustEndWithin(first, 50); Thread.Sleep(250);
            Check.True(r.Sending, "the next message goes on");
        }

        [Test] public static void A_crash_brings_it_back()
        {
            var r = new Radio(); Sending(r);
            TransmitGuard.ProgramIsCrashing(2000);
            Check.False(r.Sending, "receives before the program is gone");
            TransmitGuard.ProgramIsCrashing(2000);
            Check.Equal(1, r.Emergencies, "once");
            new TransmitGuard();
            TransmitGuard.ProgramIsCrashing(2000);      // nothing was sent: nothing happens
        }

        [Test] public static void When_the_radios_program_is_gone_another_way_is_used()
        {
            var r = new Radio(); var g = Sending(r);
            r.Dead = true;
            g.Release("voice");
            for (int i = 0; i < 5; i++) g.Check();
            Check.True(Soon(() => !r.Sending), "said another way");
            Check.False(g.Pending, "finished");
        }

        // The sound card is unplugged while RTTY is sent. A handle that is no sound card refuses the sound as one does.
        [Test] public static void RTTY_ends_when_the_sound_card_is_gone()
        {
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            Type t = typeof(RttyAfskSender);
            var s = RttyAfskSender.WithoutDevice(b => { });
            FieldInfo wave = t.GetField("_wave", hidden);
            var blocks = (short[][])t.GetField("_blocks", hidden).GetValue(s);
            var pins = blocks.Select(b => GCHandle.Alloc(b, GCHandleType.Pinned)).ToArray();
            var headers = blocks.Select(b => Marshal.AllocHGlobal(256)).ToArray();
            t.GetField("_pins", hidden).SetValue(s, pins);
            t.GetField("_headers", hidden).SetValue(s, headers);
            wave.SetValue(s, new IntPtr(0x7FFF1234));
            var heard = new List<bool>();
            s.BusyChanged += b => { lock (heard) heard.Add(b); };
            s.Send("CQ CQ DE 4X0TEST");
            bool ended = Soon(() => { lock (heard) return heard.Count == 2; }, 4000);
            wave.SetValue(s, IntPtr.Zero);
            Check.True(ended && heard[0] && !heard[1], "back to receive by itself");
            Check.True(s.CardGone, "another sender is opened for the next text");
            Check.False(s.Send("MORE"), "this one takes no more");
            s.Dispose();
        }
    }
}
