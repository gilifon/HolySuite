using System.Linq;

namespace HolyLogger.Tests
{
    // Tools > Check My Settings (2026-12-14): what is red, orange, green and gray, subject by subject.
    public static class SettingsCheckTests
    {
        private static SettingsFacts Good() => new SettingsFacts
        {
            Callsign = "4X1ABC", Operator = "4X1ABC", Locator = "KM72", LogOpen = true, LogFitsCallsign = true, LogName = "My log",
            Layout = "Factory", ClusterReviewed = true, CwMacrosReviewed = true, SsbReviewed = true
        };

        private static CheckRow Row(SettingsFacts f, string name)
            => SettingsCheck.Build(f).SelectMany(s => s.Rows).Single(r => r.Name == name);

        [Test] public static void A_brand_new_install_misses_the_four_must_set_settings_and_nothing_else()
        {
            var all = SettingsCheck.Build(new SettingsFacts());
            Check.Equal(4, all.Sum(s => s.Must));
            Check.Equal(2, all.Single(s => s.Title == "Windows and cluster").NotFinished);   // not looked at yet
            Check.Equal(2, all.Single(s => s.Title == "Macros and messages").NotFinished);
            Check.Equal(4, all.Sum(s => s.NotFinished));
            Check.Equal("4 must be set", all[0].Badge);
            Check.Equal("4 must be set before you log", SettingsCheck.Headline(all, out CheckMark mark));
            Check.Equal(CheckMark.MustSet, mark);
        }

        [Test] public static void With_the_four_set_he_is_ready_to_log_with_no_radio_and_no_services()
        {
            var all = SettingsCheck.Build(Good());
            Check.Equal("Ready to log", SettingsCheck.Headline(all, out CheckMark mark));
            Check.Equal(CheckMark.Ready, mark);
            Check.Equal("Optional", all.Single(s => s.Title == "Radio").Badge);
            Check.Equal("Optional", all.Single(s => s.Title == "Upload services").Badge);
        }

        [Test] public static void Each_must_set_setting_is_missed_on_its_own()
        {
            var f = Good(); f.Callsign = "  "; Check.Equal(1, SettingsCheck.Station(f).Must);
            f = Good(); f.Operator = null; Check.Equal(1, SettingsCheck.Station(f).Must);
            f = Good(); f.Locator = ""; Check.Equal(1, SettingsCheck.Station(f).Must);
            f = Good(); f.Locator = "ZZ99"; Check.Equal("ZZ99 is not a locator", Row(f, "My locator").Text);
            f = Good(); f.LogOpen = false; Check.Equal("No log is open", Row(f, "Open log").Text);
            f = Good(); f.LogFitsCallsign = false; Check.Equal("The open log is not for 4X1ABC", Row(f, "Open log").Text);
        }

        [Test] public static void A_service_that_is_on_but_not_set_up_is_orange_never_red()
        {
            var f = Good();
            f.UseLotw = f.UseEqsl = f.UseQrz = f.UseClublog = true;
            var all = SettingsCheck.Build(f);
            Check.Equal(0, all.Sum(s => s.Must));
            Check.Equal("4 not ready", all.Single(s => s.Title == "Upload services").Badge);
            Check.Equal("Ready to log, 4 not ready", SettingsCheck.Headline(all, out CheckMark _));

            f.LotwLocation = "Home"; f.EqslAccount = true; f.QrzKey = f.QrzKeyValid = true; f.ClublogLogin = true;
            Check.Equal("Ready", SettingsCheck.Build(f).Single(s => s.Title == "Upload services").Badge);
            f.LotwSeveral = true;
            Check.Equal(CheckMark.NotFinished, Row(f, "LoTW").Mark);
        }

        [Test] public static void Radio_and_CW_sending()
        {
            var f = Good();
            f.CatOn = true; f.RadioName = "IC-7610";
            Check.Equal("IC-7610 is off or not answering", Row(f, "Radio connection").Text);
            Check.Equal(CheckMark.NotFinished, Row(f, "CW sending").Mark);   // set, only the radio is off
            f.RadioOnline = true; f.RadioKeysCw = true;
            Check.Equal("IC-7610 is connected", Row(f, "Radio connection").Text);
            Check.Equal(CheckMark.Ready, Row(f, "CW sending").Mark);

            // By a port CAT is not needed, only the port.
            f = Good(); f.CwByPort = true;
            Check.Equal("No keying port is chosen", Row(f, "CW sending").Text);
            f.CwPort = "COM5";
            Check.Equal(CheckMark.NotFinished, Row(f, "CW sending").Mark);
            f.CwPortPresent = true;
            Check.Equal("By COM5", Row(f, "CW sending").Text);
        }

