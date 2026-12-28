using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;


namespace HolyLogger.OptionsUserControls
{
    /// <summary>
    /// Interaction logic for GeneralSettingsControl.xaml
    /// </summary>
    public delegate void OmniRigEngine();
    public partial class GeneralSettingsControl : UserControl
    {
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetForegroundWindow(IntPtr hWnd);

        public event OmniRigEngine OmniRigEngine_Changed;

        public bool HasChanged { get; set; }

        public string _Rig1 = "Not Connected";
        public string Rig1
        {
            get { return _Rig1; }
            set
            {
                _Rig1 = value;
                Rig1_RB.Content = "1:  " + OmniRigName(_Rig1, false);
            }
        }
        public string _Rig2 = "Not Connected";
        public string Rig2
        {
            get { return _Rig2; }
            set
            {
                _Rig2 = value;
                Rig2_RB.Content = "2:  " + OmniRigName(_Rig2, true);
            }
        }

        // WHAT OMNIRIG IS ACTUALLY SET TO, beside the rig it applies to. The number is read out of
        // OmniRig's own file - it owns that file and we never write to it - and shown only when it is
        // worse than the 500 ms everything in this program is comfortable with. At 500 or better there
        // is nothing to say and the line stays out of the way.
        // Straight to OmniRig's own settings window - the only place the number can be changed, since
        // OmniRig owns that file and has it open. Coming back here re-reads it.
        private void OmniRigOpenBtn_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            try
            {
                var main = System.Windows.Application.Current != null
                         ? System.Windows.Application.Current.MainWindow as MainWindow
                         : null;

                if (main == null) return;

                if (Hamlib.InUse) { main.OpenHamlibSettings(); return; }
                main.OpenOmniRigSettings();
                ShowOmniRigPollInterval();   // he may have just changed it
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void ShowOmniRigPollInterval()
        {
            try
            {
                if (OmniRigPollNote == null) return;

                int pollMs = MainWindow.ReadOmniRigPollMsFromFile(Properties.Settings.Default.SelectedOmniRig2);

                // NOTHING TO READ. A fresh install with OmniRig never opened, or its file somewhere
                // else - saying "0 ms" would be worse than saying nothing.
                if (pollMs <= 0 || Hamlib.InUse) { OmniRigPollNote.Visibility = Visibility.Collapsed; return; }

                bool good = pollMs <= 500;

                // THE NUMBER IS SHOWN EITHER WAY, so he can see the program knows it and has looked.
                // Green and upright when there is nothing to do; red and italic when there is - and the
                // number itself in bold, because it is the one word in the sentence he is looking for.
                OmniRigPollNote.Inlines.Clear();
                OmniRigPollNote.Inlines.Add(
                    new System.Windows.Documents.Run("OmniRig asks the radio every "));
                OmniRigPollNote.Inlines.Add(new System.Windows.Documents.Run(pollMs + " ms")
                {
                    FontWeight = System.Windows.FontWeights.Bold
                });
                OmniRigPollNote.Inlines.Add(new System.Windows.Documents.Run(good
                    ? (pollMs > 100 ? ". You can go down to 100 ms." : ".")
                    : ". That is slow. Set \"Poll int., ms\" to 500 or less."));

                OmniRigPollNote.FontStyle = good
                    ? System.Windows.FontStyles.Normal
                    : System.Windows.FontStyles.Italic;

                OmniRigPollNote.Foreground = new System.Windows.Media.SolidColorBrush(
                    good ? System.Windows.Media.Color.FromRgb(0x1B, 0x5E, 0x20)
                         : System.Windows.Media.Color.FromRgb(0xC6, 0x28, 0x28));

                OmniRigPollNote.Visibility = Visibility.Visible;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        public GeneralSettingsControl()
        {
            InitializeComponent();
            CatFrame.Child = null;
            CatFrame.Child = CwMacroEditorWindow.SetFrame("CAT settings", CatInside);

            ShowCatWay();
            Loaded += (sender, args) => WatchConnection(true);
            Unloaded += (sender, args) => WatchConnection(false);

            // The cluster alert sounds (new-country / Unconfirmed spot) moved to the Cluster window's
            // gear; only the app-wide output device is configured here.
            // Output-device picker: "System default" (Windows default
            // device) + each real output device, so sounds can go to the speakers instead of a USB codec.
            InitSoundDevicePicker(CB_SoundDevice, Properties.Settings.Default.SoundOutputDevice);
            InitQsoSavedSound();
            InitCwViaPicker();

            // THE PORT LIST FOLLOWS THE USB PLUGS by itself while this page is open - see ListenForPorts.
            Loaded += (sender, args) => ListenForPorts(true);
            Unloaded += (sender, args) => ListenForPorts(false);
            InitCwDecodeDevicePicker();
            Loaded += (sender, args) => ListenForCwInputLevel(true);
            Unloaded += (sender, args) => ListenForCwInputLevel(false);
            _loadingCwPitch = true;
            TB_CwPitch.Text = Properties.Settings.Default.CwPitchHz.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _loadingCwPitch = false;
            InitCwStartWpm();
            CBX_MixHideUnconfirmed.IsChecked = Properties.Settings.Default.HybridHideUnconfirmed;
            CBX_CwSayConfirmedCall.IsChecked = Properties.Settings.Default.CwSayConfirmedCall;

            HasChanged = false;
        }

        bool _loadingCwPitch;

        // The CW decoder's gear lands here: the pitch box, with the CW Decoder frame in view.
        // THE GEAR SHOWS WHERE (his request, 2026-10-23): the CW and RTTY decoders' gears open this page,
        // and the box they mean is scrolled into view with its frame lit while Options is open, so he
        // does not have to hunt for it among the others. Only one box lit at a time. Each in its mode's
        // colour on the Radio Control Panel: CW the CW button's red, RTTY yellow (his choice, 2026-10-23).
        internal void ShowCwDecoderBox() { LightBox(CwDecoderBox, Color.FromRgb(0xD3, 0x2F, 0x2F)); }
        internal void ShowRttyBox() { LightBox(RttySendingBox, Color.FromRgb(0xFF, 0xD0, 0x00)); }

        // The grey Record QSO button lands here (his request, 2026-12-13): only the line to set is framed,
        // in red, with some room round it on the page.
        internal void ShowListenTo()
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    ClearLights();
                    ListenToFrame.BringIntoView(new Rect(0, -60, ListenToFrame.ActualWidth, ListenToFrame.ActualHeight + 160));
                    BlinkRed(ListenToFrame);
                }), System.Windows.Threading.DispatcherPriority.Input);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The red frame blinks for 2 seconds, to catch the eye, and then stays on (his request, 2026-12-13).
        // Used by the Audio Messages window too, so both blink alike. Only the brush changes: nothing moves.
        internal static void BlinkRed(Border frame)
        {
            var red = new SolidColorBrush(Color.FromRgb(0xD3, 0x2F, 0x2F));
            frame.BorderBrush = red;
            var blink = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromMilliseconds(500),
                RepeatBehavior = new System.Windows.Media.Animation.RepeatBehavior(4),
                FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop   // ends lit
            };
            blink.KeyFrames.Add(new System.Windows.Media.Animation.DiscreteDoubleKeyFrame(1, TimeSpan.Zero));
            blink.KeyFrames.Add(new System.Windows.Media.Animation.DiscreteDoubleKeyFrame(0, TimeSpan.FromMilliseconds(250)));
            red.BeginAnimation(Brush.OpacityProperty, blink);
        }

