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
    // The spots table of the cluster window: its columns, its look and its sorting.
    public partial class MainWindow
    {
        // The stock DataGrid template with ONE addition: row 1 of the inner ScrollViewer holds the
        // Alerts strip (the grid's Tag), between PART_ColumnHeadersPresenter and the scrolling rows.
        // Everything else - the part names, the scrollbars, the select-all corner button - is the
        // default, because the DataGrid finds its own pieces by those names and the Live Scale engine
        // reaches the rows presenter and the scroll content presenter through them.
        private const string ClusterGridTemplateXaml = @"
            <ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                             xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
                             TargetType='{x:Type DataGrid}'>
                <Border Background='{TemplateBinding Background}'
                        BorderBrush='{TemplateBinding BorderBrush}'
                        BorderThickness='{TemplateBinding BorderThickness}'
                        Padding='{TemplateBinding Padding}'
                        SnapsToDevicePixels='True'>
                    <ScrollViewer x:Name='DG_ScrollViewer' Focusable='false'>
                        <ScrollViewer.Template>
                            <ControlTemplate TargetType='{x:Type ScrollViewer}'>
                                <Grid>
                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width='Auto'/>
                                        <ColumnDefinition Width='*'/>
                                        <ColumnDefinition Width='Auto'/>
                                    </Grid.ColumnDefinitions>
                                    <Grid.RowDefinitions>
                                        <RowDefinition Height='Auto'/>
                                        <RowDefinition Height='Auto'/>
                                        <RowDefinition Height='*'/>
                                        <RowDefinition Height='Auto'/>
                                    </Grid.RowDefinitions>

                                    <Button Command='{x:Static DataGrid.SelectAllCommand}' Focusable='false'
                                            Width='{Binding CellsPanelHorizontalOffset, RelativeSource={RelativeSource AncestorType={x:Type DataGrid}}}'
                                            Visibility='{Binding HeadersVisibility, ConverterParameter={x:Static DataGridHeadersVisibility.All}, Converter={x:Static DataGrid.HeadersVisibilityConverter}, RelativeSource={RelativeSource AncestorType={x:Type DataGrid}}}'/>

                                    <DataGridColumnHeadersPresenter x:Name='PART_ColumnHeadersPresenter' Grid.Column='1'
                                            Visibility='{Binding HeadersVisibility, ConverterParameter={x:Static DataGridHeadersVisibility.Column}, Converter={x:Static DataGrid.HeadersVisibilityConverter}, RelativeSource={RelativeSource AncestorType={x:Type DataGrid}}}'/>

                                    <!-- Behind the rows: a see-through backdrop so the EMPTY part of the list can
                                         be pointed at too. Without it, once Live Scale slid the rows away there
                                         was nothing under the mouse but the grid's frame - plain arrow, and no
                                         drag could start there. -->
                                    <Border x:Name='ListBackdrop' Grid.Row='2' Grid.ColumnSpan='2' Background='Transparent'/>

                                    <ScrollContentPresenter x:Name='PART_ScrollContentPresenter' Grid.Row='2' Grid.ColumnSpan='2'
                                            CanContentScroll='{TemplateBinding CanContentScroll}'/>

                                    <!-- The Alerts strip. Written AFTER the rows presenter on purpose: the strip
                                         has a ScrollViewer of its own, and the code that finds the rows viewport
                                         takes the first ScrollContentPresenter in the tree - which must stay
                                         the table's. -->
                                    <ContentPresenter Grid.Row='1' Grid.Column='1' ClipToBounds='True'
                                            Content='{Binding Tag, RelativeSource={RelativeSource AncestorType={x:Type DataGrid}}}'/>

                                    <ScrollBar x:Name='PART_VerticalScrollBar' Grid.Row='2' Grid.Column='2' Orientation='Vertical'
                                            Maximum='{TemplateBinding ScrollableHeight}'
                                            ViewportSize='{TemplateBinding ViewportHeight}'
                                            Value='{Binding VerticalOffset, Mode=OneWay, RelativeSource={RelativeSource TemplatedParent}}'
                                            Visibility='{TemplateBinding ComputedVerticalScrollBarVisibility}'/>

                                    <Grid Grid.Row='3' Grid.Column='1'>
                                        <Grid.ColumnDefinitions>
                                            <ColumnDefinition Width='{Binding NonFrozenColumnsViewportHorizontalOffset, RelativeSource={RelativeSource AncestorType={x:Type DataGrid}}}'/>
                                            <ColumnDefinition Width='*'/>
                                        </Grid.ColumnDefinitions>
                                        <ScrollBar x:Name='PART_HorizontalScrollBar' Grid.Column='1' Orientation='Horizontal'
                                                Maximum='{TemplateBinding ScrollableWidth}'
                                                ViewportSize='{TemplateBinding ViewportWidth}'
                                                Value='{Binding HorizontalOffset, Mode=OneWay, RelativeSource={RelativeSource TemplatedParent}}'
                                                Visibility='{TemplateBinding ComputedHorizontalScrollBarVisibility}'/>
                                    </Grid>
                                </Grid>
                            </ControlTemplate>
                        </ScrollViewer.Template>
                        <ItemsPresenter SnapsToDevicePixels='{TemplateBinding SnapsToDevicePixels}'/>
                    </ScrollViewer>
                </Border>
            </ControlTemplate>";

        private DataGrid BuildClusterSpotsGrid()
        {
            var spotsGrid = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserAddRows = false,
                SelectionMode = DataGridSelectionMode.Single,
                SelectionUnit = DataGridSelectionUnit.FullRow,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                RowHeaderWidth = 0,
                AlternationCount = 2,
                //AlternatingRowBackground = Brushes.Gainsboro,
                FontSize = 13,
                Margin = new Thickness(0, -(ClusterHeaderCanvasHeight - ClusterTableTopGap), 0, 0),
                Opacity = 1
            };
            clusterSpotsGrid = spotsGrid;

            // NO ROW IS EVER SELECTED HERE (user, 2026-12-13). A click never selected one, but the
            // keyboard did: Tab into the table, then Tab or an arrow, painted a row blue - and it meant
            // nothing. The table and its cells (see clusterCellStyle) do not take the keyboard at all.
            spotsGrid.Focusable = false;
            KeyboardNavigation.SetTabNavigation(spotsGrid, KeyboardNavigationMode.None);
            KeyboardNavigation.SetDirectionalNavigation(spotsGrid, KeyboardNavigationMode.None);

            // THE ALERTS STRIP LIVES INSIDE THE TABLE (user, 2026-09-03). A WPF DataGrid has no such
            // thing as a frozen ROW, so the grid is given its own template: a copy of the stock one with
            // one row added between the column headers and the scrolling rows. The strip is handed to it
            // through Tag - the plainest way to get a live element into a template without a new control.
            spotsGrid.Tag = BuildClusterAlertStrip();
            spotsGrid.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(ClusterGridTemplateXaml);

            // The wheel over the spots tunes the radio - but only in Live Scale, where the list is a
            // frequency scale that re-centres on the VFO by itself, so nothing is taken away. In the
            // ordinary list the wheel is how the operator reads through the spots, and it stays that.
            spotsGrid.PreviewMouseWheel += ClusterSpots_PreviewMouseWheel;
            // Themed via resource references so they live-update on Light/Dark toggle.
            spotsGrid.SetResourceReference(Control.BackgroundProperty, "GridRowBg");
            spotsGrid.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            // Visible table gridlines in both themes.
            spotsGrid.GridLinesVisibility = DataGridGridLinesVisibility.All;
            spotsGrid.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty, "GridLine");
            spotsGrid.SetResourceReference(DataGrid.VerticalGridLinesBrushProperty, "GridLine");
            // Blue frame matching the main log table / entry-form / map frames (fixed blue, both themes).
            spotsGrid.BorderBrush = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0));
            spotsGrid.BorderThickness = new Thickness(3);

            // Let the grid shrink below the sum of its columns (it scrolls/clips the overflow)
            // instead of forcing the whole window to stay wide enough for every column.
            spotsGrid.MinWidth = 0;
            ScrollViewer.SetHorizontalScrollBarVisibility(spotsGrid, ScrollBarVisibility.Auto);
            // A DataGrid always reports its full column width as its desired size, which would pin
            // the window open. Cap its MaxWidth to its container's actual width so its desired size
            // can't exceed what's available — the window can then narrow down to the header.
            var dgMaxWidthBinding = new System.Windows.Data.Binding("ActualWidth")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor)
                {
                    AncestorType = typeof(Grid),
                    AncestorLevel = 1
                }
            };
            spotsGrid.SetBinding(FrameworkElement.MaxWidthProperty, dgMaxWidthBinding);


            ToolTipService.SetShowDuration(spotsGrid, 3000);

            var hiddenRowHeaderStyle = new Style(typeof(DataGridRowHeader));
            hiddenRowHeaderStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
            spotsGrid.RowHeaderStyle = hiddenRowHeaderStyle;

            var clusterRowStyle = new Style(typeof(DataGridRow));
            clusterRowStyle.Setters.Add(new Setter(DataGridRow.BackgroundProperty, new System.Windows.Data.Binding("RowBackground")));
            clusterRowStyle.Setters.Add(new Setter(DataGridRow.FocusVisualStyleProperty, null));
            // Purple frame around a watch-list row. Every other row binds a transparent brush and zero
            // thickness, so the rest of the table looks exactly as it did.
            clusterRowStyle.Setters.Add(new Setter(DataGridRow.BorderBrushProperty, new System.Windows.Data.Binding("RowBorderBrush")));
            clusterRowStyle.Setters.Add(new Setter(DataGridRow.BorderThicknessProperty, new System.Windows.Data.Binding("RowBorderThickness")));
            spotsGrid.RowStyle = clusterRowStyle;

            // Default cell text follows the theme (Spotter/Country/UTC/Comment columns; the DX/Freq/
            // Mode columns override with their own semantic colors). DynamicResource so it live-
            // updates on Light/Dark toggle. No look for a selected row: none can be selected.
            var clusterCellStyle = new Style(typeof(DataGridCell));
            clusterCellStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextBrush")));
            clusterCellStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            clusterCellStyle.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
            clusterCellStyle.Setters.Add(new Setter(UIElement.FocusableProperty, false));
            spotsGrid.CellStyle = clusterCellStyle;

            // Same rule as the QSO table header: the LogHeaderBg palette token (designer burlywood
            // in every scheme; user-overridable via Customize Colors) with black text. Dynamic, so
            // scheme switches and color edits repaint the header live.
            var clusterColumnHeaderStyle = new Style(typeof(DataGridColumnHeader));
            clusterColumnHeaderStyle.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("LogHeaderBg")));
            clusterColumnHeaderStyle.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.Black));
            clusterColumnHeaderStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0))));
            clusterColumnHeaderStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 1, 3)));
            clusterColumnHeaderStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(5, 3, 5, 3)));
            clusterColumnHeaderStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));

            // Create template via XAML string for reliability
            string templateXaml = @"
                <ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
                                 TargetType='{x:Type DataGridColumnHeader}'>
                    <Grid>
                        <Border Background='{TemplateBinding Background}'
                                BorderBrush='{TemplateBinding BorderBrush}'
                                BorderThickness='{TemplateBinding BorderThickness}'>
                            <Grid>
                                <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'
                                                  VerticalAlignment='{TemplateBinding VerticalContentAlignment}'
                                                  Margin='{TemplateBinding Padding}' />
                                <Path x:Name='SortArrow'
                                      HorizontalAlignment='Center'
                                      VerticalAlignment='Top'
                                      Margin='0,0,0,0'
                                      Fill='#000000'
                                      Stretch='Uniform'
                                      Width='8'
                                      Height='6'
                                      Data='M 0,0 L 1,1 L 2,0 Z'
                                      Visibility='Collapsed'
                                      RenderTransformOrigin='0.5,0.5'>
                                    <Path.RenderTransform>
                                        <ScaleTransform ScaleY='1' />
                                    </Path.RenderTransform>
                                </Path>
                            </Grid>
                        </Border>
                        <Thumb x:Name='PART_LeftHeaderGripper' HorizontalAlignment='Left' Width='4' Cursor='SizeWE'>
                            <Thumb.Style>
                                <Style TargetType='Thumb'>
                                    <Setter Property='Background' Value='Transparent'/>
                                    <Setter Property='Template'>
                                        <Setter.Value>
                                            <ControlTemplate TargetType='Thumb'>
                                                <Border Background='{TemplateBinding Background}' Padding='0'/>
                                            </ControlTemplate>
                                        </Setter.Value>
                                    </Setter>
                                </Style>
                            </Thumb.Style>
                        </Thumb>
                        <Thumb x:Name='PART_RightHeaderGripper' HorizontalAlignment='Right' Width='4' Cursor='SizeWE'>
                            <Thumb.Style>
                                <Style TargetType='Thumb'>
                                    <Setter Property='Background' Value='Transparent'/>
                                    <Setter Property='Template'>
                                        <Setter.Value>
                                            <ControlTemplate TargetType='Thumb'>
                                                <Border Background='{TemplateBinding Background}' Padding='0'/>
                                            </ControlTemplate>
                                        </Setter.Value>
                                    </Setter>
                                </Style>
                            </Thumb.Style>
                        </Thumb>
                    </Grid>
                    <ControlTemplate.Triggers>
                        <Trigger Property='SortDirection' Value='Ascending'>
                            <Setter TargetName='SortArrow' Property='Visibility' Value='Visible' />
                            <Setter TargetName='SortArrow' Property='RenderTransform'>
                                <Setter.Value>
                                    <ScaleTransform ScaleY='1' />
                                </Setter.Value>
                            </Setter>
                        </Trigger>
                        <Trigger Property='SortDirection' Value='Descending'>
                            <Setter TargetName='SortArrow' Property='Visibility' Value='Visible' />
                            <Setter TargetName='SortArrow' Property='RenderTransform'>
                                <Setter.Value>
                                    <ScaleTransform ScaleY='-1' />
                                </Setter.Value>
                            </Setter>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>";

            var headerTemplate = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(templateXaml);
            clusterColumnHeaderStyle.Setters.Add(new Setter(Control.TemplateProperty, headerTemplate));
            spotsGrid.ColumnHeaderStyle = clusterColumnHeaderStyle;

            // DX column. The callsign sits inside a border that is drawn only for a DXpedition - a
            // yellow frame round the callsign itself, the way HolyCluster marks them (user,
            // 2026-12-05). It is drawn whether or not DXpeditions are being alerted on: the feed says
            // this station is one, and that is worth seeing on its own.
            var dxColumnTemplate = new DataTemplate();
            var dxFrameFactory = new FrameworkElementFactory(typeof(Border));
            dxFrameFactory.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("DxpeditionBrush"));
            dxFrameFactory.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("DxpeditionThickness"));
            dxFrameFactory.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("NeededForTip"));
            // While the QRZ card opens on the callsign it says all of this, so the small tips on the callsign (the
            // frame's, the star's, the state's) stay shut - two boxes saying the same looked like a bug (his
            // screen, 2026-12-16). They come back when the card is unticked or there is no QRZ login.
            dxFrameFactory.AddHandler(FrameworkElement.ToolTipOpeningEvent, new ToolTipEventHandler((s, e) =>
            {
                if (Properties.Settings.Default.ClusterQrzCardOn && QrzLookup.HasLogin) e.Handled = true;
            }));
            dxFrameFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            dxFrameFactory.SetValue(Border.PaddingProperty, new Thickness(2, 0, 2, 0));
            dxFrameFactory.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            dxFrameFactory.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center);

            var dxTextBlockFactory = new FrameworkElementFactory(typeof(TextBlock));
            dxTextBlockFactory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("DXCallsign"));
            dxTextBlockFactory.SetBinding(TextBlock.FontWeightProperty, new System.Windows.Data.Binding("DXFontWeight"));
            dxTextBlockFactory.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("DXForeground"));
            dxTextBlockFactory.SetBinding(TextBlock.BackgroundProperty, new System.Windows.Data.Binding("DXBackground"));
            // The red star goes after the callsign, inside the same frame. It is the callsign's own
            // font and size - an asterisk is drawn small and raised by the font itself.
            var dxStarFactory = new FrameworkElementFactory(typeof(TextBlock));
            dxStarFactory.SetValue(TextBlock.TextProperty, "*");
            dxStarFactory.SetValue(TextBlock.ForegroundProperty, Brushes.Red);
            dxStarFactory.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            dxStarFactory.SetValue(FrameworkElement.ToolTipProperty, "Worked before, but not on this band or not in this mode.");
            dxStarFactory.SetBinding(UIElement.VisibilityProperty, new System.Windows.Data.Binding("DXStarVisibility"));
            var dxRowFactory = new FrameworkElementFactory(typeof(StackPanel));
            dxRowFactory.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            dxRowFactory.AppendChild(dxTextBlockFactory);
            dxRowFactory.AppendChild(dxStarFactory);
            // The USA state, plain text, not bold, so the callsign still stands out.
            var dxStateFactory = new FrameworkElementFactory(typeof(TextBlock));
            dxStateFactory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("UsaStateText"));
            dxStateFactory.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            dxStateFactory.SetValue(FrameworkElement.ToolTipProperty, "The state, from the station's QRZ page.");
            dxRowFactory.AppendChild(dxStateFactory);
            dxFrameFactory.AppendChild(dxRowFactory);
            dxColumnTemplate.VisualTree = dxFrameFactory;
            var dxHeaderStyle = new Style(typeof(DataGridColumnHeader), clusterColumnHeaderStyle);
            dxHeaderStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
            dxHeaderStyle = HeaderStyleWithTip(dxHeaderStyle, "The station that was spotted.");
            var dxColumn = new DataGridTemplateColumn { Header = "DX", HeaderStyle = dxHeaderStyle, CellTemplate = dxColumnTemplate, SortMemberPath = "DXCallsign", Width = new DataGridLength(110) };

            // Spotter / Country columns
            var spotterColumn = new DataGridTextColumn { Header = "Spotter", HeaderStyle = HeaderStyleWithTip(clusterColumnHeaderStyle, "Who reported the spot."), Binding = new System.Windows.Data.Binding("SpotterCallsign"), Width = new DataGridLength(61) };
            // Pointing at the entity name says so when that entity is on the Alerts list.
            var countryCellStyle = new Style(typeof(DataGridCell), clusterCellStyle);
            countryCellStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("EntityAlertTip")));
            var countryColumn = new DataGridTextColumn { Header = "Entity", CellStyle = countryCellStyle, HeaderStyle = HeaderStyleWithTip(clusterColumnHeaderStyle, "Where the spotted station is."), Binding = new System.Windows.Data.Binding("Country"), Width = new DataGridLength(76) };

            // Freq column with band color
            var freqHeaderStyle = new Style(typeof(DataGridColumnHeader), clusterColumnHeaderStyle);
            freqHeaderStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
            freqHeaderStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            freqHeaderStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(2, 1, 2, 1)));
            var freqHeaderText = new TextBlock
            {
                TextAlignment = TextAlignment.Center,
                LineHeight = 10,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Margin = new Thickness(0, -1, 0, -1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            freqHeaderText.Inlines.Add(new Run("Freq") { FontSize = 12, FontWeight = FontWeights.Normal });
            freqHeaderText.Inlines.Add(new LineBreak());
            freqHeaderText.Inlines.Add(new Run("MHz") { FontSize = 8, FontWeight = FontWeights.Bold });

            var freqColumnTemplate = new DataTemplate();
            var freqTextBlockFactory = new FrameworkElementFactory(typeof(TextBlock));
            freqTextBlockFactory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("FreqDisplayText"));
            freqTextBlockFactory.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("FreqForeground"));
            freqTextBlockFactory.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            freqColumnTemplate.VisualTree = freqTextBlockFactory;

            freqHeaderStyle = HeaderStyleWithTip(freqHeaderStyle, "The frequency the spot was reported on. Click a spot to tune there.");
            var freqColumn = new DataGridTemplateColumn { Header = freqHeaderText, HeaderStyle = freqHeaderStyle, CellTemplate = freqColumnTemplate, SortMemberPath = "FreqMhz", Width = DataGridLength.Auto };

            // UTC column
            var utcHeaderStyle = new Style(typeof(DataGridColumnHeader), clusterColumnHeaderStyle);
            utcHeaderStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
            var utcTextStyle = new Style(typeof(TextBlock));
            utcTextStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Center));
            utcTextStyle.Setters.Add(new Setter(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center));
            utcHeaderStyle = HeaderStyleWithTip(utcHeaderStyle, "When the spot arrived, in UTC.");
            var utcColumn = new DataGridTextColumn { Header = "UTC", HeaderStyle = utcHeaderStyle, ElementStyle = utcTextStyle, Binding = new System.Windows.Data.Binding("TimeUtc"), Width = new DataGridLength(ClusterLastMinutesDropdownWidth), CanUserResize = false };

            // Mode column
            var modeHeaderStyle = new Style(typeof(DataGridColumnHeader), clusterColumnHeaderStyle);
            modeHeaderStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
            var modeTemplate = new DataTemplate();
            var modeTextFactory = new FrameworkElementFactory(typeof(TextBlock));
            modeTextFactory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Mode"));
            modeTextFactory.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("ModeForeground"));
            modeTextFactory.SetBinding(TextBlock.FontWeightProperty, new System.Windows.Data.Binding("ModeFontWeight"));
            modeTextFactory.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
            modeTextFactory.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            modeTemplate.VisualTree = modeTextFactory;
            modeHeaderStyle = HeaderStyleWithTip(modeHeaderStyle, "The mode the spotter reported.");
            var modeColumn = new DataGridTemplateColumn { Header = "Mode", HeaderStyle = modeHeaderStyle, CellTemplate = modeTemplate, Width = DataGridLength.Auto };

            // Comment column (auto-width, so a centered header drifts with the widest comment — keep it left)
            var commentHeaderStyle = new Style(typeof(DataGridColumnHeader), clusterColumnHeaderStyle);
            commentHeaderStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
            commentHeaderStyle = HeaderStyleWithTip(commentHeaderStyle, "What the spotter wrote.");
            var commentColumn = new DataGridTextColumn { Header = "Comment", HeaderStyle = commentHeaderStyle, Binding = new System.Windows.Data.Binding("Comment"), MinWidth = 60, Width = DataGridLength.Auto };

            // Flag column
            var flagHeaderStyle = new Style(typeof(DataGridColumnHeader), clusterColumnHeaderStyle);
            flagHeaderStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
            var flagTemplate = new DataTemplate();
            var flagImageFactory = new FrameworkElementFactory(typeof(System.Windows.Controls.Image));
            flagImageFactory.SetBinding(System.Windows.Controls.Image.SourceProperty, new System.Windows.Data.Binding("FlagPath"));
            flagImageFactory.SetValue(System.Windows.Controls.Image.WidthProperty, 24.0);
            flagImageFactory.SetValue(System.Windows.Controls.Image.HeightProperty, 16.0);
            flagImageFactory.SetValue(System.Windows.Controls.Image.StretchProperty, System.Windows.Media.Stretch.Uniform);
            flagImageFactory.SetValue(System.Windows.Controls.Image.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            flagTemplate.VisualTree = flagImageFactory;
            flagHeaderStyle = HeaderStyleWithTip(flagHeaderStyle, "The flag of the spotted station's entity.");
            var flagColumn = new DataGridTemplateColumn { Header = "Flag", HeaderStyle = flagHeaderStyle, CellTemplate = flagTemplate, Width = DataGridLength.Auto, CanUserResize = false };

            // Store references needed by other methods
            clusterDxColumn = dxColumn;
            clusterSpotterColumn = spotterColumn;
            clusterFreqColumn = freqColumn;
            clusterUtcColumn = utcColumn;
            clusterCountryColumn = countryColumn;
            clusterModeColumn = modeColumn;
            clusterCommentColumn = commentColumn;

            utcColumn.SortDirection = ListSortDirection.Descending;

            // Stable keys for persisting column ORDER. (Widths are never persisted — every column
            // starts at its hard-coded/Auto default each time the window opens.)
            clusterColumnKeys.Clear();
            clusterColumnKeys[dxColumn] = "DX";
            clusterColumnKeys[flagColumn] = "Flag";
            clusterColumnKeys[spotterColumn] = "Spotter";
            clusterColumnKeys[countryColumn] = "Country";
            clusterColumnKeys[freqColumn] = "Freq";
            clusterColumnKeys[utcColumn] = "UTC";
            clusterColumnKeys[modeColumn] = "Mode";
            clusterColumnKeys[commentColumn] = "Comment";

            // THE ORDER A NEW INSTALLATION STARTS WITH. ClusterColumnOrder is empty until the operator
            // drags a column, so this list is what everybody sees on their first run - Country before
            // Spotter, which is the order this station settled on (user, 2026-09-03).
            spotsGrid.Columns.Add(dxColumn);
            spotsGrid.Columns.Add(flagColumn);
            spotsGrid.Columns.Add(countryColumn);
            spotsGrid.Columns.Add(spotterColumn);
            spotsGrid.Columns.Add(freqColumn);
            spotsGrid.Columns.Add(utcColumn);
            spotsGrid.Columns.Add(modeColumn);
            spotsGrid.Columns.Add(commentColumn);

            // Restore the user's saved column order, and the widths he set by hand.
            ApplyClusterColumnOrder(spotsGrid);
            ApplyClusterColWidthsByHand(spotsGrid);

            if (clusterVisibleSpots == null)
            {
                clusterVisibleSpots = new BulkObservableCollection<ClusterSpotViewItem>();
            }
            spotsGrid.ItemsSource = clusterVisibleSpots;
            // Pin "New Country" (needed) spots to the top regardless of the active column sort:
            // IsNeededCountry is the live primary sort key, the user's column choice is secondary.
            spotsGrid.Sorting += ClusterSpotsGrid_Sorting;
            var clusterView = System.Windows.Data.CollectionViewSource.GetDefaultView(clusterVisibleSpots) as System.Windows.Data.ListCollectionView;
            if (clusterView != null)
            {
                ApplyClusterSort(clusterView, "UnixTime", System.ComponentModel.ListSortDirection.Descending);
                clusterView.IsLiveSorting = true;
                if (!clusterView.LiveSortingProperties.Contains("IsNeededCountry"))
                    clusterView.LiveSortingProperties.Add("IsNeededCountry");
            }
            spotsGrid.PreviewMouseLeftButtonDown += ClusterSpotsGrid_MouseLeftButtonDown;
            spotsGrid.PreviewMouseLeftButtonUp += ClusterSpotsGrid_MouseLeftButtonUp;
            spotsGrid.LostMouseCapture += (s, e) => ClusterDragEnd(false);
            spotsGrid.MouseMove += ClusterSpotsGrid_MouseMove;
            spotsGrid.MouseLeave += ClusterSpotsGrid_MouseLeave;
            // Right-click a spot: the menu that puts it on the Try Again list. PREVIEW, because the
            // DataGrid's own right-button handling selects rows and would otherwise get there first.
            spotsGrid.PreviewMouseRightButtonDown += ClusterSpotsGrid_MouseRightButtonDown;
            // The menu pointer on the rows (they have a right-click menu), on top of the list's own
            // pointer - the hand on the DX callsign, the scroll pointer while the wheel tunes. See
            // SetClusterListCursor.
            spotsGrid.LoadingRow += (s, e) => e.Row.Cursor = _clusterRowCursor ?? RightClickHint.With(ClusterIdleCursor());
            spotsGrid.SizeChanged += (s, e) =>
            {
                RequestClusterHeaderAlignmentRefresh();
                // The pinned lines may take up to 40% of the table; past that they scroll.
                if (clusterAlertStripScroller != null)
                    clusterAlertStripScroller.MaxHeight = Math.Max(60, spotsGrid.ActualHeight * 0.4);
            };
            spotsGrid.ColumnReordered += (s, e) =>
            {
                SaveClusterColumnOrder(spotsGrid);   // remember the order the user dragged to
                RequestClusterHeaderAlignmentRefresh();
            };
            spotsGrid.ColumnDisplayIndexChanged += (s, e) => RequestClusterHeaderAlignmentRefresh();
            AttachClusterColumnWidthTracking(dxColumn, spotterColumn, countryColumn, freqColumn, utcColumn, modeColumn, commentColumn);
            spotsGrid.Loaded += (s, e) =>
            {
                EnsureClusterGridScrollTracking();
                RequestClusterHeaderAlignmentRefresh();
            };
            clusterSpotsDataGrid = spotsGrid;

            clusterSingleClickOpenQrzTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            clusterSingleClickOpenQrzTimer.Tick += ClusterSingleClickOpenQrzTimer_Tick;

            RefreshClusterVisibleSpots();

            return spotsGrid;
        }

        // Re-sort the cluster spots view so "New Country" (needed) spots are always on top, then
        // the rest by the requested column/direction. Setting IsNeededCountry as the first
        // SortDescription is what overrides any column sort for those rows only.
        private void ApplyClusterSort(System.Windows.Data.ListCollectionView view, string memberPath, System.ComponentModel.ListSortDirection direction)
        {
            if (view == null) return;
            using (view.DeferRefresh())
            {
                view.SortDescriptions.Clear();
                // Watch list first, then New Country, then whatever column the operator sorted by: the
                // callsign he typed in himself is the one thing he must see without looking for it.
                view.SortDescriptions.Add(new System.ComponentModel.SortDescription("IsAlertCallsign", System.ComponentModel.ListSortDirection.Descending));
                view.SortDescriptions.Add(new System.ComponentModel.SortDescription("IsNeededCountry", System.ComponentModel.ListSortDirection.Descending));
                if (!string.IsNullOrEmpty(memberPath) && memberPath != "IsNeededCountry" && memberPath != "IsAlertCallsign")
                    view.SortDescriptions.Add(new System.ComponentModel.SortDescription(memberPath, direction));
            }
        }

        // Intercept column-header sorting on the cluster grid so "New Country" spots stay pinned at
        // the top and the clicked column only sorts the remaining rows.
        private void ClusterSpotsGrid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            var grid = sender as DataGrid;
            if (grid == null || e.Column == null || string.IsNullOrEmpty(e.Column.SortMemberPath))
                return;

            var view = System.Windows.Data.CollectionViewSource.GetDefaultView(grid.ItemsSource) as System.Windows.Data.ListCollectionView;
            if (view == null) return;

            var direction = (e.Column.SortDirection != System.ComponentModel.ListSortDirection.Ascending)
                ? System.ComponentModel.ListSortDirection.Ascending
                : System.ComponentModel.ListSortDirection.Descending;

            ApplyClusterSort(view, e.Column.SortMemberPath, direction);

            foreach (var col in grid.Columns) col.SortDirection = null;
            e.Column.SortDirection = direction;
            e.Handled = true;
        }
    }
}
