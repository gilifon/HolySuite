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
    // The top part of the cluster window: legend, band and mode buttons, band filter, the gear and the
    // last-minutes box.
    public partial class MainWindow
    {
        private Grid BuildClusterHeaderPanel(Button undoButton)
        {
            // Four legend lines with an even 5px gap. New Country shares its line with its big
            // counter (its own TextBlock, kept right next to the text). The counter uses negative
            // vertical margins so its FontSize-22 glyph does NOT make that line taller than the rest.
            var legendPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                // Nudged up 5px (was -1) to make room for the extra "Unconfirmed" line without pushing
                // the rest of the header/table down.
                Margin = new Thickness(0, -6, 4, 0)
            };
            clusterLegendPanel = legendPanel;

            var newCountryCountText = new TextBlock
            {
                Text = "0",
                Foreground = ThemeManager.Brush("TextBrush"),   // 0 → theme text; turns red when new countries appear
                FontWeight = FontWeights.Bold,
                FontSize = 22,
                VerticalAlignment = VerticalAlignment.Center,
                // negative top/bottom keep this tall glyph from growing the New Country line
                Margin = new Thickness(4, -7, 0, -7)
            };
            clusterNewCountryCountText = newCountryCountText;

            var newCountryRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };
            newCountryRow.Children.Add(BuildClusterLegendItem(Brushes.Red, "New Entity", false, new Thickness(0, 0, 0, 0)));
            newCountryRow.Children.Add(newCountryCountText);
            legendPanel.Children.Add(newCountryRow);

            // "Unconfirmed" (worked but not confirmed on LoTW) sits directly below New Country, with its
            // own big counter, mirroring the New Country line. Amber to distinguish from red New Country.
            var unconfirmedCountText = new TextBlock
            {
                Text = "0",
                Foreground = ThemeManager.Brush("TextBrush"),   // 0 → theme text; turns amber when >0
                FontWeight = FontWeights.Bold,
                FontSize = 22,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, -7, 0, -7)   // negative top/bottom keep the tall glyph from growing the line
            };
            clusterUnconfirmedCountText = unconfirmedCountText;

            var unconfirmedRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 0, 0)
            };
            unconfirmedRow.Children.Add(BuildClusterLegendItem(new SolidColorBrush(Color.FromRgb(0xFF, 0x8C, 0x00)), "Unconfirmed", false, new Thickness(0, 0, 0, 0)));
            unconfirmedRow.Children.Add(unconfirmedCountText);
            legendPanel.Children.Add(unconfirmedRow);

            // Slightly tighter gaps (3 instead of 5) on the remaining lines so the new line barely moves
            // anything below the legend.
            legendPanel.Children.Add(BuildClusterLegendItem(new SolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xCC)), "Worked Before", false, new Thickness(0, 2, 0, 0)));
            legendPanel.Children.Add(BuildClusterLegendItem(CallsignLook.WorkedEntityInk, "Worked Entity", false, new Thickness(0, 2, 0, 0)));

            var onMyFreqLegend = BuildClusterLegendItem(new SolidColorBrush(Color.FromRgb(0x90, 0xEE, 0x90)), "On My Radio Freq", true, new Thickness(0, 2, 0, 0));
            onMyFreqLegend.HorizontalAlignment = HorizontalAlignment.Left;
            onMyFreqLegend.VerticalAlignment = VerticalAlignment.Top;
            clusterOnMyFreqLegendItem = onMyFreqLegend;
            legendPanel.Children.Add(onMyFreqLegend);

            var spotCountText = new TextBlock
            {
                Text = "0",
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x8C, 0x00)),
                FontWeight = FontWeights.Bold,
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center
            };
            clusterSpotCountText = spotCountText;

            // Colored band selector + undo icon: left-justified, on their own row ABOVE the legend
            // block (in the space freed by moving New Country down). No longer anchored to the right.
            var bandSelectorPanel = BuildClusterBandSelectorPanel();
            bandSelectorPanel.Margin = new Thickness(0, 0, 0, 0);
            bandSelectorPanel.HorizontalAlignment = HorizontalAlignment.Left;
            bandSelectorPanel.VerticalAlignment = VerticalAlignment.Center;
            clusterBandSelectorPanel = bandSelectorPanel;

            undoButton.VerticalAlignment = VerticalAlignment.Center;
            undoButton.HorizontalAlignment = HorizontalAlignment.Center;

            // "Latest" toggle sits directly UNDER the undo icon, at the per-band counter row level.
            var btnLatest = new Button
            {
                Content = "Latest",
                HorizontalAlignment = HorizontalAlignment.Center,
                // -3, not 2: the icon row above took five pixels of top margin to stop being trimmed,
                // and this gives them back so the button does not move at all.
                Margin = new Thickness(0, -3, 0, 0),
                Padding = new Thickness(6, 0, 6, 0),
                Style = MakeClusterBandFilterBtnStyle(clusterLatestPerCallsignOn),
                ToolTip = "Latest report per callsign: show only the newest spot for each callsign on each band, collapsing repeats. Off = every spot within the \"Last N min\" window."
            };
            clusterLatestBtn = btnLatest;
            btnLatest.Click += (s, e) => ToggleClusterLatestPerCallsign();

            // Undo icon on top (at the band-checkbox level), Latest toggle beneath it so it lands on
            // the per-band counter row. Top-aligned so the pair tracks the band cells, not the row center.
            undoButton.Margin = new Thickness(0, 0, 0, 0);   // was bottom 8; removed so Latest sits at the counter row

            // THE UNDO AND THE GEAR SIT SIDE BY SIDE, on one row, both centred against each other.
            // The gear was put at the end of the whole band row and came out wrong twice over: it
            // hung level with the TOP of the undo icon rather than with the icon itself - the two are
            // not the same height - and it stood a finger's width away, because the column it was
            // following is as wide as the "Latest" button under it, not as wide as the icon. On the
            // icon's own row it is beside the icon and level with it, which is what was asked for.
            undoButton.VerticalAlignment = VerticalAlignment.Center;

            // FIVE PIXELS DOWN, AND THE ROW STOPS BEING TRIMMED. The band row is lifted nine pixels
            // (see bandRow below) and the top of this row was being cut with it - visible on the undo
            // icon, and fatal to the gear's frame, whose top line simply never appeared. The row is
            // given those five back here rather than by lifting the band row less, which would move the
            // band checkboxes and the counters under them. "Latest" takes five off its own top margin,
            // so it - and the Alerts bell, which is measured from it - stay exactly where they were.
            var iconRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 5, 0, 0)
            };
            iconRow.Children.Add(undoButton);
            iconRow.Children.Add(BuildClusterGearButton());

            // "Latest" stays under the undo icon, where it has always been, rather than centring
            // itself under the pair and drifting to the right of it.
            btnLatest.HorizontalAlignment = HorizontalAlignment.Left;

            var undoColumn = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(2, 0, 0, 0)
            };
            undoColumn.Children.Add(iconRow);
            undoColumn.Children.Add(btnLatest);

            var bandRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                // top -9 moves the bands+labels up 9px; bottom is the gap below the per-band count
                // line before the legend.
                Margin = new Thickness(0, -9, 0, 6)
            };
            bandRow.Children.Add(bandSelectorPanel);
            bandRow.Children.Add(undoColumn);

            // Left block: band row on top, then the legend block (lines + counter) — both start at
            // the same left edge, so the bands are left-justified with the New Country legend.
            var leftColumnPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };
            leftColumnPanel.Children.Add(bandRow);

            // ONE FRAME ROUND THE FIVE LINES (user, 2026-12-05). Every line here says what a colour on
            // a callsign means, so they are one thing and a thin frame says so - the same dark blue and
            // rounded corners as the propagation frame, so the two read as a pair. The frame, not the
            // panel, is what the band-filter group measures its left edge from, or the group would sit
            // under the frame's right rim.
            var legendFrame = new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(4, 1, 5, 2),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                // AIR ABOVE THE RIM. The panel used to be lifted 6px to keep the header short, and a
                // frame lifted that far ran into the red spot counters above it. The lift is smaller
                // now and the height is taken back INSIDE instead: one pixel off each gap between the
                // legend lines (see the 2s below, which were 3s). The block ends where it did, and the
                // rim has clear space on every side.
                Margin = new Thickness(0, -5, 4, 0),
                Child = legendPanel
            };
            legendPanel.Margin = new Thickness(0, 0, 0, 0);   // the frame's padding does the spacing now
            clusterLegendPanel = legendFrame;
            leftColumnPanel.Children.Add(legendFrame);

            // Cap the header block to its container width so it (like the table) cannot force the
            // window to stay wide enough for the whole band row. Past the band row's natural width
            // the bands clip on the right, letting the window narrow further.
            var leftMaxBinding = new System.Windows.Data.Binding("ActualWidth")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor)
                {
                    AncestorType = typeof(Grid),
                    AncestorLevel = 1
                }
            };
            leftColumnPanel.SetBinding(FrameworkElement.MaxWidthProperty, leftMaxBinding);

            // Mode checkboxes are positioned on the header canvas (see
            // UpdateClusterActiveBandIndicatorPosition): same row as the Selected/All Bands buttons,
            // right-justified to the undo icon. Not added to the header grid.
            var modeSelectorPanel = BuildClusterModeSelectorPanel();
            modeSelectorPanel.Margin = new Thickness(0, 0, 0, 0);
            modeSelectorPanel.HorizontalAlignment = HorizontalAlignment.Left;
            modeSelectorPanel.VerticalAlignment = VerticalAlignment.Top;
            clusterModeSelectorPanel = modeSelectorPanel;

            // THE LETTERS START WHERE "LATEST" STARTS. Low enough that a window dragged narrow slides
            // the gear across the empty band above the A rather than into it, and no lower: 25 is the
            // icon row (32 high) plus the 2 above Latest, less the 9 the band row is nudged up by, so
            // the A and the Latest button share a top edge.
            var rightColumnPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 25, -12, 0)
            };

            // Three columns:
            //   0 = left block (band row + legend) -> Auto, left-justified, never clipped
            //   1 = spacer                         -> Star, the empty gap that shrinks on resize
            //   2 = mode selector                  -> Auto, stays on the right
            // The window's MinWidth (set in the Loaded handler below) stops the drag once the
            // spacer reaches zero, so the left block and mode selector always stay fully visible.
            var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 0) };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(leftColumnPanel, 0);
            Grid.SetColumn(rightColumnPanel, 2);
            headerGrid.Children.Add(leftColumnPanel);
            headerGrid.Children.Add(rightColumnPanel);

            // THE A / K / SFI BARS ARE PLACED FROM THE WINDOW'S OWN ORIGIN, and from nothing else.
            //
            // They were right-aligned in the third column, which tied them to the window's right edge,
            // and then to the "Last" dropdown, which tied them to a control that moves with the table's
            // columns. Both were wrong in the same way: the bars are a fixed part of the header's
            // picture, so their place is a measurement from the corner of the window and stays put.
            //
            // Spanning all three columns takes them out of the column measuring entirely - they neither
            // widen a column nor take room from the spacer. See MainWindow.Propagation.cs for what they
            // show: NOAA's numbers, with The Holy Cluster's own ranges and colours.
            var propagationBars = BuildPropagationBars();
            propagationBars.HorizontalAlignment = HorizontalAlignment.Left;
            propagationBars.VerticalAlignment = VerticalAlignment.Top;
            //  x and y: both from the header's left/top edge, which is the window's own inset away from
            //  its corner. Nothing else is consulted.
            propagationBars.Margin = new Thickness(ClusterPropagationBarsLeft, ClusterPropagationBarsTop, 0, 0);
            Grid.SetColumn(propagationBars, 0);
            Grid.SetColumnSpan(propagationBars, 3);
            headerGrid.Children.Add(propagationBars);

            // The header block and the table are both capped to their container, so neither forces
            // the window width. The window's only floor is its fixed MinWidth (set at creation).

            return headerGrid;
        }

        private StackPanel BuildClusterLegendTopRow()
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                // negative bottom absorbs the dead space the tall FontSize-22 counter adds below
                // the "New Country" text, so the gap to Worked Before matches the others (5px).
                Margin = new Thickness(0, 8, 0, -6)
            };
            row.Children.Add(BuildClusterLegendItem(Brushes.Red, "New Entity", false, new Thickness(0, 0, 6, 0)));

            var countText = new TextBlock
            {
                Text = "0",
                Foreground = Brushes.Black,   // starts at 0 → black; turns red when new countries appear
                FontWeight = FontWeights.Bold,
                FontSize = 22,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 18, 0)
            };
            clusterNewCountryCountText = countText;
            row.Children.Add(countText);

            return row;
        }

        // Said in two places - on the "Last" label and on the dropdown beside it - because they are two
        // controls and the operator will point at either one.
        private const string ClusterAgeFilterTip =
            "How old a spot may be and still be shown. Anything older drops off the list.";

        // A column-header style with a tooltip added. The header styles here are SHARED between columns
        // (Spotter and Country use the same one), so the tip cannot be set on the style itself: each
        // column that wants its own gets a style of its own, based on whichever it was already using.
        private static Style HeaderStyleWithTip(Style baseStyle, string tip)
        {
            var withTip = new Style(typeof(DataGridColumnHeader), baseStyle);
            withTip.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, tip));
            return withTip;
        }

        private StackPanel BuildClusterLegendItem(Brush color, string text, bool useTextBackground = false, Thickness? itemMargin = null)
        {
            var itemPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = itemMargin ?? new Thickness(0, 0, 0, 1)
            };

            var itemText = new TextBlock
            {
                Text = text,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Foreground = useTextBackground ? Brushes.Black : color,
                Background = useTextBackground ? color : Brushes.Transparent,
                Padding = useTextBackground ? new Thickness(3, 0, 3, 0) : new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            itemPanel.Children.Add(itemText);

            if (string.Equals(text, "New Entity", StringComparison.Ordinal))
            {
                clusterNewCountryLegendText = itemText;
            }

            // WHAT THE COLOUR MEANS, said in words. The legend is itself the explanation of the colours
            // in the list, but it explains them only to somebody who already knows what "unconfirmed"
            // is counting. Kept here, keyed on the line's own text, so all five read as one set rather
            // than being spread over five call sites.
            switch (text)
            {
                case "New Entity":
                    itemPanel.ToolTip = "Red: an entity you have never worked.";
                    break;
                case "Unconfirmed":
                    itemPanel.ToolTip = "Orange: you have worked the entity, but nobody has confirmed it.";
                    break;
                case "Worked Before":
                    itemPanel.ToolTip = "Blue: you have worked this callsign before.\nA red * after it: not on this band or not in this mode.";
                    break;
                case "Worked Entity":
                    itemPanel.ToolTip = "Green: you have worked this entity before, but not this station.";
                    break;
                case "On My Radio Freq":
                    itemPanel.ToolTip = "Green background: the spot is on the frequency your radio is tuned to now.";
                    break;
            }

            return itemPanel;
        }

        private StackPanel BuildClusterBandSelectorPanel()
        {
            clusterBandSpotCountTexts.Clear();   // rebuilt below for this window instance
            var enabledBands = GetEnabledClusterBands();
            var bandColors = GetBandColors();

            // Single horizontal row with ALL bands
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 0),
                // Transparent (not null) so the whole row — including the gaps between checkboxes — is a
                // hit-test target, and MouseLeave fires only when the mouse leaves the entire band group.
                Background = Brushes.Transparent
            };

            // End the hover preview only when the mouse leaves the WHOLE band row. Per-checkbox MouseLeave
            // must NOT end it (that fired in the gaps between checkboxes and briefly restored the station).
            row.MouseLeave += (s, e) => EndClusterBandHoverPreview();
            clusterBandRowPanel = row;   // the watchdog polls this to detect a MISSED MouseLeave

            // All bands in order from left to right: SHF, UHF, VHF, 4, 6, 10, 12, 15, 17, 20, 30, 40, 60, 80, 160
            string[] allBands = { "SHF", "UHF", "VHF", "4", "6", "10", "12", "15", "17", "20", "30", "40", "60", "80", "160" };

            foreach (string band in allBands)
            {
                string colorHex = bandColors.ContainsKey(band) ? bandColors[band] : "#FF6600";
                Color color;
                try { color = (Color)ColorConverter.ConvertFromString(colorHex); }
                catch { color = Colors.OrangeRed; }

                var bandCheckBox = BuildBandCheckBox(band, color, enabledBands.Contains(band));
                row.Children.Add(bandCheckBox);
            }

            return row;
        }

        private StackPanel BuildClusterModeSelectorPanel()
        {
            var enabledModes = GetEnabledClusterModes();

            // If no modes are enabled, enable all by default
            if (enabledModes.Count == 0)
            {
                enabledModes = new HashSet<string>(ClusterModeOptions, StringComparer.OrdinalIgnoreCase);
                SaveEnabledClusterModes(enabledModes);
            }

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(3, 3, 3, 3)
            };

            // Mode list in order: SSB, CW, FT8, DIGI, RTTY, FM, AM
            string[] allModes = { "SSB", "CW", "FT8", "DIGI", "RTTY", "FM", "AM" };

            foreach (string mode in allModes)
            {
                var modeCheckBox = BuildModeCheckBox(mode, enabledModes.Contains(mode));
                row.Children.Add(modeCheckBox);
            }

            return row;
        }

        private Style MakeClusterBandFilterBtnStyle(bool highlighted)
        {
            Color bgTop, bgBottom, fg, border, borderBottom;
            if (highlighted)
            {
                bgTop        = Color.FromRgb(0x4A, 0xA8, 0xFF);
                bgBottom     = Color.FromRgb(0x1E, 0x70, 0xCC);
                fg           = Colors.White;
                border       = Color.FromRgb(0x18, 0x60, 0xB0);
                borderBottom = Color.FromRgb(0x0E, 0x44, 0x88);
            }
            else
            {
                bgTop        = Color.FromRgb(0xF8, 0xF8, 0xF8);
                bgBottom     = Color.FromRgb(0xD0, 0xD0, 0xD0);
                fg           = Colors.Black;
                border       = Color.FromRgb(0xAA, 0xAA, 0xAA);
                borderBottom = Color.FromRgb(0x88, 0x88, 0x88);
            }

            // Build a ControlTemplate so we can apply CornerRadius
            var template = new ControlTemplate(typeof(Button));

            // Outer border ק gives the darker "bottom edge" of the key
            var outerBorderFactory = new FrameworkElementFactory(typeof(Border));
            outerBorderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            outerBorderFactory.SetValue(Border.BackgroundProperty, new SolidColorBrush(borderBottom));
            outerBorderFactory.SetValue(Border.PaddingProperty, new Thickness(0, 0, 0, 2)); // bottom shadow

            // Inner border ק the key face with gradient
            var innerBorderFactory = new FrameworkElementFactory(typeof(Border));
            innerBorderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            innerBorderFactory.SetValue(Border.BorderBrushProperty, new SolidColorBrush(border));
            innerBorderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            innerBorderFactory.SetValue(Border.BackgroundProperty, new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(bgTop,    0.0),
                    new GradientStop(bgBottom, 1.0)
                },
                new Point(0, 0), new Point(0, 1)));
            innerBorderFactory.SetValue(Border.PaddingProperty, new Thickness(4, 2, 4, 2));

            // Content presenter
            var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            cpFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cpFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);

            innerBorderFactory.AppendChild(cpFactory);
            outerBorderFactory.AppendChild(innerBorderFactory);
            template.VisualTree = outerBorderFactory;

            var st = new Style(typeof(Button));
            st.Setters.Add(new Setter(Button.TemplateProperty, template));
            st.Setters.Add(new Setter(Button.FontSizeProperty, 11.0));
            st.Setters.Add(new Setter(Button.ForegroundProperty, new SolidColorBrush(fg)));
            st.Setters.Add(new Setter(Button.MarginProperty, new Thickness(0, 1, 0, 1)));
            st.Setters.Add(new Setter(Button.CursorProperty, System.Windows.Input.Cursors.Hand));
            return st;
        }

        private StackPanel BuildClusterBandFilterPanel()
        {
            string currentFilterMode = Properties.Settings.Default.ClusterBandFilterMode ?? "PreSelected";
            bool isActiveModeNow = string.Equals(currentFilterMode, "Active", StringComparison.OrdinalIgnoreCase);

            var activeBandIndicator = new TextBlock
            {
                ToolTip = "The band your radio is on now. Red means the frequency is not inside a ham band.",
                Text = FormatClusterBandDisplay(TB_Band != null ? TB_Band.Text : string.Empty),
                Foreground = isActiveModeNow
                    ? new SolidColorBrush(Color.FromRgb(0, 190, 0))
                    : (Brush)new SolidColorBrush(Color.FromRgb(0xAA, 0xAA, 0xAA)),
                FontWeight = FontWeights.Bold,
                FontSize = 16,
                Margin = new Thickness(6, 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Visible
            };
            clusterActiveBandIndicatorText = activeBandIndicator;
            UpdateClusterActiveBandIndicatorText();   // band in green/gray, or red "out of band"

            var btnAllBands = new Button { Content = "All Bands", ToolTip = "Show spots from every band.", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 2, 2, 4), Style = MakeClusterBandFilterBtnStyle(string.Equals(currentFilterMode, "All", StringComparison.OrdinalIgnoreCase)) };
            var btnPreSelected = new Button { Content = "Selected", ToolTip = "Show only the bands ticked on the right.", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 2, 2, 4), Style = MakeClusterBandFilterBtnStyle(string.Equals(currentFilterMode, "PreSelected", StringComparison.OrdinalIgnoreCase)) };
            var btnActiveBand = new Button { Content = "Active Band", ToolTip = "Show only the band the radio is on now.", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 2, 2, 4), Style = MakeClusterBandFilterBtnStyle(string.Equals(currentFilterMode, "Active", StringComparison.OrdinalIgnoreCase)) };

            clusterBandFilterAllBtn = btnAllBands;
            clusterBandFilterPreSelectedBtn = btnPreSelected;
            clusterBandFilterActiveBtn = btnActiveBand;

            // Use a Grid with two fixed-height rows so the buttons are completely independent —
            // hiding Active Band never shifts Selected or All Bands regardless of when it happens.
            var grid = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });

            // Live Scale toggle: to the right of "All Bands", same key look as the band buttons;
            // highlighted (pressed) while engaged.
            var btnLiveScale = new Button
            {
                Content = "Live Scale",
                HorizontalAlignment = HorizontalAlignment.Left,
                // left margin 4 (same as Selected/All Bands) so its gap matches the others
                Margin = new Thickness(4, 2, 2, 4),
                Style = MakeClusterBandFilterBtnStyle(clusterLiveScaleOn),
                ToolTip = "Live frequency scale: the list scrolls so your current radio frequency stays on the center line, so you can see at a glance which way to turn the knob to reach a spot. Turns on Active band + frequency sort."
            };
            clusterLiveScaleBtn = btnLiveScale;
            btnLiveScale.Click += (s, e) => ToggleClusterLiveScale();

            var topButtonsRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            topButtonsRow.Children.Add(btnPreSelected);
            topButtonsRow.Children.Add(btnAllBands);
            topButtonsRow.Children.Add(btnLiveScale);
            Grid.SetRow(topButtonsRow, 0);
            grid.Children.Add(topButtonsRow);

            var activeBandRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            activeBandRow.Children.Add(btnActiveBand);
            activeBandRow.Children.Add(activeBandIndicator);
            Grid.SetRow(activeBandRow, 1);
            grid.Children.Add(activeBandRow);

            var wrapper = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };
            wrapper.Children.Add(grid);
            clusterShowBandsPanel = wrapper;

            // User-initiated clicks record the preferred mode (persisted across restarts)
            btnAllBands.Click += (s, e) => ApplyClusterBandFilterMode("All", true);
            btnPreSelected.Click += (s, e) => ApplyClusterBandFilterMode("PreSelected", true);
            btnActiveBand.Click += (s, e) => ApplyClusterBandFilterMode("Active", true);

            // Apply initial state: sets button visibility, falls back if out of band, and
            // restores the user's preferred Active mode if a legal band is already present.
            UpdateActiveBandButtonVisibility();

            return wrapper;
        }

        private void ApplyClusterBandFilterMode(string newMode, bool userInitiated = false)
        {
            // Live Scale forces the Active-band view; choosing "Selected" or "All Bands" is incompatible
            // with it, so a user click on those must first disengage Live Scale (Active Band is exempt —
            // it IS Live Scale's band mode). Only on a real click; the internal restore call that turns
            // Live Scale off passes userInitiated: false and must not recurse here.
            // Live Scale goes off to the bands just chosen, not first to the ones from before it and then to these:
            // that built the whole table twice (2027-01-01).
            if (userInitiated && clusterLiveScaleOn && !string.Equals(newMode, "Active", StringComparison.OrdinalIgnoreCase))
            {
                clusterPreLiveScaleBandFilterMode = newMode;
                Properties.Settings.Default.ClusterPreferredBandMode = newMode;
                ToggleClusterLiveScale(userInitiated: false);   // comes back here, without the click, for all the rest
                return;
            }

            Properties.Settings.Default.ClusterBandFilterMode = newMode;
            Properties.Settings.Default.ClusterUseActiveBand = string.Equals(newMode, "Active", StringComparison.OrdinalIgnoreCase);
            // Only an explicit user click records the *preferred* mode. Automatic fallbacks
            // (e.g. when the radio leaves a legal band) must not overwrite the user's intent,
            // so that Active mode is restored — even across program restarts — when a legal band returns.
            if (userInitiated)
                Properties.Settings.Default.ClusterPreferredBandMode = newMode;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            if (clusterBandFilterAllBtn != null)
                clusterBandFilterAllBtn.Style = MakeClusterBandFilterBtnStyle(string.Equals(newMode, "All", StringComparison.OrdinalIgnoreCase));
            if (clusterBandFilterPreSelectedBtn != null)
                clusterBandFilterPreSelectedBtn.Style = MakeClusterBandFilterBtnStyle(string.Equals(newMode, "PreSelected", StringComparison.OrdinalIgnoreCase));
            if (clusterBandFilterActiveBtn != null)
                clusterBandFilterActiveBtn.Style = MakeClusterBandFilterBtnStyle(string.Equals(newMode, "Active", StringComparison.OrdinalIgnoreCase));
            if (clusterActiveBandIndicatorText != null)
            {
                UpdateClusterActiveBandIndicatorText();
                clusterActiveBandIndicatorText.Visibility = Visibility.Visible;
            }
            RefreshClusterVisibleSpots();
        }

        // The gear that opens the Cluster Settings window. Big enough to find: the glyph at 20 on a
        // bordered face, with a tooltip, rather than a 10-point caption glyph among the window
        // buttons. It rides on the undo icon's own row, level with it.
        private Button BuildClusterGearButton()
        {
            var gear = new Button
            {
                Content = "",                          // Segoe MDL2 "Settings" gear
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 16,
                // A SQUARE, now that the row is no longer trimmed: 26 by 26, so the frame around the
                // gear is a square and not the letterbox it had to be while its top was being cut.
                Width = 26,
                Height = 26,
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
                ToolTip = "Cluster settings"
            };

            // THE FRAME IS DRAWN INSIDE THE BUTTON, NOT ON ITS OUTER EDGE.
            //
            // The top rim kept going missing, and three explanations were tried and disproved: pixel
            // rounding (snapping cured nothing), Windows' own ButtonChrome (rendering this button both
            // ways, on its own, draws all four sides either way), and the title bar (the arithmetic puts
            // the button's top three pixels clear of it). Whatever eats that line, it eats the OUTERMOST
            // row of pixels - so the frame is moved off it: the template's outer border is a transparent
            // one-pixel margin, and the visible frame sits inside that, where nothing can reach it.
            //
            // The button stays 26x24 and level with the undo icon; only the drawn frame moves inward.
            gear.Style = null;
            gear.UseLayoutRounding = true;
            gear.SnapsToDevicePixels = true;
            gear.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            gear.SetResourceReference(Control.BackgroundProperty, "WindowBg");
            gear.SetResourceReference(Control.BorderBrushProperty, "MutedTextBrush");
            gear.BorderThickness = new Thickness(1);
            gear.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"
                <ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
                                 TargetType='{x:Type Button}'>
                    <Border Background='Transparent' Padding='1'>
                        <Border x:Name='face'
                                Background='{TemplateBinding Background}'
                                BorderBrush='{TemplateBinding BorderBrush}'
                                BorderThickness='{TemplateBinding BorderThickness}'
                                SnapsToDevicePixels='True'>
                            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                        </Border>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property='IsMouseOver' Value='True'>
                            <Setter TargetName='face' Property='Background' Value='#A8D8FF'/>
                        </Trigger>
                        <Trigger Property='IsPressed' Value='True'>
                            <Setter TargetName='face' Property='Background' Value='#7DC0F5'/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>");

            gear.Click += (s, e) => OpenClusterSettingsWindow();
            return gear;
        }

        private StackPanel BuildClusterLastMinutesPanel()
        {
            var lastMinutesLabel = new TextBlock
            {
                ToolTip = ClusterAgeFilterTip,
                Text = "Last",
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Width = ClusterLastMinutesDropdownWidth,
                HorizontalAlignment = HorizontalAlignment.Left,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 0)
            };

            var lastMinutesCombo = new ComboBox
            {
                ToolTip = ClusterAgeFilterTip,
                Width = ClusterLastMinutesDropdownWidth,
                Height = 22,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            lastMinutesCombo.Items.Add("5");
            lastMinutesCombo.Items.Add("15");
            lastMinutesCombo.Items.Add("30");
            lastMinutesCombo.Items.Add("60");
            lastMinutesCombo.SelectedItem = clusterLastMinutesFilterValue.ToString(CultureInfo.InvariantCulture);
            clusterLastMinutesComboBox = lastMinutesCombo;

            lastMinutesCombo.SelectionChanged += (s, e) =>
            {
                int selectedMinutes;
                if (int.TryParse(lastMinutesCombo.SelectedItem as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out selectedMinutes) && selectedMinutes > 0)
                {
                    clusterLastMinutesFilterValue = selectedMinutes;
                    SaveClusterLastMinutesFilterSetting(clusterLastMinutesFilterValue);
                    RefreshClusterVisibleSpots();
                }
            };

            // "min" reads as part of the box beside it, so it sits on the box's lower rim rather than
            // floating in the middle of it.
            var minutesUnitLabel = new TextBlock
            {
                Text = "min",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(4, 0, 0, -2)   // 2px lower: it sat a shade high against the box
            };

            // The spot-count badge is no longer part of this UTC-anchored panel; it floats on the
            // header canvas between the band-filter group and this dropdown (positioned in
            // UpdateClusterActiveBandIndicatorPosition). The dropdown itself stays attached to UTC.
            clusterSpotCountBadge = new Border
            {
                ToolTip = "How many spots are in the list now.",
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(15),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x8C, 0x00)),
                BorderThickness = new Thickness(2),
                Background = Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = clusterSpotCountText
            };

            var lastMinutesValuePanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            lastMinutesValuePanel.Children.Add(lastMinutesCombo);
            lastMinutesValuePanel.Children.Add(minutesUnitLabel);

            var lastMinutesFilterPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };
            lastMinutesFilterPanel.Children.Add(lastMinutesLabel);
            lastMinutesFilterPanel.Children.Add(lastMinutesValuePanel);
            clusterLastMinutesFilterPanel = lastMinutesFilterPanel;

            return lastMinutesFilterPanel;
        }
    }
}
