using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Xml.Linq;
using System.Device.Location;
using HolyParser;
using System.Runtime.InteropServices;

namespace HolyLogger
{
    public static class Helper
    {
        // THE STATION CALLSIGN BOX AS IT LOOKS ON THE MAIN WINDOW, drawn with the program's own
        // controls rather than pasted in as a picture, so it follows the theme and stays sharp at any
        // screen scaling. A message that names a box on the main window is asking the reader to go and
        // find it; showing that box is not asking anything.
        //
        // The label, the sizes and the two colours are the ones the real boxes carry (MainWindow.xaml:
        // the two-line "Station Callsign" caption, a 113x28 box, #90CAF9 filled, framed in form blue).
        // Set callsign later through the returned box: Tag holds the TextBlock the value is written in.
        public static System.Windows.FrameworkElement StationCallsignPicture(string callsign,
                                                                             out System.Windows.Controls.TextBlock valueText)
        {
            var row = new System.Windows.Controls.StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            };

            var caption = new System.Windows.Controls.TextBlock
            {
                FontSize = 16, Width = 60, LineHeight = 14,
                LineStackingStrategy = System.Windows.LineStackingStrategy.BlockLineHeight,
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
                Margin = new System.Windows.Thickness(0, 0, 8, 0)
            };
            caption.Inlines.Add(new System.Windows.Documents.Run("Station") { FontWeight = System.Windows.FontWeights.Bold });
            caption.Inlines.Add(new System.Windows.Documents.LineBreak());
            caption.Inlines.Add(new System.Windows.Documents.Run("Callsign"));
            row.Children.Add(caption);

