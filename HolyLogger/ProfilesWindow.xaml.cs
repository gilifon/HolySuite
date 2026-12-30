using System;
using System.Windows;

namespace HolyLogger
{
    // Visible for the profile in use: its "(Active)" in the list. The list is filled again (Refresh) after
    // every switch, stop, rename or delete, so the mark follows.
    public sealed class ActiveProfileMark : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            return string.Equals(value as string, ProfileManager.ActiveProfile, StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    // The configuration manager: create, switch, rename, delete, import and export profiles.
    // See ProfileManager for what a profile contains and what is deliberately left out of one.
    public partial class ProfilesWindow : Window
    {
        public ProfilesWindow(Window owner)
        {
            InitializeComponent();
            Owner = owner;
            // Key deliberately changed from "Profiles": this window got shorter, and WindowBounds would
            // otherwise restore the taller size saved under the old key and bring the gap back.
            WindowBounds.Attach(this, "ProfileManager");
            Refresh();
        }

        private string Selected => LB_Profiles.SelectedItem as string;

        private void Refresh()
        {
            string previouslySelected = Selected;

            LB_Profiles.ItemsSource = ProfileManager.List();
            string active = ProfileManager.ActiveProfile;
            TB_Active.Text = string.IsNullOrWhiteSpace(active) ? "(none - unsaved setup)" : active;

            // Preselect: keep what was selected, otherwise land on the active profile. Opening with
            // nothing selected left every action button greyed out, which read as "the window is dead".
            LB_Profiles.SelectedItem = previouslySelected ?? (string.IsNullOrWhiteSpace(active) ? null : active);
            UpdateButtons();

            // The main title bar follows at once (stop, save as, rename, delete), not only when this
            // window closes - he looks at the title while the window is still open.
            (Owner as MainWindow)?.UpdateProfileTitle();
        }

        private void UpdateButtons()
        {
            bool any = Selected != null;
            BTN_Switch.IsEnabled = any;
            BTN_Update.IsEnabled = any;
            BTN_Rename.IsEnabled = any;
            BTN_Delete.IsEnabled = any;
            BTN_Export.IsEnabled = any;

            // Acts on the profile IN USE, not the selected one, so it follows the active profile.
            BTN_StopUsing.IsEnabled = !string.IsNullOrWhiteSpace(ProfileManager.ActiveProfile);
        }

        private void BTN_StopUsing_Click(object sender, RoutedEventArgs e)
        {
            string name = ProfileManager.ActiveProfile;
            if (string.IsNullOrWhiteSpace(name)) return;
            if (!HolyMessageBox.ShowConfirm(
                    $"Stop using the profile \"{name}\"?\n\n" +
                    "All your settings stay as they are, and the profile is kept.",
                    "Profiles", HolyMsgType.Info, this))
                return;

            // Nothing is selected afterwards: a blue row would still look like the profile in use.
            if (ProfileManager.StopUsing())
            {
                Refresh();
                LB_Profiles.SelectedItem = null;
                UpdateButtons();
            }
            else ProfileFailed("The profile could not be stopped.",
                    $"\"{name}\" is still in use.");
        }

        private void LB_Profiles_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
            => UpdateButtons();

        private void LB_Profiles_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (Selected != null) SwitchTo(Selected);
        }

        private void BTN_Switch_Click(object sender, RoutedEventArgs e)
        {
            if (Selected != null) SwitchTo(Selected);
        }

        // Applying a profile touches everything, so say it first: the restart must never be a surprise.
        // OK and Cancel, short (his request, 2026-12-22). The warning is added only when there is something
        // to lose: changes not stored in the active profile, or settings that are in no profile at all.
        private void SwitchTo(string name)
        {
            string lose = "";
            // Auto-save (Options > General): the profile he leaves takes his changes. Activating the SAME
            // profile again means going back to what it holds, so then he is warned as before.
            bool autoSave = Properties.Settings.Default.AutoSaveProfile
                && ProfileManager.Exists(ProfileManager.ActiveProfile)
                && !string.Equals(name, ProfileManager.ActiveProfile, StringComparison.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(ProfileManager.ActiveProfile))
                lose = "\n\nYour current settings are not in any active profile, so they will be replaced. " +
                       "To keep them, press Cancel and save them as a NEW profile first.";
            else if (!autoSave && ProfileManager.CurrentDiffersFromActive())
                lose = $"\n\nYou have changes that are not stored in \"{ProfileManager.ActiveProfile}\", and they will be lost. " +
                       "To keep them, press Cancel and store them first.";

            bool ok = HolyMessageBox.ShowConfirm(
                $"HolyLogger will close and start again with the profile \"{name}\"." + lose,
                "Activate profile", lose.Length > 0 ? HolyMsgType.Warning : HolyMsgType.Info, this,
                yesText: "OK", noText: "Cancel");
            if (!ok) return;

            if (autoSave)
            {
                var changed = ProfileManager.UnsavedChanges();
                if (changed.Count > 0 && !ProfileManager.SaveChanges(changed))
                {
                    ProfileFailed($"Your changes could not be saved to \"{ProfileManager.ActiveProfile}\".",
                                  "Nothing was changed - HolyLogger is still set up as it was.");
                    return;
                }
            }

            if (!ProfileManager.Apply(name))
            {
                ProfileFailed($"The profile \"{name}\" could not be loaded.",
                              "Nothing was changed - HolyLogger is still set up as it was.");
                return;
            }
            ProfileManager.RestartApplication();
        }

        private void BTN_SaveAs_Click(object sender, RoutedEventArgs e)
        {
            string name = PromptForName("Save the current setup as a new profile:", string.Empty);
            if (name == null) return;

            if (ProfileManager.Exists(name) &&
                !HolyMessageBox.ShowConfirm($"A profile named \"{name}\" already exists.\n\nReplace it?",
                                            "Profiles", HolyMsgType.Warning, this))
                return;

            if (ProfileManager.Save(name))
            {
                Properties.Settings.Default.ActiveProfile = name;
                try { Properties.Settings.Default.Save(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                Refresh();
                ShowSavedMessage(name);
            }
            else
            {
                ProfileFailed("The profile could not be saved.",
                              string.Empty);
            }
        }

        private void BTN_Update_Click(object sender, RoutedEventArgs e)
        {
            string name = Selected;
            if (name == null) return;
            if (!HolyMessageBox.ShowConfirm(
                    $"Store the current settings in the profile \"{name}\"?\n\nWhat it held before is replaced.",
                    "Profiles", HolyMsgType.Warning, this))
                return;

            if (ProfileManager.Save(name)) { Refresh(); ShowSavedMessage(name); }
            else ProfileFailed("The profile could not be updated.",
                    "It still holds what it held before.");
        }

        // Confirm the write and say exactly WHERE it went, so the file can be found, backed up or shared.
        private void ShowSavedMessage(string name)
        {
            HolyMessageBox.ShowSuccess(
                $"The profile \"{name}\" was saved successfully.\n\n{ProfileManager.PathFor(name)}",
                "Profile Manager", this);
        }

        private void BTN_Rename_Click(object sender, RoutedEventArgs e)
        {
            string oldName = Selected;
            if (oldName == null) return;

            string newName = PromptForName("New name for this profile:", oldName);
            if (newName == null || newName == oldName) return;

            if (ProfileManager.Exists(newName))
            {
                HolyMessageBox.ShowWarning($"A profile named \"{newName}\" already exists.\n\n"
                    + "Pick another name, or delete that one first.",
                    "Profiles", this);
                return;
            }
            if (ProfileManager.Rename(oldName, newName)) Refresh();
            else ProfileFailed("The profile could not be renamed.",
                    "It is still there under its old name.");
        }

        private void BTN_Delete_Click(object sender, RoutedEventArgs e)
        {
            string name = Selected;
            if (name == null) return;
            // With Google Drive Sync on, the profile goes from his other computers too (ProfileSync).
            string everywhere = GoogleDrive.Registered && GoogleDrive.SignedIn ? "\n\nIt is also deleted on your other computers." : "";
            if (!HolyMessageBox.ShowConfirm($"Delete the profile \"{name}\"?{everywhere}\n\nThis cannot be undone.",
                                            "Profiles", HolyMsgType.Warning, this))
                return;

            if (ProfileManager.Delete(name)) Refresh();
            else ProfileFailed("The profile could not be deleted.",
                    "It is still in the list.");
        }

        private void BTN_Import_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import profile",
                Filter = "Profile files (*.json)|*.json|All files (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) != true) return;

            string suggested = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
            string name = PromptForName("Name for the imported profile:", suggested);
            if (name == null) return;

            if (ProfileManager.Exists(name) &&
                !HolyMessageBox.ShowConfirm($"A profile named \"{name}\" already exists.\n\nReplace it?",
                                            "Profiles", HolyMsgType.Warning, this))
                return;

            // Straight on to "Switch to it?": on a second computer, loading the profile is the whole
            // point of importing it, and the switch is what puts its settings (and the eQSL accounts,
            // windows and the rest it carries from the main computer) in place.
            if (ProfileManager.ImportFrom(dlg.FileName, name)) { Refresh(); SwitchTo(name); }
            else ProfileFailed("That file could not be imported.",
                    "A profile file is one HolyLogger exported.");
        }

        private void BTN_Export_Click(object sender, RoutedEventArgs e)
        {
            string name = Selected;
            if (name == null) return;

            // FOR WHOM? (his request, 2026-12-22) The full export holds his passwords, readable by anyone who
            // opens the file - right for his own laptop, wrong for a friend's mailbox.
            int who = HolyMessageBox.ShowChoice(
                "Who is this file for?\n\n" +
                "My other computer: everything goes, also your callsign and your passwords. Do not give this file to anyone.\n\n" +
                "A friend: your colors, macros, windows and the rest go. Your callsign, passwords, COM ports and recordings do not.",
                "Export profile", HolyMsgType.Info, this,
                "My other computer", "A friend", "Cancel");
            if (who == 0) return;
            bool friend = who == 2;

            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export profile",
                FileName = name + (friend ? " - for a friend" : "") + ".json",
                Filter = "Profile files (*.json)|*.json"
            };
            if (dlg.ShowDialog(this) != true) return;

            if (friend ? ProfileManager.ExportForFriend(name, dlg.FileName) : ProfileManager.ExportTo(name, dlg.FileName))
                HolyMessageBox.ShowSuccess(
                    $"The profile \"{name}\" was exported successfully.\n\n{dlg.FileName}\n\n" +
                    (friend ? "If you typed your name or callsign inside a macro, your friend will see it there."
                            : "This file holds your passwords. Keep it to yourself."),
                    "Profile Manager", this);
            else
                ProfileFailed("The profile could not be exported.",
                    "No file was written.");
        }

        // ── WHY IT DID NOT WORK ─────────────────────────────────────────────────────────────────
        //
        // Every one of these used to be a single flat sentence - "Could not save the profile." - which
        // is the fault stated and nothing else: not what went wrong, not what is still true, not what
        // to do. ProfileManager now keeps the reason for its last refusal, so the sentence can be
        // followed by the thing that actually explains it.
        //
        // `stillTrue` is the state he is left in - "it is still there under its old name" - and it is
        // EMPTY wherever that state was never in doubt. A failed save cannot have changed the setup it
        // was copying; saying so describes instead of helping, and pushes the line that does help
        // further down the box.
        private void ProfileFailed(string what, string stillTrue)
        {
            string why = ProfileManager.LastError;

            HolyMessageBox.ShowError(
                what + "\n\n"
                + (string.IsNullOrWhiteSpace(why) ? "" : why + "\n\n")
                + (string.IsNullOrWhiteSpace(stillTrue) ? string.Empty : stillTrue + "\n")
                + "Profiles are files in the Profiles folder. If this keeps happening, check that "
                + "folder is not read-only and that the drive it is on has room.",
                "Profiles", this);
        }

        // Small inline name prompt. Returns null when cancelled or the name isn't usable as a file name.
        private string PromptForName(string message, string initial)
        {
            var dlg = new ProfileNameDialog(message, initial) { Owner = this };
            if (dlg.ShowDialog() != true) return null;

            string name = (dlg.EnteredName ?? string.Empty).Trim();
            if (!ProfileManager.IsValidName(name))
            {
                HolyMessageBox.ShowWarning(
                    "Please enter a name without these characters:  \\ / : * ? \" < > |\n\n"
                    + "A profile is saved as a file, and Windows does not allow those in a file name.",
                    "Profiles", this);
                return null;
            }
            return name;
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
    }
}
