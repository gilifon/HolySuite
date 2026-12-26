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
    // The Undo button of the cluster window: going back to the frequency and mode the radio had before a
    // spot was clicked.
    public partial class MainWindow
    {
        private Button BuildClusterUndoButton()
        {
            var bitmapImage = new BitmapImage();
            bitmapImage.BeginInit();
            bitmapImage.UriSource = new Uri("pack://application:,,,/Images/UNDO_Icon.png");
            bitmapImage.DecodePixelWidth = 24;
            bitmapImage.DecodePixelHeight = 24;
            bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
            bitmapImage.EndInit();
            bitmapImage.Freeze();

            var undoIcon = new Image
            {
                Source = bitmapImage,
                Width = 24,
                Height = 24,
                Stretch = Stretch.Uniform,
                SnapsToDevicePixels = true
            };
            RenderOptions.SetBitmapScalingMode(undoIcon, BitmapScalingMode.HighQuality);

            var undoCountText = new TextBlock
            {
                Text = string.Empty,
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.Black,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
                TextAlignment = TextAlignment.Center,
                IsHitTestVisible = false
            };
            clusterUndoCountText = undoCountText;

            var undoContentGrid = new Grid();
            undoContentGrid.Children.Add(undoIcon);
            undoContentGrid.Children.Add(undoCountText);

            var undoButton = new Button
            {
                Width = 32,
                Height = 32,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Click to undo last spot tune • Hold to clear all",
                Margin = new Thickness(0, 0, 0, 8),
                IsEnabled = false,
                Opacity = 1.0,
                Content = undoContentGrid
            };
            // Opt out of the app-wide themed Button style (added for dark mode) whose Padding="12,5"
            // template squeezes/clips this 24px icon. Use the default template like before dark mode.
            undoButton.Style = null;

            // THE TOOLTIP HAS TO WORK WHILE THE BUTTON IS GREY. This button starts disabled and only
            // wakes up once there is a tune to undo, and WPF shows no tooltip on a disabled control -
            // so the one moment the operator asks "what is this greyed-out arrow for?" was the one
            // moment nothing answered.
            ToolTipService.SetShowOnDisabled(undoButton, true);

            return undoButton;
        }

        private void CaptureClusterUndoState()
        {
            string frequencyText = (TB_Frequency.Text ?? string.Empty).Trim();
            string modeText = (CB_Mode.Text ?? string.Empty).Trim().ToUpperInvariant();
            string dxCallsignText = (TB_DXCallsign.Text ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(frequencyText) || string.IsNullOrWhiteSpace(modeText))
            {
                return;
            }

            if (clusterUndoStates.Count > 0)
            {
                var last = clusterUndoStates.Peek();
                if (string.Equals(last.FrequencyText, frequencyText, StringComparison.Ordinal)
                    && string.Equals(last.ModeText, modeText, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(last.DxCallsignText, dxCallsignText, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            clusterUndoStates.Push((frequencyText, modeText, dxCallsignText));
            UpdateRadioUndoButtons();
            PulseUndoIcon();   // make the main-GUI icon appear/jump too, so a cluster undo isn't missed
        }

        // Long-press support for the cluster undo button: holding it ~700 ms clears the whole cluster
        // undo stack at once (mirrors the log-radio undo icon).
        private System.Windows.Threading.DispatcherTimer _clusterUndoResetTimer;
        private bool _clusterUndoResetFired;

        private void ClusterUndoButton_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            _clusterUndoResetFired = false;
            if (clusterUndoStates.Count == 0) return;

            if (_clusterUndoResetTimer == null)
            {
                _clusterUndoResetTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(700)
                };
                _clusterUndoResetTimer.Tick += (s, ev) =>
                {
                    _clusterUndoResetTimer.Stop();
                    _clusterUndoResetFired = true;   // suppress the upcoming Click (single undo)
                    ResetClusterUndo();
                };
            }
            _clusterUndoResetTimer.Start();
        }

        private void ClusterUndoButton_PreviewMouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            _clusterUndoResetTimer?.Stop();
        }

        private void ClusterUndoButton_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _clusterUndoResetTimer?.Stop();
        }

        // Clears the entire shared undo history (the "reset" action triggered by a long press on the
        // cluster button). Refreshes both controls since the list is shared.
        private void ResetClusterUndo()
        {
            if (clusterUndoStates.Count == 0) return;
            clusterUndoStates.Clear();
            UpdateRadioUndoButtons();
        }

        private void ClusterUndoButton_RightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (clusterUndoStates.Count == 0) return;
            e.Handled = true;

            var resetBtn = new Button
            {
                Content = "Reset undo list",
                Padding = new Thickness(14, 7, 14, 7),
                FontSize = 13,
                Cursor = Cursors.Hand,
                // Dark red instead of the old light pink: this button never set its own Foreground, so
                // it picks up the app-wide Button style's theme text color, which is white in dark mode
                // -- white-on-light-pink was nearly unreadable. Foreground is now explicit (not
                // theme-driven) so it stays readable in both light and dark mode against this background.
                Background = new SolidColorBrush(Color.FromRgb(0x8B, 0x22, 0x22)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0x73, 0x73)),
                BorderThickness = new Thickness(1)
            };

            var popup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = clusterUndoButton,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true,
                Child = new Border
                {
                    Background = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0xAA, 0xAA, 0xAA)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6),
                    Child = resetBtn
                }
            };

            resetBtn.Click += (s, ev) =>
            {
                popup.IsOpen = false;
                ResetClusterUndo();
            };

            popup.PreviewKeyDown += (s, ev) =>
            {
                if (ev.Key == System.Windows.Input.Key.Escape)
                {
                    popup.IsOpen = false;
                    ev.Handled = true;
                }
            };

            popup.IsOpen = true;
        }

        private async void ClusterUndoButton_Click(object sender, RoutedEventArgs e)
        {
            // async void: guard the whole body so an exception can't crash the app.
            try
            {
                // If a long press just cleared the stack, swallow this click so it doesn't also undo.
                if (_clusterUndoResetFired)
                {
                    _clusterUndoResetFired = false;
                    return;
                }

                if (clusterUndoStates.Count == 0)
                {
                    return;
                }

                var undoState = clusterUndoStates.Pop();
                UpdateRadioUndoButtons();

                string freqText = undoState.FrequencyText;
                string modeText = undoState.ModeText;
                string dxCallsignText = undoState.DxCallsignText;

                if (!double.TryParse(freqText, NumberStyles.Float, CultureInfo.InvariantCulture, out double freqMhz) || freqMhz <= 0)
                {
                    return;
                }

                TB_Frequency.Text = freqMhz.ToString("0.0###", CultureInfo.InvariantCulture);
                SelectLoggerMode(modeText);
                // Restored callsign is a complete call, not typing — don't pop the suggestions dropdown.
                suppressNextCallsignSuggestions = true;
                TB_DXCallsign.Text = dxCallsignText;

                if (Properties.Settings.Default.EnableOmniRigCAT && Rig != null && Rig.Status == OmniRig.RigStatusX.ST_ONLINE)
                {
                    long freqHz = (long)Math.Round(freqMhz * 1000000.0, MidpointRounding.AwayFromZero);
                    int? rigMode = MapClusterModeToRigMode(modeText, freqMhz);
                    var modeToSend = (OmniRig.RigParamX)(rigMode ?? PM_DIG_U);
                    await TryTuneRigFrequencyAsync(freqHz, modeToSend);
                }
            }
            catch (Exception ex)
            {
                // NEVER CRASH THE APP FROM THE UNDO BUTTON - but never fail in silence
                // either. What is being undone here is a change to the RADIO; if it does
                // not happen, the rig is left where it was and the screen says otherwise.
                Log.Warn("Radio undo failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // Both undo controls reflect the one shared history, so every push/pop/clear refreshes both:
        // the main-GUI icon (visible only when non-empty) and the cluster title-bar button (a no-op
        // when the cluster window is closed).
        private void UpdateRadioUndoButtons()
        {
            UpdateLogRadioUndoButtonState();
            UpdateClusterUndoButtonState();
        }

        private void UpdateClusterUndoButtonState()
        {
            if (clusterUndoButton == null)
            {
                return;
            }

            bool hasUndo = clusterUndoStates.Count > 0;
            clusterUndoButton.IsEnabled = hasUndo;
            clusterUndoButton.Opacity = 1.0;   // full opacity so the icon's white background stays truly white

            if (clusterUndoCountText != null)
            {
                clusterUndoCountText.Text = hasUndo ? clusterUndoStates.Count.ToString(CultureInfo.InvariantCulture) : string.Empty;
            }
        }
    }
}
