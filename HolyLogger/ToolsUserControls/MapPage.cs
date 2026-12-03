using System;
using System.Collections.Generic;

namespace HolyLogger.ToolsUserControls
{
    // ONE MAP PAGE: A WEB PAGE WITH NAMED GAPS IN IT.
    //
    // The map window shows a web page the program writes itself. The four pages used to be written
    // inside the C# code, as text between quotes - five hundred to eight hundred lines of HTML and
    // JavaScript in the middle of each function, with every " doubled and the values glued in
    // between. They now live in their own files, MapAssets\*MapPage.html, where they read as what
    // they are, and each value has a name: {{homeLat}}, {{spots}} and so on.
    //
    // NOT SLOWER THAN THE TEXT IN THE CODE WAS. The page file is read and cut at its gaps ONCE, the
    // first time the page is needed. After that, filling it is exactly what the compiler made of
    // the old code: the pieces of text and the values, in order, joined by one string.Concat - one
    // allocation, no searching and no replacing. Measured before and after with
    // HolyLogger.Tests.exe --map-time.
    //
    // A NAME THAT DOES NOT MATCH IS AN ERROR, NOT A BLANK. A gap in the page with no value given, or
    // a value given that the page has no gap for, throws - so a typing mistake shows up the first
    // time the map is drawn (and in the tests) instead of as a map that quietly lost something.
    internal sealed class MapPage
    {
        private static MapPage _clusterFlat, _clusterPolar, _flat, _polar;

        // The spots map, flat (Leaflet) and round (d3); and the home-to-DX map, flat and round.
        public static MapPage ClusterFlat => _clusterFlat ?? (_clusterFlat = Load("ClusterFlatMapPage.html"));
        public static MapPage ClusterPolar => _clusterPolar ?? (_clusterPolar = Load("ClusterPolarMapPage.html"));
        public static MapPage Flat => _flat ?? (_flat = Load("FlatMapPage.html"));
        public static MapPage Polar => _polar ?? (_polar = Load("PolarMapPage.html"));

        private readonly string _file;
        private readonly string[] _text;     // the page's own text: one piece before each gap, and one after the last
        private readonly string[] _names;    // the gaps, in the order they come in the page
        private bool _namesChecked;

        private static MapPage Load(string file)
        {
            return new MapPage(file, MapAssetProvider.ReadResource("HolyLogger.MapAssets." + file));
        }

        internal MapPage(string file, string page)
        {
            _file = file;
            var text = new List<string>();
            var names = new List<string>();
            int from = 0;
            while (true)
            {
                int open = NextGap(page, from, out int close);
                if (open < 0) break;
                text.Add(page.Substring(from, open - from));
                names.Add(page.Substring(open + 2, close - open - 2));
                from = close + 2;
            }
            text.Add(page.Substring(from));
            _text = text.ToArray();
            _names = names.ToArray();
        }

        // The next {{name}} at or after 'from': a letter, then letters and digits, and nothing else
        // between the braces. JavaScript is full of braces, so anything looser would find gaps that
        // are not gaps.
        private static int NextGap(string page, int from, out int close)
        {
            close = -1;
            while (true)
            {
                int open = page.IndexOf("{{", from, StringComparison.Ordinal);
                if (open < 0) return -1;
                int i = open + 2;
                if (i < page.Length && char.IsLetter(page[i]))
                {
                    while (i < page.Length && char.IsLetterOrDigit(page[i])) i++;
                    if (i + 1 < page.Length && page[i] == '}' && page[i + 1] == '}') { close = i; return open; }
                }
                from = open + 1;
            }
        }

        // The page with its gaps filled. Given as name, value, name, value...
        public string Fill(params string[] nameThenValue)
        {
            if (!_namesChecked) CheckNames(nameThenValue);

            var parts = new string[_text.Length + _names.Length];
            for (int g = 0; g < _names.Length; g++)
            {
                parts[2 * g] = _text[g];
                parts[2 * g + 1] = ValueOf(_names[g], nameThenValue);
            }
            parts[parts.Length - 1] = _text[_text.Length - 1];
            return string.Concat(parts);
        }

        private string ValueOf(string name, string[] nameThenValue)
        {
            for (int i = 0; i + 1 < nameThenValue.Length; i += 2)
                if ((object)nameThenValue[i] == name || string.Equals(nameThenValue[i], name, StringComparison.Ordinal))
                    return nameThenValue[i + 1];
            throw new InvalidOperationException("The map page " + _file + " has a gap {{" + name + "}} and no value was given for it.");
        }

        // Once per page: every value handed over must have a gap to go into.
        private void CheckNames(string[] nameThenValue)
        {
            if (nameThenValue.Length % 2 != 0)
                throw new InvalidOperationException("The map page " + _file + " was given a name without a value.");
            for (int i = 0; i < nameThenValue.Length; i += 2)
                if (Array.IndexOf(_names, nameThenValue[i]) < 0)
                    throw new InvalidOperationException("The map page " + _file + " was given a value for {{" + nameThenValue[i] + "}}, and it has no such gap.");
            _namesChecked = true;
        }
    }
}
