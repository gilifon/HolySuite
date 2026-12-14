using System.Collections.Generic;
using System.IO;

namespace HolyLogger.Tests
{
    // The parts of a profile that are files of their own (2026-12-14). Plain texts and a folder of the
    // test's own - never his files.
    public static class ProfilePartsTests
    {
        private static AudioMessages.Config Config() => new AudioMessages.Config
        {
            UsePc = true, RadioDevice = "USB Audio CODEC", PttVia = "PORT", PttPort = "COM5",
            MessageFiles = new List<string> { @"C:\a\cq.wav", "", "", "" },
            LastFolder = @"C:\a", QsoFolder = @"C:\q",
            PendingRadioRestore = new AudioMessages.RadioInputRestore { Radio = "IC-7610" }
        };

        [Test] public static void The_Msg_setup_goes_through_a_profile_without_what_the_program_notes_for_itself()
        {
            string text = ProfileParts.AudioText(Config(), new List<string> { "CQ", "", "", "" });
            Check.Equal(false, text.Contains("IC-7610"));
            Check.Equal(false, text.Contains("QsoFolder"));

            var here = new AudioMessages.Config
            {
                LastFolder = @"D:\mine", MessageFiles = new List<string> { "x", "y", "z", "w" },
                PendingRadioRestore = new AudioMessages.RadioInputRestore { Radio = "FT-891" }
            };
            ProfileParts.PutAudio(here, text);
            Check.Equal("COM5", here.PttPort);
            Check.Equal(true, here.UsePc);
            Check.Equal(4, here.MessageFiles.Count, "replaced, not added to");
            Check.Equal(@"C:\a\cq.wav", here.MessageFiles[0]);
            Check.Equal("CQ", here.PcButtonNames[0]);
            Check.Equal(@"D:\mine", here.LastFolder);
            Check.Equal("FT-891", here.PendingRadioRestore.Radio, "a radio waiting to be put back still is");
            Check.Equal(text, ProfileParts.AudioText(here, here.PcButtonNames), "and it does not look changed afterwards");
        }

        [Test] public static void Contest_radio_commands_change_and_the_radio_last_shown_does_not()
        {
            string a = "{\"contest_id\":\"CQWW\",\"last_radio\":\"IC-7610\",\"radios\":[{\"name\":\"IC-7610\"}]}";
            string b = "{\"contest_id\":\"CQWW\",\"last_radio\":\"FT-891\",\"radios\":[{\"name\":\"IC-7610\"}]}";
            Check.Equal(ProfileParts.RadiosOf(a), ProfileParts.RadiosOf(b));
            Check.Equal("", ProfileParts.RadiosOf(null));

            string put = ProfileParts.WithRadios(b, "[{\"name\":\"K3\"}]");
            Check.Equal("[{\"name\":\"K3\"}]", ProfileParts.RadiosOf(put));
            Check.Equal(true, put.Contains("FT-891"));
            Check.Equal("", ProfileParts.RadiosOf(ProfileParts.WithRadios(a, "")));
            Check.Equal("[{\"name\":\"K3\"}]", ProfileParts.RadiosOf(ProfileParts.WithRadios(null, "[{\"name\":\"K3\"}]")));
        }

        [Test] public static void Recordings_travel_and_never_replace_another_file()
        {
            string root = Path.Combine(Path.GetTempPath(), "HolyLoggerProfileParts" + System.Guid.NewGuid().ToString("N"));
            string from = Path.Combine(root, "from"), to = Path.Combine(root, "to");
            Directory.CreateDirectory(from); Directory.CreateDirectory(to);
            string cq = Path.Combine(from, "cq.wav");
            File.WriteAllBytes(cq, new byte[] { 1, 2, 3 });
            File.WriteAllBytes(Path.Combine(to, "cq.wav"), new byte[] { 9 });   // another recording, same name

            var cfg = Config(); cfg.MessageFiles = new List<string> { "", cq, Path.Combine(from, "gone.wav"), "" };
            var all = ProfileParts.ReadRecordings(ProfileParts.AudioText(cfg, new List<string>()));
            Check.Equal(1, all.Count);
            all.Add(new MsgRecording { Key = 3, File = @"..\..\bad.exe", Data = "AAAA" });   // not a recording: refused

            var told = new Dictionary<int, string>();
            ProfileParts.PutRecordings(all, to, (k, p) => told[k] = p);
            ProfileParts.PutRecordings(all, to, (k, p) => told[k] = p);   // again: nothing new is made
            Check.Equal(1, told.Count);
            Check.Equal("cq (2).wav", Path.GetFileName(told[2]));
            Check.Equal(3, File.ReadAllBytes(told[2]).Length);
            Check.Equal(1, File.ReadAllBytes(Path.Combine(to, "cq.wav")).Length);
            Check.Equal(2, Directory.GetFiles(to).Length);
        }

        [Test] public static void A_profile_that_has_the_parts_is_not_given_them_again()
        {
            var values = new Dictionary<string, string>
            {
                { ProfileParts.AudioKey, "a" }, { ProfileParts.ProgramsKey, "b" },
                { ProfileParts.StandardTextsKey, "" }, { ProfileParts.ContestRadioKey, "" }
            };
            Check.Equal(false, ProfileParts.AddMissing(values));
            Check.Equal("a", values[ProfileParts.AudioKey]);
        }
    }
}
