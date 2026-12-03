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
    // Sending a spot to the DX cluster.
    public partial class MainWindow
    {
        private void SpotButton_Click(object sender, RoutedEventArgs e)
        {
            Window dialog = BuildSpotDialog();
            dialog.Owner = this;
            dialog.ShowDialog();
        }

        // HOW RECENT A CONTACT HAS TO BE BEFORE IT CAN BE SPOTTED. A spot is a claim about the present
        // tense - "this station is on this frequency" - so a contact from an hour ago is not evidence of
        // anything. One number, used by both ways in: the log row's Spot menu and the F3 window.
        internal const int SpotFreshnessMinutes = 5;

        // Minutes since the contact was logged, or null when the stored date/time cannot be read.
        // The log keeps them as yyyyMMdd and HHmmss in UTC, which is what the clock at the top shows.
        private static double? MinutesSinceQso(QSO qso)
        {
            if (qso == null) return null;

            string d = (qso.Date ?? string.Empty).Trim();
            string t = (qso.Time ?? string.Empty).Trim();
            if (d.Length != 8) return null;
            if (t.Length == 4) t += "00";        // some records carry only HHmm
            if (t.Length != 6) return null;

            DateTime when;
            if (!DateTime.TryParseExact(d + t, "yyyyMMddHHmmss",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal |
                    System.Globalization.DateTimeStyles.AdjustToUniversal, out when))
                return null;

            double minutes = (DateTime.UtcNow - when).TotalMinutes;
            return minutes < 0 ? 0 : minutes;    // a contact logged this second may round into the future
        }

        private static bool IsFreshEnoughToSpot(QSO qso)
        {
            double? age = MinutesSinceQso(qso);
            return age.HasValue && age.Value <= SpotFreshnessMinutes;
        }

        private Window BuildSpotDialog(string presetCallsign = null, string presetFrequency = null)
        {
            bool hasPreset = !string.IsNullOrWhiteSpace(presetCallsign);
            Window dialog = new Window
            {
                Title = "Spot",
                Width = 420,
                Height = 265,
                MinWidth = 420,
                MinHeight = 265,
                MaxWidth = 420,
                MaxHeight = 265,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                Icon = Icon
            };

            Grid grid = new Grid { Margin = new Thickness(12) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            AddSpotDialogLabel(grid, "My Callsign", 0, new Thickness(0));
            TextBox myCallsignTextBox = AddSpotDialogTextBox(grid, TB_MyCallsign.Text, 0, true, new Thickness(0));
            myCallsignTextBox.IsTabStop = false;
            myCallsignTextBox.Focusable = false;

            // WHAT IS THIS WINDOW ABOUT? Three situations, and the window has to be right about which:
            //   * the last contact is stale (older than SpotFreshnessMinutes) - it is no longer evidence
            //     that anybody is on any frequency, so it is not offered at all. Whatever is in the DX
            //     box, on the radio's frequency.
            //   * the last contact is recent and the DX box is empty or holds that same station - one
            //     obvious answer, filled in with that contact's own frequency.
            //   * the last contact is recent AND the DX box holds someone ELSE - two honest answers and
            //     no way to tell which the operator means. The window asks, and sends nothing until it
            //     is told (see the two buttons below).
            QSO lastQso = LastQSO;
            bool lastIsFresh = !hasPreset && IsFreshEnoughToSpot(lastQso);
            string dxBoxCall = (TB_DXCallsign != null ? (TB_DXCallsign.Text ?? string.Empty) : string.Empty).Trim();
            bool mustChoose = lastIsFresh
                              && dxBoxCall.Length > 0
                              && !CallsignIdentity.Same(dxBoxCall, lastQso.DXCall);

            string defaultSpottedCallsign;
            string defaultFrequencyValue;
            if (hasPreset)
            {
                defaultSpottedCallsign = presetCallsign;
                defaultFrequencyValue = presetFrequency ?? string.Empty;
            }
            else if (mustChoose)
            {
                defaultSpottedCallsign = string.Empty;   // filled by whichever button is pressed
                defaultFrequencyValue = string.Empty;
            }
            else if (lastIsFresh)
            {
                // The station just worked, at the frequency it was worked on.
                defaultSpottedCallsign = lastQso.DXCall ?? string.Empty;
                defaultFrequencyValue = lastQso.Freq ?? string.Empty;
            }
            else
            {
                // Nothing recent to offer: whatever is being typed, where the radio actually is.
                defaultSpottedCallsign = dxBoxCall;
                defaultFrequencyValue = TB_Frequency.Text;
            }

            AddSpotDialogLabel(grid, "Spotted Callsign", 1, new Thickness(0, 8, 0, 0));
            TextBox spottedCallsignTextBox = AddSpotDialogTextBox(grid, defaultSpottedCallsign, 1, false, new Thickness(0, 8, 0, 0));

            AddSpotDialogLabel(grid, "Frequency MHz", 2, new Thickness(0, 8, 0, 0));
            TextBox frequencyTextBox = AddSpotDialogTextBox(grid, defaultFrequencyValue, 2, false, new Thickness(0, 8, 0, 0));

            AddSpotDialogLabel(grid, "Comment", 3, new Thickness(0, 8, 0, 0), VerticalAlignment.Top);
            TextBox commentTextBox = AddSpotDialogTextBox(grid, string.Empty, 3, false, new Thickness(0, 8, 0, 0));
            commentTextBox.MaxLength = 60;

            // WHICH STATION? Only when there are genuinely two answers. Each button says the callsign it
            // will spot rather than "Last Saved" / "New", because the operator is choosing between two
            // stations, not between two words. Until one is pressed the boxes stay empty and Send is
            // dead - there is no default here that would not sometimes be the wrong station.
            Button chooseLastButton = null;
            Button chooseDxBoxButton = null;
            if (mustChoose)
            {
                dialog.Height = 335;
                dialog.MinHeight = 335;
                dialog.MaxHeight = 335;

                var choosePanel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 10, 0, 0)
                };

                chooseLastButton = new Button
                {
                    Content = (lastQso.DXCall ?? string.Empty) + "  —  just worked",
                    Height = 32,
                    Padding = new Thickness(10, 0, 10, 0),
                    FontSize = 16,
                    Margin = new Thickness(0, 0, 10, 0)
                };
                chooseDxBoxButton = new Button
                {
                    Content = dxBoxCall + "  —  in the DX box",
                    Height = 32,
                    Padding = new Thickness(10, 0, 10, 0),
                    FontSize = 16
                };

                choosePanel.Children.Add(chooseLastButton);
                choosePanel.Children.Add(chooseDxBoxButton);
                Grid.SetRow(choosePanel, 4);
                Grid.SetColumn(choosePanel, 0);
                Grid.SetColumnSpan(choosePanel, 2);
                grid.Children.Add(choosePanel);
            }

            // Centred, and green once it will actually do something - the same green as Add (F1), so a
            // live Send looks the same everywhere in the program.
            Button sendButton = new Button
            {
                Content = "Send",
                Width = 110,
                Height = 32,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 12, 0, 0),
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                IsDefault = true,
                IsEnabled = false
            };

            bool isSendingSpot = false;
            bool choiceMade = !mustChoose;      // nothing to choose = already chosen
            Action updateSendButtonState = () =>
            {
                // A HALF-TYPED CALLSIGN IS NOT A CALLSIGN. "Not empty" was the only test, so a spot for
                // "4" - the first keystroke of 4Z5SL, caught while the operator was still typing - was
                // ready to be broadcast to every cluster in the world. It has to LOOK like a callsign,
                // by the same rule the rest of the program uses; and the frequency has to be a number,
                // for the same reason.
                string spotted = (spottedCallsignTextBox.Text ?? string.Empty).Trim();
                string freqText = (frequencyTextBox.Text ?? string.Empty).Trim();

                bool callIsReal = CallsignIdentity.LooksLikeCallsign(spotted);
                double freqMhz;
                bool freqIsReal = double.TryParse(freqText,
                                      System.Globalization.NumberStyles.Float,
                                      System.Globalization.CultureInfo.InvariantCulture, out freqMhz)
                                  && freqMhz > 0;

                sendButton.IsEnabled = !isSendingSpot && choiceMade && callIsReal && freqIsReal;

                sendButton.ToolTip =
                      !choiceMade ? "Choose which station you are spotting"
                    : !callIsReal ? (spotted.Length == 0 ? "Type the callsign you are spotting"
                                                         : "\"" + spotted + "\" is not a whole callsign")
                    : !freqIsReal ? "The frequency has to be a number in MHz"
                    : null;

                if (sendButton.IsEnabled)
                {
                    sendButton.Background = new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32));
                    sendButton.Foreground = Brushes.White;
                    sendButton.BorderBrush = new SolidColorBrush(Color.FromRgb(0x1B, 0x5E, 0x20));
                }
                else
                {
                    sendButton.ClearValue(Control.BackgroundProperty);
                    sendButton.ClearValue(Control.ForegroundProperty);
                    sendButton.ClearValue(Control.BorderBrushProperty);
                }
            };

            if (mustChoose)
            {
                chooseLastButton.Click += (s, args) =>
                {
                    spottedCallsignTextBox.Text = lastQso.DXCall ?? string.Empty;
                    frequencyTextBox.Text = lastQso.Freq ?? string.Empty;   // where that contact was made
                    choiceMade = true;
                    updateSendButtonState();
                };
                chooseDxBoxButton.Click += (s, args) =>
                {
                    spottedCallsignTextBox.Text = dxBoxCall;
                    frequencyTextBox.Text = TB_Frequency.Text;              // a station heard now, here
                    choiceMade = true;
                    updateSendButtonState();
                };
            }

            spottedCallsignTextBox.TextChanged += (s, args) => updateSendButtonState();
            frequencyTextBox.TextChanged += (s, args) => updateSendButtonState();
            updateSendButtonState();

            sendButton.Click += async (s, args) =>
            {
                if (isSendingSpot)
                {
                    return;
                }

                isSendingSpot = true;
                updateSendButtonState();
                dialog.Cursor = Cursors.Wait;

                try
                {
                    await SubmitSpotToClusterAsync(
                        myCallsignTextBox.Text,
                        spottedCallsignTextBox.Text,
                        frequencyTextBox.Text,
                        commentTextBox.Text);

                    await ShowTimedSpotSuccessWindowAsync(dialog);
                    dialog.Close();
                }
                catch (Exception ex)
                {
                    HolyMessageBox.ShowError(
                        "The spot was not sent.\n\n" + ex.Message + "\n\n"
                        + "The cluster may be busy or down. Nothing in your log changed.",
                        "Spot Failed", dialog);
                }
                finally
                {
                    isSendingSpot = false;
                    dialog.Cursor = null;
                    if (dialog.IsLoaded)
                    {
                        updateSendButtonState();
                    }
                }
            };
            // Centred on the WINDOW, not on the right-hand column: spanning both columns is what makes
            // "HorizontalAlignment.Center" mean the middle of the dialog. Always, in every case.
            Grid.SetRow(sendButton, 5);
            Grid.SetColumn(sendButton, 0);
            Grid.SetColumnSpan(sendButton, 2);
            grid.Children.Add(sendButton);

            dialog.Content = grid;
            dialog.KeyDown += (s, args) =>
            {
                if (args.Key == Key.Escape)
                {
                    dialog.Close();
                }
            };

            dialog.Loaded += (s, args) => commentTextBox.Focus();
            return dialog;
        }

        private static void AddSpotDialogLabel(Grid grid, string content, int row, Thickness margin, VerticalAlignment verticalAlignment = VerticalAlignment.Center)
        {
            Label label = new Label
            {
                Content = content,
                VerticalAlignment = verticalAlignment,
                FontSize = 16,
                Margin = margin
            };
            Grid.SetRow(label, row);
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);
        }

        private static TextBox AddSpotDialogTextBox(Grid grid, string text, int row, bool isReadOnly, Thickness margin)
        {
            TextBox textBox = new TextBox
            {
                Text = text ?? string.Empty,
                Height = 28,
                FontSize = 16,
                IsReadOnly = isReadOnly,
                Margin = margin,
                CharacterCasing = CharacterCasing.Upper,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(textBox, row);
            Grid.SetColumn(textBox, 1);
            grid.Children.Add(textBox);
            return textBox;
        }

        private static async Task ShowTimedSpotSuccessWindowAsync(Window owner)
        {
            Window successWindow = new Window
            {
                Title = "Spot",
                Width = 300,
                Height = 120,
                MinWidth = 300,
                MinHeight = 120,
                MaxWidth = 300,
                MaxHeight = 120,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                Owner = owner,
                Background = new SolidColorBrush(Color.FromRgb(0xD9, 0xF7, 0xD6)),
                Content = new Grid
                {
                    Margin = new Thickness(12),
                    Children =
                    {
                        new TextBlock
                        {
                            Text = "Spot sent successfully.",
                            FontSize = 18,
                            FontWeight = FontWeights.SemiBold,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center,
                            TextAlignment = TextAlignment.Center,
                            Foreground = Brushes.DarkGreen
                        }
                    }
                }
            };

            TaskCompletionSource<bool> closedTcs = new TaskCompletionSource<bool>();
            successWindow.Closed += (s, e) => closedTcs.TrySetResult(true);
            successWindow.Show();

            Task delayTask = Task.Delay(2000);
            Task completedTask = await Task.WhenAny(delayTask, closedTcs.Task);

            if (completedTask == delayTask && successWindow.IsVisible)
            {
                successWindow.Close();
                await closedTcs.Task;
            }
        }

        private static async Task ConnectWithTimeoutAsync(TcpClient client, string host, int port, int timeoutMs)
        {
            Task connectTask = client.ConnectAsync(host, port);
            Task completedTask = await Task.WhenAny(connectTask, Task.Delay(timeoutMs));

            if (completedTask != connectTask)
            {
                throw new TimeoutException();
            }

            await connectTask;
        }

        private static string BuildSpotDevelopmentDetails(string spotCommand, IList<string> clusterLines)
        {
            StringBuilder builder = new StringBuilder();
            builder.AppendLine();
            builder.AppendLine();
            builder.AppendLine("Development details:");
            builder.Append("Sent command: ");
            builder.AppendLine(string.IsNullOrWhiteSpace(spotCommand) ? "(not sent)" : spotCommand);
            builder.AppendLine("Cluster reply:");

            if (clusterLines == null || clusterLines.Count == 0)
            {
                builder.AppendLine("(no lines received)");
            }
            else
            {
                foreach (string line in clusterLines.Skip(Math.Max(0, clusterLines.Count - 12)))
                {
                    builder.AppendLine(line);
                }
            }

            return builder.ToString();
        }

        private static bool IsSpotConfirmationLine(string line, string spotterCallsign, string dxCallsign, double expectedFrequencyKhz)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return false;
            }

            Match match = Regex.Match(
                line,
                @"DX de\s*(?<spotter>[A-Z0-9/\-]+):\s*(?<freq>[0-9]+(?:\.[0-9]+)?)\s*(?<dx>[A-Z0-9/\-]+)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            if (!match.Success)
            {
                return false;
            }

            if (!string.Equals(match.Groups["spotter"].Value, spotterCallsign, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.Equals(match.Groups["dx"].Value, dxCallsign, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            double confirmedFrequencyKhz;
            if (!double.TryParse(match.Groups["freq"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out confirmedFrequencyKhz))
            {
                return true;
            }

            return Math.Abs(confirmedFrequencyKhz - expectedFrequencyKhz) <= 1.0;
        }

        private static async Task<string> ReadLineWithTimeoutAsync(StreamReader reader, int timeoutMs)
        {
            Task<string> readTask = reader.ReadLineAsync();
            Task completedTask = await Task.WhenAny(readTask, Task.Delay(timeoutMs));

            if (completedTask != readTask)
            {
                throw new TimeoutException();
            }

            return await readTask;
        }
    }
}
