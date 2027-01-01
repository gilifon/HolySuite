using HolyParser;
using DXCCManager;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HolyLogger
{
    // Date / Time entry rules for the Search window's editable cells.
    //
    // These REFUSE a badly formed value instead of quietly discarding it. The converters alone were
    // not enough: their ConvertBack returns Binding.DoNothing for junk, which leaves the stored value
    // safe but tells the operator nothing - the cell simply appears to accept "06:2" and moves on. A
    // failing rule keeps the cell in edit with a red border, so the value has to be corrected (or Esc
    // pressed to abandon the change) before the cell can be left.
    public class QsoDateRule : ValidationRule
    {
        internal static readonly string[] Accepted =
            { "dd-MM-yyyy", "dd/MM/yyyy", "dd.MM.yyyy", "yyyyMMdd", "yyyy-MM-dd" };

        public override ValidationResult Validate(object value, System.Globalization.CultureInfo culture)
        {
            string typed = (value as string)?.Trim();
            if (string.IsNullOrWhiteSpace(typed))
                return new ValidationResult(false, "A QSO must have a date — e.g. 19-04-2025.");

            return DateTime.TryParseExact(typed, Accepted,
                       System.Globalization.CultureInfo.InvariantCulture,
                       System.Globalization.DateTimeStyles.None, out DateTime _)
                ? ValidationResult.ValidResult
                : new ValidationResult(false, "Date must look like 19-04-2025.");
        }
    }

    public class QsoTimeRule : ValidationRule
    {
        internal static readonly string[] Accepted = { "HH:mm:ss", "HH:mm", "HHmmss", "HHmm" };

        public override ValidationResult Validate(object value, System.Globalization.CultureInfo culture)
        {
            string typed = (value as string)?.Trim();
            if (string.IsNullOrWhiteSpace(typed))
                return new ValidationResult(false, "A QSO must have a time — e.g. 06:22:00.");

            return DateTime.TryParseExact(typed, Accepted,
                       System.Globalization.CultureInfo.InvariantCulture,
                       System.Globalization.DateTimeStyles.None, out DateTime _)
                ? ValidationResult.ValidResult
                : new ValidationResult(false, "Time must look like 06:22 or 06:22:00.");
        }
    }

    public partial class SearchWindow : Window
    {
        private ObservableCollection<QSO> _allQsos;
        private System.Collections.Generic.List<SearchCountryItem> _allCountries;
        private ListCollectionView _countriesView;
        private string _countryFilter = "";
        private TextBox _countryEditBox;   // the ComboBox's internal editable text box

        // Clear button: blue when there is something to clear, gray (but still enabled) otherwise.
        private static readonly Brush ClearActiveBrush = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0));
        private static readonly Brush ClearIdleBrush   = new SolidColorBrush(Color.FromRgb(0x75, 0x75, 0x75));

        // The Search button's own blue and its darker edge, the pair it is given in the XAML. Held here
        // because the button now changes colour with the filters and something has to put them back.
        private static readonly Brush SearchActiveBrush = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0));
        private static readonly Brush SearchBorderBrush = new SolidColorBrush(Color.FromRgb(0x0D, 0x47, 0xA1));

        // A click on a callsign in the results opens that station's QRZ.com page in the default
        // browser — the callsign acts like a web link (hand cursor + "QRZ" tooltip in the XAML).
        // Gated on ClickCount==1 so a double-click opens the page once, not twice.
        private void OpenQrz(string callsign)
        {
            string call = (callsign ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(call)) return;
            try { System.Diagnostics.Process.Start("https://www.qrz.com/db/" + call); }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        // ===== Right-click row menu: Search QRZ / Edit / Delete / send-to-upload-queue =====

        private DataGridRow _hlRow;          // the row highlighted while its menu / editor is up
        private Brush _hlOrigBg;             // its own background, to restore afterwards (null if it had none)
        private bool _hlHadLocalBg;          // did it have a background of its own at all? see HighlightRow
        private bool _hlKeep;                // keep the highlight past the menu close (an editor is open)

        private void HighlightRow(DataGridRow row)
        {
            ClearHighlight();
            if (row == null) return;
            _hlRow = row;
            // Note whether the row had a background of its OWN, as opposed to one it merely picks up from
            // the grid's alternating colours or from the ticked-row trigger. Putting an inherited colour
            // back as a local one would freeze the row on it: a local value outranks a style trigger, so
            // unticking that row later would leave it looking selected for good.
            _hlHadLocalBg = row.ReadLocalValue(BackgroundProperty) != DependencyProperty.UnsetValue;
            _hlOrigBg = _hlHadLocalBg ? row.Background : null;
            row.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xE0, 0x82));   // clear amber
        }

        private void ClearHighlight()
        {
            if (_hlRow == null) return;
            if (_hlHadLocalBg) _hlRow.Background = _hlOrigBg;
            else _hlRow.ClearValue(BackgroundProperty);   // back to the trigger / alternating colour
            _hlRow = null; _hlOrigBg = null; _hlHadLocalBg = false;
        }

        private static T FindVisualParent<T>(DependencyObject child) where T : DependencyObject
        {
            while (child != null)
            {
                if (child is T t) return t;
                child = VisualTreeHelper.GetParent(child);
            }
            return null;
        }

        // ONE THING, NOT TWO. Highlighting a row and ticking its box are now the same act: clicking a row
        // highlights it and ticks it, Ctrl+clicking another adds that one too, and the tick boxes go on
        // working exactly as they did. The selection is the master and the ticks follow it.
        //
        // The PAPER QSL box is the exception and always will be: that tick is a fact about the contact -
        // a card in the drawer - not a way of choosing rows. A click on it must leave the selection
        // alone, or ticking a card would silently pick that row and drop every other.
        // THE SECOND HALF OF A DOUBLE-CLICK IS NOT A CLICK ON THIS WINDOW. A row in the Statistics window
        // opens this Workshop on its first click; when the operator double-clicks, the second click lands
        // on whatever row of the new Workshop is now under the pointer and ticked it. For one double-click
        // time after being opened from another window, a click on the grid is ignored.
        //
        // Marking the click handled is NOT enough: the grid's cells select their row on handled clicks
        // too, and the selection is what ticks. So the selection is frozen for the click and put back
        // from the ticks afterwards - the same thing the tick boxes do below.
        //
        // Judged by WHEN THE BUTTON WAS PRESSED (the click's own timestamp), not by when the click gets
        // here: the second click waits in the queue while this window is being built, and a slow open
        // would otherwise let it through.
        private DateTime _ignoreGridClicksUntil = DateTime.MinValue;
        private int _openedAtTick;
        private uint _doubleClickMs = 500;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetDoubleClickTime();

        public void IgnoreClicksBriefly()
        {
            uint ms = 500;
            try { ms = GetDoubleClickTime(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            _doubleClickMs = ms;
            _openedAtTick = Environment.TickCount;
            _ignoreGridClicksUntil = DateTime.UtcNow.AddMilliseconds(ms);
        }

        private void ResultsGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_ignoreGridClicksUntil != DateTime.MinValue &&
                (DateTime.UtcNow < _ignoreGridClicksUntil ||
                 unchecked(e.Timestamp - _openedAtTick) < (int)_doubleClickMs))
            {
                e.Handled = true;            // a tick box under the pointer is not toggled
                _selectionFrozen = true;     // the row WPF selects anyway is not turned into a tick
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { SyncSelectionFromPicks(); }   // selection back to what the ticks say
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                    finally { _selectionFrozen = false; }
                }), System.Windows.Threading.DispatcherPriority.Input);
                return;
            }
            var box = FindVisualParent<CheckBox>(e.OriginalSource as DependencyObject);
            if (box == null) return;

            // THE PICK BOX NEEDS THIS TOO, and letting it through here is what made ticking a row
            // impossible: WPF selects the row on mouse DOWN, that selection ticked the box through the
            // line above, and the click delivered on mouse UP then toggled the tick straight back off.
            // One click, and the row was left exactly as it started. Freezing the selection for the
            // length of the click leaves the box to do the ticking on its own, which is its whole job.
            //
            // Every box with a tick in it - the pick box and Paper QSL - keeps its hands off the selection.
            // Not enough to stop the ticks following: WPF still SELECTS the row the box sits in, so the
            // row would light up while its pick box stayed empty and the two would openly disagree. The
            // selection is put back the way it was, from the ticks, once the click has been delivered.
            _selectionFrozen = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { SyncSelectionFromPicks(); }        // the one place that knows how to do this quickly
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                finally { _selectionFrozen = false; }
            }), System.Windows.Threading.DispatcherPriority.Input);
        }

        // True while a click on a data checkbox is being delivered, so the selection that WPF makes
        // underneath it is not turned into ticks.
        private bool _selectionFrozen;
        private bool _syncingPicks;

        private void ResultsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_selectionFrozen || _syncingPicks) return;

            try
            {
                _syncingPicks = true;
                foreach (object item in e.RemovedItems)
                {
                    var q = item as QSO;
                    if (q != null) q.IsPicked = false;
                }
                foreach (object item in e.AddedItems)
                {
                    var q = item as QSO;
                    if (q != null) q.IsPicked = true;
                }
            }
            catch (Exception ex) { Log.Swallow(ex); }
            finally { _syncingPicks = false; }

            UpdatePickState();
        }

        // EDITING IS A DOUBLE-CLICK, and nothing else. The grid is held read-only so a single click can
        // do the one thing a single click should do - choose the row - without dropping a cell into edit
        // mode under the operator's hand. A double-click opens that cell, and the grid is closed again as
        // soon as the edit ends. Columns that are read-only in their own right stay read-only: the flag
        // below only lifts the grid-wide lock, it cannot make a computed column editable.
        private void ResultsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            try
            {
                var cell = FindVisualParent<DataGridCell>(e.OriginalSource as DependencyObject);
                if (cell == null || cell.Column == null || cell.Column.IsReadOnly) return;
                if (FindVisualParent<CheckBox>(e.OriginalSource as DependencyObject) != null) return;

                ResultsGrid.IsReadOnly = false;
                ResultsGrid.CurrentCell = new DataGridCellInfo(cell);
                ResultsGrid.BeginEdit();
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        // Whatever ended the edit - Enter, Esc, clicking away - the lock goes back on.
        private void RelockAfterEdit()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { ResultsGrid.IsReadOnly = true; }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void ResultsGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            var row = FindVisualParent<DataGridRow>(e.OriginalSource as DependencyObject);
            if (row == null)
            {
                // The column names, or the empty part of the table: only Choose Columns.
                if (FindVisualParent<System.Windows.Controls.Primitives.ScrollBar>(e.OriginalSource as DependencyObject) == null)
                {
                    var only = new ContextMenu { Style = (Style)CtxRes["CtxMenu"] };
                    only.Items.Add(ChooseColumnsItem());
                    only.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
                    only.PlacementTarget = ResultsGrid;
                    only.IsOpen = true;
                }
                e.Handled = true;
                return;
            }
            var qso = row.Item as QSO;
            if (qso == null) { e.Handled = true; return; }

            // A right-click that lands OUTSIDE the selection drops it. The menu always acts on what the
            // mouse is pointing at, so ticks left standing on rows elsewhere would be a trap - the
            // operator would be looking at one row while the menu spoke for a dozen others.
            if (!qso.IsPicked)
            {
                ClearPicks();
                UpdatePickState();
            }

            // With several rows ticked and the click landing on one of them, the menu speaks for the whole
            // selection - which the blue highlight already shows, so the single-row amber would only
            // muddle the picture and is left off.
            var picked = ResultsGrid.Items.OfType<QSO>().Where(q => q.IsPicked).ToList();
            bool many = picked.Count > 1 && qso.IsPicked;

            // Colour the row so it is unmistakable which QSO the menu (and the editor) act on.
            if (!many) HighlightRow(row);

            var menu = many ? BuildSelectionContextMenu(picked) : BuildRowContextMenu(qso, row);

            // Copy the cell under the mouse, or the selected rows. Added here because only this
            // handler knows which cell was right-clicked - see GridCopy.
            AddCopyItems(menu, ResultsGrid, e.OriginalSource, many ? (Action)null : () => CopyOneRow(qso));
            menu.Items.Add(new Separator { Style = (Style)CtxRes["CtxSep"] });
            menu.Items.Add(ChooseColumnsItem());
            AddDeleteAndClose(menu, qso, many ? picked : null);

            menu.Closed += (s, _) => { if (!_hlKeep) ClearHighlight(); _hlKeep = false; };
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            menu.PlacementTarget = ResultsGrid;
            menu.IsOpen = true;
            e.Handled = true;   // suppress any default context menu
        }

        // A separator and the two copy items, in the menu's own style. The twin of the main window's
        // AddCopyItems; both tables get the same two commands so the habit carries between them.
        private static void AddCopyItems(ContextMenu menu, DataGrid grid, object rightClickedOn, Action copyClicked)
        {
            if (menu == null || grid == null) return;
            try
            {
                var cell = GridCopy.CellFrom(rightClickedOn);
                string cellText = GridCopy.TextOf(cell);

                // The FIRST REAL MenuItem, not Items[0]: this menu opens with a title block naming the
                // QSO, so index 0 is not a MenuItem and the style came back null - which left the two
                // copy lines in the default font. The separator is matched the same way.
                Style itemStyle = null, sepStyle = null;
                foreach (object o in menu.Items)
                {
                    if (itemStyle == null && o is MenuItem) itemStyle = ((MenuItem)o).Style;
                    if (sepStyle == null && o is Separator) sepStyle = ((Separator)o).Style;
                    if (itemStyle != null && sepStyle != null) break;
                }

                menu.Items.Add(sepStyle == null ? new Separator() : new Separator { Style = sepStyle });
                menu.Items.Add(GridCopy.CopyCellItem(cellText, itemStyle));
                menu.Items.Add(GridCopy.CopyRowsItem(grid, itemStyle, copyClicked));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // "Copy this row" for a QSO that is not ticked. The table copies what is selected, so the row is
        // selected for the copy alone - with the ticks held off (_syncingPicks) - and the selection is then
        // put back from the ticks. Until 2026-12-27 the line was always grey here.
        private void CopyOneRow(QSO qso)
        {
            try
            {
                _syncingPicks = true;
                ResultsGrid.UnselectAll();
                ResultsGrid.SelectedItems.Add(qso);
                GridCopy.CopySelectedRows(ResultsGrid);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            finally { _syncingPicks = false; }
            SyncSelectionFromPicks();
        }

        // The same styled menu resources the main window's log right-click menu uses (rounded white card,
        // blue hover, red Delete). Parsed once, lazily.
        private ResourceDictionary _ctxRes;
        private ResourceDictionary CtxRes
        {
            get
            {
                if (_ctxRes == null)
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
    <Setter Property='Padding' Value='12,7'/>
    <Setter Property='Margin' Value='2,1'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template' Value='{StaticResource CtxItemTemplate}'/>
  </Style>
  <Style x:Key='CtxItemDanger' TargetType='MenuItem' BasedOn='{StaticResource CtxItem}'>
    <Setter Property='Foreground' Value='#C62828'/>
    <Setter Property='Template' Value='{StaticResource CtxItemDangerTemplate}'/>
  </Style>
  <Style x:Key='CtxSep' TargetType='Separator'>
    <Setter Property='Margin' Value='8,5'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Separator'>
          <Border Height='1' Background='#BDBDBD' SnapsToDevicePixels='True'/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";
                    _ctxRes = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(xaml);
                }
                return _ctxRes;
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

        // ONE AI WINDOW AT A TIME, and it belongs to this one. A second report for another row, side
        // by side with the first, is two windows the operator has to tell apart by reading them.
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

        private ContextMenu BuildRowContextMenu(QSO qso, DataGridRow row)
        {
            var res = CtxRes;
            var itemStyle = (Style)res["CtxItem"];
            var sepStyle = (Style)res["CtxSep"];
            var blue = (Brush)new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0));

            var menu = new ContextMenu { Style = (Style)res["CtxMenu"] };

            // Whose QSO this menu is about, spelled out at the top. Delete and the upload queue act
            // without a second look at the table, and the row underneath is half-covered by the menu
            // itself - so the callsign says it here, with date / band / mode beneath to pin down WHICH
            // contact with that station it is.
            menu.Items.Add(RowMenuParts.MakeMenuTitle(qso.DXCall, RowMenuParts.QsoSubtitle(qso)));
            menu.Items.Add(new Separator { Style = sepStyle });

            var qrz = new MenuItem { Header = "Search QRZ", Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            qrz.Click += (s, e) => OpenQrz(qso.DXCall);
            qrz.ToolTip = "Open this callsign's page on QRZ.com, in your browser.";
            menu.Items.Add(qrz);

            // ONE QSO, READ BY AN AI. Reports only; it never writes to the log. The same item, with the
            // same caption, sits in the main window's row menu and in Verify's.
            var ai = new MenuItem { Header = RowMenuParts.MakeAiHeader(), Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            ai.Click += (s, e) =>
            {
                _hlKeep = true;
                Dispatcher.BeginInvoke(new Action(() => OpenAiQsoCheck(qso)),
                                       System.Windows.Threading.DispatcherPriority.Background);
            };
            ai.ToolTip = "Let an AI look for mistakes in this QSO. It does not change anything in your log.";
            menu.Items.Add(ai);

            // ONE QSO TO ADIF - see the same item in the main window's row menu. Deferred for the same
            // reason as Edit and Delete below.
            var export = new MenuItem { Header = "Export to ADIF…", Style = itemStyle, Icon = MakeMenuGlyph("\uE74E", blue) };
            export.Click += (s, e) =>
            {
                _hlKeep = true;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { ExportQsosToAdif(new List<QSO> { qso }); }
                    finally { _hlKeep = false; ClearHighlight(); }
                }), System.Windows.Threading.DispatcherPriority.Background);
            };
            export.ToolTip = "Save this QSO in an ADIF file, to send to someone or to open in another program.";
            menu.Items.Add(export);

            // Into another log (his request, 2026-12-08) - the same item as in the main window's row menu.
            var copyToLog = new MenuItem { Header = "Copy to another log…", Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            copyToLog.Click += (s, e) =>
            {
                _hlKeep = true;
                Dispatcher.BeginInvoke(new Action(async () =>
                {
                    try { await CopyToLog.Run(this, DataAccess.GetInstance(), new List<QSO> { qso }, 0, null, 1, null); }
                    catch (Exception ex) { Log.Swallow(ex); }
                    finally { _hlKeep = false; ClearHighlight(); }
                }), System.Windows.Threading.DispatcherPriority.Background);
            };
            copyToLog.ToolTip = "Put a copy of this QSO in another one of your logs. It stays in this log too.";
            menu.Items.Add(copyToLog);

            // Edit / Delete are deferred until the menu has fully closed (the editor is modal; running it
            // while the menu is still dismissing and holding mouse capture leaves it unable to take the
            // click). _hlKeep keeps the row highlighted across the close.
            // "Edit & Full View" with Edit in bold (his wish, 2026-12-22): people did not see that this
            // is where a QSO is edited when the words were "Full View & Edit".
            var editHeader = new TextBlock();
            editHeader.Inlines.Add(new System.Windows.Documents.Run("Edit") { FontWeight = FontWeights.Bold });
            editHeader.Inlines.Add(new System.Windows.Documents.Run(" & Full View"));
            var edit = new MenuItem { Header = editHeader, Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            edit.Click += (s, e) =>
            {
                _hlKeep = true;
                Dispatcher.BeginInvoke(new Action(() => EditQso(qso, row)), System.Windows.Threading.DispatcherPriority.Background);
            };
            edit.ToolTip = "Open this QSO to see all its details and change them.";
            menu.Items.Add(edit);

            menu.Items.Add(new Separator { Style = sepStyle });

            var header = new MenuItem { Header = "Send to upload queue for:", Style = itemStyle, IsEnabled = false, Icon = MakeMenuGlyph("", blue) };
            header.ToolTip = "Tick the services, then press OK. This QSO will wait in the queue of each one, even if it was sent before.";
            ToolTipService.SetShowOnDisabled(header, true);
            menu.Items.Add(header);

            // Real CheckBox controls (not checkable menu items) so each logger shows a visible box. Hosting
            // them directly in the menu keeps it open while you tick several, until OK.
            var s0 = Properties.Settings.Default;
            var cbLotw = RowMenuParts.MakeServiceCheck("LoTW", s0.UseLotwService);
            var cbQrz  = RowMenuParts.MakeServiceCheck("QRZ", s0.UseQrzLogbook);
            var cbEqsl = RowMenuParts.MakeServiceCheck("eQSL", s0.UseEqslService);
            var cbClub = RowMenuParts.MakeServiceCheck("Club Log", s0.UseClublogService);
            menu.Items.Add(RowMenuParts.MakeServiceGrid(cbLotw, cbQrz, cbEqsl, cbClub));

            var ok = new Button
            {
                Content = "OK",
                Width = 80,
                FontSize = 16,
                Padding = new Thickness(10, 4, 10, 4),
                Cursor = Cursors.Hand
            };
            ok.Click += (s, e) =>
            {
                QueueForUpload(qso, cbLotw.IsChecked == true, cbQrz.IsChecked == true,
                               cbEqsl.IsChecked == true, cbClub.IsChecked == true);
                menu.IsOpen = false;
            };
            menu.Items.Add(CentredButton(ok));

            return menu;
        }

        // CHOOSE COLUMNS, as in the main window's log table, with a choice of its own (his request, 2026-12-27).
        // Deferred like Edit: a dialog opened while the menu is still closing cannot take the click.
        private MenuItem ChooseColumnsItem()
        {
            var item = new MenuItem
            {
                Header = "Choose Columns…",
                Style = (Style)CtxRes["CtxItem"],
                ToolTip = "Choose which columns the Log Workshop shows.",
                Icon = MakeMenuGlyph("\uE71D", new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0)))
            };
            item.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                new ChooseColumnsWindow(LogTableColumns.Workshop, Properties.Settings.Default.WorkshopColumnsChosen, SetColumnsChosen)
                    { Owner = this }.ShowDialog()), System.Windows.Threading.DispatcherPriority.Background);
            return item;
        }

        private void SetColumnsChosen(string choice)
        {
            Properties.Settings.Default.WorkshopColumnsChosen = choice;
            SettingsFlush.RequestSave();
            LogTableColumns.ScrollTo(ResultsGrid, ApplyChosenColumns());
        }

        // His ticks, and the columns of the search boxes in use (ShowFilterColumn), ticked or not.
        private DataGridColumn ApplyChosenColumns() =>
            LogTableColumns.Workshop.Apply(ResultsGrid, Properties.Settings.Default.WorkshopColumnsChosen,
                                           col => _filterColumnsInUse.Contains(col));

        // THE END OF BOTH MENUS: Delete, then Close, the lowest of all (his word, 2026-12-27), as in the main
        // window's log table. Added by the click itself, after the copy lines.
        private void AddDeleteAndClose(ContextMenu menu, QSO qso, List<QSO> picked)
        {
            var res = CtxRes;
            var sepStyle = (Style)res["CtxSep"];
            var dangerStyle = (Style)res["CtxItemDanger"];
            var red = (Brush)new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28));

            menu.Items.Add(new Separator { Style = sepStyle });
            if (picked == null)
            {
                var del = new MenuItem { Header = "Delete", Style = dangerStyle, Icon = MakeMenuGlyph("", red) };
                del.Click += (s, e) =>
                {
                    _hlKeep = true;
                    Dispatcher.BeginInvoke(new Action(() => DeleteQso(qso)), System.Windows.Threading.DispatcherPriority.Background);
                };
                del.ToolTip = "Remove this QSO from the log. You are asked first, and Undo can bring it back.";
                menu.Items.Add(del);
            }
            else
            {
                int n = picked.Count;
                var del = new MenuItem { Header = $"Delete these {n:N0} QSOs", Style = dangerStyle, Icon = MakeMenuGlyph("", red) };
                del.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() => DeleteQsos(picked)),
                                                              System.Windows.Threading.DispatcherPriority.Background);
                del.ToolTip = "Remove these QSOs from the log. You are asked first, and Undo can bring them back.";
                menu.Items.Add(del);
            }
            menu.Items.Add(new Separator { Style = sepStyle });
            menu.Items.Add(CentredButton(RowMenuParts.MakeCloseButton(menu)));
        }

        // A button in the middle of the card, whatever width the menu turns out to be.
        private static Button CentredButton(Button button)
        {
            button.HorizontalAlignment = HorizontalAlignment.Center;
            button.Margin = new Thickness(8, 6, 8, 4);
            return button;
        }

        // The menu for a MULTI-ROW selection: opened by right-clicking a row that is part of it.
        //
        // Deliberately a different menu, not the single-row one with different wording. Edit and Search QRZ
        // are absent: they act on one contact, and offering them while seven rows are lit invites a click
        // that would quietly apply to only one of them. Every item here names the count, so what the menu
        // is about to touch is never in doubt.
        private ContextMenu BuildSelectionContextMenu(List<QSO> picked)
        {
            var res = CtxRes;
            var itemStyle = (Style)res["CtxItem"];
            var sepStyle = (Style)res["CtxSep"];
            var blue = (Brush)new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0));
            int n = picked.Count;

            var menu = new ContextMenu { Style = (Style)res["CtxMenu"] };

            // Title line: what the whole menu is talking about, with the first few callsigns under it so
            // the selection can be recognised without counting rows behind the menu.
            string names = string.Join(", ", picked.Take(6).Select(q => q.DXCall));
            if (n > 6) names += $", … (+{n - 6:N0} more)";
            menu.Items.Add(RowMenuParts.MakeMenuTitle($"{n:N0} QSOs selected", names));
            menu.Items.Add(new Separator { Style = sepStyle });

            var export = new MenuItem { Header = $"Export these {n:N0} to ADIF…", Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            // Deferred like Edit/Delete below: a modal file dialog opened while the menu is still
            // dismissing (and holding mouse capture) cannot take the click.
            export.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() => ExportQsosToAdif(picked)),
                                                             System.Windows.Threading.DispatcherPriority.Background);
            export.ToolTip = "Save these QSOs in one ADIF file, to send to someone or to open in another program.";
            menu.Items.Add(export);

            var copyToLog = new MenuItem { Header = $"Copy these {n:N0} to another log…", Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            copyToLog.Click += (s, e) => Dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await CopyToLog.Run(this, DataAccess.GetInstance(), picked, 0, null, picked.Count, null); }
                catch (Exception ex) { Log.Swallow(ex); }
            }), System.Windows.Threading.DispatcherPriority.Background);
            copyToLog.ToolTip = "Put a copy of these QSOs in another one of your logs. They stay in this log too.";
            menu.Items.Add(copyToLog);

            // GROUP EDIT (his request, 2026-12-17): only the fields that are the same for a whole group.
            // "Edit" in bold, as in the menu for one QSO (his wish, 2026-12-22).
            var groupEditHeader = new TextBlock();
            groupEditHeader.Inlines.Add(new System.Windows.Documents.Run("Edit") { FontWeight = FontWeights.Bold });
            groupEditHeader.Inlines.Add(new System.Windows.Documents.Run($" these {n:N0} QSOs…"));
            var groupEdit = new MenuItem { Header = groupEditHeader, Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            groupEdit.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() => GroupEdit(picked)),
                                                                System.Windows.Threading.DispatcherPriority.Background);
            groupEdit.ToolTip = "Change the same detail in all these QSOs at once.";
            menu.Items.Add(groupEdit);

            var clear = new MenuItem { Header = "Clear selection", Style = itemStyle, Icon = MakeMenuGlyph("", blue) };
            clear.Click += (s, e) => { ClearPicks(); UpdatePickState(); };
            clear.ToolTip = "Untick all the QSOs. Nothing is deleted.";
            menu.Items.Add(clear);

            menu.Items.Add(new Separator { Style = sepStyle });

            var header = new MenuItem { Header = $"Send these {n:N0} to upload queue for:", Style = itemStyle, IsEnabled = false, Icon = MakeMenuGlyph("", blue) };
            header.ToolTip = "Tick the services, then press OK. These QSOs will wait in the queue of each one, even if they were sent before.";
            ToolTipService.SetShowOnDisabled(header, true);
            menu.Items.Add(header);

            var s0 = Properties.Settings.Default;
            var cbLotw = RowMenuParts.MakeServiceCheck("LoTW", s0.UseLotwService);
            var cbQrz  = RowMenuParts.MakeServiceCheck("QRZ", s0.UseQrzLogbook);
            var cbEqsl = RowMenuParts.MakeServiceCheck("eQSL", s0.UseEqslService);
            var cbClub = RowMenuParts.MakeServiceCheck("Club Log", s0.UseClublogService);
            menu.Items.Add(RowMenuParts.MakeServiceGrid(cbLotw, cbQrz, cbEqsl, cbClub));

            var ok = new Button
            {
                Content = "OK",
                Width = 80,
                FontSize = 16,
                Padding = new Thickness(10, 4, 10, 4),
                Cursor = Cursors.Hand
            };
            ok.Click += (s, e) =>
            {
                QueueForUpload(picked, cbLotw.IsChecked == true, cbQrz.IsChecked == true,
                               cbEqsl.IsChecked == true, cbClub.IsChecked == true);
                menu.IsOpen = false;
            };
            menu.Items.Add(CentredButton(ok));

            return menu;
        }

        // Puts the QSO into the chosen services' upload queues (status 0 = pending). Always allowed - even
        // if already sent - so an edited QSO can be re-sent; the uploader reads the QSO's CURRENT fields.
        private void QueueForUpload(QSO qso, bool lotw, bool qrz, bool eqsl, bool club)
        {
            var dal = DataAccess.GetInstance();
            if (dal == null || qso == null) return;
            var done = new List<string>();
            try
            {
                // The QSO OBJECT is set as well as the database row: this window searches these very
                // objects, so leaving them behind is how "Uploaded to: Not sent" went on listing a QSO
                // that had just been queued - or stopped listing one after the queue was cleared.
                if (lotw) { dal.SetLotwStatus(qso.id, 0);    qso.LotwStatus = 0;    done.Add("LoTW"); }
                if (qrz)  { dal.SetQrzStatus(qso.id, 0);     qso.QrzStatus = 0;     done.Add("QRZ"); }
                if (eqsl) { dal.SetEqslStatus(qso.id, 0);    qso.EqslStatus = 0;    done.Add("eQSL"); }
                if (club) { dal.SetClublogStatus(qso.id, 0); qso.ClublogStatus = 0; done.Add("Club Log"); }
            }
            catch (Exception ex) { Log.Swallow(ex); }

            if (done.Count > 0)
            {
                HolyMessageBox.Show($"{qso.DXCall} queued for upload to: {string.Join(", ", done)}.",
                    "Upload queue", HolyMsgType.Info, this);
                RunSearch();      // it is not "Not sent" any more, so it must not be listed as such
                TellMainWindowQueuesChanged();
            }
            else
                HolyMessageBox.Show("Tick at least one logger first.", "Upload queue", HolyMsgType.Info, this);
        }

        // The same thing for a whole selection. One message at the end rather than one per QSO - fifty
        // dialogs to dismiss would be its own kind of failure.
        //
        // The writing happens off the UI thread, behind a busy sign, and the search is run again when it
        // is done: the rows just queued are no longer "Not sent", so leaving them listed under that
        // filter would be the window stating something it knows to be untrue.
        private async void QueueForUpload(List<QSO> qsos, bool lotw, bool qrz, bool eqsl, bool club)
        {
            if (qsos == null || qsos.Count == 0) return;
            if (!lotw && !qrz && !eqsl && !club)
            {
                HolyMessageBox.Show("Tick at least one logger first.", "Upload queue", HolyMsgType.Info, this);
                return;
            }

            var dal = DataAccess.GetInstance();
            if (dal == null) return;

            var done = new List<string>();
            if (lotw) done.Add("LoTW");
            if (qrz)  done.Add("QRZ");
            if (eqsl) done.Add("eQSL");
            if (club) done.Add("Club Log");

            var ids = qsos.Where(q => q != null).Select(q => q.id).ToList();
            int queued = 0;

            ShowBusy($"Adding {ids.Count:N0} QSO{(ids.Count == 1 ? "" : "s")} to the queue…");
            try
            {
                await System.Threading.Tasks.Task.Run(() =>
                {
                    // One transaction per service rather than one per QSO - see SetUploadStatusForMany.
                    if (lotw) queued = dal.SetUploadStatusForMany(ids, "lotw", 0);
                    if (qrz)  queued = Math.Max(queued, dal.SetUploadStatusForMany(ids, "qrz", 0));
                    if (eqsl) queued = Math.Max(queued, dal.SetUploadStatusForMany(ids, "eqsl", 0));
                    if (club) queued = Math.Max(queued, dal.SetUploadStatusForMany(ids, "clublog", 0));
                });

                // The objects this window searches, brought in step with what was just written.
                foreach (var q in qsos)
                {
                    if (q == null) continue;
                    if (lotw) q.LotwStatus = 0;
                    if (qrz)  q.QrzStatus = 0;
                    if (eqsl) q.EqslStatus = 0;
                    if (club) q.ClublogStatus = 0;
                }
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                HideBusy();
                HolyMessageBox.Show("These QSOs could not be queued.\n\n" + ex.Message,
                    "Upload queue", HolyMsgType.Warning, this);
                return;
            }
            HideBusy();

            int failed = ids.Count - queued;
            string message = $"{queued:N0} QSO{(queued == 1 ? "" : "s")} queued for upload to: {string.Join(", ", done)}.";
            if (failed > 0) message += $"\n\n{failed:N0} could not be queued.";
            HolyMessageBox.Show(message, "Upload queue", failed > 0 ? HolyMsgType.Warning : HolyMsgType.Info, this);

            RunSearch();          // the list now shows what is true after the queueing
            UpdatePickState();
            TellMainWindowQueuesChanged();
        }

        // The Tools menu counts the queues, and it counted them at startup. Queueing from here has to say
        // so, or the menu keeps a number that stopped being true the moment OK was pressed.
        private void TellMainWindowQueuesChanged()
        {
            try { (Application.Current?.MainWindow as MainWindow)?.RefreshUploadQueueCounts(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The busy sign over the results area. Shown for work that writes to the log and cannot be
        // instant; the window stays on screen so the operator can see what is being worked on.
        private void ShowBusy(string what)
        {
            try
            {
                BusyText.Text = what;
                BusyOverlay.Visibility = Visibility.Visible;
                // Painted before the work starts, or the sign appears only after the work it announces.
                Dispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.Render);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void HideBusy()
        {
            try { BusyOverlay.Visibility = Visibility.Collapsed; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Deleting a whole selection. One confirmation for the batch, and ONE undo step: undoing a
        // fifty-row delete fifty times over is not an undo the operator would trust.
        private void DeleteQsos(List<QSO> qsos)
        {
            if (qsos == null || qsos.Count == 0) return;
            if (qsos.Count == 1) { DeleteQso(qsos[0]); return; }

            try
            {
                // The confirmation names callsigns, not just a number: "delete 12 QSOs" is easy to agree
                // to without checking, and the ticks may have been made minutes ago.
                string preview = string.Join(", ", qsos.Take(10).Select(q => q.DXCall));
                if (qsos.Count > 10) preview += $", … (+{qsos.Count - 10:N0} more)";

                bool ok = HolyMessageBox.ShowConfirm(
                    $"Delete these {qsos.Count:N0} QSOs?\n\n{preview}\n\nYou can still undo it afterwards with the Undo button.",
                    "Delete QSOs", HolyMsgType.Warning, this);
                if (!ok) return;

                var dal = DataAccess.GetInstance();
                var bound = ResultsGrid.DataContext as ObservableCollection<QSO>;
                if (dal == null) throw new InvalidOperationException("The database is not open.");

                // The log first, and all or none: the rows leave the table only when they are really gone.
                var deleted = new List<QSO>(qsos);
                List<long> logIds = dal.DeleteQsos(deleted);
                foreach (var q in deleted)
                {
                    bound?.Remove(q);
                    _allQsos?.Remove(q);
                    q.IsPicked = false;
                }

                try { ResultsGrid.Items.Refresh(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                UpdatePickState();

                _undo.Push(new EditStep
                {
                    IsDelete = true,
                    BatchQsos = deleted,
                    BatchLogIds = logIds,
                    Label = $"deleted {deleted.Count:N0} QSOs"
                });
                UpdateUndoButton();
                TB_Status.Text = $"Deleted {deleted.Count:N0} QSOs.  Press Undo to restore them.";
            }
            catch (Exception ex) { HolyMessageBox.ShowError(
                "The QSOs could not be deleted.\n\n"
                + ex.Message + "\n\n"
                + "They are still in your log.\n"
                + HolyMessageBox.WhatToDo(ex.Message, null),
                "Delete QSOs", this); }
            finally { _hlKeep = false; ClearHighlight(); }
        }

        // GROUP EDIT (his request, 2026-12-17): one value written into the same field of every selected
        // QSO, for the few fields that are normally the same for a whole group (GroupEditWindow says
        // which). One confirmation, one write (all or none), and ONE undo step - like a group delete.
        private void GroupEdit(List<QSO> qsos)
        {
            if (qsos == null || qsos.Count == 0) return;
            try
            {
                var dlg = new GroupEditWindow(qsos) { Owner = this };
                if (dlg.ShowDialog() != true || dlg.Result == null) return;
                var chosen = dlg.Result;

                // Only the QSOs where something really changes are touched (and counted).
                var props = chosen.Keys.ToDictionary(k => k, k => typeof(QSO).GetProperty(k));
                var touched = new List<QSO>();
                var befores = new List<Dictionary<string, string>>();
                foreach (var q in qsos)
                {
                    var before = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var pair in chosen)
                    {
                        string was = props[pair.Key].GetValue(q) as string;
                        if (!string.Equals((was ?? string.Empty).Trim(), pair.Value, StringComparison.Ordinal))
                            before[pair.Key] = was;
                    }
                    if (before.Count == 0) continue;
                    touched.Add(q);
                    befores.Add(before);
                }

                if (touched.Count == 0)
                {
                    HolyMessageBox.Show("Nothing to change: the selected QSOs already have these values.",
                                        "Edit QSOs", HolyMsgType.Info, this);
                    return;
                }

                var text = new StringBuilder();
                text.AppendLine($"Change {touched.Count:N0} QSOs:");
                text.AppendLine();
                foreach (var pair in chosen)
                    text.AppendLine("    " + GroupEditWindow.LabelOf(pair.Key) + "  →  "
                                    + (pair.Value.Length == 0 ? "(empty)" : pair.Value));

                // A station callsign this log has never held becomes one of its callsigns.
                var dal = DataAccess.GetInstance();
                if (dal == null) return;
                if (chosen.TryGetValue("MyCall", out string newCall))
                {
                    long logId = dal.GetQsoLogId(touched[0].id);
                    if (logId > 0 && !dal.LogAcceptsCallsign(logId, newCall))
                    {
                        text.AppendLine();
                        text.AppendLine(newCall + " is new in this log. It will be added to the log's station callsigns.");
                    }
                }
                text.AppendLine();
                text.Append("You can undo it afterwards with the Undo button.");

                if (!HolyMessageBox.ShowConfirm(text.ToString(), "Edit QSOs", HolyMsgType.Warning, this))
                    return;

                // Change in memory, then write all of them in one go. If the write fails nothing is
                // saved, so the memory copies are put back too.
                foreach (var q in touched)
                    foreach (var pair in chosen)
                        props[pair.Key].SetValue(q, pair.Value);
                try
                {
                    dal.UpdateMany(touched);
                }
                catch
                {
                    for (int i = 0; i < touched.Count; i++)
                        foreach (var pair in befores[i])
                            props[pair.Key].SetValue(touched[i], pair.Value);
                    throw;
                }

                try { ResultsGrid.Items.Refresh(); } catch (Exception swallowed) { Log.Swallow(swallowed); }

                string fieldNames = string.Join(", ", chosen.Keys.Select(GroupEditWindow.LabelOf));
                _undo.Push(new EditStep
                {
                    BatchEditQsos = touched,
                    BatchEditBefore = befores,
                    Label = $"edited {touched.Count:N0} QSOs ({fieldNames})"
                });
                UpdateUndoButton();
                TB_Status.Text = $"Changed {touched.Count:N0} QSOs.  Press Undo to put them back.";
                Log.Step($"GROUP EDIT: {touched.Count} QSOs, " + string.Join(", ", chosen.Select(p => p.Key + "=" + p.Value)));

                OfferGroupReupload(touched);
            }
            catch (Exception ex)
            {
                HolyMessageBox.ShowError(
                    "The QSOs could not be changed.\n\n"
                    + ex.Message + "\n\n"
                    + "Nothing in your log was changed.\n"
                    + HolyMessageBox.WhatToDo(ex.Message, null),
                    "Edit QSOs", this);
            }
        }

        // Same offer as after a single correction (OfferReupload), asked once for the whole group.
        private void OfferGroupReupload(List<QSO> qsos)
        {
            var s = Properties.Settings.Default;
            var names = new List<string>();
            if (s.UseLotwService)    names.Add("LoTW");
            if (s.UseEqslService)    names.Add("eQSL");
            if (s.UseQrzLogbook)     names.Add("QRZ Logbook");
            if (s.UseClublogService) names.Add("Club Log");
            if (names.Count == 0) return;

            bool anySent = qsos.Any(q => q.LotwStatus == 1 || q.EqslStatus == 1 || q.QrzStatus == 1 || q.ClublogStatus == 1);
            string msg = $"Send the {qsos.Count:N0} changed QSOs to {string.Join(", ", names)}?"
                       + (anySent ? "\n\nSome were already uploaded. A service may ignore a repeat upload." : "")
                       + "\n\nPut them back in the upload queue?";
            if (!HolyMessageBox.ShowConfirm(msg, "Upload the changed QSOs?", HolyMsgType.Info, this)) return;

            try
            {
                var dal = DataAccess.GetInstance();
                if (dal == null) return;
                foreach (var q in qsos)
                {
                    if (s.UseLotwService)    { dal.SetLotwStatus(q.id, 0);    q.LotwStatus = 0; }
                    if (s.UseEqslService)    { dal.SetEqslStatus(q.id, 0);    q.EqslStatus = 0; }
                    if (s.UseQrzLogbook)     { dal.SetQrzStatus(q.id, 0);     q.QrzStatus = 0; }
                    if (s.UseClublogService) { dal.SetClublogStatus(q.id, 0); q.ClublogStatus = 0; }
                }
                try { ResultsGrid.Items.Refresh(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                TB_Status.Text = $"{qsos.Count:N0} QSOs queued for upload to {string.Join(", ", names)}.";
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                TB_Status.Text = "Could not queue the QSOs for upload: " + ex.Message;
            }
        }

        // Writes just the selected QSOs to an ADIF file, through the same generator the File menu's export
        // uses - so the selection exports with exactly the same fields and formats as a whole log would.
        private void ExportQsosToAdif(List<QSO> qsos)
        {
            if (qsos == null || qsos.Count == 0) return;
            if (!AdifNotice.GoOn(qsos, TB_TitleLog.Text, this, AfterLogFixer)) return;
            try
            {
                // The carried ADIF fields are not loaded with the log - they are most of its weight and
                // no screen shows them - so they are fetched here for the QSOs being written out.
                try { DataAccess.GetInstance()?.FillCarriedAdif(qsos); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                string adif = HolyParser.Services.GenerateAdif(qsos, Contests.ContestService.Active?.CabrilloName,
                                                               includeImportedFields: true);
                var save = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "ADIF File|*.adi",
                    DefaultExt = "adi",
                    Title = qsos.Count == 1 ? "Export the QSO with " + qsos[0].DXCall : $"Export {qsos.Count:N0} selected QSOs",
                    FileName = RowMenuParts.AdifFileName(qsos)
                };
                if (save.ShowDialog() != true) return;

                System.IO.File.WriteAllText(save.FileName, adif);
                HolyMessageBox.ShowSuccess($"{qsos.Count:N0} QSO{(qsos.Count == 1 ? "" : "s")} exported.\n\nADIF version: {HolyParser.Services.AdifFileVersion}",
                                           "Export ADIF", this);
                TB_Status.Text = qsos.Count == 1
                    ? $"Exported the QSO with {qsos[0].DXCall} to {System.IO.Path.GetFileName(save.FileName)}."
                    : $"Exported {qsos.Count:N0} selected QSOs to {System.IO.Path.GetFileName(save.FileName)}.";
            }
            catch (Exception ex) { HolyMessageBox.ShowError("Export failed: " + ex.Message, "Export ADIF", this); }
        }

        private void EditQso(QSO qso, DataGridRow row)
        {
            try
            {
                Rect rect = default(Rect);
                try
                {
                    // The row's screen rectangle, converted to WPF (DIP) units so the editor can place
                    // itself above/below it correctly on high-DPI displays.
                    var src = PresentationSource.FromVisual(row);
                    if (row != null && src != null)
                    {
                        var m = src.CompositionTarget.TransformFromDevice;
                        Point tl = m.Transform(row.PointToScreen(new Point(0, 0)));
                        Point br = m.Transform(row.PointToScreen(new Point(row.ActualWidth, row.ActualHeight)));
                        rect = new Rect(tl, br);
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                var dlg = new QsoEditWindow(qso, rect) { Owner = this };
                bool? res = dlg.ShowDialog();
                if (res == true)
                {
                    try { ResultsGrid.Items.Refresh(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                }
            }
            finally { _hlKeep = false; ClearHighlight(); }
        }

        // Delete asks for confirmation first, and is ALSO undo-able (it goes on the same Undo stack as
        // edits) as a second safety net. The QSO's log is captured first so Undo restores it to the right log.
        private void DeleteQso(QSO qso)
        {
            try
            {
                bool ok = HolyMessageBox.ShowConfirm(
                    $"Delete this QSO with {qso.DXCall} on {qso.Date}?\n\nYou can still undo it afterwards with the Undo button.",
                    "Delete QSO", HolyMsgType.Warning, this);
                if (!ok) return;

                var dal = DataAccess.GetInstance();
                long logId = dal?.GetQsoLogId(qso.id) ?? -1;

                dal?.Delete(qso.id, forUndo: true);
                (ResultsGrid.DataContext as ObservableCollection<QSO>)?.Remove(qso);
                _allQsos?.Remove(qso);
                try { ResultsGrid.Items.Refresh(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                UpdatePickState();   // a row just left the table; the count and header box must follow

                _undo.Push(new EditStep
                {
                    Qso = qso,
                    IsDelete = true,
                    LogId = logId,
                    Label = $"deleted {qso.DXCall} on {qso.Date}"
                });
                UpdateUndoButton();
                TB_Status.Text = $"Deleted {qso.DXCall}.  Press Undo to restore it.";
            }
            catch (Exception ex) { HolyMessageBox.ShowError(
                "The QSO could not be deleted.\n\n"
                + ex.Message + "\n\n"
                + "It is still in your log.\n"
                + HolyMessageBox.WhatToDo(ex.Message, null),
                "Delete QSO", this); }
            finally { _hlKeep = false; ClearHighlight(); }
        }

        // logName names the log being searched, and is shown in the title bar. Any log can be searched
        // now - from the Log Manager, without activating it - so a window that just said "Log Search"
        // would leave you guessing whose QSOs you were about to edit.
        public SearchWindow(ObservableCollection<QSO> qsos, string logName = null)
        {
            InitializeComponent();
            RightClickHint.MarkRows(ResultsGrid);   // the menu pointer on the rows: they have a right-click menu
            DateTimeSort.Attach(ResultsGrid, "Date", "Time");   // date + time sort together
            _allQsos = qsos;

            string titleLog = string.IsNullOrWhiteSpace(logName) ? "(unnamed log)" : logName.Trim();
            TB_TitleLog.Text = titleLog;          // the bold half of the custom caption
            Title = "Log Workshop — " + titleLog;   // taskbar / Alt-Tab still use the plain Title

            // Every country of today, A-Z, whatever the log calls it, and the deleted ones this log has.
            _allCountries = SearchCountryItem.FullListFor(_allQsos);

            // One extra row at the top, "Deleted countries", when the log has any: picking it and
            // pressing Search finds every QSO with a country that is no longer on the DXCC list
            // (his request, 2026-12-21). It only appears when there is something for it to find.
            if (_allQsos.Any(q => DXCCManager.DeletedEntities.IsDeleted(SearchCountryItem.NumberOf(q))))
                _allCountries.Insert(0, SearchCountryItem.DeletedGroup());

            _countriesView = new ListCollectionView(_allCountries);
            string fitsFor = null; System.Collections.Generic.HashSet<SearchCountryItem> fits = null;
            _countriesView.Filter = o =>
            {
                if (string.IsNullOrEmpty(_countryFilter)) return true;
                var item = (SearchCountryItem)o;
                int code; string name;
                ReadCountryText(_countryFilter, out code, out name);

                // Both are prefix matches, so 33 narrows to 336 (Israel) and everything else
                // beginning 33, exactly as Isr narrows to Israel.
                if (code > 0 && name.Length > 0) return item.Code == code;   // a country already picked
                if (code > 0) return item.CodeText.StartsWith(code.ToString(), StringComparison.Ordinal);
                if (fits == null || fitsFor != name)
                {
                    fitsFor = name;
                    fits = new System.Collections.Generic.HashSet<SearchCountryItem>(SearchCountryItem.Offer(_allCountries, name));
                }
                return fits.Contains(item);
            };
            CB_Country.ItemsSource = _countriesView;

            // Attach TextChanged to the internal editable text box (for filter updates)
            CB_Country.Loaded += (sender, ev) =>
            {
                _countryEditBox = CB_Country.Template.FindName("PART_EditableTextBox", CB_Country) as TextBox;
                if (_countryEditBox != null)
                    _countryEditBox.TextChanged += OnCountryTextChanged;
            };

            // When the country dropdown is open, the ComboBox has mouse capture, so a normal
            // Click on the Clear button is swallowed by the popup-close (first click only
            // closes the list). This purpose-built event fires for a press outside the
            // captured element, letting us run Clear on that very first click.
            Mouse.AddPreviewMouseDownOutsideCapturedElementHandler(this, OnMouseDownOutsideCapture);

            PopulateFilterLists();
            WatchSourceForNewValues();
            UpdateClearButton();

            // Placement via the shared helper, like every other window. The bespoke code this replaces
            // saved on every LocationChanged/SizeChanged but restored without checking the position was
            // still on a monitor, and it never saved a window still open when the program closed.
            WindowBounds.Attach(this, "Search");

            // A correction to the last QSO touched would otherwise never be offered, because the row
            // is left by closing the window rather than by moving off it.
            Closing += (s, e) => OfferReupload();

            // The collection outlives this window (the main window owns it), so leaving the handler
            // attached would keep the closed window alive with it.
            Closed += (s, e) => { if (_allQsos != null) _allQsos.CollectionChanged -= OnSourceCollectionChanged; };

            // The mode colours follow the colour scheme, as in the main log. Let go on close: ThemeChanged
            // is static and would keep the closed window alive.
            Action recolour = () =>
            {
                try { ResultsGrid.Items.Refresh(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            };
            ThemeManager.ThemeChanged += recolour;
            Closed += (s, e) => ThemeManager.ThemeChanged -= recolour;

            // Keep the "Received Confirmation" overlay tracking the LoTW..Paper QSL header group's
            // actual on-screen bounds — column widths change (Auto-sizing) and the window resizes.
            ResultsGrid.Loaded += (s, e) => UpdateConfirmationStripPosition();
            ResultsGrid.LayoutUpdated += (s, e) => UpdateConfirmationStripPosition();

            // The same five columns drag as one block and admit no column between them.
            ConfirmationColumnGroup.Attach(ResultsGrid);

            // Before the saved layout is applied, so these columns are placed and remembered like the rest.
            AddFilterColumns();
            LogTableColumns.Workshop.AddTo(ResultsGrid);   // fields that have no column here, hidden until he picks them
            ApplyChosenColumns();                          // before the widths: a hidden column is not given one

            // Where the operator put each column, and how wide they made it, kept between sessions - the
            // same as the main window's log table. See GridColumnLayout.
            ApplyWorkshopColumnLayout();
            ResultsGrid.ColumnDisplayIndexChanged += (s, e) => SaveWorkshopColumnLayout();
            // Widths can only be read on the way out: dragging a column divider raises no event we can
            // listen for, so this is the moment they are still true.
            Closed += (s, e) =>
            {
                SaveWorkshopColumnLayout();
                try { Properties.Settings.Default.Save(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            };
        }

        // Guards, for the same reasons as the main window's: nothing is written back while the saved
        // layout is being applied, and nothing at all until it HAS been - WPF raises
        // ColumnDisplayIndexChanged while it is still assigning the XAML's own indexes, and saving then
        // would put the default arrangement over the operator's.
        private bool _applyingWorkshopColumnLayout;
        private bool _workshopColumnLayoutApplied;

        private void SaveWorkshopColumnLayout()
        {
            if (_applyingWorkshopColumnLayout || !_workshopColumnLayoutApplied || ResultsGrid == null) return;
            try
            {
                Properties.Settings.Default.WorkshopColumnLayout = GridColumnLayout.Capture(ResultsGrid);
                SettingsFlush.RequestSave();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void ApplyWorkshopColumnLayout()
        {
            try
            {
                _applyingWorkshopColumnLayout = true;
                GridColumnLayout.Apply(ResultsGrid, Properties.Settings.Default.WorkshopColumnLayout);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            finally
            {
                _applyingWorkshopColumnLayout = false;
                _workshopColumnLayoutApplied = true;   // from here on, a drag or a resize is the operator's
            }
        }

        private Rect _confirmationStripLastRect = Rect.Empty;

        private void UpdateConfirmationStripPosition()
        {
            ConfirmationStripHelper.UpdatePosition(ResultsGrid, ConfirmationStripLabel, ref _confirmationStripLastRect,
                "LotwStatusRank", "CreditGranted");
        }

        private void OnMouseDownOutsideCapture(object sender, MouseButtonEventArgs e)
        {
            if (!CB_Country.IsDropDownOpen) return;

            // Did the press land on the Clear button? If so, clear on this first click.
            Point p = e.GetPosition(Btn_Clear);
            if (p.X >= 0 && p.Y >= 0 && p.X <= Btn_Clear.ActualWidth && p.Y <= Btn_Clear.ActualHeight)
                ClearAll();
        }

        // Pre-fills the callsign boxes (used when opened from a log-row right-click). The callsign is
        // split into the same two halves the boxes hold, so arriving here from the log shows how that
        // callsign breaks down rather than dropping it whole into one box.
        public void SetCallsign(string call, bool runSearch = false)
        {
            CallsignIdentity.Split((call ?? string.Empty).Trim().ToUpperInvariant(),
                                   out string prefix, out string suffix);
            TB_Prefix.Text = prefix;
            TB_Suffix.Text = suffix;
            TB_Suffix.CaretIndex = TB_Suffix.Text.Length;
            UpdateClearButton();
            TB_Prefix.Focus();
            if (runSearch)
                RunSearch();
        }

        // Pre-fills the Country box and (optionally) runs the search (used when opened from a country
        // row in the Statistics window). Clears the callsign so it is a pure country search.
        public void SetCountry(string country, bool runSearch = false)
        {
            TB_Prefix.Text = "";
            TB_Suffix.Text = "";
            CB_Country.IsDropDownOpen = false;
            CB_Country.SelectedItem = null;   // before Text= so WPF doesn't fight the assignment
            CB_Country.Text = (country ?? string.Empty).Trim();
            _countryFilter = CB_Country.Text;
            UpdateClearButton();
            if (runSearch)
                RunSearch();
        }

        // The Country box has two faces.
        //
        // TYPING face: an ordinary editable text box, where a name or an entity number is entered.
        // PICKED face: the chosen row itself - number, flag, name - which only a NON-editable
        // ComboBox can draw, because an editable one is a text box and text has no flag in it.
        //
        // Both faces leave ComboBox.Text holding "336  Israel", which is the only thing the search
        // reads, so switching between them never changes what a search finds.
        private void ShowCountryAsPicked(SearchCountryItem item)
        {
            if (item == null) return;
            _countryFilter = "";
            _countriesView?.Refresh();
            if (CB_Country.IsEditable) CB_Country.IsEditable = false;
            CB_Country.SelectedItem = item;
            UpdateClearButton();
        }

        // Back to the typing face, carrying `text` into the box (empty to clear it).
        private void ReturnCountryToTyping(string text)
        {
            if (!CB_Country.IsEditable)
            {
                CB_Country.IsEditable = true;
                // The editable text box is recreated when IsEditable flips back on; re-hook the
                // type-to-filter handler to the new instance.
                CB_Country.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        CB_Country.ApplyTemplate();
                        var box = CB_Country.Template.FindName("PART_EditableTextBox", CB_Country) as TextBox;
                        if (box != null)
                        {
                            _countryEditBox = box;
                            _countryEditBox.TextChanged -= OnCountryTextChanged;
                            _countryEditBox.TextChanged += OnCountryTextChanged;
                            // The caret belongs after what is already there, so the next character
                            // extends the text instead of replacing it.
                            box.CaretIndex = box.Text.Length;
                        }
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }

            CB_Country.SelectedItem = null;
            CB_Country.Text = text ?? "";
            if (_countryEditBox != null) _countryEditBox.Text = text ?? "";
            _countryFilter = text ?? "";
            _countriesView?.Refresh();
        }

        // The Country box can hold three things: a name ("Israel"), an entity number being typed
        // ("33"), or the two together as the list writes them once a country is picked ("336  Israel").
        // This is the ONE reader for all three, so the dropdown's filter and the search itself can
        // never disagree about what the operator meant.
        //
        // No country name begins with a digit, so leading digits are always a number and never part
        // of a name.
        internal static void ReadCountryText(string typed, out int code, out string name)
        {
            code = 0;
            name = (typed ?? string.Empty).Trim();
            if (name.Length == 0) return;

            int digits = 0;
            while (digits < name.Length && name[digits] >= '0' && name[digits] <= '9') digits++;
            if (digits == 0) return;                       // starts with a letter: a plain name

            int parsed;
            if (!int.TryParse(name.Substring(0, digits), out parsed) || parsed <= 0) return;

            code = parsed;
            name = name.Substring(digits).Trim();          // empty when only digits were typed
        }

        // Keep filter in sync whenever text changes (from typing or selection)
        private void OnCountryTextChanged(object sender, TextChangedEventArgs e)
        {
            // Only GENUINE typing drives the filter. Highlighting or clicking a row makes WPF rewrite
            // the edit box to that row's own text ("336  Israel"), and letting that drive the filter
            // caused two faults: arrowing collapsed the browsed list down to the one highlighted row,
            // and — because a leading number is read as an entity code — picking a country then left
            // the filter stuck on that country ("336"), so after clearing the box every keystroke
            // still returned only Israel. Detect the rewrite by content, not timing (a held arrow key
            // was unreliable and never covered the mouse): if the text equals the selected row's text,
            // it wasn't typed, so leave the filter alone.
            var selected = CB_Country.SelectedItem as SearchCountryItem;
            if (selected != null && string.Equals(CB_Country.Text, selected.ToString(), StringComparison.Ordinal))
                return;

            _countryFilter = CB_Country.Text;
            _countriesView.Refresh();
            UpdateClearButton();
        }

        // Enter before the ComboBox processes it → search (only when dropdown is closed)
        private void CB_Country_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Enter while the list is open commits the country the Up/Down highlight is on (moving the
            // highlight no longer picks on its own — that is exactly the change this fixes). With
            // nothing highlighted, Enter just closes the list, leaving the typed text to search on the
            // next Enter, as it did before.
            if (e.Key == Key.Enter && CB_Country.IsDropDownOpen)
            {
                var highlighted = CB_Country.SelectedItem as SearchCountryItem;
                CB_Country.IsDropDownOpen = false;
                if (highlighted != null) ShowCountryAsPicked(highlighted);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Enter && !CB_Country.IsDropDownOpen)
            {
                RunSearch();
                e.Handled = true;
                return;
            }

            // Typing over a picked country: the flag row is a display, not a lock. Any character
            // turns the box back into a text box and becomes its first character - carried across by
            // hand, because the text box does not exist yet at this instant and the keystroke would
            // otherwise be swallowed by the switch.
            if (!CB_Country.IsEditable)
            {
                string typed = TypedCharacter(e.Key);
                if (typed != null)
                {
                    ReturnCountryToTyping(typed);
                    CB_Country.IsDropDownOpen = true;
                    UpdateClearButton();
                    e.Handled = true;
                }
                else if (e.Key == Key.Back || e.Key == Key.Delete)
                {
                    ReturnCountryToTyping("");
                    UpdateClearButton();
                    e.Handled = true;
                }
            }
        }

        // The character a key stands for, or null when the key types nothing (arrows, F-keys,
        // modifiers). Only what a country name or an entity number can be made of.
        private static string TypedCharacter(Key key)
        {
            if (Keyboard.Modifiers != ModifierKeys.None && Keyboard.Modifiers != ModifierKeys.Shift) return null;
            if (key >= Key.A && key <= Key.Z) return ((char)('A' + (key - Key.A))).ToString();
            if (key >= Key.D0 && key <= Key.D9) return ((char)('0' + (key - Key.D0))).ToString();
            if (key >= Key.NumPad0 && key <= Key.NumPad9) return ((char)('0' + (key - Key.NumPad0))).ToString();
            return null;
        }

        // True while an Up/Down (or Page Up/Down) key is physically held — i.e. the selection change
        // now firing was caused by moving the highlight through the open list, not by a mouse click or
        // Enter. Reading the live key state needs no flag to set and clear, so a keystroke that moves
        // nothing (already at the end of the list) can't leave a stale "suppress" behind to swallow
        // the next mouse click.
        private static bool IsListNavKeyDown() =>
            Keyboard.IsKeyDown(Key.Down) || Keyboard.IsKeyDown(Key.Up) ||
            Keyboard.IsKeyDown(Key.PageDown) || Keyboard.IsKeyDown(Key.PageUp);

        // Picking a row from the list shows that row - number, flag, name - in the closed box.
        // Moving the highlight with the keyboard must NOT pick: selection is committed only by a mouse
        // click or by Enter (handled in PreviewKeyDown). So ignore the selection change while an arrow
        // key is driving it, leaving the list open for the operator to keep browsing.
        private void CB_Country_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsListNavKeyDown()) return;

            var picked = CB_Country.SelectedItem as SearchCountryItem;
            if (picked != null) ShowCountryAsPicked(picked);

            // Picking a country with the mouse fires no keystroke, so nothing else here would notice
            // that a filter has just been set - and Search would stay grey over a chosen country.
            UpdateClearButton();
        }

        // KeyUp bubbles up from the internal text box AFTER the text is already updated.
        // Open the filtered dropdown for any printable/editing key; skip navigation/modifier keys.
        // Mouse-click selections never fire KeyUp, so the dropdown won't reopen after a selection.
        private void CB_Country_KeyUp(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Enter:
                case Key.Escape:
                case Key.Tab:
                case Key.Up:
                case Key.Down:
                case Key.Left:
                case Key.Right:
                case Key.LeftCtrl:   case Key.RightCtrl:
                case Key.LeftShift:  case Key.RightShift:
                case Key.LeftAlt:    case Key.RightAlt:
                case Key.LWin:       case Key.RWin:
                    return;
            }

            CB_Country.IsDropDownOpen = !string.IsNullOrEmpty(CB_Country.Text);

            // The country box is a ComboBox, not a TextBox, so no TextChanged brings this on. Typing
            // into it - and rubbing it out again - has to move the Search button like every other box.
            UpdateClearButton();
        }

        // What to do with a keystroke when the whole edit box is selected depends on WHAT is selected:
        //
        //  - The in-progress typed filter. Opening the dropdown makes WPF auto-select the whole box, so
        //    the next character would REPLACE it and the first letter vanished when typing fast (type
        //    "I", it selects "I", type "s" → "s" not "Is"). Collapse the selection to the caret so the
        //    character APPENDS. Nothing is committed here, so SelectedItem is null.
        //
        //  - A committed country ("336  Israel", SelectedItem set). The operator is starting over, so
        //    the keystroke should REPLACE the whole thing and begin a fresh list from that one
        //    character — the standard behaviour of typing into a fully selected field. Leave the
        //    selection alone and let WPF replace it.
        //
        // Runs synchronously right before each character commits, so it works at any typing speed.
        private void CB_Country_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            var tb = _countryEditBox;
            if (tb == null || tb.SelectionLength == 0 || tb.SelectionLength != tb.Text.Length)
                return;

            var selected = CB_Country.SelectedItem as SearchCountryItem;
            bool holdsCommittedCountry = selected != null &&
                string.Equals(tb.Text, selected.ToString(), StringComparison.Ordinal);
            if (holdsCommittedCountry)
            {
                // Start a brand-new list from this one character. Leaning on WPF's own "replace the
                // selection" fought the ComboBox's text↔SelectedItem sync: it blanked the box and
                // swallowed the first keystroke, so the list only appeared on the second. Do the reset
                // ourselves — drop the picked country and seed the filter with this character — and
                // mark the keystroke handled so WPF doesn't also insert it.
                e.Handled = true;
                ReturnCountryToTyping(e.Text);
                tb.CaretIndex = tb.Text.Length;
                CB_Country.IsDropDownOpen = true;
                return;
            }

            tb.SelectionStart  = tb.Text.Length;
            tb.SelectionLength = 0;
        }

        // Callsign box: clear results immediately when text is fully deleted
        // Typing only lights up the Clear button. The results are left alone until Search / Enter, so
        // deleting the last character of a callsign does not throw the whole log back at you mid-edit.
        private void SearchField_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateClearButton();
        }

        private static readonly EntityResolver _entityResolver = new EntityResolver();

        // Typing a callsign prefix implies the country, so auto-fill the Country box from it and LOCK the
        // Country dropdown - you can't pick a country that contradicts the prefix - mirroring how a
        // frequency drives and locks the band. Clearing the prefix re-enables and empties the Country box.
        private void Prefix_TextChanged(object sender, TextChangedEventArgs e)
        {
            try
            {
                bool prefixFilled = !string.IsNullOrWhiteSpace(TB_Prefix.Text);

                // The continent is implied by the callsign too, so it follows the same rule as the country:
                // derived from the prefix and locked while one is typed.
                if (CB_Continent != null) CB_Continent.IsEnabled = !prefixFilled;
                if (prefixFilled)
                {
                    string cont = CountryLookup.Shared.Resolve(
                        (TB_Prefix.Text + (TB_Suffix != null ? TB_Suffix.Text : string.Empty)).Trim())?.Continent;
                    if (CB_Continent != null)
                    {
                        object hit = null;
                        if (!string.IsNullOrWhiteSpace(cont))
                            foreach (var it in CB_Continent.Items)
                                if (string.Equals(it as string, cont, StringComparison.OrdinalIgnoreCase)) { hit = it; break; }
                        CB_Continent.SelectedItem = hit;
                        if (hit == null && CB_Continent.Items.Count > 0) CB_Continent.SelectedIndex = 0;
                    }
                }
                else if (CB_Continent != null && CB_Continent.Items.Count > 0)
                {
                    CB_Continent.SelectedIndex = 0;   // prefix cleared -> drop the derived continent
                }

                if (prefixFilled)
                {
                    string call = (TB_Prefix.Text + (TB_Suffix != null ? TB_Suffix.Text : string.Empty)).Trim();
                    var found = CountryLookup.Shared.Resolve(call);
                    string country = found?.Name;
                    var item = (!string.IsNullOrEmpty(country) && !string.Equals(country, "Unknown", StringComparison.OrdinalIgnoreCase))
                               ? _allCountries.FirstOrDefault(c => c.Code > 0 && c.Code == found.DxccCode)
                                 ?? _allCountries.FirstOrDefault(c => string.Equals(c.Name, country, StringComparison.OrdinalIgnoreCase))
                               : null;
                    if (item != null)
                    {
                        // Show the flag + name exactly as in the list: a NON-editable combo renders the
                        // selected item through the flag+name ItemTemplate.
                        _countryFilter = "";
                        _countriesView?.Refresh();
                        CB_Country.IsEditable = false;
                        CB_Country.SelectedItem = item;
                    }
                    else
                    {
                        // Country not in the list - just show its name as text.
                        CB_Country.IsEditable = true;
                        CB_Country.SelectedItem = null;
                        CB_Country.Text = country ?? "";
                    }
                    CB_Country.IsEnabled = false;
                }
                else
                {
                    CB_Country.IsEnabled = true;
                    ReturnCountryToTyping("");
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            UpdateClearButton();
        }

        // Typing a frequency auto-selects its band in the Band filter (same freq->band rule as the QSO
        // editor), so a frequency search is also a band search. Only selects a band the log actually has
        // (the Band list is built from the log); otherwise the band is left as-is.
        private void Freq_TextChanged(object sender, TextChangedEventArgs e)
        {
            try
            {
                bool freqFilled = !string.IsNullOrWhiteSpace(TB_Freq.Text);
                // Band is derived from the frequency and enforced-by-frequency, so LOCK the Band dropdown
                // while a frequency is present; re-enable it (and clear the derived value) when empty.
                if (CB_Band != null) CB_Band.IsEnabled = !freqFilled;

                if (freqFilled)
                {
                    string mhz = HolyLogParser.NormalizeFreqToMhz(TB_Freq.Text.Trim());
                    if (!string.IsNullOrWhiteSpace(mhz))
                    {
                        string band = HolyLogParser.convertFreqToBand(mhz);
                        if (!string.IsNullOrWhiteSpace(band) && CB_Band != null)
                            foreach (var item in CB_Band.Items)
                                if (string.Equals(item as string, band, StringComparison.OrdinalIgnoreCase))
                                {
                                    CB_Band.SelectedItem = item;
                                    break;
                                }
                    }
                }
                else if (CB_Band != null && CB_Band.Items.Count > 0)
                {
                    CB_Band.SelectedIndex = 0;   // frequency cleared -> drop the derived band filter
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            UpdateClearButton();
        }

        private void SearchField_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            RunSearch();
            e.Handled = true;      // or Windows beeps: to it, nobody used the key
        }

        // Put the caret in the Callsign box as soon as the window opens so the user can type
        // a callsign immediately.
        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // Ctrl+C: tell every template column what it stands for, or the copy is headings only.
            GridCopy.Enable(ResultsGrid);
            EmptyGridScroll.Attach(ResultsGrid);   // the sideways scroll bar also with nothing found

            // Prefix holds 6 characters, suffix 10 - measured rather than guessed in pixels, so the
            // boxes stay right if the theme font or size ever changes.
            SizeToCharacters(TB_Prefix, 6);
            SizeToCharacters(TB_Suffix, 10);

            // This was far wider than anything it can hold: sized to a real worst-case value, a
            // six-character grid square, instead of a round number.
            SizeToSample(TB_Locator, "KM72OR");

            // Sizes the dropdowns to this log's values and re-aligns the Comment box behind them.
            SizeFilterListsToContent();

            // The filter rows (Prefix/Suffix/.../Submode, and the rest below) must never be allowed to
            // clip or wrap - so the window can't be resized narrower than what they actually need. Rather
            // than hard-code a pixel guess, measure the real rendered width once everything above has
            // settled, and raise MinWidth (and the current Width, if it is currently smaller) to match.
            Dispatcher.BeginInvoke(new Action(LockMinWidthToContent), System.Windows.Threading.DispatcherPriority.Loaded);

            // Open showing the whole log, so the window starts as a view OF the log rather than a
            // blank form. Filters then narrow it down.
            RunSearch();

            // Search starts grey and dead, because nothing is filled in yet. Without this the window
            // opened with a blue Search button over a form with no filter in it.
            UpdateClearButton();

            TB_Prefix.Focus();
            Keyboard.Focus(TB_Prefix);
        }

        // Sizes each log-built dropdown to the longest value THIS log put in it, rather than to a fixed
        // width that has to assume the worst. Re-run whenever the lists are rebuilt, so the boxes follow
        // the log that is loaded: a log of 4X callsigns should not keep a box sized for 4X2XMAS.
        //
        // "(any)" is itself one of the items, so a log with nothing in the field still gets a box wide
        // enough to read it. maxWidth keeps one freakish value from pushing the row past the window.
        private void SizeFilterListsToContent()
        {
            SizeToSample(CB_MyCall, LongestItem(CB_MyCall), dropDownArrow);
            SizeComboToSample(CB_Band,    LongestItem(CB_Band),    maxWidth: 68);
            SizeComboToSample(CB_Mode,    LongestItem(CB_Mode),    maxWidth: 68);
            SizeComboToSample(CB_Submode, LongestItem(CB_Submode), maxWidth: 92);
            SizeComboToSample(CB_CqZone,  LongestItem(CB_CqZone),  maxWidth: 62);
            SizeComboToSample(CB_ItuZone, LongestItem(CB_ItuZone), maxWidth: 62);
            SizeComboToSample(CB_State,   "NC - North Carolina",   maxWidth: 190);
            SizeComboToSample(CB_Square,  LongestItem(CB_Square),  maxWidth: 92);

        }

        // Raises MinWidth (and Width, if it is currently smaller) to whatever the filter rows actually
        // need, measured from the real rendered layout rather than a guessed pixel number - so it stays
        // correct if the theme font, DPI, or the filters themselves ever change. +20 is the search bar
        // Border's own Padding="10,8" (left+right); +8 is a small rounding safety margin.
        //
        // WHAT THE PANEL WANTS, NOT WHAT IT WAS GIVEN. This used to read FiltersPanel.ActualWidth, and
        // that is the width the panel was ALLOWED - if the window is too narrow for a row, the panel has
        // already been cut down to the window by the time this asks, so it reported the narrow width,
        // found nothing to fix, and left the row hanging off the right edge. Measured: the panel wanted
        // 1294 and reported 1003, and the Notes box ended 270px past the window's edge with the Comment
        // box beside it half gone. Measuring against an unbounded width is the only way to ask "how wide
        // does this actually need to be", and the panel is then invalidated so its parent measures it
        // again properly for the layout the operator sees.
        private void LockMinWidthToContent()
        {
            try
            {
                if (FiltersPanel == null || !FiltersPanel.IsArrangeValid) return;

                FiltersPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double wanted = FiltersPanel.DesiredSize.Width;
                FiltersPanel.InvalidateMeasure();

                double required = wanted + 20 + 8;
                // The window grows to a new minimum by itself. One he dragged narrower stays so and is
                // scrolled (see WindowFit).
                if (required > WindowFit.DesignMinWidth(this)) MinWidth = required;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Esc anywhere in the window clears both fields and the results (same as the Clear
        // button). PreviewKeyDown tunnels in before the ComboBox can swallow Esc to merely
        // close its dropdown, so Esc always performs the full clear.
        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Ctrl+Z undoes a SAVED edit - but only where it would otherwise do nothing. Inside a text
            // box it still means "undo my typing", which is what the operator expects there, and inside
            // an open cell editor the same applies.
            if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (_cellInEdit || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase)
                    return;
                UndoLastEdit();
                e.Handled = true;
                return;
            }

            if (e.Key != Key.Escape) return;

            // While a cell is being edited, Esc belongs to the DataGrid: it abandons the change and
            // puts the logged value back. This handler tunnels in FIRST, so without this guard Esc
            // would wipe every filter instead - and rebuild the grid underneath a row that was still
            // in edit. Cancelling an edit is what Esc means at that moment.
            if (_cellInEdit) return;

            // AND ESC DOES WHAT THE CLEAR BUTTON DOES - INCLUDING NOTHING. With no filter set the button
            // is dead, so the key must be dead too, or the same window answers the same request two
            // different ways. Left unhandled here it also stays available to whatever else wants it.
            if (!Btn_Clear.IsEnabled) return;

            ClearAll();
            e.Handled = true;
        }

        private void Btn_Search_Click(object sender, RoutedEventArgs e) => RunSearch();

        private void Btn_Clear_Click(object sender, RoutedEventArgs e) => ClearAll();

        // Paper QSL checkbox toggled in the search results. The two-way binding has already updated the
        // QSO; persist it and tell the Statistics window (if open) so its Paper QSL folder recomputes.
        // Attached at the DataGrid level (CheckBox.Checked/Unchecked="PaperQsl_Changed" on ResultsGrid, in
        // the XAML), so this fires for the shared PaperQslTemplate's checkbox via routed-event bubbling -
        // that template has no handler of its own, since it is shared with the main window's grid too.
        // Bubbling means `sender` is the DataGrid the handler is registered on, NOT the checkbox that was
        // actually clicked - e.OriginalSource is the one that raised it.
        private void PaperQsl_Changed(object sender, RoutedEventArgs e)
        {
            var box = e.OriginalSource as CheckBox;
            // The selection column's boxes bubble through here too, and their DataContext is a QSO just
            // the same - without this a tick in the selection column would write a paper QSL to the log.
            if ((box?.Tag as string) == "PickBox") return;
            if (!(box?.DataContext is QSO qso)) return;
            try
            {
                DataAccess.GetInstance()?.SetPaperQslConfirmed(qso.id, qso.PaperQslConfirmed);
                var stats = Application.Current?.Windows.OfType<StatisticsWindow>().FirstOrDefault();
                if (stats != null && stats.IsLoaded) stats.NotifyPaperQslChanged(qso.id, qso.PaperQslConfirmed);
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        // ===== Row selection: the tick boxes AND the highlight, which are one thing =====
        //
        // The boxes were once the ONLY thing that selected - modelled on a mail client, so that a
        // selection of eighty rows could not be wiped by one stray click. The operator asked for the
        // plainer arrangement instead: clicking a row highlights it and ticks it, Ctrl+click adds
        // another, Shift+click takes the range, and Esc clears the lot. QSO.IsPicked is still the state
        // the menus read; the two are kept in step in both directions.

        private int _lastPickedIndex = -1;   // Shift+click anchor, as an index into the rows on show
        private bool _syncingPickAll;        // set while WE write the header box, so its handler stays quiet

        // Ticks -> highlight. The other direction is ResultsGrid_SelectionChanged; this one is for the
        // places that set IsPicked directly - a Shift+click across the boxes, the header's tick-all -
        // where the rows must light up to match or the table contradicts itself.
        // How many ticked rows are still worth mirroring into the grid's own selection. Above this the
        // selection is simply emptied - see the comment below for why that loses nothing.
        private const int SelectionMirrorLimit = 200;

        private void SyncSelectionFromPicks()
        {
            try
            {
                _syncingPicks = true;

                // THE HIGHLIGHT DOES NOT COME FROM THE SELECTION, and on a bulk tick it must not try to.
                // Every ticked row is already painted by the RowStyle trigger on IsPicked, which costs
                // nothing because WPF styles only the rows on screen. Putting those rows into the grid's
                // SelectedItems as well is what made the header box look like a hang: adding them one at
                // a time is quadratic (23.7 seconds for 10,000 rows, measured), and SelectAll has to
                // register every cell of every row instead. The Log Fixer's table hit exactly this and
                // was cured the same way. So: a handful of ticks are still mirrored, because a small
                // selection is what Ctrl+C copies; a big one just empties the selection and lets the
                // ticks speak for themselves.
                int picked = 0;
                foreach (QSO q in ResultsGrid.Items.OfType<QSO>())
                {
                    if (q.IsPicked) picked++;
                    if (picked > SelectionMirrorLimit) break;
                }

                if (picked > SelectionMirrorLimit) { ResultsGrid.SelectedItems.Clear(); return; }

                ResultsGrid.UnselectAll();
                if (picked == 0) return;

                foreach (QSO q in ResultsGrid.Items.OfType<QSO>())
                    if (q.IsPicked) ResultsGrid.SelectedItems.Add(q);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            finally { _syncingPicks = false; }
        }

        private void PickBox_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var box = sender as CheckBox;
                if (box == null) return;

                bool ticked = box.IsChecked == true;   // the binding has already written this to the QSO
                int index = ResultsGrid.Items.IndexOf(box.DataContext);

                // Shift+click fills in everything between the box clicked last and this one, both ends
                // included - the alternative is ticking eighty rows one at a time.
                if (index >= 0 && _lastPickedIndex >= 0 && _lastPickedIndex < ResultsGrid.Items.Count &&
                    (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
                {
                    int from = Math.Min(_lastPickedIndex, index);
                    int to   = Math.Max(_lastPickedIndex, index);
                    for (int i = from; i <= to; i++)
                        if (ResultsGrid.Items[i] is QSO q) q.IsPicked = ticked;
                }

                _lastPickedIndex = index;
                SyncSelectionFromPicks();   // the rows light up to match the boxes
                UpdatePickState();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The box in the column header. Nothing ticked -> tick every row the search is showing; anything
        // ticked -> clear the lot. Only the listed rows are touched, never the whole log.
        private void Chk_PickAll_Click(object sender, RoutedEventArgs e)
        {
            if (_syncingPickAll) return;
            try
            {
                bool tickAll = !ResultsGrid.Items.OfType<QSO>().Any(q => q.IsPicked);
                foreach (var q in ResultsGrid.Items.OfType<QSO>()) q.IsPicked = tickAll;
                _lastPickedIndex = -1;
                SyncSelectionFromPicks();   // every row lights up, or none does
                UpdatePickState();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Brings the header box and the status-bar count back in line with what is actually ticked.
        private void UpdatePickState()
        {
            try
            {
                int total = 0, picked = 0;
                foreach (var q in ResultsGrid.Items.OfType<QSO>())
                {
                    total++;
                    if (q.IsPicked) picked++;
                }

                _syncingPickAll = true;
                // null = the filled square: some rows ticked, but not all of them.
                Chk_PickAll.IsChecked = picked == 0 ? (bool?)false : picked == total ? (bool?)true : null;
                _syncingPickAll = false;

                TB_PickCount.Text = picked == 1 ? "1 selected" : $"{picked:N0} selected";
                TB_PickCount.Visibility = picked == 0 ? Visibility.Collapsed : Visibility.Visible;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // A new search lists a different set of rows, so the old ticks mean nothing. Cleared across the
        // WHOLE log rather than just the rows on screen: the state sits on the QSOs, which outlive the
        // result list, so a row ticked in an earlier search would otherwise come back still ticked.
        private void ClearPicks()
        {
            if (_allQsos != null)
                foreach (var q in _allQsos) q.IsPicked = false;
            _lastPickedIndex = -1;

            // AND THE HIGHLIGHT WITH THEM. The ticks and the highlight are one thing now, so clearing
            // one and leaving the other is the program disagreeing with itself: Esc emptied every box
            // and left the rows still lit up, which reads as "something is still selected" - and after
            // the change above, something WOULD still have been.
            try
            {
                _syncingPicks = true;                 // the deselect must not be turned back into ticks
                ResultsGrid?.UnselectAll();
                ResultsGrid?.UnselectAllCells();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            finally { _syncingPicks = false; }
        }

        private void ClearAll()
        {
            TB_Prefix.Text          = "";
            TB_Suffix.Text          = "";
            CB_Country.IsDropDownOpen = false;
            // BACK TO THE TYPING FACE, not merely emptied. The Country box wears two faces: an editable
            // one for typing, and a plain one that can draw the flag beside the name once a country has
            // been picked. Picking one turns IsEditable off - and clearing used only to blank the text,
            // so the box kept the picked face: grey and unlike every other box on the row, over nothing
            // at all. This is the one call that empties it AND puts its face back.
            ReturnCountryToTyping("");

            // Clear means clear EVERYTHING, including the second row of filters - otherwise a band or
            // date left set from the previous search silently narrows the next one.
            if (CB_Band.Items.Count > 0)   CB_Band.SelectedIndex = 0;
            if (CB_Mode.Items.Count > 0)   CB_Mode.SelectedIndex = 0;
            if (CB_MyCall.Items.Count > 0) CB_MyCall.SelectedIndex = 0;
            if (CB_Lotw.Items.Count > 0)   CB_Lotw.SelectedIndex = 0;
            TB_Locator.Text = "";
            TB_Comment.Text = "";
            TB_AnyText.Text = "";
            DP_From.SelectedDate = null;
            DP_To.SelectedDate   = null;
            // The rest of the fields added so every QSO field is searchable.
            TB_Name.Text = ""; TB_Operator.Text = ""; TB_Freq.Text = "";
            TB_MyGrid.Text = ""; TB_MySquare.Text = "";
            TB_PropMode.Text = ""; TB_SatName.Text = ""; TB_Soapbox.Text = "";
            TB_Time.Text = ""; TB_Qth.Text = ""; TB_Notes.Text = "";
            // The dropdowns built from the log: back to "(any)".
            foreach (var cb in new[] { CB_Submode, CB_CqZone, CB_ItuZone, CB_State, CB_Square, CB_Continent })
                if (cb.Items.Count > 0) cb.SelectedIndex = 0;
            if (CB_Qrz.Items.Count > 0)     CB_Qrz.SelectedIndex = 0;
            if (CB_Eqsl.Items.Count > 0)    CB_Eqsl.SelectedIndex = 0;
            if (CB_Clublog.Items.Count > 0) CB_Clublog.SelectedIndex = 0;
            if (CB_Paper.Items.Count > 0)   CB_Paper.SelectedIndex = 0;
            if (CB_Review.Items.Count > 0)  CB_Review.SelectedIndex = 0;
            foreach (var cb in new[] { CB_UpLotw, CB_UpQrz, CB_UpEqsl, CB_UpClublog, CB_PaperSent })
                if (cb.Items.Count > 0) cb.SelectedIndex = 0;

            // Back to the whole log, not to an empty grid - clearing a filter should reveal everything
            // again, exactly as removing a spreadsheet filter does.
            RunSearch();
            UpdateClearButton();
            TB_Prefix.Focus();
        }

        // Blue while any filter is set (so it's clearly clickable), gray when everything is empty.
        //
        // SEARCH FOLLOWS THE SAME RULE, and is switched off as well as greyed. With nothing filled in
        // there is nothing to search for: the window already shows the whole log, and pressing Search
        // redrew the same rows and looked like a button that did nothing. Grey and dead until the first
        // filter is set, then blue - so the colour coming up is itself the sign that the box just filled
        // in has been noticed.
        private void UpdateClearButton()
        {
            bool hasContent = !string.IsNullOrEmpty(TB_Prefix.Text) ||
                              !string.IsNullOrEmpty(TB_Suffix.Text) ||
                              !string.IsNullOrEmpty(CB_Country.Text) ||
                              !string.IsNullOrEmpty(TB_Locator.Text) ||
                              SelectedFilter(CB_Square) != null ||
                              !string.IsNullOrEmpty(TB_Comment.Text) ||
                              !string.IsNullOrWhiteSpace(TB_AnyText.Text) ||
                              SelectedFilter(CB_Band) != null ||
                              SelectedFilter(CB_Mode) != null ||
                              SelectedFilter(CB_MyCall) != null ||
                              SelectedFilter(CB_Lotw) != null ||
                              DP_From.SelectedDate != null ||
                              DP_To.SelectedDate != null ||
                              !string.IsNullOrEmpty(TB_Name.Text) ||
                              !string.IsNullOrEmpty(TB_Operator.Text) ||
                              !string.IsNullOrEmpty(TB_Freq.Text) ||
                              SelectedFilter(CB_Submode) != null ||
                              !string.IsNullOrEmpty(TB_MyGrid.Text) ||
                              !string.IsNullOrEmpty(TB_MySquare.Text) ||
                              SelectedFilter(CB_CqZone) != null ||
                              SelectedFilter(CB_ItuZone) != null ||
                              SelectedFilter(CB_Continent) != null ||
                              !string.IsNullOrEmpty(TB_PropMode.Text) ||
                              !string.IsNullOrEmpty(TB_SatName.Text) ||
                              !string.IsNullOrEmpty(TB_Soapbox.Text) ||
                              !string.IsNullOrEmpty(TB_Time.Text) ||
                              !string.IsNullOrEmpty(TB_Qth.Text) ||
                              !string.IsNullOrEmpty(TB_Notes.Text) ||
                              SelectedFilter(CB_State) != null ||
                              SelectedFilter(CB_Qrz) != null ||
                              SelectedFilter(CB_Eqsl) != null ||
                              SelectedFilter(CB_Clublog) != null ||
                              SelectedFilter(CB_Paper) != null ||
                              SelectedFilter(CB_Review) != null ||
                              SelectedFilter(CB_UpLotw) != null ||
                              SelectedFilter(CB_UpQrz) != null ||
                              SelectedFilter(CB_UpEqsl) != null ||
                              SelectedFilter(CB_UpClublog) != null ||
                              SelectedFilter(CB_PaperSent) != null;
            // SWITCHED OFF, NOT ONLY GREYED. With no filter set there is nothing to clear, and a button
            // that can be pressed to no effect is a button that teaches the operator to distrust the
            // window. Worse, the two greys had come to mean different things - Search's grey was dead
            // and Clear's grey was alive, in the same shade, side by side.
            Btn_Clear.IsEnabled = hasContent;
            Btn_Clear.Background = hasContent ? ClearActiveBrush : ClearIdleBrush;

            if (Btn_Search != null)
            {
                Btn_Search.IsEnabled = hasContent;
                Btn_Search.Background = hasContent ? SearchActiveBrush : ClearIdleBrush;
                Btn_Search.BorderBrush = hasContent ? SearchBorderBrush : ClearIdleBrush;
            }
        }

        // Choices offered by the Band and Mode cell dropdowns. Deliberately the SAME lists the
        // Bad-QSO editor uses, so the two places that repair a QSO cannot offer different vocabularies.
        //
        // The bands now come from the one list in HolyParser rather than a copy of it. The copy had
        // quietly fallen behind - no 4M, no 23CM - and a QSO on a band this list did not know left the
        // cell's dropdown with nothing selected. Kept under this name because the grid's editing
        // template binds to it by x:Static.
        public static readonly string[] KnownBands = HolyLogParser.KnownBands;

        public static readonly string[] KnownModes =
        {
            "SSB", "USB", "LSB", "CW", "FM", "RTTY", "FT8", "FT4", "PSK31", "DIGI"
        };

        // The full official ADIF Submode enumeration (adif.org). The Submode filter used to be built
        // from this, so it offered every value the standard defines; it is now built from the log like
        // every other dropdown, and nothing else reads this list. Kept because it is the authoritative
        // spelling of each submode, and the QSO editor's free-text Submode box is the obvious next
        // place for it.
        public static readonly string[] KnownSubmodes =
        {
            "8PSK125", "8PSK125F", "8PSK125FL", "8PSK250", "8PSK250F", "8PSK250FL",
            "8PSK500", "8PSK500F", "8PSK1000", "8PSK1000F", "8PSK1200F",
            "AMTORFEC", "GTOR", "NAVTEX", "SITORB",
            "CHIP64", "CHIP128",
            "PCW",
            "C4FM", "DMR", "DSTAR", "FREEDV", "M17",
            "DOM-M", "DOM4", "DOM5", "DOM8", "DOM11", "DOM16", "DOM22", "DOM44", "DOM88", "DOMINOEX", "DOMINOF",
            "VARA HF", "VARA SATELLITE", "VARA FM 1200", "VARA FM 9600",
            "FMHELL", "FSKHELL", "HELL80", "HELLX5", "HELLX9", "HFSK", "PSKHELL", "SLOWHELL",
            "ISCAT-A", "ISCAT-B",
            "JT4A", "JT4B", "JT4C", "JT4D", "JT4E", "JT4F", "JT4G",
            "JT9-1", "JT9-2", "JT9-5", "JT9-10", "JT9-30", "JT9A", "JT9B", "JT9C", "JT9D", "JT9E",
            "JT9E FAST", "JT9F", "JT9F FAST", "JT9G", "JT9G FAST", "JT9H", "JT9H FAST",
            "JT65A", "JT65B", "JT65B2", "JT65C", "JT65C2",
            "FSQCALL", "FST4", "FST4W", "FT4", "JS8", "JTMS",
            "MFSK4", "MFSK8", "MFSK11", "MFSK16", "MFSK22", "MFSK31", "MFSK32", "MFSK64", "MFSK64L",
            "MFSK128", "MFSK128L", "Q65",
            "OLIVIA 4/125", "OLIVIA 4/250", "OLIVIA 8/250", "OLIVIA 8/500",
            "OLIVIA 16/500", "OLIVIA 16/1000", "OLIVIA 32/1000",
            "OPERA-BEACON", "OPERA-QSO",
            "PAC2", "PAC3", "PAC4",
            "PAX2",
            "FSK31", "PSK10", "PSK31", "PSK63", "PSK63F", "PSK63RC4", "PSK63RC5", "PSK63RC10", "PSK63RC20",
            "PSK63RC32", "PSK125", "PSK125C12", "PSK125R", "PSK125RC10", "PSK125RC12", "PSK125RC16",
            "PSK125RC4", "PSK125RC5", "PSK250", "PSK250C6", "PSK250R", "PSK250RC2", "PSK250RC3",
            "PSK250RC5", "PSK250RC6", "PSK250RC7", "PSK500", "PSK500C2", "PSK500C4", "PSK500R",
            "PSK500RC2", "PSK500RC3", "PSK500RC4", "PSK800C2", "PSK800RC2", "PSK1000", "PSK1000C2",
            "PSK1000R", "PSK1000RC2", "PSKAM10", "PSKAM31", "PSKAM50", "PSKFEC31",
            "QPSK31", "QPSK63", "QPSK125", "QPSK250", "QPSK500", "SIM31",
            "QRA64A", "QRA64B", "QRA64C", "QRA64D", "QRA64E",
            "ROS-EME", "ROS-HF", "ROS-MF",
            "LSB", "USB",
            "THOR-M", "THOR4", "THOR5", "THOR8", "THOR11", "THOR16", "THOR22", "THOR25X4",
            "THOR50X1", "THOR50X2", "THOR100",
            "THRBX", "THRBX1", "THRBX2", "THRBX4", "THROB1", "THROB2", "THROB4"
        };

        // The value both "any" entries carry, so an unset dropdown reads as no filter at all.
        private const string AnyItem = "(any)";

        private List<StateChoice> _states = new List<StateChoice>();   // what the State list offers

        private static string SelectedFilter(ComboBox box)
        {
            string v = box?.SelectedItem as string;
            return string.IsNullOrEmpty(v) || v == AnyItem ? null : v;
        }

        // (AlignCommentBox lived here, and is gone. It lined the Comment box up with the dropdowns on
        // row 1 - left edge under Band, right edge stretched out to under Submode - which was worth
        // doing while Comment was the only free-text box on its row with nothing to the right of it.
        // The cost was that Comment became the widest thing in the window, and through
        // LockMinWidthToContent it decided how wide the window had to open. Comment and Notes are both
        // 160 in the XAML now: they read as the pair they are, and the row ends where its own content
        // ends rather than where row 1 does.)

        // Room a ComboBox needs beyond its text for the drop-down arrow and the gap before it.
        private const double dropDownArrow = 26;

        // The widest entry currently in a dropdown, so it can be sized to its real contents rather
        // than to a guess about what callsigns might exist.
        private static string LongestItem(ComboBox box)
        {
            string longest = string.Empty;
            if (box?.ItemsSource == null) return longest;
            foreach (var item in box.ItemsSource)
            {
                string text = item as string;
                if (text != null && text.Length > longest.Length) longest = text;
            }
            return longest;
        }

        // Sizes a control to fit one specific sample string in its own font.
        //
        // The sibling below measures repeated 'W', which guarantees nothing clips but is far wider than
        // real content - fine for a free-text box, wasteful for a field that only ever holds a grid
        // square. Here the actual worst-case value is measured instead.
        private static void SizeToSample(Control control, string sample, double extra = 0)
        {
            if (control == null || string.IsNullOrEmpty(sample)) return;
            try
            {
                var typeface = new Typeface(control.FontFamily, control.FontStyle, control.FontWeight, control.FontStretch);
                var text = new FormattedText(
                    sample,
                    System.Globalization.CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    control.FontSize,
                    Brushes.Black,
                    VisualTreeHelper.GetDpi(control).PixelsPerDip);

                control.Width = Math.Ceiling(text.Width)
                              + control.Padding.Left + control.Padding.Right
                              + control.BorderThickness.Left + control.BorderThickness.Right
                              + 10          // caret / breathing room
                              + extra;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }   // keep the XAML fallback width
        }

        // Makes a (non-editable) ComboBox exactly wide enough for its longest item, plus just the toggle
        // arrow. SizeToSample above adds a fixed +10 "caret room" that only matters for an EDITABLE box
        // the operator types into (a plain filter dropdown never gets a caret), so reusing it here left
        // Band / Mode looking barely narrower than their old fixed width. This drops that +10 and uses a
        // tighter arrow allowance, so a short code like "20M" gets a genuinely tight box.
        //
        // maxWidth caps the result. Without it, CB_Submode sized itself to its single longest item - a
        // rare official ADIF entry like "OLIVIA 16/1000" or "VARA SATELLITE" (14 characters) - which alone
        // pushed the whole row past the window's fixed width. The closed box only needs to comfortably
        // show the short, common values (FT8, PSK31, ...); an outlier still selects and searches fine, it
        // just displays clipped in the closed box - the full text is still readable in the open list.
        private static void SizeComboToSample(ComboBox box, string sample, double arrowWidth = 22, double maxWidth = double.PositiveInfinity)
        {
            if (box == null || string.IsNullOrEmpty(sample)) return;
            try
            {
                var typeface = new Typeface(box.FontFamily, box.FontStyle, box.FontWeight, box.FontStretch);
                var text = new FormattedText(
                    sample,
                    System.Globalization.CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    box.FontSize,
                    Brushes.Black,
                    VisualTreeHelper.GetDpi(box).PixelsPerDip);

                double w = Math.Ceiling(text.Width)
                         + box.Padding.Left + box.Padding.Right
                         + box.BorderThickness.Left + box.BorderThickness.Right
                         + arrowWidth;
                box.Width = Math.Min(w, maxWidth);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }   // keep the XAML fallback width
        }

        // Makes a text box exactly wide enough for `characters` characters of its own font, plus its
        // padding and border.
        //
        // Measured against a realistic callsign-half sample (digits and letters, the actual alphabet a
        // callsign is drawn from) rather than 'W' repeated - 'W' is the single widest capital letter in
        // most UI fonts, so sizing to N of them made the box look far wider than any real callsign half
        // ever fills. A small safety margin (10%) covers the rare word that leans harder on wide letters
        // than this sample does. A fixed pixel width would drift the moment the theme's font or size
        // changed; this asks the font itself.
        private static void SizeToCharacters(TextBox box, int characters)
        {
            try
            {
                var typeface = new Typeface(box.FontFamily, box.FontStyle, box.FontWeight, box.FontStretch);
                string alphabet = "4X0OK1SL2MZ3PQ5"; // digits + letters actually seen in callsigns
                var sample = new char[characters];
                for (int i = 0; i < characters; i++) sample[i] = alphabet[i % alphabet.Length];

                var text = new FormattedText(
                    new string(sample),
                    System.Globalization.CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    box.FontSize,
                    Brushes.Black,
                    VisualTreeHelper.GetDpi(box).PixelsPerDip);

                box.Width = Math.Ceiling(text.Width * 1.1)
                          + box.Padding.Left + box.Padding.Right
                          + box.BorderThickness.Left + box.BorderThickness.Right
                          + 6;   // caret room, so the last character is not flush against the border
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }   // keep the XAML fallback width
        }

        // True when a QSO's callsign answers what was typed into the Prefix and Suffix boxes.
        //
        // WHERE a callsign divides is the operator's idea, not the program's. 4Z4DX is "4Z" + "4DX" to
        // anyone reading 4Z as the country, and "4Z4" + "DX" to anyone reading 4Z4 as the call area -
        // both are ordinary ways to look for that station, and both have to find it. The program used to
        // impose its own cut (at the last digit) and compare each box against its own half, so one of the
        // two readings simply found nothing.
        //
        // So no cut point is chosen at all: the callsign must START with what is in Prefix and END with
        // what is in Suffix, without the two overlapping. That holds wherever the operator imagines the
        // division, and it cannot find a station the two fragments do not really belong to.
        //
        // Tested against the identity base form ("4Z5SL/M" -> "4Z5SL") so a portable operation is still
        // found by its suffix, and against the part after a leading stroke so 4X/OK1DL answers to OK1
        // as well as to 4X.
        private static bool CallsignMatchesHalves(string dxCall, string prefix, string suffix)
        {
            if (string.IsNullOrEmpty(dxCall)) return false;

            prefix = prefix ?? string.Empty;
            suffix = suffix ?? string.Empty;

            // The callsign exactly as logged, so a whole call typed into one box finds itself even when
            // it carries a stroke - "4Z5SL/M" is not its own base form, which is "4Z5SL".
            if (WrapsAround(dxCall.Trim(), prefix, suffix)) return true;

            string baseCall = CallsignIdentity.Base(dxCall);
            if (WrapsAround(baseCall, prefix, suffix)) return true;

            int slash = baseCall.LastIndexOf('/');
            if (slash >= 0 && slash < baseCall.Length - 1
                && WrapsAround(baseCall.Substring(slash + 1), prefix, suffix))
                return true;

            // Second chance: the halves as the program splits them. This is what lets a partly typed
            // suffix narrow the list as you type - "D" then "DX" - which ends-with alone cannot do,
            // since a callsign ending in DX does not end in D.
            CallsignIdentity.Split(dxCall, out string qPrefix, out string qSuffix);
            return HalfMatches(qPrefix, prefix, isPrefix: true)
                && HalfMatches(qSuffix, suffix, isPrefix: false);
        }

        // The typed fragments sit at the two ends of this callsign, and do not overlap in the middle.
        // The length test is what stops "4Z4" + "4DX" from claiming 4Z4DX, where the same "4" would
        // have to serve as the end of the prefix and the start of the suffix at once.
        private static bool WrapsAround(string call, string prefix, string suffix)
        {
            if (string.IsNullOrEmpty(call)) return false;
            if (prefix.Length + suffix.Length > call.Length) return false;

            return call.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && call.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
        }

        // True when the typed text matches this half of a callsign.
        //
        // "Starts with" rather than "contains", so typing 4Z finds 4Z5SL (prefix 4Z5) without also
        // dragging in every callsign that merely has those letters somewhere. For a prefix carrying a
        // leading stroke the part AFTER the stroke is tried too: 4X/OK1 is found by 4X and by OK1,
        // which are both reasonable things to be looking for.
        private static bool HalfMatches(string half, string typed, bool isPrefix)
        {
            if (string.IsNullOrEmpty(typed)) return true;
            if (string.IsNullOrEmpty(half)) return false;

            if (half.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return true;

            if (isPrefix)
            {
                int slash = half.LastIndexOf('/');
                if (slash >= 0 && slash < half.Length - 1 &&
                    half.Substring(slash + 1).StartsWith(typed, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private void RunSearch()
        {
            string prefix   = TB_Prefix.Text.Trim();
            string suffix   = TB_Suffix.Text.Trim();
            string country  = CB_Country.Text.Trim();
            string band     = SelectedFilter(CB_Band);
            string mode     = SelectedFilter(CB_Mode);
            string myCall   = SelectedFilter(CB_MyCall);
            string locator  = TB_Locator.Text.Trim();
            string square   = SelectedFilter(CB_Square);
            string comment  = TB_Comment.Text.Trim();
            string anyText  = TB_AnyText.Text.Trim();
            string lotw     = SelectedFilter(CB_Lotw);
            DateTime? from  = DP_From.SelectedDate;
            DateTime? to    = DP_To.SelectedDate;
            // The rest of the QSO's fields, so every field that defines a QSO is searchable.
            string name      = TB_Name.Text.Trim();
            string oper      = TB_Operator.Text.Trim();
            string freq      = TB_Freq.Text.Trim();
            string submode   = SelectedFilter(CB_Submode);
            string myGrid    = TB_MyGrid.Text.Trim();
            string mySquare  = TB_MySquare.Text.Trim();
            string cqz       = SelectedFilter(CB_CqZone);
            string ituz      = SelectedFilter(CB_ItuZone);
            string continent = SelectedFilter(CB_Continent);
            string state     = SelectedFilter(CB_State);
            string propMode  = TB_PropMode.Text.Trim();
            string satName   = TB_SatName.Text.Trim();
            string soapbox   = TB_Soapbox.Text.Trim();
            string time      = TB_Time.Text.Trim();
            string qth       = TB_Qth.Text.Trim();
            string notes     = TB_Notes.Text.Trim();
            string qrz       = SelectedFilter(CB_Qrz);
            string eqsl      = SelectedFilter(CB_Eqsl);
            string clublog   = SelectedFilter(CB_Clublog);
            string paper     = SelectedFilter(CB_Paper);
            string review    = SelectedFilter(CB_Review);
            // WHAT WE SENT, not what came back: these read the upload state kept per service.
            string upLotw    = SelectedFilter(CB_UpLotw);
            string upQrz     = SelectedFilter(CB_UpQrz);
            string upEqsl    = SelectedFilter(CB_UpEqsl);
            string upClublog = SelectedFilter(CB_UpClublog);
            string paperSent = SelectedFilter(CB_PaperSent);

            // No filter set means show the WHOLE log, the way a spreadsheet shows every row until you
            // filter it. An empty grid told the operator nothing about what was in the log and made the
            // window feel broken before the first search.
            bool unfiltered = string.IsNullOrEmpty(prefix) && string.IsNullOrEmpty(suffix) &&
                              string.IsNullOrEmpty(country) && band == null && mode == null &&
                              myCall == null && string.IsNullOrEmpty(locator) &&
                              string.IsNullOrEmpty(square) && string.IsNullOrEmpty(comment) && anyText.Length == 0 &&
                              lotw == null && from == null && to == null &&
                              string.IsNullOrEmpty(name) && string.IsNullOrEmpty(oper) &&
                              string.IsNullOrEmpty(freq) && submode == null &&
                              string.IsNullOrEmpty(myGrid) && string.IsNullOrEmpty(mySquare) &&
                              string.IsNullOrEmpty(cqz) && string.IsNullOrEmpty(ituz) &&
                              continent == null && string.IsNullOrEmpty(propMode) &&
                              string.IsNullOrEmpty(satName) && string.IsNullOrEmpty(soapbox) &&
                              string.IsNullOrEmpty(time) && string.IsNullOrEmpty(state) &&
                              string.IsNullOrEmpty(qth) &&
                              qrz == null && eqsl == null && clublog == null && paper == null &&
                              review == null &&
                              upLotw == null && upQrz == null && upEqsl == null && upClublog == null &&
                              paperSent == null;

            var results = _allQsos.AsEnumerable();

            if (!string.IsNullOrEmpty(prefix) || !string.IsNullOrEmpty(suffix))
                results = results.Where(q => CallsignMatchesHalves(q.DXCall, prefix, suffix));

            // Country is enforced ONLY when no prefix is given. When a prefix IS given, the Country box was
            // auto-filled from it for display, but the real criterion is the callsign prefix - so a QSO
            // with that prefix but a blank/differing Country field is still found.
            if (!string.IsNullOrEmpty(country) && string.IsNullOrEmpty(prefix))
            {
                // An entity NUMBER is matched against the number saved in each QSO (his rule, 2026-12-28:
                // "only the country number is a solid information, the name may be spelled differently").
                // 4Z1TL had 6 QSOs with R1MVW whose name nothing here knew, so going by the name missed
                // them. It is never matched as text inside a country name. Typing 5 must mean entity 5, not
                // every QSO whose country happens to contain the character 5. A picked country
                // arrives here as "336  Israel" and is matched by its number alone, so the name half
                // may be clipped in the box without changing what the search does.
                int wantedCode; string wantedName;
                ReadCountryText(country, out wantedCode, out wantedName);

                if (wantedCode == 0 && string.Equals(wantedName, SearchCountryItem.DeletedGroupName, StringComparison.OrdinalIgnoreCase))
                {
                    // "Deleted countries": every QSO whose entity number is a deleted one.
                    results = results.Where(q => DXCCManager.DeletedEntities.IsDeleted(SearchCountryItem.NumberOf(q)));
                }
                else if (wantedCode > 0)
                {
                    results = results.Where(q => SearchCountryItem.NumberOf(q) == wantedCode);
                }
                else
                {
                    // A full name typed by hand means the country of that name, as if it was picked. Only a part
                    // of a name ("Germ") is looked for in the names the log has.
                    var codes = SearchCountryItem.CodesNamed(_allCountries, wantedName);
                    if (codes.Count > 0)
                        results = results.Where(q => codes.Contains(SearchCountryItem.NumberOf(q)));
                    else
                        results = results.Where(q => q.Country != null &&
                            q.Country.IndexOf(wantedName, StringComparison.OrdinalIgnoreCase) >= 0);
                }
            }

            // Band / mode / my callsign come from dropdowns built out of the log itself, so they are
            // exact matches - picking "20M" must not also bring in "20M" QSOs of some other band whose
            // name merely contains it.
            //
            // Band is enforced ONLY when no frequency is given. When a frequency IS given, the Band box was
            // auto-filled from it for display, but the real criterion is the frequency - so we match on
            // frequency alone and ignore the band, otherwise a QSO logged with a frequency but a blank Band
            // field would be wrongly excluded.
            if (band != null && string.IsNullOrEmpty(freq))
                results = results.Where(q => string.Equals(q.Band, band, StringComparison.OrdinalIgnoreCase));

            if (mode != null)
                results = results.Where(q => string.Equals(q.Mode, mode, StringComparison.OrdinalIgnoreCase));

            if (myCall != null)
                results = results.Where(q => string.Equals(q.MyCall, myCall, StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrEmpty(locator))
                results = results.Where(q => q.DXLocator != null &&
                    q.DXLocator.IndexOf(locator, StringComparison.OrdinalIgnoreCase) >= 0);

            // Holyland square, CQ / ITU zone and State are picked from the log's own values now, so they
            // are exact matches like Band and Mode. As free text they were "contains" matches, where
            // zone 1 also returned 10, 11, 12 ... 19 and every other zone with a 1 in it.
            if (square != null)
                results = results.Where(q => string.Equals(q.SRX, square, StringComparison.OrdinalIgnoreCase));

            if (lotw != null)
            {
                // GRANTED IS NOT A THIRD KIND OF CONFIRMATION, it is what the ARRL did with one: the
                // QSO was sent in for an award and credited. It lives in the LoTW list because that is
                // where the credit comes from, and because an operator looking at his LoTW column is
                // asking exactly this question - which of these have already counted for DXCC.
                //
                // Read the same way the certificate tables read it, through ArrlCertificates, so the
                // Workshop and Statistics can never come to disagree about what "granted" means.
                if (lotw == LotwGranted)
                    results = results.Where(q => ArrlCertificates.HasDxccCredit(q.CreditGranted));
                else
                {
                    bool wantConfirmed = lotw == LotwConfirmed;
                    results = results.Where(q => (q.LotwQslRcvd == 1) == wantConfirmed);
                }
            }

            // The rest of the QSO's fields - all "contains" matches, like Locator / Square / Comment.
            if (!string.IsNullOrEmpty(name))
                results = results.Where(q => q.Name != null && q.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);
            if (!string.IsNullOrEmpty(oper))
                results = results.Where(q => q.Operator != null && q.Operator.IndexOf(oper, StringComparison.OrdinalIgnoreCase) >= 0);
            if (!string.IsNullOrEmpty(freq))
                results = results.Where(q => q.Freq != null && q.Freq.IndexOf(freq, StringComparison.OrdinalIgnoreCase) >= 0);
            if (submode != null)
                results = results.Where(q => string.Equals(q.SUBMode, submode, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(myGrid))
                results = results.Where(q => q.MyLocator != null && q.MyLocator.IndexOf(myGrid, StringComparison.OrdinalIgnoreCase) >= 0);
            if (!string.IsNullOrEmpty(mySquare))
                results = results.Where(q => q.STX != null && q.STX.IndexOf(mySquare, StringComparison.OrdinalIgnoreCase) >= 0);
            if (cqz != null)
                results = results.Where(q => string.Equals(q.CQZone, cqz, StringComparison.OrdinalIgnoreCase));
            if (ituz != null)
                results = results.Where(q => string.Equals(q.ITUZone, ituz, StringComparison.OrdinalIgnoreCase));
            // Continent is enforced ONLY when no prefix is given - with a prefix the continent is implied by
            // the callsign (and shown locked), so the prefix is the real criterion.
            if (continent != null && string.IsNullOrEmpty(prefix))
                results = results.Where(q => string.Equals(q.Continent, continent, StringComparison.OrdinalIgnoreCase));
            if (state != null)
            {
                StateChoice picked = _states.FirstOrDefault(s => s.Text == state);
                if (picked != null) results = results.Where(picked.Has);
            }
            if (!string.IsNullOrEmpty(propMode))
                results = results.Where(q => q.PROP_MODE != null && q.PROP_MODE.IndexOf(propMode, StringComparison.OrdinalIgnoreCase) >= 0);
            if (!string.IsNullOrEmpty(satName))
                results = results.Where(q => q.SAT_NAME != null && q.SAT_NAME.IndexOf(satName, StringComparison.OrdinalIgnoreCase) >= 0);
            if (!string.IsNullOrEmpty(soapbox))
                results = results.Where(q => q.SOAPBOX != null && q.SOAPBOX.IndexOf(soapbox, StringComparison.OrdinalIgnoreCase) >= 0);
            if (!string.IsNullOrEmpty(time))
                results = results.Where(q => q.Time != null && q.Time.IndexOf(time, StringComparison.OrdinalIgnoreCase) >= 0);
            // QTH is free text rather than a dropdown of the log's own values: a log can hold thousands of
            // distinct towns, which is not a list anyone picks from. "Contains", so haifa finds Haifa Bay.
            if (!string.IsNullOrEmpty(qth))
                results = results.Where(q => q.Qth != null && q.Qth.IndexOf(qth, StringComparison.OrdinalIgnoreCase) >= 0);
            // Free text for the same reason as QTH, and "contains" for a stronger one: a note is a
            // sentence somebody wrote, so the words worth finding are in the middle of it.
            if (!string.IsNullOrEmpty(notes))
                results = results.Where(q => q.Notes != null && q.Notes.IndexOf(notes, StringComparison.OrdinalIgnoreCase) >= 0);

            // The other confirmation sources, same "confirmed / not confirmed" logic as LoTW.
            if (qrz != null)     { bool w = qrz == LotwConfirmed;     results = results.Where(q => (q.QrzQslRcvd == 1) == w); }
            if (eqsl != null)    { bool w = eqsl == LotwConfirmed;    results = results.Where(q => (q.EqslQslRcvd == 1) == w); }
            if (clublog != null) { bool w = clublog == LotwConfirmed; results = results.Where(q => (q.ClublogQslRcvd == 1) == w); }
            if (paper != null)   { bool w = paper == LotwConfirmed;   results = results.Where(q => (q.PaperQslRcvd == 1) == w); }

            // WHETHER WE UPLOADED IT, which is a different question from whether it was confirmed - a
            // QSO can be sitting at every service for years and confirmed by none of them. The state is
            // 1 sent, 0 still waiting in the queue, 2 taken out of the queue without being sent.
            if (upLotw != null)    results = results.Where(q => UploadStateMatches(q.LotwStatus, upLotw));
            if (upQrz != null)     results = results.Where(q => UploadStateMatches(q.QrzStatus, upQrz));
            if (upEqsl != null)    results = results.Where(q => UploadStateMatches(q.EqslStatus, upEqsl));
            if (upClublog != null) results = results.Where(q => UploadStateMatches(q.ClublogStatus, upClublog));
            // A paper card he sent by post (ADIF QSL_SENT), the tick in the QSO editor.
            if (paperSent != null) { bool w = paperSent == PaperSentYes; results = results.Where(q => q.PaperQslSent == w); }

            // WHAT THE LOG FIXER HAS SETTLED ABOUT THIS CONTACT, decided in the Fixer's own class so
            // this box and the window that opens when Log Fixer is pressed can never come to mean
            // different things. Approved is split here into the two it is made of - his own judgement
            // and an AI backing him - because looking back over a decision is when that matters.
            // A contact the Fixer checked and found clean matches none of them: it is not new, it was
            // not corrected, and it was never a question he had to answer.
            if (review != null)
            {
                FixerScope want = review == FixedNever       ? FixerScope.NeverChecked
                                : review == FixedYes         ? FixerScope.Fixed
                                : review == ApprovedEither   ? FixerScope.Approved
                                : review == ApprovedWithAi   ? FixerScope.ApprovedByAi
                                : review == EditedByMe       ? FixerScope.EditedByUser
                                                             : FixerScope.ApprovedByUser;
                results = results.Where(q => LogFixerScopeWindow.Matches(q, want));
            }

            // Comments are free text, so this is a "contains" match - the useful thing is finding the
            // QSO where you noted something, not matching how the note began.
            if (!string.IsNullOrEmpty(comment))
                results = results.Where(q => q.Comment != null &&
                    q.Comment.IndexOf(comment, StringComparison.OrdinalIgnoreCase) >= 0);

            // Dates are held as text; compare on the yyyyMMdd form so the ordering is the string
            // ordering and no per-QSO DateTime parsing is needed. "To" is inclusive of that whole day.
            if (from != null)
            {
                string fromKey = from.Value.ToString("yyyyMMdd");
                results = results.Where(q => string.Compare(DateKey(q.Date), fromKey, StringComparison.Ordinal) >= 0);
            }
            if (to != null)
            {
                string toKey = to.Value.ToString("yyyyMMdd");
                results = results.Where(q => string.Compare(DateKey(q.Date), toKey, StringComparison.Ordinal) <= 0);
            }

            // Last, so that the columns it notes are those of the QSOs that are shown.
            _anyTextColumns.Clear();
            if (anyText.Length > 0) results = results.Where(q => AnyText.Has(q, anyText, _anyTextColumns));

            // Newest first, sorted explicitly rather than relying on the order the log happened to hand
            // us - the Date header carries a sort arrow from the moment results appear, and an arrow
            // that is not backed by a real sort is worse than no arrow at all.
            var found = new ObservableCollection<QSO>(
                results.OrderByDescending(q => DateKey(q.Date), StringComparer.Ordinal)
                       .ThenByDescending(q => TimeKey(q.Time), StringComparer.Ordinal));
            // AFTER the rows are bound, not before. Clearing first cleared the ticks but left the
            // DataGrid's own selection holding the very same QSO objects - the search re-runs over the
            // same log - so the highlight survived and Esc emptied every box while the rows stayed lit
            // up. Clearing afterwards clears both, which is now one thing anyway.
            ResultsGrid.DataContext = found;

            // A FIELD SEARCHED BY IS A FIELD SHOWN. Each of these filters has no column of its own, so a
            // search by one of them listed rows without the value they were found by. Every filter that
            // is set shows its column - several filters, several columns - and hides it again once the
            // filter is cleared.
            ShowFilterColumn("Submode",      submode != null);
            ShowFilterColumn("DX Locator",   !string.IsNullOrEmpty(locator));
            ShowFilterColumn("CQ Zone",      cqz != null);
            ShowFilterColumn("ITU Zone",     ituz != null);
            ShowFilterColumn("Continent",    continent != null);
            ShowFilterColumn("State",        state != null);
            ShowFilterColumn("My Callsign",  myCall != null);
            ShowFilterColumn("Operator",     !string.IsNullOrEmpty(oper));
            ShowFilterColumn("My Locator",   !string.IsNullOrEmpty(myGrid));
            ShowFilterColumn("Sent Exchange",!string.IsNullOrEmpty(mySquare));
            ShowFilterColumn("Fixed",        review != null);
            ShowFilterColumn("LoTW Upload",  upLotw != null);
            ShowFilterColumn("QRZ Upload",   upQrz != null);
            ShowFilterColumn("eQSL Upload",  upEqsl != null);
            ShowFilterColumn("Club Log Upload", upClublog != null);
            ShowFilterColumn("Prop Mode",    !string.IsNullOrEmpty(propMode));
            ShowFilterColumn("Sat Name",     !string.IsNullOrEmpty(satName));
            ShowFilterColumn("Soapbox",      !string.IsNullOrEmpty(soapbox));
            foreach (string header in AnyText.Columns.Where(h => !_filterColumns.ContainsKey(h))) ShowFilterColumn(header, false);

            ClearPicks();                    // these are different rows now - see ClearPicks
            ShowDateSortIndicator();
            UpdatePickState();
            TB_Count.Text = found.Count == 1 ? "1 QSO" : $"{found.Count:N0} QSOs";
            TB_Status.Text = unfiltered
                ? $"Showing the whole log — {found.Count:N0} QSO{(found.Count == 1 ? "" : "s")}. Set any filter above to narrow it down."
                : found.Count == 0
                    ? "No QSOs found."
                    : $"{found.Count:N0} QSO{(found.Count == 1 ? "" : "s")} found.";
        }

        // A QSO date reduced to yyyyMMdd for comparison, whatever separators it was stored with
        // ("2019-03-14", "20190314" and "2019/03/14" all become "20190314").
        private static string DateKey(string date)
        {
            if (string.IsNullOrWhiteSpace(date)) return string.Empty;
            var sb = new System.Text.StringBuilder(8);
            foreach (char c in date)
            {
                if (char.IsDigit(c)) sb.Append(c);
                if (sb.Length == 8) break;
            }
            return sb.ToString();
        }

        // A QSO time reduced to digits ("18:43" -> "1843") so it compares as text in clock order.
        private static string TimeKey(string time)
        {
            if (string.IsNullOrWhiteSpace(time)) return string.Empty;
            var sb = new System.Text.StringBuilder(6);
            foreach (char c in time)
            {
                if (char.IsDigit(c)) sb.Append(c);
                if (sb.Length == 6) break;
            }
            return sb.ToString();
        }

        // Puts the sort arrow on Date AND Time (descending), matching how the results were just
        // ordered - the two sort as one, so both show it - and takes it off every other column.
        private void ShowDateSortIndicator()
        {
            foreach (var column in ResultsGrid.Columns)
                column.SortDirection = null;
            foreach (var column in ResultsGrid.Columns)
                if (column.SortMemberPath == "Date" || column.SortMemberPath == "Time")
                    column.SortDirection = ListSortDirection.Descending;
        }

        // Fills every "pick one" filter from what the log actually contains, so the lists can only
        // offer choices that can return something. A dropdown of the log's own values also answers a
        // question a text box could not: what IS in this log - which zones, which states, which
        // squares - without searching for each one to find out.
        //
        // Called again whenever the window is pointed at a different collection (ReplaceSource), because
        // the lists describe THAT log: an Exchange list left over from the previous log would offer
        // values this one never received, and hide the ones it did.
        private void PopulateFilterLists()
        {
            // Puts a list into a box while keeping whatever was selected, if the new list still has it.
            // Re-populating must not silently drop a filter the operator set - the grid would widen
            // underneath them with no visible reason.
            void SetItems(ComboBox box, List<string> values)
            {
                string keep = box.SelectedItem as string;
                box.ItemsSource = values;
                int at = keep == null ? 0 : values.FindIndex(v => string.Equals(v, keep, StringComparison.OrdinalIgnoreCase));
                box.SelectedIndex = at >= 0 ? at : 0;
            }

            // numeric: sort as numbers, not text. The zones are held as text, so plain string ordering
            // put 10 before 9 (and 1, 10, 11, ... 2). Any value that isn't a number sorts after the
            // numbers, alphabetically, rather than being dropped.
            void Fill(ComboBox box, System.Func<QSO, string> pick, bool numeric = false, bool disableWhenEmpty = false)
            {
                var values = _allQsos
                    .Select(pick)
                    .Where(v => !string.IsNullOrWhiteSpace(v))
                    .Select(v => v.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (numeric)
                    values = values
                        .OrderBy(v => { int n; return int.TryParse(v, out n) ? 0 : 1; })
                        .ThenBy(v => { int n; return int.TryParse(v, out n) ? n : 0; })
                        .ThenBy(v => v, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                else
                    values = values.OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToList();

                // Greyed out when the log holds no value at all for that field - so an empty State or
                // Exchange list reads as "this log has none", not as a filter that failed to load.
                if (disableWhenEmpty) box.IsEnabled = values.Count > 0;

                values.Insert(0, AnyItem);
                SetItems(box, values);
            }

            Fill(CB_Band, q => q.Band);
            Fill(CB_Mode, q => q.Mode);
            Fill(CB_MyCall, q => q.MyCall);
            Fill(CB_Continent, q => q.Continent);

            // Band and Continent are left out of disableWhenEmpty on purpose: both are also switched on
            // and off by the Frequency / Prefix boxes, and a second rule touching IsEnabled would fight it.
            Fill(CB_Submode, q => q.SUBMode, disableWhenEmpty: true);
            Fill(CB_CqZone,  q => q.CQZone,  numeric: true, disableWhenEmpty: true);
            Fill(CB_ItuZone, q => q.ITUZone, numeric: true, disableWhenEmpty: true);
            _states = StateChoice.ListFor(_allQsos);
            SetItems(CB_State, new[] { AnyItem }.Concat(_states.Select(s => s.Text)).ToList());
            Fill(CB_Square,  q => q.SRX,     disableWhenEmpty: true);

            // Fixed choices, not values found in the log: "not confirmed" has to be offerable even when
            // every QSO happens to be confirmed, and the other way round.
            foreach (var cb in new[] { CB_Qrz, CB_Eqsl, CB_Clublog, CB_Paper })
                SetItems(cb, new List<string> { AnyItem, LotwConfirmed, LotwNotConfirmed });

            // LoTW has a third answer the others cannot have: the ARRL granted the QSO towards an
            // award. Only LoTW carries that back (CREDIT_GRANTED), so only this list offers it.
            SetItems(CB_Lotw, new List<string> { AnyItem, LotwConfirmed, LotwNotConfirmed, LotwGranted });

            // Fixed choices for the same reason: "Waiting" has to be offerable on a log where nothing
            // is waiting today.
            foreach (var cb in new[] { CB_UpLotw, CB_UpQrz, CB_UpEqsl, CB_UpClublog })
                SetItems(cb, new List<string> { AnyItem, UploadSent, UploadWaiting, UploadNotSent });
            SetItems(CB_PaperSent, new List<string> { AnyItem, PaperSentYes, PaperSentNo });

            // The same answers, worded the same way, as the window that opens when Log Fixer is
            // pressed - with approved split into who approved it, which is a question only worth
            // asking when looking back.
            SetItems(CB_Review, new List<string> { AnyItem, FixedNever, FixedYes, ApprovedEither,
                                                   ApprovedByMe, ApprovedWithAi, EditedByMe });
        }

        private const string LotwConfirmed = "Confirmed";
        private const string LotwNotConfirmed = "Not confirmed";

        // The ARRL has credited this QSO towards an award (ADIF CREDIT_GRANTED), which is a step
        // beyond being confirmed: confirmed is what the other station did, granted is what the ARRL
        // did with it afterwards.
        private const string LotwGranted = "Granted";

        // Whether a paper card was sent to the other station.
        private const string PaperSentYes = "Sent";
        private const string PaperSentNo = "Not sent";

        // The three upload states, in the words the operator sees. "Not sent" is the queue-cleared
        // state: it was waiting, it was taken out, and it never went anywhere.
        private const string UploadSent = "Uploaded";
        private const string UploadWaiting = "Waiting";
        private const string UploadNotSent = "Not sent";

        // ---- Columns that appear with their filter -----------------------------------------------
        //
        // One per filter that has no column in the table. Hidden until a search uses that filter (see
        // RunSearch), unless he ticked it in Choose Columns. Appended after Notes, so no column the operator knows the place of moves, and
        // keyed by header like every other column, so a drag or a width is remembered. The upload
        // headers say "Upload" because "LoTW", "QRZ"... already name the confirmation columns.
        private readonly Dictionary<string, DataGridColumn> _filterColumns = new Dictionary<string, DataGridColumn>();
        private readonly HashSet<DataGridColumn> _filterColumnsInUse = new HashSet<DataGridColumn>();
        private readonly HashSet<string> _anyTextColumns = new HashSet<string>(StringComparer.Ordinal);

        private void AddFilterColumns()
        {
            AddFilterColumn("Submode",     "SUBMode");
            AddFilterColumn("DX Locator",  "DXLocator");
            AddFilterColumn("CQ Zone",     "CQZone");
            AddFilterColumn("ITU Zone",    "ITUZone");
            AddFilterColumn("Continent",   "Continent");
            AddFilterColumn("State",       "State");
            AddFilterColumn("My Callsign", "MyCall");
            AddFilterColumn("Operator",    "Operator");
            AddFilterColumn("My Locator",  "MyLocator");
            AddFilterColumn("Sent Exchange","STX");
            AddFilterColumn("Fixed",       "ReviewState", new FuncConverter(v => ReviewText((int)v)));
            var upload = new FuncConverter(v => UploadText((int)v));
            AddFilterColumn("LoTW Upload",     "LotwStatus",    upload);
            AddFilterColumn("QRZ Upload",      "QrzStatus",     upload);
            AddFilterColumn("eQSL Upload",     "EqslStatus",    upload);
            AddFilterColumn("Club Log Upload", "ClublogStatus", upload);
            AddFilterColumn("Prop Mode",   "PROP_MODE");
            AddFilterColumn("Sat Name",    "SAT_NAME");
            AddFilterColumn("Soapbox",     "SOAPBOX");
        }

        private void AddFilterColumn(string header, string path, IValueConverter converter = null)
        {
            var cellText = new Style(typeof(TextBlock));
            cellText.Setters.Add(new Setter(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center));
            cellText.Setters.Add(new Setter(TextBlock.PaddingProperty, new Thickness(5, 0, 5, 0)));
            var col = new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(path) { Mode = BindingMode.OneWay, Converter = converter },
                SortMemberPath = path,
                IsReadOnly = true,
                Width = DataGridLength.Auto,
                MinWidth = 60,
                ElementStyle = cellText,
                Visibility = Visibility.Collapsed
            };
            ResultsGrid.Columns.Add(col);
            _filterColumns[header] = col;
        }

        private void ShowFilterColumn(string header, bool show)
        {
            DataGridColumn col = ResultsGrid.Columns.FirstOrDefault(c => c.Header as string == header);
            if (col == null) return;
            show |= _anyTextColumns.Contains(header);      // Any text was found in it
            if (show) _filterColumnsInUse.Add(col); else _filterColumnsInUse.Remove(col);
            bool ticked = LogTableColumns.Workshop.IsShown(col, LogTableColumns.Workshop.Parse(Properties.Settings.Default.WorkshopColumnsChosen));
            col.Visibility = show || ticked ? Visibility.Visible : Visibility.Collapsed;
        }

        // The same words the Fixed filter offers, so a column and its filter never disagree.
        internal static string ReviewText(int state)
        {
            switch (state)
            {
                case 0:  return FixedNever;
                case 1:  return "Fixed";
                case 2:  return ApprovedByMe;
                case 4:  return ApprovedWithAi;
                case LogVerifierWindow.EditedByUserState: return EditedByMe;
                case 3:  return "Checked, nothing to fix";
                default: return string.Empty;
            }
        }

        // The same words the "Uploaded to" filters offer - see UploadStateMatches.
        internal static string UploadText(int status)
        {
            if (status == 1) return UploadSent;
            if (status == 0) return UploadWaiting;
            if (status == 2) return UploadNotSent;
            return string.Empty;
        }

        private sealed class FuncConverter : IValueConverter
        {
            private readonly Func<object, string> _convert;
            public FuncConverter(Func<object, string> convert) { _convert = convert; }
            public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            {
                try { return value == null ? string.Empty : _convert(value); }
                catch (Exception swallowed) { Log.Swallow(swallowed); return string.Empty; }
            }
            public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
                => Binding.DoNothing;
        }

        private static bool UploadStateMatches(int status, string wanted)
        {
            if (wanted == UploadSent)    return status == 1;
            if (wanted == UploadWaiting) return status == 0;
            return status == 2;                                  // "Not sent"
        }

        // What the Log Fixer has settled about this QSO: never checked (review_state 0), checked and
        // fixed (1), approved on his own judgement (2), approved with an AI backing him (4). Checked
        // and clean (3) is none of these - it was never a question he had to answer.
        // The words themselves come from the Fixer's own chooser, so the lists cannot drift apart.
        private const string FixedNever = LogFixerScopeWindow.NeverLabel;
        private const string FixedYes = LogFixerScopeWindow.FixedLabel;
        private const string ApprovedEither = LogFixerScopeWindow.ApprovedLabel;
        private const string ApprovedByMe = LogFixerScopeWindow.ApprovedByUserLabel;
        private const string ApprovedWithAi = LogFixerScopeWindow.ApprovedByAiLabel;
        private const string EditedByMe = "Edited by me";

        // Picks an item by its text, for the Log Fixer's chooser: its two "already checked" buttons
        // answer themselves by setting this box rather than by opening a window.
        private static void SetFilter(ComboBox box, string item)
        {
            if (box == null) return;
            foreach (object o in box.Items)
                if (string.Equals(o as string, item, StringComparison.Ordinal))
                { box.SelectedItem = o; return; }
        }

        // Dropdown / date-picker changes only refresh the Clear button. The search still runs on
        // Search, Enter or Esc, so picking a band does not fire a search through a half-typed callsign.
        private void Filter_Changed(object sender, RoutedEventArgs e) => UpdateClearButton();

        // ---- Undo -----------------------------------------------------------------------------------
        //
        // Every committed cell edit becomes one step, kept while the window is open. A step holds ALL
        // the fields that actually changed, not just the cell that was typed in: editing the frequency
        // also rewrites the band, and undoing one without the other would leave a QSO with the old
        // frequency and the new band - a contradiction neither value would explain.
        //
        // The changed set is found by comparing a snapshot taken before the save with the values after
        // it, so a derived rewrite is captured automatically rather than by remembering to list it here.
        private class EditStep
        {
            public QSO Qso;
            public Dictionary<string, string> Before;   // only the fields that changed (null for a delete)
            public string Label;
            public bool IsDelete;                        // true = this step deleted Qso; undo re-inserts it
            public long LogId;                           // the log to restore a deleted QSO into

            // A multi-row delete from the selection menu: ONE step that removed all of these, so one
            // press of Undo puts all of them back. Null for every other kind of step.
            public List<QSO> BatchQsos;
            public List<long> BatchLogIds;               // the log each of them came from, same order

            // A group edit (GroupEdit): the QSOs it changed and, for each, the old value of every
            // field it changed. One press of Undo puts all of them back.
            public List<QSO> BatchEditQsos;
            public List<Dictionary<string, string>> BatchEditBefore;
        }

        private readonly Stack<EditStep> _undo = new Stack<EditStep>();

        private static readonly string[] EditableFields =
            { "Date", "Time", "Name", "Freq", "Band", "RST_RCVD", "RST_SENT", "Mode", "SUBMode", "SRX", "Comment" };

        private static readonly Dictionary<string, System.Reflection.PropertyInfo> FieldProps = BuildFieldProps();

        private static Dictionary<string, System.Reflection.PropertyInfo> BuildFieldProps()
        {
            var map = new Dictionary<string, System.Reflection.PropertyInfo>(StringComparer.Ordinal);
            foreach (string field in EditableFields)
            {
                var property = typeof(QSO).GetProperty(field);
                if (property != null && property.CanRead && property.CanWrite && property.PropertyType == typeof(string))
                    map[field] = property;
            }
            return map;
        }

        private static Dictionary<string, string> Snapshot(QSO qso)
        {
            var snapshot = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in FieldProps)
                snapshot[pair.Key] = pair.Value.GetValue(qso) as string;
            return snapshot;
        }

        // Column headers, so the status line says "RST-R" rather than "RST_RCVD".
        private static string Pretty(string field)
        {
            switch (field)
            {
                case "RST_RCVD": return "RST-R";
                case "RST_SENT": return "RST-S";
                case "Freq":     return "Frequency";
                case "SRX":      return "Exchange";
                case "SUBMode":  return "Submode";
                default:         return field;
            }
        }

        // The fields the editor actually altered, each mapped to the value it held before. Empty means
        // the commit changed nothing at all - which is the normal case, because the DataGrid opens a
        // cell's editor on a plain click on the cell that is already current. See
        // ResultsGrid_CellEditEnding.
        private static Dictionary<string, string> ChangedFields(QSO qso, Dictionary<string, string> before)
        {
            var changed = new Dictionary<string, string>(StringComparer.Ordinal);
            var after = Snapshot(qso);
            foreach (var pair in before)
            {
                string was = pair.Value ?? string.Empty;
                after.TryGetValue(pair.Key, out string now);
                if (!string.Equals(was, now ?? string.Empty, StringComparison.Ordinal))
                    changed[pair.Key] = pair.Value;
            }
            return changed;
        }

        private void RecordUndoStep(QSO qso, Dictionary<string, string> before)
        {
            var changed = ChangedFields(qso, before);
            if (changed.Count == 0) return;   // committed the same value: nothing to undo

            var names = new List<string>();
            foreach (string key in changed.Keys) names.Add(Pretty(key));

            _undo.Push(new EditStep
            {
                Qso = qso,
                Before = changed,
                Label = $"{qso.DXCall} — {string.Join(", ", names)}"
            });
            UpdateUndoButton();
        }

        private void UpdateUndoButton()
        {
            if (Btn_Undo == null) return;
            bool any = _undo.Count > 0;
            Btn_Undo.IsEnabled = any;

            // THE ARROW IS PART OF THE BUTTON, not decoration on the XAML. This line used to write a
            // bare "Undo" over it, so the button lost its arrow the moment anything was undone and
            // looked like a different button from the one that had been there a second earlier.
            Btn_Undo.Content = any ? string.Format("↶ Undo ({0})", _undo.Count) : "↶ Undo";

            // THE COLOURS BELONG TO THE STYLE. They used to be painted on here - red while there was
            // something to undo, cleared when there was not - and a local value outranks a style, so
            // the red keycap could not colour its own face, and clearing it left a plain button beside
            // a styled one. DangerActionButtonStyle already says red at rest, blue under the mouse and
            // grey when disabled; IsEnabled above is all it needs to be told.
            Btn_Undo.ToolTip = any
                ? "Undo: " + _undo.Peek().Label
                : "Nothing to undo. Changes made in this window can be undone until it is closed.";
        }

        private void Btn_Undo_Click(object sender, RoutedEventArgs e) => UndoLastEdit();

        // Re-reads the rows so a changed display option (the LoTW callsign tint) shows immediately.
        internal void RefreshRows()
        {
            if (_cellInEdit) return;   // a refresh inside an edit transaction is not allowed
            try { ResultsGrid.Items.Refresh(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Points the window at a freshly-loaded QSO collection and re-runs the current search, so an
        // OPEN Search window reflects data that changed underneath it - the LoTW confirmation marking
        // reassigns the main window's collection, and without this the search would keep showing the
        // old objects, which never received the ticks.
        // What the caption calls the set of QSOs on show. Normally the log's name; a window opened on a
        // SLICE of a log (the Statistics window's deleted entities, say) says which slice, so a count far
        // smaller than the log's does not read as data gone missing.
        // VERIFY, over exactly the rows on screen. The import report ends by saying Verify is where the
        // findings can be acted on, and this is that button: it checks what the filters above have
        // narrowed the log down to, so an operator can work through one country, one year or one band
        // at a time instead of the whole logbook at once.
        //
        // Nothing is written by opening it. The verifier lists what it finds, ticks nothing, copies the
        // database before it writes, and only touches the QSOs whose rows were ticked.
        // STATISTICS OF THE ROWS LISTED. The main window owns the Statistics windows, so it hands this
        // Workshop a handler and the button appears; a Workshop nobody gave one to shows no button.
        // The handler gets a COPY of the list as it stands now - a later search here does not change
        // the numbers in a window already open.
        private Action<ObservableCollection<QSO>> _statisticsHandler;

        public void EnableStatistics(Action<ObservableCollection<QSO>> handler)
        {
            _statisticsHandler = handler;
            Btn_Statistics.Visibility = handler != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Btn_Statistics_Click(object sender, RoutedEventArgs e)
        {
            var shown = ResultsGrid.DataContext as System.Collections.Generic.IEnumerable<QSO>;
            var list = shown == null ? new System.Collections.Generic.List<QSO>() : shown.Where(q => q != null).ToList();
            if (list.Count == 0)
            {
                HolyMessageBox.ShowWarning("No QSOs are listed, so there is nothing to count.", "Statistics", this);
                return;
            }
            _statisticsHandler?.Invoke(new ObservableCollection<QSO>(list));
        }

        private void Btn_Verify_Click(object sender, RoutedEventArgs e)
        {
            var shown = ResultsGrid.DataContext as System.Collections.Generic.IEnumerable<QSO>;
            var list = shown == null ? new System.Collections.Generic.List<QSO>() : shown.ToList();
            if (list.Count == 0)
            {
                HolyMessageBox.ShowWarning(
                    "There are no QSOs on screen to check.\n\n"
                    + "The Log Fixer checks what the table is showing. Press Clear to bring the "
                    + "whole log back, then press Log Fixer again.",
                    "Log Fixer", this);
                return;
            }

            // ASKED FIRST, NOT HANDED THE LOT. Twenty-eight thousand contacts is a long scan and a long
            // table, and after the first run most of it is ground he has already been over. The chooser
            // puts a count against each answer before he commits to one; Cancel there opens nothing.
            FixerScope? scope = LogFixerScopeWindow.Ask(list, this);
            if (scope == null) return;

            // ── LOOKING BACK IS NOT SCANNING ────────────────────────────────────────────────────
            //
            // "Already checked and fixed" ran the scan over 4,371 contacts that had just been put
            // right, found nothing wrong with a single one of them - because there is nothing wrong
            // with them - and showed an empty table. It never could show anything else.
            //
            // What he wants from those two buttons is the LIST: which contacts did I settle. The Fixer
            // opens on them as a plain table - no scan, nothing to tick - because that is the window he
            // pressed the button in. The Workshop's own Fixed filter is there for the same question
            // asked from the Workshop; this one belongs to the Fixer.
            if (scope == FixerScope.Fixed || scope == FixerScope.Approved || scope == FixerScope.EditedByUser)
            {
                List<QSO> settled = LogFixerScopeWindow.Pick(list, scope.Value);
                if (settled.Count == 0) return;
                string what = scope == FixerScope.Fixed        ? "the Log Fixer has corrected"
                            : scope == FixerScope.EditedByUser ? "you have edited yourself"
                                                               : "you have approved as they are";
                LogVerifierWindow.AsList(settled, "Log Fixer",
                    settled.Count.ToString("N0") + " QSO" + (settled.Count == 1 ? "" : "s") + " "
                    + what).Show();
                return;
            }

            list = LogFixerScopeWindow.Pick(list, scope.Value);
            if (list.Count == 0) return;

            try
            {
                // Named with the count, because this is usually NOT the whole log and the window must
                // not look as though it has checked one when it has checked twenty-six.
                if (!LogVerifierWindow.MayOpen(this)) return;
                string what = TB_TitleLog != null && !string.IsNullOrWhiteSpace(TB_TitleLog.Text)
                    ? TB_TitleLog.Text.Trim()
                    : "this log";
                // ALL MEANS "CHECK EVERYTHING", NOT "SHOW ME EVERYTHING AGAIN". A contact he has fixed
                // or approved is settled, and listing it again as a problem under All is the window
                // arguing with a decision he made this morning. Settled rows are dropped there, and on
                // Never checked there are none to drop.
                //
                // The two "already checked" buttons are the exception, and the only reason they exist:
                // there, looking again at what was settled IS the job, so nothing is hidden.
                bool showSettled = scope == FixerScope.Fixed || scope == FixerScope.Approved;
                var verifier = new LogVerifierWindow(list, $"{what}  ({list.Count:N0} QSOs)", !showSettled);
                verifier.OpenBeside(this, () => AfterLogFixer(verifier));
            }
            catch (Exception ex)
            {
                HolyMessageBox.ShowError(
                    "Could not check these QSOs.\n\n" + ex.Message + "\n\n"
                    + HolyMessageBox.WhatToDo(ex.Message, "press Log Fixer"),
                    "Log Fixer", this);
            }
        }

        private void AfterLogFixer(LogVerifierWindow verifier)
        {
            if (verifier.DeletedIds.Count > 0)
            {
                foreach (var rows in new[] { ResultsGrid.DataContext as ObservableCollection<QSO>, _allQsos })
                    if (rows != null)
                        foreach (var q in rows.Where(x => verifier.DeletedIds.Contains(x.id)).ToList()) rows.Remove(q);
                UpdatePickState();
            }
            if (!_cellInEdit) ResultsGrid.Items.Refresh();   // corrections are written into the very objects shown here
        }

        public void SetTitleLog(string label)
        {
            string text = string.IsNullOrWhiteSpace(label) ? "(unnamed log)" : label.Trim();
            TB_TitleLog.Text = text;
            Title = "Log Workshop — " + text;
        }

        public void ReplaceSource(ObservableCollection<QSO> qsos)
        {
            if (qsos == null || _cellInEdit) return;
            if (_allQsos != null) _allQsos.CollectionChanged -= OnSourceCollectionChanged;
            _allQsos = qsos;
            try
            {
                // The dropdowns are built FROM the log, so a new collection means new lists. Selections
                // that still exist in the new log survive; ones that don't fall back to "(any)".
                PopulateFilterLists();
                SizeFilterListsToContent();
                WatchSourceForNewValues();
                RunSearch();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // A QSO logged while this window is open can carry a value no other QSO has - the first QSO
        // into a state, a zone or a Holyland square. Without this the dropdowns would keep describing
        // the log as it was when the window opened, and that square could not be picked until it was
        // closed and reopened.
        private void WatchSourceForNewValues()
        {
            if (_allQsos == null) return;
            _allQsos.CollectionChanged += OnSourceCollectionChanged;
        }

        private void OnSourceCollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            // A CONTACT DELETED ANYWHERE IS GONE FROM HERE TOO.
            //
            // This window used to keep showing a QSO after it had been deleted in the log table - and
            // its rows are not a picture, they are the thing itself: that row could still be opened,
            // edited, uploaded or exported, all of it aimed at a contact the database no longer holds.
            //
            // Done BEFORE the two guards below, because they are about not disturbing a dropdown or a
            // cell mid-edit, and a row that should not exist outranks both.
            //
            // Only removals are acted on. A newly logged QSO does NOT re-run the search: that would
            // throw away the operator's ticks and his place in the list every time he logs a contact,
            // and a result set missing a new row is merely incomplete, where a deleted row is wrong.
            if (e.OldItems != null && e.OldItems.Count > 0)
            {
                try
                {
                    var shown = ResultsGrid?.DataContext as ObservableCollection<QSO>;
                    if (shown != null)
                        foreach (QSO gone in e.OldItems.OfType<QSO>())
                            shown.Remove(gone);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }

            // Not while a cell is being edited, and not while a list is open under the operator's
            // cursor - replacing the items of an open dropdown closes it mid-choice.
            if (_cellInEdit) return;
            foreach (var cb in new[] { CB_Band, CB_Mode, CB_MyCall, CB_Continent, CB_Submode,
                                       CB_CqZone, CB_ItuZone, CB_State, CB_Square })
                if (cb != null && cb.IsDropDownOpen) return;

            try
            {
                PopulateFilterLists();
                SizeFilterListsToContent();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void UndoLastEdit()
        {
            if (_undo.Count == 0) return;

            EditStep step = _undo.Pop();
            try
            {
                if (step.BatchEditQsos != null)
                {
                    // A group edit: old values back in memory, then all written in one go. If the
                    // write fails, the new values go back and the step stays for another try.
                    var qs = step.BatchEditQsos;
                    var nowValues = new List<Dictionary<string, string>>();
                    for (int i = 0; i < qs.Count; i++)
                    {
                        var now = new Dictionary<string, string>(StringComparer.Ordinal);
                        foreach (var pair in step.BatchEditBefore[i])
                        {
                            var p = typeof(QSO).GetProperty(pair.Key);
                            now[pair.Key] = p.GetValue(qs[i]) as string;
                            p.SetValue(qs[i], pair.Value);
                        }
                        nowValues.Add(now);
                    }
                    try
                    {
                        var dalEdit = DataAccess.GetInstance();
                        if (dalEdit == null) throw new InvalidOperationException("The database is not open.");
                        dalEdit.UpdateMany(qs);
                    }
                    catch (Exception ex)
                    {
                        for (int i = 0; i < qs.Count; i++)
                            foreach (var pair in nowValues[i])
                                typeof(QSO).GetProperty(pair.Key).SetValue(qs[i], pair.Value);
                        Log.Warn("Undoing a group edit failed, nothing was changed: " + ex.Message);
                        _undo.Push(step);
                        TB_Status.Text = "Could not undo the change. Nothing was changed: " + ex.Message;
                        UpdateUndoButton();
                        return;
                    }
                    try { ResultsGrid.Items.Refresh(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                    TB_Status.Text = $"Undone: {step.Label}."
                                   + (_undo.Count > 0 ? $"  {_undo.Count} more can be undone." : "  Nothing left to undo.")
                                   + "  (Any upload already queued is not withdrawn.)";
                    UpdateUndoButton();
                    return;
                }

                if (step.IsDelete && step.BatchQsos != null)
                {
                    // A selection delete: every QSO goes back into the log it came from, in one go.
                    // ALL OF THEM, OR NONE (DataAccess.RestoreQsos) - and when it is none, the step is
                    // kept, so Undo can be pressed again. One at a time, a failure half-way left part of
                    // the selection back in the log and the rest gone with the step.
                    var dalBatch = DataAccess.GetInstance();
                    int[] newIds;
                    try
                    {
                        if (dalBatch == null) throw new InvalidOperationException("The database is not open.");
                        newIds = dalBatch.RestoreQsos(step.BatchQsos, step.BatchLogIds);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("Undoing a delete failed, nothing was put back: " + ex.Message);
                        _undo.Push(step);
                        TB_Status.Text = "Could not undo the delete. Nothing was changed: " + ex.Message;
                        UpdateUndoButton();
                        return;
                    }
                    int restored = newIds.Length;
                    for (int i = 0; i < newIds.Length; i++)
                    {
                        QSO q = step.BatchQsos[i];
                        q.id = newIds[i];
                        _allQsos?.Add(q);
                    }
                    try { RunSearch(); } catch (Exception swallowed) { Log.Swallow(swallowed); }

                    TB_Status.Text = $"Restored {restored:N0} QSOs."
                                   + (_undo.Count > 0 ? $"  {_undo.Count} more can be undone." : "  Nothing left to undo.");
                    UpdateUndoButton();
                    return;
                }

                if (step.IsDelete)
                {
                    // Re-insert the deleted QSO into its original log, add it back to the source list, then
                    // rebuild the results so it reappears in the right (sorted) place - a plain Add to the
                    // bound collection can leave it unsorted/off-screen, which looks like "nothing came back".
                    try
                    {
                        var dalOne = DataAccess.GetInstance();
                        if (dalOne == null) throw new InvalidOperationException("The database is not open.");
                        step.Qso.id = dalOne.RestoreQsos(new[] { step.Qso }, new[] { step.LogId })[0];
                    }
                    catch (Exception ex)
                    {
                        // Nothing was written: the step is kept, as for a selection above.
                        Log.Warn("Undoing a delete failed, nothing was put back: " + ex.Message);
                        _undo.Push(step);
                        TB_Status.Text = "Could not undo the delete. Nothing was changed: " + ex.Message;
                        UpdateUndoButton();
                        return;
                    }
                    _allQsos?.Add(step.Qso);
                    try { RunSearch(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                    try { ResultsGrid.SelectedItem = step.Qso; ResultsGrid.ScrollIntoView(step.Qso); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }

                    TB_Status.Text = $"Restored {step.Qso.DXCall}."
                                   + (_undo.Count > 0 ? $"  {_undo.Count} more can be undone." : "  Nothing left to undo.");
                    UpdateUndoButton();
                    return;
                }

                foreach (var pair in step.Before)
                    FieldProps[pair.Key].SetValue(step.Qso, pair.Value);

                DataAccess.GetInstance()?.Update(step.Qso);
                try { ResultsGrid.Items.Refresh(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                // Said plainly: putting the values back does NOT chase the QSL services, which may
                // already have been handed the corrected version.
                TB_Status.Text = $"Undone: {step.Label}."
                               + (_undo.Count > 0 ? $"  {_undo.Count} more can be undone." : "  Nothing left to undo.")
                               + "  (Any upload already queued is not withdrawn.)";
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                TB_Status.Text = "Could not undo that change: " + ex.Message;
            }
            UpdateUndoButton();
        }

        // ---- Re-uploading a QSO after it has been corrected -----------------------------------------
        //
        // Held per QSO rather than per cell: correcting Name, then RST, then Comment on one contact is
        // one correction, and asking three times would train the operator to dismiss the question.
        private QSO _editedQso;
        private readonly SortedSet<string> _editedFields = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        // Set when a save rewrote a cell the operator did not type in; acted on once the row's edit
        // transaction has closed (see SaveEditedQso).
        private bool _refreshWhenRowDone;

        // True between opening a cell editor and closing it, so the window-level Esc handler can stand
        // aside and let the DataGrid cancel the edit.
        private bool _cellInEdit;

        private void RememberEdit(QSO qso, string fieldLabel)
        {
            // Moved to a different QSO without a row commit in between - settle up for the old one.
            if (_editedQso != null && !ReferenceEquals(_editedQso, qso))
                OfferReupload();

            _editedQso = qso;
            if (!string.IsNullOrWhiteSpace(fieldLabel)) _editedFields.Add(fieldLabel);
        }

        // The upload services this operator actually uses, each flagged with whether it already holds
        // this QSO.
        private static List<KeyValuePair<string, bool>> ServicesFor(QSO qso)
        {
            var list = new List<KeyValuePair<string, bool>>();
            var s = Properties.Settings.Default;
            if (s.UseLotwService)    list.Add(new KeyValuePair<string, bool>("LoTW", qso.LotwStatus == 1));
            if (s.UseEqslService)    list.Add(new KeyValuePair<string, bool>("eQSL", qso.EqslStatus == 1));
            if (s.UseQrzLogbook)     list.Add(new KeyValuePair<string, bool>("QRZ Logbook", qso.QrzStatus == 1));
            if (s.UseClublogService) list.Add(new KeyValuePair<string, bool>("Club Log", qso.ClublogStatus == 1));
            return list;
        }

        // Offers to send the corrected QSO to the logging services, by putting it back in their normal
        // pending queues - the same queues a brand-new QSO goes through, so no second upload path
        // exists to drift out of step with the first.
        private void OfferReupload()
        {
            QSO qso = _editedQso;
            var fields = new List<string>(_editedFields);
            _editedQso = null;
            _editedFields.Clear();

            if (qso == null || fields.Count == 0) return;

            var services = ServicesFor(qso);
            if (services.Count == 0) return;   // no upload services switched on - nothing to offer

            try
            {
                bool anyAlreadySent = services.Exists(x => x.Value);

                var text = new StringBuilder();
                text.AppendLine($"{qso.DXCall}   {qso.Date} {qso.Time}");
                text.AppendLine("Changed: " + string.Join(", ", fields));
                text.AppendLine();
                text.AppendLine("Send the corrected QSO to:");
                foreach (var service in services)
                    text.AppendLine("    • " + service.Key + (service.Value ? "     (already uploaded)" : ""));

                if (anyAlreadySent)
                {
                    text.AppendLine();
                    text.AppendLine("A service that already holds this QSO usually IGNORES a repeat upload, so the");
                    text.AppendLine("correction may never reach it. And if the date, time, mode or frequency changed,");
                    text.AppendLine("it may store the contact a SECOND time instead of replacing the old one.");
                }

                text.AppendLine();
                text.Append("Put it back in the upload queue?");

                if (!HolyMessageBox.ShowConfirm(text.ToString(), "Upload the corrected QSO?",
                                                HolyMsgType.Warning, this))
                    return;

                var dal = DataAccess.GetInstance();
                if (dal == null) return;

                var s = Properties.Settings.Default;
                if (s.UseLotwService)    { dal.SetLotwStatus(qso.id, 0);    qso.LotwStatus = 0; }
                if (s.UseEqslService)    { dal.SetEqslStatus(qso.id, 0);    qso.EqslStatus = 0; }
                if (s.UseQrzLogbook)     { dal.SetQrzStatus(qso.id, 0);     qso.QrzStatus = 0; }
                if (s.UseClublogService) { dal.SetClublogStatus(qso.id, 0); qso.ClublogStatus = 0; }

                TB_Status.Text = $"{qso.DXCall} queued for upload to " +
                                 string.Join(", ", services.ConvertAll(x => x.Key)) + ".";
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                TB_Status.Text = "Could not queue the QSO for upload: " + ex.Message;
            }
        }

        // Leaving the row means the correction to THIS QSO is finished.
        private void ResultsGrid_RowEditEnding(object sender, DataGridRowEditEndingEventArgs e)
        {
            if (e.EditAction != DataGridEditAction.Commit) return;
            // Deferred for the same reason as the cell commit: the final write lands after this event,
            // and the row's edit transaction is only closed once it has.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_refreshWhenRowDone)
                {
                    _refreshWhenRowDone = false;
                    try { ResultsGrid.Items.Refresh(); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }
                OfferReupload();
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        // Band is not editable while the frequency already decides it.
        //
        // The band is derived from the frequency, so editing it on its own can only ever produce a
        // contradiction - or cost precision, since making the pair agree again would round a logged
        // 14.206000 down to the band's plain 14.2. Change the frequency and the band follows.
        //
        // The exception matters: when the frequency is missing, or is a value no band table
        // recognises, it decides nothing and the band has to stay editable, otherwise exactly the rows
        // that need repairing would be the ones that could not be repaired.
        private void ResultsGrid_BeginningEdit(object sender, DataGridBeginningEditEventArgs e)
        {
            if (e.Column?.SortMemberPath != "Band") return;

            var qso = e.Row?.Item as QSO;
            if (qso == null) return;

            string mhz = HolyLogParser.NormalizeFreqToMhz(qso.Freq);
            string derived = mhz == null ? null : HolyLogParser.convertFreqToBand(mhz);
            if (string.IsNullOrWhiteSpace(derived)) return;   // frequency settles nothing - allow it

            e.Cancel = true;
            TB_Status.Text = $"Band is set by the frequency ({qso.Freq}). "
                           + "Edit the frequency and the band follows.";
        }

        // Runs after the handler above, so a cell it refused is not counted as being in edit.
        private void ResultsGrid_PreparingCellForEdit(object sender, DataGridPreparingCellForEditEventArgs e)
            => _cellInEdit = true;

        // Edits are made in the results table itself, spreadsheet style, and saved when the cell is
        // left. Date, Time and Callsign are deliberately NOT editable: the callsign cell is the QRZ
        // link, and a click that sometimes opens a web page and sometimes starts typing over a
        // callsign is the kind of surprise that loses log data.
        private void ResultsGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            _cellInEdit = false;
            RelockAfterEdit();   // a double-click opened this cell; the grid goes back to read-only
            if (e.EditAction != DataGridEditAction.Commit) return;   // Esc: nothing was changed

            var qso = e.Row?.Item as QSO;
            if (qso == null) return;

            string edited = e.Column?.SortMemberPath;
            string label = e.Column?.Header?.ToString();

            // Captured BEFORE the editor writes back. Two jobs: it is what Undo restores, and it guards
            // against a dropdown destroying a value it does not recognise - a QSO on a band outside
            // KnownBands (say 4M) leaves the ComboBox with nothing selected, and committing that would
            // write a null straight over the band.
            Dictionary<string, string> before = Snapshot(qso);

            // The editor writes its value back as part of committing, which finishes AFTER this event.
            // Saving here would store the OLD value, so the write is deferred one turn.
            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    // A commit that changed NOTHING is not a correction, and it is the common case: the
                    // DataGrid opens a cell's editor on a plain click on the cell that is already
                    // current, so clicking a row twice - or clicking one row and then another - ran the
                    // whole correction path. That wrote the QSO back to the log and asked "Upload the
                    // corrected QSO?" about a contact nobody had touched.
                    if (ChangedFields(qso, before).Count == 0) return;

                    SaveEditedQso(qso, edited, before);
                    RecordUndoStep(qso, before);
                    RememberEdit(qso, label);
                }),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        private void SaveEditedQso(QSO qso, string edited, Dictionary<string, string> before)
        {
            try
            {
                // Never let an unrecognised value be blanked out by the dropdown (see above).
                if (string.IsNullOrWhiteSpace(qso.Band)) qso.Band = before["Band"];
                if (string.IsNullOrWhiteSpace(qso.Mode)) qso.Mode = before["Mode"];

                // Frequency and band are uploaded together and TQSL rejects a contact where they
                // contradict each other, so an edit to either keeps the pair honest.
                string note = string.Empty;
                string submode = AdifModes.SubmodeAfter(before["Mode"], qso.Mode, qso.SUBMode);
                if (submode != qso.SUBMode)
                {
                    note = $"  (submode {qso.SUBMode} removed)";
                    qso.SUBMode = submode;
                }
                if (edited == "Freq")
                {
                    // The frequency is the precise value, so it decides the band.
                    string mhz = HolyLogParser.NormalizeFreqToMhz(qso.Freq);
                    string band = mhz == null ? null : HolyLogParser.convertFreqToBand(mhz);
                    if (!string.IsNullOrWhiteSpace(band) &&
                        !string.Equals(band, qso.Band, StringComparison.OrdinalIgnoreCase))
                    {
                        qso.Band = band;
                        note = $"  (band set to {band})";
                    }
                }
                else if (edited == "Band")
                {
                    // Reachable only for a QSO whose frequency decides nothing (see
                    // ResultsGrid_BeginningEdit). A MISSING frequency is filled in from the band, which
                    // at least puts the QSO in the right part of the spectrum for an upload. A
                    // frequency that is present but unrecognised is left strictly alone: it is real
                    // logged data, and replacing it with a round number would destroy the only record
                    // of where the contact actually was.
                    if (string.IsNullOrWhiteSpace(qso.Freq))
                    {
                        string standard = HolyLogParser.convertBandToFreq(qso.Band ?? string.Empty);
                        if (!string.IsNullOrWhiteSpace(standard))
                        {
                            qso.Freq = standard;
                            note = $"  (frequency set to {standard})";
                        }
                    }
                }

                var dal = DataAccess.GetInstance();
                if (dal == null) return;
                dal.Update(qso);
                LogVerifierWindow.ForgetFixerAnswer(qso);   // changed by hand: the Fixer checks it again

                // QSO has no change notification, so a cell this method rewrote BEHIND the operator's
                // back (the Band, after a frequency edit) only redraws when the rows are re-read.
                //
                // Deliberately NOT refreshed here: the row is still inside its edit transaction at this
                // point and WPF forbids Items.Refresh() during one. Doing it anyway threw, and the
                // swallowed exception left the cell drawn blank - which looked exactly like the edit
                // had wiped a value. It is done once the row is finished instead.
                _refreshWhenRowDone = true;

                TB_Status.Text = $"Saved: {qso.DXCall}  {qso.Date} {qso.Time}{note}";
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                TB_Status.Text = "Could not save the change: " + ex.Message;
            }
        }

        // Frequency and Band sort by NUMBER, not by text.
        //
        // Left to the default string sort, "14.200000" comes before "7.100000" because '1' precedes
        // '7', and the bands read 10M, 160M, 20M, 40M - which looks like the sort is simply broken.
        // Every other column is genuinely text and keeps the built-in behaviour.
        private void ResultsGrid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            // Re-sorting moves the rows, so the Shift+click anchor (a position, not a QSO) no longer
            // points at what the operator last clicked. Ticks themselves are untouched.
            _lastPickedIndex = -1;

            string path = e.Column.SortMemberPath;
            bool byBand = path == "Band";
            if (!byBand && path != "Freq") return;   // text column: let the DataGrid handle it

            var view = CollectionViewSource.GetDefaultView(ResultsGrid.ItemsSource) as ListCollectionView;
            if (view == null) return;

            ListSortDirection direction = e.Column.SortDirection == ListSortDirection.Ascending
                ? ListSortDirection.Descending
                : ListSortDirection.Ascending;

            foreach (var column in ResultsGrid.Columns) column.SortDirection = null;   // one arrow only
            e.Column.SortDirection = direction;
            view.CustomSort = new QsoFrequencyComparer(byBand, direction == ListSortDirection.Ascending);
            e.Handled = true;
        }

        // Orders QSOs by frequency in MHz. For the Band column the band's own representative frequency
        // is used, so the bands come out in wavelength order (160M, 80M, 40M ...) rather than A-Z.
        private class QsoFrequencyComparer : System.Collections.IComparer
        {
            private readonly bool _byBand;
            private readonly int _sign;

            public QsoFrequencyComparer(bool byBand, bool ascending)
            {
                _byBand = byBand;
                _sign = ascending ? 1 : -1;
            }

            public int Compare(object x, object y) =>
                _sign * Value(x as QSO).CompareTo(Value(y as QSO));

            private double Value(QSO q)
            {
                if (q == null) return double.MaxValue;   // blanks sort to the end
                string text = _byBand
                    ? HolyLogParser.convertBandToFreq(q.Band ?? string.Empty)
                    : HolyLogParser.NormalizeFreqToMhz(q.Freq);
                double mhz;
                return double.TryParse(text, System.Globalization.NumberStyles.Float,
                                       System.Globalization.CultureInfo.InvariantCulture, out mhz)
                    ? mhz
                    : double.MaxValue;
            }
        }

        // Placement is handled by WindowBounds (attached in the constructor); these remain only
        // because the XAML wires them up.
        private void Window_LocationChanged(object sender, EventArgs e) { }

        private void Window_SizeChanged(object sender, SizeChangedEventArgs e) { }

        // Custom caption buttons - WindowStyle=None removed the OS ones.
        private void TitleBar_Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

        private void TitleBar_MaxRestore_Click(object sender, RoutedEventArgs e)
        {
            if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        }

        private void TitleBar_Close_Click(object sender, RoutedEventArgs e) => Close();

        // Keep the maximize/restore glyph in sync with the window state.
        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (TitleBar_MaxRestoreBtn == null) return;
            bool maximized = WindowState == WindowState.Maximized;
            TitleBar_MaxRestoreBtn.Content = maximized ? "" : "";
            TitleBar_MaxRestoreBtn.ToolTip = maximized ? "Restore Down" : "Maximize";
        }
    }

    // ANY TEXT (4Z1TL, 2027-01-01): a text that is somewhere in the QSO. Each field by the name of its column, so the
    // columns where the text was found can be shown. The date and the time have their own boxes.
    internal static class AnyText
    {
        private static readonly KeyValuePair<string, Func<QSO, string>>[] Fields =
        {
            F("Callsign", q => q.DXCall), F("Name", q => q.Name), F("Country", q => q.Country), F("Frequency", q => q.Freq),
            F("Band", q => q.Band), F("RST-R", q => q.RST_RCVD), F("RST-S", q => q.RST_SENT), F("Mode", q => q.Mode),
            F("Submode", q => q.SUBMode), F("Exchange", q => q.SRX), F("Sent Exchange", q => q.STX),
            F("Comment", q => q.Comment), F("Notes", q => q.Notes), F("Soapbox", q => QSO.SoapboxText(q.SOAPBOX)),
            F("QTH", q => q.Qth), F("State", q => q.State), F("County", q => q.Cnty), F("DX Locator", q => q.DXLocator),
            F("Continent", q => q.Continent), F("CQ Zone", q => q.CQZone), F("ITU Zone", q => q.ITUZone),
            F("Activity", q => q.ActivitySummary), F("My Fauna", q => q.MyWwffRef), F("My POTA", q => q.MyPotaRef),
            F("My Callsign", q => q.MyCall), F("Operator", q => q.Operator), F("My Locator", q => q.MyLocator),
            F("QSL Via", q => q.QslVia), F("Contest", q => q.ContestId), F("Sat Name", q => q.SAT_NAME), F("Prop Mode", q => q.PROP_MODE),
        };

        private static KeyValuePair<string, Func<QSO, string>> F(string column, Func<QSO, string> value)
        {
            return new KeyValuePair<string, Func<QSO, string>>(column, value);
        }

        internal static IEnumerable<string> Columns { get { return Fields.Select(f => f.Key); } }

        // foundIn gets the column of every field that has the text.
        internal static bool Has(QSO q, string text, ICollection<string> foundIn)
        {
            bool found = false;
            foreach (var f in Fields)
            {
                string value = f.Value(q);
                if (value == null || value.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0) continue;
                found = true;
                foundIn.Add(f.Key);
            }
            return found;
        }
    }

    // One row of the Log Workshop's State list. First the 50 states of the USA, always, each with its name (4Z1TL,
    // 2027-01-01): a list made from the log had no state that was never worked. After them the states of other countries
    // that the log has, each with its country: MA is Massachusetts, and also a region of Russia.
    public class StateChoice
    {
        public string Text { get; private set; }
        private string code;
        private int country;      // 0 = a QSO of no known country; -1 = the USA, with Alaska and Hawaii

        private static int CountryOf(QSO q)
        {
            int n = SearchCountryItem.NumberOf(q);
            return n == 291 || n == 6 || n == 110 ? -1 : n;
        }

        public bool Has(QSO q)
        {
            return string.Equals((q.State ?? "").Trim(), code, StringComparison.OrdinalIgnoreCase) && CountryOf(q) == country;
        }

        public static System.Collections.Generic.List<StateChoice> ListFor(System.Collections.Generic.IEnumerable<QSO> qsos)
        {
            var list = AlertStates.All()      // the same 50 as in the Cluster Alerts window
                .Select(s => new StateChoice { code = s.Code, country = -1, Text = s.Code + " - " + s.Name })
                .OrderBy(s => s.code, StringComparer.Ordinal).ToList();
            var states = new System.Collections.Generic.HashSet<string>(list.Select(s => s.code));

            list.AddRange(qsos.Where(q => !string.IsNullOrWhiteSpace(q.State))
                .Select(q => new { Code = q.State.Trim().ToUpperInvariant(), Country = CountryOf(q), Name = (q.Country ?? "").Trim() })
                .Where(s => s.Country != -1 || !states.Contains(s.Code))
                .GroupBy(s => new { s.Code, s.Country })
                .Select(g => new { g.Key, Name = g.Key.Country == -1 ? "United States" : g.Select(s => s.Name).FirstOrDefault(n => n.Length > 0) ?? "no country" })
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Key.Code, StringComparer.OrdinalIgnoreCase)
                .Select(s => new StateChoice { code = s.Key.Code, country = s.Key.Country, Text = s.Key.Code + " (" + s.Name + ")" }));
            return list;
        }
    }

    // Represents one country entry in the dropdown: name + flag image (same PNG assets as
    // StatisticsWindow) + the ARRL entity number, shown at the right of the row.
    public class SearchCountryItem
    {
        private static readonly System.Collections.Generic.Dictionary<string, BitmapImage> _flagCache =
            new System.Collections.Generic.Dictionary<string, BitmapImage>();

        public string      Name      { get; }
        public BitmapImage FlagImage => GetFlagImage(Name);   // read when its row is drawn: the full list has 340 flags

        // The ARRL entity number for this country, 0 when no database knows the wording the log used.
        // The award world speaks in these numbers, so the list shows both and either can be typed.
        public int    Code     { get; }
        public string CodeText => IsDeletedGroup ? "" : (Code > 0 ? Code.ToString() : "");
        // The dashes that mark the group row sit in the flag's place, right next to the words
        // (his request, 2026-12-21) - in the number column they stood far off to the left.
        public string GroupMark => IsDeletedGroup ? "---" : "";

        // The "Deleted countries" row of the Log Workshop's list: not a country, a group of them.
        public const string DeletedGroupName = "Deleted countries";
        public bool IsDeletedGroup { get; private set; }

        public static SearchCountryItem DeletedGroup()
        {
            return new SearchCountryItem() { IsDeletedGroup = true };
        }

        private SearchCountryItem()
        {
            Name      = DeletedGroupName;
            Code      = 0;
        }

        // A country known only by its name (the cluster alerts, the Country box).
        public SearchCountryItem(string name) : this(name, CodeOf(name)) { }

        public SearchCountryItem(string name, int code)
        {
            Name      = name;
            Code      = code;
        }

        // The country number of a QSO: the one saved in it. The name is asked only when the QSO has none.
        public static int NumberOf(QSO q)
        {
            if (q == null) return 0;
            return q.DxccCode > 0 ? q.DxccCode : CodeOf(q.Country);
        }

        // The Log Workshop's list: every country of today, once, with its official name, and the deleted
        // countries only when one of these QSOs has it. The names written in the log are not used: one
        // country could have several rows, and a country not worked yet had none (4Z1TL, 2027-01-01).
        public static System.Collections.Generic.List<SearchCountryItem> FullListFor(System.Collections.Generic.IEnumerable<QSO> qsos)
        {
            System.Collections.Generic.List<CountryLookup.EntityRecord> all;
            try { all = CountryLookup.Shared.AllEntities().ToList(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); all = new System.Collections.Generic.List<CountryLookup.EntityRecord>(); }
            return FullListFor(qsos, all);
        }

        internal static System.Collections.Generic.List<SearchCountryItem> FullListFor(System.Collections.Generic.IEnumerable<QSO> qsos,
            System.Collections.Generic.IEnumerable<CountryLookup.EntityRecord> entities)
        {
            var inLog = new System.Collections.Generic.HashSet<int>(qsos.Select(NumberOf));
            var list = entities
                .Where(e => e.Code > 0 && !string.IsNullOrWhiteSpace(e.Name))
                .Where(e => inLog.Contains(e.Code) || !(e.Deleted || DXCCManager.DeletedEntities.IsDeleted(e.Code)))
                .GroupBy(e => e.Code)
                .Select(g => new SearchCountryItem(g.First().Name.Trim(), g.Key))
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Code)
                .ToList();
            return list.Count > 0 ? list : ListFor(qsos);   // no country file on this computer: what the log has
        }

        // What typing a name offers: the countries that begin with it. When none does, those with a word that
        // begins with it: the official names are "Fed. Rep. of Germany" and "Republic of Korea", and
        // everybody types Germany and Korea.
        public static System.Collections.Generic.List<SearchCountryItem> Offer(System.Collections.Generic.List<SearchCountryItem> list, string name)
        {
            var begin = list.Where(c => c.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)).ToList();
            return begin.Count > 0 ? begin
                 : list.Where(c => c.Name.IndexOf(" " + name, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        // The numbers of the countries with exactly this name. Two can share one: Germany of today and the old one.
        public static System.Collections.Generic.HashSet<int> CodesNamed(System.Collections.Generic.IEnumerable<SearchCountryItem> list, string name)
        {
            return new System.Collections.Generic.HashSet<int>(list
                .Where(c => c.Code > 0 && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Code));
        }

        // The countries of these QSOs, A-Z. One name with two numbers is two rows, so either can be picked.
        public static System.Collections.Generic.List<SearchCountryItem> ListFor(System.Collections.Generic.IEnumerable<QSO> qsos)
        {
            return qsos
                .Where(q => !string.IsNullOrWhiteSpace(q.Country))
                .GroupBy(q => new { Name = q.Country.Trim().ToUpperInvariant(), Code = NumberOf(q) })
                .Select(g => new SearchCountryItem(g.First().Country.Trim(), g.Key.Code))
                .OrderBy(c => c.Name).ThenBy(c => c.Code)
                .ToList();
        }

        // A country whose wording nothing recognises still belongs in the list - it is in the log -
        // it simply shows no number, rather than being hidden or shown as 0.
        private static int CodeOf(string name)
        {
            try { return CountryLookup.Shared.EntityCodeForCountry(name); }
            catch { return 0; }
        }

        // What the editable box shows once a country is picked: the NUMBER FIRST, then the name.
        //
        // The box is one fixed width and several DXCC names are longer than it - "Bonaire, Curacao
        // (Neth Antilles)" among them - so whatever sits at the end is the part that disappears.
        // Putting the number first means the name is what clips, exactly as it already did, and the
        // number stays readable for every country. The search reads the number back out of this.
        public override string ToString() => Code > 0 ? Code + "  " + Name : Name;

        private static BitmapImage GetFlagImage(string countryName)
        {
            if (!MainWindow.DxccNameToIso.TryGetValue(countryName, out string iso)) return null;
            if (_flagCache.TryGetValue(iso, out BitmapImage cached)) return cached;
            try
            {
                var bm = new BitmapImage(new Uri($"pack://application:,,,/Images/flags/{iso}.png"));
                _flagCache[iso] = bm;
                return bm;
            }
            catch { return null; }
        }
    }
}
