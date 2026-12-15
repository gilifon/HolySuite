using System;

namespace HolyLogger.Tests
{
    // WHAT THE UPDATE WINDOW SAYS while the new version downloads (2026-12-14).
    public static class UpdateDownloadTests
    {
        const long MB = 1024 * 1024;

        [Test] public static void The_line_says_how_far_and_how_long()
        {
            Check.Equal("Connecting…", UpdateDownloadWindow.StatusText(0, 0, 1, 1), "before any data");
            Check.Equal("20 of 80 MB (25%)", UpdateDownloadWindow.StatusText(20 * MB, 80 * MB, 3, 0), "too early to guess");
            Check.Equal("20 of 80 MB (25%) - about 3 minutes left", UpdateDownloadWindow.StatusText(20 * MB, 80 * MB, 60, 0), "time left");
            Check.Equal("60 of 80 MB (75%) - less than a minute left", UpdateDownloadWindow.StatusText(60 * MB, 80 * MB, 60, 0), "nearly there");
            Check.Equal("80 of 80 MB (100%)", UpdateDownloadWindow.StatusText(80 * MB, 80 * MB, 60, 0), "all of it");
            Check.Equal("20 MB downloaded", UpdateDownloadWindow.StatusText(20 * MB, -1, 60, 0), "size not told");
        }

        [Test] public static void A_quiet_line_is_said()
        {
            Check.Equal("Connecting… - waiting for the internet", UpdateDownloadWindow.StatusText(0, 0, 12, 12), "never answered");
            Check.Equal("20 of 80 MB (25%) - waiting for the internet", UpdateDownloadWindow.StatusText(20 * MB, 80 * MB, 60, 15), "stopped half way");
        }
    }
}
