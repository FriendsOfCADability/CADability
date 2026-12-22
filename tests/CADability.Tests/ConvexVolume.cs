using System;
using System.Collections.Generic;
using System.Linq;

namespace CADability.Tests
{
    /// <summary>
    /// Exact volumes of convex polyhedra given as intersections of half-spaces n·x ≤ d, and of their unions by
    /// inclusion and exclusion. Independent of the modelling kernel: only <see cref="GeoPoint"/> and
    /// <see cref="GeoVector"/> arithmetic, so that it can check the volumes of solids which the kernel makes.
    /// </summary>
    internal static class ConvexVolume
    {
        /// <summary>The half-space n·x ≤ d.</summary>
        public readonly struct HalfSpace
        {
            public readonly GeoVector N;
            public readonly double D;
            public HalfSpace(GeoVector n, double d) { N = n; D = d; }
        }

        /// <summary>The volume of the intersection of the half-spaces, which must be bounded within a cube of the half size 1000.</summary>
        public static double Volume(IEnumerable<HalfSpace> halfSpaces)
        {
            const double s = 1000.0;
            GeoPoint P(double x, double y, double z) => new GeoPoint(x * s, y * s, z * s);
            List<List<GeoPoint>> faces = new List<List<GeoPoint>>
            {
                new List<GeoPoint> { P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), P(1, -1, -1) },
                new List<GeoPoint> { P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1) },
                new List<GeoPoint> { P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1) },
                new List<GeoPoint> { P(-1, 1, -1), P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1) },
                new List<GeoPoint> { P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1) },
                new List<GeoPoint> { P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1) },
            };
            List<(GeoVector n, double d)> planes = new List<(GeoVector n, double d)>();
            foreach (HalfSpace h in halfSpaces)
            {
                GeoVector n = h.N.Normalized;
                double d = h.D / h.N.Length;
                // the same plane twice would add its cap twice
                if (planes.Any(p => (p.n - n).Length < 1e-12 && Math.Abs(p.d - d) < 1e-9)) continue;
                planes.Add((n, d));
                double F(GeoPoint p) => n.x * p.x + n.y * p.y + n.z * p.z - d;
                List<List<GeoPoint>> clipped = new List<List<GeoPoint>>();
                List<GeoPoint> cut = new List<GeoPoint>();
                foreach (List<GeoPoint> face in faces)
                {
                    List<GeoPoint> kept = new List<GeoPoint>();
                    for (int i = 0; i < face.Count; i++)
                    {
                        GeoPoint a = face[i], b = face[(i + 1) % face.Count];
                        double fa = F(a), fb = F(b);
                        if (fa <= 0) kept.Add(a);
                        if ((fa < 0 && fb > 0) || (fa > 0 && fb < 0))
                        {
                            GeoPoint q = a + (fa / (fa - fb)) * (b - a);
                            kept.Add(q);
                            cut.Add(q);
                        }
                        else if (fa == 0) cut.Add(a);
                    }
                    if (kept.Count >= 3) clipped.Add(kept);
                }
                if (cut.Count >= 3)
                {   // the cap in the plane, its corners sorted around their centre
                    GeoPoint c = new GeoPoint(cut.Average(p => p.x), cut.Average(p => p.y), cut.Average(p => p.z));
                    GeoVector u = (cut.OrderByDescending(p => (p - c).Length).First() - c).Normalized, v = n ^ u;
                    List<GeoPoint> cap = new List<GeoPoint>();
                    foreach (GeoPoint p in cut.OrderByDescending(p => Math.Atan2((p - c) * v, (p - c) * u)))
                    {
                        if (cap.Count == 0 || (cap[cap.Count - 1] - p).Length > 1e-9) cap.Add(p);
                    }
                    if (cap.Count > 1 && (cap[0] - cap[cap.Count - 1]).Length <= 1e-9) cap.RemoveAt(cap.Count - 1);
                    if (cap.Count >= 3) clipped.Add(cap);
                }
                faces = clipped;
                if (faces.Count == 0) return 0.0;
            }
            // the divergence theorem; the faces are not oriented consistently, but each one the same way seen from inside
            double volume = 0.0;
            GeoPoint o = faces[0][0];
            foreach (List<GeoPoint> f in faces)
            {
                for (int i = 1; i + 1 < f.Count; i++) volume += ((f[0] - o) * ((f[i] - o) ^ (f[i + 1] - o))) / 6.0;
            }
            return Math.Abs(volume);
        }

        /// <summary>The volume of the union of convex polyhedra, by inclusion and exclusion.</summary>
        public static double UnionVolume(IList<HalfSpace[]> solids)
        {
            double sum = 0.0;
            for (int mask = 1; mask < (1 << solids.Count); mask++)
            {
                List<HalfSpace> all = new List<HalfSpace>();
                int count = 0;
                for (int i = 0; i < solids.Count; i++)
                {
                    if ((mask & (1 << i)) == 0) continue;
                    all.AddRange(solids[i]);
                    count++;
                }
                sum += (count % 2 == 1 ? 1 : -1) * Volume(all);
            }
            return sum;
        }

        /// <summary>
        /// The prism over the triangle <paramref name="a"/>, <paramref name="b"/>, <paramref name="c"/> between the
        /// distances <paramref name="from"/> and <paramref name="to"/> along its normal, which ends square to the triangle.
        /// The normal is (b - a) × (c - a).
        /// </summary>
        public static HalfSpace[] Prism(GeoPoint a, GeoPoint b, GeoPoint c, double from, double to)
        {
            GeoVector n = ((b - a) ^ (c - a)).Normalized;
            double level = n * (a - GeoPoint.Origin);
            List<HalfSpace> res = new List<HalfSpace> { new HalfSpace(n, level + to), new HalfSpace(-n, -(level + from)) };
            foreach ((GeoPoint p, GeoPoint q) in new[] { (a, b), (b, c), (c, a) })
            {
                GeoVector away = (q - p) ^ n; // away from the triangle
                res.Add(new HalfSpace(away, away * (p - GeoPoint.Origin)));
            }
            return res.ToArray();
        }
    }
}
