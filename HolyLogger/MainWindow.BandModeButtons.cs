using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Win32;
using System.Collections.Specialized;
using System.Threading;
using System.Net;
using System.Xml.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using DXCCManager;
using HolyParser;
using System.Diagnostics;
using System.Net.Cache;
using System.Globalization;
using Blue.Windows;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Windows.Documents;
using System.Net.NetworkInformation;
using System.Windows.Media;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Windows.Controls.Primitives;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using System.Data.SQLite;

namespace HolyLogger
{
    // The band and mode buttons.
    public partial class MainWindow
    {
        // The tick and its label are one control to the operator, so the tooltip goes on the pair (the
        // panel this returns) rather than on the 15px box alone.
        private StackPanel BuildModeCheckBox(string mode, bool isChecked)
        {
            var modeText = new TextBlock
            {
                Text = mode,
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                // Foreground inherited from the cluster window's themed TextElement.Foreground.
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(1,1,1,1)
            };

            var checkBox = new CheckBox
            {
                Width = 15,
                Height = 15,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                // top -1 (was 2): pulls the checkbox up 3px closer to its label above
                Margin = new Thickness(2, -1, 2, 2),
                Padding = new Thickness(4),
                IsChecked = isChecked,
                Tag = mode
            };

            bool isUpdating = false;

            checkBox.Checked += (s, e) =>
            {
                if (isUpdating) return;
                var enabledModes = GetEnabledClusterModes();
                if (!enabledModes.Contains(mode))
                {
                    enabledModes.Add(mode);
                    SaveEnabledClusterModes(enabledModes);
                    RefreshClusterVisibleSpots();
                }
            };

            checkBox.Unchecked += (s, e) =>
            {
                if (isUpdating) return;
                var enabledModes = GetEnabledClusterModes();
                if (enabledModes.Contains(mode))
                {
                    // Prevent unchecking the last selected mode
                    if (enabledModes.Count <= 1)
                    {
                        isUpdating = true;
                        checkBox.IsChecked = true;
                        isUpdating = false;
                        return;
                    }
                    enabledModes.Remove(mode);
                    SaveEnabledClusterModes(enabledModes);
                    RefreshClusterVisibleSpots();
                }
            };

            var modeIndicator = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                // 0.5 each side → 1px gap between modes (was 1+1 = 2px); reduced by 1px
                Margin = new Thickness(0.5, 0, 0.5, 0)
            };
            modeIndicator.Children.Add(modeText);
            modeIndicator.Children.Add(checkBox);
            modeIndicator.ToolTip = "Tick to show " + mode + " spots.";

            return modeIndicator;
        }

        // See BuildModeCheckBox for why the tooltip sits on the panel.
        private StackPanel BuildBandCheckBox(string band, Color color, bool isChecked)
        {
            var bandText = new TextBlock
            {
                Text = band,
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                // Foreground inherited from the cluster window's themed TextElement.Foreground.
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(1, 4, 1, 1)
            };

            var checkBox = new CheckBox
            {
                Width = 15,
                Height = 15,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 2, 2, 2),
                Padding = new Thickness(4),
                IsChecked = isChecked,
                Tag = band
            };

