using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Threading;

namespace HolyLogger.Tests
{
    // A QRZ LOOKUP THAT FAILS LATE TOUCHES NOTHING (2027-01-01). A request gives up after 20 seconds; by then the form
    // often holds another station. The real lookup is run here on a main window that is never opened, with a pretend
    // QRZ that answers when the test says so. Nothing goes to the internet.
    public static class QrzLateFailureTests
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        sealed class PretendQrz : HttpMessageHandler
        {
            public readonly TaskCompletionSource<HttpResponseMessage> Answer = new TaskCompletionSource<HttpResponseMessage>();
            public int Asked;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) { Interlocked.Increment(ref Asked); return Answer.Task; }
        }

        sealed class Form
        {
            public readonly MainWindow Window = (MainWindow)FormatterServices.GetUninitializedObject(typeof(MainWindow));
            public Form()
            {
                foreach (string box in new[] { "TB_DXCallsign", "TB_DX_Name", "TB_State", "TB_QTH", "TB_ITUZone", "TB_CQZone", "TB_DXLocator" }) Set(box, new TextBox());
                Set("_sinceCallsignTyped", System.Diagnostics.Stopwatch.StartNew());
                Window.isNetworkAvailable = false;
            }
            static FieldInfo F(string name) => typeof(MainWindow).GetField(name, Any);
            public void Set(string field, object value) => F(field).SetValue(Window, value);
            TextBox Box(string name) => (TextBox)F(name).GetValue(Window);

            // What typing a callsign does, and then the details that came for it.
            public void Station(string call, string name, string state, string town, string itu, string cq)
            {
                Box("TB_DXCallsign").Text = call; F("callsignLookupRevision").SetValue(Window, (int)F("callsignLookupRevision").GetValue(Window) + 1);
                Window.FName = name; Box("TB_State").Text = state; Box("TB_QTH").Text = town; Box("TB_ITUZone").Text = itu; Box("TB_CQZone").Text = cq;
            }
            public Task Ask() => (Task)typeof(MainWindow).GetMethod("AskQrzForForm", Any).Invoke(Window, new object[] { false });
            public string Shows => string.Join("|", Box("TB_DXCallsign").Text, Window.FName, Box("TB_State").Text, Box("TB_QTH").Text, Box("TB_ITUZone").Text, Box("TB_CQZone").Text);
        }

        static void Wait(Func<bool> done)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!done() && clock.ElapsedMilliseconds < 10000)
            {
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Thread.Sleep(5);
            }
            Check.True(done(), "it ended");
        }

        static void WithQrz(Action<PretendQrz> test)
        {
            FieldInfo client = typeof(MainWindow).GetField("_sharedHttpClient", Any);
            object real = client.GetValue(null);
            var before = SynchronizationContext.Current;
            var qrz = new PretendQrz();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try { client.SetValue(null, new HttpClient(qrz)); test(qrz); }
            finally { client.SetValue(null, real); SynchronizationContext.SetSynchronizationContext(before); }
        }

        [Test] public static void A_late_failure_leaves_the_next_station_alone()
        {
            WithQrz(qrz =>
            {
                var form = new Form();
                form.Set("_SessionKey", "pretend");
                form.Station("K1ABC", "", "", "", "8", "5");
                Task lookup = form.Ask();
                Wait(() => qrz.Asked == 1);
                form.Station("DL2XYZ", "Hans", "BY", "Munich", "28", "14");
                qrz.Answer.SetException(new TaskCanceledException("20 seconds are over"));
                Wait(() => lookup.IsCompleted);
                Check.Equal("DL2XYZ|Hans|BY|Munich|28|14", form.Shows, "the second station, whole");
            });
        }

        [Test] public static void The_same_callsign_opened_for_editing_is_left_alone_too()
        {
            WithQrz(qrz =>
            {
                var form = new Form();
                form.Set("_SessionKey", "pretend");
                form.Station("K1ABC", "", "", "", "8", "5");
                Task lookup = form.Ask();
                Wait(() => qrz.Asked == 1);
                form.Station("K1ABC", "Old name", "MA", "Boston", "8", "5");   // opening a contact counts as a new callsign
                qrz.Answer.SetResult(new HttpResponseMessage { Content = new StringContent(
                    "<QRZDatabase xmlns=\"http://xmldata.qrz.com\"><Callsign><call>K1ABC</call><fname>New</fname><state>CT</state><addr2>Newington</addr2></Callsign><Session><Key>pretend</Key></Session></QRZDatabase>") });
                Wait(() => lookup.IsCompleted);
                Check.Equal("K1ABC|Old name|MA|Boston|8|5", form.Shows, "as it was saved");
            });
        }

        [Test] public static void A_failure_for_this_station_keeps_its_zones_and_the_name_he_typed()
        {
            WithQrz(qrz =>
            {
                var form = new Form();
                form.Set("_SessionKey", "pretend");
                form.Station("K1ABC", "Bob", "", "", "8", "5");
                Task lookup = form.Ask();
                qrz.Answer.SetException(new HttpRequestException("no answer"));
                Wait(() => lookup.IsCompleted);
                Check.Equal("K1ABC|Bob|||8|5", form.Shows);
            });
        }

        [Test] public static void Without_a_login_or_internet_the_zones_stay()
        {
            WithQrz(qrz =>
            {
                var form = new Form();
                form.Station("K1ABC", "", "left over", "left over", "8", "5");
                Task lookup = form.Ask();
                Wait(() => lookup.IsCompleted);
                Check.Equal("K1ABC||||8|5", form.Shows, "zones kept, the last station's state and town gone");
                Check.Equal(0, qrz.Asked, "nobody was asked");
            });
        }

        [Test] public static void Opening_a_contact_for_editing_ends_the_lookup_on_its_way()
        {
            string dir = Environment.GetEnvironmentVariable("HOLY_SRC");
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
            string all = File.ReadAllText(Path.Combine(dir, "MainWindow.QsoForm.cs"));
            int start = all.IndexOf("void LoadQsoForUpdate()", StringComparison.Ordinal), counted = all.IndexOf("callsignLookupRevision++;", start, StringComparison.Ordinal);
            Check.True(start > 0 && counted > start && counted < all.IndexOf("ClearBtn_Click(null, null)", start, StringComparison.Ordinal), "LoadQsoForUpdate counts as a new callsign");
        }
    }
}
