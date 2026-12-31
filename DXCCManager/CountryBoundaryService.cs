using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace DXCCManager
{
    // Answers "does this lat/lon look like it's really in this DXCC entity's territory?" - the
    // question behind the grid-locator-vs-callsign-country check in the Log Fixer.
    //
    // Backed by DxccBoundaries.txt: the area of EVERY entity of cty.dat, keyed by the entity name
    // cty.dat uses (QSO.Country). It is made by tools/build_dxcc_boundaries.py from Natural Earth's
    // 1:10m maps (public domain); see there which piece of land belongs to which entity.
    //
    // HISTORY. Until 2026-12-31 this was a hand-picked part of the 1:50m map: 90 entities were
    // missing, and others missed whole parts - Tasmania, the north of Serbia, Bornholm, Lampedusa -
    // so good locators were called wrong (his own VK7AC and YU65AEC). Each entity had its own margin,
    // 50 km and up, to cover for that map. The new map has the parts, so one small margin does.
    //
    // A LOCATOR ON A BORDER belongs to both neighbours: a locator is a square, and a caller that gives
    // the size of the square gets distance 0 for every entity that has a piece of land in it.
    public static class CountryBoundaryService
    {
        private class Entity
        {
            public string Name;
            public string Prefix;
            public double ToleranceKm;
            public List<Ring> Rings;
        }

        private class Ring
        {
            public double[][] Points;   // [ [lon,lat], [lon,lat], ... ]
            public bool Hole;           // land of another entity inside this one: Lesotho in South Africa
            public double West, East, South, North;
        }

        private static readonly object _lock = new object();
        private static Dictionary<string, Entity> _byName;

        private static Dictionary<string, Entity> ByName
        {
            get
            {
                if (_byName == null)
                {
                    lock (_lock)
                    {
                        if (_byName == null)
                            _byName = Load();
                    }
                }
                return _byName;
            }
        }

        /// <summary>
        /// True if this DXCC entity name is one we hold a boundary for (i.e. TryCheck can give a
        /// real answer for it). Lets a caller decide up front whether to even attempt the check.
        /// </summary>
        public static bool HasBoundary(string dxccEntityName)
        {
            if (string.IsNullOrWhiteSpace(dxccEntityName)) return false;
            return ByName.ContainsKey(dxccEntityName.Trim());
        }

        /// <summary>
        /// Checks (lat, lon) against the named DXCC entity's territory.
        /// Returns false when the name is not known - there is nothing to say
        /// either way, and the caller must treat that as "don't check", not "invalid". A caller
        /// flags a mismatch when it returns true and distanceKm &gt; toleranceKm.
        /// </summary>
        public static bool TryCheck(string dxccEntityName, double lat, double lon,
                                     out double distanceKm, out double toleranceKm)
        {
            distanceKm = 0;
            toleranceKm = 0;
            if (string.IsNullOrWhiteSpace(dxccEntityName)) return false;

            Entity e;
            if (!ByName.TryGetValue(dxccEntityName.Trim(), out e)) return false;

            toleranceKm = e.ToleranceKm;
            distanceKm = OnLand(e, lon, lat) ? 0 : NearestKm(e, lat, lon);
            return true;
        }

        private static bool OnLand(Entity e, double lon, double lat)
        {
            bool land = false;
            foreach (Ring ring in e.Rings)
            {
                if (lon < ring.West || lon > ring.East || lat < ring.South || lat > ring.North) continue;
                if (!PointInRing(lon, lat, ring.Points)) continue;
                if (ring.Hole) return false;
                land = true;
            }
            return land;
        }

        private static double NearestKm(Entity e, double lat, double lon)
        {
            double best = double.MaxValue;
            foreach (Ring ring in e.Rings)
            {
                // a ring that is farther to the north or south than the best one cannot win
                double gap = Math.Max(ring.South - lat, lat - ring.North) * 111;
                if (gap > best) continue;
                best = Math.Min(best, MinEdgeDistanceKm(lat, lon, ring.Points));
            }
            return best;
        }

        /// <summary>
        /// The same check for a SQUARE: (lat, lon) is its centre, halfLat and halfLon reach from there to its
        /// sides. A 4-sign locator is about 110 by 150 km, and its centre can lie in the sea while the country is
        /// inside the square: JM76 and Malta (4Z1TL, 2026-12-29). The distance is from the nearest part of the
        /// square, 0 when they touch.
        /// </summary>
        public static bool TryCheck(string dxccEntityName, double lat, double lon, double halfLat, double halfLon,
                                     out double distanceKm, out double toleranceKm)
        {
            // A log holds the same station many times, and the maps are large: an answer is kept.
            var key = Tuple.Create(dxccEntityName, lat, lon, halfLat);
            double[] known;
            if (_answers.TryGetValue(key, out known)) { distanceKm = known[0]; toleranceKm = known[1]; return true; }
            if (!CheckSquare(dxccEntityName, lat, lon, halfLat, halfLon, out distanceKm, out toleranceKm)) return false;
            if (_answers.Count > 50000) _answers.Clear();
            _answers[key] = new[] { distanceKm, toleranceKm };
            return true;
        }

        private static readonly ConcurrentDictionary<Tuple<string, double, double, double>, double[]> _answers =
            new ConcurrentDictionary<Tuple<string, double, double, double>, double[]>();

        private static bool CheckSquare(string dxccEntityName, double lat, double lon, double halfLat, double halfLon,
                                        out double distanceKm, out double toleranceKm)
        {
            if (!TryCheck(dxccEntityName, lat, lon, out distanceKm, out toleranceKm)) return false;
            if (distanceKm == 0 || (halfLat <= 0 && halfLon <= 0)) return true;

            Entity entity = ByName[dxccEntityName.Trim()];
            double s = lat - halfLat, n = lat + halfLat, w = lon - halfLon, e = lon + halfLon;
            foreach (double[] c in new[] { new[] { w, s }, new[] { w, n }, new[] { e, s }, new[] { e, n } })
            {
                if (OnLand(entity, c[0], c[1])) { distanceKm = 0; return true; }
                distanceKm = Math.Min(distanceKm, NearestKm(entity, c[1], c[0]));
            }
            foreach (Ring ring in entity.Rings)
            {
                if (Math.Max(ring.South - n, s - ring.North) * 111 > distanceKm) continue;
                double[][] points = ring.Points;
                for (int k = 0; k < points.Length; k++)
                {
                    double x = points[k][0], y = points[k][1];
                    if (k > 0 && SegmentTouchesBox(points[k - 1][0], points[k - 1][1], x, y, w, s, e, n)) { distanceKm = 0; return true; }
                    distanceKm = Math.Min(distanceKm, HaversineKm(y, x, Math.Max(s, Math.Min(n, y)), Math.Max(w, Math.Min(e, x))));
                }
            }
            return true;
        }

        // Liang-Barsky: cuts the segment by the four sides, and asks if anything of it is left.
        private static bool SegmentTouchesBox(double x1, double y1, double x2, double y2, double w, double s, double e, double n)
        {
            double from = 0, to = 1, dx = x2 - x1, dy = y2 - y1;
            double[] p = { -dx, dx, -dy, dy }, q = { x1 - w, e - x1, y1 - s, n - y1 };
            for (int i = 0; i < 4; i++)
            {
                if (p[i] == 0) { if (q[i] < 0) return false; continue; }
                double t = q[i] / p[i];
                if (p[i] < 0) from = Math.Max(from, t); else to = Math.Min(to, t);
                if (from > to) return false;
            }
            return true;
        }

        private static Dictionary<string, Entity> Load()
        {
            var result = new Dictionary<string, Entity>(StringComparer.OrdinalIgnoreCase);   // other programs write DENMARK
            string text = ReadEmbeddedBoundaries();
            if (string.IsNullOrEmpty(text)) return result;

            string[] lines = text.Split('\n');
            int i = 0;
            while (i < lines.Length)
            {
                string line = lines[i].TrimEnd('\r');
                i++;
                if (line.Length == 0 || line[0] == '#') continue;

                string[] header = line.Split('\t');
                if (header.Length < 3) continue;

                double toleranceKm;
                double.TryParse(header[2], NumberStyles.Float, CultureInfo.InvariantCulture, out toleranceKm);

                var entity = new Entity
                {
                    Name = header[0],
                    Prefix = header[1],
                    ToleranceKm = toleranceKm,
                    Rings = new List<Ring>()
                };

                if (i >= lines.Length) break;
                int ringCount;
                if (!int.TryParse(lines[i].TrimEnd('\r'), NumberStyles.Integer, CultureInfo.InvariantCulture, out ringCount))
                    break;
                i++;

                for (int r = 0; r < ringCount; r++)
                {
                    if (i >= lines.Length) break;
                    string[] parts = lines[i].TrimEnd('\r').Split(' ');
                    i++;

                    int pointCount = int.Parse(parts[0], CultureInfo.InvariantCulture);
                    var ring = new Ring { Hole = pointCount < 0, West = 999, East = -999, South = 999, North = -999 };
                    pointCount = Math.Abs(pointCount);
                    ring.Points = new double[pointCount][];
                    for (int p = 0; p < pointCount; p++)
                    {
                        double lon = double.Parse(parts[1 + p * 2], CultureInfo.InvariantCulture);
                        double lat = double.Parse(parts[2 + p * 2], CultureInfo.InvariantCulture);
                        ring.Points[p] = new[] { lon, lat };
                        ring.West = Math.Min(ring.West, lon); ring.East = Math.Max(ring.East, lon);
                        ring.South = Math.Min(ring.South, lat); ring.North = Math.Max(ring.North, lat);
                    }
                    entity.Rings.Add(ring);
                }

                result[entity.Name] = entity;
                // the names that Club Log, LoTW and older files give the same entity: UNITED STATES OF AMERICA
                if (header.Length > 3)
                    foreach (string other in header[3].Split('|')) result[other] = entity;
            }

            return result;
        }

        private static string ReadEmbeddedBoundaries()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            string resourceName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("DxccBoundaries.txt", StringComparison.OrdinalIgnoreCase));
            if (resourceName == null) return string.Empty;
            using (Stream s = asm.GetManifestResourceStream(resourceName))
            {
                if (s == null) return string.Empty;
                using (var reader = new StreamReader(s))
                    return reader.ReadToEnd();
            }
        }

        // Ray casting.
        private static bool PointInRing(double x, double y, double[][] ring)
        {
            bool inside = false;
            int n = ring.Length;
            int j = n - 1;
            for (int k = 0; k < n; k++)
            {
                double xi = ring[k][0], yi = ring[k][1];
                double xj = ring[j][0], yj = ring[j][1];
                if (((yi > y) != (yj > y)) &&
                    (x < (xj - xi) * (y - yi) / (yj - yi + 1e-15) + xi))
                    inside = !inside;
                j = k;
            }
            return inside;
        }

        private const double EarthRadiusKm = 6371.0;

        private static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
        {
            double p1 = lat1 * Math.PI / 180.0, p2 = lat2 * Math.PI / 180.0;
            double dPhi = (lat2 - lat1) * Math.PI / 180.0;
            double dL = (lon2 - lon1) * Math.PI / 180.0;
            double a = Math.Sin(dPhi / 2) * Math.Sin(dPhi / 2)
                     + Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dL / 2) * Math.Sin(dL / 2);
            return 2 * EarthRadiusKm * Math.Asin(Math.Sqrt(a));
        }

        // Distance from (lat, lon) to the nearest point on segment (lat1,lon1)-(lat2,lon2), via a
        // flat-earth projection scaled by cos(lat) - fine at the segment lengths a 50m coastline
        // has, and far cheaper than a true great-circle nearest-point solve.
        private static double PointToSegmentKm(double lat, double lon, double lat1, double lon1, double lat2, double lon2)
        {
            // the short way round: Fiji lies on both sides of 180 degrees
            if (lon1 - lon > 180) lon1 -= 360; else if (lon1 - lon < -180) lon1 += 360;
            if (lon2 - lon1 > 180) lon2 -= 360; else if (lon2 - lon1 < -180) lon2 += 360;
            double cosLat = Math.Cos(lat * Math.PI / 180.0);
            double x = lon * cosLat, y = lat;
            double x1 = lon1 * cosLat, y1 = lat1;
            double x2 = lon2 * cosLat, y2 = lat2;
            double dx = x2 - x1, dy = y2 - y1;
            double t;
            if (dx == 0 && dy == 0) t = 0;
            else t = Math.Max(0.0, Math.Min(1.0, ((x - x1) * dx + (y - y1) * dy) / (dx * dx + dy * dy)));
            double px = x1 + t * dx, py = y1 + t * dy;
            double plon = px / cosLat, plat = py;
            return HaversineKm(lat, lon, plat, plon);
        }

        private static double MinEdgeDistanceKm(double lat, double lon, double[][] ring)
        {
            double best = double.MaxValue;
            for (int k = 0; k < ring.Length - 1; k++)
            {
                double d = PointToSegmentKm(lat, lon, ring[k][1], ring[k][0], ring[k + 1][1], ring[k + 1][0]);
                if (d < best) best = d;
            }
            return best;
        }
    }
}
