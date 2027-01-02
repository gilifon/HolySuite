using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace HolyLogger.OptionsUserControls
{
    // OMNI-RIG OR HAMLIB (his request and drawings, 2026-12-26): the frame under "Enable CAT with" - the rigs on the left, the
    // connection and its two buttons on the right. Everything here acts at once, like the CAT tick itself.
    public partial class GeneralSettingsControl
    {
        static readonly Brush ConnectedGreen = Fixed(0x1B, 0x5E, 0x20), NotConnectedRed = Fixed(0xC6, 0x28, 0x28);
        static Brush Fixed(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

        DispatcherTimer _connectionWatch;
        CancellationTokenSource _finding;
        bool _loadingRadios;

        RadioButton[] HamlibButtons { get { return new[] { Hamlib1_RB, Hamlib2_RB, Hamlib3_RB }; } }
        ComboBox[] HamlibLists { get { return new[] { Hamlib1_CB, Hamlib2_CB, Hamlib3_CB }; } }

        static MainWindow Main { get { return Application.Current != null ? Application.Current.MainWindow as MainWindow : null; } }

        // While OmniRig is not running its names come from its own file.
        static string OmniRigName(string name, bool rig2)
        {
            if (!string.IsNullOrWhiteSpace(name) || Hamlib.InUse) return name;
            return MainWindow.ReadOmniRigRigTypeFromFile(rig2);
        }

        internal void ShowCatWay()
        {
            bool hamlib = Hamlib.InUse;
            RB_ViaOmniRig.IsChecked = !hamlib;
            RB_ViaHamlib.IsChecked = hamlib;
            OmniRigRigs.Visibility = hamlib ? Visibility.Collapsed : Visibility.Visible;
            HamlibRigs.Visibility = hamlib ? Visibility.Visible : Visibility.Hidden;     // its room stays: one height for both
            // A radio's name with its maker needs more room than OmniRig's short names.
            groupBox.Width = hamlib ? 262 : 180;
            OmniRigPollFrame.Margin = new Thickness(hamlib ? 268 : 188, 9, 0, 0);
            OmniRigPollFrame.Width = hamlib ? 292 : 372;
            OmniRigOpenBtn.Content = hamlib ? "Open Hamlib" : "Open OmniRig";
            HamlibButtons[Hamlib.Selected - 1].IsChecked = true;
            ShowOmniRigPollInterval();
            ShowConnection();
            if (hamlib) FillRadios();
        }

        async void FillRadios()
        {
            try
            {
                if (Hamlib1_CB.Items.Count == 0)
                {
                    var models = await Task.Run(() => Hamlib.Models());
                    if (models == null || Hamlib1_CB.Items.Count > 0) return;
                    ShowRadios(models);
                }
                else ShowRadios(null);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        internal void ShowRadios(List<HamlibModel> models)
        {
            _loadingRadios = true;
            try
            {
                for (int i = 0; i < Hamlib.Radios; i++)
                {
                    var list = HamlibLists[i];
                    if (models != null)
                    {
                        list.ItemsSource = models.ToList();
                        ListSearch.Attach(list, "Choose your radio");
                    }
                    int chosen = Hamlib.Radio(i + 1).Model;
                    list.SelectedItem = list.Items.Cast<HamlibModel>().FirstOrDefault(m => m.Number == chosen);
                }
            }
            finally { _loadingRadios = false; }
        }

        private async void CatVia_Click(object sender, RoutedEventArgs e)
        {
            bool hamlib = RB_ViaHamlib.IsChecked == true;
            if (hamlib == Hamlib.InUse) return;
            try
            {
                // OmniRig holds the radio's COM port, so he is asked at once and not when Hamlib has failed (his request, 2027-01-02).
                bool close = hamlib && Main != null && Properties.Settings.Default.EnableOmniRigCAT && !Hamlib.Radio().IsAnotherProgram && OmniRigStart.Look().Running;
                if (close && !HolyMessageBox.ShowConfirm("Hamlib needs the radio for itself, so OmniRig will be closed.\n\nAnother program that uses OmniRig will lose the radio until you start that program again.",
                                                         "Hamlib", HolyMsgType.Warning, Window.GetWindow(this), yesText: "Close OmniRig", noText: "Cancel"))
                {
                    ShowCatWay();       // back to Omni-Rig
                    return;
                }
                UseCatWay(hamlib);
                if (close)
                {
                    bool closed;
                    RB_ViaOmniRig.IsEnabled = RB_ViaHamlib.IsEnabled = CBX_EnableOmniRigCAT.IsEnabled = groupBox.IsEnabled = FindRadioBtn.IsEnabled = OmniRigOpenBtn.IsEnabled = false;
                    try { closed = await Main.CloseOmniRigAsync(); }
                    finally { RB_ViaOmniRig.IsEnabled = RB_ViaHamlib.IsEnabled = CBX_EnableOmniRigCAT.IsEnabled = groupBox.IsEnabled = FindRadioBtn.IsEnabled = OmniRigOpenBtn.IsEnabled = true; }
                    if (!closed)
                    {
                        UseCatWay(false);
                        CatWayChanged();
                        HolyMessageBox.ShowWarning("OmniRig could not be closed, so HolyLogger stays with Omni-Rig.\n\nMost likely OmniRig runs as administrator. Restart the computer and choose Hamlib again.", "Hamlib", Window.GetWindow(this));
                        return;
                    }
                }
                CatWayChanged();
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        void UseCatWay(bool hamlib)
        {
            Properties.Settings.Default.CatVia = hamlib ? "Hamlib" : "OmniRig";
            Properties.Settings.Default.Save();
            if (!hamlib) { Rig1 = _Rig1; Rig2 = _Rig2; }
            ShowCatWay();
        }

        private void HamlibRig_Click(object sender, RoutedEventArgs e)
        {
            ChooseHamlibRig(int.Parse((string)((FrameworkElement)sender).Tag));
        }

        void ChooseHamlibRig(int number)
        {
            Properties.Settings.Default.HamlibRig = number;
            Properties.Settings.Default.Save();
            HamlibButtons[number - 1].IsChecked = true;
            ShowConnection();
            CatWayChanged();
        }

        // Another radio: its port and speed are not known yet, so nothing of the old one is kept.
        private void HamlibRadio_Chosen(object sender, SelectionChangedEventArgs e)
        {
            var list = (ComboBox)sender;
            var model = list.SelectedItem as HamlibModel;
            if (_loadingRadios || model == null) return;
            int number = int.Parse((string)list.Tag);
            if (Hamlib.Radio(number).Model == model.Number) return;
            Hamlib.Save(number, model.NewSetup());
            ChooseHamlibRig(number);
        }

        void WatchConnection(bool on)
        {
            if (_connectionWatch == null)
            {
                _connectionWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _connectionWatch.Tick += (s, e) => ShowConnection();
            }
            _connectionWatch.IsEnabled = on;
            if (on) ShowConnection();
            else if (_finding != null) _finding.Cancel();
        }

        void ShowConnection()
        {
            try
            {
                FindRadioBtn.Visibility = _finding != null || MainWindow.CanFindRadio() ? Visibility.Visible : Visibility.Collapsed;
                if (_finding != null || Main == null) return;
                bool? good;
                Say(Main.ConnectionText(out good), good == true ? ConnectedGreen : good == false ? NotConnectedRed : Brushes.Gray);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        internal void Say(string text, Brush colour)
        {
            CatConnection.Text = text;
            CatConnection.Foreground = colour;
            // Said again twice a second: a turning one is not started again, or it would jump back.
            bool turn = text == MainWindow.ConnectingText;
            if (turn == (CatSpinner.Visibility == Visibility.Visible)) return;
            CatSpinner.Visibility = turn ? Visibility.Visible : Visibility.Collapsed;
            CatSpinnerTurn.BeginAnimation(RotateTransform.AngleProperty, !turn ? null
                : new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
        }

        private async void FindRadioBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_finding != null) { _finding.Cancel(); FindRadioBtn.IsEnabled = false; return; }
            var main = Main;
            if (main == null) return;
            string tell = null;
            _finding = new CancellationTokenSource();
            var others = new UIElement[] { CBX_EnableOmniRigCAT, RB_ViaOmniRig, RB_ViaHamlib, groupBox, OmniRigOpenBtn };
            try
            {
                foreach (var o in others) o.IsEnabled = false;
                FindRadioBtn.Content = "Stop";
                tell = await main.FindMyRadioAsync(text => Dispatcher.BeginInvoke(new Action(() => { if (_finding != null) Say(text, Brushes.Black); })), _finding.Token);
            }
            catch (Exception ex) { Log.Swallow(ex); }
            finally
            {
                _finding = null;
                HasChanged = true;
                FindRadioBtn.Content = "Find my radio";
                FindRadioBtn.IsEnabled = true;
                foreach (var o in others) o.IsEnabled = true;
                ShowConnection();
            }
            var window = Window.GetWindow(this);
            if (tell != null && window != null && window.IsVisible) HolyMessageBox.ShowWarning(tell, "Find my radio", window);
        }
    }
}
