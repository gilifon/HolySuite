using System;
using System.IO;
using System.Reflection;

namespace HolyLogger.ToolsUserControls
{
    // Supplies the offline map assets (d3 library + precomputed colored country data) that the
    // polar map embeds directly into its HTML so the map renders with NO internet connection.
    // The assets are shipped as EmbeddedResource (see HolyLogger.csproj):
    //   HolyLogger.MapAssets.d3.v5.min.js     - the d3 v5 library (no CDN)
    //   HolyLogger.MapAssets.dxcc_colored.json - { palette:[8 hex], features:[{p, ci, geometry}] }
    //                                            from HolyCluster's dxcc_map, pre-4-colored.
    internal static class MapAssetProvider
    {
        // LEAFLET TOO, for the same reason d3 is here.
        //
        // The polar map has rendered without the internet since it was written; the Leaflet map never
        // did. It fetched its library and its stylesheet from unpkg.com every time it opened - and it
        // opens at startup. Inside an embedded Internet Explorer that fetch happens on the thread that
        // draws the window, so the whole program stood still while it waited: measured at seven to
        // eight seconds, inside one WM_WINDOWPOSCHANGED, with no memory allocated the whole time (which
        // is what said the work was native rather than ours).
        //
        // The map tiles still come from the internet - a map of the world cannot be shipped in a
        // program this size - but Leaflet fetches those itself, in the background, without holding the
        // window. It is the library and the stylesheet, loaded as part of the page, that blocked.
        private const string LEAFLET_JS_RESOURCE = "HolyLogger.MapAssets.leaflet.min.js";
        private const string LEAFLET_CSS_RESOURCE = "HolyLogger.MapAssets.leaflet.min.css";
        private const string LEAFLET_ICON_RESOURCE = "HolyLogger.MapAssets.leaflet-marker-icon.png";
        private const string LEAFLET_ICON2X_RESOURCE = "HolyLogger.MapAssets.leaflet-marker-icon-2x.png";
        private const string LEAFLET_SHADOW_RESOURCE = "HolyLogger.MapAssets.leaflet-marker-shadow.png";

        private const string D3_RESOURCE = "HolyLogger.MapAssets.d3.v5.min.js";
        private const string DATA_RESOURCE = "HolyLogger.MapAssets.dxcc_colored.json";

        // EACH TAG IS BUILT ONCE AND KEPT. They used to be glued together again on every map draw -
        // "<script>" + 250 KB of d3 + "</script>" is a new 250 KB string each time - and the three
        // marker pictures were read out of the program and turned into text again on every draw as
        // well. That was most of the time a draw took: about 1.2 ms a page, measured. The tags never
        // change while the program runs, so they are made on first use and handed out after that.
        // What is kept is the finished tag and NOT the raw file as well, so no more memory is held
        // than before.
        private static string _d3Tag;
        private static string _countryDataTag;
        private static string _leafletScriptTag;
        private static string _leafletStyleTag;
        private static string _leafletDefaultIconTag;

