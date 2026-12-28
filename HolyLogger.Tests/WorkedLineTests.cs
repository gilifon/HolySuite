using System.Linq;

namespace HolyLogger.Tests
{
    // THE WORKED-BEFORE LINE OF THE MAIN WINDOW: every band in every mode (his choice, 2026-12-28).
    public static class WorkedLineTests
    {
        [Test] public static void A_mode_has_the_same_colour_in_the_cluster_and_in_the_log()
        {
            Check.True(ReferenceEquals(System.Windows.Media.Brushes.Red, MainWindow.ModeBrushOf("cw")), "CW is red");
            var purple = MainWindow.ModeBrushOf("FT8");
            Check.True(ReferenceEquals(purple, MainWindow.ModeBrushOf("RTTY")), "every digital mode has one colour");
            foreach (string other in new[] { "CW", "SSB", "AM", "FM", "", null })
                Check.False(ReferenceEquals(purple, MainWindow.ModeBrushOf(other)), "not purple: " + other);
        }

        [Test] public static void The_line_has_every_band_and_ticks_only_the_worked_one()
        {
            var line = MatrixControl.NewSections();
            Check.Equal("SSB CW DIGI", string.Join(" ", line.Select(s => s.Name)), "the modes");
            Check.Equal("SAT 70cm 2 4 6 10 12 15 17 20 30 40 60 80 160",
                string.Join(" ", line[0].Cells.Select(c => c.Label)), "the bands");

            MatrixControl.Tick(line, Mode.CW, "60M");
            MatrixControl.Tick(line, Mode.SSB, "70cm");
            MatrixControl.Tick(line, Mode.DIGI, "23CM");
            Check.Equal("SSB 70cm, CW 60", string.Join(", ", line.SelectMany(s =>
                s.Cells.Where(c => c.Worked).Select(c => s.Name + " " + c.Label))), "the ticks");
        }

        [Test] public static void A_satellite_QSO_ticks_the_dish()
        {
            Check.Equal("SAT", MatrixControl.PlaceOf("70CM", "SAT", "RS-44"), "satellite on 70 cm");
            Check.Equal("SAT", MatrixControl.PlaceOf("13CM", "", ""), "QO-100 with nothing else written");
            Check.Equal("13CM", MatrixControl.PlaceOf("13CM", "TR", ""), "13 cm on the ground");
            Check.Equal("40M", MatrixControl.PlaceOf("40M", null, null), "an ordinary QSO");
        }
    }
}
