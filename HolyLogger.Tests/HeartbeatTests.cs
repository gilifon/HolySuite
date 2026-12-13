using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HolyLogger.Tests
{
    // THE "ON THE AIR" MESSAGE TO IARC when IARC stops answering and then comes back. The server here
    // is a small one on this computer; nothing is sent to IARC.
    public static class HeartbeatTests
    {
        [Test] public static void The_heartbeat_has_a_time_limit_shorter_than_a_minute()
        {
            Check.True(Helper.HeartbeatHttpClient.Timeout < TimeSpan.FromMinutes(1),
                       "given up before the next one is due");
        }

        [Test] public static void After_a_silent_server_comes_back_the_heartbeat_gets_through()
        {
            bool answering = false;
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                string url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/heartbeat";
                // Two connections, as Windows allows to a real server (this computer itself has no limit).
                ServicePointManager.FindServicePoint(new Uri(url)).ConnectionLimit = 2;

                Task.Run(() =>
                {
                    try
                    {
                        while (true)
                        {
                            TcpClient connection = listener.AcceptTcpClient();
                            bool answer = Volatile.Read(ref answering);
                            Task.Run(() => Serve(connection, answer));
                        }
                    }
                    catch (SocketException) { }          // the listener was stopped: the test is over
                    catch (ObjectDisposedException) { }
                });

                using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(1) })
                {
                    var silent = new Task<bool>[4];
                    for (int i = 0; i < silent.Length; i++) silent[i] = Helper.SendHeartbeatAsync(client, url);
                    Check.True(Task.WaitAll(silent, 10000), "every unanswered heartbeat is given up");
                    foreach (var one in silent) Check.False(one.Result, "not answered");

                    Volatile.Write(ref answering, true);
                    var next = Helper.SendHeartbeatAsync(client, url);
                    Check.True(next.Wait(10000) && next.Result, "the next heartbeat gets through");
                }
            }
            finally { listener.Stop(); }
        }

        private static void Serve(TcpClient connection, bool answer)
        {
            try
            {
                using (connection)
                {
                    NetworkStream stream = connection.GetStream();
                    var buffer = new byte[4096];
                    stream.Read(buffer, 0, buffer.Length);
                    if (answer)
                    {
                        byte[] reply = Encoding.ASCII.GetBytes(
                            "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK");
                        stream.Write(reply, 0, reply.Length);
                    }
                    else stream.Read(buffer, 0, buffer.Length);   // silent until the other side gives up
                }
            }
            catch (Exception) { }   // the other side closed first
        }
    }
}
