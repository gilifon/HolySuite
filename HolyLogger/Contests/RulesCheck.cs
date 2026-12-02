using System;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace HolyLogger.Contests
{
    // RULES CHECK (his request, 2026-12-02): when a contest is picked, HolyLogger can download that
    // contest's official rules page, tell the operator plainly when it cannot, and warn when the page is
    // not the same as when the contest list was last checked by hand.
    //
    // "The same" is a FINGERPRINT: a short SHA-256 of the page's TEXT (tags, scripts and spacing
    // dropped, so a new ad or menu layout does not count) - or of the raw bytes for a PDF. The list's
    // fingerprints are made with THIS SAME CODE by tools/contest_rules_fingerprint, so the program and
    // the tool can never disagree about how a page is read. A page that changes on every visit (a clock,
    // a visitor counter) gets no fingerprint there, and then no warning is given for it.
    //
    // No WPF and no other HolyLogger class in here: the tool compiles this one file on its own.
    public enum RulesFetchStatus { Ok, NotFound, NoInternet, SiteNotFound, NoAnswer, BadCertificate, NoSafeLink, SiteError }

    public class RulesFetchResult
    {
        public RulesFetchStatus Status { get; set; }
        public string Fingerprint { get; set; }
        public int HttpCode { get; set; }

        // Characters of readable text on a web page; -1 for a PDF or other file. A page with only a
        // few hundred is a shell that builds itself in a browser - its rules cannot be read here.
        public int TextChars { get; set; } = -1;

        public bool Ok => Status == RulesFetchStatus.Ok;

        // Short plain words for the operator.
        public string Reason
        {
            get
            {
                switch (Status)
                {
                    case RulesFetchStatus.NotFound:       return "the rules page is not there any more (the site answered " + HttpCode + ").";
                    case RulesFetchStatus.NoInternet:     return "this computer is not connected to the internet.";
                    case RulesFetchStatus.SiteNotFound:   return "the site could not be found.";
                    case RulesFetchStatus.NoAnswer:       return "the site did not answer in time.";
                    case RulesFetchStatus.BadCertificate: return "the site's security certificate is not valid.";
                    case RulesFetchStatus.NoSafeLink:     return "a safe connection to the site could not be made.";
                    case RulesFetchStatus.SiteError:      return HttpCode > 0
                                                              ? "the site answered with an error (" + HttpCode + ")."
                                                              : "the site could not be reached.";
                    default: return string.Empty;
                }
            }
        }
    }

    public static class RulesCheck
    {
        // One client for the life of the program: a new HttpClient per call leaks sockets.
        private static readonly HttpClient Http = BuildClient();

        private static HttpClient BuildClient()
        {
            // .NET Framework does not turn TLS 1.2 on by itself on every machine.
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }
            catch (Exception) { /* left as the machine has it */ }

            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
            // Some sponsor sites refuse a request that names no browser.
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) HolyLogger");
            return c;
        }

        // True when the contest has a real web address to check (Sukkot has none).
        public static bool HasRulesPage(string url) =>
            !string.IsNullOrWhiteSpace(url)
            && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

        public static async Task<RulesFetchResult> FetchAsync(string url)
        {
            var result = new RulesFetchResult();
            try
            {
                using (var resp = await Http.GetAsync(url).ConfigureAwait(false))
                {
                    result.HttpCode = (int)resp.StatusCode;
                    if (resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.Gone)
                    {
                        result.Status = RulesFetchStatus.NotFound;
                        return result;
                    }
                    if (!resp.IsSuccessStatusCode)
                    {
                        result.Status = RulesFetchStatus.SiteError;
                        return result;
                    }
                    byte[] body = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    string media = resp.Content.Headers.ContentType?.MediaType;
                    int chars;
                    result.Fingerprint = Fingerprint(body, media, out chars);
                    result.TextChars = chars;
                    result.Status = RulesFetchStatus.Ok;
                    return result;
                }
            }
            catch (TaskCanceledException)
            {
                result.Status = RulesFetchStatus.NoAnswer;
            }
            catch (HttpRequestException ex)
            {
                var web = ex.InnerException as WebException;
                WebExceptionStatus ws = web != null ? web.Status : WebExceptionStatus.UnknownError;
                if (!IsOnline())
                    result.Status = RulesFetchStatus.NoInternet;
                else if (ws == WebExceptionStatus.NameResolutionFailure)
                    result.Status = RulesFetchStatus.SiteNotFound;
                else if (ws == WebExceptionStatus.TrustFailure)
                    result.Status = RulesFetchStatus.BadCertificate;
                else if (ws == WebExceptionStatus.SecureChannelFailure)
                    result.Status = RulesFetchStatus.NoSafeLink;   // e.g. a site that speaks only TLS 1.3
                else if (ws == WebExceptionStatus.Timeout)
                    result.Status = RulesFetchStatus.NoAnswer;
                else
                    result.Status = RulesFetchStatus.SiteError;
            }
            catch (Exception)
            {
                result.Status = IsOnline() ? RulesFetchStatus.SiteError : RulesFetchStatus.NoInternet;
            }
            return result;
        }

        private static bool IsOnline()
        {
            try { return NetworkInterface.GetIsNetworkAvailable(); }
            catch (Exception) { return true; }
        }

        private static readonly Regex Scripts = new Regex(@"<(script|style|noscript)\b[^>]*>.*?</\1\s*>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex Comments = new Regex(@"<!--.*?-->", RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex Tags = new Regex(@"<[^>]*>", RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.Compiled);

        // The page's fingerprint: 16 hex digits. HTML/text pages by their visible text; anything else
        // (PDF) by its bytes.
        // Below this much readable text a web page is taken to be a shell that needs a browser
        // (SOTA, the IARC Holyland site...): the tool gives it no fingerprint, so no false "not changed".
        public const int MinTextChars = 2000;

        public static string Fingerprint(byte[] body, string mediaType) => Fingerprint(body, mediaType, out _);

        public static string Fingerprint(byte[] body, string mediaType, out int textChars)
        {
            textChars = -1;
            if (body == null) body = new byte[0];
            bool text = mediaType == null
                || mediaType.IndexOf("html", StringComparison.OrdinalIgnoreCase) >= 0
                || mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase);
            byte[] data = body;
            if (text)
            {
                string s = Encoding.UTF8.GetString(body);
                s = Scripts.Replace(s, " ");
                s = Comments.Replace(s, " ");
                s = Tags.Replace(s, " ");
                s = WebUtility.HtmlDecode(s);
                s = Spaces.Replace(s, " ").Trim();
                textChars = s.Length;
                data = Encoding.UTF8.GetBytes(s);
            }
            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(data);
                var sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
