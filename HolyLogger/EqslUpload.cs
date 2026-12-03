using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Win32;
using System.Collections.Specialized;
using System.Threading;
using System.Net;
using System.Xml.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using DXCCManager;
using HolyParser;
using System.Diagnostics;
using System.Net.Cache;
using System.Globalization;
using Blue.Windows;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Windows.Documents;
using System.Net.NetworkInformation;
using System.Windows.Media;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Windows.Controls.Primitives;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using System.Data.SQLite;

namespace HolyLogger
{
    // What is sent to eQSL.cc for one QSO and how its answer is read. No network here - only the text.
    internal static class EqslUpload
    {
        // Builds the eQSL ImportADIF upload URL for a single QSO.
        internal static string BuildEqslUrl(QSO qso, string user, string pwd, string nickname)
        {
            string adif = BuildEqslAdif(qso, nickname);
            return "https://www.eQSL.cc/qslcard/ImportADIF.cfm"
                + "?EQSL_USER=" + Uri.EscapeDataString(user)
                + "&EQSL_PSWD=" + Uri.EscapeDataString(pwd)
                + "&ADIFData=" + Uri.EscapeDataString(adif);
        }

        // The FORM POST body for eQSL's ImportADIF.cfm. NOT the plain MultipartFormDataContent.Add(...)
        // form: .NET writes those part names without quotes (name=EQSL_USER) and puts the boundary in
        // quotes, and eQSL answers that with an EMPTY page - nothing added, no error. Measured
        // 2026-11-16 against eQSL's public TEST-SWL account: the default form got 0 characters back;
        // this one, quoted names and a plain boundary as a browser sends it, got "3 out of 3 records
        // added". The file name needs an extension - eQSL refuses one without.
        internal static System.Net.Http.MultipartFormDataContent BuildEqslUploadForm(string user, string pwd, string adif)
        {
            string boundary = "----HolyLogger" + Guid.NewGuid().ToString("N");
            var form = new System.Net.Http.MultipartFormDataContent(boundary);
            form.Headers.ContentType.Parameters.Clear();
            form.Headers.ContentType.Parameters.Add(new System.Net.Http.Headers.NameValueHeaderValue("boundary", boundary));

            System.Net.Http.HttpContent Part(System.Net.Http.HttpContent c, string name, string fileName)
            {
                var cd = new System.Net.Http.Headers.ContentDispositionHeaderValue("form-data") { Name = "\"" + name + "\"" };
                if (fileName != null) cd.FileName = "\"" + fileName + "\"";
                c.Headers.ContentDisposition = cd;
                return c;
            }

            var u = new System.Net.Http.StringContent(user); u.Headers.ContentType = null;
            var p = new System.Net.Http.StringContent(pwd);  p.Headers.ContentType = null;
            var file = new System.Net.Http.ByteArrayContent(Encoding.UTF8.GetBytes(adif));
            file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");

            form.Add(Part(u, "EQSL_USER", null));
            form.Add(Part(p, "EQSL_PSWD", null));
            form.Add(Part(file, "Filename", "holylogger.adi"));
            return form;
        }

        // Interprets eQSL's ImportADIF reply. Deliberately conservative: only an explicit success is
        // treated as "sent"; an explicit bad-record is treated as "rejected"; anything else (auth
        // failure, maintenance page, unrecognized text) leaves the QSO pending so it is never lost.
        // Returns 1 = sent, 2 = rejected, 0 = unknown (keep pending). May need tuning once we have a
        // real eQSL response sample to look at.
        internal static int ClassifyEqslResponse(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return 0;
            string text = body.ToLowerInvariant();

            // eQSL reports e.g. "Result: 1 out of 1 records added".
            var m = System.Text.RegularExpressions.Regex.Match(text, @"(\d+)\s+out\s+of\s+(\d+)\s+record");
            if (m.Success)
            {
                int added = 0;
                int.TryParse(m.Groups[1].Value, out added);
                if (added >= 1) return 1;
                // 0 added: a duplicate already on eQSL counts as done; a real bad record is rejected.
                if (text.Contains("duplicate") || text.Contains("already")) return 1;
                if (text.Contains("bad record") || text.Contains("rejected") || text.Contains("error")) return 2;
                return 0;
            }

            if (text.Contains("bad record") || text.Contains("rejected")) return 2;
            return 0;
        }

        // Builds a one-record ADIF for eQSL by reusing the app's ADIF generator and (optionally)
        // injecting the QTH nickname tag so eQSL matches the upload to the right QTH profile.
        internal static string BuildEqslAdif(QSO qso, string qthNickname)
        {
            string adif = Services.GenerateAdif(new System.Collections.Generic.List<QSO> { qso });
            if (!string.IsNullOrWhiteSpace(qthNickname))
            {
                string tag = string.Format("<app_eqsl_qth_nickname:{0}>{1}", qthNickname.Length, qthNickname);
                int idx = adif.LastIndexOf("<eor>", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0) adif = adif.Insert(idx, tag);
            }
            return adif;
        }
    }
}
