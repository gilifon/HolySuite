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
    // The right-click menu of the log table: copy, edit, upload, export and delete of the chosen QSOs.
    public partial class MainWindow
    {
        // Right-click on a log row: select that row and show a context menu of actions.
        private void QSODataGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            var row = FindVisualParent<DataGridRow>(e.OriginalSource as DependencyObject);
            if (row == null)
            {
                // Not on a data row (header / empty area): only Choose Columns. The scroll bars keep nothing.
                if (FindVisualParent<System.Windows.Controls.Primitives.ScrollBar>(e.OriginalSource as DependencyObject) == null)
                    ShowChooseColumnsMenu();
                e.Handled = true;
                return;
            }

            // A SELECTION IS NOT THROWN AWAY BY THE CLICK THAT ASKS WHAT TO DO WITH IT. Right-clicking
            // used to select the row under the mouse unconditionally, so Ctrl-clicking a dozen rows and
            // then right-clicking them left one row selected and a menu about that one - the whole point
            // of the selection gone at the moment it was about to be used. Now the selection survives if
            // the clicked row belongs to it, and the menu is about the group.
            var picked = SelectedQsosInLog();
            bool clickedInsideSelection = picked.Count > 1 && picked.Contains(row.Item as QSO);

            if (!clickedInsideSelection)
            {
                row.IsSelected = true;
                QSODataGrid.SelectedItem = row.Item;
            }

            QSO qso = row.Item as QSO;
            if (qso == null)
            {
                e.Handled = true;
                return;
            }

            if (clickedInsideSelection)
            {
                ContextMenu groupMenu = BuildLogSelectionMenu(picked);
                groupMenu.PlacementTarget = QSODataGrid;
                groupMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
                groupMenu.IsOpen = true;
                e.Handled = true;
                return;
            }

            // Build a fresh menu bound to the right-clicked QSO. By default a right-click menu opens
            // at the mouse, on top of the table. ContextMenu ignores Custom placement on auto-open,
            // but it DOES honor the named placement modes: anchoring it to the grid with Placement
            // = Top puts the menu directly ABOVE the grid, its bottom edge at the grid's top (just
            // above the header row), so it never covers any QSO data.
            var menu = BuildQsoRowContextMenu(qso);

            // The two copy items are added HERE rather than inside BuildQsoRowContextMenu, because
            // only this handler knows which CELL the mouse was over - by the time the item is clicked
            // the pointer has moved onto the menu.
            AddCopyItems(menu, QSODataGrid, e.OriginalSource);
            AddChooseColumns(menu);
            AddDeleteAndClose(menu, qso);

            menu.PlacementTarget = QSODataGrid;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
            // Don't leave the row highlighted blue once the menu goes away (e.g. dismissed with
            // Esc or by clicking elsewhere). Clear the selection when the menu closes. The menu-item
            // actions captured the QSO directly, so they don't rely on the selection.
            menu.Closed += (s2, e2) =>
            {
                QSODataGrid.SelectedItem = null;
                QSODataGrid.UnselectAll();
            };
            QSODataGrid.ContextMenu = menu;
        }

        // A separator and the two copy items, in the menu's own style so they do not look bolted on.
        // Shared by the log table and the Log Workshop; see GridCopy for why copying is two commands.
        private static void AddCopyItems(ContextMenu menu, DataGrid grid, object rightClickedOn)
        {
            if (menu == null || grid == null) return;
            try
            {
                var cell = GridCopy.CellFrom(rightClickedOn);
                string cellText = GridCopy.TextOf(cell);

                // The FIRST REAL MenuItem, not Items[0]: both menus open with a title block naming the
                // QSO, so index 0 is not a MenuItem at all and the style came back null - which is why
                // the two copy lines were drawn in the default font while everything above them was
                // not. The separator is matched the same way.
                Style itemStyle = null, sepStyle = null;
                foreach (object o in menu.Items)
                {
                    if (itemStyle == null && o is MenuItem) itemStyle = ((MenuItem)o).Style;
                    if (sepStyle == null && o is Separator) sepStyle = ((Separator)o).Style;
                    if (itemStyle != null && sepStyle != null) break;
                }

                menu.Items.Add(sepStyle == null ? new Separator() : new Separator { Style = sepStyle });
                menu.Items.Add(GridCopy.CopyCellItem(cellText, itemStyle));
                menu.Items.Add(GridCopy.CopyRowsItem(grid, itemStyle));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Parsed-once styles for the log-row context menu (rounded card, hover highlights, icons).
        private ResourceDictionary _qsoCtxMenuResources;

        private ResourceDictionary QsoCtxMenuResources
        {
            get
            {
                if (_qsoCtxMenuResources == null)
                {
                    const string xaml =
@"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                     xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='CtxMenu' TargetType='ContextMenu'>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ContextMenu'>
          <Border Background='#FFFFFF' BorderBrush='#1565C0' BorderThickness='1.5' CornerRadius='10' Padding='6' SnapsToDevicePixels='True'>
            <Border.Effect>
              <DropShadowEffect BlurRadius='14' ShadowDepth='2' Opacity='0.35' Color='#666666'/>
            </Border.Effect>
            <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <ControlTemplate x:Key='CtxItemTemplate' TargetType='MenuItem'>
    <Border x:Name='bd' Background='Transparent' CornerRadius='6' Padding='{TemplateBinding Padding}'>
      <Grid>
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width='24'/>
          <ColumnDefinition Width='*'/>
        </Grid.ColumnDefinitions>
        <ContentPresenter Grid.Column='0' ContentSource='Icon' VerticalAlignment='Center' HorizontalAlignment='Center'/>
        <ContentPresenter Grid.Column='1' ContentSource='Header' VerticalAlignment='Center' Margin='8,0,0,0'/>
      </Grid>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property='IsHighlighted' Value='True'>
        <Setter TargetName='bd' Property='Background' Value='#1565C0'/>
        <Setter Property='Foreground' Value='White'/>
      </Trigger>
      <Trigger Property='IsEnabled' Value='False'>
        <Setter Property='Foreground' Value='#AAAAAA'/>
      </Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>

  <ControlTemplate x:Key='CtxItemDangerTemplate' TargetType='MenuItem'>
    <Border x:Name='bd' Background='Transparent' CornerRadius='6' Padding='{TemplateBinding Padding}'>
      <Grid>
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width='24'/>
          <ColumnDefinition Width='*'/>
        </Grid.ColumnDefinitions>
        <ContentPresenter Grid.Column='0' ContentSource='Icon' VerticalAlignment='Center' HorizontalAlignment='Center'/>
        <ContentPresenter Grid.Column='1' ContentSource='Header' VerticalAlignment='Center' Margin='8,0,0,0'/>
      </Grid>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property='IsHighlighted' Value='True'>
        <Setter TargetName='bd' Property='Background' Value='#D32F2F'/>
        <Setter Property='Foreground' Value='White'/>
      </Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>

  <Style x:Key='CtxItem' TargetType='MenuItem'>
    <Setter Property='FontSize' Value='15'/>
    <Setter Property='Foreground' Value='#1A1A1A'/>
    <Setter Property='Padding' Value='12,3'/>
    <Setter Property='Margin' Value='2,0'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template' Value='{StaticResource CtxItemTemplate}'/>
  </Style>

  <Style x:Key='CtxItemDanger' TargetType='MenuItem' BasedOn='{StaticResource CtxItem}'>
    <Setter Property='Foreground' Value='#C62828'/>
    <Setter Property='Template' Value='{StaticResource CtxItemDangerTemplate}'/>
  </Style>

  <Style x:Key='CtxSep' TargetType='Separator'>
    <Setter Property='Margin' Value='8,3'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Separator'>
          <Border Height='1' Background='#BDBDBD' SnapsToDevicePixels='True'/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";
                    _qsoCtxMenuResources = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(xaml);
                }
                return _qsoCtxMenuResources;
            }
        }

        private static TextBlock MakeMenuGlyph(string glyph, Brush color)
        {
            return new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 16,
                Foreground = color,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }

        private ContextMenu BuildQsoRowContextMenu(QSO qso)
        {
            var res = QsoCtxMenuResources;
            var itemStyle = (Style)res["CtxItem"];
            var sepStyle = (Style)res["CtxSep"];
            var blue = (Brush)new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0));

            var menu = new ContextMenu { Style = (Style)res["CtxMenu"] };

            // Whose QSO this menu is about, spelled out at the top - the same caption the Log Workshop's
            // row menu carries, built by the same helper so the two cannot drift apart. Delete and Edit
            // act without a second look at the table, and the row underneath is half-covered by the menu.
            menu.Items.Add(RowMenuParts.MakeMenuTitle(qso.DXCall, RowMenuParts.QsoSubtitle(qso)));
            menu.Items.Add(new Separator { Style = sepStyle });

            var spotItem = new MenuItem { Header = "Spot", Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            spotItem.Click += (s, e) =>
            {
                // A SPOT IS ABOUT NOW. Telling the world a station is on a frequency is only true while
                // it still is; an hour later it is noise on everybody's screen, and the operator who
                // sent it looks careless. So an old contact cannot be spotted from the log at all.
                if (!QsoText.IsFreshEnoughToSpot(qso))
                {
                    double? age = QsoText.MinutesSinceQso(qso);
                    string howOld = age.HasValue
                        ? (age.Value < 120
                            ? Math.Round(age.Value) + " minutes ago"
                            : (age.Value < 2880 ? Math.Round(age.Value / 60) + " hours ago"
                                                : Math.Round(age.Value / 1440) + " days ago"))
                        : "some time ago";

                    HolyMessageBox.ShowError(
                        (qso.DXCall ?? "This station") + " was worked " + howOld + ".\n\n" +
                        "A spot says a station is on frequency NOW, so only a contact from the last " +
                        QsoText.SpotFreshnessMinutes + " minutes can be spotted from the log.\n\n" +
                        "If you can hear it now, use Spot and give the frequency you hear it on.",
                        "Too old to spot", this);
                    return;
                }

                Window dialog = BuildSpotDialog(qso.DXCall, qso.Freq);
                dialog.Owner = this;
                dialog.ShowDialog();
            };
            spotItem.ToolTip = "Tell the Cluster that this station is on the air now. Only for a QSO from the last " + QsoText.SpotFreshnessMinutes + " minutes.";
            menu.Items.Add(spotItem);

            var setFreqItem = new MenuItem { Header = "Set Radio to Freq", Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            setFreqItem.Click += (s, e) => SetRadioToQsoFreq(qso);
            setFreqItem.ToolTip = "Move the radio to the frequency and mode of this QSO.";
            menu.Items.Add(setFreqItem);

            var qrzItem = new MenuItem { Header = "Open QRZ Page", Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            qrzItem.Click += (s, e) => OpenQrzPage(qso.DXCall);
            qrzItem.ToolTip = "Open this callsign's page on QRZ.com, in your browser.";
            menu.Items.Add(qrzItem);

            var searchItem = new MenuItem { Header = "Search", Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            searchItem.Click += (s, e) => OpenSearchWindow(qso.DXCall);
            searchItem.ToolTip = "Open the Log Workshop and show the QSOs with this callsign.";
            menu.Items.Add(searchItem);

            // ONE QSO, READ BY AN AI. It reports and never writes - the same rule the Verify tool
            // follows. Deferred like Delete below: the menu is still dismissing when the click
            // arrives, and a window opened under it starts life behind a closing menu.
            var aiItem = new MenuItem { Header = RowMenuParts.MakeAiHeader(), Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            aiItem.Click += (s, e) =>
                Dispatcher.BeginInvoke(new Action(() => OpenAiQsoCheck(qso)),
                                       System.Windows.Threading.DispatcherPriority.Background);
            aiItem.ToolTip = "Let an AI look for mistakes in this QSO. It does not change anything in your log.";
            menu.Items.Add(aiItem);

            var copyItem = new MenuItem { Header = "Copy QSO Info", Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            copyItem.Click += (s, e) =>
            {
                try { Clipboard.SetText(QsoText.BuildQsoClipboardText(qso)); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            };
            copyItem.ToolTip = "Copy the details of this QSO as text, to paste in a mail or a message.";
            menu.Items.Add(copyItem);

            // ONE QSO TO ADIF. Only a selection of two or more could be exported before, which left the
            // commonest case - sending one contact to someone who asked for it - with no way to do it.
            // The same exporter as the selection, so one QSO carries exactly the fields a whole log does.
            // Deferred like Delete: the save dialog cannot take a click while the menu is still closing.
            var exportItem = new MenuItem { Header = "Export to ADIF…", Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            exportItem.Click += (s, e) =>
                Dispatcher.BeginInvoke(new Action(() => ExportSelectedToAdif(new List<QSO> { qso })),
                                       System.Windows.Threading.DispatcherPriority.Background);
            exportItem.ToolTip = "Save this QSO in an ADIF file, to send to someone or to open in another program.";
            menu.Items.Add(exportItem);

            // Into another log (his request, 2026-12-08). Deferred like Export: it opens a window.
            var copyToLogItem = new MenuItem { Header = "Copy to another log…", Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            copyToLogItem.Click += (s, e) =>
                Dispatcher.BeginInvoke(new Action(() => CopyQsosToAnotherLog(new List<QSO> { qso })),
                                       System.Windows.Threading.DispatcherPriority.Background);
            copyToLogItem.ToolTip = "Put a copy of this QSO in another one of your logs. It stays in this log too.";
            menu.Items.Add(copyToLogItem);

            menu.Items.Add(new Separator { Style = sepStyle });

            // "Edit" in bold, as in the Search menu (his wish, 2026-12-22).
            var editItem = new MenuItem { Header = new TextBlock(new Run("Edit") { FontWeight = FontWeights.Bold }), Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            editItem.Click += (s, e) => EditQsoInFullView(qso);
            editItem.ToolTip = "Open this QSO to change its details.";
            menu.Items.Add(editItem);

            return menu;
        }

        // THE END OF A QSO'S MENU: Delete, then Close, the lowest of all (his word, 2026-12-27). Added after the
        // copy lines and Choose Columns, which are added by the click itself (QSODataGrid_PreviewMouseRightButtonDown).
        private void AddDeleteAndClose(ContextMenu menu, QSO qso)
        {
            var res = QsoCtxMenuResources;
            var sepStyle = (Style)res["CtxSep"];
            var dangerStyle = (Style)res["CtxItemDanger"];
            var red = (Brush)new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28));

            menu.Items.Add(new Separator { Style = sepStyle });
            var deleteItem = new MenuItem { Header = "Delete", Style = dangerStyle, Icon = MakeMenuGlyph("", red) };
            // Defer the delete until the context menu has fully closed. Showing the modal confirm
            // dialog synchronously here — while the menu is still dismissing and holding mouse
            // capture — left the dialog unable to receive the click, so the delete appeared to do
            // nothing. Running it at Background priority lets the menu close first.
            deleteItem.Click += (s, e) =>
                Dispatcher.BeginInvoke(new Action(() => DeleteSelectedQsos(new List<QSO> { qso })),
                                       System.Windows.Threading.DispatcherPriority.Background);
            deleteItem.ToolTip = "Remove this QSO from the log. You are asked first, and Undo can bring it back.";
            menu.Items.Add(deleteItem);

            // A visible way out, as in the Workshop's menus. Centred under the items, which lines it up
            // with the centred callsign at the top and closes the card off symmetrically.
            var close = RowMenuParts.MakeCloseButton(menu);
            close.HorizontalAlignment = HorizontalAlignment.Center;
            close.Margin = new Thickness(8, 8, 8, 4);
            menu.Items.Add(new Separator { Style = sepStyle });
            menu.Items.Add(close);
        }

        // ── SEVERAL ROWS AT ONCE ───────────────────────────────────────────────────────────────────
        //
        // Ctrl-clicking rows highlighted them and nothing more: the table promised a group and the
        // program had nothing to do with one. These three are what a group is FOR - the same three the
        // Log Workshop has offered for months, in the same words, so the two tables answer alike.
        // "Clear selection" is not among them: Esc already does it in this window.

        private List<QSO> SelectedQsosInLog()
        {
            var picked = new List<QSO>();
            if (QSODataGrid == null) return picked;
            foreach (object item in QSODataGrid.SelectedItems)
            {
                var q = item as QSO;
                if (q == null || picked.Contains(q)) continue;

                // ROWS BORROWED FROM ANOTHER LOG ARE NOT THIS LOG'S TO ACT ON. While a callsign filter is
                // up, the table also shows contacts from the active log's copy-target, painted blue, for
                // reference - the program already refuses to let them be EDITED (see
                // QSODataGrid_BeginningEdit). Deleting one from here would have reached into a log the
                // operator is not even looking at, so they are left out of the group entirely.
                if (_foreignFilterRows != null && _foreignFilterRows.Contains(q)) continue;

                picked.Add(q);
            }
            return picked;
        }

        private ContextMenu BuildLogSelectionMenu(List<QSO> picked)
        {
            // THE SAME DICTIONARY THE SINGLE-ROW MENU USES. It is a private one built in this window,
            // not Application.Current.Resources - reading the app's resources found none of these keys,
            // every style came back null, and the group menu appeared in bare WPF grey beside a
            // carefully dressed one-row menu.
            var res = QsoCtxMenuResources;
            var itemStyle = (Style)res["CtxItem"];
            var dangerStyle = (Style)res["CtxItemDanger"];
            var sepStyle = (Style)res["CtxSep"];
            var blue = (Brush)new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0));
            var red = (Brush)new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28));

            var menu = new ContextMenu { Style = (Style)res["CtxMenu"] };
            int n = picked.Count;

            // The callsigns, not just the count: "delete 12 QSOs" is easy to agree to without checking,
            // and the ticks may have been made minutes ago.
            string names = string.Join(", ", picked.Take(6).Select(q => q.DXCall));
            if (n > 6) names += string.Format(", … (+{0:N0} more)", n - 6);
            menu.Items.Add(RowMenuParts.MakeMenuTitle(string.Format("{0:N0} QSOs selected", n), names));
            menu.Items.Add(new Separator { Style = sepStyle });

            var export = new MenuItem { Header = string.Format("Export these {0:N0} to ADIF…", n), Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            // Deferred like the delete: a modal dialog opened while the menu is still dismissing (and
            // holding mouse capture) cannot take the click.
            export.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() => ExportSelectedToAdif(picked)),
                                                             System.Windows.Threading.DispatcherPriority.Background);
            export.ToolTip = "Save these QSOs in one ADIF file, to send to someone or to open in another program.";
            menu.Items.Add(export);

            var copyToLog = new MenuItem { Header = string.Format("Copy these {0:N0} to another log…", n), Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            copyToLog.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() => CopyQsosToAnotherLog(picked)),
                                                                System.Windows.Threading.DispatcherPriority.Background);
            copyToLog.ToolTip = "Put a copy of these QSOs in another one of your logs. They stay in this log too.";
            menu.Items.Add(copyToLog);
            AddChooseColumns(menu);

            menu.Items.Add(new Separator { Style = sepStyle });

            var header = new MenuItem { Header = string.Format("Send these {0:N0} to upload queue for:", n), Style = itemStyle, IsEnabled = false, Icon = MakeMenuGlyph("", blue) };
            header.ToolTip = "Tick the services, then press OK. These QSOs will wait in the queue of each one, even if they were sent before.";
            ToolTipService.SetShowOnDisabled(header, true);
            menu.Items.Add(header);

            var s0 = Properties.Settings.Default;
            var cbLotw = RowMenuParts.MakeServiceCheck("LoTW", s0.UseLotwService);
            var cbQrz = RowMenuParts.MakeServiceCheck("QRZ", s0.UseQrzLogbook);
            var cbEqsl = RowMenuParts.MakeServiceCheck("eQSL", s0.UseEqslService);
            var cbClub = RowMenuParts.MakeServiceCheck("Club Log", s0.UseClublogService);
            menu.Items.Add(RowMenuParts.MakeServiceGrid(cbLotw, cbQrz, cbEqsl, cbClub));

            var ok = new Button { Content = "OK", Width = 80, FontSize = 16, Padding = new Thickness(10, 4, 10, 4), Cursor = Cursors.Hand };
            ok.Click += (s, e) =>
            {
                QueueSelectedForUpload(picked, cbLotw.IsChecked == true, cbQrz.IsChecked == true,
                                       cbEqsl.IsChecked == true, cbClub.IsChecked == true);
                menu.IsOpen = false;
            };

            // OK belongs to the ticks above it. Delete, then Close, end the menu, as in the one-row menu.
            ok.HorizontalAlignment = HorizontalAlignment.Center;
            ok.Margin = new Thickness(8, 4, 8, 4);
            menu.Items.Add(ok);

            menu.Items.Add(new Separator { Style = sepStyle });
            var del = new MenuItem { Header = string.Format("Delete these {0:N0} QSOs", n), Style = dangerStyle, Icon = MakeMenuGlyph("", red) };
            del.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() => DeleteSelectedQsos(picked)),
                                                          System.Windows.Threading.DispatcherPriority.Background);
            del.ToolTip = "Remove these QSOs from the log. You are asked first, and Undo can bring them back.";
            menu.Items.Add(del);

            var close = RowMenuParts.MakeCloseButton(menu);
            close.HorizontalAlignment = HorizontalAlignment.Center;
            close.Margin = new Thickness(8, 8, 8, 4);
            menu.Items.Add(new Separator { Style = sepStyle });
            menu.Items.Add(close);

            return menu;
        }

        // One QSO or a selection into another log: the questions are CopyToLog's (ViewLogsWindow.xaml.cs),
        // the same ones the Log Manager asks when a whole log is copied.
        private async void CopyQsosToAnotherLog(List<QSO> picked)
        {
            if (picked == null || picked.Count == 0) return;
            try { await CopyToLog.Run(this, DataAccess.GetInstance(), picked, 0, null, picked.Count, null); }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        // Puts them into the chosen services' queues (status 0 = pending). Always allowed, even for a QSO
        // already sent: an edited contact must be able to go again, and the uploader reads its CURRENT
        // fields when it goes.
        private void QueueSelectedForUpload(List<QSO> picked, bool lotw, bool qrz, bool eqsl, bool club)
        {
            if (picked == null || picked.Count == 0) return;
            if (!lotw && !qrz && !eqsl && !club) return;

            var dal = DataAccess.GetInstance();
            if (dal == null) return;

            var services = new List<string>();
            if (lotw) services.Add("LoTW");
            if (qrz) services.Add("QRZ");
            if (eqsl) services.Add("eQSL");
            if (club) services.Add("Club Log");

            int done = 0;
            foreach (QSO q in picked)
            {
                try
                {
                    if (lotw) dal.SetLotwStatus(q.id, 0);
                    if (qrz) dal.SetQrzStatus(q.id, 0);
                    if (eqsl) dal.SetEqslStatus(q.id, 0);
                    if (club) dal.SetClublogStatus(q.id, 0);
                    done++;
                }
                catch (Exception ex) { Log.Swallow(ex); }
            }

            try { UpdateEqslQueueIndicator(); } catch (Exception ex) { Log.Swallow(ex); }
            try { UpdateLotwMenuCount(); } catch (Exception ex) { Log.Swallow(ex); }

            HolyMessageBox.ShowSuccess(
                string.Format("{0:N0} QSO{1} queued for {2}.", done, done == 1 ? "" : "s", string.Join(", ", services)),
                "Upload queue", this);
        }

        // The same generator the File menu's export uses, so a selection comes out with exactly the
        // fields and formats a whole log would.
        private void ExportSelectedToAdif(List<QSO> picked)
        {
            if (picked == null || picked.Count == 0) return;
            if (!AdifNotice.GoOn(picked, SafeActiveLogName(), this)) return;
            try
            {
                // The carried ADIF fields are not loaded with the log - they are most of its weight and
                // no screen shows them - so they are fetched here for the QSOs being written out.
                try { DataAccess.GetInstance()?.FillCarriedAdif(picked); }
                catch (Exception ex) { Log.Swallow(ex); }

                string adif = HolyParser.Services.GenerateAdif(picked, Contests.ContestService.Active?.CabrilloName,
                                                               includeImportedFields: true);
                var save = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "ADIF File|*.adi",
                    DefaultExt = "adi",
                    Title = picked.Count == 1
                        ? "Export the QSO with " + picked[0].DXCall
                        : string.Format("Export {0:N0} selected QSOs", picked.Count),
                    FileName = RowMenuParts.AdifFileName(picked)
                };
                if (save.ShowDialog() != true) return;

                System.IO.File.WriteAllText(save.FileName, adif);
                HolyMessageBox.ShowSuccess(
                    string.Format("{0:N0} QSO{1} exported.", picked.Count, picked.Count == 1 ? "" : "s")
                        + "\n\nADIF version: " + HolyParser.Services.AdifFileVersion,
                    "Export ADIF", this);
            }
            catch (Exception ex)
            {
                Log.Warn("Exporting the selection failed: " + ex.GetType().Name + ": " + ex.Message);
                HolyMessageBox.ShowError(
                    "Export failed.\n\n" + ex.Message + "\n\n"
                    + "Nothing was written — your log is untouched.\n"
                    + "If the file is already open in another program, close it and export again.\n"
                    + "If it is on a memory stick or a network drive, check the drive is still there.",
                    "Export ADIF", this);
            }
        }


        // A delete is on its way to the database. The rows are still in the table until it is done, so a
        // second Delete pressed meanwhile would take the same QSOs again.
        private bool _deletingQsos;

        // EVERY DELETE IN THIS TABLE COMES HERE - the Delete key, and the right-click menu of one QSO or
        // of several - because this is the one that keeps what Undo needs.
        private async void DeleteSelectedQsos(List<QSO> picked)
        {
            if (picked == null || picked.Count == 0 || _deletingQsos) return;

            // The blue rows are another log's, shown for reference (see SelectedQsosInLog).
            if (_foreignFilterRows != null)
            {
                picked = picked.Where(q => !_foreignFilterRows.Contains(q)).ToList();
                if (picked.Count == 0)
                {
                    HolyMessageBox.ShowWarning("This QSO is in another log.\n\nTo delete it, open that log.", "Delete QSO", this);
                    return;
                }
            }

            string preview = string.Join(", ", picked.Take(10).Select(q => q.DXCall));
            if (picked.Count > 10) preview += string.Format(", … (+{0:N0} more)", picked.Count - 10);

            if (!HolyMessageBox.ShowConfirm(
                    picked.Count == 1
                        ? string.Format("Delete this QSO?\n\n{0}\n\nYou can put it straight back with the Undo button.", preview)
                        : string.Format("Delete these {0:N0} QSOs?\n\n{1}\n\nYou can put them straight back with the Undo button.", picked.Count, preview),
                    picked.Count == 1 ? "Delete QSO" : "Delete QSOs", HolyMsgType.Warning, this))
                return;

            _deletingQsos = true;

            // EACH DELETE IS A WRITE TO THE DATABASE, and a dozen of them is a visible pause - done on
            // the UI thread with nothing shown, the window simply stops answering and the operator cannot
            // tell a working program from a stuck one. Off the thread, behind the same progress panel the
            // imports and uploads use, counting as it goes.
            var dal = DataAccess.GetInstance();
            var deleted = new List<QSO>(picked.Count);
            var logIds = new List<long>(picked.Count);
            var toDelete = new List<QSO>(picked);
            int total = toDelete.Count;
            string failure = null;

            UploadProgressTitle = "Deleting";
            UploadProgress = string.Format("Deleting 0 of {0:N0}…", total);
            // Not for a few: the panel would only flash.
            if (total > 20) ToggleUploadProgress(Visibility.Visible);

            var progress = new Progress<int>(done =>
                UploadProgress = string.Format("Deleting {0:N0} of {1:N0}…", done, total));

            try
            {
                await Task.Run(() =>
                {
                    var report = (IProgress<int>)progress;

                    // IN BLOCKS, ONE COMMIT PER BLOCK. Each delete on its own is its own commit, and
                    // a commit waits for the disk: about 8 ms a row on an 11,000-QSO log, so a few
                    // thousand ticked rows took most of a minute. Inside one transaction the same
                    // rows are one wait. Blocks rather than one giant job, so the count on screen
                    // still moves and no other writer waits long for the database.
                    //
                    // A BLOCK IS ALL OR NOTHING. If one row in it cannot be deleted, the whole block
                    // is put back by the database and the work stops there - so "deleted" holds only
                    // rows that are really gone, and the message below ("they are still in your
                    // log") stays true for every row that is not in it.
                    const int Block = 500;
                    for (int from = 0; from < toDelete.Count; from += Block)
                    {
                        int first = from, last = Math.Min(from + Block, toDelete.Count);
                        var goneHere = new List<QSO>(last - first);
                        var logIdsHere = new List<long>(last - first);
                        QSO current = null;
                        try
                        {
                            Action work = () =>
                            {
                                for (int i = first; i < last; i++)
                                {
                                    current = toDelete[i];
                                    long logId = dal != null ? dal.GetQsoLogId(current.id) : -1;
                                    if (dal != null) dal.Delete(current.id, forUndo: true);
                                    goneHere.Add(current);
                                    logIdsHere.Add(logId);
                                }
                            };
                            if (dal != null) dal.RunInTransaction(work); else work();
                        }
                        catch (Exception ex)
                        {
                            failure = ex.Message;
                            Log.Warn("Deleting " + (current != null ? (current.DXCall ?? "?") : "?") + " failed: "
                                     + ex.GetType().Name + ": " + ex.Message + " - the " + (last - first)
                                     + " QSO(s) of that block are all still in the log.");
                            break;
                        }

                        deleted.AddRange(goneHere);
                        logIds.AddRange(logIdsHere);

                        // Once per block: few enough that the dispatcher is never flooded.
                        report.Report(last);
                    }
                });
            }
            finally
            {
                _deletingQsos = false;
                ToggleUploadProgress(Visibility.Hidden);
                UploadProgressTitle = "";
                UploadProgress = "";
            }

            // THE ROWS COME OUT WITH THE HANDLER DETACHED, and this is why the delete was slow. Removing
            // from Qsos raises Qsos_CollectionChanged, which does the database delete ITSELF and then
            // rebuilds the worked-country cache, the cluster colours and four menu counts - per row. So
            // twelve rows meant twelve deletes of rows already deleted above, and twelve full rebuilds.
            // Detached, removed, re-attached, and everything refreshed ONCE at the end.
            //
            // The filtered view has to be told as well: with a callsign filter on, the grid is bound to
            // FilteredQsos, and rows removed only from Qsos stayed on screen after being deleted.
            try
            {
                if (Qsos != null) Qsos.CollectionChanged -= Qsos_CollectionChanged;
                foreach (QSO q in deleted)
                {
                    if (FilteredQsos != null) FilteredQsos.Remove(q);
                    if (Qsos != null) Qsos.Remove(q);
                }
            }
            finally
            {
                if (Qsos != null) Qsos.CollectionChanged += Qsos_CollectionChanged;
            }

            // Nothing may stay selected that no longer exists.
            try { QSODataGrid.UnselectAll(); QSODataGrid.UnselectAllCells(); }
            catch (Exception ex) { Log.Swallow(ex); }

            if (failure != null)
                HolyMessageBox.ShowError(
                    "Some QSOs could not be deleted.\n\n"
                    + failure + "\n\n"
                    + "They are still in your log — the table above is right.\n"
                    + HolyMessageBox.WhatToDo(failure, null),
                    "Delete QSOs", this);

            if (deleted.Count > 0)
                PushUndo(new UndoStep
                {
                    Deleted = deleted,
                    DeletedLogIds = logIds,
                    Label = string.Format("Deleted {0:N0} QSO{1}", deleted.Count, deleted.Count == 1 ? "" : "s"),
                });

            // Once, now, instead of once per row - the same work Qsos_CollectionChanged would have done.
            LastQSO = Qsos?.FirstOrDefault();
            UpdateNumOfQSOs();
            UpdateLotwMenuCount();
            UpdateQrzMenuCount();
            UpdateClublogMenuCount();
            UpdateEqslQueueIndicator();
            RebuildWorkedCountriesAndRefreshCluster();
        }

        // One QSO deleted in the Log Fixer, which has already asked. The table loses its row without a
        // reload (seconds on a big log). Undo is offered only for the log on screen, as Undo itself is.
        // Throws when the database refuses; nothing was changed then.
        internal void DeleteFromLogFixer(QSO qso)
        {
            long logId = dal.GetQsoLogId(qso.id);
            dal.Delete(qso.id, forUndo: logId == dal.ActiveLogId);
            if (logId != dal.ActiveLogId) return;

            try
            {
                // By id: after a reload the Fixer still holds the older objects.
                if (Qsos != null) Qsos.CollectionChanged -= Qsos_CollectionChanged;
                foreach (var list in new[] { FilteredQsos, Qsos })
                {
                    QSO shown = list == null ? null : list.FirstOrDefault(q => q.id == qso.id);
                    if (shown != null) list.Remove(shown);
                }
            }
            finally
            {
                if (Qsos != null) Qsos.CollectionChanged += Qsos_CollectionChanged;
            }

            PushUndo(new UndoStep
            {
                Deleted = new List<QSO> { qso },
                DeletedLogIds = new List<long> { logId },
                Label = "Deleted 1 QSO",
            });

            LastQSO = Qsos?.FirstOrDefault();
            UpdateNumOfQSOs();
            UpdateLotwMenuCount();
            UpdateQrzMenuCount();
            UpdateClublogMenuCount();
            UpdateEqslQueueIndicator();
            RebuildWorkedCountriesAndRefreshCluster();
        }

        // A QSO changed in the Log Fixer, where this window holds an older object of the same QSO.
        internal void ShowFixerEdit(QSO edited)
        {
            QSO shown = Qsos == null ? null : Qsos.FirstOrDefault(q => q.id == edited.id);
            if (shown == null) return;
            if (!ReferenceEquals(shown, edited)) LogVerifierWindow.TakeValues(edited, shown);
            RefreshLogTableMarks();
        }

        internal static void OpenQrzPage(string callsign)
        {
            string call = (callsign ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(call))
                return;
            try { Process.Start("https://www.qrz.com/db/" + call); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ONE WINDOW AT A TIME, and it belongs to this one. Opening a second for the same row would
        // leave two reports on screen with no way to tell which QSO each is about; asking again in
        // the window that is already up re-reads the row as it stands now.
        private AiQsoCheckWindow _aiCheckWindow;

        private void OpenAiQsoCheck(QSO qso)
        {
            if (qso == null) return;
            try
            {
                if (_aiCheckWindow != null)
                {
                    _aiCheckWindow.Close();
                    _aiCheckWindow = null;
                }

                var window = new AiQsoCheckWindow(qso, this);
                window.Closed += (s, e) => { if (ReferenceEquals(_aiCheckWindow, window)) _aiCheckWindow = null; };
                _aiCheckWindow = window;
                window.Show();
            }
            catch (Exception ex)
            {
                HolyMessageBox.ShowError(
                    "Could not open the AI check.\n\n"
                    + ex.Message + "\n\n"
                    + HolyMessageBox.WhatToDo(ex.Message, null),
                    "AI check", this);
            }
        }

        // TWO WAYS IN, AND EACH IS FOR A DIFFERENT MOMENT.
        //
        // RIGHT-CLICK, EDIT opens the Full View & Edit window - the same window the Log Workshop and
        // the Log Fixer open. Every field the log holds is on it: the locators, the zones, the
        // references, the county, the contest, the confirmations. That is the window for putting an
        // old contact right, when there is time to read.
        //
        // DOUBLE-CLICK still fills the form at the top of the main window, its boxes turned yellow -
        // see EditQsoInTheForm. That is the quick correction made between two calls, in the same
        // fields he logs in, with the same keys.
        //
        // Neither replaced the other, and the operator chooses by how he asks.
        private void EditQsoInFullView(QSO qso)
        {
            if (qso == null) return;

            // Offer to save (or discard) an in-progress new QSO first: the form at the top is not
            // touched by this window, but a half-typed QSO left standing there while he edits an old
            // one is a QSO nobody will remember to finish. Both choices go on to the edit.
            GuardUnsavedQso("edit the selected QSO");

            try
            {
                // The window writes the QSO itself - see QsoEditWindow.Save - so there is nothing to
                // save here, only the screens that show what it changed.
                var editor = new QsoEditWindow(qso) { Owner = this };
                if (editor.ShowDialog() != true) return;

                QSODataGrid.Items.Refresh();
                RebuildWorkedCountriesAndRefreshCluster();
                UpdateNumOfQSOs();
                UpdateMatrix();
            }
            catch (Exception ex)
            {
                HolyMessageBox.ShowError(
                    "That QSO could not be opened for editing.\n\n"
                    + ex.Message + "\n\n"
                    + HolyMessageBox.WhatToDo(ex.Message, null),
                    "Edit QSO", this);
            }
        }
    }
}
