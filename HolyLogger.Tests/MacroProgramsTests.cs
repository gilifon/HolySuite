using System;
using System.Collections.Generic;
using System.IO;

namespace HolyLogger.Tests
{
    // {RUN:name} - THE MACRO THAT STARTS A PROGRAM: finding its marks, filling its arguments, and the
    // checks that stop it before anything goes out. Works on a list file of its own, never his.
    public static class MacroProgramsTests
    {
        [Test] public static void RUN_marks_are_found_in_order_and_taken_out_of_the_text()
        {
            var names = MacroPrograms.NamesIn("TU {RUN:LOGGER} 73 {run:map} {RUN:}");
            Check.Equal(2, names.Count, "two names; the empty one is left out");
            Check.Equal("LOGGER", names[0]);
            Check.Equal("map", names[1]);
            Check.Equal(0, MacroPrograms.NamesIn(null).Count, "nothing");

            Check.Equal("TU  73", MacroPrograms.WithoutRunMarks("TU {RUN:LOGGER} 73"));
            Check.Equal("TU [starts LOGGER] 73", MacroPrograms.RunMarksSaid("TU {RUN:LOGGER} 73"));
            Check.Equal("", MacroPrograms.WithoutRunMarks("{RUN:NAME}"), "a program called NAME goes too");
        }

        [Test] public static void Arguments_get_the_long_shortcuts_only()
        {
            var values = new Dictionary<string, string>
            {
                { "{CALL}", "4X/OK1DL" }, { "{GRID}", "KM72" }, { "{GRIDSQUARE}", "JN79" },
                { "{SENTRST}", "599" }, { "{SENTRSTCUT}", "5NN" }, { "{NAME}", "Jan Novak" },
                { "{EXCHANGE#}", "001" }
            };
            Func<string, string> value = s => values.ContainsKey(s) ? values[s] : "";

            Check.Equal("-c 4X/OK1DL -g KM72 -d JN79", MacroPrograms.FillArguments("-c {CALL} -g {GRID} -d {GRIDSQUARE}", value),
                        "{GRID} and {GRIDSQUARE} are two different shortcuts");
            Check.Equal("599 5NN", MacroPrograms.FillArguments("{SENTRST} {SENTRSTCUT}", value));
            Check.Equal("/call=4X/OK1DL", MacroPrograms.FillArguments("/call={call}", value), "small letters work");
            Check.Equal("\"Jan Novak\"", MacroPrograms.FillArguments("\"{NAME}\"", value));
            Check.Equal("-n 001 #", MacroPrograms.FillArguments("-n {exchange#} #", value), "the serial number, by its long name only");
            Check.Equal("* ! # $ {OTHER}", MacroPrograms.FillArguments("* ! # $ {OTHER}", value), "short signs and unknown marks stay");
            Check.Equal("", MacroPrograms.FillArguments(null, value));

            var used = MacroPrograms.ShortcutsIn("{CALL} {call} {GRID} {OTHER}");
            Check.Equal(2, used.Count, "each shortcut once, unknown ones not counted");
            Check.Equal("{CALL}", used[0]);
        }

        [Test] public static void Problems_are_found_before_anything_starts()
        {
            string file = Path.Combine(Path.GetTempPath(), "holy_macro_programs_test_" + Guid.NewGuid().ToString("N") + ".json");
            string exe = typeof(MacroPrograms).Assembly.Location;   // a file that is surely there
            MacroPrograms.FileOverride = file;
            try
            {
                MacroPrograms.Save(new List<MacroProgram>
                {
                    new MacroProgram { Name = "GOOD", Path = exe, Arguments = "{CALL}" },
                    new MacroProgram { Name = "GONE", Path = @"C:\no\such\folder\prog.exe", Arguments = "" }
                });

                Func<string, string> noCall = s => s == "{CALL}" ? "there is no callsign in the entry form" : null;
                Func<string, string> allFine = s => null;

                Check.Equal(null, MacroPrograms.ProblemWith("CQ TEST", allFine), "no RUN mark");
                Check.Equal(null, MacroPrograms.ProblemWith("TU {RUN:good}", allFine), "name in small letters is found");
                Check.Equal("there is no callsign in the entry form", MacroPrograms.ProblemWith("TU {RUN:GOOD}", noCall));
                Check.Equal("there is no program called \"NONE\"", MacroPrograms.ProblemWith("{RUN:NONE}", allFine));
                Check.True(MacroPrograms.ProblemWith("{RUN:GONE}", allFine).StartsWith("the program \"GONE\" is not found"), "missing file");

                var back = MacroPrograms.Load();
                Check.Equal(2, back.Count, "saved and read back");
                Check.Equal("{CALL}", MacroPrograms.Find(back, "good").Arguments);
            }
            finally
            {
                MacroPrograms.FileOverride = null;
                try { File.Delete(file); } catch { }
            }
        }
    }
}
