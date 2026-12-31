using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using WinForms = System.Windows.Forms;

namespace HolyLogger.OptionsUserControls
{
    /// <summary>
    /// Interaction logic for UserInterfaceControl.xaml
    /// </summary>
    public partial class UserInterfaceControl : UserControl
    {
        private bool _isLoadingClusterSettings = false;

        public bool HasChanged { get; set; }

        // Event to notify main window of graphics box mode changes
        public event EventHandler GraphicsBoxModeChanged;

        /// <summary>Raised when "Show Control Panel" is ticked or unticked, so the panel appears or
        /// goes away at once rather than when the Options window is closed.</summary>
        public event EventHandler ShowRadioControlPanelChanged;

        public UserInterfaceControl()
        {
            InitializeComponent();
            HasChanged = false;
            SetCallsignSuggestionRowsSelection();
            SetLogTableRowsSelection();
            SetMapAutoFitMarginSelection();
            SetMapDistanceUnitSelection();
            LoadMatrixSettings();
            LoadMapDisplayModeSettings();
            LoadClusterMapSettings();
            LoadClusterSettings();
        }

        private bool _loadingMatrixSettings;

        private void LoadMatrixSettings()
        {
            var s = Properties.Settings.Default;
            _loadingMatrixSettings = true;
            RB_MatrixTheseModes.IsChecked = !s.MatrixCurrentModeOnly;
            RB_MatrixCurrentMode.IsChecked = s.MatrixCurrentModeOnly;
            CBX_MatrixSsb.IsChecked = s.MatrixShowSsb;
            CBX_MatrixCw.IsChecked = s.MatrixShowCw;
            CBX_MatrixDigi.IsChecked = s.MatrixShowDigi;
            CBX_MatrixAllModes.IsChecked = s.MatrixShowSsb && s.MatrixShowCw && s.MatrixShowDigi;
            CBX_MatrixLotw.IsChecked = s.MatrixConfirmLotw;
            CBX_MatrixEqsl.IsChecked = s.MatrixConfirmEqsl;
            CBX_MatrixQrz.IsChecked = s.MatrixConfirmQrz;
            CBX_MatrixClublog.IsChecked = s.MatrixConfirmClublog;
            CBX_MatrixPaper.IsChecked = s.MatrixConfirmPaper;
            _loadingMatrixSettings = false;
        }

        // Only writes the settings: the main window watches them and redraws the matrix at once.
        private void MatrixChoice_Changed(object sender, RoutedEventArgs e)
        {
            if (_loadingMatrixSettings) return;
            Properties.Settings.Default.MatrixCurrentModeOnly = RB_MatrixCurrentMode.IsChecked == true;
            Properties.Settings.Default.Save();
        }

        // "All modes" ticks the three. It cannot be taken away by itself: that is done by leaving a mode out.
        private void MatrixAllModes_Click(object sender, RoutedEventArgs e)
        {
            CBX_MatrixSsb.IsChecked = CBX_MatrixCw.IsChecked = CBX_MatrixDigi.IsChecked = true;
            SaveMatrixModes();
        }

        private void MatrixMode_Click(object sender, RoutedEventArgs e)
        {
            if (CBX_MatrixSsb.IsChecked != true && CBX_MatrixCw.IsChecked != true && CBX_MatrixDigi.IsChecked != true)
                ((CheckBox)sender).IsChecked = true;   // the last tick comes straight back
            SaveMatrixModes();
        }

        private void SaveMatrixModes()
        {
            var s = Properties.Settings.Default;
            s.MatrixShowSsb = CBX_MatrixSsb.IsChecked == true;
            s.MatrixShowCw = CBX_MatrixCw.IsChecked == true;
            s.MatrixShowDigi = CBX_MatrixDigi.IsChecked == true;
            CBX_MatrixAllModes.IsChecked = s.MatrixShowSsb && s.MatrixShowCw && s.MatrixShowDigi;
            s.Save();
        }

