using System.Collections.Generic;
using System.Configuration;
using System.Linq;
using System.Text.RegularExpressions;

namespace HolyLogger.Tests
{
    // THE PROFILE A FRIEND GETS (2026-12-22): nothing that says who sent it or opens an account.
    public static class ProfileForFriendTests
    {
        static Dictionary<string, string> Everything()
        {
            var p = new Dictionary<string, string>();
            foreach (SettingsProperty s in Properties.Settings.Default.Properties) p[s.Name] = "PRIVATE-" + s.Name;
            return p;
        }

        [Test] public static void No_login_name_or_place_gets_out()
        {
            var got = ProfileManager.FriendCopy(Everything());
            foreach (string k in new[] { "my_callsign", "my_locator", "my_square", "Operator", "CabrilloHeaderStore", "qrz_username", "qrz_password",
                "qrz_api_key", "QrzMoreKeys", "EqslUsername", "EqslPassword", "ClublogEmail", "ClublogPassword", "LotwTqslPassword", "LotwWebUser",
                "LotwWebPassword", "LotwStationLocation", "LotwCallsignLocations", "AiApiKey", "AiApiKeyOpenRouter", "SupportSenderName", "SupportSenderEmail",
                "CwKeyPort", "RttyKeyPort", "RotatorPort", "ContestSettingsStore", "UdpBroadcastJson" })
            {
                Check.True(Properties.Settings.Default.Properties[k] != null, k + " is still the setting's name");
                Check.False(got.ContainsKey(k), k + " must stay here");
            }
        }

        // A login added later under a new name must not slip through because nobody listed it.
        [Test] public static void Nothing_that_sounds_private_is_in_it()
        {
            var bad = ProfileManager.FriendCopy(Everything()).Keys
                .Where(k => Regex.IsMatch(k, "pass(word|wd)|user_?name|e_?mail|api_?key|token|secret|personal|callsign_?locations|webuser|(Folder|Path|Device|Port)$", RegexOptions.IgnoreCase))
                .Where(k => k != "UDPPort" && k != "HolyClusterUDPPort" && k != "N1MMUDPPort").ToList();   // plain numbers
            Check.Equal("", string.Join(", ", bad));
        }

        [Test] public static void The_look_and_the_macros_go()
        {
            var got = ProfileManager.FriendCopy(Everything());
            foreach (string k in new[] { "CwMacroFoldersJson", "CwKeyerButtonsJson", "CwMsgText1", "ColorSchemeId", "CustomSchemeColors", "ClusterBandColors", "SignBoardWindowIsOpen" })
                Check.True(got.ContainsKey(k), k + " goes");
        }

        [Test] public static void Unknown_entries_the_extras_and_the_programs_stay()
        {
            var got = ProfileManager.FriendCopy(new Dictionary<string, string>
            {
                ["SomeNewSetting"] = "x", [ProfileManager.MoveKitKey] = "accounts", [ProfileManager.SyncKitKey] = "accounts",
                [ProfileManager.SyncNumberKey] = "4", [ProfileParts.ProgramsKey] = "[]", [ProfileParts.StandardTextsKey] = "{}",
                [ProfileParts.AudioKey] = "{\"UsePc\":true,\"PttPort\":\"COM5\",\"RadioDevice\":\"USB\",\"MessageFiles\":[\"C:\\\\me\\\\cq.wav\"],\"PcButtonNames\":[\"CQ\"]}",
            });
            Check.Equal(2, got.Count);
            string a = got[ProfileParts.AudioKey];
            Check.True(a.Contains("PcButtonNames") && !a.Contains("COM5") && !a.Contains("USB") && !a.Contains("cq.wav"), a);
        }
    }
}
