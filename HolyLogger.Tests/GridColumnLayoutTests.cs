using System.Windows.Controls;

namespace HolyLogger.Tests
{
    // A saved column layout must not put a width back on a column he cannot resize: the six
    // confirmation columns size to their own header. A width saved under an older header clipped
    // "Club" and "Grant" (2026-12-06).
    public static class GridColumnLayoutTests
    {
        [Test] public static void A_fixed_column_keeps_its_own_width()
        {
            var grid = new DataGrid();
            var club = new DataGridTextColumn { Header = "Club", CanUserResize = false, Width = DataGridLength.Auto };
            var name = new DataGridTextColumn { Header = "Name", Width = DataGridLength.Auto };
            grid.Columns.Add(name);
            grid.Columns.Add(club);

            GridColumnLayout.Apply(grid, "Name=120|Club=26".Replace('|', GridColumnLayoutSeparator()));

            Check.True(club.Width.IsAuto, "Club keeps Auto, not the saved 26");
            Check.Equal(120.0, name.Width.Value, "a column he can resize gets his width back");
        }

        private static char GridColumnLayoutSeparator()
        {
            var f = typeof(GridColumnLayout).GetField("Separator",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            return (char)f.GetValue(null);
        }
    }
}
