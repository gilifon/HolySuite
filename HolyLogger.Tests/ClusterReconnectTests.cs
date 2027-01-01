using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HolyLogger.Tests
{
    // A CLUSTER CONNECTION THAT DROPPED AND CAME BACK (2027-01-01): a spot from the time between is news and rings; one from
    // before the program connected does not. The real connection loop, with a pretend cluster on this computer.
    public static class ClusterReconnectTests
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static FieldInfo F(string name) => typeof(MainWindow).GetField(name, Any);

        static bool IsNews(MainWindow w, long unixTime)
        {
            Type type = typeof(MainWindow).GetNestedType("ClusterSpotViewItem", Any);
            object spot = Activator.CreateInstance(type, true);
            type.GetProperty("UnixTime", Any).SetValue(spot, unixTime);
            return (bool)typeof(MainWindow).GetMethod("ClusterSpotArrivedWhileConnected", Any).Invoke(w, new[] { spot });
        }

        static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        [Test] public static void A_spot_from_the_time_the_line_was_down_rings()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
            string log = Path.Combine(Path.GetTempPath(), "cluster-test-" + port + ".log");
            object realUrl = F("HolyClusterWebSocketUrl").GetValue(null), realLog = F("ClusterLogPath").GetValue(null);
            var w = (MainWindow)FormatterServices.GetUninitializedObject(typeof(MainWindow));
            var close = typeof(MainWindow).GetMethod("CloseClusterWebSocket", Any);
            var asked = new List<string>();

            using (var server = new HttpListener())
            {
                server.Prefixes.Add("http://localhost:" + port + "/");
                server.Start();
                Func<WebSocket> accept = () =>
                {
                    var context = server.GetContextAsync();
                    Check.True(context.Wait(30000), "the program connects");
                    WebSocket socket = context.Result.AcceptWebSocketAsync(null).Result.WebSocket;
                    var buffer = new byte[1000];
                    var got = socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                    Check.True(got.Wait(10000), "it asks for the spots");
                    asked.Add(Encoding.UTF8.GetString(buffer, 0, got.Result.Count));
                    return socket;
                };
                Action start = () => Task.Run(() => (Task)typeof(MainWindow).GetMethod("ConnectClusterWebSocketAsync", Any).Invoke(w, new object[] { null, null }));
                try
                {
                    F("HolyClusterWebSocketUrl").SetValue(null, "ws://localhost:" + port + "/");
                    F("ClusterLogPath").SetValue(null, log);

                    long before = Now - 60;
                    start();
                    WebSocket first = accept();
                    long last = Now;
                    Check.False(IsNews(w, before), "spotted before he was there");
                    Check.True(IsNews(w, Now + 1), "spotted while connected");

                    F("clusterLastSpotTime").SetValue(w, last);
                    Thread.Sleep(1100);
                    first.Abort();                                   // the line drops
                    long between = Now;
                    WebSocket second = accept();                     // ten seconds later it is back
                    Check.True(asked[1].Contains("\"last_time\":" + last), "only what came after the last spot is asked for: " + asked[1]);
                    Check.True(Now - between >= 5, "some time has passed");
                    Check.True(IsNews(w, between), "spotted while the line was down");
                    Check.False(IsNews(w, before), "and still not what was there before him");

                    close.Invoke(w, null);                           // the cluster turned off, and on again later
                    Thread.Sleep(1100);
                    start();
                    WebSocket third = accept();
                    Check.False(IsNews(w, between), "he was away: history");
                    close.Invoke(w, null);
                    second.Dispose(); third.Dispose();
                }
                finally
                {
                    close.Invoke(w, null);
                    F("HolyClusterWebSocketUrl").SetValue(null, realUrl); F("ClusterLogPath").SetValue(null, realLog);
                    try { File.Delete(log); } catch (IOException) { }
                }
            }
        }
    }
}
