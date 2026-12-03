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
    // Double click and the right-click menu on a spot.
    public partial class MainWindow
    {
        private void ClusterSpotsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var selectedSpot = ClusterSpotFromEventSource(e.OriginalSource as DependencyObject, sender as DataGrid);
            if (selectedSpot == null)
            {
                return;
            }

            TuneToClusterSpot(selectedSpot);
        }

        // Which spot is under the mouse. The cell's DataContext is the direct answer; the walk up to
        // the row covers a click that landed on padding between cells, and the grid's selection is the
        // last resort. Shared by the double-click (tune to it) and the right-click (menu about it), so
        // both agree on which row was meant.
        private ClusterSpotViewItem ClusterSpotFromEventSource(DependencyObject source, DataGrid grid)
        {
            DataGridCell cell = FindVisualParent<DataGridCell>(source);
            if (cell != null)
            {
                var fromCell = cell.DataContext as ClusterSpotViewItem;
                if (fromCell != null) return fromCell;
            }

            while (source != null && !(source is DataGridRow))
            {
                source = VisualTreeHelper.GetParent(source);
            }

            var row = source as DataGridRow;
            return row?.Item as ClusterSpotViewItem ?? grid?.SelectedItem as ClusterSpotViewItem;
        }

        // RIGHT-CLICK ON A SPOT. One menu, one item for now: put this station on the Try Again list.
        // Handled (and the event stopped) only when a spot was actually hit - a right-click on the
        // header or on empty space below the last row must keep doing whatever it did before.
        private void ClusterSpotsGrid_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            var grid = sender as DataGrid;
            if (grid == null) return;

            var spot = ClusterSpotFromEventSource(e.OriginalSource as DependencyObject, grid);
            if (spot == null) return;

            try
            {
                var menu = BuildClusterSpotContextMenu(spot);
                if (menu == null) return;

                // THE MENU MUST NOT COVER THE SPOT IT IS ABOUT. Opening at the mouse point - which is
                // what a context menu does by default - put the card straight over the row that had
                // just been right-clicked, so the callsign, frequency and mode being acted on were
                // hidden at the moment of deciding. The card names the station at the top, but the
                // operator still wants to see the row itself: whether it is a new country, whether it
                // is a LoTW user, what the comment says.
                //
                // So it sits ABOVE THE ROW. Above rather than below because the cluster grows downwards
                // from the top: a card hanging below would cover the rows the operator is working
                // through next, while the space above holds spots he has already passed over. Placement
                // is measured against the row, not the grid. WPF still turns it the other way up by
                // itself if the row is near the top of the screen with no room above - the row stays
                // uncovered either way, which is the point.
                var row = FindVisualParent<DataGridRow>(e.OriginalSource as DependencyObject);
                if (row != null)
                {
                    menu.PlacementTarget = row;
                    menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;

                    // ALWAYS THE SAME PLACE ACROSS, a few pixels in from the left edge of the table.
                    // Top placement already lines the card up with the row's left edge, and the row is
                    // as wide as the table, so a fixed 8 is 8px from the table's edge on every spot.
                    //
                    // It used to be offset by the pointer's own position, to keep the card under the
                    // hand. That made the card land somewhere different on every right-click, so there
                    // was nowhere to learn to look and the eye had to hunt for it each time. A card
                    // that is always in the same place is read faster than one that follows the mouse.
                    menu.HorizontalOffset = 8;

                    // AND A LITTLE HIGHER STILL. With Top placement the card's bottom edge lands exactly
                    // on the row's top edge, which leaves them touching - the card looks like part of the
                    // row, and the row's own top border is lost under it. NEGATIVE, because the offset is
                    // measured in screen coordinates where down is positive, so up is below zero.
                    menu.VerticalOffset = -10;
                }
                else
                {
                    menu.PlacementTarget = grid;
                }

                menu.IsOpen = true;
                e.Handled = true;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE MENU. Light green, the Try Again colour - the styles live in Themes/Controls.xaml and are
        // shared with the Try Again window's own right-click menu, so the whole feature reads as one
        // thing. NOT the log's white-and-blue menu resources: those belong to the log.
        private ContextMenu BuildClusterSpotContextMenu(ClusterSpotViewItem spot)
        {
            var menu = new ContextMenu { Style = (Style)FindResource("HolyCtxMenu") };
            var darkGreen = (Brush)new SolidColorBrush(Color.FromRgb(0x1B, 0x5E, 0x20));

            // Which spot this menu is about, spelled out. A cluster list scrolls under the pointer as
            // new spots arrive, and a menu that does not name its station leaves the operator guessing
            // whether he right-clicked the row he was aiming at.
            //
            // FLAG, CALLSIGN, FREQUENCY, MODE - each carrying the same meaning in colour that it carries
            // in the table behind the card, so the line is read the same way the row is: the flag says
            // the country at a glance, the frequency is its band's colour, and the mode is red for CW
            // and blue for SSB.
            //
            // The colours are spelled out here rather than taken from the spot's own ModeForeground.
            // That property falls back to the theme's TextBrush for anything that is not CW or SSB, and
            // TextBrush is a LIGHT colour in the dark schemes - which on this light green card would be
            // a line of text nobody could read. The band brushes are fixed colours and are safe as they
            // are. Same reasoning as the rest of this window's palette.
            string call = (spot.DXCallsign ?? string.Empty).Trim().ToUpperInvariant();
            string freq = (spot.FreqDisplayText ?? spot.FreqText ?? string.Empty).Trim();
            string mode = (spot.Mode ?? string.Empty).Trim().ToUpperInvariant();

            // ONE LINE: flag, callsign, frequency, mode.
            //
            // It is wrapped in a MenuItem of our own carrying HolyCtxTitle, and that is not decoration.
            // Handing a bare panel to ContextMenu.Items makes WPF wrap it in a DEFAULT MenuItem, which
            // reserves an icon column, a shortcut-text column and a submenu arrow that this line will
            // never use - measured, 66px of empty structure around a 90px title. Worse, the items panel
            // stretches every row to the widest, so that invisible 66px set the width of the whole card
            // and of the button underneath it. HolyCtxTitle is a Border and the content, nothing else.
            var titleContent = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(3, 2, 3, 4)
            };

            if (!string.IsNullOrWhiteSpace(spot.FlagPath))
            {
                try
                {
                    titleContent.Children.Add(new System.Windows.Controls.Image
                    {
                        Source = new System.Windows.Media.Imaging.BitmapImage(new Uri(spot.FlagPath)),
                        Width = 24,
                        Height = 16,
                        Stretch = Stretch.Uniform,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 5, 0)
                    });
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }

            titleContent.Children.Add(MenuTitlePart(call, darkGreen, 0));
            if (freq.Length > 0)
                titleContent.Children.Add(MenuTitlePart(freq, GetBandBrush((spot.BandText ?? string.Empty).Trim()), 6));
            if (mode.Length > 0)
                titleContent.Children.Add(MenuTitlePart(mode, MenuModeBrush(mode), 6));

            menu.Items.Add(new MenuItem
            {
                Header = titleContent,
                Style = (Style)FindResource("HolyCtxTitle")
            });
            menu.Items.Add(new Separator { Style = (Style)FindResource("HolyCtxSep") });

            var tryAgain = new MenuItem
            {
                Header = "Copy into Try Again",
                Style = (Style)FindResource("HolyCtxItemGo"),
                // A RIGHT ARROW, to the RIGHT of the words: the line reads "Copy into Try Again" and
                // then points at where it is going. What was there first was the pair of circular
                // arrows out of the icon font - the mark this program uses for Undo and for a refresh,
                // which is the opposite of the feeling wanted for something being pushed somewhere.
                //
                // DRAWN, not typed. It began as the text arrow U+2192, which was too thin to see at
                // this size, and a font's arrow cannot be made thicker - only bigger, which would have
                // widened the card. A shape can: this one is a 3px shaft into a 9px head inside the
                // same 13x12 box the character occupied, so it is far heavier at exactly the same size.
                // Drawing it also settles the question of whether a given font has the glyph at all.
                //
                // The fill FOLLOWS THE ITEM'S Foreground, which a shape does not inherit the way text
                // does - hence the binding. Without it the arrow would stay dark when the row lights up
                // dark green, and disappear into it.
                Icon = MakeRightArrow(),
                ToolTip = "Put this station on the Try Again list, to come back to later"
            };
            tryAgain.Click += (s, args) => CopySpotIntoTryAgain(spot);
            menu.Items.Add(tryAgain);

            // AND STRAIGHT ONTO THE ALERTS LIST. Typing a callsign into the Alerts window is the long
            // way round when the station is already under the pointer. The row is framed in purple the
            // moment this is pressed, which is the answer that it worked.
            var toAlerts = new MenuItem
            {
                Header = "Copy to Alert",
                // Blue, not the Try Again green: a different list, said with a different colour. Its
                // words sit at the left, under the callsign on the title line, and its mark is the
                // alerts bell itself rather than an arrow.
                Style = (Style)FindResource("HolyCtxItemAlert"),
                Icon = MakeAlertBell(20),
                ToolTip = "Put this callsign on the Alerts list, so a spot for it rings and stands out"
            };
            toAlerts.Click += (s, args) => AddCallsignToClusterAlerts(spot.DXCallsign);
            menu.Items.Add(toAlerts);

            return menu;
        }

        // One callsign onto the watch list, from wherever it is offered. Already on it -> nothing
        // happens and nothing is said: the row is framed in purple either way, which is the answer.
        internal void AddCallsignToClusterAlerts(string callsign)
        {
            string call = (callsign ?? string.Empty).Trim().ToUpperInvariant();
            if (call.Length == 0) return;

            var list = GetClusterAlertCallsigns();
            if (!list.Any(c => string.Equals(c, call, StringComparison.OrdinalIgnoreCase)))
                list.Add(call);

            SetClusterAlertCallsigns(list);   // saves, re-marks every spot, refreshes the table

            // The Alerts window, if it is open, is showing a list that has just changed under it.
            if (clusterAlertsWindow != null)
                clusterAlertsWindow.ReloadFromSettings();
        }

        // One coloured word of the menu's title line.
        private static TextBlock MenuTitlePart(string text, Brush colour, double leftGap)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = colour,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(leftGap, 0, 0, 0)
            };
        }

        // The mode's colour for the menu title: the cluster's own rule - red for CW, blue for SSB -
        // but with a FIXED dark for everything else instead of the theme's TextBrush. The card is light
        // green whatever colour scheme is running, and TextBrush goes light in the dark schemes.
        private static Brush MenuModeBrush(string mode)
        {
            if (mode == "CW") return Brushes.Red;
            if (mode == "SSB") return new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0));
            return new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
        }

        // The solid right arrow the "Copy into Try Again" button carries. 13 wide by 12 high - the same
        // box a text arrow filled - but a 3px shaft and a 9px head instead of a hairline.
        private static UIElement MakeRightArrow()
        {
            var arrow = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 0,4.5 L 7.5,4.5 L 7.5,1.5 L 13,6 L 7.5,10.5 L 7.5,7.5 L 0,7.5 Z"),
                Width = 13,
                Height = 12,
                Stretch = Stretch.Fill,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            // Follow the menu item's own text colour, so the arrow goes white with the words when the
            // row is highlighted. A Path has no inherited Foreground of its own.
            arrow.SetBinding(System.Windows.Shapes.Shape.FillProperty,
                new System.Windows.Data.Binding("Foreground")
                {
                    RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor)
                    {
                        AncestorType = typeof(MenuItem)
                    }
                });

            return arrow;
        }
    }
}