        // Who may confirm. With none ticked no band could ever be shown as confirmed, so the last
        // tick comes straight back (his rule, 2026-12-31).
        private void MatrixSource_Click(object sender, RoutedEventArgs e)
        {
            if (CBX_MatrixLotw.IsChecked != true && CBX_MatrixEqsl.IsChecked != true
                && CBX_MatrixQrz.IsChecked != true && CBX_MatrixClublog.IsChecked != true
                && CBX_MatrixPaper.IsChecked != true)
            {
                ((CheckBox)sender).IsChecked = true;
                return;
            }
            var s = Properties.Settings.Default;
            s.MatrixConfirmLotw = CBX_MatrixLotw.IsChecked == true;
            s.MatrixConfirmEqsl = CBX_MatrixEqsl.IsChecked == true;
            s.MatrixConfirmQrz = CBX_MatrixQrz.IsChecked == true;
            s.MatrixConfirmClublog = CBX_MatrixClublog.IsChecked == true;
            s.MatrixConfirmPaper = CBX_MatrixPaper.IsChecked == true;
            s.Save();
        }

        private void ShowRadioControlPanel_Changed(object sender, RoutedEventArgs e)
        {
            HasChanged = true;
            // The two-way binding has already written the setting; the main window reads it from there.
            ShowRadioControlPanelChanged?.Invoke(this, EventArgs.Empty);
        }

        private void HasChanged_Click(object sender, RoutedEventArgs e)
        {
            HasChanged = true;
        }

        private void ShowPhotoFromQRZ_Click(object sender, RoutedEventArgs e)
        {
            HasChanged = true;
            UpdateMapDisplayModeUI();
        }

        private void SetCallsignSuggestionRowsSelection()
        {
            int rows = Properties.Settings.Default.CallsignSuggestionRows;
            if (rows != 10 && rows != 15 && rows != 20 && rows != 25 && rows != 30)
            {
                rows = 20;
            }

            foreach (var item in CB_CallsignSuggestionRows.Items)
            {
                ComboBoxItem comboItem = item as ComboBoxItem;
                if (comboItem != null && (string)comboItem.Content == rows.ToString())
                {
                    CB_CallsignSuggestionRows.SelectedItem = comboItem;
                    break;
                }
            }
        }

        private void CB_CallsignSuggestionRows_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ComboBoxItem selected = CB_CallsignSuggestionRows.SelectedItem as ComboBoxItem;
            int rows;
            if (selected == null || !int.TryParse((string)selected.Content, out rows)) return;

            if (Properties.Settings.Default.CallsignSuggestionRows != rows)
            {
                Properties.Settings.Default.CallsignSuggestionRows = rows;
                Properties.Settings.Default.Save();
                HasChanged = true;
            }
        }

        // 5 to 30, the same bounds MainWindow.NormalizeLogTableRows holds a hand-edited setting to.
        private void SetLogTableRowsSelection()
        {
            if (CB_LogTableRows.Items.Count == 0)
                for (int n = MainWindow.MinLogTableRows; n <= MainWindow.MaxLogTableRows; n++)
                    CB_LogTableRows.Items.Add(n);
            CB_LogTableRows.SelectedItem = MainWindow.NormalizeLogTableRows(Properties.Settings.Default.LogTableRows);
        }