        void ClearLights()
        {
            foreach (var other in new[] { CwDecoderBox, RttySendingBox })
            {
                other.ClearValue(Control.BorderBrushProperty);
                other.ClearValue(Control.BorderThicknessProperty);
            }
            ListenToFrame.BorderBrush = Brushes.Transparent;
        }

        void LightBox(GroupBox box, Color colour)
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    ClearLights();
                    box.BringIntoView();
                    box.BorderBrush = new SolidColorBrush(colour);
                    box.BorderThickness = new Thickness(3);
                }), System.Windows.Threading.DispatcherPriority.Input);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        internal void FocusCwPitch()
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    TB_CwPitch.BringIntoView();
                    TB_CwPitch.Focus();
                    TB_CwPitch.SelectAll();
                }), System.Windows.Threading.DispatcherPriority.Input);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Saved at once; the next callsign QRZ.com confirms is said aloud (VoiceAlerts.SayCallsign).
        private void CBX_CwSayConfirmedCall_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Properties.Settings.Default.CwSayConfirmedCall = CBX_CwSayConfirmedCall.IsChecked == true;
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            CwDecodeWindow.RaisePitchChanged();   // an open decoder's loudspeaker key follows at once
        }

        // Says his own station callsign (My Station), so he hears what a confirmed callsign will sound like.
        private void BTN_TestSayCallsign_Click(object sender, RoutedEventArgs e)
        {
            try { VoiceAlerts.SayCallsignNow(Properties.Settings.Default.my_callsign); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Saved at once, and an open decoder window shows or hides the grey letters straight away.
        private void CBX_MixHideUnconfirmed_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Properties.Settings.Default.HybridHideUnconfirmed = CBX_MixHideUnconfirmed.IsChecked == true;
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            CwDecodeWindow.RaisePitchChanged();
        }

        // A good number is saved at once and the decoder's waterfall follows; anything else is shown red
        // and not saved, so the last good pitch stays.
        private void TB_CwPitch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_loadingCwPitch) return;
            int hz;
            bool good = int.TryParse(TB_CwPitch.Text.Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out hz) && hz >= CwDecodeWindow.LowestPitchHz && hz <= CwDecodeWindow.HighestPitchHz;
            TB_CwPitch.Foreground = good ? System.Windows.Media.Brushes.Black : System.Windows.Media.Brushes.Red;
            CwPitchNote.Foreground = good ? System.Windows.Media.Brushes.Gray : System.Windows.Media.Brushes.Red;
            if (!good) return;
            try
            {
                Properties.Settings.Default.CwPitchHz = hz;
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            CwDecodeWindow.RaisePitchChanged();
        }

        // ── START SPEED: 15 to 30 WPM, saved the moment it is picked ─────────────────────────────
        bool _loadingCwStartWpm;

        private void InitCwStartWpm()
        {
            _loadingCwStartWpm = true;
            CB_CwStartWpm.Items.Clear();
            for (int wpm = MainWindow.CwStartWpmLowest; wpm <= MainWindow.CwStartWpmHighest; wpm++)
                CB_CwStartWpm.Items.Add(wpm);
            CB_CwStartWpm.SelectedItem = MainWindow.CwStartWpm();
            _loadingCwStartWpm = false;
        }

        private void CB_CwStartWpm_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loadingCwStartWpm || !(CB_CwStartWpm.SelectedItem is int)) return;
            try
            {
                Properties.Settings.Default.CwStartWpm = (int)CB_CwStartWpm.SelectedItem;
                Properties.Settings.Default.Save();
                var main = Application.Current != null ? Application.Current.MainWindow as MainWindow : null;
                if (main != null) main.OnCwStartWpmChanged();

                // THE RADIO GETS THE NEW SPEED WHEN OPTIONS CLOSES (his bug report, 2026-12-17: changed
                // while running, the keyer stayed at the old speed). On close, not on every pick, so
                // scrolling the list does not send the radio a string of speeds.
                var win = Window.GetWindow(this);
                if (main != null && win != null && !_cwStartWpmCloseHooked)
                {
                    _cwStartWpmCloseHooked = true;
                    win.Closed += (s2, e2) =>
                    {
                        try { main.SendCwStartSpeedToRadioNow(); }
                        catch (Exception swallowed) { Log.Swallow(swallowed); }
                    };
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        bool _cwStartWpmCloseHooked;

        // ── CW VIA: CAT commands, or a COM port HolyLogger keys itself ────────────────────────────
        //
        // Saved the moment it changes, like the decoder's input device, and MainWindow is told at once
        // (OnCwViaChanged): it lets go of the old port, and a keyer window already open follows.
        bool _loadingCwVia;

        // Properties, not fields: the list's template binds to IsNew to paint a new port bold green.
        public sealed class PortChoice
        {
            public string Port { get; set; }
            public string Text { get; set; }
            public bool IsNew { get; set; }
            public override string ToString() { return Text; }
        }

        // WHICH PORT IS THE KEYING CABLE? Nobody knows COM numbers by heart, and the adapter's name in the
        // list rarely says "keyer". So the page watches: every port that appears while it is open is
        // painted bold green, and one that appears on its own is the cable just plugged in - it is
        // chosen for him and the line underneath says so.
        HashSet<string> _knownPorts;
        readonly HashSet<string> _newPorts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string _justAppeared;

        void InitCwViaPicker()
        {
            string choose = null;
            _loadingCwVia = true;
            try
            {
                string saved = (Properties.Settings.Default.CwKeyPort ?? string.Empty).Trim();
                string catPort = MainWindow.ReadOmniRigCatPortFromFile(Properties.Settings.Default.SelectedOmniRig2);

                var present = new List<string>();
                try { present.AddRange(System.IO.Ports.SerialPort.GetPortNames()); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                // What changed since the list was last read. Nothing is "new" on the first look - every
                // port was already there when the page opened.
                if (_knownPorts != null)
                {
                    var appeared = present.Where(p => !_knownPorts.Contains(p)).ToList();
                    foreach (string p in appeared) _newPorts.Add(p);
                    if (appeared.Count == 1) { _justAppeared = appeared[0]; choose = appeared[0]; }
                    else if (appeared.Count > 1) _justAppeared = null;
                }
                _newPorts.RemoveWhere(p => !present.Contains(p, StringComparer.OrdinalIgnoreCase));
                if (_justAppeared != null && !present.Contains(_justAppeared, StringComparer.OrdinalIgnoreCase)) _justAppeared = null;
                _knownPorts = new HashSet<string>(present, StringComparer.OrdinalIgnoreCase);

                // A port chosen earlier and not plugged in now is still offered, so the choice is not
                // silently lost - it just says it is not there.
                var names = new List<string>(present);
                if (saved.Length > 0 && !names.Contains(saved, StringComparer.OrdinalIgnoreCase)) names.Add(saved);

                var friendly = FriendlyPortNames();
                var items = names.Distinct(StringComparer.OrdinalIgnoreCase)
                                 .OrderBy(n => PortNumber(n))
                                 .Select(n =>
                                 {
                                     string what;
                                     friendly.TryGetValue(n, out what);
                                     string text = n + (string.IsNullOrEmpty(what) ? string.Empty : "  " + what);
                                     if (catPort != null && string.Equals(n, catPort, StringComparison.OrdinalIgnoreCase))
                                         text += "  (radio CAT)";
                                     else if (!present.Contains(n, StringComparer.OrdinalIgnoreCase))
                                         text += "  (not plugged in)";
                                     return new PortChoice { Port = n, Text = text, IsNew = _newPorts.Contains(n) };
                                 })
                                 .ToList();

                CB_CwKeyPort.ItemsSource = items;
                CB_CwKeyPort.SelectedItem = items.FirstOrDefault(i => string.Equals(i.Port, saved, StringComparison.OrdinalIgnoreCase));

                CB_CwKeyLine.SelectedIndex =
                    string.Equals(Properties.Settings.Default.CwKeyLine, "RTS", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

                bool byPort = string.Equals(Properties.Settings.Default.CwVia, "PORT", StringComparison.OrdinalIgnoreCase);
                RB_CwViaPort.IsChecked = byPort;
                RB_CwViaCat.IsChecked = !byPort;
            }
            finally { _loadingCwVia = false; }

            // The cable just plugged in is chosen - and saved, through the same path as a click - unless
            // it is the radio's own CAT port, which is never a keying cable.
            if (choose != null && CB_CwKeyPort.ItemsSource is List<PortChoice>)
            {
                var item = ((List<PortChoice>)CB_CwKeyPort.ItemsSource)
                           .FirstOrDefault(i => string.Equals(i.Port, choose, StringComparison.OrdinalIgnoreCase));
                string catPort = MainWindow.ReadOmniRigCatPortFromFile(Properties.Settings.Default.SelectedOmniRig2);
                if (item != null && !string.Equals(choose, catPort, StringComparison.OrdinalIgnoreCase))
                    CB_CwKeyPort.SelectedItem = item;      // raises CwVia_Changed, which saves it
            }

            ShowCwViaNote();
            InitRttyKeyPicker();
        }

        // -- LISTENING FOR USB PLUGS --------------------------------------------------------------
        //
        // Windows tells every open window when a device comes or goes (WM_DEVICECHANGE) - it is how
        // Device Manager refreshes itself. For a serial port it can even name the port, but not every
        // driver says so (virtual ports made by software may not), so the port-specific news is not
        // trusted alone: ANY device change makes the page read the port list again and compare it with
        // the last one. That is also why there is no Refresh button any more.
        //
        // A plug-in arrives as several messages, and the port may not be in the list at the first of
        // them, so the list is read once they have been quiet for a moment.
        const int WM_DEVICECHANGE = 0x0219;
        System.Windows.Interop.HwndSource _hookedTo;
        System.Windows.Threading.DispatcherTimer _portSettle;

        void ListenForPorts(bool on)
        {
            try
            {
                if (_hookedTo != null) { _hookedTo.RemoveHook(DeviceChangeHook); _hookedTo = null; }
                if (!on) { if (_portSettle != null) _portSettle.Stop(); return; }

                _hookedTo = PresentationSource.FromVisual(this) as System.Windows.Interop.HwndSource;
                if (_hookedTo != null) _hookedTo.AddHook(DeviceChangeHook);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        IntPtr DeviceChangeHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_DEVICECHANGE) return IntPtr.Zero;

            if (_portSettle == null)
            {
                _portSettle = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                _portSettle.Tick += (sender, args) => { _portSettle.Stop(); InitCwViaPicker(); };
            }
            _portSettle.Stop();
            _portSettle.Start();
            return IntPtr.Zero;
        }

        static int PortNumber(string name)
        {
            int n;
            return name != null && name.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                   && int.TryParse(name.Substring(3), out n) ? n : 9999;
        }

        // "COM7" -> "USB-SERIAL CH340": the names Device Manager shows, read from where Windows keeps
        // them. Every serial device leaves "Device Parameters\PortName" under its entry in Enum.
        internal static Dictionary<string, string> FriendlyPortNames()
        {
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var enumKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum"))
                {
                    if (enumKey == null) return found;
                    foreach (string bus in enumKey.GetSubKeyNames())
                    {
                        using (var busKey = enumKey.OpenSubKey(bus))
                        {
                            if (busKey == null) continue;
                            foreach (string device in busKey.GetSubKeyNames())
                            {
                                using (var deviceKey = busKey.OpenSubKey(device))
                                {
                                    if (deviceKey == null) continue;
                                    foreach (string instance in deviceKey.GetSubKeyNames())
                                    {
                                        using (var instanceKey = deviceKey.OpenSubKey(instance))
                                        using (var parameters = instanceKey == null ? null : instanceKey.OpenSubKey("Device Parameters"))
                                        {
                                            string port = parameters == null ? null : parameters.GetValue("PortName") as string;
                                            if (string.IsNullOrEmpty(port) || !port.StartsWith("COM", StringComparison.OrdinalIgnoreCase)) continue;

                                            string name = instanceKey.GetValue("FriendlyName") as string;
                                            if (string.IsNullOrEmpty(name)) continue;

                                            // "USB-SERIAL CH340 (COM7)" - the port is already in front of it.
                                            int at = name.LastIndexOf(" (COM", StringComparison.OrdinalIgnoreCase);
                                            if (at > 0) name = name.Substring(0, at);
                                            found[port] = name;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return found;
        }

        private void CwVia_Changed(object sender, RoutedEventArgs e)
        {
            if (_loadingCwVia || RB_CwViaPort == null || CB_CwKeyPort == null || CB_CwKeyLine == null) return;

            try
            {
                var choice = CB_CwKeyPort.SelectedItem as PortChoice;
                bool byPort = RB_CwViaPort.IsChecked == true;

                Properties.Settings.Default.CwVia = byPort ? "PORT" : "CAT";
                Properties.Settings.Default.CwKeyPort = choice == null ? string.Empty : choice.Port;
                Properties.Settings.Default.CwKeyLine = CB_CwKeyLine.SelectedIndex == 1 ? "RTS" : "DTR";
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            ShowCwViaNote();

            try
            {
                var main = Application.Current != null ? Application.Current.MainWindow as MainWindow : null;
                if (main != null) main.OnCwViaChanged();

                // FROM A COM PORT TO CAT: there every sign could be sent, here not on every radio (his request,
                // 2026-12-12). After the click, so the page shows the new choice behind the message.
                if (main != null && sender == RB_CwViaCat && RB_CwViaCat.IsChecked == true)
                    Dispatcher.BeginInvoke(new Action(() => main.TellOfMacrosThisRigCannotSend(
                        Properties.Settings.Default.SelectedOmniRig2 ? Rig2 : Rig1, Window.GetWindow(this))));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ── RTTY KEYING: the port and line the radio's FSK input is on ──────────────────────────────
        //
        // The same port list as CW via (names from Device Manager, the radio's CAT port marked), filled
        // whenever that one is - on opening and on every USB plug. Saved the moment it changes, and
        // MainWindow lets go of the old port (OnRttyViaChanged).
        bool _loadingRttyVia;

        void InitRttyKeyPicker()
        {
            if (CB_RttyKeyPort == null) return;
            _loadingRttyVia = true;
            try
            {
                string saved = (Properties.Settings.Default.RttyKeyPort ?? string.Empty).Trim();
                string catPort = MainWindow.ReadOmniRigCatPortFromFile(Properties.Settings.Default.SelectedOmniRig2);
                var present = new List<string>();
                try { present.AddRange(System.IO.Ports.SerialPort.GetPortNames()); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                var names = new List<string>(present);
                if (saved.Length > 0 && !names.Contains(saved, StringComparer.OrdinalIgnoreCase)) names.Add(saved);
                var friendly = FriendlyPortNames();
                var items = names.Distinct(StringComparer.OrdinalIgnoreCase)
                                 .OrderBy(n => PortNumber(n))
                                 .Select(n =>
                                 {
                                     string what;
                                     friendly.TryGetValue(n, out what);
                                     string text = n + (string.IsNullOrEmpty(what) ? string.Empty : "  " + what);
                                     if (catPort != null && string.Equals(n, catPort, StringComparison.OrdinalIgnoreCase)) text += "  (radio CAT)";
                                     else if (!present.Contains(n, StringComparer.OrdinalIgnoreCase)) text += "  (not plugged in)";
                                     return new PortChoice { Port = n, Text = text };
                                 })
                                 .ToList();
                CB_RttyKeyPort.ItemsSource = items;
                CB_RttyKeyPort.SelectedItem = items.FirstOrDefault(i => string.Equals(i.Port, saved, StringComparison.OrdinalIgnoreCase));
                CB_RttyKeyLine.SelectedIndex =
                    string.Equals(Properties.Settings.Default.RttyKeyLine, "DTR", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                CBX_RttySwapFsk.IsChecked = Properties.Settings.Default.RttySwapFsk;

                // The sound cards, as Windows names them - no "system default" here: that is usually the
                // speakers, which is never where RTTY tones should go.
                var cards = WaveOutPlayer.GetOutputDeviceNames();
                string savedCard = (Properties.Settings.Default.RttyAfskDevice ?? string.Empty).Trim();
                if (savedCard.Length > 0 && !cards.Contains(savedCard)) cards.Add(savedCard);
                CB_RttyAfskDevice.ItemsSource = cards;
                CB_RttyAfskDevice.SelectedItem = savedCard.Length > 0 ? savedCard : null;

                bool afsk = string.Equals(Properties.Settings.Default.RttyVia, "AFSK", StringComparison.OrdinalIgnoreCase);
                RB_RttyAfsk.IsChecked = afsk;
                RB_RttyFsk.IsChecked = !afsk;
            }
            finally { _loadingRttyVia = false; }
            ShowRttyViaNote();
        }

        private void RttyVia_Changed(object sender, RoutedEventArgs e)
        {
            if (_loadingRttyVia || CB_RttyKeyPort == null || CB_RttyKeyLine == null || CBX_RttySwapFsk == null
                || RB_RttyAfsk == null || CB_RttyAfskDevice == null) return;
            try
            {
                var choice = CB_RttyKeyPort.SelectedItem as PortChoice;
                Properties.Settings.Default.RttyKeyPort = choice == null ? string.Empty : choice.Port;
                Properties.Settings.Default.RttyKeyLine = CB_RttyKeyLine.SelectedIndex == 0 ? "DTR" : "RTS";
                Properties.Settings.Default.RttySwapFsk = CBX_RttySwapFsk.IsChecked == true;
                Properties.Settings.Default.RttyVia = RB_RttyAfsk.IsChecked == true ? "AFSK" : "FSK";
                Properties.Settings.Default.RttyAfskDevice = CB_RttyAfskDevice.SelectedItem as string ?? string.Empty;
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            ShowRttyViaNote();
            try
            {
                var main = Application.Current != null ? Application.Current.MainWindow as MainWindow : null;
                if (main != null) main.OnRttyViaChanged();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Only a problem is shown, in red; when all is well the line takes no room - what each choice
        // means is in its tooltip.
        void ShowRttyViaNote()
        {
            if (RttyViaNote == null || CB_RttyKeyPort == null || RB_RttyAfsk == null) return;
            var choice = CB_RttyKeyPort.SelectedItem as PortChoice;
            string catPort = MainWindow.ReadOmniRigCatPortFromFile(Properties.Settings.Default.SelectedOmniRig2);
            string problem = null;
            if (RB_RttyAfsk.IsChecked == true)
            {
                if (CB_RttyAfskDevice.SelectedItem == null) problem = "Choose the sound card that goes to the radio.";
            }
            else if (choice == null)
                problem = "Choose the port your radio takes RTTY keying from.";
            else if (catPort != null && string.Equals(choice.Port, catPort, StringComparison.OrdinalIgnoreCase))
                problem = "That is the radio's CAT port. Choose the other one.";
            RttyViaNote.Text = problem ?? string.Empty;
            RttyViaNote.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC6, 0x28, 0x28));
            RttyViaNote.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
        }

        // The Test button: VVV the chosen way, and the answer in the note line - see MainWindow.TestCwVia.
        // The next change to the choice puts the ordinary note back (ShowCwViaNote).
        private void BTN_TestCwVia_Click(object sender, RoutedEventArgs e)
        {
            var main = Application.Current != null ? Application.Current.MainWindow as MainWindow : null;
            if (main == null || CwViaNote == null) return;

            try
            {
                main.TestCwVia((text, bad) =>
                {
                    CwViaNote.Text = text;
                    CwViaNote.FontWeight = bad ? FontWeights.Bold : FontWeights.Normal;
                    CwViaNote.Foreground = bad
                        ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC6, 0x28, 0x28))
                        : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1B, 0x7F, 0x2E));
                });
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // One short line under the choice: what it means, or what is wrong with it.
        void ShowCwViaNote()
        {
            if (CwViaNote == null || RB_CwViaPort == null || CB_CwKeyPort == null) return;

            bool byPort = RB_CwViaPort.IsChecked == true;
            var choice = CB_CwKeyPort.SelectedItem as PortChoice;
            string catPort = MainWindow.ReadOmniRigCatPortFromFile(Properties.Settings.Default.SelectedOmniRig2);
            bool bad = false;
            string text;

            bool fresh = choice != null && _justAppeared != null
                         && string.Equals(choice.Port, _justAppeared, StringComparison.OrdinalIgnoreCase);

            if (!byPort)
                text = "The radio keys the CW itself, at the speed set on the radio.";
            else if (choice == null)
            { text = "Plug in your keying cable - or unplug it and plug it back in - and its port will be chosen."; bad = true; }
            else if (catPort != null && string.Equals(choice.Port, catPort, StringComparison.OrdinalIgnoreCase))
            { text = choice.Port + " is the radio's CAT port. Choose the keying cable's port."; bad = true; }
            else if (fresh)
                text = choice.Port + " just appeared - this is probably your keying cable. BK-IN must be on at the radio.";
            else
                // One row (his request, 2026-12-16). Was "..., at the speed set in the CW Keyer." - the
                // speed now has its own Start speed row just above.
                text = "HolyLogger keys the radio on " + choice.Port + ". BK-IN must be on at the radio.";

            CwViaNote.Text = text;
            CwViaNote.FontWeight = fresh ? FontWeights.Bold : FontWeights.Normal;
            CwViaNote.Foreground = bad
                ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC6, 0x28, 0x28))
                : fresh ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1B, 0x7F, 0x2E))
                        : System.Windows.Media.Brushes.Gray;
        }

        // Sentinel dropdown entry for "use the Windows default device"; stored as an empty setting.
        const string SystemDefaultDevice = "System default";

        static void InitSoundDevicePicker(System.Windows.Controls.ComboBox combo, string savedDev)
        {
            var devices = new List<string> { SystemDefaultDevice };
            try { devices.AddRange(WaveOutPlayer.GetOutputDeviceNames()); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            combo.ItemsSource = devices;
            combo.SelectedItem =
                (!string.IsNullOrWhiteSpace(savedDev) && devices.Contains(savedDev, StringComparer.OrdinalIgnoreCase))
                    ? devices.First(d => string.Equals(d, savedDev, StringComparison.OrdinalIgnoreCase))
                    : SystemDefaultDevice;
        }

        // ── the RECORDING device the CW decoder listens to ────────────────
        //
        // Deliberately beside the output-device picker rather than in the decode window: it is set
        // once when the station is wired up, and the decode window has to know the answer BEFORE it
        // opens, because it opens by itself whenever the radio goes to CW.
        bool _loadingCwDecodeDevice;

        void InitCwDecodeDevicePicker()
        {
            _loadingCwDecodeDevice = true;
            try
            {
                var devices = new List<string> { SystemDefaultDevice };
                try { devices.AddRange(WaveInRecorder.GetInputDeviceNames()); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                string saved = Properties.Settings.Default.CwDecodeInputDevice;
                CB_CwDecodeDevice.ItemsSource = devices;
                // Also under the new number Windows may have given the card (WaveInRecorder.FindDevice).
                CB_CwDecodeDevice.SelectedItem = WaveInRecorder.FindDevice(devices, saved) ?? SystemDefaultDevice;
            }
            finally { _loadingCwDecodeDevice = false; }
        }

        private void BTN_RefreshCwDecodeDevices_Click(object sender, RoutedEventArgs e)
        {
            InitCwDecodeDevicePicker();
        }

        private void CB_CwDecodeDevice_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loadingCwDecodeDevice) return;

            try
            {
                Properties.Settings.Default.CwDecodeInputDevice = DeviceSettingFrom(CB_CwDecodeDevice);
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            // A decode window already open and listening moves to the new device at once, rather
            // than going on listening to the old one until it is closed and opened again.
            CwDecodeWindow.RaiseInputDeviceChanged();
            if (IsLoaded) ListenForCwInputLevel(true);
        }

        // ── THE CHOSEN DEVICE'S LEVEL, LIVE (his request, 2026-11-15) ────────────────
        //
        // A friend's IC-7300 gave the decoder nothing: Windows had that device's recording level far down. The
        // decode window's lamp was grey, and neither of them noticed it. So while this page is open the chosen
        // device is listened to here, and the bar and the words say whether the radio's sound arrives strongly
        // enough, with the button to Windows' own level right under them.
        //
        // THE LIMITS, from his IC-7610 receiving: its sound peaks at about 0.1 of the most a sample can hold.
        // Under 0.01 is the decode window's grey ("no sound"); under 0.02 - a fifth of his - is too weak; over
        // 0.92 is the window's red. Judged on the loudest moment of the last 2 s, so a quiet gap between two
        // signals does not make it flicker. The bar is in dB, 60 dB across, so his 0.1 fills two thirds of it.
        const double LevelNoSound = 0.01, LevelTooWeak = 0.02, LevelTooLoud = 0.92;
        WaveInRecorder _levelRecorder;
        System.Windows.Threading.DispatcherTimer _levelTimer;
        double _levelShown, _levelHeld;
        DateTime _levelHeldAt;

        void ListenForCwInputLevel(bool on)
        {
            try
            {
                if (_levelTimer != null) _levelTimer.Stop();
                if (_levelRecorder != null) { _levelRecorder.Stop(); _levelRecorder = null; }
                CwInputLevelBar.Width = 0;
                CwInputLevelWords.Text = string.Empty;
                if (!on) return;

                var recorder = new WaveInRecorder();
                string error;
                if (!recorder.Start(Properties.Settings.Default.CwDecodeInputDevice, out error))
                {
                    CwInputLevelWords.Text = string.IsNullOrEmpty(error) ? "This device cannot be opened." : error;
                    CwInputLevelWords.Foreground = Brushes.Firebrick;
                    return;
                }
                _levelRecorder = recorder;
                _levelShown = 0;
                _levelHeld = 0;
                _levelHeldAt = DateTime.UtcNow;
                if (_levelTimer == null)
                {
                    _levelTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                    _levelTimer.Tick += (sender, args) => ShowCwInputLevel();
                }
                _levelTimer.Start();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        static readonly Brush LevelGood = Freeze(new SolidColorBrush(Color.FromRgb(0x2E, 0x9E, 0x44)));
        static readonly Brush LevelWeak = Freeze(new SolidColorBrush(Color.FromRgb(0xE0, 0x8A, 0x00)));
        static Brush Freeze(Brush b) { b.Freeze(); return b; }

        void ShowCwInputLevel()
        {
            var recorder = _levelRecorder;
            if (recorder == null) return;

            double peak = recorder.Level;
            _levelShown = peak > _levelShown ? peak : _levelShown * 0.82;
            DateTime now = DateTime.UtcNow;
            if (peak >= _levelHeld || (now - _levelHeldAt).TotalSeconds > 2) { _levelHeld = peak; _levelHeldAt = now; }

            double db = 20 * Math.Log10(Math.Max(_levelShown, 1e-6));
            CwInputLevelBar.Width = Math.Max(0, Math.Min(1, (db + 60) / 60)) * 178;

            string words; Brush ink;
            if (_levelHeld < LevelNoSound) { words = "No sound from this device"; ink = Brushes.Firebrick; }
            else if (_levelHeld < LevelTooWeak) { words = "Too weak - raise the recording level"; ink = LevelWeak; }
            else if (_levelHeld > LevelTooLoud) { words = "Too loud - lower the recording level"; ink = Brushes.Firebrick; }
            else { words = "Good"; ink = LevelGood; }
            CwInputLevelWords.Text = words;
            CwInputLevelWords.Foreground = ink;
            CwInputLevelBar.Fill = ink;
        }

        private void BTN_SetRadioForCwDecoding_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var main = Application.Current != null ? Application.Current.MainWindow as MainWindow : null;
                if (main != null) new RadioPcSoundWindow(Window.GetWindow(this), main).ShowDialog();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Windows' own Sound window, on its Recording tab - the same on Windows 10 and 11.
        private void BTN_WindowsRecordingLevel_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start("control.exe", "mmsys.cpl,,1"); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The saved device string for a picker: empty for "System default", else the device name.
        static string DeviceSettingFrom(System.Windows.Controls.ComboBox combo)
        {
            string d = combo.SelectedItem as string;
            return string.Equals(d, SystemDefaultDevice, StringComparison.Ordinal) ? string.Empty : (d ?? string.Empty);
        }

        [DllImport("user32.dll")] private static extern bool SetCursorPos(int X, int Y);

        // Land the operator directly on the audio-output-device picker: scroll it into view, give it
        // keyboard focus, and park the MOUSE POINTER on it so it doesn't have to be hunted for. Used by
        // the Cluster Settings window's "Sounds" link.
        //
        // Deferred to Loaded priority (and retried) because the General page may only just have been
        // switched in: before layout the control has no size and PointToScreen would be meaningless.
        public void FocusSoundDevicePicker(int attempt = 0)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (CB_SoundDevice == null) return;

                    // Not laid out / not on screen yet -> try again shortly (bounded, so we never spin).
                    if (!CB_SoundDevice.IsVisible || CB_SoundDevice.ActualWidth <= 0 || CB_SoundDevice.ActualHeight <= 0)
                    {
                        if (attempt < 10) FocusSoundDevicePicker(attempt + 1);
                        return;
                    }

                    CB_SoundDevice.BringIntoView();
                    CB_SoundDevice.Focus();
                    Keyboard.Focus(CB_SoundDevice);

                    // PointToScreen gives physical screen pixels, which is what SetCursorPos wants.
                    Point centre = CB_SoundDevice.PointToScreen(
                        new Point(CB_SoundDevice.ActualWidth / 2.0, CB_SoundDevice.ActualHeight / 2.0));
                    SetCursorPos((int)centre.X, (int)centre.Y);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // Land the operator directly on the "Validate for HAM frequency" checkbox: scroll it into view,
        // give it keyboard focus, and park the MOUSE POINTER on it so it doesn't have to be hunted for.
        // Used by the "here" link in the non-HAM-frequency warning. Same deferred/retry dance as
        // FocusSoundDevicePicker, for the same reason (the General page may only just have been shown).
        public void FocusHamFrequencyValidation(int attempt = 0)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (CBX_ValidateHamFrequency == null) return;

                    if (!CBX_ValidateHamFrequency.IsVisible || CBX_ValidateHamFrequency.ActualWidth <= 0 || CBX_ValidateHamFrequency.ActualHeight <= 0)
                    {
                        if (attempt < 10) FocusHamFrequencyValidation(attempt + 1);
                        return;
                    }

                    CBX_ValidateHamFrequency.BringIntoView();
                    CBX_ValidateHamFrequency.Focus();
                    Keyboard.Focus(CBX_ValidateHamFrequency);

                    Point centre = CBX_ValidateHamFrequency.PointToScreen(
                        new Point(CBX_ValidateHamFrequency.ActualWidth / 2.0, CBX_ValidateHamFrequency.ActualHeight / 2.0));
                    SetCursorPos((int)centre.X, (int)centre.Y);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void CB_SoundDevice_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            Properties.Settings.Default.SoundOutputDevice = DeviceSettingFrom(CB_SoundDevice);
            HasChanged = true;
        }


        private void CBX_EnableOmniRigCAT_Changed(object sender, RoutedEventArgs e)
        {
            CatWayChanged();
        }

        void CatWayChanged()
        {
            HasChanged = true;
            if (OmniRigEngine_Changed != null)
            {
                this.Dispatcher.Invoke(() =>
                {
                    OmniRigEngine_Changed.Invoke();
                });
            }
        }

        // Speaker button next to the "Beep when typing…" option: plays the beep on the selected device
        // so the user can confirm it. e.Handled stops the click from also toggling the checkbox.
        private void BTN_TestBeep_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            MainWindow.PlayClusterAlertSound("Beep", DeviceSettingFrom(CB_SoundDevice));
        }

        // ── THE SOUND OF A SAVED QSO (his request, 2026-12-28) ───────────────────────────────
        // HasChanged is left alone here: it makes the closing window choose the radio again, for nothing.
        bool _loadingQsoSavedSound = true;   // the slider's first value is not a change of his

        void InitQsoSavedSound()
        {
            _loadingQsoSavedSound = true;
            SL_QsoSavedSound.Value = Properties.Settings.Default.QsoSavedSoundVolume;
            _loadingQsoSavedSound = false;
            QsoSavedSoundPercent.Text = (int)SL_QsoSavedSound.Value + "%";
            ShowQsoSavedSoundName();
        }

        void ShowQsoSavedSoundName()
        {
            string path = (Properties.Settings.Default.QsoSavedSoundFile ?? string.Empty).Trim();
            bool missing = path.Length > 0 && !System.IO.File.Exists(path);
            QsoSavedSoundName.Text = path.Length == 0 ? "Windows chime"
                : missing ? "File not found - the chime plays" : System.IO.Path.GetFileName(path);
            QsoSavedSoundName.ToolTip = path.Length == 0 ? null : path;
            if (missing) QsoSavedSoundName.Foreground = Brushes.Firebrick;
            else QsoSavedSoundName.ClearValue(TextBlock.ForegroundProperty);
        }

        private void SL_QsoSavedSound_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_loadingQsoSavedSound) return;
            Properties.Settings.Default.QsoSavedSoundVolume = (int)Math.Round(SL_QsoSavedSound.Value);
            QsoSavedSoundPercent.Text = Properties.Settings.Default.QsoSavedSoundVolume + "%";
        }

        private void BTN_QsoSavedSoundBrowse_Click(object sender, RoutedEventArgs e)
            => BrowseQsoSavedSound(NewQsoSavedSoundBrowser());

        // In two halves for the Setup Wizard, which lights the window's parts while it is open.
        internal SoundBrowserWindow NewQsoSavedSoundBrowser()
        {
            string now = (Properties.Settings.Default.QsoSavedSoundFile ?? string.Empty).Trim();
            int volume = Properties.Settings.Default.QsoSavedSoundVolume;
            return new SoundBrowserWindow(new SoundBrowserWindow.Ask
            {
                Title = "Sound for a saved QSO",
                Current = now.Length > 0 ? now : QsoSavedSound.ChimePath,
                Device = Properties.Settings.Default.SoundOutputDevice,
                Level = QsoSavedSound.Level(volume > 0 ? volume : 30),   // at volume 0 he would hear none of them
                Prepare = QsoSavedSound.Loud                             // as loud as it will be when a QSO is saved
            }) { Owner = Window.GetWindow(this) };
        }

        internal void BrowseQsoSavedSound(SoundBrowserWindow browser)
        {
            if (browser.ShowDialog() != true) return;
            string file = browser.Chosen;
            // The chime is "no file": it then stays the chime also if Windows is on another disk one day.
            Properties.Settings.Default.QsoSavedSoundFile =
                string.Equals(file, QsoSavedSound.ChimePath, StringComparison.OrdinalIgnoreCase) ? string.Empty : file;
            ShowQsoSavedSoundName();
        }

        private void BTN_QsoSavedSoundChime_Click(object sender, RoutedEventArgs e)
        {
            Properties.Settings.Default.QsoSavedSoundFile = string.Empty;
            ShowQsoSavedSoundName();
            QsoSavedSound.Play();
        }

        private void BTN_QsoSavedSoundTest_Click(object sender, RoutedEventArgs e)
        {
            ShowQsoSavedSoundName();   // the file may have gone since the page was opened
            QsoSavedSound.Play();
        }

        // ── WHAT WAS TYPED BUT NOT TABBED AWAY FROM ─────────────────────────────────────────────
        //
        // A box on this page writes its value into the setting when it LOSES FOCUS - that is what a
        // WPF text binding does unless it is told otherwise. Close the window with the X while the
        // caret is still in the box and the value goes nowhere: it was on the screen, it was never in
        // the settings, and next time the old one is back.
        //
        // An operator reported exactly that about the UDP port, and he was right. Two other pages had
        // already been given this - the eQSL accounts and the Radio Control Panel's frequencies - and
        // this one, which holds three port numbers, had been missed.
        //
        // Every box on the page rather than the three by name: a box added later would otherwise have
        // the same fault and nobody would think to come back here.
        public void SaveAll()
        {
            try
            {
                foreach (TextBox box in FindTextBoxes(this))
                {
                    BindingExpression bound = box.GetBindingExpression(TextBox.TextProperty);
                    if (bound != null && bound.IsDirty) { bound.UpdateSource(); HasChanged = true; }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static IEnumerable<TextBox> FindTextBoxes(DependencyObject root)
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                if (child is TextBox box) yield return box;
                foreach (TextBox deeper in FindTextBoxes(child)) yield return deeper;
            }
        }

        private void HasChanged_Click(object sender, RoutedEventArgs e)
        {
            HasChanged = true;

            // A rig chosen: the macros it cannot send are named at once - see MacroSignCheck.
            if (sender != Rig1_RB && sender != Rig2_RB) return;
            var main = Application.Current != null ? Application.Current.MainWindow as MainWindow : null;
            if (main != null) main.TellOfMacrosThisRigCannotSend(sender == Rig2_RB ? Rig2 : Rig1, Window.GetWindow(this));
        }

        // The UDP Ports table. Its own Save button writes the list; the sockets are opened or closed to
        // match when the Options window closes (MainWindow calls ApplyUdpListeners then), so nothing has
        // to be flagged as changed here.
        private void BTN_UdpPorts_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                new UdpPortsWindow(Window.GetWindow(this)).ShowDialog();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The ADIF Monitor list. Like the UDP Ports table, it is re-read when the Options window closes.
        private void BTN_AdifMonitor_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                new AdifMonitorWindow(Window.GetWindow(this)).ShowDialog();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static bool IsValidPort(string text)
        {
            int x;
            return int.TryParse(text, out x);
        }

        private void PreviewTextInputHandler(Object sender, TextCompositionEventArgs e)
        {
            e.Handled = !IsValidPort(e.Text);
        }

        // Use the DataObject.Pasting Handler  
        private void PastingHandler(object sender, DataObjectPastingEventArgs e)
        {
            if (e.DataObject.GetDataPresent(typeof(string)))
            {
                string text = (string)e.DataObject.GetData(typeof(string));
                if (!IsValidPort(text)) e.CancelCommand();
            }
            else e.CancelCommand();
        }
    }
    
}
