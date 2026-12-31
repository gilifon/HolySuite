using System;
using System.Windows;
using System.Windows.Controls;

namespace HolyLogger.OptionsUserControls
{
    // Options page of HamQTH.com, the free callbook that is asked when QRZ gives nothing (HamQthService).
    // What is typed is saved at once, like on the Club Log page.
    public partial class HamQthServiceControl : UserControl
    {
        private const string Title = "HamQTH";
        private bool _loading;

        public HamQthServiceControl()
        {
            _loading = true;   // the check box's binding fires Checked while the page is built
            InitializeComponent();
            TB_UserName.Text = Properties.Settings.Default.hamqth_username ?? string.Empty;
            PB_Password.Password = Properties.Settings.Default.hamqth_password ?? string.Empty;
            _loading = false;
        }

        private void Setting_Changed(object sender, RoutedEventArgs e)
        {
            if (!_loading) Save();
        }

        private void TB_UserName_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_loading) return;
            Properties.Settings.Default.hamqth_username = (TB_UserName.Text ?? string.Empty).Trim();
            Save();
        }

        private void PB_Password_Changed(object sender, RoutedEventArgs e) { KeepPassword(PB_Password.Password); }
        private void TB_PasswordPlain_TextChanged(object sender, TextChangedEventArgs e) { KeepPassword(TB_PasswordPlain.Text); }

        private void KeepPassword(string password)
        {
            if (_loading) return;
            Properties.Settings.Default.hamqth_password = password;
            Save();
        }

        private void TG_ShowPassword_Changed(object sender, RoutedEventArgs e)
        {
            bool show = TG_ShowPassword.IsChecked == true;
            _loading = true;   // copying the text across is not a change
            if (show) TB_PasswordPlain.Text = PB_Password.Password;
            else PB_Password.Password = TB_PasswordPlain.Text;
            _loading = false;
            TB_PasswordPlain.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            PB_Password.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        }

        private async void TestBtn_Click(object sender, RoutedEventArgs e)
        {
            var owner = Window.GetWindow(this);
            if (string.IsNullOrWhiteSpace(Properties.Settings.Default.hamqth_username)
                || string.IsNullOrWhiteSpace(Properties.Settings.Default.hamqth_password))
            {
                HolyMessageBox.ShowWarning("Enter your HamQTH user name and password first.", Title, owner);
                return;
            }

            HamQthService.Forget();   // a real login, not the one from before
            HamQthService.LoginResult result;
            TestBtn.IsEnabled = false;
            try { result = await HamQthService.LoginAsync(); }
            finally { TestBtn.IsEnabled = true; }

            switch (result)
            {
                case HamQthService.LoginResult.Ok:
                    HolyMessageBox.ShowSuccess("Connected to HamQTH.com successfully!", Title, owner);
                    break;
                case HamQthService.LoginResult.WrongPassword:
                    HolyMessageBox.ShowError("HamQTH did not accept your user name or password.\n\n"
                        + "The user name is your callsign, as you registered it on HamQTH.com.", Title, owner);
                    break;
                case HamQthService.LoginResult.TooMany:
                    HolyMessageBox.ShowWarning("HamQTH refuses for a while: too many tries with a wrong password.\n\nTry again later.", Title, owner);
                    break;
                default:
                    HolyMessageBox.ShowError("Could not reach HamQTH.com.\n\nCheck your internet connection and try again.", Title, owner);
                    break;
            }
        }

        private void RegisterBtn_Click(object sender, RoutedEventArgs e)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(HamQthService.RegisterUrl) { UseShellExecute = true }); }
            catch (Exception ex)
            {
                HolyMessageBox.ShowError("Could not open the browser.\n\n" + ex.Message + "\n\nOpen " + HamQthService.RegisterUrl
                    + " in your own browser.", Title, Window.GetWindow(this));
            }
        }

        private static void Save()
        {
            try { Properties.Settings.Default.Save(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }
    }
}