        private void CB_LogTableRows_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!(CB_LogTableRows.SelectedItem is int rows)) return;
            if (Properties.Settings.Default.LogTableRows != rows)
            {
                Properties.Settings.Default.LogTableRows = rows;
                Properties.Settings.Default.Save();
                HasChanged = true;
            }
        }

        private void SetMapAutoFitMarginSelection()
        {
            try
            {
                double margin = Properties.Settings.Default.MapAutoFitMargin;
                // Convert multiplier to percentage: 1.15 -> 15, 1.0 -> 0, etc.
                int percentage = (int)Math.Round((margin - 1.0) * 100);
                
                // Validate percentage is one of the allowed values
                int[] allowedValues = { 0, 5, 10, 15, 20, 25 };
                bool isValid = false;
                foreach (int val in allowedValues)
                {
                    if (percentage == val)
                    {
                        isValid = true;
                        break;
                    }
                }
                
                if (!isValid)
                {
                    percentage = 15; // default
                }

                // Try to find and select the matching item
                bool found = false;
                foreach (var item in CB_MapAutoFitMargin.Items)
                {
                    ComboBoxItem comboItem = item as ComboBoxItem;
                    if (comboItem != null && (string)comboItem.Content == percentage.ToString())
                    {
                        CB_MapAutoFitMargin.SelectedItem = comboItem;
                        found = true;
                        break;
                    }
                }
                
                // If we couldn't find it, select "15" as fallback
                if (!found)
                {
                    foreach (var item in CB_MapAutoFitMargin.Items)
                    {
                        ComboBoxItem comboItem = item as ComboBoxItem;
                        if (comboItem != null && (string)comboItem.Content == "15")
                        {
                            CB_MapAutoFitMargin.SelectedItem = comboItem;
                            break;
                        }
                    }
                }
            }
            catch
            {
                // If setting doesn't exist or is invalid, default to 15%
                foreach (var item in CB_MapAutoFitMargin.Items)
                {
                    ComboBoxItem comboItem = item as ComboBoxItem;
                    if (comboItem != null && (string)comboItem.Content == "15")
                    {
                        CB_MapAutoFitMargin.SelectedItem = comboItem;
                        break;
                    }
                }
            }
        }

        private void CB_MapAutoFitMargin_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ComboBoxItem selected = CB_MapAutoFitMargin.SelectedItem as ComboBoxItem;
            if (selected == null)
                return;
            
            int percentage;
            if (!int.TryParse((string)selected.Content, out percentage))
                return;

            double multiplier = 1.0 + (percentage / 100.0);
            
            // Always save if there's a change, even if difference seems small
            try
            {
                Properties.Settings.Default.MapAutoFitMargin = multiplier;
                Properties.Settings.Default.Save();
                HasChanged = true;
            }
            catch
            {
                // Settings save failed silently
            }
        }

        private void SetMapDistanceUnitSelection()
        {
            string distanceUnit = Properties.Settings.Default.MapDistanceUnit;
            if (!string.Equals(distanceUnit, "Miles", StringComparison.OrdinalIgnoreCase))
            {
                distanceUnit = "KM";
            }

            foreach (var item in CB_MapDistanceUnit.Items)
            {
                ComboBoxItem comboItem = item as ComboBoxItem;
                if (comboItem == null)
                    continue;

                string content = comboItem.Content as string;
                if (string.Equals(content, distanceUnit, StringComparison.OrdinalIgnoreCase))
                {
                    CB_MapDistanceUnit.SelectedItem = comboItem;
                    break;
                }
            }
        }

        private void CB_MapDistanceUnit_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ComboBoxItem selected = CB_MapDistanceUnit.SelectedItem as ComboBoxItem;
            if (selected == null)
                return;

            string value = (selected.Content as string) ?? "KM";
            if (!string.Equals(value, "Miles", StringComparison.OrdinalIgnoreCase))
            {
                value = "KM";
            }

            if (!string.Equals(Properties.Settings.Default.MapDistanceUnit, value, StringComparison.OrdinalIgnoreCase))
            {
                Properties.Settings.Default.MapDistanceUnit = value;
                Properties.Settings.Default.Save();
                HasChanged = true;

                var mainWindow = Application.Current.Windows.OfType<HolyLogger.MainWindow>().FirstOrDefault();
                if (mainWindow != null)
                {
                    mainWindow.RefreshMapAfterUnitChange();
                }
            }
        }

        // (The per-item color pickers that used to live here -- main form background, tables
        // header row, contest exchange -- moved to View > Color Scheme > Customize Colors, where
        // ALL application colors are edited in one place. Legacy values are migrated into the
        // Custom color scheme on first run; see ThemeManager.MigrateLegacyItemColors.)

        private void MapDisplayMode_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;

            int mode = 0; // Default: Map
            bool showGraphicsBox = true;

            if (RB_MapDisplay_None.IsChecked == true)
            {
                mode = -1; // None - show blank panel
                showGraphicsBox = true; // Keep graphics box visible but blank
            }
            else if (RB_MapDisplay_Compass.IsChecked == true)
                mode = 1;
            else if (RB_MapDisplay_QRZPhoto.IsChecked == true)
                mode = 2;
            else if (RB_MapDisplay_CustomImage.IsChecked == true)
                mode = 3;
            else
                mode = -1; // nothing picked: Empty

            // Update the display mode setting
            if (Properties.Settings.Default.MapAreaDisplayMode != mode)
            {
                Properties.Settings.Default.MapAreaDisplayMode = mode;
                Properties.Settings.Default.Save();
                HasChanged = true;
            }

            // Update the show/hide setting - always show when using radio buttons
            if (Properties.Settings.Default.IsShowAzimuthControl != showGraphicsBox)
            {
                Properties.Settings.Default.IsShowAzimuthControl = showGraphicsBox;
                Properties.Settings.Default.Save();
                HasChanged = true;
            }

            UpdateMapDisplayModeUI();

            // Trigger immediate graphics box refresh in main window
            GraphicsBoxModeChanged?.Invoke(this, EventArgs.Empty);

            // PICKING THE OPTION IS NOT ASKING FOR A FILE DIALOG. Choosing "Custom image" used to
            // throw the file explorer open by itself, which is a window nobody asked for over a
            // radio button nobody had finished thinking about. The Browse button is right underneath
            // and it is the one that means "open the explorer".
        }

        private void Btn_BrowseImage_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new WinForms.OpenFileDialog
            {
                Filter = "Image Files (*.jpg, *.jpeg, *.png, *.bmp, *.gif, *.tif, *.tiff)|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff|" +
                         "JPEG Files (*.jpg, *.jpeg)|*.jpg;*.jpeg|" +
                         "PNG Files (*.png)|*.png|" +
                         "BMP Files (*.bmp)|*.bmp|" +
                         "GIF Files (*.gif)|*.gif|" +
                         "TIFF Files (*.tif, *.tiff)|*.tif;*.tiff|" +
                         "All Files (*.*)|*.*",
                Title = "Select Custom Image for Graphics Box",
                FilterIndex = 1
            };

            if (dialog.ShowDialog() == WinForms.DialogResult.OK)
            {
                TB_CustomImagePath.Text = dialog.FileName;
                Properties.Settings.Default.CustomMapImagePath = dialog.FileName;
                Properties.Settings.Default.Save();
                HasChanged = true;

                // Trigger immediate graphics box refresh in main window
                GraphicsBoxModeChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void UpdateMapDisplayModeUI()
        {
            // Gray out QRZ Photo option when ShowPhotoFromQRZ is unchecked
            bool showPhotoFromQRZ = CBX_ShowPhotoFromQrz.IsChecked == true;
            RB_MapDisplay_QRZPhoto.IsEnabled = showPhotoFromQRZ;

            // If QRZ Photo option is being disabled and it's currently selected,
            // automatically select Map instead
            if (!showPhotoFromQRZ && RB_MapDisplay_QRZPhoto.IsChecked == true)
            {
                RB_MapDisplay_None.IsChecked = true;
                Properties.Settings.Default.MapAreaDisplayMode = -1; // Empty
                Properties.Settings.Default.Save();
            }

            // Enable/disable custom image path controls based on selection
            bool isCustomSelected = RB_MapDisplay_CustomImage.IsChecked == true;
            TB_CustomImagePath.IsEnabled = isCustomSelected;
            Btn_BrowseImage.IsEnabled = isCustomSelected;
        }

        private void LoadMapDisplayModeSettings()
        {
            // Check if graphics box should be hidden (legacy setting or mode -1)
            bool isShowAzimuth = Properties.Settings.Default.IsShowAzimuthControl;
            int mode = Properties.Settings.Default.MapAreaDisplayMode;

            // If graphics box is hidden via old checkbox setting, or the setting still says Map (a
            // choice that no longer exists), select "Empty".
            if (!isShowAzimuth || mode == -1 || mode == 0)
            {
                RB_MapDisplay_None.IsChecked = true;
            }
            else
            {
                // Select the appropriate display mode
                switch (mode)
                {
                    case 1:
                        RB_MapDisplay_Compass.IsChecked = true;
                        break;
                    case 2:
                        RB_MapDisplay_QRZPhoto.IsChecked = true;
                        break;
                    case 3:
                        RB_MapDisplay_CustomImage.IsChecked = true;
                        break;
                    default:
                        RB_MapDisplay_None.IsChecked = true;
                        break;
                }
            }

            TB_CustomImagePath.Text = Properties.Settings.Default.CustomMapImagePath ?? string.Empty;
            UpdateMapDisplayModeUI();
        }

        private void LoadClusterMapSettings()
        {
            var mainWindow = Application.Current.MainWindow as MainWindow;
            if (mainWindow != null)
            {
                _isLoadingClusterSettings = true;
                try
                {
                    // The hover-popup and "plot spots on map" toggles moved to the Cluster window's gear.
                    CBX_MapShowDayNight.IsChecked = Properties.Settings.Default.MapShowDayNight;
                    bool mapBW = Properties.Settings.Default.MapBlackWhite;
                    RB_MapColor_BW.IsChecked = mapBW;
                    RB_MapColor_Colored.IsChecked = !mapBW;
                }
                finally
                {
                    _isLoadingClusterSettings = false;
                }
            }
        }

        // The log grid's cells are already drawn, and QSO carries no change notification, so the tint
        // only appears or disappears when the rows are re-read. Without this the checkbox would look
        // like it had done nothing until the log was next reloaded.
        private void MarkLotwUsers_Changed(object sender, RoutedEventArgs e)
        {
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            HasChanged = true;

            var mainWindow = Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();
            mainWindow?.RefreshLogTableMarks();
        }

        private void MapShowDayNight_Changed(object sender, RoutedEventArgs e)
        {
            if (_isLoadingClusterSettings)
                return;

            Properties.Settings.Default.MapShowDayNight = CBX_MapShowDayNight.IsChecked == true;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            var mainWindow = Application.Current.MainWindow as MainWindow;
            if (mainWindow != null)
            {
                mainWindow.UpdateMapDayNightOverlay();
            }
        }

        private void MapColorMode_Changed(object sender, RoutedEventArgs e)
        {
            if (_isLoadingClusterSettings)
                return;

            Properties.Settings.Default.MapBlackWhite = RB_MapColor_BW.IsChecked == true;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            var mainWindow = Application.Current.MainWindow as MainWindow;
            if (mainWindow != null)
            {
                mainWindow.UpdateMapColorMode();
            }
        }

        private void LoadClusterSettings()
        {
            if (CBX_ClusterActive == null || CBX_ClusterVisible == null)
                return;

            _isLoadingClusterSettings = true;
            try
            {
                CBX_ClusterActive.IsChecked = Properties.Settings.Default.ClusterActive;
                CBX_ClusterVisible.IsChecked = Properties.Settings.Default.ShowClusterWindowOption;
                UpdateClusterVisibleState();
            }
            finally
            {
                _isLoadingClusterSettings = false;
            }
        }

        private void ClusterActive_Changed(object sender, RoutedEventArgs e)
        {
            if (CBX_ClusterActive == null || _isLoadingClusterSettings)
                return;

            bool isActive = CBX_ClusterActive.IsChecked == true;
            Properties.Settings.Default.ClusterActive = isActive;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            UpdateClusterVisibleState();

            var optionsWindow = Window.GetWindow(this);

            // Building the cluster window and starting its WebSocket is heavy work. Running it inline
            // here freezes the checkbox and lets the new cluster window steal focus, so the Options
            // window appears to "close". Defer the whole thing to a background dispatcher pass: the
            // checkbox updates instantly, and we re-activate the Options window afterwards so it stays
            // on top until the user closes it themselves.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var mainWindow = Application.Current.MainWindow as MainWindow;
                if (mainWindow != null)
                {
                    mainWindow.HandleClusterActiveChanged(isActive);
                }

                optionsWindow?.Activate();
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void ClusterVisible_Changed(object sender, RoutedEventArgs e)
        {
            if (CBX_ClusterVisible == null || _isLoadingClusterSettings)
                return;

            bool isVisible = CBX_ClusterVisible.IsChecked == true;
            Properties.Settings.Default.ShowClusterWindowOption = isVisible;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            var mainWindow = Application.Current.MainWindow as MainWindow;
            if (mainWindow != null)
            {
                mainWindow.HandleClusterVisibilityChanged(isVisible);
            }
        }

        private void UpdateClusterVisibleState()
        {
            if (CBX_ClusterActive == null || CBX_ClusterVisible == null)
                return;

            bool isActive = CBX_ClusterActive.IsChecked == true;

            CBX_ClusterVisible.IsEnabled = isActive;
            CBX_ClusterVisible.Opacity = isActive ? 1.0 : 0.5;
        }

        /// <summary>
        /// Refreshes cluster settings checkboxes from current settings values.
        /// Call this when settings are changed externally (e.g., from View menu).
        /// </summary>
        public void RefreshClusterSettings()
        {
            LoadClusterSettings();
        }

    }
}
