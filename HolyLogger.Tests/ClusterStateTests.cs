namespace HolyLogger.Tests
{
    // THE USA STATE AFTER A SPOTTED CALLSIGN (his request, 2026-12-14). Only the answers that need no QRZ.
    public static class ClusterStateTests
    {
        [Test] public static void The_state_is_shown_only_when_it_is_sure()
        {
            Check.Equal("AK", CertificateWatch.StateToShow("KL7AA", ArrlCertificates.AlaskaEntity), "Alaska");
            Check.Equal("HI", CertificateWatch.StateToShow("KH6AA", ArrlCertificates.HawaiiEntity), "Hawaii");
            Check.Equal("", CertificateWatch.StateToShow("K5AAA/4", ArrlCertificates.UsaEntity), "a stroke call may be away from home");
            Check.Equal("", CertificateWatch.StateToShow("VE3AAA", 1), "not the USA");
            Check.Equal("", CertificateWatch.StateToShow("", ArrlCertificates.UsaEntity), "no callsign");
        }
    }
}