        // The whole file in one read and one decode. It used to go through a StreamReader, which takes
        // a file in 1 KB bites and grows the text as it goes - for the 290 KB country data that is
        // nearly three hundred reads and a dozen re-allocations, and it was most of the wait on the
        // first map draw after the program starts. The text that comes out is the same: UTF-8, with
        // the file's byte-order mark (if it has one) left off, exactly as StreamReader gave it.
        internal static string ReadResource(string name)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(name))
            {
                if (s == null)
                    throw new InvalidOperationException("Embedded map asset not found: " + name);

                var bytes = new byte[(int)s.Length];
                int have = 0;
                while (have < bytes.Length)
                {
                    int got = s.Read(bytes, have, bytes.Length - have);
                    if (got <= 0) break;
                    have += got;
                }
                int skip = have >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
                return System.Text.Encoding.UTF8.GetString(bytes, skip, have - skip);
            }
        }

        // A <script> tag with d3 inlined, to drop into the map HTML in place of the CDN <script src>.
        public static string D3ScriptTag => _d3Tag ?? (_d3Tag =
            "<script>" + ReadResource(D3_RESOURCE) + "</script>");

        // A <script> tag that defines window.DXCC_DATA for the map to render countries offline.
        public static string CountryDataScriptTag => _countryDataTag ?? (_countryDataTag =
            "<script>window.DXCC_DATA=" + ReadResource(DATA_RESOURCE) + ";</script>");

        // Leaflet's own script and stylesheet, inlined - in place of the two lines that used to fetch
        // them from unpkg.com. 158 KB, read once per run of the program.
        public static string LeafletScriptTag => _leafletScriptTag ?? (_leafletScriptTag =
            "<script>" + ReadResource(LEAFLET_JS_RESOURCE) + "</script>");

        // LEAFLET'S OWN MARKER PICTURES, CARRIED IN THE PAGE.
        //
        // Leaflet works out where its marker images are from the address its script was loaded from.
        // Inlined, there is no address to work from - so the markers that do not carry an icon of their
        // own (the DX pin, on the spot map) would come out broken. This hands the three images to the
        // page as data, and tells Leaflet's default icon to use them, which is exactly what the CDN
        // used to provide. Four kilobytes, and the map is then whole with no internet at all.
        public static string LeafletDefaultIconScriptTag =>
            _leafletDefaultIconTag ?? (_leafletDefaultIconTag = BuildLeafletDefaultIconScriptTag());

        private static string BuildLeafletDefaultIconScriptTag()
        {
            {
                string icon = DataUri(LEAFLET_ICON_RESOURCE);
                string icon2x = DataUri(LEAFLET_ICON2X_RESOURCE);
                string shadow = DataUri(LEAFLET_SHADOW_RESOURCE);
                return "<script>"
                     + "L.Icon.Default.prototype.options.iconUrl='" + icon + "';"
                     + "L.Icon.Default.prototype.options.iconRetinaUrl='" + icon2x + "';"
                     + "L.Icon.Default.prototype.options.shadowUrl='" + shadow + "';"
                     + "L.Icon.Default.prototype.options.imagePath='';"
                     + "</script>";
            }
        }

        // THE 4X MAP, carried in the program so it needs no internet. israel4x.jpg is the land, sea,
        // lakes, towns' built-up areas and the hills shading of the area around Israel, in the map's
        // own (Web Mercator) projection; israel4x.js holds the rivers, borders and city names
        // drawn over it, plus the picture's corners. Both are cut from Natural Earth (public domain,
        // naturalearthdata.com) by MapAssets\israel4x_build.py - run it again to remake them.
        private const string ISRAEL4X_JS_RESOURCE = "HolyLogger.MapAssets.israel4x.js";
        private const string ISRAEL4X_JPG_RESOURCE = "HolyLogger.MapAssets.israel4x.jpg";
        private static string _israel4xTag;

        public static string Israel4XScriptTag => _israel4xTag ?? (_israel4xTag =
            "<script>" + ReadResource(ISRAEL4X_JS_RESOURCE)
            + "window.ISRAEL4X.img='" + DataUri(ISRAEL4X_JPG_RESOURCE, "image/jpeg") + "';</script>");

        private static string DataUri(string resource, string mime = "image/png")
        {
            var asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resource))
            {
                if (s == null) return string.Empty;
                using (var mem = new MemoryStream())
                {
                    s.CopyTo(mem);
                    return "data:" + mime + ";base64," + Convert.ToBase64String(mem.ToArray());
                }
            }
        }
        // GOT READY BEFORE THE FIRST MAP IS DRAWN, AND NOT ON THE THREAD THAT DRAWS THE WINDOW.
        //
        // The first draw used to stop to read the map library out of the program (150 to 540 KB of
        // it), wrap it in its tag and read the page - about ten milliseconds, on the window's own
        // thread, at the moment the program is starting. The map control now asks for this as soon as
        // it is made, on a background thread, so by the time the first map is drawn it is all there.
        //
        // Only what the chosen map needs: the round map uses d3, the flat one uses Leaflet, and
        // reading the other one as well would hold half a megabyte nobody asked for.
        //
        // Safe to run beside the window thread: every item here is made from the program's own files
        // and never changes, so if both threads make the same one, both made the same text and one
        // copy is simply dropped. If anything here fails, it is written down and the first draw does
        // the work itself, as it always did.
        public static void WarmUp(bool polar, bool is4X)
        {
            try
            {
                string keep = CountryDataScriptTag;
                if (polar)
                {
                    keep = D3ScriptTag;
                    object page = MapPage.ClusterPolar; page = MapPage.Polar;
                }
                else
                {
                    keep = LeafletStyleTag; keep = LeafletScriptTag; keep = LeafletDefaultIconScriptTag;
                    object page = MapPage.ClusterFlat; page = MapPage.Flat;
                    if (is4X) keep = Israel4XScriptTag;
                }
                GC.KeepAlive(keep);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        public static string LeafletStyleTag => _leafletStyleTag ?? (_leafletStyleTag =
            "<style>" + ReadResource(LEAFLET_CSS_RESOURCE) + "</style>");
    }
}