            valueText = new System.Windows.Controls.TextBlock
            {
                Text = (callsign ?? string.Empty).Trim().ToUpperInvariant(),
                FontSize = 16, Foreground = System.Windows.Media.Brushes.Black,
                Margin = new System.Windows.Thickness(4, 0, 0, 0),
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            };
            row.Children.Add(new System.Windows.Controls.Border
            {
                Width = 113, Height = 28,
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x90, 0xCA, 0xF9)),
                BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x15, 0x65, 0xC0)),
                BorderThickness = new System.Windows.Thickness(1),
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
                Child = valueText
            });

            // Rounded corners, a white rim and a soft shadow, so it reads as a piece cut out of the
            // main window and laid on this one.
            return new System.Windows.Controls.Border
            {
                Background = ThemeManager.Brush("FormBg"),
                BorderBrush = System.Windows.Media.Brushes.White,
                BorderThickness = new System.Windows.Thickness(2),
                CornerRadius = new System.Windows.CornerRadius(8),
                Padding = new System.Windows.Thickness(12, 10, 14, 10),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = System.Windows.Media.Colors.Black,
                    Opacity = 0.35, BlurRadius = 8, ShadowDepth = 2, Direction = 270
                },
                Child = row
            };
        }

        // Shared client for downloading QRZ photos off the UI thread. Reused so we don't leak
        // sockets, and given a browser User-Agent because some image CDNs reject the default one.
        private static readonly HttpClient _imageHttpClient = CreateImageHttpClient();

        private static HttpClient CreateImageHttpClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
            return client;
        }

        // Downloads image bytes without blocking the caller's thread. Returns null on any failure.
        // Decoding the bytes into a BitmapImage (from a MemoryStream) is fast and safe to do on the
        // UI thread; it is the network download that must stay off it.
        public static async Task<byte[]> DownloadImageBytesAsync(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            // HOW LONG THE PHOTO TOOK, and what else was using the line when it was asked for and when it
            // came: the Google Drive upload is the suspect for slow photos (2026-12-13).
            string jobsAtStart = FreezeWatch.JobsNow();
            var took = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                // Task.Run, not just await: on .NET Framework the request's proxy is resolved on the
                // thread that STARTS it, so awaiting alone still leaves that part on the caller - which
                // for the operator photo is the UI thread, on the typing path.
                byte[] data = await Task.Run(() => _imageHttpClient.GetByteArrayAsync(url)).ConfigureAwait(false);
                Log.Warn("QRZ photo downloaded in " + took.ElapsedMilliseconds + " ms (" + data.Length / 1024 + " KB)"
                         + " | background jobs at the start: " + jobsAtStart + " | at the end: " + FreezeWatch.JobsNow());
                return data;
            }
            catch (Exception ex)
            {
                Log.Warn("QRZ photo not downloaded, gave up after " + took.ElapsedMilliseconds + " ms: " + ex.GetBaseException().Message
                         + " | background jobs at the start: " + jobsAtStart + " | at the end: " + FreezeWatch.JobsNow());
                return null;
            }
        }
        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("Kernel32.dll")]
        private static extern uint GetLastError();

        // Logs in to QRZ.com and returns the session key, or "" on failure.
        //
        // There is no synchronous version any more, deliberately. It blocked the calling thread on
        // GetResponse()/ReadToEnd(), whose default timeout is 100 seconds, and the last two callers were
        // the Test Connection buttons in Options - so a network that hangs rather than refuses froze the
        // Options window outright. Awaiting this leaves the UI thread free while the round trip is in
        // flight, and there is no blocking overload left for anyone to reach for by mistake.
        //
        // A REFUSED PASSWORD IS NOT SENT AGAIN (2027-01-01). With a wrong one every callsign typed was another login, and
        // another refusal. Now it waits for another name or password, or for askAgain: the Test Connection
        // buttons. Only a refusal counts - with no internet, or no answer, the next one tries as before.
        public static Task<string> LoginToQRZAsync(bool askAgain = false)
        {
            return LoginToQRZAsync(_qrzLoginClient, Properties.Settings.Default.qrz_username, Properties.Settings.Default.qrz_password, _qrzLoginClient.Timeout, askAgain);
        }

        private static volatile string _qrzRefused;     // the name and password QRZ refused last; in memory only

        private static readonly HttpClient _qrzLoginClient = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        internal static async Task<string> LoginToQRZAsync(HttpClient client, string user, string password, TimeSpan limit, bool askAgain = true)
        {
            if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(password))
            {
                return "";
            }
            string login = user + "\n" + password;
            if (!askAgain && _qrzRefused == login) return "";
            try
            {
                ServicePointManager.Expect100Continue = true;
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                // THE WHOLE PASSWORD (2027-01-01): a #, & or ; in it ended it there, and QRZ refused a good one.
                string url = "https://xmldata.qrz.com/xml/current/?username=" + Uri.EscapeDataString(user) + ";password=" + Uri.EscapeDataString(password);

                // Task.Run around the START. Awaiting already leaves the thread free while the round
                // trip is in flight, but the proxy is resolved BEFORE that, on whichever thread begins
                // the request - and the callers here are the Options window closing and the Test
                // Connection button, both on the window's thread.
                //
                // AND NEVER LONGER THAN THE LIMIT, whatever holds it up: the client's own clock does not
                // run while the proxy and the address are looked for.
                Task<string> ask = Task.Run(() => client.GetStringAsync(url));
                if (await Task.WhenAny(ask, Task.Delay(limit)).ConfigureAwait(false) != ask)
                {
                    _ = ask.ContinueWith(late => late.Exception, TaskContinuationOptions.OnlyOnFaulted);   // nobody waits for it any more
                    Log.Warn("QRZ login: no answer in " + limit.TotalSeconds.ToString("0") + " s.");
                    return "";
                }
                string responseFromServer = await ask.ConfigureAwait(false);

                XElement xml = XElement.Parse(responseFromServer);
                Func<string, string> said = name => (xml.Descendants().FirstOrDefault(x => x.Name.LocalName == name)?.Value ?? "").Trim();
                string key = said("Key"), error = said("Error");

                // ONLY A KEY IS A LOGIN (2027-01-01). Whatever QRZ said first was taken as the key, so any error but a wrong
                // password ("Connection refused") counted as logged in. Not logged in now, and tried again next time.
                if (key.Length == 0)
                {
                    if (error.IndexOf("incorrect", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        Log.Warn("QRZ login: no key. QRZ said: " + (error.Length == 0 ? "nothing" : error.Length > 120 ? error.Substring(0, 120) : error));
                        return "";
                    }
                    _qrzRefused = login;
                    Log.Warn("QRZ login: the user name or password was refused. Not tried again until it is changed or tested.");
                    return "";
                }
                if (_qrzRefused == login) _qrzRefused = null;
                return key;
            }
            catch (Exception)
            {
                return "";
            }
        }

        public static void SendHeartbeat(string machineName, string callsign, string op_callsign, string frequency, string mode, bool is_visible)
        {
            ServicePointManager.Expect100Continue = true;
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            if (string.IsNullOrEmpty(callsign) || string.IsNullOrEmpty(frequency) || string.IsNullOrEmpty(mode)) return;
            string IsVisible = is_visible ? "1" : "0";
            string url = "https://tools.iarc.org/Holyland/Server/heartbeat.php?callsign=" + callsign
                       + "&operator=" + op_callsign + "&frequency=" + frequency + "&mode=" + mode
                       + "&machine=" + machineName + "&is_visible=" + IsVisible;

            // STARTED AWAY FROM THE WINDOW'S THREAD, and it matters more here than anywhere else.
            //
            // A timer calls this EVERY MINUTE for as long as the program is open. On .NET Framework the
            // proxy for a request is worked out on whichever thread STARTS it, so with "automatically
            // detect proxy settings" switched on - the Windows default - the window was paying that
            // price once a minute, all day. Nobody waits for the answer: it is a heartbeat.
            Task.Run(() => SendHeartbeatAsync(HeartbeatHttpClient, url));
        }

        // A TIME LIMIT ON THE HEARTBEAT. It was a WebRequest started with GetResponseAsync, which has
        // no time limit at all. Windows allows two connections to one server, so when IARC accepted
        // the connection and never answered, two heartbeats held both for good and every later one
        // waited behind them: the operator stayed off the "On the air" page until HolyLogger was
        // restarted, even after IARC was back (2026-12-13). Given up after 20 seconds, the connection
        // is free again before the next minute's heartbeat.
        internal static readonly HttpClient HeartbeatHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        internal static async Task<bool> SendHeartbeatAsync(HttpClient client, string url)
        {
            try
            {
                using (var response = await client.GetAsync(url).ConfigureAwait(false))
                    return response.IsSuccessStatusCode;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                return false;
            }
        }

        // "Is there really internet out there", answered in three seconds or not at all.
        //
        // This used to be a WebClient with no timeout, which means the .NET default of ONE HUNDRED
        // SECONDS. With no network at all that is harmless - the name lookup fails at once - but a
        // network that swallows packets instead of refusing them (hotel wifi, a captive portal, a
        // firewalled club station) left whoever asked waiting a minute and a half. Nothing this answer
        // is used for is worth that wait, so the probe is bounded, and it is async: no caller has to
        // give up a thread, least of all the UI thread.
        private static readonly HttpClient _probeHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };

        public static async Task<bool> CheckForInternetConnectionAsync()
        {
            try
            {
                // generate_204 answers with an empty 204 - the cheapest honest "yes" on the web, and
                // no body to read. Headers are enough, so the response is not waited out in full.
                using (var response = await _probeHttpClient
                           .GetAsync("http://clients3.google.com/generate_204", HttpCompletionOption.ResponseHeadersRead)
                           .ConfigureAwait(false))
                {
                    return response.IsSuccessStatusCode;
                }
            }
            catch
            {
                return false;
            }
        }

        public static uint GetIdleTime()
        {
            LASTINPUTINFO lastInPut = new LASTINPUTINFO();
            lastInPut.cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(lastInPut);
            GetLastInputInfo(ref lastInPut);

            return (uint)Environment.TickCount - lastInPut.dwTime;
        }

        public static long GetLastInputTime()
        {
            LASTINPUTINFO lastInPut = new LASTINPUTINFO();
            lastInPut.cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(lastInPut);
            if (!GetLastInputInfo(ref lastInPut))
            {
                throw new Exception(GetLastError().ToString());
            }
            return lastInPut.dwTime;
        }

    }

    // ── EIGHT WORDS TO A LINE ─────────────────────────────────────────────────────────────────
    // Wrapping at a WIDTH is not the same thing as a readable line. 460 pixels of 16-point text is
    // ten or eleven words, and a tooltip written in ten-word lines is read like a paragraph in a book
    // - which is not how anybody reads a note that popped up under the pointer. Eight words is the
    // line he asked for, and eight words is what this makes, whatever the width happens to be.
    //
    // Line breaks the text already has are kept: a tooltip written as two short paragraphs stays two
    // short paragraphs, and only the lines longer than eight words are folded.
    public sealed class ToolTipEightWordsConverter : System.Windows.Data.IValueConverter
    {
        internal const int WordsPerLine = 8;

        public object Convert(object value, System.Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            string s = value as string;
            if (string.IsNullOrEmpty(s)) return value;

            var lines = new System.Collections.Generic.List<string>();
            foreach (string line in s.Replace("\r\n", "\n").Split('\n'))
            {
                string[] words = line.Split(new[] { ' ', '\t' }, System.StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 0) { lines.Add(string.Empty); continue; }   // a blank line between paragraphs
                for (int i = 0; i < words.Length; i += WordsPerLine)
                    lines.Add(string.Join(" ", words, i, System.Math.Min(WordsPerLine, words.Length - i)));
            }
            return string.Join(System.Environment.NewLine, lines);
        }

        public object ConvertBack(object value, System.Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            return value;   // tooltips are never typed into
        }
    }

    // ── TOOLTIPS THAT WRAP ────────────────────────────────────────────────────────────────────
    // A tooltip written as a plain string is drawn by WPF as ONE LINE, however long it is: a sentence
    // of twenty words ran clean across the screen. A MaxWidth on its own does not cure that - it only
    // CUTS the line off at that width, losing the end of it.
    //
    // The cure is a wrapping TextBlock, and it belongs in the app-wide ToolTip style so every tooltip
    // in the program gets it without anybody having to remember. But a tooltip's content is not always
    // a string: a few are built from TextBlocks and StackPanels, and handing THOSE to a "Text={Binding}"
    // template would print the name of the type. So the template is chosen by what the content is -
    // text gets the wrapping one, anything else is left exactly as it was.
    public sealed class ToolTipTextTemplateSelector : System.Windows.Controls.DataTemplateSelector
    {
        public System.Windows.DataTemplate TextTemplate { get; set; }

        public override System.Windows.DataTemplate SelectTemplate(object item, System.Windows.DependencyObject container)
        {
            return item is string ? TextTemplate : null;
        }
    }
}
