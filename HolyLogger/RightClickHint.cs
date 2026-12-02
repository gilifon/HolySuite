using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace HolyLogger
{
    /// <summary>
    /// The menu pointer: the pointer an item already had, with a small menu sign beside it, shown over
    /// everything in HolyLogger that answers a right-click, so he can see there is something there without
    /// a tooltip (his request, 2026-12-02; tried on the Radio Control Panel first). Windows has no such
    /// pointer of its own; three are drawn in Images: the arrow, the hand (a click does something) and the
    /// up-down scroll pointer (the wheel tunes) - each with the menu sign, so the old meaning stays.
    ///
    /// Text boxes keep their text pointer (the I-beam): it is what shows the text can be selected.
    /// </summary>
    public static class RightClickHint
    {
        private static Cursor _arrow, _hand, _scroll;

        public static Cursor Pointer { get { return _arrow ?? (_arrow = Load("menu-pointer.cur", Cursors.Arrow)); } }
        public static Cursor HandPointer { get { return _hand ?? (_hand = Load("menu-pointer-hand.cur", Cursors.Hand)); } }
        public static Cursor ScrollPointer { get { return _scroll ?? (_scroll = Load("menu-pointer-scroll.cur", Cursors.ScrollNS)); } }

        private static Cursor Load(string file, Cursor fallback)
        {
            try
            {
                var info = Application.GetResourceStream(new Uri("pack://application:,,,/Images/" + file));
                return info != null ? new Cursor(info.Stream) : fallback;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return fallback; }
        }

        private static bool IsHint(Cursor c)
        {
            return c != null && (ReferenceEquals(c, _arrow) || ReferenceEquals(c, _hand) || ReferenceEquals(c, _scroll));
        }

        /// <summary>The pointer an item had, with the menu sign added: arrow, hand and scroll each have one.</summary>
        public static Cursor With(Cursor c)
        {
            if (c == null || ReferenceEquals(c, Cursors.Arrow)) return Pointer;
            if (ReferenceEquals(c, Cursors.Hand)) return HandPointer;
            if (ReferenceEquals(c, Cursors.ScrollNS)) return ScrollPointer;
            return c;   // already a menu pointer, or one with a meaning of its own (the text I-beam)
        }

        /// <summary>
        /// Gives each of these the menu pointer, keeping what its pointer meant. Done when it is loaded:
        /// only then has its style (a button's hand, say) been put on it.
        /// </summary>
        public static void Mark(params FrameworkElement[] elements)
        {
            foreach (var element in elements)
            {
                if (element == null) continue;
                if (element.IsLoaded) Apply(element);
                element.Loaded += (s, e) => Apply((FrameworkElement)s);
            }
        }

        private static void Apply(FrameworkElement element)
        {
            var current = element.Cursor;
            if (IsHint(current)) return;
            element.Cursor = With(current);
        }

        /// <summary>The same as Mark, from XAML: local:RightClickHint.Marked="True".</summary>
        public static readonly DependencyProperty MarkedProperty = DependencyProperty.RegisterAttached(
            "Marked", typeof(bool), typeof(RightClickHint), new PropertyMetadata(false, (d, e) =>
            {
                var element = d as FrameworkElement;
                if (element != null && (bool)e.NewValue) Mark(element);
            }));
        public static bool GetMarked(DependencyObject d) { return (bool)d.GetValue(MarkedProperty); }
        public static void SetMarked(DependencyObject d, bool value) { d.SetValue(MarkedProperty, value); }

        /// <summary>
        /// A table whose menu works only on its rows (none on the header or the empty area below):
        /// the menu pointer goes on each row, so the header keeps the plain arrow.
        /// </summary>
        public static void MarkRows(params DataGrid[] grids)
        {
            foreach (var grid in grids)
                if (grid != null) grid.LoadingRow += (s, e) => e.Row.Cursor = With(null);
        }

        /// <summary>The same as MarkRows, for a table in XAML: local:RightClickHint.Rows="True".</summary>
        public static readonly DependencyProperty RowsProperty = DependencyProperty.RegisterAttached(
            "Rows", typeof(bool), typeof(RightClickHint), new PropertyMetadata(false, (d, e) =>
            {
                var grid = d as DataGrid;
                if (grid != null && (bool)e.NewValue) MarkRows(grid);
            }));
        public static bool GetRows(DependencyObject d) { return (bool)d.GetValue(RowsProperty); }
        public static void SetRows(DependencyObject d, bool value) { d.SetValue(RowsProperty, value); }
    }
}
