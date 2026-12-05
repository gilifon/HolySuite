using HolyLogger.ToolsUserControls;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HolyLogger
{
    // A POLAR MAP OF THE WORLD DRAWN BY WPF ITSELF - no browser, no internet.
    //
    // The map every ham knows from a beam-heading chart (azimuthal equidistant): the station in the
    // middle, the far side of the world on the rim, straight up = north. Used by the certificates page
    // of the Statistics window to show where the QSOs of a certificate are.
    //
    // HOW IT IS DRAWN. The country outlines are the same file the cluster's polar map uses
    // (MapAssets\dxcc_colored.json). They are painted ONCE onto a flat picture of the world
    // (longitude across, latitude down), each country in a colour that is really its number. The polar
    // picture is then made a pixel at a time: the pixel says a distance and a direction from the
    // centre, that gives a latitude and a longitude, and the flat picture says which country - or sea -
    // is there. Done that way no outline ever has to be cut where it crosses the far side of the
    // world, which is where a polar map drawn outline by outline goes wrong, and it is right for a
    // station anywhere. A pixel next to a pixel of another country is a border.
    internal static class PolarMapPainter
    {
        private const int FlatW = 2880, FlatH = 1440;      // 8 pixels a degree
        private static int[] _flat;                        // country number + 1 per pixel, 0 = sea
        private static readonly object _lock = new object();

        // The last polar picture made: the same centre and size is asked for again and again (one per
        // certificate clicked), and a picture takes a moment to make.
        private static BitmapSource _lastMap;
        private static double _lastLat, _lastLon, _lastRim;
        private static int _lastSize;

        private const uint Sea = 0xFFB8E8EE;      // the cluster polar map's sea
        private const uint Land = 0xFFFFFFFF;     // white land: the band-coloured dots must stand out
        private const uint Border = 0xFF8A8A8A;

        // The world as seen from (lat0, lon0), size x size pixels, the rim touching the edges.
        // Outside the rim is transparent.
        // rimDeg: how far from the centre the rim is, in degrees of the globe. 180 = the whole world;
        // a smaller number is a closer look at the part of the world around the centre.
        public static BitmapSource Map(double lat0, double lon0, int size, double rimDeg = 180)
        {
            lock (_lock)
            {
                if (_lastMap != null && _lastSize == size && _lastLat == lat0 && _lastLon == lon0 && _lastRim == rimDeg) return _lastMap;
                double rim = rimDeg * Math.PI / 180;
                int[] flat = Flat();
                var ids = new int[size * size];
                double r = size / 2.0, phi0 = lat0 * Math.PI / 180, lam0 = lon0 * Math.PI / 180;
                double sin0 = Math.Sin(phi0), cos0 = Math.Cos(phi0);
                for (int py = 0; py < size; py++)
                {
                    double y = (r - (py + 0.5)) / r * rim;              // north is up
                    for (int px = 0; px < size; px++)
                    {
                        double x = ((px + 0.5) - r) / r * rim;
                        double c = Math.Sqrt(x * x + y * y);            // the distance, as an angle
                        if (c > rim) { ids[py * size + px] = -1; continue; }
                        double lat, lon;
                        if (c < 1e-9) { lat = phi0; lon = lam0; }
                        else
                        {
                            double sinc = Math.Sin(c), cosc = Math.Cos(c);
                            lat = Math.Asin(Math.Max(-1, Math.Min(1, cosc * sin0 + y * sinc * cos0 / c)));
                            lon = lam0 + Math.Atan2(x * sinc, c * cos0 * cosc - y * sin0 * sinc);
                        }
                        double lonDeg = lon * 180 / Math.PI, latDeg = lat * 180 / Math.PI;
                        lonDeg -= 360 * Math.Floor((lonDeg + 180) / 360);          // into -180..180
                        int fx = Math.Min(FlatW - 1, Math.Max(0, (int)((lonDeg + 180) / 360 * FlatW)));
                        int fy = Math.Min(FlatH - 1, Math.Max(0, (int)((90 - latDeg) / 180 * FlatH)));
                        ids[py * size + px] = flat[fy * FlatW + fx];
                    }
                }

                var pixels = new uint[size * size];
                for (int py = 0; py < size; py++)
                    for (int px = 0; px < size; px++)
                    {
                        int id = ids[py * size + px];
                        if (id < 0) continue;                           // outside the rim: transparent
                        int right = px + 1 < size ? ids[py * size + px + 1] : id;
                        int below = py + 1 < size ? ids[(py + 1) * size + px] : id;
                        bool edge = (right >= 0 && right != id) || (below >= 0 && below != id);
                        pixels[py * size + px] = edge ? Border : id == 0 ? Sea : Land;
                    }

                var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
                bmp.Freeze();
                _lastMap = bmp; _lastLat = lat0; _lastLon = lon0; _lastSize = size; _lastRim = rimDeg;
                return bmp;
            }
        }

        // Where (lat, lon) falls on a map of the given size centred on (lat0, lon0). On a closer look
        // (rimDeg under 180) a far place falls outside the picture: ask Inside.
        public static Point Project(double lat, double lon, double lat0, double lon0, double size, double rimDeg = 180)
        {
            double rim = rimDeg * Math.PI / 180;
            double phi = lat * Math.PI / 180, phi0 = lat0 * Math.PI / 180, dl = (lon - lon0) * Math.PI / 180;
            double cosc = Math.Sin(phi0) * Math.Sin(phi) + Math.Cos(phi0) * Math.Cos(phi) * Math.Cos(dl);
            double c = Math.Acos(Math.Max(-1, Math.Min(1, cosc)));
            double k = c < 1e-9 ? 1 : c / Math.Sin(c);
            if (double.IsInfinity(k) || double.IsNaN(k)) k = 0;            // the exact far side: no direction
            double x = k * Math.Cos(phi) * Math.Sin(dl);
            double y = k * (Math.Cos(phi0) * Math.Sin(phi) - Math.Sin(phi0) * Math.Cos(phi) * Math.Cos(dl));
            double r = size / 2;
            return new Point(r + x / rim * r, r - y / rim * r);
        }

        // Is the point inside the round map of that size?
        public static bool Inside(Point p, double size)
        {
            double r = size / 2, dx = p.X - r, dy = p.Y - r;
            return dx * dx + dy * dy <= r * r;
        }

        // The flat picture: every country painted in its own number, hard-edged (no blending, or a
        // blended edge would read as some other country's number).
        private static int[] Flat()
        {
            if (_flat != null) return _flat;
            var visual = new DrawingVisual();
            RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
            JObject data = JObject.Parse(MapAssetProvider.ReadResource("HolyLogger.MapAssets.dxcc_colored.json"));
            using (DrawingContext dc = visual.RenderOpen())
            {
                int n = 0;
                foreach (JToken feature in (JArray)data["features"])
                {
                    n++;
                    var brush = new SolidColorBrush(Color.FromRgb((byte)(n & 255), (byte)(n >> 8), 255));
                    brush.Freeze();
                    JToken geometry = feature["geometry"];
                    if (geometry == null) continue;
                    var coords = (JArray)geometry["coordinates"];
                    bool multi = (string)geometry["type"] == "MultiPolygon";
                    var geo = new StreamGeometry { FillRule = FillRule.EvenOdd };
                    using (StreamGeometryContext g = geo.Open())
                    {
                        if (multi) foreach (JToken polygon in coords) AddRings(g, (JArray)polygon);
                        else AddRings(g, coords);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(brush, null, geo);
                }
            }
            var target = new RenderTargetBitmap(FlatW, FlatH, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            var raw = new uint[FlatW * FlatH];
            target.CopyPixels(raw, FlatW * 4, 0);
            var flat = new int[raw.Length];
            for (int i = 0; i < raw.Length; i++)
            {
                uint p = raw[i];
                if ((p >> 24) != 255) continue;                       // sea
                flat[i] = (int)(((p >> 16) & 255) | (((p >> 8) & 255) << 8));
            }
            _flat = flat;
            return flat;
        }

        private static void AddRings(StreamGeometryContext g, JArray rings)
        {
            foreach (JToken ring in rings)
            {
                bool first = true;
                foreach (JToken pt in ring)
                {
                    var p = new Point(((double)pt[0] + 180) / 360 * FlatW, (90 - (double)pt[1]) / 180 * FlatH);
                    if (first) { g.BeginFigure(p, true, true); first = false; }
                    else g.LineTo(p, false, false);
                }
            }
        }
    }
}