            // Custom template for the checkbox
            var checkBoxTemplate = new ControlTemplate(typeof(CheckBox));
            var templateFactory = new FrameworkElementFactory(typeof(Border));
            templateFactory.SetValue(Border.WidthProperty, 14.0);
            templateFactory.SetValue(Border.HeightProperty, 14.0);
            templateFactory.SetValue(Border.BackgroundProperty, new SolidColorBrush(color));
            templateFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            templateFactory.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            templateFactory.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Top);
            templateFactory.SetValue(Border.MarginProperty, new Thickness(0, -2, 0, 0));

            // Add checkmark (white text "✓")
            var checkMarkFactory = new FrameworkElementFactory(typeof(TextBlock));
            checkMarkFactory.SetValue(TextBlock.TextProperty, "✓");
            checkMarkFactory.SetValue(TextBlock.ForegroundProperty, Brushes.White);
            checkMarkFactory.SetValue(TextBlock.FontSizeProperty, 10.0);
            checkMarkFactory.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            checkMarkFactory.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            checkMarkFactory.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            checkMarkFactory.SetValue(TextBlock.MarginProperty, new Thickness(0, -1, 0, 0));
            checkMarkFactory.SetValue(TextBlock.VisibilityProperty, Visibility.Collapsed);
            checkMarkFactory.Name = "CheckMark";

            templateFactory.AppendChild(checkMarkFactory);
            checkBoxTemplate.VisualTree = templateFactory;

            // Add trigger to show checkmark when checked
            var trigger = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            trigger.Setters.Add(new Setter(TextBlock.VisibilityProperty, Visibility.Visible, "CheckMark"));
            checkBoxTemplate.Triggers.Add(trigger);

            checkBox.Template = checkBoxTemplate;

            // Handle checkbox changes
            checkBox.Checked += (s, e) =>
            {
                var enabledBands = GetEnabledClusterBands();
                if (!enabledBands.Contains(band))
                {
                    enabledBands.Add(band);
                    SaveEnabledClusterBands(enabledBands);
                    RefreshClusterVisibleSpots();
                }
            };

            checkBox.Unchecked += (s, e) =>
            {
                var enabledBands = GetEnabledClusterBands();
                if (enabledBands.Contains(band))
                {
                    // Prevent unchecking the last selected band
                    if (enabledBands.Count <= 1)
                    {
                        checkBox.IsChecked = true;
                        return;
                    }
                    enabledBands.Remove(band);
                    SaveEnabledClusterBands(enabledBands);
                    RefreshClusterVisibleSpots();
                }
            };

            var bandIndicator = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                // 1 each side → 2px gap between bands (was 2+2 = 4px); condensed by 2px.
                Margin = new Thickness(1, 0, 1, 0),
                Tag = band  // Store band name for right-click handler
            };
            // Wrap the checkbox in a cell so a circle can appear around it on hover.
            var checkBoxCell = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var hoverCircle = new System.Windows.Shapes.Ellipse
            {
                Width = 18,
                Height = 18,
                Stroke = new SolidColorBrush(color),
                StrokeThickness = 2.5,
                Fill = Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                // Nudge the circle up so it's centered on the checkbox (whose colored square sits
                // toward the top of its cell), instead of sitting slightly below it.
                Margin = new Thickness(0, -4, 0, 0),
                IsHitTestVisible = false,
                Visibility = Visibility.Hidden
            };
            checkBoxCell.Children.Add(hoverCircle);
            checkBoxCell.Children.Add(checkBox);

            // Spot count for this band, shown under the checkbox (dark blue). Updated on every
            // RefreshClusterVisibleSpots (new spot or "Last" change) via UpdateClusterBandSpotCounts.
            var bandSpotCountText = new TextBlock
            {
                Text = "0",
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center
            };
            clusterBandSpotCountTexts[band] = bandSpotCountText;

            // White number inside a red circular "coin" (pill for 2+ digits) under the checkbox.
            var bandSpotCountCoin = new Border
            {
                Background = Brushes.Red,
                CornerRadius = new CornerRadius(8),
                MinWidth = 16,
                Height = 16,
                Padding = new Thickness(3, 0, 3, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 0, 0),
                Child = bandSpotCountText
            };

            bandIndicator.Children.Add(bandText);
            bandIndicator.Children.Add(checkBoxCell);
            bandIndicator.Children.Add(bandSpotCountCoin);

            // A transparent background makes the whole cell a reliable hover target.
            bandIndicator.Background = Brushes.Transparent;

            // Hovering a band momentarily previews it: a circle appears around the checkbox and the
            // cluster table + map show ONLY this band's spots while the mouse is over it; leaving the
            // cell hides the circle and restores whatever was showing before.
            bandIndicator.MouseEnter += (s, e) =>
            {
                hoverCircle.Visibility = Visibility.Visible;
                EnterClusterBandHoverPreview(band);
            };
            bandIndicator.MouseLeave += (s, e) =>
            {
                // Only hide this checkbox's ring. The preview itself ends on the whole-row MouseLeave
                // (see BuildClusterBandSelectorPanel) so moving across checkboxes/gaps keeps it alive.
                hoverCircle.Visibility = Visibility.Hidden;
            };

            // Add right-click handler for color editing
            RightClickHint.Mark(bandIndicator);   // the menu pointer: it answers a right-click
            bandIndicator.MouseRightButtonDown += (s, e) =>
            {
                e.Handled = true;
                EditBandColor(band);
            };

            // "20 m", but "SHF" - the three microwave entries are names, not wavelengths, and "SHF m"
            // would be nonsense.
            bool isWavelength = band.Length > 0 && char.IsDigit(band[0]);
            bandIndicator.ToolTip = "Tick to show " + band + (isWavelength ? " m" : "")
                                  + " spots. The red number under it is how many that band has now."
                                  + "\nRight-click to change the band's colour.";

            return bandIndicator;
        }

        private void UpdateActiveBandButtonVisibility()
        {
            if (clusterBandFilterActiveBtn == null)
                return;

            string activeBand = TB_Band != null ? TB_Band.Text : string.Empty;
            bool bandIsValid = !string.IsNullOrWhiteSpace(activeBand);

            // The button and label are ALWAYS visible and always look like the other mode buttons — blue
            // when Active mode is selected, normal key-face otherwise (user 2026-07-12: never hidden and
            // never greyed; they used to vanish whenever the radio was outside a ham band, which read as
            // "the button was deleted").
            clusterBandFilterActiveBtn.Visibility = Visibility.Visible;
            clusterBandFilterActiveBtn.IsEnabled = true;
            clusterBandFilterActiveBtn.Opacity = 1.0;
            if (clusterActiveBandIndicatorText != null)
            {
                clusterActiveBandIndicatorText.Visibility = Visibility.Visible;
                clusterActiveBandIndicatorText.Opacity = 1.0;
            }

            string preferred = Properties.Settings.Default.ClusterPreferredBandMode ?? "PreSelected";
            string current = Properties.Settings.Default.ClusterBandFilterMode ?? "PreSelected";

            if (!bandIsValid)
            {
                // Band invalid: STAY in Active mode (user 2026-07-12). The button keeps its focus, the
                // label shows red "out of band", and the table is empty (the Active filter matches no
                // spot without a valid band) until the radio returns to a band. The old auto-fallback to
                // Selected silently changed the mode and flooded the (Live Scale) view with other bands'
                // spots. Just refresh so the empty view applies.
                if (string.Equals(current, "Active", StringComparison.OrdinalIgnoreCase))
                    RefreshClusterVisibleSpots();
            }
            else
            {
                // Band valid: restore Active if it is the user's persisted preference.
                // This also covers the case where the program was restarted while out of band.
                if (string.Equals(preferred, "Active", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(current, "Active", StringComparison.OrdinalIgnoreCase))
                {
                    ApplyClusterBandFilterMode("Active");
                }
            }
        }
    }
}
