using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace HolyLogger
{
    /// <summary>
    /// THE SIGN THAT A HEADING SORTS (his request, 2026-12-16). Our own sort triangle sits beside the
    /// heading's word, in a space of its own that is always kept: a black up-down arrow while the column
    /// is not sorted (so it can be seen that it sorts), a black triangle up or down once it is. The
    /// heading also gets the hand pointer. Used by the Alerts list and Who Spotted Me.
    /// BLACK, NOT GREY (his ruling, 2026-12-16): grey on the tan heading could hardly be seen.
    /// </summary>
    public static class SortHint
    {
        /// <summary>null: not sorted (black up-down arrow); true: up; false: down.</summary>
        public static void SetMark(TextBlock mark, bool? up)
        {
            if (mark == null) return;
            if (up == null)
            {
                mark.Text = "⇅";
                mark.Foreground = Brushes.Black;
            }
            else
            {
                mark.Text = up.Value ? "▲" : "▼";
                mark.ClearValue(TextBlock.ForegroundProperty);
            }
        }

        /// <summary>The heading's own style with the hand pointer added.</summary>
        public static Style HandHeader(FrameworkElement owner, Style current)
        {
            var basis = current ?? owner?.TryFindResource(typeof(DataGridColumnHeader)) as Style;
            var style = basis != null ? new Style(typeof(DataGridColumnHeader), basis) : new Style(typeof(DataGridColumnHeader));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
            return style;
        }
    }
}
