namespace HolyLogger.Tests
{
    // A FREE QRZ MEMBER. QRZ lets a logging program send QSOs only for paying members, and answers
    // RESULT=AUTH to the others (a key it does not know is RESULT=FAIL). HolyLogger must tell the two
    // apart: the first gets the file for the QRZ website (MainWindow.QrzFile.cs), the second "wrong key".
    public static class QrzNoSubscriptionTests
    {
        static QrzLogbookResult R(bool ok, string result, string reason = null, bool network = false)
            => new QrzLogbookResult { Ok = ok, Result = result, Reason = reason, NetworkError = network };

        [Test] public static void AUTH_means_no_subscription()
        {
            Check.True(R(false, "AUTH").NoSubscription, "RESULT=AUTH");
            Check.True(R(false, "FAIL", "subscription required").NoSubscription, "a reason that names it");
        }

        [Test] public static void A_wrong_key_or_a_good_answer_is_not_no_subscription()
        {
            Check.False(R(false, "FAIL", "invalid api key").NoSubscription, "a wrong key");
            Check.False(R(true, "OK").NoSubscription, "OK");
            Check.False(R(false, null, null, network: true).NoSubscription, "no network");
            Check.False(R(false, "FAIL", "duplicate").NoSubscription, "a duplicate");
        }
    }
}
