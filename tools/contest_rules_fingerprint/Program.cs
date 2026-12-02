using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HolyLogger.Contests;

// MAINTAINER TOOL - run after checking contests.json by hand (see update_fingerprints.bat).
// For every contest with a rules_url, downloads the page TWICE with HolyLogger's own RulesCheck code
// and prints one line:  ID <tab> fingerprint-or-empty <tab> note
// Two different answers mean the page changes on every visit: no fingerprint (no warning in the app).
// Reads contests.json; writes nothing - update_fingerprints.py puts the results into the file.
static class Program
{
    static int Main(string[] args)
    {
        string path = args.Length > 0 ? args[0] : "contests.json";
        string json = File.ReadAllText(path);
        var rx = new Regex(@"""id"":\s*""([^""]+)""[\s\S]*?""rules_url"":\s*(null|""([^""]*)"")");
        foreach (Match m in rx.Matches(json))
        {
            string id = m.Groups[1].Value, url = m.Groups[3].Value;
            if (!RulesCheck.HasRulesPage(url)) { Console.WriteLine(id + "\t\tno rules page"); continue; }
            var a = RulesCheck.FetchAsync(url).GetAwaiter().GetResult();
            if (!a.Ok) { Console.WriteLine(id + "\t\tFAILED: " + a.Reason); continue; }
            if (a.TextChars >= 0 && a.TextChars < RulesCheck.MinTextChars)
            { Console.WriteLine(id + "\t\tneeds a browser (" + a.TextChars + " characters of text)"); continue; }
            System.Threading.Thread.Sleep(1500);
            var b = RulesCheck.FetchAsync(url).GetAwaiter().GetResult();
            if (!b.Ok || b.Fingerprint != a.Fingerprint) { Console.WriteLine(id + "\t\tchanges on every visit"); continue; }
            Console.WriteLine(id + "\t" + a.Fingerprint + "\tok");
        }
        return 0;
    }
}
