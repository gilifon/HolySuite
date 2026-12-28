using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace HolyLogger
{
    // One home for the cluster's display/behaviour settings, opened from the gear in the Cluster
    // window's title bar. Previously these were scattered: two of them lived in a gear popup, the
    // hover-popup and map toggles in Options > User Interface, and the sound alerts in Options >
    // General. Settings that decide whether the cluster RUNS at all (Active / Visible) stay in
    // Options, as does the app-wide audio output device.
    public partial class ClusterSettingsWindow : Window
    {
        private readonly MainWindow _main;
        private bool _loading;

        // The named system sounds offered first, before the Windows\Media *.wav files. These are exactly
        // the names MainWindow.PlayClusterAlertSound maps -- anything else falls through to Chime.
        private static readonly string[] BuiltInSounds = { "Chime", "Beep", "Exclamation", "Question", "Critical" };

        public ClusterSettingsWindow(MainWindow main)
        {
            InitializeComponent();
            _main = main;
            Owner = main;

            RestoreBounds_();

            _loading = true;
            try
            {
                var s = Properties.Settings.Default;
                CBX_ShowLotw.IsChecked   = s.ClusterShowLotw;
                CBX_LotwOnly.IsChecked   = s.ClusterLotwOnly;
                CBX_PlotMap.IsChecked    = s.ClusterMapEnabled;
                CBX_AutoFillDxCall.IsChecked = s.ClusterAutoFillDxCall;
                CBX_QrzCard.IsChecked = s.ClusterQrzCardOn;

                var sources = _main != null
                    ? _main.GetEnabledClusterSpotSources()
                    : new HashSet<string>(new[] { "telnet", "pota", "sota", "wwff" }, StringComparer.OrdinalIgnoreCase);
                CBX_SourceTelnet.IsChecked = sources.Contains("telnet");
                CBX_SourcePota.IsChecked   = sources.Contains("pota");
                CBX_SourceSota.IsChecked   = sources.Contains("sota");
                CBX_SourceWwff.IsChecked   = sources.Contains("wwff");

                ShowSounds();
                CBX_NewCountrySound.IsChecked = s.ClusterNewCountrySoundOn;
                CBX_AlertCallSound.IsChecked = s.ClusterAlertCallSoundOn;
                CBX_UnconfirmedSound.IsChecked = s.ClusterUnconfirmedSoundOn;

                // The voice picker only earns its space when it can still decide something: it is
                // gone once every phrase has a real recording, and on a PC with fewer than two
                // voices to choose between.
                var voices = VoiceAlerts.InstalledVoiceNames();
                if (VoiceAlerts.AllPhrasesAreRecorded())
                {
                    PNL_Voice.Visibility = Visibility.Collapsed;
                    TXT_RecordedVoice.Visibility = Visibility.Visible;
                }
                else if (voices.Count > 1)
                {
                    CB_Voice.ItemsSource = voices;
                    CB_Voice.SelectedItem = VoiceAlerts.SelectedVoice();
                }
                else PNL_Voice.Visibility = Visibility.Collapsed;
            }
            finally { _loading = false; }

            // Making the spoken WAVs takes about a second each, so it happens now, quietly, while
            // the operator reads the window -- the Test button then plays instantly.
            VoiceAlerts.PrepareInBackground();

            Closing += (a, b) => SaveBounds_();
        }

        private void ShowSounds()
        {
            var s = Properties.Settings.Default;
            TXT_NewCountrySound.Text = SoundName(s.ClusterNewCountrySound);
            TXT_AlertCallSound.Text = SoundName(s.ClusterAlertCallSound);
            TXT_UnconfirmedSound.Text = SoundName(s.ClusterUnconfirmedSound);
        }

        // A name it does not know, or a file that has gone, plays the chime - and says so here.
        private static string SoundName(string saved)
        {
            string n = (saved ?? string.Empty).Trim();
            if (SoundNames.Contains(n, StringComparer.OrdinalIgnoreCase)) return n;
            try { if (File.Exists(MainWindow.AlertSoundFile(n))) return Path.GetFileName(n); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return "Chime";
        }

        // The spoken alerts come first: a beep tells the operator only THAT something
        // happened, these tell him which of the three it was without looking at the screen.
        private static readonly string[] SoundNames = VoiceAlerts.Names.Concat(BuiltInSounds).ToArray();

        // The sound browser. Returns null when he cancelled.
        private string PickSound(string title, string saved)
        {
            string name = SoundName(saved);
            return SoundBrowserWindow.Pick(this, new SoundBrowserWindow.Ask
            {
                Title = title,
                Current = name == "Chime" ? name : saved,
                Folder = SoundBrowserWindow.WindowsFolder,
                Device = Properties.Settings.Default.SoundOutputDevice,
                Names = SoundNames,
                FileOfName = n => VoiceAlerts.IsVoiceName(n) ? VoiceAlerts.WavPathFor(n) : null,
                PlayName = MainWindow.PlayClusterAlertSound
            });
        }

        // The four Spot Source boxes share one handler. Every combination is legal EXCEPT none at
        // all - an empty table teaches the operator nothing about why it is empty - so unticking the
        // last remaining source is undone on the spot and the box stays ticked.
        private void SpotSource_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || _main == null) return;

            var box = sender as CheckBox;
            if (box != null && box.IsChecked != true && CheckedSpotSources().Count == 0)
            {
                _loading = true;                 // re-ticking must not re-enter this handler
                try { box.IsChecked = true; }
                finally { _loading = false; }
                return;
            }

            _main.SetEnabledClusterSpotSources(CheckedSpotSources());
        }

        private List<string> CheckedSpotSources()
        {
            var list = new List<string>();
            if (CBX_SourceTelnet.IsChecked == true) list.Add("telnet");
            if (CBX_SourcePota.IsChecked == true)   list.Add("pota");
            if (CBX_SourceSota.IsChecked == true)   list.Add("sota");
            if (CBX_SourceWwff.IsChecked == true)   list.Add("wwff");
            return list;
        }

        // One handler for every checkbox: push each toggle straight through to the live cluster.
        private void Setting_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || _main == null) return;
            var s = Properties.Settings.Default;

            if (sender == CBX_ShowLotw)
            {
                _main.SetClusterShowLotw(CBX_ShowLotw.IsChecked == true);
                // The two LoTW options are mutually exclusive: marking them is redundant when only
                // LoTW spots are shown, and vice versa.
                if (CBX_ShowLotw.IsChecked == true && CBX_LotwOnly.IsChecked == true)
                    CBX_LotwOnly.IsChecked = false;
            }
            else if (sender == CBX_LotwOnly)
            {
                _main.SetClusterLotwOnly(CBX_LotwOnly.IsChecked == true);
                if (CBX_LotwOnly.IsChecked == true && CBX_ShowLotw.IsChecked == true)
                    CBX_ShowLotw.IsChecked = false;
            }
            else if (sender == CBX_QrzCard)
            {
                s.ClusterQrzCardOn = CBX_QrzCard.IsChecked == true;
                Save(s);
            }
            else if (sender == CBX_PlotMap)
            {
                s.ClusterMapEnabled = CBX_PlotMap.IsChecked == true;
                Save(s);
                _main.UpdateClusterMapFromSettings();
            }
            else if (sender == CBX_AutoFillDxCall)
            {
                // Off = the DX box is only ever filled by double-clicking a spot, never by the radio
                // landing on a spotted frequency.
                s.ClusterAutoFillDxCall = CBX_AutoFillDxCall.IsChecked == true;
                Save(s);
            }
            else if (sender == CBX_NewCountrySound)
            {
                s.ClusterNewCountrySoundOn = CBX_NewCountrySound.IsChecked == true;
                Save(s);
            }
            else if (sender == CBX_AlertCallSound)
            {
                s.ClusterAlertCallSoundOn = CBX_AlertCallSound.IsChecked == true;
                Save(s);
            }
            else if (sender == CBX_UnconfirmedSound)
            {
                s.ClusterUnconfirmedSoundOn = CBX_UnconfirmedSound.IsChecked == true;
                Save(s);
            }
        }

        private void BTN_BrowseNewCountry_Click(object sender, RoutedEventArgs e)
        {
            string sound = PickSound("Sound for a new-entity spot", Properties.Settings.Default.ClusterNewCountrySound);
            if (sound == null) return;
            Properties.Settings.Default.ClusterNewCountrySound = sound;
            Save(Properties.Settings.Default);
            ShowSounds();
        }

        private void BTN_BrowseAlertCall_Click(object sender, RoutedEventArgs e)
        {
            string sound = PickSound("Sound for an Alerts list spot", Properties.Settings.Default.ClusterAlertCallSound);
            if (sound == null) return;
            Properties.Settings.Default.ClusterAlertCallSound = sound;
            Save(Properties.Settings.Default);
            ShowSounds();
        }

        private void BTN_BrowseUnconfirmed_Click(object sender, RoutedEventArgs e)
        {
            string sound = PickSound("Sound for an unconfirmed spot", Properties.Settings.Default.ClusterUnconfirmedSound);
            if (sound == null) return;
            Properties.Settings.Default.ClusterUnconfirmedSound = sound;
            Save(Properties.Settings.Default);
            ShowSounds();
        }

        // A new voice makes the cached WAVs wrong, so they are thrown away and spoken again in the
        // background -- otherwise the alerts would keep the old voice until the folder was cleared
        // by hand.
        private void CB_Voice_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            if (CB_Voice.SelectedItem is string name)
            {
                Properties.Settings.Default.ClusterVoiceName = name;
                Save(Properties.Settings.Default);
                VoiceAlerts.ClearCache();
                VoiceAlerts.PrepareInBackground();
            }
        }

        // Speaks the new-country words so the operator can compare voices without leaving the row.
        private void BTN_TestVoice_Click(object sender, RoutedEventArgs e)
            => MainWindow.PlayClusterAlertSound(VoiceAlerts.Names[0]);

        // Test buttons use the app-wide output device (chosen in Options > General > Sounds).
        private void BTN_TestNewCountry_Click(object sender, RoutedEventArgs e)
            => MainWindow.PlayClusterAlertSound(Properties.Settings.Default.ClusterNewCountrySound);

        private void BTN_TestUnconfirmed_Click(object sender, RoutedEventArgs e)
            => MainWindow.PlayClusterAlertSound(Properties.Settings.Default.ClusterUnconfirmedSound);

        private void BTN_TestAlertCall_Click(object sender, RoutedEventArgs e)
            => MainWindow.PlayClusterAlertSound(Properties.Settings.Default.ClusterAlertCallSound);

        // "Sounds" link: jump straight to Options > General, where the app-wide output device lives.
        private void SoundsLink_Click(object sender, RoutedEventArgs e)
        {
            _main?.OpenOptionsOnGeneralPage();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

        private static void Save(Properties.Settings s)
        {
            try { s.Save(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ── window position / size persistence ────────────────────────────

        private void RestoreBounds_()
        {
            // Height is NOT restored: the window is SizeToContent="Height", so it always computes its own
            // exact height. Only the position and width are remembered.
            var s = Properties.Settings.Default;
            if (s.ClusterSettingsWindowWidth >= MinWidth) Width = s.ClusterSettingsWindowWidth;

            if (IsPositionOnScreen(s.ClusterSettingsWindowLeft, s.ClusterSettingsWindowTop))
            {
                Left = s.ClusterSettingsWindowLeft;
                Top  = s.ClusterSettingsWindowTop;
            }
            else
            {
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
        }

        private void SaveBounds_()
        {
            try
            {
                var b = WindowState == WindowState.Normal
                    ? new Rect(Left, Top, Width, Height)
                    : RestoreBounds;
                var s = Properties.Settings.Default;
                if (!double.IsNaN(b.Left) && !double.IsInfinity(b.Left) &&
                    !double.IsNaN(b.Top)  && !double.IsInfinity(b.Top))
                {
                    s.ClusterSettingsWindowLeft = b.Left;
                    s.ClusterSettingsWindowTop  = b.Top;
                }
                // Width only — the height is content-driven (SizeToContent), so saving it is pointless
                // and a stale saved value could reintroduce the old dead space.
                if (b.Width > 0) s.ClusterSettingsWindowWidth = b.Width;
                s.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // A saved spot on a monitor that's since been removed must not strand the window off-screen.
        private static bool IsPositionOnScreen(double left, double top)
        {
            if (double.IsNaN(left) || double.IsNaN(top) ||
                double.IsInfinity(left) || double.IsInfinity(top))
                return false;

            double vsLeft   = SystemParameters.VirtualScreenLeft;
            double vsTop    = SystemParameters.VirtualScreenTop;
            double vsRight  = vsLeft + SystemParameters.VirtualScreenWidth;
            double vsBottom = vsTop  + SystemParameters.VirtualScreenHeight;

            return left >= vsLeft - 10 && top >= vsTop - 10 &&
                   left <= vsRight - 100 && top <= vsBottom - 60;
        }
    }
}