        // The "!" in the title bar: what is not completed, a radio that is off, and what is unplugged - the same as the report.
        [Test] public static void The_title_bar_sign_is_raised_for_a_radio_that_is_off_and_for_an_unplugged_device()
        {
            var f = Good();
            f.CatOn = true; f.RadioName = "IC-7610"; f.SoundIn = "USB Audio CODEC"; f.SoundOut = "Speakers";
            f.BackupFolder = @"E:\Backup"; f.BackupFolderFound = false;
            // Two sound devices and a folder that are not here now.
            Check.Equal(3, SettingsCheck.NotReady(SettingsCheck.Build(f), false));   // the first seconds
            Check.Equal(5, SettingsCheck.NotReady(SettingsCheck.Build(f), true));    // and the radio, and CW by CAT
            f.RadioOnline = f.RadioKeysCw = f.SoundInPresent = f.SoundOutPresent = true; f.BackupFolderFound = true;
            Check.Equal(0, SettingsCheck.NotReady(SettingsCheck.Build(f), true));
            f.UseEqsl = true;
            Check.Equal(1, SettingsCheck.NotReady(SettingsCheck.Build(f), true));
            f.CwByPort = true;   // and no port chosen
            Check.Equal(2, SettingsCheck.NotReady(SettingsCheck.Build(f), true));
            Check.Equal("2 settings are not ready. Click to see.", SettingsCheck.FlagTip(0, 2));
            Check.Equal("All settings are ready. Click to see.", SettingsCheck.FlagTip(0, 0));
            Check.Equal("1 setting must be set before you log. Click to see.", SettingsCheck.FlagTip(1, 2));
        }

        [Test] public static void Layout_and_cluster_are_asked_for_until_he_has_looked_at_them()
        {
            var f = Good(); f.Layout = null; f.ClusterReviewed = false;
            Check.Equal(CheckMark.NotFinished, Row(f, "Window layout").Mark);
            Check.Equal(CheckMark.NotFinished, Row(f, "Cluster settings").Mark);
            Check.Equal(2, SettingsCheck.NotReady(SettingsCheck.Build(f), true));   // so the "!" is up
            f.MyLayoutSaved = true;
            Check.Equal("My Layout", Row(f, "Window layout").Text);
            f.Layout = "Mine";
            Check.Equal("My Layout 1", Row(f, "Window layout").Text);
            f.Layout = "Mine2";
            Check.Equal("My Layout 2", Row(f, "Window layout").Text);
            f.Layout = "Factory";   // chosen after he had saved his own
            Check.Equal("Factory Layout", Row(f, "Window layout").Text);
            f.ClusterReviewed = true;
            Check.Equal(0, SettingsCheck.NotReady(SettingsCheck.Build(f), true));
        }

        [Test] public static void A_radio_turned_off_here_is_not_ready_and_one_never_had_is_not_used()
        {
            var f = Good(); f.CatOn = f.RadioOnline = false;
            Check.Equal("Not used", Row(f, "Radio connection").Text);
            Check.Equal(0, SettingsCheck.NotReady(SettingsCheck.Build(f), true));
            f.RadioChosen = true;
            Check.Equal("Turned off", Row(f, "Radio connection").Text);
            Check.Equal(1, SettingsCheck.NotReady(SettingsCheck.Build(f), true));
        }

        [Test] public static void OmniRig_with_no_radio_chosen_says_NONE_or_nothing()
        {
            Check.Equal(true, MainWindow.HasRadio("IC-7610"));
            Check.Equal(false, MainWindow.HasRadio("NONE"));
            Check.Equal(false, MainWindow.HasRadio(""));
            Check.Equal(false, MainWindow.HasRadio(null));
        }

        [Test] public static void Macros_and_messages_are_asked_for_until_seen_or_made()
        {
            var f = Good(); f.CwMacrosReviewed = f.SsbReviewed = false;
            Check.Equal("Not reviewed yet", Row(f, "CW macros").Text);
            Check.Equal("Not reviewed yet", Row(f, "SSB messages").Text);
            Check.Equal(2, SettingsCheck.NotReady(SettingsCheck.Build(f), true));   // so the "!" is up
            f.CwMacrosReviewed = true; f.OwnSsbMessages = true;
            Check.Equal("Reviewed", Row(f, "CW macros").Text);
            Check.Equal("Your own", Row(f, "SSB messages").Text);
            Check.Equal(0, SettingsCheck.NotReady(SettingsCheck.Build(f), true));
        }

        [Test] public static void Sound_and_backup()
        {
            var f = Good();
            Check.Equal("System default", Row(f, "Alerts play on").Text);
            f.SoundIn = "USB Audio CODEC";
            Check.Equal(CheckMark.NotFinished, Row(f, "Sound from radio").Mark);
            f.SoundInPresent = true;
            Check.Equal(CheckMark.Ready, Row(f, "Sound from radio").Mark);

            f.BackupFolder = @"E:\Backup";
            Check.Equal(CheckMark.Ready, Row(f, "Extra backup folder").Mark);   // still looking: not called missing
            f.BackupFolderFound = false;
            Check.Equal(CheckMark.NotFinished, Row(f, "Extra backup folder").Mark);

            f.BackupFolder2 = @"F:\Backup";
            Check.Equal(CheckMark.Ready, Row(f, "Second backup folder").Mark);
            f.BackupFolder2Found = false;
            Check.Equal(CheckMark.NotFinished, Row(f, "Second backup folder").Mark);
        }
    }
}
