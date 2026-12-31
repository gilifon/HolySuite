using System.Linq;
using HolyParser;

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

        [Test] public static void Only_the_current_mode_is_shown_when_asked()
        {
            var line = MatrixControl.NewSections();
            MatrixControl.ShowOnly(line, new[] { Mode.CW });
            Check.Equal("CW", string.Join(" ", line.Where(s => s.Visibility == System.Windows.Visibility.Visible).Select(s => s.Name)), "CW only");
            MatrixControl.ShowOnly(line, MainWindow.ChosenModes(true, true, false));
            Check.Equal("SSB CW", string.Join(" ", line.Where(s => s.Visibility == System.Windows.Visibility.Visible).Select(s => s.Name)), "two modes");
            Check.Equal(3, MainWindow.ChosenModes(false, false, false).Count, "none ticked shows all");
            MatrixControl.ShowOnly(line, MainWindow.ChosenModes(true, true, true));
            Check.Equal(3, line.Count(s => s.Visibility == System.Windows.Visibility.Visible), "all modes");
        }

        [Test] public static void A_ticked_service_turns_the_band_yellow()
        {
            Check.False(MainWindow.IsConfirmed(new QSO(), true, true, true, true), "worked, not confirmed");
            Check.False(MainWindow.IsConfirmed(new QSO { PaperQslRcvd = 1 }, true, true, true, true), "a paper card is not one of the four");
            var by = new[] { new QSO { LotwQslRcvd = 1 }, new QSO { EqslQslRcvd = 1 }, new QSO { QrzQslRcvd = 1 }, new QSO { ClublogQslRcvd = 1 } };
            for (int i = 0; i < 4; i++)
            {
                Check.True(MainWindow.IsConfirmed(by[i], i == 0, i == 1, i == 2, i == 3), "only this one ticked, " + i);
                Check.False(MainWindow.IsConfirmed(by[i], i != 0, i != 1, i != 2, i != 3), "all but this one ticked, " + i);
            }

            var line = MatrixControl.NewSections();
            MatrixControl.Tick(line, Mode.CW, "40M", true);
            MatrixControl.Tick(line, Mode.CW, "40M", false);
            MatrixControl.Tick(line, Mode.CW, "20M", false);
            Check.Equal("40", string.Join(" ", line[1].Cells.Where(x => x.Confirmed).Select(x => x.Label)), "yellow");
            Check.Equal("20 40", string.Join(" ", line[1].Cells.Where(x => x.Worked).Select(x => x.Label)), "green");
        }

        [Test] public static void A_paper_card_has_its_own_mark()
        {
            Check.False(MainWindow.HasPaperCard(new QSO { PaperQslRcvd = 1 }), "not shown until it is ticked");
            var line = MatrixControl.NewSections();
            MatrixControl.Tick(line, Mode.CW, "40M", false, true);
            MatrixControl.Tick(line, Mode.CW, "40M", true, false);
            MatrixControl.Tick(line, Mode.CW, "20M", false, true);
            Check.Equal("20 40", string.Join(" ", line[1].Cells.Where(x => x.Paper).Select(x => x.Label)), "paper");
            Check.Equal("40", string.Join(" ", line[1].Cells.Where(x => x.Confirmed).Select(x => x.Label)), "yellow too");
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
